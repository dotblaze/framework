using System.Text.Json;
using System.Text.RegularExpressions;
using MailKit.Security;
using MimeKit;

namespace DotBlaze;

/// <summary>
/// An email class (Laravel's Mailable). Data goes in public properties so a queued mailable can be serialized,
/// like a <see cref="Job"/>; models in properties are stored as ids and re-fetched. Add <see cref="IShouldQueue"/>
/// to always send it through the queue.
/// </summary>
public abstract class Mailable
{
    public abstract MailMessage Build();
}

public interface IMailer
{
    /// <summary>Send now, or queue it if the mailable is <see cref="IShouldQueue"/>.</summary>
    Task Send(Mailable mailable, MailRecipients recipients, string? mailer = null);
    Task Queue(Mailable mailable, MailRecipients recipients, string? mailer = null, string? queue = null, TimeSpan? delay = null);
    /// <summary>Send a message without a mailable class (used by the notification mail channel).</summary>
    Task SendMessage(MailMessage message, MailRecipients recipients, string? mailer = null);
}

public sealed record MailRecipients(List<MailAddress> To, List<MailAddress> Cc, List<MailAddress> Bcc)
{
    public static MailRecipients None => new([], [], []);
}

/// <summary>Laravel-style Mail facade: <c>await Mail.To(user).Send(new WelcomeMail { User = user })</c>.</summary>
public static class Mail
{
    public static PendingMail To(object recipients) => new PendingMail().To(recipients);
    public static PendingMail Cc(object recipients) => new PendingMail().Cc(recipients);
    public static PendingMail Bcc(object recipients) => new PendingMail().Bcc(recipients);
    /// <summary>Use another mailer from config/Mail.cs, e.g. <c>Mail.Mailer("smtp").To(...)</c>.</summary>
    public static PendingMail Mailer(string name) => new PendingMail().Mailer(name);

    /// <summary>Send a mailable whose recipients are set inside <see cref="Mailable.Build"/>.</summary>
    public static Task Send(Mailable mailable) => new PendingMail().Send(mailable);
    public static Task Queue(Mailable mailable) => new PendingMail().Queue(mailable);

    /// <summary>Record mail instead of sending it. See <see cref="MailFake"/>.</summary>
    public static MailFake Fake()
    {
        var fake = new MailFake();
        Facade.Swap<IMailer>(fake);
        return fake;
    }
}

public sealed class PendingMail
{
    readonly MailRecipients recipients = MailRecipients.None;
    string? mailer;

    public PendingMail To(object value) { recipients.To.AddRange(MailAddress.From(value)); return this; }
    public PendingMail Cc(object value) { recipients.Cc.AddRange(MailAddress.From(value)); return this; }
    public PendingMail Bcc(object value) { recipients.Bcc.AddRange(MailAddress.From(value)); return this; }
    public PendingMail Mailer(string name) { mailer = name; return this; }

    public Task Send(Mailable mailable) => Facade.Resolve<IMailer>().Send(mailable, recipients, mailer);

    public Task Queue(Mailable mailable, string? queue = null) => Facade.Resolve<IMailer>().Queue(mailable, recipients, mailer, queue);

    public Task Later(TimeSpan delay, Mailable mailable, string? queue = null) =>
        Facade.Resolve<IMailer>().Queue(mailable, recipients, mailer, queue, delay);
}

/// <summary>Sends a <see cref="MimeMessage"/>. Built in: smtp, postmark, resend, mailgun, failover, roundrobin, log, array.</summary>
public interface IMailTransport
{
    Task Send(MimeMessage message, CancellationToken cancellation);
}

/// <summary>Mail transport from a separate package or the app (config "transport": name), registered as a keyed service.</summary>
public static class MailServiceCollectionExtensions
{
    public static IServiceCollection AddMailTransport<T>(this IServiceCollection services, string name) where T : class, IMailTransport =>
        services.AddKeyedSingleton<IMailTransport, T>(name);

    /// <summary>A transport that is configured per mailer, such as "ses" from DotBlaze.Aws.</summary>
    public static IServiceCollection AddMailTransportFactory<T>(this IServiceCollection services, string name) where T : class, IMailTransportFactory =>
        services.AddKeyedSingleton<IMailTransportFactory, T>(name);
}

