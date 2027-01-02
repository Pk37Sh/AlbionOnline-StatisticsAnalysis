using System.Text.Json;

// Reconnaît le type de carte (le « Sommaire » de l'original).
internal sealed record MapInfo(string Tier, string Zone, string Name, string Type, string Color, string Icon, IReadOnlyList<string> Markers);

internal static class Contents
{
    public const string Solo = "Donjon Solo", Group = "Donjon Groupe", Avalon = "Donjon Avalonien", Others = "Autres";

    public static readonly (string Name, string Color)[] All =
    [
        (Solo, "#3AD66B"), (Group, "#3AA6E8"), (Avalon, "#E8B23A"), ("Donjons statiques", "#B08968"),
        ("Routes avaloniennes", "#E5C766"), ("Hellgate", "#E5484D"), ("Donjon corrompu", "#FF6B2C"),
        ("Expédition", "#D84DFF"), ("Mists", "#7C4DFF"), ("Knightfall Abbey", "#A78BFA"),
        ("Profondeurs Abyssales", "#4C6EF5"), ("Ancient Lands", "#8BC34A"), ("Monde Ouvert", "#00C2A8"),
        ("Arène", "#F06292"), (Others, "#8A949E")
    ];

    private static readonly string Cache = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "albion-stats", "world.json");

    private static volatile Dictionary<string, string> _types = new(); // index de carte -> type
    private static volatile Dictionary<string, string> _mapNames = new();

    private static volatile Dictionary<string, string> _files = new(); // contient le palier, ex. _T5_
    private static volatile Dictionary<string, string[]> _markers = new(); // ressources de la carte
    public static bool Loaded => _types.Count > 0;

    // Les colonnes de « Historique des cartes » (ClusterInfo dans l'original).
    public static MapInfo Describe(string cluster, string source, string instance)
    {
        var id = cluster.ToUpperInvariant();
        var type = _types.GetValueOrDefault(cluster, "").ToUpperInvariant();
        var main = MapName(source) ?? source;
        var file = _files.GetValueOrDefault(cluster) ?? _files.GetValueOrDefault(source) ?? "";
        var tier = "?";
        string[] roman = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII"];
        for (var i = 0; i < roman.Length; i++)
            if (file.Contains($"_T{i + 1}_")) tier = roman[i];
        var markers = _markers.GetValueOrDefault(cluster) ?? [];

        MapInfo Info(string zone, string name, string color = "#323B43", string icon = "map_white_icon", string kind = "") =>
            new(tier, zone, name, kind, color, icon, markers);

        var instanced = id.Contains("HELLCLUSTER") ? "Hellgate"
            : id.Contains("RANDOMDUNGEON") ? "Donjon"
            : id.Contains("CORRUPTEDDUNGEON") ? "Donjon corrompu"
            : id.Contains("EXPEDITION") ? "Expédition"
            : id.Contains("MISTSDUNGEON") ? "Knightfall Abbey"
            : id.Contains("HELLDUNGEON") ? "Profondeurs Abyssales"
            : id.Contains("DRAGONAREA") ? "Ancient Lands"
            : null;
        if (instanced is not null) return Info(instanced, main);
        if (id.Contains("MISTS") && !id.StartsWith("DNG-MISTS-")) return Info("Mists", main, "#705BCF");
        if (id.Contains("ISLAND")) return Info("Île", instance, "#1F9E6E");
        if (id.Contains("HIDEOUT")) return Info("Repaire", instance, "#4B6EA0", "map_blue_icon");
        if (id.Contains("ARENA")) return Info("Arène", "");

        var shown = MapName(cluster) ?? cluster;
        if (type.Contains("TUNNEL"))
        {
            // Ex. TUNNEL_BLACK_LOW -> TunnelBlackLow, comme dans l'original.
            var kind = string.Concat(type[type.IndexOf("TUNNEL", StringComparison.Ordinal)..].Split('_', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part[..1] + part[1..].ToLowerInvariant()));
            return Info("Routes avaloniennes", shown, "#E9C86D", kind: kind);
        }
        if (type.StartsWith("DUNGEON_")) return Info("Donjons statiques", shown);
        if (type.Contains("SAFEAREA") || type.Contains("PLAYERCITY") || type == "HIDEOUT")
            return Info("Zone sans risque", shown, "#4B6EA0", "map_blue_icon");
        if (type.Contains("ISLAND")) return Info("Île", shown, "#1F9E6E");
        if (type.Contains("YELLOW")) return Info("Zone jaune", shown, "#F2A60D", "map_yellow_icon");
        if (type.Contains("RED")) return Info("Zone rouge", shown, "#D81320", "map_red_icon");
        if (type.Contains("BLACK")) return Info("Zone noire", shown, "#323B43", "map_black_icon");
        return Info("Zone inconnue", shown);
    }

    public static string? MapName(string cluster) => _mapNames.GetValueOrDefault(cluster);

    // Icône d'une zone : selon le contenu, sinon selon la couleur de la carte.
    public static string Icon(string content, string map = "") => content switch
    {
        Solo => "solo_dungeon",
        Group or "Donjons statiques" => "group_dungeon",
        Avalon => "raid_dungeon",
        "Routes avaloniennes" => "road_chest_group",
        "Ancient Lands" => "ancient_lands_portal_small",
        "Hellgate" => "hellgate",
        "Donjon corrompu" => "currupted_dungeon",
        "Expédition" => "dungeon",
        "Mists" => "shiny_common",
        "Knightfall Abbey" => "mists_dungeon",
        "Profondeurs Abyssales" => "abyssal_depths",
        _ => ZoneIcon(map)
    };

    private static string ZoneIcon(string map)
    {
        var id = _mapNames.FirstOrDefault(m => m.Value == map).Key;
        var type = id is null ? "" : _types.GetValueOrDefault(id, "");
        return type.Contains("BLACK") ? "map_black_icon" : type.Contains("RED") ? "map_red_icon"
            : type.Contains("YELLOW") ? "map_yellow_icon" : type.Contains("SAFEAREA") ? "map_blue_icon" : "map_white_icon";
    }

    // Télécharge la liste des cartes (environ 20 Mo), puis la garde une semaine.
    public static async Task LoadAsync()
    {
        try
        {
            if (!File.Exists(Cache) || DateTime.UtcNow - File.GetLastWriteTimeUtc(Cache) > TimeSpan.FromDays(7))
            {
                try
                {
                    using var client = new HttpClient();
                    var bytes = await client.GetByteArrayAsync(
                        "https://raw.githubusercontent.com/ao-data/ao-bin-dumps/master/cluster/world.json");
                    Directory.CreateDirectory(Path.GetDirectoryName(Cache)!);
                    await File.WriteAllBytesAsync(Cache + ".tmp", bytes);
                    File.Move(Cache + ".tmp", Cache, true);
                }
                catch (Exception e) when (File.Exists(Cache)) { Console.Error.WriteLine("Cartes non mises à jour : " + e.Message); }
            }

            using var document = JsonDocument.Parse(await File.ReadAllBytesAsync(Cache));
            var types = new Dictionary<string, string>();
            var names = new Dictionary<string, string>();
            var files = new Dictionary<string, string>();
            var markers = new Dictionary<string, string[]>();
            foreach (var cluster in document.RootElement.GetProperty("world").GetProperty("clusters").GetProperty("cluster").EnumerateArray())
                if (cluster.TryGetProperty("@id", out var id) && cluster.TryGetProperty("@type", out var type))
                {
                    types[id.GetString() ?? ""] = type.GetString() ?? "";
                    if (cluster.TryGetProperty("@displayname", out var display)) names[id.GetString() ?? ""] = display.GetString() ?? "";
                    if (cluster.TryGetProperty("@file", out var file)) files[id.GetString() ?? ""] = file.GetString() ?? "";
                    if (ResourceMarkers(cluster) is { Length: > 0 } found) markers[id.GetString() ?? ""] = found;
                }
            _files = files;
            _markers = markers;
            _mapNames = names;
            _types = types;
        }
        catch (Exception e) { Console.Error.WriteLine("Liste des cartes indisponible : " + e.Message); }
    }

    private static string[] ResourceMarkers(JsonElement cluster)
    {
        if (!cluster.TryGetProperty("minimapmarkers", out var list) || list.ValueKind != JsonValueKind.Object
            || !list.TryGetProperty("marker", out var marker)) return [];
        var items = marker.ValueKind == JsonValueKind.Array ? marker.EnumerateArray().ToArray() : [marker];
        return items.Select(m => m.TryGetProperty("@type", out var type) ? type.GetString()?.ToLowerInvariant() ?? "" : "")
            .Where(type => type is "wood" or "stone" or "ore" or "hide" or "fiber").ToArray();
    }

    public static bool IsRandomDungeon(string cluster) => cluster.Contains("RANDOMDUNGEON", StringComparison.OrdinalIgnoreCase);

    // Même ordre de tests que WorldData.GetMapType dans l'original.
    public static string Resolve(string cluster)
    {
        var id = cluster.ToUpperInvariant();
        if (id.Contains("HELLCLUSTER")) return "Hellgate";
        if (id.Contains("CORRUPTEDDUNGEON")) return "Donjon corrompu";
        if (id.Contains("ISLAND") || id.Contains("HIDEOUT")) return Others;
        if (id.Contains("EXPEDITION")) return "Expédition";
        if (id.Contains("ARENA")) return "Arène";
        if (id.Contains("MISTSDUNGEON")) return "Knightfall Abbey";
        if (id.Contains("MISTS") && !id.StartsWith("DNG-MISTS-")) return "Mists";
        if (id.Contains("HELLDUNGEON")) return "Profondeurs Abyssales";
        if (id.Contains("DRAGONAREA")) return "Ancient Lands";

        if (!_types.TryGetValue(cluster, out var type)) return Others;
        if (type.StartsWith("DUNGEON_") && !id.StartsWith("DNG-MISTS-")) return "Donjons statiques";
        if (type.Contains("TUNNEL")) return "Routes avaloniennes";
        return type.Contains("SAFEAREA") || type.Contains("YELLOW") || type.Contains("RED") || type.Contains("BLACK")
            ? "Monde Ouvert"
            : Others;
    }
}

