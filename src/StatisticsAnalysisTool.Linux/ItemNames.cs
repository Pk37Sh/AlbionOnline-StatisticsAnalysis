using System.Text.Json;

// Noms français des objets, tirés d'ao-bin-dumps et gardés en cache local.
internal static class ItemNames
{
    private const string Url = "https://raw.githubusercontent.com/ao-data/ao-bin-dumps/master/formatted/items.json";
    private static volatile Dictionary<int, string> _names = new();

    private static volatile Dictionary<int, string> _unique = new();

    private static volatile Dictionary<string, string> _byUnique = new();
    private static Task? _loading;

    public static bool Loaded => _unique.Count > 0;

    public static string Get(string unique) => _byUnique.GetValueOrDefault(unique, unique);

    // Le chargement lancé au démarrage, pour que les fiches puissent l'attendre.
    public static Task LoadedAsync() => _loading ?? LoadAsync();

    public static string Unique(int index) => _unique.GetValueOrDefault(index, "");

    public static string Get(int index) => _names.TryGetValue(index, out var name) ? name : $"Objet n°{index}";

    public static Task LoadAsync() => _loading = ReadAsync();

    private static async Task ReadAsync()
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "albion-stats");
            var file = Path.Combine(folder, "items.json");
            // Nouveau téléchargement après 7 jours, pour suivre les mises à jour du jeu.
            if (!File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(7))
            {
                Directory.CreateDirectory(folder);
                using var client = new HttpClient();
                await File.WriteAllBytesAsync(file + ".tmp", await client.GetByteArrayAsync(Url));
                File.Move(file + ".tmp", file, true);
            }
            _names = Parse(file);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Noms des objets indisponibles : " + e.Message);
        }
    }

    private static Dictionary<int, string> Parse(string file)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(file));
        var names = new Dictionary<int, string>();
        var uniques = new Dictionary<int, string>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (!int.TryParse(item.GetProperty("Index").GetString(), out var index)) continue;
            var unique = item.GetProperty("UniqueName").GetString() ?? "";
            var name = unique;
            uniques[index] = unique;
            if (item.TryGetProperty("LocalizedNames", out var localized) && localized.ValueKind == JsonValueKind.Object
                && localized.TryGetProperty("FR-FR", out var french))
            {
                name = french.GetString() ?? unique;
            }

            // Palier et enchantement, par exemple (T5.1).
            if (unique.Length > 2 && unique[0] == 'T' && char.IsDigit(unique[1]))
            {
                var at = unique.IndexOf('@');
                name += at < 0 ? $" (T{unique[1]})" : $" (T{unique[1]}.{unique[(at + 1)..]})";
            }
            names[index] = name;
        }
        _unique = uniques;
        _byUnique = uniques.Where(x => x.Value.Length > 0).DistinctBy(x => x.Value).ToDictionary(x => x.Value, x => names[x.Key]);
        return names;
    }
}
