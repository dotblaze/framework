using System.Text.Json.Nodes;

namespace DotBlaze.Tests;

public class PaidNotice : Notification
{
    public string Channel { get; set; } = "slack";
    public string? To { get; set; }
    public override string[] Via(object notifiable) => [Channel];
    public override SlackMessage ToSlack(object notifiable)
    {
        var message = new SlackMessage().Text("Invoice paid").HeaderBlock("Paid")
            .SectionBlock(b => { b.Text("*Done*").Markdown(); b.Field("No 1000"); })
            .ContextBlock(b => b.Text("Customer 7")).DividerBlock()
            .ActionsBlock(b => b.Button("Send Thanks").Primary().Confirm("Send it?", deny: "Later"));
        return To is null ? message : message.To(To);
    }
    public override VonageMessage ToVonage(object notifiable) => new VonageMessage("Paid ✓").Unicode().ClientReference("42");
}

public class SlackTeam : INotifiable
{
    public object? Route { get; init; }
    public object? RouteNotificationFor(string channel, Notification? notification = null) => Route;
}

/// <summary>The mail, Slack, and SMS services DotBlaze calls over HTTP, with <see cref="Http.Fake"/> in their place.</summary>
[Collection("database")]
public class ApiChannelsTest
{
    static readonly MailRecipients Ali = new([new("ali@example.test", "Ali, \"A\"")], [new("cc@example.test")], [new("bcc@example.test")]);

    static MailMessage Message() => new MailMessage().Subject("Héllo").Html("<b>Hi</b>").Text("Hi").ReplyTo("reply@example.test").Tag("orders").Metadata("order_id", 7)
        .Header("List-Unsubscribe", "<https://example.test/u>").AttachData([1, 2, 3], "data.bin", "application/x-data");

    static Task Send(string mailer, MailMessage? message = null) => Facade.Resolve<IMailer>().SendMessage(message ?? Message(), Ali, mailer);

    static async Task<TestApp> App(params (string Key, string? Value)[] settings) => await TestApp.Create(settings.ToDictionary(s => s.Key, s => s.Value));

    [Fact]
    public async Task Postmark()
    {
        var app = await App(("services:postmark:key", "pm-key"), ("mail:mailers:news:transport", "postmark"), ("mail:mailers:news:message_stream_id", "broadcast"));
        await app.Run(async () =>
        {
            var http = Http.Fake(new() { ["api.postmarkapp.com/*"] = Http.Response(new { ErrorCode = 0 }) });
            await Send("news");
            var request = Assert.Single(http.Sent);
            Assert.Equal(("https://api.postmarkapp.com/email", "pm-key"), (request.Url, request.Headers["X-Postmark-Server-Token"]));
            var body = JsonNode.Parse(request.Body)!;
            Assert.Equal("\"Ali, \\\"A\\\"\" <ali@example.test>", body["To"]!.ToString());
            Assert.Equal(("cc@example.test", "bcc@example.test", "reply@example.test"), (body["Cc"]!.ToString(), body["Bcc"]!.ToString(), body["ReplyTo"]!.ToString()));
            Assert.Equal(("Héllo", "<b>Hi</b>", "Hi", "orders", "broadcast"), (body["Subject"]!.ToString(), body["HtmlBody"]!.ToString(), body["TextBody"]!.ToString(), body["Tag"]!.ToString(), body["MessageStream"]!.ToString()));
            Assert.Equal("""{"order_id":"7"}""", body["Metadata"]!.ToJsonString());
            Assert.Equal("List-Unsubscribe", Assert.Single(body["Headers"]!.AsArray())!["Name"]!.ToString());
            Assert.Equal("""{"Name":"data.bin","Content":"AQID","ContentType":"application/x-data"}""", Assert.Single(body["Attachments"]!.AsArray())!.ToJsonString());
            await Assert.ThrowsAsync<InvalidOperationException>(() => Send("news", Message().Tag("second")));
        });
    }

