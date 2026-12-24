using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace DotBlaze;

/// <summary>Call CreateTable from an application migration. Use only with bounded JSON mutations.</summary>
public sealed class Idempotency(Func<HttpContext, Task<(string Tenant, string User)?>> authorize) : IRouteMiddleware
{
    public static void CreateTable() => Schema.Create("api_receipts", t =>
    {
        t.Id();
        t.String("receipt", 64).Unique();
        t.String("fingerprint", 64);
        t.BigInteger("expires");
        t.Integer("status");
        t.Text("body").Nullable();
    });

    sealed class Receipt
    {
        public string Fingerprint { get; set; } = "";
        public long Expires { get; set; }
        public int Status { get; set; }
        public string Body { get; set; } = "";
    }

    static string Hash(params string[] fields) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(fields)));
    sealed class FailedResponse : Exception;

    public async Task Handle(HttpContext context, Func<Task> next)
    {
        var request = context.Request;
        var response = context.Response;
        if (await authorize(context) is not { } scope || string.IsNullOrEmpty(scope.Tenant) || string.IsNullOrEmpty(scope.User))
        { response.StatusCode = 403; return; }
        var key = request.Headers["Idempotency-Key"];
        if (key.Count != 1 || string.IsNullOrWhiteSpace(key[0]) || key[0]!.Length > 128)
        { response.StatusCode = 400; return; }

        if (request.ContentLength > 2 * 1024 * 1024) { response.StatusCode = 413; return; }
        request.EnableBuffering(bufferLimit: 2 * 1024 * 1024);
        byte[] digest;
        try { digest = await SHA256.HashDataAsync(request.Body, context.RequestAborted); }
        catch (IOException) when (!context.RequestAborted.IsCancellationRequested) { response.StatusCode = 413; return; }
        request.Body.Position = 0;
        var receipt = Hash(scope.Tenant, scope.User, request.Method, request.PathBase + request.Path, key[0]!);
        var fingerprint = Hash(request.QueryString.Value ?? "", request.ContentType ?? "", Convert.ToHexString(digest));
        var now = Date.UtcNow.ToUnixTimeSeconds();
        TableQuery Rows() => DB.Connection().OnWriteConnection().Table("api_receipts").Where("receipt", receipt);
        using var buffer = new MemoryStream();
        var original = response.Body;
        var claimed = false;
        void Replay(Receipt previous)
        {
            if (previous.Fingerprint != fingerprint || previous.Status is < 200 or >= 300)
            { response.StatusCode = 409; return; }
            response.StatusCode = previous.Status;
            response.ContentType = "application/json; charset=utf-8";
            buffer.Write(Convert.FromBase64String(previous.Body));
        }
        try
        {
            await DB.Transaction(async () =>
            {
                // Deleting a missing key first can deadlock concurrent inserts on InnoDB gap locks.
                if (await Rows().First<Receipt>() is { } previous)
                {
                    if (previous.Expires > now)
                    {
                        Replay(previous);
                        return;
                    }
                    await Rows().Where("expires", "<=", now).Delete();
                }
                await DB.Table("api_receipts").Insert(new { receipt, fingerprint, expires = now + 86400, status = 0 });
                claimed = true;
                response.Body = buffer;
                await next();
                if (response.StatusCode is < 200 or >= 300) throw new FailedResponse();
                if (buffer.Length > 1048576 || response.ContentType?.Split(';')[0] != "application/json")
                    throw new InvalidOperationException("Idempotency requires a JSON response up to 1 MiB.");
                await Rows().Update(new { status = response.StatusCode, body = Convert.ToBase64String(buffer.ToArray()) });
            });
        }
        catch (FailedResponse) { }
        catch (System.Data.Common.DbException) when (!claimed)
        {
            // Concurrent inserts may race on PostgreSQL. Read the winner only after our transaction rolls back.
            if (await Rows().Where("expires", ">", now).First<Receipt>() is not { } winner) throw;
            if (await authorize(context) != scope) { response.StatusCode = 403; return; }
            Replay(winner);
        }
        finally { response.Body = original; }
        buffer.Position = 0;
        await buffer.CopyToAsync(original, context.RequestAborted);
    }
}
