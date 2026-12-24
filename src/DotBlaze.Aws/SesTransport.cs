using Amazon.SimpleEmailV2;
using Amazon.SimpleEmailV2.Model;
using MimeKit;

namespace DotBlaze.Drivers;

internal sealed class SesTransportFactory : IMailTransportFactory
{
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, SesTransport> transports = new();

    public IMailTransport Create(MailerSettings settings) => transports.GetOrAdd(settings.Mailer, _ =>
    {
        var config = Aws.Configure(new AmazonSimpleEmailServiceV2Config(), key => settings[key]);
        var client = Aws.Credentials(key => settings[key]) is { } credentials
            ? new AmazonSimpleEmailServiceV2Client(credentials, config) : new AmazonSimpleEmailServiceV2Client(config);
        return new SesTransport(client, settings["configuration_set"]);
    });
}

/// <summary>Amazon SES. The metadata of a message becomes its SES tags.</summary>
internal sealed class SesTransport(IAmazonSimpleEmailServiceV2 ses, string? configurationSet) : IMailTransport
{
    public async Task Send(MimeMessage message, CancellationToken cancellation)
    {
        static List<string> Addresses(InternetAddressList list) => [.. list.Mailboxes.Select(m => m.Address)];
        using var raw = new MemoryStream(await MailPayload.Raw(message, cancellation));
        await ses.SendEmailAsync(new SendEmailRequest
        {
            FromEmailAddress = message.From.Mailboxes.First().Address,
            Destination = new Destination { ToAddresses = Addresses(message.To), CcAddresses = Addresses(message.Cc), BccAddresses = Addresses(message.Bcc) },
            Content = new EmailContent { Raw = new RawMessage { Data = raw } },
            ConfigurationSetName = configurationSet,
            EmailTags = [.. MailPayload.Metadata(message).Select(m => new MessageTag { Name = m.Key, Value = m.Value })],
        }, cancellation);
    }
}
