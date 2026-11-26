using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;

namespace SampleApp.Controllers;

public class NotificationController : BaseController
{
    public async Task<IActionResult> Index() => View(await Auth.User<User>()!.Notifications().Get());

    public async Task<IActionResult> MarkAllRead()
    {
        await Auth.User<User>()!.MarkNotificationsAsRead();
        return Back("/notifications");
    }
}
