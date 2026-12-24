using System.Net;
using System.Text;

namespace DotBlaze;

/// <summary>A mail recipient or sender.</summary>
public sealed record MailAddress(string Address, string? Name = null)
{
    /// <summary>
    /// Recipients from a string, a <see cref="MailAddress"/>, any object with an Email (and optional Name) property
    /// such as the User model, or a list of those.
    /// </summary>
    public static List<MailAddress> From(object? value) => value switch
    {
        null => [],
        string s => [new MailAddress(s)],
        MailAddress a => [a],
        System.Collections.IEnumerable many => many.Cast<object?>().SelectMany(From).ToList(),
        _ => [FromObject(value)],
    };

    static MailAddress FromObject(object value)
    {
        var type = value.GetType();
        var email = type.GetProperty("Email")?.GetValue(value) as string
            ?? throw new ArgumentException($"{type.Name} has no Email property; pass an address string instead.");
        return new MailAddress(email, type.GetProperty("Name")?.GetValue(value) as string);
    }

    public override string ToString() => Name is { Length: > 0 } ? $"{Name} <{Address}>" : Address;
}

public sealed record MailAttachment(string Name, byte[]? Data, string? Path, string? ContentType);

/// <summary>
/// The content of an email, built fluently. Used by <see cref="Mailable.Build"/> and <see cref="Notification.ToMail"/>.
/// The body is a Razor view (<see cref="View"/>), raw HTML/text, or lines and a button rendered with the built-in template.
/// </summary>
public sealed class MailMessage
{
    internal string? SubjectText { get; private set; }
    internal string? GreetingText { get; private set; }
    internal string? SalutationText { get; private set; }
    internal List<(string? Text, string? ActionText, string? ActionUrl)> Parts { get; } = [];
    internal string? ViewName { get; private set; }
    internal object? ViewModel { get; private set; }
    internal string? HtmlBody { get; private set; }
    internal string? TextBody { get; private set; }
    internal bool IsError { get; private set; }
    internal MailAddress? FromAddress { get; private set; }
    internal List<MailAddress> ToList { get; } = [];
    internal List<MailAddress> CcList { get; } = [];
    internal List<MailAddress> BccList { get; } = [];
    internal List<MailAddress> ReplyToList { get; } = [];
    internal List<MailAttachment> Attachments { get; } = [];
    internal string? MailerName { get; private set; }
    internal List<(string Name, string Value)> HeaderList { get; } = [];
    internal List<string> TagList { get; } = [];
    internal Dictionary<string, string> MetadataList { get; } = [];

    public MailMessage Subject(string subject) { SubjectText = subject; return this; }
    public MailMessage Greeting(string greeting) { GreetingText = greeting; return this; }
    public MailMessage Line(string line) { Parts.Add((line, null, null)); return this; }
    /// <summary>A button. Lines added after it appear below the button.</summary>
    public MailMessage Action(string text, string url) { Parts.Add((null, text, url)); return this; }
    public MailMessage Salutation(string salutation) { SalutationText = salutation; return this; }
    /// <summary>Show the button in red (e.g. for a failed payment).</summary>
    public MailMessage Error() { IsError = true; return this; }

    /// <summary>Render a view (e.g. "mail/welcome" → resources/views/mail/welcome.blade.html or .blade.html) as the HTML body.</summary>
    public MailMessage View(string name, object? model = null) { ViewName = name; ViewModel = model; return this; }
    public MailMessage Html(string html) { HtmlBody = html; return this; }
    public MailMessage Text(string text) { TextBody = text; return this; }

    /// <summary>
    /// Render a <see cref="BladeTemplate"/> from a string (one stored in the database, say) as the HTML body, and the
    /// optional subject template as plain text. Templates run in a sandbox, so users may edit them.
    /// </summary>
    public MailMessage Template(string body, object? data = null, string? subject = null)
    {
        HtmlBody = BladeTemplate.Compile(body).Render(data);
        if (subject != null) SubjectText = BladeTemplate.Compile(subject).RenderText(data);
        return this;
    }

