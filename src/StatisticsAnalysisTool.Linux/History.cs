using System.Text.Json;

// Historique daté des gains et du temps de jeu : une ligne JSON par événement.
internal sealed partial class DamageMeter
{
    private record Gain(DateTime T, string K, double V, long S);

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
        var gain = new Gain(DateTime.UtcNow, kind, value, _session);
        _history.Add(gain);
        _pending.Add(gain);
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
    public List<long> Sessions()
    {
        lock (_sync) return _history.Select(g => g.S).Distinct().OrderByDescending(s => s).ToList();
    }

    public Dictionary<string, double> Totals(TimeSpan period, long? session)
    {
        lock (_sync)
        {
            var from = DateTime.UtcNow - period;
            var totals = _history
                .Where(g => g.T >= from && (session is null || g.S == session))
                .GroupBy(g => g.K)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.V));
            if (session is null || session == _session)
                totals["time"] = totals.GetValueOrDefault("time") + _elapsed;
            return totals;
        }
    }
}
