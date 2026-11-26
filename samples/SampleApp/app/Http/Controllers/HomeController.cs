using Microsoft.AspNetCore.Mvc;

namespace SampleApp.Http.Controllers;

public class HomeController(IConfiguration config) : Controller
{
    public IActionResult Index() => View(model: config["app:name"]);
}
