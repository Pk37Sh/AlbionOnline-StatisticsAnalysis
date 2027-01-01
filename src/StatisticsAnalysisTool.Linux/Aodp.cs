using System.Net;

// Toutes les demandes à Albion Online Data Project passent par ici : une à la fois, espacées,
// gardées 5 minutes, et en pause après un refus (429).
internal static class Aodp
{
    private static readonly HttpClient Client = Create();
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly Dictionary<string, (DateTime At, string Body)> Cache = new();
    private static DateTime _last, _pausedUntil;

    private static HttpClient Create()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AlbionStatsLinux/1.0");
        return client;
    }

    public static async Task<string> GetStringAsync(string url)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Cache.TryGetValue(url, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(5)) return hit.Body;
            if (DateTime.UtcNow < _pausedUntil)
                throw new HttpRequestException($"trop de demandes, réessaie à {_pausedUntil.ToLocalTime():HH:mm:ss}");
            var wait = _last.AddSeconds(1.5) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait).ConfigureAwait(false);
            _last = DateTime.UtcNow;
            Console.Error.WriteLine($"AODP {DateTime.Now:HH:mm:ss} {(url.Length > 140 ? url[..140] + "…" : url)}");
            using var response = await Client.GetAsync(url).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests) _pausedUntil = DateTime.UtcNow.AddMinutes(2);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            Cache[url] = (DateTime.UtcNow, body);
            return body;
        }
        finally { Gate.Release(); }
    }
}
