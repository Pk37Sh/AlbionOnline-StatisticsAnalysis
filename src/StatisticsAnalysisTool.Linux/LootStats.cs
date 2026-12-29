// Butin de ton personnage, daté et évalué au prix estimé du jeu.
internal sealed partial class DamageMeter
{
    private readonly Dictionary<int, double> _prices = new(); // objet -> prix unitaire estimé

    private void LogItem(int item, long quantity)
    {
        var gain = new Gain(DateTime.UtcNow, "loot", _prices.GetValueOrDefault(item) * quantity,
            _session, _self, Server, _content, item, quantity, MapName);
        _history.Add(gain);
        _pending.Add(gain);
    }

    // Nom de la carte : précis en extérieur, type de contenu sinon.
    private string MapName => _content is "Monde Ouvert" or "Donjons statiques" or "Routes avaloniennes"
        ? Contents.MapName(_cluster) ?? _content
        : _content ?? Contents.Others;

    public List<(DateTime Time, int Item, long Quantity, double Value)> Looted(TimeSpan period, long? session, string? content)
    {
        lock (_sync)
            return Filtered(DateTime.UtcNow - period, session, content)
                .Where(g => g.K == "loot" && g.I is not null)
                .Select(g => (g.T, g.I!.Value, g.Q ?? 1, g.V))
                .ToList();
    }

    public List<(string Map, string Content, double Value, double Items, int Visits, double Hours)> Maps(TimeSpan period, long? session, string? content)
    {
        lock (_sync)
            return Filtered(DateTime.UtcNow - period, session, content)
                .Where(g => g.M is not null)
                .GroupBy(g => g.M!)
                .Select(g => (
                    g.Key,
                    g.Last().W ?? Contents.Others,
                    g.Where(x => x.K == "loot").Sum(x => x.V),
                    (double)g.Where(x => x.K == "loot").Sum(x => x.Q ?? 1),
                    g.Count(x => x.K == "visit"),
                    g.Where(x => x.K == "time").Sum(x => x.V) / 3600))
                .Where(x => x.Item4 > 0)
                .OrderByDescending(x => x.Item3)
                .ToList();
    }
}
