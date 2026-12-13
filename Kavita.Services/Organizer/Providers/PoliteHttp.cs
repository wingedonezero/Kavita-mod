using System;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Flurl.Http;

namespace Kavita.Services.Organizer.Providers;

/// <summary>
/// Kavita-mod: requests to one provider, spaced out to the rate its owner asks for, with a plain User-Agent
/// naming the app (no personal details)
/// </summary>
public sealed class PoliteHttp(TimeSpan minInterval)
{
    public const string UserAgent = "Kavita-mod-organizer/1.0 (self-hosted library organizer)";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _last = DateTime.MinValue;

    /// <returns>The parsed JSON, or null when the provider answers 404</returns>
    public async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var wait = _last + minInterval - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            _last = DateTime.UtcNow;

            var response = await url
                .WithHeader("User-Agent", UserAgent)
                .WithHeader("Accept", "application/json")
                .WithTimeout(TimeSpan.FromSeconds(20))
                .AllowHttpStatus((int) HttpStatusCode.NotFound)
                .GetAsync(cancellationToken: ct);
            if (response.StatusCode == (int) HttpStatusCode.NotFound) return null;

            var text = await response.GetStringAsync();

            return JsonDocument.Parse(text);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// POSTs a JSON body (e.g. a GraphQL query) and returns the parsed answer. When the provider says "too many
    /// requests", waits as long as it asks (at most a minute) and tries once more.
    /// </summary>
    public async Task<JsonDocument?> PostJsonAsync(string url, object body, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                var wait = _last + minInterval - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
                _last = DateTime.UtcNow;

                var response = await url
                    .WithHeader("User-Agent", UserAgent)
                    .WithHeader("Accept", "application/json")
                    .WithTimeout(TimeSpan.FromSeconds(20))
                    .AllowHttpStatus((int) HttpStatusCode.NotFound, (int) HttpStatusCode.TooManyRequests)
                    .PostJsonAsync(body, cancellationToken: ct);
                if (response.StatusCode == (int) HttpStatusCode.NotFound) return null;
                if (response.StatusCode == (int) HttpStatusCode.TooManyRequests)
                {
                    if (attempt > 0) throw new InvalidOperationException("The provider is limiting requests; try again in a minute");
                    var retry = response.Headers.TryGetFirst("Retry-After", out var value) && int.TryParse(value, out var seconds)
                        ? Math.Clamp(seconds, 1, 60)
                        : 60;
                    await Task.Delay(TimeSpan.FromSeconds(retry), ct);
                    continue;
                }

                return JsonDocument.Parse(await response.GetStringAsync());
            }
        }
        finally
        {
            _gate.Release();
        }
    }
}

/// <summary>
/// Kavita-mod: small helpers for reading provider JSON without failing on missing fields
/// </summary>
internal static class Json
{
    public static string? Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? (string.IsNullOrWhiteSpace(v.GetString()) ? null : v.GetString()!.Trim())
            : null;

    public static int? Int(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)
            ? i
            : null;

    public static double? Num(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetDouble()
            : null;

    public static JsonElement Prop(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;

    public static System.Collections.Generic.IEnumerable<JsonElement> Arr(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray()
            : [];
}
