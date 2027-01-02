using System.Text.Json;

// Historique daté des gains et du temps de jeu : une ligne JSON par événement.
internal sealed partial class DamageMeter
{
    // C = personnage, R = serveur, W = type de carte (absents des premiers historiques).
    private record Gain(DateTime T, string K, double V, long S, string? C = null, string? R = null, string? W = null,
        int? I = null, long? Q = null, string? M = null,
        string? O = null, int[]? E = null, int[]? F = null); // objet, quantité, nom de carte

    private static readonly string HistoryFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "albion-stats", "history.jsonl");

    private readonly List<Gain> _history = new();
    private readonly List<Gain> _pending = new(); // pas encore écrit sur le disque
    private long _session = DateTime.UtcNow.Ticks; // date de début de la session en cours
    private double _elapsed;
    public volatile bool ResetOnMapChange;

    private void LoadHistory()
    {
        try
        {
            if (!File.Exists(HistoryFile)) return;
            foreach (var line in File.ReadLines(HistoryFile))
            {
                try
                {
                    if (JsonSerializer.Deserialize<Gain>(line) is { } gain) _history.Add(gain);
                }
                catch (JsonException) { } // ligne coupée par un arrêt brutal
            }
        }
        catch (Exception e) { Console.Error.WriteLine("Historique illisible : " + e.Message); }
    }

    private void Log(string kind, double value)
    {
        if (value <= 0) return;
        var gain = new Gain(DateTime.UtcNow, kind, value, _session, _self, Server, _content, M: MapName);
        _history.Add(gain);
        _pending.Add(gain);
        AddToRun(kind, value);
        NoteGain(kind, value);
    }

    private void FlushTime()
    {
        Log("time", _elapsed);
        _elapsed = 0;
    }

    private void SaveHistory()
    {
        try
        {
            lock (_sync)
            {
                FlushTime();
                Directory.CreateDirectory(Path.GetDirectoryName(HistoryFile)!);
                File.AppendAllLines(HistoryFile, _pending.Select(g => JsonSerializer.Serialize(g)));
                _pending.Clear();
            }
        }
        catch (Exception e) { Console.Error.WriteLine("Sauvegarde de l'historique impossible : " + e.Message); }
    }

    public void NewSession()
    {
        lock (_sync)
        {
            FlushTime();
            _session = DateTime.UtcNow.Ticks;
        }
    }

    // Sessions enregistrées, de la plus récente à la plus ancienne.
    public List<(long Key, string Label)> Sessions()
    {
        lock (_sync)
            return _history.GroupBy(g => g.S).OrderByDescending(g => g.Key).Select(g =>
            {
                var date = new DateTime(g.Key, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy HH:mm");
                var parts = new[] { date, g.Select(x => x.C).FirstOrDefault(c => !string.IsNullOrEmpty(c)), g.Select(x => x.R).FirstOrDefault(r => r is not null) };
                return (g.Key, string.Join(" | ", parts.Where(x => x is not null)));
            }).ToList();
    }

    public void DeleteSession(long key)
    {
        lock (_sync)
        {
            if (key == _session)
            {
                _session = DateTime.UtcNow.Ticks;
                _elapsed = 0;
            }
            _visitStart -= _history.Take(_visitStart).Count(g => g.S == key);
            _history.RemoveAll(g => g.S == key);
            RewriteHistory();
        }
    }

    private void RewriteHistory()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HistoryFile)!);
            File.WriteAllLines(HistoryFile + ".tmp", _history.Select(g => JsonSerializer.Serialize(g)));
            File.Move(HistoryFile + ".tmp", HistoryFile, true);
            _pending.Clear(); // tout vient d'être écrit
        }
        catch (Exception e) { Console.Error.WriteLine("Écriture de l'historique impossible : " + e.Message); }
    }

    public Dictionary<string, double> Totals(TimeSpan period, long? session, string? content)
    {
        lock (_sync)
        {
            var from = DateTime.UtcNow - period;
            var totals = Filtered(from, session, content)
                .GroupBy(g => g.K)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.V));
            if ((session is null || session == _session) && (content is null || content == _content))
                totals["time"] = totals.GetValueOrDefault("time") + _elapsed;
            return totals;
        }
    }

    private IEnumerable<Gain> Filtered(DateTime from, long? session, string? content) => _history.Where(g =>
        g.T >= from && (session is null || g.S == session) && (content is null || g.W == content));

    // Gains d'un type (fame, silver) répartis par carte, du plus gros au plus petit.
    public List<(string Content, double Total)> Sources(string kind, TimeSpan period, long? session, string? content)
    {
        lock (_sync)
            return Filtered(DateTime.UtcNow - period, session, content)
                .Where(g => g.K == kind)
                .GroupBy(g => g.W ?? Contents.Others)
                .Select(g => (g.Key, g.Sum(x => x.V)))
                .OrderByDescending(x => x.Item2)
                .ToList();
    }
}
