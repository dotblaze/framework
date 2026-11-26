using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace DotBlaze.Tests;

// ---- models, migrations, mail, and notifications used by these tests ----

public class Member : Model<Member>, IAuthenticatable, INotifiable, ICanResetPassword, IMustVerifyEmail
{
    public long Id { get; set; }
    [Fillable] public string Name { get; set; } = "";
    [Fillable] public string Email { get; set; } = "";
    [Fillable, Hidden, Cast(typeof(Hashed))] public string Password { get; set; } = "";
    public string? RememberToken { get; set; }
    public DateTime? EmailVerifiedAt { get; set; }
    public bool IsAdmin { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

[Migration("2026_01_01_000002_create_members_and_notifications_tables")]
public class CreateMembersTable : Migration
{
    public override void Up()
    {
        Schema.Create("members", t =>
        {
            t.Id();
            t.String("name");
            t.String("email").Unique();
            t.String("password");
            t.RememberToken();
            t.DateTime("email_verified_at").Nullable();
            t.Boolean("is_admin").Default(false);
            t.Timestamps();
        });
        Schema.Create("password_reset_tokens", t =>
        {
            t.String("email");
            t.String("token");
            t.DateTime("created_at").Nullable();
            t.Primary("email");
        });
        Schema.Create("notifications", t =>
        {
            t.String("id", 36);
            t.String("type");
            t.String("notifiable_type");
            t.String("notifiable_id");
            t.Text("data");
            t.DateTime("read_at").Nullable();
            t.Timestamps();
            t.Primary("id");
            t.Index("notifiable_type", "notifiable_id");
        });
    }

    public override void Down()
    {
        Schema.DropIfExists("notifications");
        Schema.DropIfExists("password_reset_tokens");
        Schema.DropIfExists("members");
    }
}

public class WelcomeMail : Mailable
{
    public required Member Member { get; init; }

    public override MailMessage Build() => new MailMessage()
        .Greeting($"Hi {Member.Name}")
        .Line("Thanks for joining <us>.")
        .Action("Open", "https://example.test/start")
        .AttachData("a,b"u8.ToArray(), "data.csv", "text/csv");
}

public class QueuedWelcomeMail : Mailable, IShouldQueue
{
    public required Member Member { get; init; }
    public override MailMessage Build() => new MailMessage().Subject($"Queued for {Member.Name}").Text("plain body");
}

public class OrderShipped : Notification, IShouldQueue
{
    public required string Order { get; init; }

    public override string[] Via(object notifiable) => ["mail", "database"];
    public override MailMessage ToMail(object notifiable) => new MailMessage().Subject($"Order {Order} shipped").Line("On its way.");
    public override object ToArray(object notifiable) => new { order = Order };
}

public class InstantNotice : Notification
{
    public string Text { get; set; } = "";
    public override string[] Via(object notifiable) => notifiable is AnonymousNotifiable ? ["mail"] : ["mail", "database", "sms"];
    public override MailMessage ToMail(object notifiable) => new MailMessage().Subject(Text).Line(Text);
    public override object ToArray(object notifiable) => new { text = Text };
}

public class SmsChannel : INotificationChannel
{
    public static readonly List<string> Sent = [];
    public Task Send(object notifiable, Notification notification)
    {
        lock (Sent) Sent.Add($"{((Member)notifiable).Name}: {((InstantNotice)notification).Text}");
        return Task.CompletedTask;
    }
}

[Collection("database")]
public class MailTest
{
    static IReadOnlyList<MimeMessage> Outbox(TestApp app) => app.Services.GetRequiredService<ArrayTransport>().Messages;

    [Fact]
    public async Task Sends_through_the_array_transport_with_template_attachments_and_default_subject()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var member = new Member { Name = "Ali", Email = "ali@example.test" };
            await Mail.To(member).Cc("boss@example.test").Send(new WelcomeMail { Member = member });
        });

