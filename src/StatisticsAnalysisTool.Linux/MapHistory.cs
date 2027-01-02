// Historique des cartes visitées, avec ce qui y a été récolté (map-history.json).
internal sealed class MapVisit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime Time { get; set; }
    public string Cluster { get; set; } = "";
    public string Source { get; set; } = ""; // dernière carte « normale » avant une instance
    public string Instance { get; set; } = ""; // nom d'île envoyé par le jeu
    public string Note { get; set; } = "";
    public Dictionary<int, long> Harvest { get; set; } = new(); // objet -> quantité

    public MapVisit Copy() => new()
    {
        Id = Id, Time = Time, Cluster = Cluster, Source = Source, Instance = Instance, Note = Note, Harvest = new(Harvest)
    };
}

internal sealed partial class DamageMeter
{
    private const int MaxMapVisits = 1000; // comme l'original
    private static readonly string MapFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "albion-stats", "map-history.json");

    private List<MapVisit>? _maps; // la plus récente en premier
    private MapVisit? _visit; // carte actuelle
    private string _openCluster = "";
    private DateTime _mapsSaved;
    private bool _mapsDirty;
    private volatile int _mapVersion;

    public int MapVersion => _mapVersion;

    private List<MapVisit> AllMaps => _maps ??= ReadJson<List<MapVisit>>(MapFile) ?? new();

    // Appelé sous _sync, à chaque nouvelle carte.
    private void AddMapVisit(string cluster, string instance)
    {
        var instanced = cluster.StartsWith('@');
        _visit = new MapVisit
        {
            Time = DateTime.UtcNow, Cluster = cluster, Instance = instance, Source = instanced ? _openCluster : ""
        };
        if (!instanced) _openCluster = cluster;
        AllMaps.Insert(0, _visit);
        if (AllMaps.Count > MaxMapVisits) AllMaps.RemoveRange(MaxMapVisits, AllMaps.Count - MaxMapVisits);
        MapsChanged();
    }

    // Appelé sous _sync.
    private void AddMapHarvest(int item, long quantity)
    {
        if (_visit is null || quantity <= 0) return;
        _visit.Harvest[item] = _visit.Harvest.GetValueOrDefault(item) + quantity;
        MapsChanged();
    }

    private void MapsChanged()
    {
        _mapsDirty = true;
        _mapVersion++;
    }

    public List<MapVisit> MapVisits()
    {
        lock (_sync) return AllMaps.Select(v => v.Copy()).ToList();
    }

    // La note ne change pas la version : la liste n'est pas redessinée pendant la saisie.
    public void SetMapNote(Guid id, string note)
    {
        lock (_sync)
        {
            if (AllMaps.FirstOrDefault(v => v.Id == id) is not { } visit || visit.Note == note) return;
            visit.Note = note;
            _mapsDirty = true;
        }
    }

    public void ClearMapVisits()
    {
        lock (_sync)
        {
            AllMaps.Clear();
            _visit = null;
            MapsChanged();
            SaveMapVisits(true);
        }
    }

    // Écrit au plus toutes les 10 secondes, sauf à la fermeture.
    public void SaveMapVisits(bool now = false)
    {
        lock (_sync)
        {
            if (!_mapsDirty || (!now && DateTime.UtcNow - _mapsSaved < TimeSpan.FromSeconds(10))) return;
            WriteJson(MapFile, AllMaps);
            _mapsDirty = false;
            _mapsSaved = DateTime.UtcNow;
        }
    }
}
