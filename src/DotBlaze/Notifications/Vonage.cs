namespace DotBlaze;

/// <summary>A text message (SMS) sent with Vonage: <c>new VonageMessage("Your code is 1234")</c>.</summary>
public sealed class VonageMessage(string content = "")
{
    internal string Body { get; private set; } = content;
    internal string? Sender { get; private set; }
    internal string? Reference { get; private set; }
    internal bool IsUnicode { get; private set; }

    public VonageMessage Content(string content) { Body = content; return this; }
    /// <summary>The number or name it comes from, instead of <c>services.vonage.sms_from</c>.</summary>
    public VonageMessage From(string from) { Sender = from; return this; }
    /// <summary>Needed for characters outside the SMS alphabet, such as emoji and most non-Latin scripts. Messages then hold 70 characters per part.</summary>
    public VonageMessage Unicode() { IsUnicode = true; return this; }
    /// <summary>Up to 40 characters that Vonage repeats in its reports.</summary>
    public VonageMessage ClientReference(string reference) { Reference = reference; return this; }
}

/// <summary>"vonage": SMS through Vonage. Config: <c>vonage = new { key, secret, sms_from }</c> in config/Services.cs.</summary>
internal sealed class VonageChannel(IConfiguration config) : INotificationChannel
{
    public async Task Send(object notifiable, Notification notification)
    {
        // Like the mail channel: a notifiable without a number is skipped.
        if ((notifiable as INotifiable)?.RouteNotificationFor("vonage", notification)?.ToString() is not { Length: > 0 } to) return;
        var message = notification.ToVonage(notifiable);
        if (message.Reference is { Length: > 40 }) throw new InvalidOperationException("A Vonage client reference has at most 40 characters.");

        string Setting(string key) => config[$"services:vonage:{key}"] is { Length: > 0 } value ? value
            : throw new InvalidOperationException($"The vonage channel needs services.vonage.{key} in config/Services.cs.");
        var fields = new Dictionary<string, object?>
        {
            ["api_key"] = Setting("key"), ["api_secret"] = Setting("secret"), ["from"] = message.Sender ?? Setting("sms_from"),
            ["to"] = to.TrimStart('+'), ["text"] = message.Body, ["type"] = message.IsUnicode ? "unicode" : "text",
        };
        if (message.Reference is not null) fields["client-ref"] = message.Reference;

        // Vonage answers 200 for errors too; every part of a long message has its own status.
        var answer = (await Http.AsForm().Post("https://rest.nexmo.com/sms/json", fields)).Throw().Json();
        var parts = answer?["messages"]?.AsArray();
        if (parts is null or { Count: 0 }) throw new HttpRequestException("Vonage sent an unexpected answer.");
        if (parts.FirstOrDefault(p => p?["status"]?.ToString() != "0") is { } failed)
            throw new HttpRequestException($"Vonage refused the message: {failed["error-text"]?.ToString() ?? "unknown error"} (status {failed["status"]}).");
    }
}