    public MailMessage From(string address, string? name = null) { FromAddress = new(address, name); return this; }
    public MailMessage To(object recipients) { ToList.AddRange(MailAddress.From(recipients)); return this; }
    public MailMessage Cc(object recipients) { CcList.AddRange(MailAddress.From(recipients)); return this; }
    public MailMessage Bcc(object recipients) { BccList.AddRange(MailAddress.From(recipients)); return this; }
    public MailMessage ReplyTo(string address, string? name = null) { ReplyToList.Add(new(address, name)); return this; }
    /// <summary>Send through another mailer from config/Mail.cs.</summary>
    public MailMessage Mailer(string name) { MailerName = name; return this; }

    /// <summary>Add a header, e.g. <c>Header("List-Unsubscribe", "&lt;https://...&gt;")</c>.</summary>
    public MailMessage Header(string name, string value) { HeaderList.Add((name, OneLine(value))); return this; }
    /// <summary>Label the message for the mail provider's statistics (Postmark takes one tag, Mailgun several).</summary>
    public MailMessage Tag(string tag) { TagList.Add(OneLine(tag)); return this; }
    /// <summary>A key and value the provider stores with the message. Resend and SES call these tags.</summary>
    public MailMessage Metadata(string key, object value)
    {
        if (key.Length == 0 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) throw new ArgumentException("A metadata key has only letters, digits, \"_\" and \"-\".", nameof(key));
        MetadataList[key] = OneLine(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "");
        return this;
    }

    static string OneLine(string value) => value.AsSpan().ContainsAny('\r', '\n') ? throw new ArgumentException("A mail header cannot contain a line break.") : value;

    public MailMessage Attach(string path, string? name = null, string? contentType = null)
    {
        Attachments.Add(new(name ?? System.IO.Path.GetFileName(path), null, path, contentType));
        return this;
    }

    public MailMessage AttachData(byte[] data, string name, string? contentType = null)
    {
        Attachments.Add(new(name, data, null, contentType));
        return this;
    }

    /// <summary>Plain text of the lines (for assertions and the text part of the email).</summary>
    public string RenderText(string appName)
    {
        if (TextBody is not null) return TextBody;
        var sb = new StringBuilder();
        sb.AppendLine(GreetingText ?? (IsError ? "Whoops!" : "Hello!")).AppendLine();
        foreach (var (text, actionText, url) in Parts)
            sb.AppendLine(text ?? $"{actionText}: {url}").AppendLine();
        sb.AppendLine(SalutationText ?? $"Regards,\n{appName}");
        return sb.ToString();
    }

    internal string RenderHtml(string appName)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var color = IsError ? "#dc2626" : "#111827";
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"></head>")
          .Append("<body style=\"margin:0;padding:24px;background:#f3f4f6;font-family:-apple-system,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:#374151;\">")
          .Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\"><tr><td align=\"center\">")
          .Append($"<p style=\"font-size:18px;font-weight:bold;color:#111827;\">{E(appName)}</p>")
          .Append("<table role=\"presentation\" width=\"100%\" style=\"max-width:570px;background:#ffffff;border-radius:8px;\" cellpadding=\"32\" cellspacing=\"0\"><tr><td>")
          .Append($"<h1 style=\"font-size:18px;color:#111827;margin-top:0;\">{E(GreetingText ?? (IsError ? "Whoops!" : "Hello!"))}</h1>");
        foreach (var (text, actionText, url) in Parts)
        {
            if (text is not null) sb.Append($"<p style=\"font-size:16px;line-height:1.5;\">{E(text)}</p>");
            else sb.Append("<p style=\"text-align:center;margin:24px 0;\">")
                .Append($"<a href=\"{E(url!)}\" style=\"display:inline-block;background:{color};color:#ffffff;text-decoration:none;padding:10px 18px;border-radius:6px;\">{E(actionText!)}</a></p>");
        }
        sb.Append($"<p style=\"font-size:16px;line-height:1.5;\">{E(SalutationText ?? "Regards,").Replace("\n", "<br>")}");
        if (SalutationText is null) sb.Append($"<br>{E(appName)}");
        sb.Append("</p>");

        foreach (var (_, actionText, url) in Parts.Where(p => p.ActionUrl is not null))
            sb.Append($"<p style=\"font-size:12px;color:#6b7280;border-top:1px solid #e5e7eb;padding-top:16px;\">If you're having trouble clicking the \"{E(actionText!)}\" button, copy and paste the URL below into your web browser: <span style=\"word-break:break-all;\">{E(url!)}</span></p>");

        sb.Append("</td></tr></table></td></tr></table></body></html>");
        return sb.ToString();
    }
}
