using System.Text.Json;
using System.Text.Json.Nodes;

namespace DotBlaze;

/// <summary>Where a Slack notification goes: a channel, with a workspace's own bot token when it is not the one in config/Services.cs.</summary>
public sealed record SlackRoute(string? Channel = null, string? Token = null);

/// <summary>
/// A Slack message, built with Block Kit: <c>new SlackMessage().Text("Paid").HeaderBlock("Invoice paid").SectionBlock(b => b.Text("..."))</c>.
/// The text is what notifications on phones and screen readers show.
/// </summary>
public sealed class SlackMessage
{
    readonly JsonObject fields = [];
    readonly JsonArray blocks = [];
    internal string? Channel { get; private set; }

    public SlackMessage Text(string text) => Set("text", text);
    /// <summary>The channel, used when the notifiable has no Slack route of its own.</summary>
    public SlackMessage To(string channel) { Channel = channel; return this; }
    /// <summary>Show another sender name (needs the <c>chat:write.customize</c> scope).</summary>
    public SlackMessage Username(string name) => Set("username", name);
    /// <summary>Show an emoji such as <c>:rocket:</c> as the sender's picture.</summary>
    public SlackMessage Emoji(string emoji) => Set("icon_emoji", emoji);
    public SlackMessage Image(string url) => Set("icon_url", url);
    /// <summary>Reply in the thread of the message with this timestamp, and optionally show the reply in the channel too.</summary>
    public SlackMessage ThreadTimestamp(string timestamp, bool broadcast = false)
    {
        Set("thread_ts", timestamp);
        return broadcast ? Set("reply_broadcast", true) : this;
    }
    public SlackMessage UnfurlLinks(bool unfurl = true) => Set("unfurl_links", unfurl);
    public SlackMessage UnfurlMedia(bool unfurl = true) => Set("unfurl_media", unfurl);
    public SlackMessage Metadata(string eventType, object payload) =>
        Set("metadata", new JsonObject { ["event_type"] = eventType, ["event_payload"] = JsonSerializer.SerializeToNode(payload, JsonSerializerOptions.Web) });

    public SlackMessage HeaderBlock(string text) => Block(new JsonObject { ["type"] = "header", ["text"] = SlackText.Object(text, false) });
    public SlackMessage DividerBlock() => Block(new JsonObject { ["type"] = "divider" });
    public SlackMessage ImageBlock(string url, string altText, string? title = null)
    {
        var block = new JsonObject { ["type"] = "image", ["image_url"] = url, ["alt_text"] = altText };
        if (title is not null) block["title"] = SlackText.Object(title, false);
        return Block(block);
    }
    public SlackMessage SectionBlock(Action<SlackSection> build) { var block = new SlackSection(); build(block); return Block(block.Json()); }
    public SlackMessage ContextBlock(Action<SlackContext> build) { var block = new SlackContext(); build(block); return Block(block.Json()); }
    public SlackMessage ActionsBlock(Action<SlackActions> build) { var block = new SlackActions(); build(block); return Block(block.Json()); }

    /// <summary>Add the blocks of a message made in Slack's Block Kit Builder (the JSON with "blocks").</summary>
    public SlackMessage UsingBlockKitTemplate(string json)
    {
        var template = JsonNode.Parse(json)?["blocks"] as JsonArray ?? throw new ArgumentException("The Block Kit template has no \"blocks\".", nameof(json));
        foreach (var block in template) Block((JsonObject)block!.DeepClone());
        return this;
    }

    /// <summary>The message as sent to Slack, without the channel.</summary>
    public JsonObject ToJson()
    {
        if (blocks.Count > 50) throw new InvalidOperationException("A Slack message has at most 50 blocks.");
        if (blocks.Count == 0 && !fields.ContainsKey("text")) throw new InvalidOperationException("A Slack message needs Text() or at least one block.");
        var json = (JsonObject)fields.DeepClone();
        if (blocks.Count > 0) json["blocks"] = blocks.DeepClone();
        return json;
    }

    /// <summary>A link that shows the blocks in Slack's Block Kit Builder.</summary>
    public string PreviewUrl() => "https://app.slack.com/block-kit-builder#" + Uri.EscapeDataString(new JsonObject { ["blocks"] = blocks.DeepClone() }.ToJsonString());

    SlackMessage Set(string key, JsonNode value) { fields[key] = value; return this; }
    SlackMessage Block(JsonObject block) { blocks.Add(block); return this; }
}

/// <summary>Text in a block. Plain text by default; <see cref="Markdown"/> allows *bold*, links and mentions.</summary>
public sealed class SlackText(string text)
{
    bool markdown;
    public SlackText Markdown() { markdown = true; return this; }
    internal JsonObject Json() => Object(text, markdown);
    internal static JsonObject Object(string text, bool markdown) => new() { ["type"] = markdown ? "mrkdwn" : "plain_text", ["text"] = text };

    /// <summary>Text from users, safe inside a <see cref="Markdown"/> text: it cannot add links or mention the channel.</summary>
    public static string Escape(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}

public sealed class SlackSection
{
    readonly List<SlackText> fields = [];
    SlackText? text;
    JsonObject? accessory;

