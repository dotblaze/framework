using ImageMagick;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace DotBlaze.Tests;

public class ImageViteTest
{
    [Fact]
    public async Task Images_resize_crop_convert_optimize_and_roundtrip_through_storage()
    {
        using var source = new MagickImage(MagickColors.Red, 120, 80);
        using var image = Image.Read(source.ToByteArray(MagickFormat.Png));
        image.Resize(60, 60);
        Assert.Equal((60, 40), (image.Width, image.Height));
        image.Crop(10, 5, 30, 20).Convert("webp").Optimize(75);
        using var decoded = new MagickImage(image.Encode());
        Assert.Equal(MagickFormat.WebP, decoded.Format);
        Assert.Equal((30u, 20u), (decoded.Width, decoded.Height));
        Assert.Throws<ArgumentOutOfRangeException>(() => image.Crop(29, 0, 2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => image.Resize(100_000, 100_000));
        Assert.Throws<ArgumentException>(() => Image.Read("<svg></svg>"u8.ToArray()));
        Assert.Throws<ArgumentException>(() => image.Convert("pdf"));
        Assert.Throws<ArgumentOutOfRangeException>(() => image.Optimize(0));

        var directory = Directory.CreateTempSubdirectory("dotblaze-image-").FullName;
        try
        {
            var env = new WebEnvironment(directory);
            using var services = new ServiceCollection().AddSingleton<IHostEnvironment>(env)
                .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()).AddSingleton<StorageManager>().BuildServiceProvider();
            await ServiceScope.Run(services, async () =>
            {
                await image.Save("cover.webp");
                using var restored = await Image.FromStorage("cover.webp");
                Assert.Equal((30, 20), (restored.Width, restored.Height));
                using var stream = new MemoryStream(source.ToByteArray(MagickFormat.Jpeg));
                using var uploaded = Image.Read(new FormFile(stream, 0, stream.Length, "cover", "cover.jpg"));
                Assert.Equal(120, uploaded.Width);
            });
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Every_frame_of_an_animated_webp_counts_toward_the_pixel_limit()
    {
        static byte[] Animation(int frames, uint size)
        {
            using var images = new MagickImageCollection();
            for (var i = 0; i < frames; i++) images.Add(new MagickImage(new MagickColor((byte)(i * 9), 0, 0), size, size) { AnimationDelay = 10 });
            return images.ToByteArray(MagickFormat.WebP);
        }
        using var small = Image.Read(Animation(3, 50));
        Assert.Equal(50, small.Width);
        Assert.Throws<ArgumentOutOfRangeException>(() => Image.Read(Animation(12, 2000)));   // 48 million pixels, 4 million per frame
    }

    [Fact]
    public async Task Vite_uses_dev_server_then_manifest_with_imports_css_deduplication_and_pathbase()
    {
        var directory = Directory.CreateTempSubdirectory("dotblaze-vite-").FullName;
        try
        {
            var env = new WebEnvironment(directory);
            var http = new DefaultHttpContext();
            http.Request.PathBase = "/blog";
            using var services = new ServiceCollection().AddSingleton<IWebHostEnvironment>(env)
                .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
                .AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = http })
                .AddSingleton<ViteAssets>().BuildServiceProvider();
            Directory.CreateDirectory(Path.Combine(env.WebRootPath, "build", ".vite"));
            var hot = Path.Combine(env.WebRootPath, "hot");
            File.WriteAllText(hot, "http://localhost:5173");
            File.WriteAllText(Path.Combine(env.WebRootPath, "build", ".vite", "manifest.json"), """
                {
                  "resources/js/app.js": {"file":"assets/app-123.js","imports":["vendor"],"css":["assets/app-123.css"]},
                  "vendor": {"file":"assets/vendor-123.js","css":["assets/app-123.css"]},
                  "resources/css/app.css": {"file":"assets/app-123.css"}
                }
                """);
            await ServiceScope.Run(services, () =>
            {
                var dev = Vite.Assets("resources/js/app.js", "resources/css/app.css").ToString()!;
                Assert.Contains("http://localhost:5173/@vite/client", dev);
                Assert.Contains("http://localhost:5173/resources/css/app.css", dev);
                Assert.Equal("http://localhost:5173/resources/js/app.js", Vite.Asset("resources/js/app.js"));
                env.EnvironmentName = "Production"; // A stale hot file must not affect production.
                var html = Vite.Assets("resources/js/app.js", "resources/js/app.js", "resources/css/app.css").ToString()!;
                Assert.DoesNotContain("localhost", html);
                Assert.Contains("rel=\"modulepreload\"", html);
                Assert.Contains("/blog/build/assets/vendor-123.js", html);
                Assert.Single(html.Split('\n'), line => line.Contains("app-123.css"));
                Assert.Single(html.Split('\n'), line => line.Contains("app-123.js"));
                Assert.Equal("/blog/build/assets/app-123.js", Vite.Asset("resources/js/app.js"));
                Assert.Throws<InvalidOperationException>(() => Vite.Asset("missing.js"));
                Assert.Throws<ArgumentException>(() => Vite.Asset("../secret"));
                env.EnvironmentName = "Development";
                File.WriteAllText(hot, "javascript:alert(1)");
                Assert.Throws<InvalidOperationException>(() => Vite.Assets("resources/js/app.js"));
                return Task.CompletedTask;
            });
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    sealed class WebEnvironment(string root) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = Path.Combine(root, "wwwroot");
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "Test";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Development";
    }
}
