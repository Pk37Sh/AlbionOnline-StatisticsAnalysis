using System.Text.Json;
using StatisticsAnalysisTool.Network;

// Gains et récolte : conservés 24 h, même après fermeture de l'application.
internal sealed partial class DamageMeter
{
    private record Saved(DateTime? Start, double Active, double Fame, double Silver, double Credits, double Challenge,
        string Self, Dictionary<int, long[]> Gather);

    private static readonly string SaveFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "albion-stats", "session.json");

    private Dictionary<int, long[]> _gather = new(); // objet -> [quantité, coups]
    private double _active; // secondes d'utilisation, base des taux par heure

    public string Self { get { lock (_sync) return _self; } }
    private double Hours => Math.Max(1.0 / 60, _active / 3600);

    public DamageMeter()
    {
        LoadHistory();
        try
        {
            if (!File.Exists(SaveFile) || JsonSerializer.Deserialize<Saved>(File.ReadAllText(SaveFile)) is not { } s) return;
            (_start, _active, _fame, _silver, _credits, _challenge, _self, _gather) =
                (s.Start, s.Active, s.Fame, s.Silver, s.Credits, s.Challenge, s.Self, s.Gather);
        }
        catch (Exception e) { Console.Error.WriteLine("Session illisible : " + e.Message); }
    }

    // Appelé chaque seconde par la fenêtre.
    public void Tick()
    {
        lock (_sync)
        {
            if (_selfId is not null) _elapsed++;
            if (_start is not { } start) return;
            _active++;
            if (DateTime.UtcNow - start < TimeSpan.FromHours(24)) return;
            _start = DateTime.UtcNow;
            _active = _fame = _silver = _credits = _challenge = 0;
            _gather.Clear();
        }
    }

    public void Save()
    {
        SaveHistory();
        SaveRuns();
        SaveGathering();
        SaveMapVisits(true);
        try
        {
            lock (_sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SaveFile)!);
                File.WriteAllText(SaveFile, JsonSerializer.Serialize(
                    new Saved(_start, _active, _fame, _silver, _credits, _challenge, _self, _gather)));
            }
        }
        catch (Exception e) { Console.Error.WriteLine("Sauvegarde impossible : " + e.Message); }
    }

    private void AddHarvest(EventCodes code, Dictionary<byte, object> p)
    {
        UpdateFishing(code, p);
        UpdateLootNotes(code, p);
        if (code != EventCodes.HarvestFinished || !p.TryGetValue(0, out var user) || Long(user) != _selfId
            || !p.TryGetValue(4, out var item)) return;
        long amount = 0;
        for (byte key = 5; key <= 7; key++) // base + bonus
            if (p.TryGetValue(key, out var v)) amount += Long(v);
        var index = (int)Long(item);
        if (!_gather.TryGetValue(index, out var total)) _gather[index] = total = new long[2];
        total[0] += amount;
        total[1]++;
        long Part(byte key) => p.TryGetValue(key, out var v) ? Long(v) : 0;
        AddGathering(index, Part(5), Part(6), Part(7));
        AddMapHarvest(index, Part(5) + Part(6) + Part(7));
    }

    public List<(int Item, long Quantity, long Hits)> Gathered()
    {
        lock (_sync) return _gather.Select(x => (x.Key, x.Value[0], x.Value[1])).ToList();
    }

    public void ClearLoot()
    {
        lock (_sync) _loot.Clear();
    }
}