    [Fact]
    public async Task Resend()
    {
        var app = await App(("services:resend:key", "re-key"));
        await app.Run(async () =>
        {
            var http = Http.Fake(new() { ["api.resend.com/*"] = Http.Sequence().Push(new { id = "1" }).Push(new { message = "Invalid from" }, 422) });
            await Send("resend");
            var request = Assert.Single(http.Sent);
            Assert.Equal("Bearer re-key", request.Headers["Authorization"]);
            var body = JsonNode.Parse(request.Body)!;
            Assert.Equal("\"TestApp\" <hello@example.test>", body["from"]!.ToString());
            Assert.Equal("bcc@example.test", Assert.Single(body["bcc"]!.AsArray())!.ToString());
            Assert.Equal("""{"List-Unsubscribe":"<https://example.test/u>"}""", JsonNode.Parse(body["headers"]!.ToJsonString())!.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            Assert.Equal("""[{"name":"order_id","value":"7"}]""", body["tags"]!.ToJsonString());
            Assert.Equal("AQID", body["attachments"]![0]!["content"]!.ToString());
            Assert.Contains("Invalid from", (await Assert.ThrowsAsync<HttpRequestException>(() => Send("resend"))).Message);
        });
    }

    [Fact]
    public async Task Mailgun_gets_the_raw_message_without_bcc_tags_and_metadata()
    {
        var app = await App(("services:mailgun:domain", "mg.example.test"), ("services:mailgun:secret", "mg-key"), ("services:mailgun:endpoint", "api.eu.mailgun.net"));
        await app.Run(async () =>
        {
            var http = Http.Fake();
            await Send("mailgun", Message().Tag("second"));
            var request = Assert.Single(http.Sent);
            Assert.Equal("https://api.eu.mailgun.net/v3/mg.example.test/messages.mime", request.Url);
            Assert.Equal("Basic " + Convert.ToBase64String("api:mg-key"u8), request.Headers["Authorization"]);
            Assert.Contains("ali@example.test,cc@example.test,bcc@example.test", request.Body);
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(request.Body, "name=\"?o:tag"));
            Assert.Contains("v:order_id", request.Body);
            var mime = request.Body[request.Body.IndexOf("message.mime", StringComparison.Ordinal)..];
            Assert.Contains("List-Unsubscribe", mime);
            Assert.DoesNotContain("bcc@example.test", mime);
            Assert.DoesNotContain("X-Tag", mime);
            Assert.DoesNotContain("X-Metadata", mime);
        });
    }

    [Fact]
    public async Task Missing_keys_line_breaks_and_the_apps_own_transport()
    {
        var app = await TestApp.Create(configure: s => s.AddMailTransport<OwnTransport>("resend"));
        await app.Run(async () =>
        {
            Assert.Contains("services.postmark.key", (await Assert.ThrowsAsync<InvalidOperationException>(() => Send("postmark"))).Message);
            Assert.Contains("DotBlaze.Aws", (await Assert.ThrowsAsync<InvalidOperationException>(() => Send("ses"))).Message);
            await Assert.ThrowsAsync<NotSupportedException>(() => Send("resend"));   // the app registered its own
            Assert.Throws<ArgumentException>(() => new MailMessage().Header("X-A", "b\r\nBcc: evil@example.test"));
            Assert.Throws<ArgumentException>(() => new MailMessage().Metadata("a b", "c"));
        });
    }

    sealed class OwnTransport : IMailTransport
    {
        public Task Send(MimeKit.MimeMessage message, CancellationToken cancellation) => throw new NotSupportedException("own");
    }

    [Fact]
    public async Task Failover_uses_the_next_mailer_and_leaves_the_broken_one_alone_for_a_while()
    {
        var app = await App(("services:postmark:key", "a"), ("services:resend:key", "b"),
            ("mail:mailers:safe:transport", "failover"), ("mail:mailers:safe:mailers:0", "postmark"), ("mail:mailers:safe:mailers:1", "resend"), ("mail:mailers:safe:retry_after", "60"),
            ("mail:mailers:nested:transport", "failover"), ("mail:mailers:nested:mailers:0", "safe"), ("mail:mailers:empty:transport", "failover"));
        await app.Run(async () =>
        {
            var http = Http.Fake(new() { ["api.postmarkapp.com/*"] = Http.Sequence().PushStatus(500).PushStatus(200), ["api.resend.com/*"] = Http.Sequence().PushStatus(200).PushStatus(200).PushStatus(500) });
            string Hosts() => string.Join(" ", http.Sent.Select(r => new Uri(r.Url).Host.Split('.')[1]));
            await Send("safe");
            Assert.Equal("postmarkapp resend", Hosts());
            await Send("safe");
            Assert.Equal("postmarkapp resend resend", Hosts());   // postmark is resting
            await Send("safe");
            Assert.Equal("postmarkapp resend resend resend postmarkapp", Hosts());   // the last resort is tried anyway
            await Assert.ThrowsAsync<AggregateException>(() => Send("nested"));
            Assert.Contains("list of mailers", (await Assert.ThrowsAsync<InvalidOperationException>(() => Send("empty"))).Message);
        });
    }

    [Fact]
    public async Task Round_robin_takes_turns()
    {
        var app = await App(("services:postmark:key", "a"), ("services:resend:key", "b"),
            ("mail:mailers:both:transport", "roundrobin"), ("mail:mailers:both:mailers:0", "postmark"), ("mail:mailers:both:mailers:1", "resend"));
        await app.Run(async () =>
        {
            var http = Http.Fake();
            for (var i = 0; i < 4; i++) await Send("both");
            Assert.Equal(2, http.Sent.Count(r => r.Url.Contains("postmark")));
            Assert.NotEqual(http.Sent[0].Url, http.Sent[1].Url);
        });
    }

