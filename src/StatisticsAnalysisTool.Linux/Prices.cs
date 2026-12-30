using System.Text.Json;

// Prix du marché (Albion Online Data Project), pour estimer la valeur d'un équipement.
// Les objets sont demandés en un seul appel : le service refuse les appels trop nombreux (429).
internal static class Prices
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly Dictionary<string, double> Known = new(); // "serveur|objet" -> prix
    private static readonly HashSet<string> Wanted = new();
    private static readonly object Gate = new();
    private static bool _loading;
    public static volatile int Version; // change quand de nouveaux prix arrivent

    public static double Value(IEnumerable<int> items, string? server)
    {
        var host = server switch { "Amériques" => "west", "Asie" => "east", _ => "europe" };
        double total = 0;
        lock (Gate)
        {
            foreach (var index in items)
            {
                var name = ItemNames.Unique(index);
                if (name.Length == 0) continue;
                if (Known.TryGetValue(host + "|" + name, out var price)) total += price;
                else Wanted.Add(host + "|" + name);
            }
            if (Wanted.Count > 0 && !_loading)
            {
                _loading = true;
                _ = Task.Run(LoadAsync);
            }
        }
        return total;
    }

    private static async Task LoadAsync()
    {
        while (true)
        {
            await Task.Delay(2000); // laisse la liste se remplir
            string host;
            List<string> batch;
            lock (Gate)
            {
                if (Wanted.Count == 0)
                {
                    _loading = false;
                    return;
                }
                host = Wanted.First().Split('|')[0];
                batch = Wanted.Where(k => k.StartsWith(host + "|")).Take(80).ToList();
            }

            try
            {
                var names = string.Join(",", batch.Select(k => Uri.EscapeDataString(k.Split('|')[1])));
                using var document = JsonDocument.Parse(await Client.GetStringAsync(
                    $"https://{host}.albion-online-data.com/api/v2/stats/prices/{names}.json"));
                var found = document.RootElement.EnumerateArray()
                    .Select(e => (Name: e.GetProperty("item_id").GetString() ?? "", Price: e.GetProperty("sell_price_min").GetDouble()))
                    .Where(x => x.Price > 0)
                    .GroupBy(x => x.Name)
                    .ToDictionary(g => g.Key, g => g.Select(x => x.Price).OrderBy(x => x).ElementAt(g.Count() / 2)); // médiane
                lock (Gate)
                {
                    foreach (var key in batch)
                    {
                        Known[key] = found.GetValueOrDefault(key.Split('|')[1]);
                        Wanted.Remove(key);
                    }
                }
                Version++;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("Prix indisponibles : " + e.Message);
                await Task.Delay(TimeSpan.FromSeconds(60));
            }
        }
    }
}
