using System.Text.Json;
using System.Text.RegularExpressions;

// Fiche d'un objet (statistiques et sorts), lue dans les fichiers ao-bin-dumps gardés en cache.
internal sealed record SpellInfo(string Id, string Icon, string Name, string Description, string Category, bool Passive,
    string Energy, string Casting, string Range, string Cooldown);

internal sealed class ItemData
{
    private const string Root = "https://raw.githubusercontent.com/ao-data/ao-bin-dumps/master/";
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "albion-stats");

    private readonly Dictionary<string, JsonElement> _items = new();
    private readonly Dictionary<string, (JsonElement Spell, bool Passive)> _spells = new();
    private Dictionary<string, string> _texts = new();
    public readonly Dictionary<string, double> Max = new(); // plus grande valeur de chaque statistique

    public static readonly string[] Stats = ["@itempower", "@attackdamage", "@attackspeed", "@attackrange", "@hitpointsregenerationbonus"];

    private static Task<ItemData>? _shared;

    // Un seul chargement pour toute l'application (appelé par l'interface) ; recommencé après un échec.
    public static Task<ItemData> SharedAsync()
    {
        if (_shared is null || _shared.IsFaulted) _shared = Task.Run(() => LoadAsync());
        return _shared;
    }

    private static async Task<ItemData> LoadAsync()
    {
        Directory.CreateDirectory(Folder);
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        async Task<string> File_(string name, string local)
        {
            var file = Path.Combine(Folder, local);
            if (!File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(7))
            {
                await File.WriteAllBytesAsync(file + ".tmp", await client.GetByteArrayAsync(Root + name));
                File.Move(file + ".tmp", file, true);
            }
            return file;
        }
        async Task<JsonDocument> Json(string file)
        {
            await using var stream = File.OpenRead(file);
            return await JsonDocument.ParseAsync(stream);
        }

        var data = new ItemData();
        var textFile = Path.Combine(Folder, "spells-fr.json");
        if (File.Exists(textFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(textFile) < TimeSpan.FromDays(7))
            data._texts = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(textFile))!;
        else
        {
            using var all = await Json(await File_("localization.json", "localization.json"));
            foreach (var unit in all.RootElement.GetProperty("tmx").GetProperty("body").GetProperty("tu").EnumerateArray())
            {
                var key = Str(unit, "@tuid");
                if (!key.StartsWith("@SPELLS_")) continue;
                foreach (var t in Many(unit, "tuv"))
                    if (Str(t, "@xml:lang") == "FR-FR") data._texts[key] = Str(t, "seg");
            }
            await File.WriteAllTextAsync(textFile, JsonSerializer.Serialize(data._texts));
        }

        using var items = await Json(await File_("items.json", "items-raw.json"));
        foreach (var kind in items.RootElement.GetProperty("items").EnumerateObject())
        {
            if (kind.Name.StartsWith('@') || kind.Name == "shopcategories") continue;
            foreach (var item in Many(items.RootElement.GetProperty("items"), kind.Name))
            {
                data._items[Str(item, "@uniquename")] = item.Clone();
                foreach (var stat in Stats)
                    data.Max[stat] = Math.Max(data.Max.GetValueOrDefault(stat), Num(item, stat));
            }
        }
        using var spells = await Json(await File_("spells.json", "spells.json"));
        var root = spells.RootElement.GetProperty("spells");
        foreach (var kind in new[] { "activespell", "passivespell", "togglespell" })
            foreach (var spell in Many(root, kind))
                data._spells[Str(spell, "@uniquename")] = (spell.Clone(), kind == "passivespell");
        return data;
    }

    private static IEnumerable<JsonElement> Many(JsonElement e, string name) =>
        e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v) ? []
        : v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [v];

    public static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    public static double Num(JsonElement e, string name) =>
        double.TryParse(Str(e, name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;

    public JsonElement? Item(string unique) => _items.TryGetValue(unique.Split('@')[0], out var item) ? item : null;

    // Puissance d'objet, qui dépend de l'enchantement.
    public static double Power(JsonElement item, int level)
    {
        if (level > 0 && item.TryGetProperty("enchantments", out var list))
            foreach (var e in Many(list, "enchantment"))
                if (Num(e, "@enchantmentlevel") == level && Num(e, "@itempower") > 0) return Num(e, "@itempower");
        return Num(item, "@itempower");
    }

    public List<SpellInfo> Spells(JsonElement item)
    {
        var result = new List<SpellInfo>();
        for (var depth = 0; depth < 4; depth++)
        {
            if (!item.TryGetProperty("craftingspelllist", out var list)) break;
            foreach (var entry in Many(list, "craftspell"))
            {
                var id = Str(entry, "@uniquename");
                if (!_spells.TryGetValue(id, out var found)) continue;
                var s = found.Spell;
                var nameKey = Str(s, "@namelocatag") is { Length: > 0 } n ? n : "@SPELLS_" + id;
                var descKey = Str(s, "@descriptionlocatag") is { Length: > 0 } d ? d : nameKey + "_DESC";
                var description = _texts.GetValueOrDefault(descKey, "");
                // Les chiffres calculés par le jeu ne sont pas reproduits.
                description = Regex.Replace(Regex.Replace(description, @"\{\d+\}", "…"), @"\[[^\]]*\]|<[^>]*>", "");
                result.Add(new SpellInfo(id, Str(s, "@uisprite"), _texts.GetValueOrDefault(nameKey, id), description, Str(s, "@category"),
                    found.Passive, Str(s, "@energyusage"), Str(s, "@castingtime"), Str(s, "@castrange"), Str(s, "@recastdelay")));
            }
            // Certains objets reprennent la liste d'un autre.
            if (result.Count > 0 || Item(Str(list, "@reference")) is not { } other) break;
            item = other;
        }
        return result;
    }
}
