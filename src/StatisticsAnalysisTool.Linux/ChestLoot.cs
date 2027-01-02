using StatisticsAnalysisTool.Network;

// Loot que tu prends toi-même dans un coffre ou sur un corps.
internal sealed partial class DamageMeter
{
    private readonly Dictionary<long, (int Index, long Quantity)> _items = new();
    private readonly HashSet<long> _lootSources = new();
    private (long ObjectId, Guid Guid, Dictionary<int, object> Slots)? _container;
    private readonly List<(int Item, long Quantity, bool FromChest, DateTime Time)> _recent = new();
    private readonly StreamWriter _lootLog = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "albion-loot.log"), false) { AutoFlush = true };

    private void TrackContainers(EventCodes code, Dictionary<byte, object> p)
    {
        var isItem = code is EventCodes.NewSimpleItem or EventCodes.NewEquipmentItem or EventCodes.NewFurnitureItem
            or EventCodes.NewJournalItem or EventCodes.NewLaborerItem;
        if (isItem && p.TryGetValue(0, out var id) && p.TryGetValue(1, out var index))
        {
            _items[Long(id)] = ((int)Long(index), p.TryGetValue(2, out var q) ? Long(q) : 1);
            // 4 = prix estimé, en dix-millièmes de silver.
            if (p.TryGetValue(4, out var price) && Long(price) > 0) _prices[(int)Long(index)] = Long(price) / 10000.0;
        }
        else if (code is EventCodes.NewLoot or EventCodes.NewLootChest && p.TryGetValue(0, out var source))
        {
            _lootSources.Add(Long(source));
            LogLoot($"{code} {Long(source)}");
        }
        else if (code == EventCodes.AttachItemContainer && p.TryGetValue(0, out var owner)
            && p.TryGetValue(1, out var guid) && ToGuid(guid) is { } containerGuid && p.TryGetValue(3, out var slots))
        {
            _container = (Long(owner), containerGuid, Items(slots));
            LogLoot($"Conteneur {Long(owner)}, source connue : {_lootSources.Contains(Long(owner))}");
        }
    }

    public void OnRequest(OperationCodes code, Dictionary<byte, object> p)
    {
        lock (_sync)
        {
            // Un objet (glisser-déposer) ou plusieurs (bouton « tout prendre »).
            if (code == OperationCodes.InventoryMoveItem && p.TryGetValue(1, out var guid))
            {
                var slot = p.TryGetValue(0, out var s) ? (int)Long(s) : 0;
                LogLoot($"{code}, emplacement {slot}");
                if (IsLootSource(guid) && _container!.Value.Slots.TryGetValue(slot, out var item)) Take(Long(item));
            }
            else if (code == OperationCodes.InventoryMoveGivenItems && p.TryGetValue(0, out var from) && p.TryGetValue(4, out var ids))
            {
                LogLoot($"{code}, {Items(ids).Count} objet(s)");
                if (!IsLootSource(from)) return;
                foreach (var item in Items(ids).Values) Take(Long(item));
            }
        }
    }

    // Seuls les coffres et les corps comptent, pas la banque ni les échanges.
    private bool IsLootSource(object guid) =>
        _container is { } c && ToGuid(guid) == c.Guid && _lootSources.Contains(c.ObjectId);

    private void Take(long objectId)
    {
        if (!_items.Remove(objectId, out var item)) return;
        // Butin pris sur le corps d'un joueur.
        if (_container is { } c && _corpses.ContainsKey(c.ObjectId))
            Log("corpse", _prices.GetValueOrDefault(item.Index) * item.Quantity);
        _lootFrom = "";
        Record(_self, item.Index, item.Quantity, true);
        if (_container is { } box) RunLoot(box.ObjectId, item.Index, item.Quantity);
    }

    // Le jeu peut aussi annoncer le même ramassage : on évite de le compter deux fois.
    private void Record(string looter, int item, long quantity, bool fromChest)
    {
        LogLoot($"Loot {looter} : {quantity} x {item} ({(fromChest ? "coffre" : "annonce")})");
        if (looter == _self)
        {
            _recent.RemoveAll(r => (DateTime.UtcNow - r.Time).TotalSeconds > 3);
            var twin = _recent.FindIndex(r => r.Item == item && r.Quantity == quantity && r.FromChest != fromChest);
            if (twin >= 0)
            {
                _recent.RemoveAt(twin);
                return;
            }
            _recent.Add((item, quantity, fromChest, DateTime.UtcNow));
            LogItem(item, quantity);
            RunItem(item, quantity);
        }
        _loot[(looter, item)] = _loot.GetValueOrDefault((looter, item)) + quantity;
        AddNote("loot", looter, _lootFrom, item, quantity, 0);
    }

    private void LogLoot(string line) => _lootLog.WriteLine($"{DateTime.Now:HH:mm:ss} {line}");
}
