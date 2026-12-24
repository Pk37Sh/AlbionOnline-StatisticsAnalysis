using System.Collections;
using System.Globalization;
using StatisticsAnalysisTool.Network;

internal sealed record Row(string Name, double Damage, double Dps, double Heal);

internal sealed class DamageMeter
{
    private readonly object _sync = new();
    private readonly Dictionary<Guid, string> _party = new();
    private string _self = "";
    public volatile bool PartyOnly = true;
    private sealed class Stats
    {
        public double Damage, Heal, Seconds;
        public DateTime LastHit;
    }

    private readonly Dictionary<long, string> _players = new();
    private readonly Dictionary<string, Stats> _stats = new();

    public void Reset()
    {
        lock (_sync) _stats.Clear();
    }

    public void OnEvent(EventCodes code, Dictionary<byte, object> p)
    {
        lock (_sync) UpdateParty(code, p);

        if (code == EventCodes.NewCharacter && p.TryGetValue(0, out var id) && p.TryGetValue(1, out var name))
        {
            _players[Long(id)] = name.ToString()!;
        }
        else if (code == EventCodes.HealthUpdate && p.TryGetValue(0, out var target) && p.TryGetValue(2, out var change) && p.TryGetValue(6, out var causer))
        {
            Add(Long(target), Long(causer), Double(change));
        }
        else if (code == EventCodes.HealthUpdates && p.TryGetValue(0, out var affected) && p.TryGetValue(2, out var changes) && p.TryGetValue(6, out var causers))
        {
            var causerById = Items(causers);
            foreach (var (index, value) in Items(changes))
            {
                if (causerById.TryGetValue(index, out var source)) Add(Long(affected), Long(source), Double(value));
            }
        }
    }

    // Réponse "Join" : envoyée à chaque changement de zone, elle identifie ton personnage.
    public void OnJoin(Dictionary<byte, object> p)
    {
        if (!p.TryGetValue(0, out var id) || !p.TryGetValue(2, out var name)) return;
        _players.Clear(); // les identifiants changent d'une zone à l'autre
        _players[Long(id)] = name.ToString()!;
        lock (_sync) _self = name.ToString()!;
    }

    private void UpdateParty(EventCodes code, Dictionary<byte, object> p)
    {
        if (code == EventCodes.PartyDisbanded)
        {
            _party.Clear();
        }
        else if (code == EventCodes.PartyJoined && p.TryGetValue(8, out var guids) && p.TryGetValue(9, out var names))
        {
            _party.Clear();
            var nameByIndex = Items(names);
            // Les GUID arrivent soit en liste, soit concaténés en octets.
            var list = guids is byte[] bytes
                ? bytes.Chunk(16).Where(c => c.Length == 16).Select(c => (object)c).ToArray()
                : Items(guids).OrderBy(x => x.Key).Select(x => x.Value).ToArray();
            for (var i = 0; i < list.Length; i++)
            {
                if (ToGuid(list[i]) is { } guid && nameByIndex.TryGetValue(i, out var n)) _party[guid] = n.ToString()!;
            }
        }
        else if (code == EventCodes.PartyPlayerJoined && p.TryGetValue(1, out var joined) && p.TryGetValue(2, out var username) && ToGuid(joined) is { } newGuid)
        {
            _party[newGuid] = username.ToString()!;
        }
        else if (code == EventCodes.PartyPlayerLeft && p.TryGetValue(1, out var left) && ToGuid(left) is { } oldGuid)
        {
            // Si c'est toi qui pars, tout le groupe disparaît.
            if (_party.TryGetValue(oldGuid, out var gone) && gone == _self) _party.Clear();
            else _party.Remove(oldGuid);
        }
    }

    private static Guid? ToGuid(object value) => value switch
    {
        Guid g => g,
        byte[] { Length: 16 } b => new Guid(b),
        _ => null
    };

    private void Add(long target, long causer, double change)
    {
        if (!_players.TryGetValue(causer, out var name) || (target == causer && change < 0)) return;
        lock (_sync) Record(name, change);
    }

    private void Record(string name, double change)
    {
        if (!_stats.TryGetValue(name, out var s)) _stats[name] = s = new Stats();

        if (change < 0)
        {
            var now = DateTime.UtcNow;
            var gap = (now - s.LastHit).TotalSeconds;
            s.Seconds += gap < 5 ? gap : 1; // les pauses de plus de 5 s ne comptent pas
            s.LastHit = now;
            s.Damage -= change;
        }
        else
        {
            s.Heal += change; // soin brut, surplus compris
        }
    }

    public List<Row> Snapshot()
    {
        lock (_sync)
        {
            return _stats
                .Where(x => !PartyOnly || x.Key == _self || _party.ContainsValue(x.Key))
                .OrderByDescending(x => x.Value.Damage)
                .Select(x => new Row(x.Key, x.Value.Damage, x.Value.Damage / Math.Max(1, x.Value.Seconds), x.Value.Heal))
                .ToList();
        }
    }

    // Les listes arrivent soit en tableau, soit en dictionnaire indexé.
    private static Dictionary<int, object> Items(object value) => value switch
    {
        IDictionary d => d.Keys.Cast<object>().ToDictionary(k => Convert.ToInt32(k), k => d[k]!),
        IEnumerable e => e.Cast<object>().Select((v, i) => (v, i)).ToDictionary(x => x.i, x => x.v),
        _ => new()
    };

    private static long Long(object v) => Convert.ToInt64(v, CultureInfo.InvariantCulture);
    private static double Double(object v) => Convert.ToDouble(v, CultureInfo.InvariantCulture);
}
