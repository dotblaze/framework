using DotBlaze.Comments;
using DotBlaze.MediaLibrary;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Editorial;

namespace SampleApp.Controllers;

public sealed record MessageInput(string Text, long Revision, long? Mention);

public partial class ToolsController
{
    static Discussion Discussion(Access access) => new(EditorialTeam.Scope(access.Team.Id), "requests",
        EditorialTeam.Subject(access.Member.Id), () => Task.FromResult(access.Team.Includes(access.Member.Id)),
        key => Task.FromResult(new[] { access.Team.AdminId, access.Team.EditorId, access.Team.ReviewerId }
            .Any(id => EditorialTeam.Subject(id) == key)));

    sealed class MentionNotice(long team) : Notification
    {
        public override string[] Via(object notifiable) => ["database"];
        public override object ToArray(object notifiable) => new { title = "Mentioned in team requests", url = $"/_tools/{team}" };
    }

    public async Task<IActionResult> Comment(long teamId, [FromBody] MessageInput? input)
    {
        var access = await Resolve(teamId);
        if (!ModelState.IsValid || input == null) return UnprocessableEntity();
        return await Write(access, "comment.added", async () =>
        {
            await Discussion(access).Add(input.Text, input.Revision, input.Mention is long id ? [EditorialTeam.Subject(id)] : []);
            if (input.Mention is not long target) return;
            var member = await Models.User.FindOrFail(target);
            var notice = new MentionNotice(teamId);
            await member.Notify(notice);
            await DB.AfterCommit(() => Notification.SendNow(member, notice, ["broadcast"]));
        });
    }

    const string MediaSubject = "team.requests";
    static Library Files(Access access) => new(EditorialTeam.Scope(access.Team.Id), Storage.Disk("local"),
        subject => Task.FromResult(subject == MediaSubject && access.Team.Includes(access.Member.Id)));

    public async Task<IActionResult> Media(long teamId, int page = 1)
    {
        var access = await Resolve(teamId);
        if (page is < 1 or > 1000000) return UnprocessableEntity();
        var files = await Files(access).List(MediaSubject, "shared", page);
        return Json(files.Select(f => new { f.Id, f.Filename }));
    }

    public async Task<IActionResult> Download(long teamId, long id)
    {
        var access = await Resolve(teamId);
        var file = await Files(access).Open(id);
        return File(file, "application/octet-stream", "attachment.bin");
    }

    [RequestSizeLimit(1100000)]
    public async Task<IActionResult> Upload(long teamId, [FromForm] IFormFile? attachment)
    {
        var access = await Resolve(teamId);
        if (!access.Admin) throw new AuthorizationException();
        if (attachment is not { Length: > 0 and <= 1000000 }) return UnprocessableEntity();
        var name = Path.GetFileName(attachment.FileName);
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120 || name.Any(char.IsControl)) return UnprocessableEntity();
        await using var stream = attachment.OpenReadStream();
        return await Write(access, "media.uploaded", () => Files(access).Attach(MediaSubject, "shared", name, stream));
    }
}
