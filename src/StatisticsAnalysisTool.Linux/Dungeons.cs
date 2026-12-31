using System.Text.Json;
using StatisticsAnalysisTool.Network;

internal sealed class LootBox
{
    public long Source { get; set; }
    public int Rarity { get; set; } = -1; // -1 : inconnue (sac, corps)
    public bool Boss { get; set; }
    public Dictionary<int, long> Items { get; set; } = new();
}

// Runs de donjon (équivalent de DungeonController), gardés dans dungeons.json.
internal sealed class Run
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime Start { get; set; }
    public DateTime? End { get; set; }
    public string Mode { get; set; } = "";
    public string Map { get; set; } = "";
    public int Tier { get; set; }
    public int Level { get; set; }
    public double Fame { get; set; }
    public double Respec { get; set; }
    public double Silver { get; set; }
    public double Might { get; set; }
    public double Favor { get; set; }
    public string? KilledBy { get; set; }
    public Dictionary<int, long> Items { get; set; } = new();
    public Dictionary<int, int> Chests { get; set; } = new(); // rareté -> nombre
    public List<LootBox> Boxes { get; set; } = new();
    public int Players { get; set; } = 1;
    public string Faction { get; set; } = "";
    public double Seconds => Math.Max(0, ((End ?? DateTime.UtcNow) - Start).TotalSeconds);
    public Run Copy() { var c = (Run)MemberwiseClone(); c.Items = new(Items); c.Chests = new(Chests); c.Boxes = Boxes.Select(b => new LootBox { Source = b.Source, Rarity = b.Rarity, Boss = b.Boss, Items = new(b.Items) }).ToList(); return c; }
}

internal sealed partial class DamageMeter
{
    private static readonly string RunsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "albion-stats", "dungeons.json");

    private List<Run>? _runs;
    private Run? _run; // run en cours
    private string _outside = "";
    private int _exitTier, _exitLevel;
    public volatile bool TrackDungeons = true;

    private List<Run> AllRuns
    {
        get
        {
            if (_runs is not null) return _runs;
            try { if (File.Exists(RunsFile)) _runs = JsonSerializer.Deserialize<List<Run>>(File.ReadAllText(RunsFile)); }
            catch (Exception e)
            {
                Console.Error.WriteLine("Donjons illisibles : " + e.Message);
                File.Copy(RunsFile, RunsFile + ".bak", true);
            }
            _runs ??= new();
            foreach (var r in _runs) r.End ??= File.GetLastWriteTimeUtc(RunsFile); // run coupé par la fermeture
            return _runs;
        }
    }

    private void SaveRuns()
    {
        try
        {
            lock (_sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RunsFile)!);
                File.WriteAllText(RunsFile + ".tmp", JsonSerializer.Serialize(AllRuns));
                File.Move(RunsFile + ".tmp", RunsFile, true);
            }
        }
        catch (Exception e) { Console.Error.WriteLine("Sauvegarde des donjons impossible : " + e.Message); }
    }

    // Appelé à chaque changement de carte.
    private void EnterRun(string content, string cluster, bool random = false)
    {
        var dungeon = random || content is "Donjons statiques" or "Hellgate" or "Donjon corrompu"
            or "Expédition" or "Mists" or "Knightfall Abbey" or "Profondeurs Abyssales" or "Ancient Lands";
        // Les étages d'une même expédition, d'un même donjon abyssal, etc. font un seul run.
        if (dungeon && _run is not null && _run.Mode == content
            && content is "Expédition" or "Knightfall Abbey" or "Profondeurs Abyssales") return;
        EndRun();
        if (!dungeon)
        {
            _outside = Contents.MapName(cluster) ?? "";
            return;
        }
        if (!TrackDungeons) return;
        _run = new Run { Start = DateTime.UtcNow, Mode = content, Map = _outside, Tier = _exitTier, Level = _exitLevel };
        _exitTier = _exitLevel = 0;
        AllRuns.Add(_run);
    }

    private void EndRun()
    {
        if (_run is null) return;
        _run.End = DateTime.UtcNow;
        _run = null;
        SaveRuns();
    }

    private void RunMode(string mode) { if (_run is not null) _run.Mode = mode; }

    private void AddToRun(string kind, double value)
    {
        if (_run is null) return;
        if (kind == "fame") _run.Fame += value;
        else if (kind == "respec") _run.Respec += value;
        else if (kind == "silver") _run.Silver += value;
        else if (kind == "might") _run.Might += value;
        else if (kind == "favor") _run.Favor += value;
        else if (kind.StartsWith("chest:") && int.TryParse(kind[6..], out var rarity))
            _run.Chests[rarity] = _run.Chests.GetValueOrDefault(rarity) + (int)value;
    }

    private void RunItem(int item, long quantity)
    {
        if (_run is not null) _run.Items[item] = _run.Items.GetValueOrDefault(item) + quantity;
    }

    private LootBox? Box(long source)
    {
        if (_run is null) return null;
        var box = _run.Boxes.FirstOrDefault(b => b.Source == source);
        if (box is null) _run.Boxes.Add(box = new LootBox { Source = source });
        return box;
    }

    private void RunLoot(long source, int item, long quantity)
    {
        if (Box(source) is { } box) box.Items[item] = box.Items.GetValueOrDefault(item) + quantity;
    }

    private void RunChest(long source, int rarity, string name)
    {
        if (Box(source) is not { } box) return;
        box.Rarity = rarity;
        box.Boss = name.Contains("BOSS");
    }

    private void UpdateRuns(EventCodes code, Dictionary<byte, object> p)
    {
        if (_run is not null)
        {
            _run.Players = Math.Max(_run.Players, _party.Count);
            if (_run.Faction.Length == 0 && code == EventCodes.NewMob && p.TryGetValue(1, out var mob))
            {
                var faction = MobData.ByIndex((int)Long(mob))?.Get("faction").ToLowerInvariant() ?? "";
                _run.Faction = new[] { "keeper", "heretic", "morgana", "undead", "avalon" }.FirstOrDefault(faction.Contains) ?? "";
            }
        }
        if (code == EventCodes.NewRandomDungeonExit && _run is null)
        {
            var name = Text(p, 3);
            if (name.Length > 1 && name[0] == 'T' && char.IsDigit(name[1])) _exitTier = name[1] - '0';
            _exitLevel = (int)Math.Clamp(Number(p, 9), 0, 4);
        }
        // Palier estimé : le plus haut palier des monstres vus.
        else if (code == EventCodes.NewMob && _run is not null && p.TryGetValue(1, out var index)
            && int.TryParse(MobData.ByIndex((int)Long(index))?.Get("tier"), out var tier))
            _run.Tier = Math.Max(_run.Tier, tier);
        else if (code == EventCodes.Died && _run is not null && _self.Length > 0 && Text(p, 2) == _self)
            _run.KilledBy = Text(p, 10);
    }

    public List<Run> Runs()
    {
        lock (_sync) return AllRuns.Select(r => r.Copy()).OrderByDescending(r => r.Start).ToList();
    }

    public void DeleteRuns(Func<Run, bool> match)
    {
        lock (_sync)
        {
            AllRuns.RemoveAll(r => r != _run && match(r));
            SaveRuns();
        }
    }

    public double RunValue(Run run) => run.Items.Sum(i => Prices.Value([i.Key], Server) * i.Value);
}
