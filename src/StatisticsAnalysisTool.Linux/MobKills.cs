using StatisticsAnalysisTool.Network;

// Monstres tués : touchés par toi puis morts (même règle que MobKillController).
internal sealed partial class DamageMeter
{
    private readonly Dictionary<long, int> _mobs = new(); // objet sur la carte -> index du monstre
    private readonly HashSet<long> _damagedMobs = new();

    private void UpdateMobs(EventCodes code, Dictionary<byte, object> p)
    {
        if (code is not (EventCodes.NewMob or EventCodes.HealthUpdate or EventCodes.HealthUpdates) || !p.TryGetValue(0, out var first)) return;
        var id = Long(first);
        if (code == EventCodes.NewMob && p.TryGetValue(1, out var index))
        {
            _mobs[id] = (int)Long(index);
            _damagedMobs.Remove(id);
        }
        else if (code == EventCodes.HealthUpdate && p.TryGetValue(2, out var change))
        {
            Hit(id, p.TryGetValue(6, out var causer) ? Long(causer) : 0, Double(change), p.ContainsKey(3));
        }
        else if (code == EventCodes.HealthUpdates && p.TryGetValue(2, out var changes) && p.TryGetValue(6, out var causers))
        {
            var by = Items(causers);
            var health = p.TryGetValue(3, out var values) ? Items(values) : new();
            foreach (var (i, value) in Items(changes).OrderBy(x => x.Key))
                Hit(id, by.TryGetValue(i, out var source) ? Long(source) : 0, Double(value),
                    health.TryGetValue(i, out var left) && Double(left) > 0);
        }
    }

    private void Hit(long target, long causer, double change, bool alive)
    {
        if (change >= 0 || !_mobs.TryGetValue(target, out var index)) return;
        if (causer == _selfId) _damagedMobs.Add(target);
        if (alive || !_damagedMobs.Remove(target)) return;
        _mobs.Remove(target); // compté une seule fois
        if (MobData.ByIndex(index) is { } mob) Log("mob:" + mob.Id, 1);
    }

    public List<(string Id, int Kills, DateTime First, DateTime Last)> Kills(TimeSpan period, long? session, string? content)
    {
        lock (_sync)
            return Filtered(DateTime.UtcNow - period, session, content)
                .Where(g => g.K.StartsWith("mob:"))
                .GroupBy(g => g.K[4..])
                .Select(g => (g.Key, g.Count(), g.Min(x => x.T), g.Max(x => x.T)))
                .OrderByDescending(x => x.Item2)
                .ToList();
    }
}
