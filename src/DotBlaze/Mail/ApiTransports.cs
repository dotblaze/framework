using System.Collections.Concurrent;
using System.Net.Http.Headers;
using MimeKit;

namespace DotBlaze;

/// <summary>What the mail APIs need from a message: headers they take as fields, and the ones that stay headers.</summary>
public static class MailPayload
{
    internal const string TagHeader = "X-Tag", MetadataPrefix = "X-Metadata-";

    static readonly HashSet<string> Fields = new(StringComparer.OrdinalIgnoreCase)
    {
        "From", "Sender", "To", "Cc", "Bcc", "Reply-To", "Subject", "Date", "Message-Id", "MIME-Version", TagHeader,
    };

    public static List<string> Tags(MimeMessage message) =>
        [.. message.Headers.Where(h => h.Field.Equals(TagHeader, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value)];

    public static Dictionary<string, string> Metadata(MimeMessage message) => message.Headers
        .Where(h => h.Field.StartsWith(MetadataPrefix, StringComparison.OrdinalIgnoreCase))
        .ToDictionary(h => h.Field[MetadataPrefix.Length..], h => h.Value);

    /// <summary>The headers a mail class added itself.</summary>
    internal static List<Header> Custom(MimeMessage message) => [.. message.Headers.Where(h => !Fields.Contains(h.Field)
        && !h.Field.StartsWith("Content-", StringComparison.OrdinalIgnoreCase) && !h.Field.StartsWith(MetadataPrefix, StringComparison.OrdinalIgnoreCase))];

    /// <summary>Every address the message goes to, including Bcc.</summary>
    public static List<string> Recipients(MimeMessage message) =>
        [.. message.To.Mailboxes.Concat(message.Cc.Mailboxes).Concat(message.Bcc.Mailboxes).Select(m => m.Address).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The raw message without the Bcc header (its addresses must not reach the other recipients), tags and metadata.</summary>
    public static async Task<byte[]> Raw(MimeMessage message, CancellationToken cancellation = default)
    {
        var format = FormatOptions.Default.Clone();
        format.NewLineFormat = NewLineFormat.Dos;
        format.HiddenHeaders.Add(HeaderId.Bcc);
        var hidden = message.Headers.Where(h => h.Field.Equals(TagHeader, StringComparison.OrdinalIgnoreCase)
            || h.Field.StartsWith(MetadataPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
        // HiddenHeaders only knows MimeKit's own header names, so the others are taken out while writing.
        foreach (var header in hidden) message.Headers.Remove(header);
        try
        {
            using var stream = new MemoryStream();
            await message.WriteToAsync(format, stream, cancellation);
            return stream.ToArray();
        }
        finally { foreach (var header in hidden) message.Headers.Add(header); }
    }

    internal static List<string> Addresses(InternetAddressList list) => [.. list.Mailboxes.Select(Address)];

    // Not MimeKit's own text, which encodes names for a header; the APIs take UTF-8.
    internal static string Address(MailboxAddress mailbox) => string.IsNullOrEmpty(mailbox.Name) ? mailbox.Address
        : $"\"{mailbox.Name.Replace("\\", "\\\\").Replace("\"", "\\\"")}\" <{mailbox.Address}>";

    internal static async Task<List<(string Name, string Type, string? ContentId, string Base64)>> Attachments(MimeMessage message, CancellationToken cancellation)
    {
        var result = new List<(string, string, string?, string)>();
        foreach (var entity in message.Attachments)
        {
            using var content = new MemoryStream();
            if (entity is MessagePart { Message: { } attached }) await attached.WriteToAsync(content, cancellation);
            else if (entity is MimePart { Content: { } body }) await body.DecodeToAsync(content, cancellation);
            result.Add((entity.ContentDisposition?.FileName ?? entity.ContentType.Name ?? "attachment", entity.ContentType.MimeType,
                entity.ContentId, Convert.ToBase64String(content.ToArray())));
        }
        return result;
    }
}

/// <summary>Creates the transport of a mailer, for packages whose transport reads its own keys; registered as a keyed service.</summary>
public interface IMailTransportFactory
{
    IMailTransport Create(MailerSettings settings);
}

/// <summary>The keys of a mailer: from the mailer itself in config/Mail.cs, or else from the service in config/Services.cs.</summary>
public sealed class MailerSettings(string mailer, IConfigurationSection section, IConfigurationSection service)
{
    public string Mailer => mailer;
    public string? this[string key] => section[key] is { Length: > 0 } own ? own : service[key] is { Length: > 0 } shared ? shared : null;

    public string Required(string key) => this[key]
        ?? throw new InvalidOperationException($"Mailer '{mailer}' needs \"{key}\": set {service.Path.Replace(":", ".")}.{key} in config/Services.cs.");

    internal PendingRequest Request() => Http.AcceptJson().Timeout(int.TryParse(this["timeout"], out var seconds) && seconds > 0 ? seconds : 30);
}

/// <summary>Postmark's API. Keys: key, message_stream_id.</summary>
internal sealed class PostmarkTransport(MailerSettings settings) : IMailTransport
{
    public async Task Send(MimeMessage message, CancellationToken cancellation)
    {
        var tags = MailPayload.Tags(message);
        if (tags.Count > 1) throw new InvalidOperationException("Postmark allows one tag per message.");
        static string? Join(InternetAddressList list) => list.Count == 0 ? null : string.Join(", ", MailPayload.Addresses(list));
        var response = await settings.Request().WithHeaders(new Dictionary<string, object?> { ["X-Postmark-Server-Token"] = settings.Required("key") })
            .Post("https://api.postmarkapp.com/email", WithoutNulls(new Dictionary<string, object?>
            {
                ["From"] = Join(message.From), ["To"] = Join(message.To), ["Cc"] = Join(message.Cc), ["Bcc"] = Join(message.Bcc),
                ["ReplyTo"] = Join(message.ReplyTo), ["Subject"] = message.Subject, ["HtmlBody"] = message.HtmlBody, ["TextBody"] = message.TextBody,
                ["Tag"] = tags.FirstOrDefault(),
                ["Metadata"] = MailPayload.Metadata(message),
                ["MessageStream"] = settings["message_stream_id"],
                ["Headers"] = MailPayload.Custom(message).Select(h => new Dictionary<string, string> { ["Name"] = h.Field, ["Value"] = h.Value }),
                ["Attachments"] = (await MailPayload.Attachments(message, cancellation)).Select(a => new Dictionary<string, string?>
                {
                    ["Name"] = a.Name, ["Content"] = a.Base64, ["ContentType"] = a.Type, ["ContentID"] = a.ContentId is null ? null : "cid:" + a.ContentId,
                }).Select(WithoutNulls),
            }));
        response.Throw();
    }

    static Dictionary<string, T?> WithoutNulls<T>(Dictionary<string, T?> fields) where T : class =>
        fields.Where(f => f.Value is not null).ToDictionary(f => f.Key, f => f.Value);
}

/// <summary>Resend's API. Key: key.</summary>
internal sealed class ResendTransport(MailerSettings settings) : IMailTransport
{
    public async Task Send(MimeMessage message, CancellationToken cancellation)
    {
        var body = new Dictionary<string, object?>
        {
            ["from"] = MailPayload.Addresses(message.From).First(), ["to"] = MailPayload.Addresses(message.To), ["subject"] = message.Subject,
        };
        void Add(string key, object? value, bool present) { if (present) body[key] = value; }
        Add("cc", MailPayload.Addresses(message.Cc), message.Cc.Count > 0);
        Add("bcc", MailPayload.Addresses(message.Bcc), message.Bcc.Count > 0);
        Add("reply_to", MailPayload.Addresses(message.ReplyTo), message.ReplyTo.Count > 0);
        Add("html", message.HtmlBody, message.HtmlBody is not null);
        Add("text", message.TextBody, message.TextBody is not null);
        var headers = MailPayload.Custom(message);
        Add("headers", headers.GroupBy(h => h.Field).ToDictionary(g => g.Key, g => g.Last().Value), headers.Count > 0);
        var metadata = MailPayload.Metadata(message);
        Add("tags", metadata.Select(m => new { name = m.Key, value = m.Value }), metadata.Count > 0);
        var files = await MailPayload.Attachments(message, cancellation);
        Add("attachments", files.Select(a => new { filename = a.Name, content = a.Base64, content_type = a.Type }), files.Count > 0);
        (await settings.Request().WithToken(settings.Required("key")).Post("https://api.resend.com/emails", body)).Throw();
    }
}

/// <summary>Mailgun's API, which takes the raw message. Keys: domain, secret, endpoint (api.eu.mailgun.net for the EU).</summary>
internal sealed class MailgunTransport(MailerSettings settings) : IMailTransport
{
    public async Task Send(MimeMessage message, CancellationToken cancellation)
    {
        var form = new MultipartFormDataContent { { new StringContent(string.Join(",", MailPayload.Recipients(message))), "to" } };
        foreach (var tag in MailPayload.Tags(message)) form.Add(new StringContent(tag), "o:tag");
        foreach (var (key, value) in MailPayload.Metadata(message)) form.Add(new StringContent(value), $"v:{key}");
        var raw = new ByteArrayContent(await MailPayload.Raw(message, cancellation));
        raw.Headers.ContentType = new MediaTypeHeaderValue("message/rfc822");
        form.Add(raw, "message", "message.mime");
        (await settings.Request().WithBasicAuth("api", settings.Required("secret"))
            .Post($"{settings["scheme"] ?? "https"}://{settings["endpoint"] ?? "api.mailgun.net"}/v3/{Uri.EscapeDataString(settings.Required("domain"))}/messages.mime", form)).Throw();
    }
}

/// <summary>Which mailers failed recently, and whose turn it is; shared by all requests.</summary>
internal sealed class MailerRotation
{
    readonly ConcurrentDictionary<string, DateTimeOffset> down = new();
    readonly ConcurrentDictionary<string, int> turns = new();

    /// <summary>The mailers in the order to try them: working ones first. A failed mailer moves to the end until retry_after is over.</summary>
    public IEnumerable<string> Order(string mailer, string[] mailers, bool rotate)
    {
        var first = rotate ? turns.AddOrUpdate(mailer, _ => Random.Shared.Next(mailers.Length), (_, turn) => (turn + 1) % mailers.Length) : 0;
        return mailers.Select((_, i) => mailers[(first + i) % mailers.Length]).ToList()
            .OrderBy(name => down.TryGetValue(Key(mailer, name), out var until) && until > Date.UtcNow ? 1 : 0);
    }

    public void Failed(string mailer, string name, int retryAfterSeconds) => down[Key(mailer, name)] = Date.UtcNow.AddSeconds(retryAfterSeconds);
    public void Worked(string mailer, string name) => down.TryRemove(Key(mailer, name), out _);
    static string Key(string mailer, string name) => $"{mailer}\n{name}";
}

/// <summary>"failover" tries its mailers in order until one accepts the message; "roundrobin" starts with the next one each time.</summary>
internal sealed class FallbackTransport(string mailer, string[] mailers, bool rotate, int retryAfter, MailerRotation rotation, Func<string, IMailTransport> transport, ILogger log) : IMailTransport
{
    public async Task Send(MimeMessage message, CancellationToken cancellation)
    {
        var errors = new List<Exception>();
        foreach (var name in rotation.Order(mailer, mailers, rotate))
        {
            try
            {
                await transport(name).Send(message, cancellation);
                rotation.Worked(mailer, name);
                return;
            }
            catch (Exception e) when (!cancellation.IsCancellationRequested)
            {
                log.LogError(e, "Mailer [{Mailer}] could not send a message; trying the next one of [{Group}]", name, mailer);
                rotation.Failed(mailer, name, retryAfter);
                errors.Add(e);
            }
        }
        throw new AggregateException($"No mailer of '{mailer}' could send the message.", errors);
    }
}
