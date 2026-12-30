using System.Collections;
using StatisticsAnalysisTool.Network;

// Dépenses : re-spécialisation, réparations, qualité et armes éveillées (mêmes paquets que l'original).
internal sealed partial class DamageMeter
{
    private (long Building, long Cost) _repair, _awaken;
    private bool _traitUp, _traitProc;
    private (long Cost, long[] Items, long Quantity, int Source)? _reroll;
    private readonly Dictionary<long, (long Quantity, int Quality)> _gear = new(); // objet -> quantité, qualité
    private readonly Dictionary<long, (long Quantity, int Quality)> _gearBefore = new(); // avant le reroll en cours

    private static long[] Longs(Dictionary<byte, object> p, byte key) =>
        p.TryGetValue(key, out var v) && v is IEnumerable list ? list.Cast<object>().Select(Long).ToArray() : [];

    public void EconomyRequest(OperationCodes code, Dictionary<byte, object> p)
    {
        if (code != OperationCodes.ActionOnBuildingStart) return;
        lock (_sync)
        {
            var type = Number(p, 2); // 2 réparation, 6 qualité, 8 arme éveillée
            var building = Number(p, 1);
            if (type == 2) _repair = (building, Number(p, 4));
            else if (type == 8 && Number(p, 17) > 0)
            {
                _awaken = (building, Number(p, 17));
                _traitUp = _traitProc = false;
            }
            else if (type == 6 && Number(p, 4) > 0)
            {
                var qualities = Longs(p, 13);
                _reroll = (Number(p, 4), Longs(p, 5), Longs(p, 6).Sum(), qualities.Length > 0 ? (int)qualities.Min() : 1);
                _gearBefore.Clear();
                foreach (var id in _reroll.Value.Items)
                    if (_gear.TryGetValue(id, out var state)) _gearBefore[id] = state;
            }
        }
    }

    private void UpdateEconomy(EventCodes code, Dictionary<byte, object> p)
    {
        if (code == EventCodes.NewEquipmentItem && p.ContainsKey(0))
        {
            // La qualité est en 6, ou en 7 quand le paramètre 6 est un texte.
            var key = (byte)(p.TryGetValue(6, out var six) && six is string ? 7 : 6);
            var id = Number(p, 0);
            if (_reroll is not null && !_gearBefore.ContainsKey(id) && _gear.TryGetValue(id, out var old)) _gearBefore[id] = old;
            _gear[id] = (p.ContainsKey(2) ? Number(p, 2) : 1, (int)Number(p, key));
        }
        else if (code == EventCodes.UpdateReSpecPoints) Log("respecpaid", Fixed(p, 3));
        else if (code == EventCodes.ActionOnBuildingFinished && _selfId is not null && Number(p, 0) == _selfId)
        {
            var type = Number(p, 4);
            if (type == 2 && _repair.Cost > 0 && Number(p, 2) == _repair.Building)
            {
                Log("repair", _repair.Cost / 10000.0);
                _repair = default;
            }
            else if (type == 8 && _awaken.Cost > 0 && Number(p, 2) == _awaken.Building)
            {
                Log("awaken", _awaken.Cost / 10000.0);
                if (_traitUp) Log("trait", 1);
                if (_traitProc) Log("proc", 1);
                _awaken = default;
            }
        }
        else if (code == EventCodes.RerollItemTraitValueFinished && _selfId is not null && Number(p, 0) == _selfId
                 && _awaken.Cost > 0 && Number(p, 2) == _awaken.Building)
        {
            _traitUp = true;
            _traitProc |= p.TryGetValue(6, out var proc) && proc is true;
        }
        else if (code == EventCodes.ItemRerollQualityFinished && _reroll is { } reroll)
        {
            var results = Longs(p, 3);
            if (!results.Concat(Longs(p, 4)).Any(id => reroll.Items.Contains(id))) return;
            Log("reroll", reroll.Cost / 10000.0);
            Log("try:" + reroll.Source, reroll.Quantity);
            var remaining = reroll.Quantity;
            foreach (var item in results.Distinct())
            {
                if (remaining <= 0 || !_gear.TryGetValue(item, out var now) || now.Quality <= reroll.Source) continue;
                var added = _gearBefore.TryGetValue(item, out var before) && before.Quality == now.Quality
                    ? now.Quantity - before.Quantity
                    : now.Quantity;
                added = Math.Min(added, remaining);
                if (added <= 0) continue;
                Log("rerolled:" + now.Quality, added);
                remaining -= added;
            }
            _reroll = null;
        }
    }

    // Nombre de sessions et réparation la plus chère, pour les moyennes.
    public (int Sessions, double HighestRepair) Spending(TimeSpan period, long? session, string? content)
    {
        lock (_sync)
        {
            var rows = Filtered(DateTime.UtcNow - period, session, content).ToList();
            return (rows.Select(g => g.S).Distinct().Count(),
                rows.Where(g => g.K == "repair").Select(g => g.V).DefaultIfEmpty().Max());
        }
    }
}