/// <summary>Picks the mailer from config/Mail.cs: <c>new { @default = "smtp", mailers = new { ... }, from = new { ... } }</c>.</summary>
internal sealed class MailManager(IConfiguration config, IServiceProvider services, ArrayTransport array, MailerRotation rotation, ILoggerFactory logs) : IMailer
{
    public async Task Send(Mailable mailable, MailRecipients recipients, string? mailer = null)
    {
        if (mailable is IShouldQueue) await Queue(mailable, recipients, mailer);
        else await Deliver(mailable.Build(), recipients, mailer, mailable.GetType());
    }

    public Task Queue(Mailable mailable, MailRecipients recipients, string? mailer = null, string? queue = null, TimeSpan? delay = null) =>
        DotBlaze.Queue.Push(SendQueuedMailable.For(mailable, recipients, mailer), queue, delay);

    public Task SendMessage(MailMessage message, MailRecipients recipients, string? mailer = null) => Deliver(message, recipients, mailer, null);

    internal async Task Deliver(MailMessage message, MailRecipients recipients, string? mailer, Type? mailableType)
    {
        var mime = await Compose(message, recipients, mailableType);
        var name = message.MailerName ?? mailer;
        await Transport(name).Send(mime, Job.CurrentCancellation);
        Instrumentation.Emit(() => new MailSent(mime, name ?? config["mail:default"] ?? "log", mailableType));
    }

    internal async Task<MimeMessage> Compose(MailMessage message, MailRecipients recipients, Type? mailableType)
    {
        var appName = config["app:name"] ?? "DotBlaze";
        var mime = new MimeMessage();
        var from = message.FromAddress ?? (config["mail:from:address"] is { Length: > 0 } address
            ? new MailAddress(address, config["mail:from:name"] ?? appName)
            : throw new InvalidOperationException("No sender: set mail.from.address in config/Mail.cs or call From() on the message."));
        mime.From.Add(Box(from));
        mime.To.AddRange(recipients.To.Concat(message.ToList).Select(Box));
        mime.Cc.AddRange(recipients.Cc.Concat(message.CcList).Select(Box));
        mime.Bcc.AddRange(recipients.Bcc.Concat(message.BccList).Select(Box));
        mime.ReplyTo.AddRange(message.ReplyToList.Select(Box));
        if (mime.To.Count + mime.Cc.Count + mime.Bcc.Count == 0)
            throw new InvalidOperationException("The email has no recipients: use Mail.To(...) or To() on the message.");
        // Like Laravel: without a subject, the class name becomes one ("OrderShipped" → "Order Shipped").
        mime.Subject = message.SubjectText ?? (mailableType is null ? "Notification" : Regex.Replace(mailableType.Name, "(?<=[a-z0-9])([A-Z])", " $1"));

        foreach (var (name, value) in message.HeaderList) mime.Headers.Add(name, value);
        foreach (var tag in message.TagList) mime.Headers.Add(MailPayload.TagHeader, tag);
        foreach (var (key, value) in message.MetadataList) mime.Headers.Add(MailPayload.MetadataPrefix + key, value);

        var body = new BodyBuilder();
        if (message.ViewName is not null)
        {
            var renderer = services.GetService<IViewRenderer>()
                ?? throw new InvalidOperationException("Mail views need the web application (Razor). Use Html() or lines outside it.");
            body.HtmlBody = await renderer.Render(message.ViewName, message.ViewModel);
            body.TextBody = message.TextBody;
        }
        else if (message.HtmlBody is not null)
        {
            body.HtmlBody = message.HtmlBody;
            body.TextBody = message.TextBody;
        }
        else if (message.TextBody is not null && message.Parts.Count == 0) body.TextBody = message.TextBody;
        else
        {
            body.HtmlBody = message.RenderHtml(appName);
            body.TextBody = message.RenderText(appName);
        }

        foreach (var a in message.Attachments)
        {
            var type = a.ContentType is null ? null : ContentType.Parse(a.ContentType);
            if (a.Data is not null)
            {
                if (type is null) body.Attachments.Add(a.Name, a.Data);
                else body.Attachments.Add(a.Name, a.Data, type);
            }
            else if (type is null) body.Attachments.Add(a.Name, await File.ReadAllBytesAsync(a.Path!));
            else body.Attachments.Add(a.Name, await File.ReadAllBytesAsync(a.Path!), type);
        }
        mime.Body = body.ToMessageBody();
        return mime;
    }

    static MailboxAddress Box(MailAddress a) => new(a.Name ?? "", a.Address);

