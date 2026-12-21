using System.Xml;

namespace DotBlaze.Sitemap;

public sealed record Page(Uri Url, bool IsPublic, bool Published);

public static class Generator
{
    const string Ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
    public static async Task Generate(string directory, Uri root, IAsyncEnumerable<Page> pages, int size = 10000)
    {
        if (size is < 1 or > 50000 || !root.IsAbsoluteUri || root.Scheme is not ("https" or "http"))
            throw new ArgumentException("Invalid sitemap settings.");
        // A base URI without a trailing slash treats the last path segment as a file.
        if (!root.AbsolutePath.EndsWith('/')) root = new Uri(root.GetLeftPart(UriPartial.Path) + "/");
        Directory.CreateDirectory(directory);
        var id = Guid.NewGuid().ToString("N");
        var index = Path.Combine(directory, id + ".tmp");
        using (var writer = XmlWriter.Create(index))
        {
            writer.WriteStartElement("sitemapindex", Ns);
            var batch = new List<string>();
            var part = 0;
            void Flush()
            {
                var name = $"pages-{id}-{++part}.xml";
                using var file = XmlWriter.Create(Path.Combine(directory, name));
                file.WriteStartElement("urlset", Ns);
                foreach (var url in batch)
                {
                    file.WriteStartElement("url", Ns);
                    file.WriteElementString("loc", Ns, url);
                    file.WriteEndElement();
                }
                file.WriteEndElement();
                batch.Clear();
                writer.WriteStartElement("sitemap", Ns);
                writer.WriteElementString("loc", Ns, new Uri(root, name).AbsoluteUri);
                writer.WriteEndElement();
            }
            await foreach (var page in pages)
            {
                if (!page.IsPublic || !page.Published || !root.IsBaseOf(page.Url)) continue;
                batch.Add(page.Url.AbsoluteUri);
                if (batch.Count == size) Flush();
            }
            if (batch.Count > 0) Flush();
            writer.WriteEndElement();
        }
        File.Move(index, Path.Combine(directory, "sitemap.xml"), true);
    }
}
