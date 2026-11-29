using Microsoft.AspNetCore.Mvc;

// Not SampleApp.Http.Controllers: an "Http" namespace would hide the Http client facade inside controllers.
namespace SampleApp.Controllers;

public class HomeController : BaseController
{
    public IActionResult Index() => View(model: Config.Get<string>("app.name"));

    public IActionResult Ui() => View("home/Ui");

    public IActionResult LiveFeatures() => Config.Get<string>("app.env") == "Testing"
        ? View("home/LiveFeatures") : NotFound();
}