    IMailTransport Transport(string? name, string? group = null)
    {
        name ??= config["mail:default"] is { Length: > 0 } d ? d : "log";
        var section = config.GetSection($"mail:mailers:{name}");
        var transport = section["transport"] ?? name;
        return transport switch
        {
            "smtp" => new SmtpTransport(section),
            "log" => new LogTransport(logs.CreateLogger("Mail")),
            "array" => array,
            "failover" or "roundrobin" => Fallback(name, section, transport == "roundrobin", group),
            // The app's own transport comes first, so one it registered as "postmark" keeps working.
            _ => services.GetKeyedService<IMailTransport>(transport) ?? services.GetKeyedService<IMailTransportFactory>(transport)?.Create(Settings()) ?? transport switch
            {
                "postmark" => new PostmarkTransport(Settings()),
                "resend" => new ResendTransport(Settings()),
                "mailgun" => new MailgunTransport(Settings()),
                "ses" => throw new InvalidOperationException("The ses mail transport requires package DotBlaze.Aws. Run: dotnet add package DotBlaze.Aws"),
                _ => throw new InvalidOperationException($"Unknown mail transport '{transport}' (options: smtp, postmark, resend, mailgun, ses, failover, roundrobin, log, array, or AddMailTransport<T>(\"{transport}\")."),
            },
        };

        MailerSettings Settings() => new(name, section, config.GetSection($"services:{transport}"));
    }

    IMailTransport Fallback(string name, IConfigurationSection section, bool rotate, string? group)
    {
        if (group is not null) throw new InvalidOperationException($"Mailer '{group}' cannot use '{name}', which is a failover or roundrobin mailer too.");
        var mailers = section.GetSection("mailers").Get<string[]>() ?? [];
        if (mailers.Length == 0) throw new InvalidOperationException($"Mailer '{name}' needs a list of mailers: mailers = new[] {{ \"postmark\", \"smtp\" }}.");
        return new FallbackTransport(name, mailers, rotate, section.GetValue("retry_after", 60), rotation, mailer => Transport(mailer, name), logs.CreateLogger("Mail"));
    }
}

internal sealed class SmtpTransport(IConfigurationSection config) : IMailTransport
{
    public async Task Send(MimeMessage message, CancellationToken cancellation)
    {
        using var client = new MailKit.Net.Smtp.SmtpClient();
        var security = (config["encryption"] ?? "").ToLowerInvariant() switch
        {
            "ssl" or "smtps" => SecureSocketOptions.SslOnConnect,
            "tls" or "starttls" => SecureSocketOptions.StartTls,
            "none" => SecureSocketOptions.None,
            _ => SecureSocketOptions.Auto,
        };
        if (config.GetValue("timeout", 0) is > 0 and var seconds) client.Timeout = seconds * 1000;
        await client.ConnectAsync(config["host"] ?? "127.0.0.1", config.GetValue("port", 587), security, cancellation);
        if (config["username"] is { Length: > 0 } user)
            await client.AuthenticateAsync(user, config["password"] ?? "", cancellation);
        await client.SendAsync(message, cancellation);
        await client.DisconnectAsync(true, cancellation);
    }
}

/// <summary>Writes the whole message to the log (channel "Mail"). The default when no mailer is configured.</summary>
internal sealed class LogTransport(ILogger log) : IMailTransport
{
    public Task Send(MimeMessage message, CancellationToken cancellation)
    {
        log.LogInformation("Mail to {To}: {Subject}\n{Message}", message.To.ToString(), message.Subject, message.ToString());
        return Task.CompletedTask;
    }
}

/// <summary>Keeps sent messages in memory (transport "array"), e.g. for end-to-end tests that follow a link in an email.</summary>
public sealed class ArrayTransport : IMailTransport
{
    readonly List<MimeMessage> messages = [];

    public IReadOnlyList<MimeMessage> Messages { get { lock (messages) return [.. messages]; } }

    public Task Send(MimeMessage message, CancellationToken cancellation)
    {
        lock (messages) messages.Add(message);
        return Task.CompletedTask;
    }

    public void Clear() { lock (messages) messages.Clear(); }
}

/// <summary>Internal job for queued mailables.</summary>
public sealed class SendQueuedMailable : Job, IShouldQueue
{
    public required string MailableType { get; init; }
    public required JsonElement Payload { get; init; }
    public required MailRecipients Recipients { get; init; }
    public string? Mailer { get; init; }
    internal override bool Encrypted => IsEncrypted(MailableType);
    internal override Type RoutedType => Type.GetType(MailableType) ?? GetType();

