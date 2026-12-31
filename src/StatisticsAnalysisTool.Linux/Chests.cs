using StatisticsAnalysisTool.Network;
using System.Collections;

// Coffres ouverts par ton personnage, et données du graphique.
internal sealed partial class DamageMeter
{
    private Guid? _myGuid;
    private readonly Dictionary<long, (int Rarity, string Name)> _chests = new(); // coffres vus sur la carte

    private void ResetChests(Dictionary<byte, object> join)
    {
        _chests.Clear();
        if (join.TryGetValue(1, out var guid)) _myGuid = ToGuid(guid);
    }

    // Rareté : 0 vert, 1 bleu, 2 violet, 3 or (-1 = inconnue).
    private static int Rarity(Dictionary<byte, object> p, byte key) =>
        p.TryGetValue(key, out var v) && int.TryParse(v.ToString(), out var r) && r is >= 0 and <= 3 ? r : -1;

    private void UpdateChests(EventCodes code, Dictionary<byte, object> p)
    {
        if (code is not (EventCodes.NewLootChest or EventCodes.UpdateLootChest) || !p.TryGetValue(0, out var id)) return;
        var chest = Long(id);
        if (code == EventCodes.NewLootChest)
        {
            var name = p.TryGetValue(3, out var n) ? n.ToString() ?? "" : "";
            var rarity = Rarity(p, 21);
            if (rarity < 0 && (name.StartsWith("STATIC_") || name.Contains("_TREASURE_"))) rarity = Rarity(p, 23);
            _chests[chest] = (rarity, name);
            return;
        }

        if (_myGuid is not { } me || !_chests.TryGetValue(chest, out var seen)) return;
        if (p.TryGetValue(1, out var state) && state.ToString() != "7") return; // 7 = ouvert
        if (!(seen.Name.Contains("PERSONAL") && p.ContainsKey(1)) && (!p.TryGetValue(3, out var openers) || !Guids(openers).Contains(me))) return;

        var found = Rarity(p, 13);
        if (found < 0) found = seen.Rarity;
        if (found < 0)
            found = seen.Name.Contains("_LEGENDARY") ? 3 : seen.Name.Contains("_RARE") ? 2
                : seen.Name.Contains("_UNCOMMON") ? 1 : seen.Name.Contains("_STANDARD") ? 0 : -1;
        if (found < 0) found = 0;
        Log("chest:" + found, 1);
        RunChest(chest, found, seen.Name);
        _chests.Remove(chest); // compté une seule fois
    }

    private static IEnumerable<Guid> Guids(object value)
    {
        if (value is byte[] bytes) return bytes.Chunk(16).Where(c => c.Length == 16).Select(c => new Guid(c));
        return value is IEnumerable list ? list.Cast<object>().Select(ToGuid).OfType<Guid>() : [];
    }

    // Coffres et visites par type de carte.
    public Dictionary<(string Content, string Kind), double> ByContent(TimeSpan period, long? session, string? content)
    {
        lock (_sync)
            return Filtered(DateTime.UtcNow - period, session, content)
                .Where(g => g.K == "visit" || g.K.StartsWith("chest:"))
                .GroupBy(g => (g.W ?? Contents.Others, g.K))
                .ToDictionary(g => g.Key, g => g.Sum(x => x.V));
    }

    // Gains par jour (heure locale).
    public SortedDictionary<DateTime, Dictionary<string, double>> Daily(TimeSpan period, long? session, string? content)
    {
        lock (_sync)
            return new(Filtered(DateTime.UtcNow - period, session, content)
                .GroupBy(g => g.T.ToLocalTime().Date)
                .ToDictionary(day => day.Key, day => day
                    .GroupBy(g => g.K.Split(':')[0]) // toutes les villes ensemble
                    .ToDictionary(k => k.Key, k => k.Sum(x => x.V))));
    }
}