        var message = Assert.Single(Outbox(app));
        Assert.Equal("Welcome Mail", message.Subject);   // class name when no subject is set
        Assert.Equal("\"Ali\" <ali@example.test>", message.To.ToString());
        Assert.Equal("boss@example.test", message.Cc.ToString());
        Assert.Equal("\"TestApp\" <hello@example.test>", message.From.ToString());
        Assert.Contains("Thanks for joining &lt;us&gt;.", message.HtmlBody);
        Assert.Contains("href=\"https://example.test/start\"", message.HtmlBody);
        Assert.Contains("Open: https://example.test/start", message.TextBody);
        Assert.Equal("data.csv", Assert.Single(message.Attachments).ContentDisposition!.FileName);
    }

    [Fact]
    public async Task Should_queue_mailables_go_through_the_queue_with_models_as_ids()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var member = await Member.Create(new { Name = "Budi", Email = "budi@example.test", Password = "secret" });
            await Mail.To(member).Send(new QueuedWelcomeMail { Member = member });
            Assert.Equal(1, await DB.Table("jobs").Count());
            await member.Update(new { Name = "Budi Santoso" });
        });
        Assert.Empty(Outbox(app));

        Assert.True(await app.Services.GetRequiredService<Worker>().RunNext("default"));
        var message = Assert.Single(Outbox(app));
        Assert.Equal("Queued for Budi Santoso", message.Subject);   // re-fetched when the job runs
        Assert.Equal("plain body", message.TextBody);
        Assert.Null(message.HtmlBody);
    }

    [Fact]
    public async Task Fake_records_sent_and_queued_mail()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var mail = Mail.Fake();
            var member = new Member { Name = "Citra", Email = "citra@example.test" };
            await Mail.To(member).Send(new WelcomeMail { Member = member });
            await Mail.To("x@example.test").Send(new QueuedWelcomeMail { Member = member });

            mail.AssertSent<WelcomeMail>(m => m.Member.Name == "Citra");
            mail.AssertSentTo<WelcomeMail>("citra@example.test");
            mail.AssertQueued<QueuedWelcomeMail>();
            Assert.Throws<InvalidOperationException>(() => mail.AssertSent<QueuedWelcomeMail>());
            Assert.Throws<InvalidOperationException>(() => mail.AssertNothingSent());
        });
        Assert.Empty(Outbox(app));
    }

    [Fact]
    public async Task Views_need_the_web_app_and_unknown_transports_fail_clearly()
    {
        var app = await TestApp.Create(new() { ["mail:mailers:broken:transport"] = "carrier-pigeon" });
        await app.Run(async () =>
        {
            var viewError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Facade.Resolve<IMailer>().SendMessage(new MailMessage().View("mail/x"), new([new("a@example.test")], [], [])));
            Assert.Contains("web application", viewError.Message);

            var transportError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Facade.Resolve<IMailer>().SendMessage(new MailMessage().Line("x"), new([new("a@example.test")], [], []), "broken"));
            Assert.Contains("carrier-pigeon", transportError.Message);
        });
    }

    // Runs against Mailpit in CI (env DOTBLAZE_TEST_SMTP_HOST); skipped locally when it is not set.
    [Fact]
    public async Task Smtp_transport_delivers_to_a_real_server()
    {
        var host = Environment.GetEnvironmentVariable("DOTBLAZE_TEST_SMTP_HOST");
        if (string.IsNullOrEmpty(host)) return;

        var subject = "SMTP check " + Guid.NewGuid().ToString("N")[..8];
        var app = await TestApp.Create(new()
        {
            ["mail:default"] = "smtp",
            ["mail:mailers:smtp:transport"] = "smtp",
            ["mail:mailers:smtp:host"] = host,
            ["mail:mailers:smtp:port"] = "1025",
        });
        await app.Run(() => Facade.Resolve<IMailer>().SendMessage(new MailMessage().Subject(subject).Line("hi"), new([new("smtp@example.test")], [], [])));

        using var http = new HttpClient();
        var inbox = await http.GetStringAsync($"http://{host}:8025/api/v1/search?query=subject:%22{Uri.EscapeDataString(subject)}%22");
        Assert.Contains(subject, inbox);
    }
}

[Collection("database")]
public class NotificationTest
{
    [Fact]
    public async Task Sends_now_to_mail_database_and_custom_channels()
    {
        var app = await TestApp.Create(configure: s => s.AddNotificationChannel<SmsChannel>("sms"));
        await app.Run(async () =>
        {
            var member = await Member.Create(new { Name = "Dewi", Email = "dewi@example.test", Password = "secret" });
            await member.Notify(new InstantNotice { Text = "Hello Dewi" });

            var row = Assert.Single(await member.Notifications().Get());
            Assert.Equal("InstantNotice", row.Type);
            Assert.Equal("Member", row.NotifiableType);
            Assert.Equal(member.Id.ToString(), row.NotifiableId);
            Assert.Equal("Hello Dewi", row.Get<string>("text"));
            Assert.True(row.Unread());
            Assert.Equal(1, await member.UnreadNotifications().Count());

            await row.MarkAsRead();
            Assert.Equal(0, await member.UnreadNotifications().Count());
            Assert.Equal(1, await member.ReadNotifications().Count());

            await member.Notify(new InstantNotice { Text = "Second" });
            Assert.Equal(1, await member.MarkNotificationsAsRead());
            Assert.Equal(0, await member.UnreadNotifications().Count());
        });

        Assert.Equal(new[] { "Hello Dewi", "Second" }, app.Services.GetRequiredService<ArrayTransport>().Messages.Select(m => m.Subject));
        lock (SmsChannel.Sent) Assert.Contains("Dewi: Hello Dewi", SmsChannel.Sent);
    }

