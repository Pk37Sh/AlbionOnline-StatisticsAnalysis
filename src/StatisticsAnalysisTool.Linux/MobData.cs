using System.Text.Json;

// Fiches des monstres (mobs.json) et noms français (localization.json), gardés une semaine.
internal static class MobData
{
    internal sealed record Mob(string Id, string Name, string Code, Dictionary<string, string> Values)
    {
        public string Get(string key) => Values.GetValueOrDefault(key, "");
    }

    private const int IndexOffset = 16; // index du jeu -> position dans mobs.json (comme MobsData)
    private const string Root = "https://raw.githubusercontent.com/ao-data/ao-bin-dumps/master/";

    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "albion-stats");

    public static volatile IReadOnlyList<Mob> All = [];
    private static volatile Dictionary<string, Mob> _byId = new();

    public static Mob? ByIndex(int index) => index - IndexOffset is var i && i >= 0 && i < All.Count ? All[i] : null;
    public static Mob? ById(string id) => _byId.GetValueOrDefault(id);

    public static async Task LoadAsync()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var mobsFile = Path.Combine(Folder, "mobs.json");
            var namesFile = Path.Combine(Folder, "mob-names.json");
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };

            if (Old(mobsFile)) await File.WriteAllBytesAsync(mobsFile, await client.GetByteArrayAsync(Root + "mobs.json"));
            if (Old(namesFile))
            {
                // Le fichier de langue est énorme : on ne garde que les noms français des monstres.
                using var all = JsonDocument.Parse(await client.GetByteArrayAsync(Root + "localization.json"));
                var french = new Dictionary<string, string>();
                foreach (var entry in all.RootElement.GetProperty("tmx").GetProperty("body").GetProperty("tu").EnumerateArray())
                {
                    var key = entry.GetProperty("@tuid").GetString() ?? "";
                    if (!key.StartsWith("@MOB_") || entry.GetProperty("tuv").ValueKind != JsonValueKind.Array) continue;
                    foreach (var language in entry.GetProperty("tuv").EnumerateArray())
                        if (language.GetProperty("@xml:lang").GetString() == "FR-FR" && language.TryGetProperty("seg", out var text)
                            && text.ValueKind == JsonValueKind.String)
                            french[key] = text.GetString()!;
                }
                await File.WriteAllTextAsync(namesFile, JsonSerializer.Serialize(french));
            }

            var names = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(namesFile)) ?? new();
            using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(mobsFile));
            var raw = document.RootElement.GetProperty("Mobs").GetProperty("Mob").EnumerateArray()
                .Select(m => m.EnumerateObject()
                    .Where(p => p.Value.ValueKind == JsonValueKind.String && p.Name.StartsWith('@'))
                    .ToDictionary(p => p.Name[1..], p => p.Value.GetString()!))
                .ToList();

            // Sans nom propre, un monstre prend celui d'un autre avec la même faction et le même portrait.
            static string Look(Dictionary<string, string> v) => (v.GetValueOrDefault("faction", "") + "|" + v.GetValueOrDefault("avatar", "")).ToUpperInvariant();
            var byLook = raw.Where(v => names.ContainsKey(v.GetValueOrDefault("namelocatag", "")))
                .GroupBy(Look).ToDictionary(g => g.Key, g => names[g.First()["namelocatag"]]);

            var mobs = raw.Select(v =>
            {
                var id = v.GetValueOrDefault("uniquename", "");
                var tag = v.GetValueOrDefault("namelocatag", "");
                var name = names.GetValueOrDefault(tag) ?? names.GetValueOrDefault("@MOB_" + id) ?? byLook.GetValueOrDefault(Look(v)) ?? id;
                return new Mob(id, name, tag.Length > 0 ? tag : id, v);
            }).ToList();

            _byId = mobs.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
            All = mobs;
        }
        catch (Exception e) { Console.Error.WriteLine("Liste des monstres indisponible : " + e.Message); }
    }

    private static bool Old(string file) => !File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(7);
}
