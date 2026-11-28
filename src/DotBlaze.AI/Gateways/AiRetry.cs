using System.Globalization;
using System.Net;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>
/// Retries one provider's rate-limited or temporarily failing HTTP requests before failover moves to the next provider.
/// Configured per provider: <c>ai:providers:{name}:retry:times</c> (default 2, 0 disables),
/// <c>retry:delay</c> (base backoff in seconds, default 1) and <c>retry:max_delay</c> (seconds, default 30).
/// </summary>
internal sealed record AiRetry(int Times, TimeSpan Delay, TimeSpan MaxDelay)
{
    internal static AiRetry From(IConfigurationSection provider)
    {
        var section = provider.GetSection("retry");
        var times = Number(section, "times", 2);
        var delay = Number(section, "delay", 1);
        var max = Number(section, "max_delay", 30);
        if (times < 0 || times > 10) throw new ArgumentException($"{section.Path}:times must be between 0 and 10.");
        if (delay < 0 || max < 0) throw new ArgumentException($"{section.Path} delays must not be negative.");
        return new((int)times, TimeSpan.FromSeconds(delay), TimeSpan.FromSeconds(max));
    }

    static double Number(IConfigurationSection section, string key, double fallback) =>
        section[key] is not { } value ? fallback
        : double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number
        : throw new ArgumentException($"{section.Path}:{key} must be a number.");

    /// <summary>
    /// Sends a request built by <paramref name="create"/>, building a fresh one for each attempt. Only failures that happen before
    /// a successful response starts are retried, so streamed output is never replayed. Requests with remote side effects
    /// (uploads, created stores, stored or background responses) are retried only after 429, which means the provider rejected them.
    /// A failed final attempt is returned unchanged for the caller's error handling and failover.
    /// </summary>
    internal async Task<HttpResponseMessage> Send(HttpClient client, Func<HttpRequestMessage> create, bool sideEffects, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage response;
            using (var request = create())
            {
                try { response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken); }
                // A connection failure without a status (refused, reset, DNS); timeouts and cancellation are not retried.
                catch (HttpRequestException e) when (e.StatusCode is null && !sideEffects && attempt < Times && !cancellationToken.IsCancellationRequested)
                {
                    await Task.Delay(Backoff(attempt), cancellationToken);
                    continue;
                }
            }
            if (response.IsSuccessStatusCode || attempt >= Times || !Retryable(response.StatusCode, sideEffects)
                || await Wait(response, attempt, cancellationToken) is not { } delay)
                return response;
            response.Dispose();
            await Task.Delay(delay, cancellationToken);
        }
    }

    static bool Retryable(HttpStatusCode status, bool sideEffects) => sideEffects
        ? status == HttpStatusCode.TooManyRequests
        : (int)status is 408 or 429 or 500 or 502 or 503 or 504 or 529;

    /// <summary>
    /// The provider's requested wait (Retry-After, retry-after-ms, or Google's RetryInfo), or exponential backoff.
    /// Null when the provider asks for longer than <see cref="MaxDelay"/>.
    /// </summary>
    internal async Task<TimeSpan?> Wait(HttpResponseMessage response, int attempt, CancellationToken cancellationToken)
    {
        if ((RetryAfter(response) ?? await BodyRetryDelay(response, cancellationToken)) is not { } requested) return Backoff(attempt);
        return requested <= MaxDelay ? requested : null;
    }

    static readonly System.Text.RegularExpressions.Regex retryDelay =
        new("\"retryDelay\"\\s*:\\s*\"(\\d+(?:\\.\\d+)?)s\"", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Google APIs send the wait as a google.rpc.RetryInfo detail in the error body (for example "retryDelay": "9219s" once a daily
    /// quota is spent) rather than a Retry-After header. The body is buffered so the caller can still read the error afterwards.
    /// </summary>
    static async Task<TimeSpan?> BodyRetryDelay(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await response.Content.LoadIntoBufferAsync(64 * 1024, cancellationToken);
            var match = retryDelay.Match(await response.Content.ReadAsStringAsync(cancellationToken));
            return match.Success ? TimeSpan.FromSeconds(double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)) : null;
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or IOException) { return null; }
    }

    TimeSpan Backoff(int attempt)
    {
        var exponential = Delay.TotalMilliseconds * Math.Pow(2, attempt);
        // Full jitter in [50%, 100%] spreads retries from concurrent workers.
        var jittered = exponential * (0.5 + Random.Shared.NextDouble() / 2);
        return TimeSpan.FromMilliseconds(Math.Min(jittered, MaxDelay.TotalMilliseconds));
    }

    static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        // OpenAI and Azure also send millisecond precision.
        if (response.Headers.TryGetValues("retry-after-ms", out var ms)
            && double.TryParse(ms.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var milliseconds) && milliseconds >= 0)
            return TimeSpan.FromMilliseconds(milliseconds);
        if (response.Headers.RetryAfter is { } header)
        {
            if (header.Delta is { } delta) return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
            if (header.Date is { } date) return date - DateTimeOffset.UtcNow is var until && until > TimeSpan.Zero ? until : TimeSpan.Zero;
        }
        return null;
    }
}
