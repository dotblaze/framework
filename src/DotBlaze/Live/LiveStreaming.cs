using System.Reflection;
using System.Text.Json;

namespace DotBlaze;

/// <summary>Flushes action output before completion; the signed final snapshot still uses the normal update protocol.</summary>
internal static class LiveStreaming
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static async Task<IResult> Update(HttpContext context, LiveManager live, LiveRequest request, ILogger logger)
    {
        var sent = false;
        // Actions may await concurrent producers; keep each NDJSON frame intact.
        using var gate = new SemaphoreSlim(1);
        async Task Send(object value)
        {
            await gate.WaitAsync(context.RequestAborted);
            try
            {
                if (!sent)
                {
                    context.Response.ContentType = "application/x-ndjson; charset=utf-8";
                    context.Response.Headers.CacheControl = "no-store";
                    context.Response.Headers["X-Accel-Buffering"] = "no";
                    sent = true;
                }
                await context.Response.WriteAsync(JsonSerializer.Serialize(value, Json) + "\n", context.RequestAborted);
                await context.Response.Body.FlushAsync(context.RequestAborted);
            }
            finally { gate.Release(); }
        }

        try
        {
            var result = await live.Update(request, frame => Send(new { stream = frame }));
            // No Stream() call: preserve status codes, redirects, and the ordinary JSON response.
            if (!sent) return result;
            await Send(new { result = ((IValueHttpResult)result).Value });
        }
        catch (Exception e) when (!context.RequestAborted.IsCancellationRequested)
        {
            var error = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
            var status = error switch { LiveException l => l.Status, AuthorizationException => 403, ModelNotFoundException => 404, HttpException h => h.StatusCode, _ => 500 };
            if (status == 500) logger.LogError(error, "Live streaming action failed");
            var message = status == 500 ? "The component update failed." : error.Message;
            if (!sent) return Results.Json(new { message }, statusCode: status);
            await Send(new { error = new { message, status } });
        }
        return Results.Empty;
    }
}
