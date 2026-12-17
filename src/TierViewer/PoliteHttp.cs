using System.Net;
using System.Net.Http;
using System.Text;

namespace TierViewer;

/// <summary>
/// Requests to sites without an official API (or with tight limits): one at a time per host, spaced apart,
/// answers kept for the run, and after a refusal (429, 503, 509, a block page) the host rests for a while.
/// Uses the shared client with the honest user agent.
/// </summary>
static class PoliteHttp
{
    sealed class Host
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public DateTime Next = DateTime.MinValue;
        public DateTime RestUntil = DateTime.MinValue;
        public TimeSpan Rest = TimeSpan.FromMinutes(5);
    }

    static readonly Dictionary<string, Host> Hosts = new();
    static readonly Dictionary<string, string?> Cache = new();

    static Host For(string host)
    {
        lock (Hosts)
            return Hosts.TryGetValue(host, out var h) ? h : Hosts[host] = new Host();
    }

    /// <summary>When a host that refused us may be asked again, or null.</summary>
    public static DateTime? RestingUntil(string host)
    {
        var h = For(host);
        return DateTime.UtcNow < h.RestUntil ? h.RestUntil : null;
    }

    static string RestMessage(string host, DateTime until) =>
        L.F("lookup.resting", "{0} asked us to slow down; try again after {1:HH:mm}", host, until.ToLocalTime());

    /// <summary>GET (or POST with a JSON body) and return the text; null on 404. <paramref name="okStatus"/> lists extra
    /// statuses whose body is still the answer (E-Hentai sends its listing with 451 in some countries).</summary>
    public static async Task<string?> Text(string url, CancellationToken ct, double spacingSeconds = 1.0, string? jsonBody = null,
        params HttpStatusCode[] okStatus)
    {
        var key = (jsonBody == null ? "GET " : "POST ") + url + "\n" + jsonBody;
        lock (Cache) if (Cache.TryGetValue(key, out var hit)) return hit;
        var host = new Uri(url).Host;
        var h = For(host);
        await h.Gate.WaitAsync(ct);
        try
        {
            lock (Cache) if (Cache.TryGetValue(key, out var hit)) return hit;
            if (DateTime.UtcNow < h.RestUntil) throw new InvalidOperationException(RestMessage(host, h.RestUntil));
            var wait = h.Next - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            using var req = new HttpRequestMessage(jsonBody == null ? HttpMethod.Get : HttpMethod.Post, url);
            if (jsonBody != null) req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            HttpResponseMessage res;
            try { res = await Http.Client.SendAsync(req, ct); }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
            {
                // Unreachable (down, timed out): don't make every later search wait out the timeout again.
                h.RestUntil = DateTime.UtcNow + TimeSpan.FromMinutes(2);
                throw;
            }
            finally { h.Next = DateTime.UtcNow + TimeSpan.FromSeconds(spacingSeconds); }
            using (res)
            {
                var code = (int)res.StatusCode;
                if (res.StatusCode == HttpStatusCode.NotFound) { lock (Cache) Cache[key] = null; return null; }
                if (code is 429 or 503 or 509 || code == 403 && !okStatus.Contains(res.StatusCode))
                {
                    var retry = res.Headers.RetryAfter?.Delta;
                    h.RestUntil = DateTime.UtcNow + (retry is { } r && r > TimeSpan.Zero && r < TimeSpan.FromHours(2) ? r : h.Rest);
                    h.Rest = TimeSpan.FromMinutes(Math.Min(60, h.Rest.TotalMinutes * 2));
                    throw new InvalidOperationException(RestMessage(host, h.RestUntil));
                }
                if (!res.IsSuccessStatusCode && !okStatus.Contains(res.StatusCode))
                    throw new InvalidOperationException(L.F("lookup.answered", "the site answered {0} {1}", code, res.ReasonPhrase));
                var body = await res.Content.ReadAsStringAsync(ct);
                lock (Cache) Cache[key] = body;
                return body;
            }
        }
        finally { h.Gate.Release(); }
    }
}
