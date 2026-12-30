using System.Collections;
using StatisticsAnalysisTool.Network;

// Kills, morts et knockouts de ton personnage, avec l'équipement des deux joueurs.
internal sealed partial class DamageMeter
{
    private readonly Dictionary<long, int[]> _equipment = new(); // identifiant du joueur -> objets portés
    private int[] _myEquipment = [];
    private readonly Dictionary<long, string> _corpses = new(); // butin au sol venant d'un joueur
    private (string Kind, string Opponent, DateTime Time) _lastFight;

    private void UpdateCombat(EventCodes code, Dictionary<byte, object> p)
    {
        if (code == EventCodes.NewCharacter) Equip(p, 40);
        else if (code == EventCodes.CharacterEquipmentChanged) Equip(p, 2);
        else if (code == EventCodes.Died)
            Fight(Number(p, 1), Text(p, 2), Number(p, 9), Text(p, 10), p.TryGetValue(17, out var lethal) && lethal is true);
        else if (code == EventCodes.KnockedDown)
            Fight(p.ContainsKey(4) ? Number(p, 4) : Number(p, 0), Text(p, 5), Number(p, 2), Text(p, 3), false);
        else if (code == EventCodes.NewLoot && p.ContainsKey(0) && IsPlayerName(Text(p, 3)))
            _corpses[Number(p, 0)] = Text(p, 3);
    }

    private static long Number(Dictionary<byte, object> p, byte key) => p.TryGetValue(key, out var v) ? Long(v) : 0;
    private static string Text(Dictionary<byte, object> p, byte key) => p.TryGetValue(key, out var v) ? v.ToString() ?? "" : "";
    private static bool IsPlayerName(string name) => name.Length > 0 && !name.StartsWith('@');

    private void Equip(Dictionary<byte, object> p, byte key)
    {
        if (!p.TryGetValue(0, out var id) || !p.TryGetValue(key, out var value) || value is not IEnumerable list) return;
        var items = list.Cast<object>().Select(x => (int)Long(x)).ToArray();
        _equipment[Long(id)] = items;
        if (Long(id) == _selfId) _myEquipment = items;
    }

    // Arme, main gauche, tête, torse, bottes, sac, cape et monture.
    private int[] Worn(long id, bool me)
    {
        var items = _equipment.TryGetValue(id, out var seen) ? seen : me ? _myEquipment : [];
        return items.Take(8).Where(i => i > 0).ToArray();
    }

    private void Fight(long victimId, string victim, long killerId, string killer, bool lethal)
    {
        var isVictim = victimId > 0 && _selfId is not null ? victimId == _selfId : victim == _self && _self.Length > 0;
        var isKiller = killerId > 0 && _selfId is not null ? killerId == _selfId : killer == _self && _self.Length > 0;
        var opponent = isVictim ? killer : victim;
        if (isVictim == isKiller || !IsPlayerName(opponent)) return;
        var kind = isVictim ? (lethal ? "Death" : "KnockedOut") : (lethal ? "Kill" : "Knockout");

        // Le jeu peut annoncer deux fois le même combat.
        if (_lastFight.Kind == kind && _lastFight.Opponent == opponent && (DateTime.UtcNow - _lastFight.Time).TotalSeconds < 5) return;
        _lastFight = (kind, opponent, DateTime.UtcNow);

        var gain = new Gain(DateTime.UtcNow, "combat:" + kind, 1, _session, _self, Server, _content, M: MapName,
            O: opponent,
            E: Worn(isVictim ? killerId : victimId, false),
            F: Worn(isVictim ? victimId : killerId, true));
        _history.Add(gain);
        _pending.Add(gain);
    }

    public List<(DateTime Time, string Kind, string Map, string Opponent, int[] Theirs, int[] Mine)> Fights(TimeSpan period, long? session, string? content)
    {
        lock (_sync)
            return Filtered(DateTime.UtcNow - period, session, content)
                .Where(g => g.K.StartsWith("combat:"))
                .Select(g => (g.T, g.K[7..], g.M ?? "", g.O ?? "", g.E ?? [], g.F ?? []))
                .OrderByDescending(x => x.T)
                .ToList();
    }
}
