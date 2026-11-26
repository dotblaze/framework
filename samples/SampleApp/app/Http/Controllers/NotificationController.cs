using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;

namespace SampleApp.Controllers;

public class NotificationController : BaseController
{
    // The list is a live component (app/Live/NotificationList.cs); MarkAllRead below is the no-JavaScript fallback.
    public IActionResult Index() => View();

    public async Task<IActionResult> MarkAllRead()
    {
        await Auth.User<User>()!.MarkNotificationsAsRead();
        return Back("/notifications");
    }
}
