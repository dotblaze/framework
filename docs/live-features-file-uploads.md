# File Uploads

Upload to signed temporary storage, validate the file, then store it from an authorized action.

- [Usage](#usage)

<a name="usage"></a>

## Usage

Bind a file input to a `LiveFile` property (`List<LiveFile>` for `multiple`):

```csharp
public LiveFile? Cover { get; set; }

public override void Rules(RuleSet<PostForm> r) =>
    r.Field(x => x.Cover)
        .Must(f => f is null || f.IsImage).WithMessage("The cover must be an image.")
        .Must(f => f is null || f.Size <= 2 * 1024 * 1024).WithMessage("The cover may not be larger than 2 MB.");

public Task UpdatedCover() => ValidateOnly(nameof(Cover));

public async Task Save()
{
    await Validate();
    if (Cover is not null) post.CoverPath = await Cover.Store("covers", "public");
}
```

```html
<input type="file" accept="image/*" live:model="Cover" />
<span live:loading live:target="Cover">Uploading…</span>
```

When a file is chosen it is uploaded at once to `/_live/upload` and kept in `storage/app/live-tmp`; the property holds a signed, expiring reference (24 hours) to it. `Name`, `Size`, `ContentType`, `Extension`, `IsImage`, and `OpenRead()` describe it; `Store(directory, disk)` and `StoreAs(directory, name, disk)` move it to a [disk](filesystem.md). `ContentType` and `Extension` describe client-supplied metadata, not verified content. `IsImage` checks file signatures for PNG, JPEG, GIF, and WebP; it rejects SVG/HTML and does not fully decode images or scan for malware. `Store` assigns detected raster images a matching extension (`.png`, `.jpg`, `.gif`, or `.webp`) regardless of the supplied name; other files keep only a short alphanumeric extension. `StoreAs` uses the explicit name you supply, so do not use an untrusted name or serve arbitrary uploads inline from the application's origin. Uploads larger than `live.upload_max_kb` (default 12288) are refused with `413`, and the browser fires a `live:upload-error` window event. An upload carries its component's signed snapshot, and passes the page's [persistent middleware](live.md#persistent-middleware) like any update; an upload without one is refused.

`Cover.TemporaryUrl()` returns a signed preview URL that expires with the upload. The preview endpoint checks the file's bytes and serves PNG, JPEG, GIF, and WebP only; SVG/HTML and invalid tokens are refused. Treat the URL as a temporary bearer link. Storing the upload removes the temporary file and invalidates its preview.

Upload events bubble from the file input to `window`: `live:upload-start`, `live:upload-progress` (`detail.progress`, 0–100), `live:upload-finish`, `live:upload-cancel`, and `live:upload-error` (`detail.message`). Every event includes `detail.name` and `detail.component`.

```html
<div x-data="{ progress: 0 }" x-on:live:upload-progress="progress = $event.detail.progress">
    <input type="file" live:model="Cover" />
    <progress max="100" x-bind:value="progress"></progress>
    <button type="button" x-on:click="$live.$cancelUpload('Cover')">Cancel upload</button>
</div>
```

From ordinary JavaScript use `Live.find(id).cancelUpload("Cover")`. Cancellation leaves the previous property value intact. Selecting another file for the same property cancels the previous transfer; any temporary file already received by the server is cleaned up by the normal expiry cleanup.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)

## SampleApp screenshot

SampleApp PostForm after a real temporary file upload. This illustrates the rendered component, not every snippet on this page.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/live/upload-dark.png">
  <img src="images/live/upload.png" width="720" alt="SampleApp PostForm after a real temporary file upload">
</picture>
