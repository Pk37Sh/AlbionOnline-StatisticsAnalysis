using System.Collections.Concurrent;
using System.Text.Json;

// Prix du marché (Albion Online Data Project), pour estimer la valeur d'un équipement.
internal static class Prices
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly ConcurrentDictionary<string, double> Known = new();
    public static volatile int Version; // change quand de nouveaux prix arrivent

    public static double Value(IEnumerable<int> items, string? server)
    {
        var host = server switch { "Amériques" => "west", "Asie" => "east", _ => "europe" };
        double total = 0;
        foreach (var index in items)
        {
            var name = ItemNames.Unique(index);
            if (name.Length == 0) continue;
            if (Known.TryGetValue(host + name, out var price)) total += price;
            else if (Known.TryAdd(host + name, 0)) _ = LoadAsync(host, name);
        }
        return total;
    }

    private static async Task LoadAsync(string host, string name)
    {
        try
        {
            var url = $"https://{host}.albion-online-data.com/api/v2/stats/prices/{Uri.EscapeDataString(name)}.json";
            using var document = JsonDocument.Parse(await Client.GetStringAsync(url));
            var prices = document.RootElement.EnumerateArray()
                .Select(e => e.GetProperty("sell_price_min").GetDouble())
                .Where(x => x > 0).OrderBy(x => x).ToList();
            if (prices.Count == 0) return;
            Known[host + name] = prices[prices.Count / 2]; // prix médian entre les villes
            Version++;
        }
        catch (Exception e) { Console.Error.WriteLine($"Prix de {name} indisponible : {e.Message}"); }
    }
}
