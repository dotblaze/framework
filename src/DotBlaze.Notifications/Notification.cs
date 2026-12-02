using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Notifications;

/// <summary>Panel feedback using the application's existing TempData transport.</summary>
public sealed class Notification
{
    string title = "";
    string status = "info";
    public static Notification Make() => new();
    public Notification Title(string value) { title = value; return this; }
    public Notification Success() { status = "success"; return this; }
    public Notification Danger() { status = "danger"; return this; }
    public Notification Warning() { status = "warning"; return this; }
    public void Send()
    {
        var context = Facade.Resolve<IHttpContextAccessor>().HttpContext ?? throw new InvalidOperationException("Notifications require an HTTP request.");
        var data = context.RequestServices.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(context);
        data["panel.status"] = title;
        data["panel.status-type"] = status;
        data.Save();
    }
}
