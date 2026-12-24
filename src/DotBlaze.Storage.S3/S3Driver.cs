using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.Drivers;

/// <summary>
/// S3 disk ("s3"), also works with MinIO. Config keys: key, secret, region, bucket,
/// endpoint (MinIO / custom), url (public base URL), use_path_style_endpoint.
/// </summary>
public sealed class S3Driver : IFilesystemDriver
{
    public IFilesystem Create(IConfigurationSection disk, string contentRoot)
    {
        var s3Config = new AmazonS3Config { ForcePathStyle = bool.Parse(disk["use_path_style_endpoint"] ?? "false") };
        if (disk["endpoint"] is { Length: > 0 } endpoint)
        {
            s3Config.ServiceURL = endpoint;
            s3Config.AuthenticationRegion = disk["region"] ?? "us-east-1";
        }
        else s3Config.RegionEndpoint = RegionEndpoint.GetBySystemName(disk["region"] ?? "us-east-1");

        var client = new AmazonS3Client(new BasicAWSCredentials(disk["key"], disk["secret"]), s3Config);
        // The bucket may be set to an empty string, so check for empty too.
        var bucket = disk["bucket"] is { Length: > 0 } b ? b : throw new InvalidOperationException("S3 disk needs a \"bucket\".");
        return new S3Filesystem(client, bucket, disk["root"]?.Trim('/'), disk["url"], disk["endpoint"], s3Config.ForcePathStyle == true, disk["region"] ?? "us-east-1")
        { Chunked = bool.Parse(disk["chunked"] ?? "true") };
    }
}

public sealed class S3Filesystem(IAmazonS3 client, string bucket, string? root, string? url, string? endpoint, bool pathStyle, string region) : IFilesystem
{
    public bool Chunked { get; init; } = true;
    string Key(string path) => string.IsNullOrEmpty(root) ? path.TrimStart('/') : $"{root}/{path.TrimStart('/')}";

    public Task Put(string path, Stream content) =>
        client.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key(path), InputStream = content, AutoCloseStream = false, UseChunkEncoding = Chunked });

    public async Task<Stream> ReadStream(string path)
    {
        var response = await client.GetObjectAsync(bucket, Key(path));
        // Copy so the caller does not hold the HTTP response open.
        var buffer = new MemoryStream();
        await using (response.ResponseStream) await response.ResponseStream.CopyToAsync(buffer);
        response.Dispose();
        buffer.Position = 0;
        return buffer;
    }

    public async Task<bool> Exists(string path)
    {
        try
        {
            await client.GetObjectMetadataAsync(bucket, Key(path));
            return true;
        }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { return false; }
    }

    public Task Delete(string path) => client.DeleteObjectAsync(bucket, Key(path));

    public async Task<long> Size(string path) => (await client.GetObjectMetadataAsync(bucket, Key(path))).ContentLength;

    public async Task<IReadOnlyList<string>> Files(string directory = "")
    {
        var files = new List<string>();
        await foreach (var page in List(directory, recursive: false)) files.AddRange(FilesOf(page));
        return files;
    }

    public async Task<IReadOnlyList<string>> AllFiles(string directory = "")
    {
        var files = new List<string>();
        await foreach (var page in List(directory, recursive: true)) files.AddRange(FilesOf(page));
        return files;
    }

    public async Task<IReadOnlyList<string>> Directories(string directory = "")
    {
        var directories = new List<string>();
        await foreach (var page in List(directory, recursive: false)) directories.AddRange((page.CommonPrefixes ?? []).Select(p => Relative(p).TrimEnd('/')));
        return directories;
    }

    public Task MakeDirectory(string directory) => Task.CompletedTask;

    public async Task DeleteDirectory(string directory)
    {
        if (directory.Trim('/').Length == 0) throw new ArgumentException("Refusing to delete the root of the disk.", nameof(directory));
        await foreach (var page in List(directory, recursive: true))   // a page has at most 1000 objects, which is also the limit of a delete
            if (page.S3Objects is { Count: > 0 } objects)
                await client.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = bucket, Objects = [.. objects.Select(o => new KeyVersion { Key = o.Key })] });
    }

    public async Task Copy(string from, string to)
    {
        if (Key(from) == Key(to)) return;
        await client.CopyObjectAsync(new CopyObjectRequest { SourceBucket = bucket, SourceKey = Key(from), DestinationBucket = bucket, DestinationKey = Key(to) });
    }

    public async Task<DateTimeOffset> LastModified(string path) =>
        new(DateTime.SpecifyKind((await client.GetObjectMetadataAsync(bucket, Key(path))).LastModified!.Value.ToUniversalTime(), DateTimeKind.Utc));

    public async Task<string> MimeType(string path) => (await client.GetObjectMetadataAsync(bucket, Key(path))).Headers.ContentType;

    public async Task<Visibility> GetVisibility(string path)
    {
        var acl = await client.GetObjectAclAsync(new GetObjectAclRequest { BucketName = bucket, Key = Key(path) });
        return (acl.Grants ?? []).Any(g => g.Grantee?.URI == "http://acs.amazonaws.com/groups/global/AllUsers" && (g.Permission == S3Permission.READ || g.Permission == S3Permission.FULL_CONTROL))
            ? Visibility.Public : Visibility.Private;
    }

    public Task SetVisibility(string path, Visibility visibility) => client.PutObjectAclAsync(new PutObjectAclRequest
    {
        BucketName = bucket, Key = Key(path), ACL = visibility == Visibility.Public ? S3CannedACL.PublicRead : S3CannedACL.Private,
    });

    string Relative(string key) => string.IsNullOrEmpty(root) ? key : key[(root.Length + 1)..];

    // Tools such as the AWS console mark an empty folder with an object whose name ends in "/".
    IEnumerable<string> FilesOf(ListObjectsV2Response page) => (page.S3Objects ?? []).Where(o => !o.Key.EndsWith('/')).Select(o => Relative(o.Key));

    async IAsyncEnumerable<ListObjectsV2Response> List(string directory, bool recursive)
    {
        var prefix = Key(directory).TrimEnd('/');
        var request = new ListObjectsV2Request { BucketName = bucket, Prefix = prefix.Length > 0 ? prefix + "/" : null, Delimiter = recursive ? null : "/" };
        ListObjectsV2Response response;
        do
        {
            response = await client.ListObjectsV2Async(request);
            yield return response;
            request.ContinuationToken = response.NextContinuationToken;
        } while (response.IsTruncated == true);
    }

    public string Url(string path)
    {
        var key = string.Join("/", Key(path).Split('/').Select(Uri.EscapeDataString));
        if (url is { Length: > 0 }) return $"{url.TrimEnd('/')}/{key}";
        if (endpoint is { Length: > 0 }) return pathStyle ? $"{endpoint.TrimEnd('/')}/{bucket}/{key}" : $"{endpoint.TrimEnd('/')}/{key}";
        return $"https://{bucket}.s3.{region}.amazonaws.com/{key}";
    }

    public string TemporaryUrl(string path, TimeSpan expires) => client.GetPreSignedURL(new GetPreSignedUrlRequest
    {
        BucketName = bucket,
        Key = Key(path),
        Verb = HttpVerb.GET,
        Expires = Date.UtcNow.UtcDateTime.Add(expires),
        Protocol = endpoint?.StartsWith("http://", StringComparison.OrdinalIgnoreCase) == true ? Protocol.HTTP : Protocol.HTTPS,
    });
}