    [Fact]
    public async Task Slack_posts_with_the_bot_token_or_to_a_webhook()
    {
        var app = await App(("services:slack:notifications:bot_user_oauth_token", "xoxb-1"), ("services:slack:notifications:channel", "#default"));
        await app.Run(async () =>
        {
            var http = Http.Fake(new() { ["slack.com/*"] = Http.Response(new { ok = true }), ["hooks.slack.com/*"] = Http.Response("ok") });
            async Task<(JsonNode Body, RecordedRequest Request)> Notify(object? route, string? to = null)
            {
                await new SlackTeam { Route = route }.Notify(new PaidNotice { To = to });
                return (JsonNode.Parse(http.Sent[^1].Body)!, http.Sent[^1]);
            }

            var (body, request) = await Notify(null);
            Assert.Equal(("https://slack.com/api/chat.postMessage", "Bearer xoxb-1", "#default"), (request.Url, request.Headers["Authorization"], body["channel"]!.ToString()));
            Assert.Equal(["header", "section", "context", "divider", "actions"], body["blocks"]!.AsArray().Select(b => b!["type"]!.ToString()));
            Assert.Equal("mrkdwn", body["blocks"]![1]!["text"]!["type"]!.ToString());
            Assert.Equal("plain_text", body["blocks"]![1]!["fields"]![0]!["type"]!.ToString());
            var button = body["blocks"]![4]!["elements"]![0]!;
            Assert.Equal(("button_send_thanks", "primary", "Later"), (button["action_id"]!.ToString(), button["style"]!.ToString(), button["confirm"]!["deny"]!["text"]!.ToString()));

            Assert.Equal("#message", (await Notify(null, "#message")).Body["channel"]!.ToString());
            Assert.Equal("#route", (await Notify("#route", "#message")).Body["channel"]!.ToString());
            (body, request) = await Notify(new SlackRoute("#theirs", "xoxb-2"));
            Assert.Equal(("#theirs", "Bearer xoxb-2"), (body["channel"]!.ToString(), request.Headers["Authorization"]));
            (body, request) = await Notify("https://hooks.slack.com/services/x");
            Assert.False(request.Headers.ContainsKey("Authorization"));
            Assert.Null(body["channel"]);

            Http.Fake(new() { ["slack.com/*"] = Http.Response(new { ok = false, error = "channel_not_found" }) });
            var error = await Assert.ThrowsAsync<HttpRequestException>(() => new SlackTeam().Notify(new PaidNotice()));
            Assert.Contains("channel_not_found", error.Message);
        });
    }

    [Fact]
    public void Slack_templates_escapes_and_empty_messages()
    {
        var message = new SlackMessage().UsingBlockKitTemplate("""{"blocks":[{"type":"divider"}]}""");
        Assert.Equal("""{"blocks":[{"type":"divider"}]}""", message.ToJson().ToJsonString());
        Assert.StartsWith("https://app.slack.com/block-kit-builder#%7B%22blocks", message.PreviewUrl());
        Assert.Equal("&lt;!channel&gt; &amp;", SlackText.Escape("<!channel> &"));
        Assert.Throws<InvalidOperationException>(() => new SlackMessage().ToJson());
        Assert.Throws<ArgumentException>(() => new SlackMessage().UsingBlockKitTemplate("{}"));
    }

    [Fact]
    public async Task Vonage_sends_sms_and_reports_a_refused_part()
    {
        var app = await App(("services:vonage:key", "k"), ("services:vonage:secret", "s"), ("services:vonage:sms_from", "DotBlaze"));
        await app.Run(async () =>
        {
            var http = Http.Fake(new() { ["rest.nexmo.com/*"] = Http.Sequence()
                .Push(new { messages = new[] { new { status = "0" } } }).Push(new Dictionary<string, object> { ["messages"] = new[] { new Dictionary<string, string> { ["status"] = "0" }, new() { ["status"] = "9", ["error-text"] = "Partner quota exceeded" } } }) });
            await Notification.Route("vonage", "+6281234").Notify(new PaidNotice { Channel = "vonage" });
            Assert.Equal("api_key=k&api_secret=s&from=DotBlaze&to=6281234&text=Paid+%E2%9C%93&type=unicode&client-ref=42", Assert.Single(http.Sent).Body);
            Assert.Contains("Partner quota exceeded", (await Assert.ThrowsAsync<HttpRequestException>(() => Notification.Route("vonage", "1").Notify(new PaidNotice { Channel = "vonage" }))).Message);
            await new SlackTeam().Notify(new PaidNotice { Channel = "vonage" });   // no number: skipped
            Assert.Equal(2, http.Sent.Count);
        });
    }
}