    [Fact]
    public async Task Queued_notifications_become_one_job_per_channel_with_the_same_id()
    {
        var app = await TestApp.Create();
        Member member = null!;
        await app.Run(async () =>
        {
            member = await Member.Create(new { Name = "Eko", Email = "eko@example.test", Password = "secret" });
            await Notification.Send(new[] { member }, new OrderShipped { Order = "A-1" });
            Assert.Equal(2, await DB.Table("jobs").Count());
            Assert.Equal(0, await DatabaseNotification.Query().Count());
        });

        var worker = app.Services.GetRequiredService<Worker>();
        while (await worker.RunNext("default")) { }

        Assert.Equal("Order A-1 shipped", Assert.Single(app.Services.GetRequiredService<ArrayTransport>().Messages).Subject);
        await app.Run(async () =>
        {
            var row = Assert.Single(await member.Notifications().Get());
            Assert.Equal("A-1", row.Get<string>("order"));
            Assert.True(Guid.TryParse(row.Id, out _));
            Assert.Equal(0, await DB.Table("failed_jobs").Count());
        });
    }

    [Fact]
    public async Task On_demand_notifications_skip_the_database()
    {
        var app = await TestApp.Create();
        await app.Run(() => Notification.Route("mail", "guest@example.test").Notify(new InstantNotice { Text = "Hi guest" }));
        Assert.Equal("guest@example.test", Assert.Single(app.Services.GetRequiredService<ArrayTransport>().Messages).To.ToString());
        Assert.Throws<InvalidOperationException>(() => Notification.Route("database", "x"));
    }

    [Fact]
    public async Task Fake_records_notifications_per_notifiable()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var fake = Notification.Fake();
            var a = await Member.Create(new { Name = "A", Email = "a@example.test", Password = "x" });
            var b = await Member.Create(new { Name = "B", Email = "b@example.test", Password = "x" });

            await a.Notify(new OrderShipped { Order = "X-9" });
            await Notification.Route("mail", "c@example.test").Notify(new InstantNotice { Text = "c" });

            fake.AssertSentTo<OrderShipped>(await Member.FindOrFail(a.Id), n => n.Order == "X-9");   // same key counts as the same notifiable
            fake.AssertNotSentTo<OrderShipped>(b);
            fake.AssertSentOnDemand<InstantNotice>("mail", "c@example.test");
            fake.AssertCount(2);
            Assert.Equal(0, await DB.Table("jobs").Count());
        });
    }
}

[Collection("database")]
public class PasswordResetTest
{
    // A stand-in for the app's reset route, so the reset link can be built.
    public class ResetController : Microsoft.AspNetCore.Mvc.ControllerBase
    {
        public void Show() { }
    }

    [Fact]
    public async Task Reset_link_token_throttle_and_reset()
    {
        var app = await TestApp.Create(new() { ["auth:passwords:throttle"] = "60" });
        var outbox = app.Services.GetRequiredService<ArrayTransport>();
        await app.Run(async () =>
        {
            Route.Get<ResetController>("/reset-password/{token}", c => c.Show).Name("password.reset");
            var member = await Member.Create(new { Name = "Fajar", Email = "fajar@example.test", Password = "old-password" });

            Assert.Equal(PasswordStatus.InvalidUser, await Password.SendResetLink(new { Email = "nobody@example.test" }));
            Assert.Equal(PasswordStatus.ResetLinkSent, await Password.SendResetLink(new { member.Email }));
            Assert.Equal(PasswordStatus.Throttled, await Password.SendResetLink(new { member.Email }));

            var message = Assert.Single(outbox.Messages);
            Assert.Equal("Reset Password Notification", message.Subject);
            var link = Regex.Match(message.TextBody ?? "", @"https://example\.test/reset-password/(\w+)\?email=fajar%40example\.test");
            Assert.True(link.Success, message.TextBody);
            var token = link.Groups[1].Value;

            // Only a hash is stored.
            Assert.NotEqual(token, (await DB.Table("password_reset_tokens").First())!["token"]);

            var reset = (string?)null;
            Assert.Equal(PasswordStatus.InvalidToken, await Password.Reset(new { member.Email, Token = "wrong", Password = "new-password" }, (_, p) => { reset = p; return Task.CompletedTask; }));
            Assert.Null(reset);

            var events = Event.Fake();
            var status = await Password.Reset(new { member.Email, Token = token, Password = "new-password" }, async (user, password) =>
            {
                reset = password;
                await ((Member)user).Update(new { Password = password });
            });
            Assert.Equal(PasswordStatus.PasswordReset, status);
            Assert.Equal("Your password has been reset.", status.Message());
            Assert.Equal("new-password", reset);
            events.AssertDispatched<PasswordReset>();
            Assert.True(Hash.Check("new-password", (await Member.FindOrFail(member.Id)).Password));

            // The token is single use.
            Assert.Equal(PasswordStatus.InvalidToken, await Password.Reset(new { member.Email, Token = token, Password = "again-123" }, (_, _) => Task.CompletedTask));
        });
    }

    [Fact]
    public async Task Expired_tokens_are_invalid()
    {
        var app = await TestApp.Create(new() { ["auth:passwords:expire"] = "0" });
        await app.Run(async () =>
        {
            var member = await Member.Create(new { Name = "Gita", Email = "gita@example.test", Password = "x" });
            var token = await Password.CreateToken(member);
            await Task.Delay(1100);
            Assert.False(await Password.TokenExists(member, token));
        });
    }
}
