using Microsoft.AspNetCore.Mvc.Razor;
using SampleApp.Routes;

// shortcut: bootstrap ditulis langsung di sini, diganti Rakit.Application.Create(args) di Fase 1.
var builder = WebApplication.CreateBuilder(args);

foreach (var file in Directory.GetFiles(Path.Combine(builder.Environment.ContentRootPath, "config"), "*.json"))
    builder.Configuration.AddJsonFile(file, optional: false, reloadOnChange: true);

builder.Services.AddControllersWithViews();
builder.Services.Configure<RazorViewEngineOptions>(o =>
{
    // Konvensi Laravel: view di resources/views, bukan Views/
    o.ViewLocationFormats.Clear();
    o.ViewLocationFormats.Add("/resources/views/{1}/{0}.cshtml");
    o.ViewLocationFormats.Add("/resources/views/{0}.cshtml");
    o.ViewLocationFormats.Add("/resources/views/layouts/{0}.cshtml");
});

var app = builder.Build();

if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/error");
app.UseStaticFiles();
app.UseRouting();

Web.Map(app);

app.Run();

public partial class Program;