internal sealed partial class DamageMeter
{
    private string? _content;
    private string? _exitMode; // dernier type de sortie de donjon aperçu
    private bool _inRandomDungeon, _modeKnown;
    private string _cluster = "";
    private int _visitStart; // premier enregistrement du donjon en cours

    public void SetCluster(string cluster, string instance = "")
    {
        if (cluster.Length == 0) return;
        lock (_sync)
        {
            // La même carte arrive deux fois (changement de zone puis Join) : une seule visite.
            var previous = _cluster;
            _cluster = cluster;
            if (cluster != previous)
            {
                ResetVaultMemory();
                AddMapVisit(cluster, instance);
            }
            if (Contents.IsRandomDungeon(cluster))
            {
                if (_inRandomDungeon) return;
                _inRandomDungeon = true;
                _modeKnown = false;
                FlushTime();
                _visitStart = _history.Count;
                SetContent(_exitMode ?? Contents.Others);
                EnterRun(_content!, cluster, true);
                Log("visit", 1);
            }
            else
            {
                _inRandomDungeon = false;
                _exitMode = null;
                var content = Contents.Resolve(cluster);
                if (cluster != previous)
                {
                    SetContent(content);
                    EnterRun(content, cluster);
                    Log("visit", 1);
                }
            }
        }
    }

