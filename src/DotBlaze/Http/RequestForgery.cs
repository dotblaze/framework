using Microsoft.AspNetCore.Antiforgery;

namespace DotBlaze;

/// <summary>
/// Is an unsafe request sent by the application's own pages? Browsers say where a request comes from in the
/// <c>Sec-Fetch-Site</c> header, which scripts cannot set. Without a sufficient answer, the CSRF token decides.
/// </summary>
internal static class RequestForgery
{
    /// <summary>Null when the request may continue, otherwise the error: 419, or 403 with <c>session.csrf.origin_only</c>.</summary>
    public static async Task<HttpException?> Check(HttpContext context, IAntiforgery antiforgery)
    {
        // Without configuration (a middleware tested on its own), the strict defaults apply.
        var config = context.RequestServices?.GetService<IConfiguration>();
        // Exactly one value: a duplicate header is not something a browser sends.
        var site = context.Request.Headers["Sec-Fetch-Site"] is [{ } value] ? value : null;
        if (site == "same-origin" || (site == "same-site" && config?.GetValue("session:csrf:allow_same_site", false) == true)) return null;
        if (config?.GetValue("session:csrf:origin_only", false) == true) return new HttpException(403, "This request was not sent by the application's own pages.");
        return await antiforgery.IsRequestValidAsync(context) ? null : new HttpException(419, "CSRF token mismatch.");
    }
}