    internal static SendQueuedMailable For(Mailable mailable, MailRecipients recipients, string? mailer) => new()
    {
        MailableType = mailable.GetType().AssemblyQualifiedName!,
        Payload = JsonSerializer.SerializeToElement(mailable, mailable.GetType(), JobSerializer.Options),
        Recipients = recipients,
        Mailer = mailer,
    };

    public override Task Handle()
    {
        var type = Type.GetType(MailableType, throwOnError: true)!;
        var mailable = (Mailable)Payload.Deserialize(type, JobSerializer.Options)!;
        var mailer = Facade.Resolve<IMailer>();
        // Already on the queue: deliver now even though the mailable is IShouldQueue.
        return mailer is MailManager manager
            ? manager.Deliver(mailable.Build(), Recipients, Mailer, type)
            : mailer.SendMessage(mailable.Build(), Recipients, Mailer);
    }
}

public sealed record SentMail(Mailable? Mailable, MailMessage Message, MailRecipients Recipients, bool Queued)
{
    public bool HasTo(string address) => Recipients.To.Concat(Message.ToList).Any(a => a.Address.Equals(address, StringComparison.OrdinalIgnoreCase));
}

public sealed class MailFake : IMailer
{
    readonly List<SentMail> mails = [];

    public IReadOnlyList<SentMail> All { get { lock (mails) return [.. mails]; } }
    public IEnumerable<TMailable> Sent<TMailable>() where TMailable : Mailable => All.Where(m => !m.Queued).Select(m => m.Mailable).OfType<TMailable>();
    public IEnumerable<TMailable> Queued<TMailable>() where TMailable : Mailable => All.Where(m => m.Queued).Select(m => m.Mailable).OfType<TMailable>();
    /// <summary>Messages sent without a mailable class (e.g. by notifications through the mail channel).</summary>
    public IEnumerable<SentMail> Messages => All.Where(m => m.Mailable is null);

    public Task Send(Mailable mailable, MailRecipients recipients, string? mailer = null) =>
        Record(new SentMail(mailable, mailable.Build(), recipients, mailable is IShouldQueue));

    public Task Queue(Mailable mailable, MailRecipients recipients, string? mailer = null, string? queue = null, TimeSpan? delay = null) =>
        Record(new SentMail(mailable, mailable.Build(), recipients, true));

    public Task SendMessage(MailMessage message, MailRecipients recipients, string? mailer = null) =>
        Record(new SentMail(null, message, recipients, false));

    Task Record(SentMail mail)
    {
        lock (mails) mails.Add(mail);
        return Task.CompletedTask;
    }

    /// <summary>The mailable was sent now (not queued). Check recipients with e.g. <c>m => m.HasTo("a@b.c")</c> via <see cref="AssertSentTo{T}"/>.</summary>
    public void AssertSent<TMailable>(Func<TMailable, bool>? predicate = null) where TMailable : Mailable
    {
        if (!Sent<TMailable>().Any(m => predicate?.Invoke(m) ?? true))
            throw new InvalidOperationException($"Mailable {typeof(TMailable).Name} was not sent.");
    }

    public void AssertSentTo<TMailable>(string address, Func<TMailable, bool>? predicate = null) where TMailable : Mailable
    {
        if (!All.Any(m => !m.Queued && m.Mailable is TMailable t && m.HasTo(address) && (predicate?.Invoke(t) ?? true)))
            throw new InvalidOperationException($"Mailable {typeof(TMailable).Name} was not sent to {address}.");
    }

    public void AssertQueued<TMailable>(Func<TMailable, bool>? predicate = null) where TMailable : Mailable
    {
        if (!Queued<TMailable>().Any(m => predicate?.Invoke(m) ?? true))
            throw new InvalidOperationException($"Mailable {typeof(TMailable).Name} was not queued.");
    }

    public void AssertNotSent<TMailable>(Func<TMailable, bool>? predicate = null) where TMailable : Mailable
    {
        if (All.Select(m => m.Mailable).OfType<TMailable>().Any(m => predicate?.Invoke(m) ?? true))
            throw new InvalidOperationException($"Mailable {typeof(TMailable).Name} was not expected, but was sent or queued.");
    }

    public void AssertNothingSent()
    {
        if (All.Count > 0) throw new InvalidOperationException($"Expected no mail, but {All.Count} were sent or queued.");
    }
}
