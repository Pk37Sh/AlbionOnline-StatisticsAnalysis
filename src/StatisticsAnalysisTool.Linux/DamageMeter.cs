using System.Collections;
using System.Globalization;
using StatisticsAnalysisTool.Network;

internal sealed record Row(string Name, double Damage, double Dps, double Heal);

internal sealed partial class DamageMeter
{
    private readonly object _sync = new();
    private readonly Dictionary<(string Looter, int Item), long> _loot = new();
    private readonly Dictionary<Guid, string> _party = new();
    private string _self = "";
    private long? _selfId;
    private double _fame, _silver, _credits, _challenge;
    private DateTime? _start;
    public volatile bool PartyOnly = true;
    private sealed class Stats
    {
        public double Damage, Heal, Seconds;
        public DateTime LastHit;
    }

    private readonly Dictionary<long, string> _players = new();
    private readonly Dictionary<string, Stats> _stats = new();

    public void Reset() // dégâts et soins seulement
    {
        lock (_sync) _stats.Clear();
    }

    public void OnEvent(EventCodes code, Dictionary<byte, object> p)
    {
        lock (_sync)
        {
            UpdateParty(code, p);
            if (code == EventCodes.NewRandomDungeonExit && p.TryGetValue(3, out var exit)) SeeDungeonExit(exit.ToString() ?? "");
            if (code is EventCodes.NewShrine or EventCodes.NewLootChest) SeeDungeonObject(p);
            UpdateGains(code, p);
            UpdateFaction(code, p);
            UpdateChests(code, p);
            UpdateCombat(code, p);
            UpdateEconomy(code, p);
            UpdateMobs(code, p);
            UpdateRuns(code, p);
            AddLoot(code, p);
            AddHarvest(code, p);
            TrackContainers(code, p);
            UpdateVaults(code, p);
        }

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
        if (ResetOnMapChange) NewSession();
        Joined(p.ContainsKey(8)); // 8 = carte
        lock (_sync) ResetChests(p);
        if (p.TryGetValue(8, out var cluster)) SetCluster(cluster.ToString() ?? "");
        _players.Clear(); // les identifiants changent d'une zone à l'autre
        lock (_sync)
        {
            _items.Clear();
            _lootSources.Clear();
            _container = null;
        }
        _players[Long(id)] = name.ToString()!;
        lock (_sync)
        {
            _self = name.ToString()!;
            _selfId = Long(id);
            _start ??= DateTime.UtcNow; // le chrono démarre à l'identification du personnage
        }
    }

    // Objets ramassés (le silver, paramètre 3, est compté à part).
    private void AddLoot(EventCodes code, Dictionary<byte, object> p)
    {
        if (code != EventCodes.OtherGrabbedLoot || (p.TryGetValue(3, out var silver) && silver is true)) return;
        if (!p.TryGetValue(2, out var looter) || !p.TryGetValue(4, out var item)) return;
                var quantity = p.TryGetValue(5, out var q) ? Long(q) : 1;
        _lootFrom = Text(p, 1);
        Record(looter.ToString()!, (int)Long(item), quantity, false);
    }

    public List<(string Looter, int Item, long Quantity)> Loot()
    {
        lock (_sync)
        {
            return _loot
                .Where(x => !PartyOnly || x.Key.Looter == _self || _party.ContainsValue(x.Key.Looter))
                .Select(x => (x.Key.Looter, x.Key.Item, x.Value))
                .OrderBy(x => x.Looter)
                .ToList();
        }
    }

    private void UpdateGains(EventCodes code, Dictionary<byte, object> p)
    {
        if (code == EventCodes.UpdateFame)
        {
            var premium = p.TryGetValue(5, out var flag) && flag is true;
            var fame = Fixed(p, 2) * (premium ? 1.5 : 1) + Fixed(p, 10); // 10 = fame de la sacoche
            if (fame <= 0) return;
            _start ??= DateTime.UtcNow;
            _fame += fame;
            _challenge += Fixed(p, 3); // Points de Défi (nombre entre parenthèses, hors bonus)
            Log("fame", fame);
            Log("challenge", Fixed(p, 3));
        }
        else if (code == EventCodes.UpdateReSpecPoints && p.ContainsKey(0))
        {
            var credits = Fixed(p, 2); // crédits de renommée de combat
            if (credits <= 0) return;
            _start ??= DateTime.UtcNow;
            _credits += credits;
            Log("respec", credits);
        }
        else if (code == EventCodes.TakeSilver && p.TryGetValue(0, out var id) && Long(id) == _selfId)
        {
            // Silver net : brut moins les taxes (zone, guilde, alliance).
            var silver = Math.Max(0, Fixed(p, 3) - Fixed(p, 4) - Fixed(p, 5) - Fixed(p, 6));
            _start ??= DateTime.UtcNow;
            _silver += silver;
            Log("silver", silver);
        }
    }

    // Force, Faveur, points et réputation de faction. Les numéros de faction diffèrent selon l'événement.
    private void UpdateFaction(EventCodes code, Dictionary<byte, object> p)
    {
        if (code == EventCodes.MightAndFavorReceivedEvent)
        {
            Log("might", Fixed(p, 1));
            Log("favor", Fixed(p, 4));
        }
        else if (code == EventCodes.UpdateCurrency && p.TryGetValue(2, out var currency))
        {
            var city = Long(currency) switch
            {
                1 => "lymhurst", 2 => "martlock", 3 => "fortsterling", 4 => "bridgewatch", 5 => "thetford", 6 => "caerleon", _ => null
            };
            if (city is not null) Log("coin:" + city, Fixed(p, 3));
        }
        else if (code == EventCodes.UpdateFactionStanding && p.TryGetValue(0, out var standing))
        {
            var city = Long(standing) switch
            {
                1 => "martlock", 2 => "lymhurst", 3 => "bridgewatch", 4 => "fortsterling", 5 => "thetford", 6 => "caerleon", _ => null
            };
            if (city is not null) Log("standing:" + city, Fixed(p, 1));
        }
    }

    // Les montants du jeu sont des entiers multipliés par 10 000.
    private static double Fixed(Dictionary<byte, object> p, byte key) =>
        p.TryGetValue(key, out var v) ? Double(v) / 10000 : 0;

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
