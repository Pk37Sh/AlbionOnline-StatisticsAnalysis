using System.Text.Json;

// Chaque récolte, avec sa date, sa carte et sa session (gathering.json).
internal sealed class Harvest
{
    public DateTime Time { get; set; }
    public Guid Session { get; set; }
    public int Item { get; set; }
    public long Standard { get; set; }
    public long Bonus { get; set; }
    public long Premium { get; set; }
    public string Map { get; set; } = "";
    public long Total => Standard + Bonus + Premium;
}

internal sealed partial class DamageMeter
{
    private static readonly string GatherFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "albion-stats", "gathering.json");

    private List<Harvest>? _harvests;
    private Guid _gatherSession = Guid.NewGuid();
    private DateTime _gatherSaved;
    private bool _gatherDirty;
    public volatile bool TrackGathering = true;

    private List<Harvest> AllHarvests => _harvests ??= ReadJson<List<Harvest>>(GatherFile) ?? new();

    // Appelé sous _sync.
    private void AddGathering(int item, long standard, long bonus, long premium)
    {
        if (!TrackGathering || standard + bonus + premium <= 0) return;
        AllHarvests.Add(new Harvest
        {
            Time = DateTime.UtcNow, Session = _gatherSession, Item = item,
            Standard = standard, Bonus = bonus, Premium = premium, Map = MapName ?? ""
        });
        _gatherDirty = true;
    }

    public List<Harvest> Harvests()
    {
        lock (_sync)
        {
            if (_gatherDirty && DateTime.UtcNow - _gatherSaved > TimeSpan.FromSeconds(10)) SaveGathering();
            return AllHarvests.ToList();
        }
    }

    public void SaveGathering()
    {
        lock (_sync)
        {
            if (!_gatherDirty) return;
            WriteJson(GatherFile, AllHarvests);
            _gatherDirty = false;
            _gatherSaved = DateTime.UtcNow;
        }
    }

    public void NewGatherSession()
    {
        lock (_sync)
        {
            SaveGathering();
            _gatherSession = Guid.NewGuid();
        }
    }
}
