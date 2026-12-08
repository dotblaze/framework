# File Downloads

Return a small downloadable file from a Live action without a separate form submission.

- [Usage](#usage)

<a name="usage"></a>

## Usage

Call `Download(bytes, name, contentType)` inside an authorized action. The browser receives the file as an effect, creates a Blob download, and releases its temporary object URL. The component can render and update its snapshot normally in the same response.

```csharp
public async Task Export()
{
    await Gate.Authorize("export-posts"); // define the ability for your application
    var bytes = System.Text.Encoding.UTF8.GetBytes("title,count\nPublished,12\n");
    Download(bytes, "posts.csv", "text/csv; charset=utf-8");
}
```

```html
<button type="button" live:click="Export">Download CSV</button>
```

The MIME type defaults to `application/octet-stream`. Use a file name, not a path. Only one download is sent per update (the last `Download` call wins). Files are base64 encoded in the response, so the limit is **10 MiB before encoding**. For large files or range requests, use a normal authenticated download endpoint instead. Do not load a server file path directly from unvalidated browser input. Download content is not included in the signed component snapshot. Browser download policies may still apply.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