    // Sortie de donjon : dehors, elle sert d'estimation ; dedans, seuls solo et avalonien sont sûrs.
    private void SeeDungeonExit(string name)
    {
        var sure = name.Contains("AVALON") ? Contents.Avalon
            : name.Contains("_SOLO") ? Contents.Solo
            : null;
        if (_inRandomDungeon)
        {
            if (sure is not null) ConfirmDungeon(sure);
        }
        else if (sure is not null || (name.Length > 1 && name[0] == 'T' && char.IsDigit(name[1])))
        {
            _exitMode = sure ?? Contents.Group;
        }
    }

    // Autels et coffres du donjon : mêmes indices que DungeonData.GetDungeonMode dans l'original.
    private void SeeDungeonObject(Dictionary<byte, object> p)
    {
        if (!_inRandomDungeon) return;
        foreach (var name in p.Values.OfType<string>())
        {
            if (name.Contains("_SOLO_") || name.Contains("GENERAL_SHRINE_COMBAT_BUFF")) ConfirmDungeon(Contents.Solo);
            else if (name.Contains("_VETERAN_")) ConfirmDungeon(Contents.Group);
            else if (name.Contains("AVALON")) ConfirmDungeon(Contents.Avalon);
        }
    }

    // Corrige aussi ce qui a été gagné dans ce donjon avant de connaître son type.
    private void ConfirmDungeon(string mode)
    {
        if (_modeKnown) return;
        _modeKnown = true;
        if (mode == _content) return;
        SetContent(mode);
        RunMode(mode);
        for (var i = _visitStart; i < _history.Count; i++) _history[i] = _history[i] with { W = mode, M = mode };
        RewriteHistory();
    }

    private void SetContent(string content)
    {
        if (content == _content) return;
        FlushTime(); // le temps déjà passé reste sur l'ancienne carte
        _content = content;
    }
}
