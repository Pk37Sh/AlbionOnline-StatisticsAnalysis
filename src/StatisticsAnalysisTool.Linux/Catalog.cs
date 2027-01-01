using System.Text.Json;

// Catalogue des objets et catégories de la recherche, construit depuis ao-bin-dumps et gardé en cache.
internal sealed class CatalogItem
{
    public int Index { get; set; }
    public string Unique { get; set; } = "";
    public string Name { get; set; } = "";
    public string English { get; set; } = "";
    public string[] Path { get; set; } = ["", "", "", ""]; // catégorie et 3 sous-catégories
    public int Tier => Unique.Length > 2 && Unique[0] == 'T' && char.IsDigit(Unique[1]) ? Unique[1] - '0' : 0;
    public int Level => Unique.Contains('@') && int.TryParse(Unique[(Unique.IndexOf('@') + 1)..], out var l) ? l : 0;
}

internal sealed class CatalogNode
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<CatalogNode> Children { get; set; } = new();
    public override string ToString() => Name;
}

internal sealed class Catalog
{
    public List<CatalogItem> Items { get; set; } = new();
    public List<CatalogNode> Categories { get; set; } = new();

    private const string Root = "https://raw.githubusercontent.com/ao-data/ao-bin-dumps/master/";
    private static readonly string Folder = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "albion-stats");

    public static async Task<Catalog> LoadAsync()
    {
        var cache = System.IO.Path.Combine(Folder, "catalog.json");
        if (File.Exists(cache) && DateTime.UtcNow - File.GetLastWriteTimeUtc(cache) < TimeSpan.FromDays(7))
            return JsonSerializer.Deserialize<Catalog>(await File.ReadAllTextAsync(cache))!;
        Directory.CreateDirectory(Folder);
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        async Task<JsonDocument> Get(string name)
        {
            await using var stream = await client.GetStreamAsync(Root + name);
            return await JsonDocument.ParseAsync(stream);
        }
        using var names = await Get("formatted/items.json");
        using var raw = await Get("items.json");
        using var texts = await Get("localization.json");
        var catalog = Build(names.RootElement, raw.RootElement.GetProperty("items"), texts.RootElement);
        await File.WriteAllTextAsync(cache, JsonSerializer.Serialize(catalog));
        return catalog;
    }

    // Un élément seul et une liste s'écrivent différemment dans ces fichiers.
    private static IEnumerable<JsonElement> Many(JsonElement e, string name) =>
        !e.TryGetProperty(name, out var v) ? [] : v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [v];

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private static Catalog Build(JsonElement names, JsonElement items, JsonElement texts)
    {
        var french = new Dictionary<string, string>();
        foreach (var unit in texts.GetProperty("tmx").GetProperty("body").GetProperty("tu").EnumerateArray())
        {
            var key = Str(unit, "@tuid");
            if (!key.StartsWith("@MARKETPLACEGUI_ROLLOUT_SHOP")) continue;
            foreach (var t in Many(unit, "tuv"))
                if (Str(t, "@xml:lang") == "FR-FR") french[key] = Str(t, "seg");
        }

        List<CatalogNode> Nodes(JsonElement parent, int depth)
        {
            var tag = depth == 0 ? "shopcategory" : depth == 1 ? "shopsubcategory" : $"shopsubcategory{depth}";
            return Many(parent, tag).Select(n =>
            {
                var id = Str(n, "@id");
                var key = $"@MARKETPLACEGUI_ROLLOUT_{(depth == 0 ? "SHOPCATEGORY" : "SHOPSUBCATEGORY")}_{id.ToUpperInvariant()}";
                return new CatalogNode { Id = id, Name = french.GetValueOrDefault(key, id), Children = depth < 3 ? Nodes(n, depth + 1) : new() };
            }).ToList();
        }

        var paths = new Dictionary<string, string[]>();
        foreach (var kind in items.EnumerateObject())
        {
            if (kind.Name.StartsWith('@') || kind.Name == "shopcategories") continue;
            foreach (var item in Many(items, kind.Name))
                paths[Str(item, "@uniquename")] = [Str(item, "@shopcategory"), Str(item, "@shopsubcategory1"), Str(item, "@shopsubcategory2"), Str(item, "@shopsubcategory3")];
        }

        var catalog = new Catalog { Categories = Nodes(items.GetProperty("shopcategories"), 0) };
        foreach (var e in names.EnumerateArray())
        {
            if (!int.TryParse(Str(e, "Index"), out var index)) continue;
            var unique = Str(e, "UniqueName");
            var localized = e.TryGetProperty("LocalizedNames", out var n) ? n : default;
            var fr = Str(localized, "FR-FR");
            var item = new CatalogItem { Index = index, Unique = unique, Name = fr.Length > 0 ? fr : unique, English = Str(localized, "EN-US") };
            if (paths.TryGetValue(unique.Split('@')[0], out var path)) item.Path = path;
            catalog.Items.Add(item);
        }
        return catalog;
    }
}

internal sealed partial class DamageMeter
{
    // Valeur moyenne donnée par le jeu pour les objets consultés.
    public double GamePrice(int index)
    {
        lock (_sync) return _prices.GetValueOrDefault(index);
    }
}