    public SlackText Text(string value) => text = new(value);
    /// <summary>One of up to ten short texts, shown in two columns.</summary>
    public SlackText Field(string value) { var field = new SlackText(value); fields.Add(field); return field; }
    /// <summary>An image beside the text.</summary>
    public SlackSection Image(string url, string altText) { accessory = new() { ["type"] = "image", ["image_url"] = url, ["alt_text"] = altText }; return this; }

    internal JsonObject Json()
    {
        if (text is null && fields.Count == 0) throw new InvalidOperationException("A Slack section needs Text() or Field().");
        var json = new JsonObject { ["type"] = "section" };
        if (text is not null) json["text"] = text.Json();
        if (fields.Count > 0) json["fields"] = new JsonArray([.. fields.Select(f => f.Json())]);
        if (accessory is not null) json["accessory"] = accessory;
        return json;
    }
}

public sealed class SlackContext
{
    readonly List<Func<JsonNode>> elements = [];
    public SlackText Text(string value) { var text = new SlackText(value); elements.Add(text.Json); return text; }
    public SlackContext Image(string url, string altText)
    {
        elements.Add(() => new JsonObject { ["type"] = "image", ["image_url"] = url, ["alt_text"] = altText });
        return this;
    }
    internal JsonObject Json() => new() { ["type"] = "context", ["elements"] = new JsonArray([.. elements.Select(e => e())]) };
}

public sealed class SlackActions
{
    readonly List<SlackButton> buttons = [];
    public SlackButton Button(string text) { var button = new SlackButton(text); buttons.Add(button); return button; }
    internal JsonObject Json() => new() { ["type"] = "actions", ["elements"] = new JsonArray([.. buttons.Select(b => b.Json())]) };
}

/// <summary>A button: a link with <see cref="Url"/>, or an action that Slack posts to your app's Request URL.</summary>
public sealed class SlackButton(string text)
{
    readonly JsonObject json = new() { ["type"] = "button", ["text"] = SlackText.Object(text, false), ["action_id"] = "button_" + Str.Snake(text).Replace(' ', '_') };

    public SlackButton Id(string id) => Set("action_id", id);
    public SlackButton Url(string url) => Set("url", url);
    /// <summary>Sent back with the action, e.g. the id of the record.</summary>
    public SlackButton Value(string value) => Set("value", value);
    public SlackButton Primary() => Set("style", "primary");
    public SlackButton Danger() => Set("style", "danger");
    /// <summary>Ask first, before the action runs.</summary>
    public SlackButton Confirm(string question, string confirm = "Yes", string deny = "No", string title = "Are you sure?") => Set("confirm", new JsonObject
    {
        ["title"] = SlackText.Object(title, false), ["text"] = SlackText.Object(question, false),
        ["confirm"] = SlackText.Object(confirm, false), ["deny"] = SlackText.Object(deny, false),
    });

    SlackButton Set(string key, JsonNode value) { json[key] = value; return this; }
    internal JsonNode Json() => json.DeepClone();
}

/// <summary>
/// "slack": posts with the bot token of config/Services.cs (<c>slack = new { notifications = new { bot_user_oauth_token, channel } }</c>)
/// or of the <see cref="SlackRoute"/>. A route that is an https URL is an incoming webhook.
/// </summary>
internal sealed class SlackChannel(IConfiguration config) : INotificationChannel
{
    public async Task Send(object notifiable, Notification notification)
    {
        var target = (notifiable as INotifiable)?.RouteNotificationFor("slack", notification);
        var message = notification.ToSlack(notifiable);
        var json = message.ToJson();
        if (target is Uri or string && target.ToString()!.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            (await Http.New().Post(target.ToString()!, json)).Throw();
            return;
        }

        var settings = config.GetSection("services:slack:notifications");
        var route = target switch
        {
            null => new SlackRoute(),
            SlackRoute own => own,
            string channel => new SlackRoute(channel),
            _ => throw new InvalidOperationException($"The Slack route of {notifiable.GetType().Name} must be a channel, a webhook URL or a SlackRoute."),
        };
        json["channel"] = First(route.Channel, message.Channel, settings["channel"])
            ?? throw new InvalidOperationException("No Slack channel: return one from RouteNotificationFor(\"slack\"), call To() on the message, or set services.slack.notifications.channel.");
        var token = First(route.Token, settings["bot_user_oauth_token"])
            ?? throw new InvalidOperationException("No Slack token: set services.slack.notifications.bot_user_oauth_token in config/Services.cs.");

        // Slack answers 200 for errors too, with "ok": false.
        var answer = (await Http.WithToken(token).Post("https://slack.com/api/chat.postMessage", json)).Throw().Json();
        if (answer?["ok"]?.GetValue<bool>() != true)
            throw new HttpRequestException($"Slack refused the message: {answer?["error"]?.ToString() ?? "unknown error"}.");
    }

    static string? First(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrEmpty(v));
}
