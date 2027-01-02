using StatisticsAnalysisTool.Network;

// Notifications du Traqueur de butin (gardées le temps de la session).
internal sealed record LootNote(DateTime Time, string Kind, string Who, string From, int Item, long Quantity, double Value);

internal sealed partial class DamageMeter
{
    private readonly List<LootNote> _notes = new();
    private string _lootFrom = "";
    public volatile bool TrackLoot = true, NoteGroupOnly, NoteSilver = true, NoteFame = true,
        NoteMonsterLoot = true, NotePlayerLoot = true, NoteKills = true;
    public int NoteVersion { get; private set; }

    public static bool IsMonster(string name) => name.Contains("MOB") || name.StartsWith('@');

    // Appelé sous _sync.
    private void AddNote(string kind, string who, string from, int item, long quantity, double value)
    {
        if (!TrackLoot) return;
        if (kind == "loot")
        {
            if (NoteGroupOnly && who != _self && !_party.ContainsValue(who)) return;
            if (IsMonster(from) ? !NoteMonsterLoot : !NotePlayerLoot && who != _self) return;
        }
        _notes.Add(new LootNote(DateTime.UtcNow, kind, who, from, item, quantity, value));
        if (_notes.Count > 3000) _notes.RemoveAt(0);
        NoteVersion++;
    }

    private void NoteGain(string kind, double value)
    {
        var type = kind == "fame" ? NoteFame ? "fame" : null
            : kind == "silver" ? NoteSilver ? "silver" : null
            : kind.StartsWith("coin:") || kind.StartsWith("standing:") ? "faction" : null;
        if (type is not null) AddNote(type, _self, kind[(kind.IndexOf(':') + 1)..], 0, 0, value);
    }

    private void UpdateLootNotes(EventCodes code, Dictionary<byte, object> p)
    {
        if (code == EventCodes.Died && NoteKills && Text(p, 2).Length > 0)
            AddNote("kill", Text(p, 10), Text(p, 2), 0, 0, 0);
    }

    public List<LootNote> Notes()
    {
        lock (_sync) return _notes.ToList();
    }

    public void ClearNotes()
    {
        lock (_sync)
        {
            _notes.Clear();
            NoteVersion++;
        }
    }
}
