using System.Collections;
using StatisticsAnalysisTool.Network;

// Coffres de banque et de guilde vus en jeu (vaults.json).
internal sealed record VaultItem(int Item, long Quantity, double Price, double Durability);

internal sealed class VaultBox
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public bool Guild { get; set; }
    public DateTime LastUpdate { get; set; } // vide tant que le coffre n'a pas été ouvert
    public List<VaultItem> Items { get; set; } = new();
}

internal sealed class VaultPlace
{
    public string Cluster { get; set; } = "";
    public string Source { get; set; } = "";
    public string Instance { get; set; } = "";
    public List<VaultBox> Boxes { get; set; } = new();
}

internal sealed partial class DamageMeter
{
    private static readonly string VaultFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "albion-stats", "vaults.json");

    private List<VaultPlace>? _vaults;
    private readonly Dictionary<long, double> _durability = new(); // objet -> durabilité actuelle
    private readonly Dictionary<Guid, List<VaultItem>> _attached = new(); // contenus reçus sur cette carte
    private readonly HashSet<Guid> _announced = new(); // coffres annoncés sur cette carte
    private volatile int _vaultVersion;

    public int VaultVersion => _vaultVersion;
    private List<VaultPlace> AllVaults => _vaults ??= ReadJson<List<VaultPlace>>(VaultFile) ?? new();

    // Appelé sous _sync quand la carte change.
    private void ResetVaultMemory()
    {
        _attached.Clear();
        _announced.Clear();
        _durability.Clear();
    }

    // Appelé sous _sync pour chaque événement.
    private void UpdateVaults(EventCodes code, Dictionary<byte, object> p)
    {
        if (code is EventCodes.NewSimpleItem or EventCodes.NewEquipmentItem && p.TryGetValue(0, out var id))
        {
            // Équipement : les paramètres sont décalés quand le paramètre 6 est un texte.
            var key = (byte)(code == EventCodes.NewEquipmentItem && p.TryGetValue(6, out var six) && six is string ? 8 : 7);
            if (p.TryGetValue(key, out var durability)) _durability[Long(id)] = Long(durability) / 10000.0;
        }
        else if (code == EventCodes.AttachItemContainer && p.TryGetValue(2, out var owner) && ToGuid(owner) is { } box
            && p.TryGetValue(3, out var slots))
        {
            var content = new List<VaultItem>();
            foreach (var slot in Items(slots).OrderBy(x => x.Key))
            {
                var objectId = Long(slot.Value);
                if (_items.TryGetValue(objectId, out var item))
                    content.Add(new VaultItem(item.Index, item.Quantity, _prices.GetValueOrDefault(item.Index), _durability.GetValueOrDefault(objectId)));
            }
            _attached[box] = content;
            FillBoxes(box);
        }
        else if (code is EventCodes.BankVaultInfo or EventCodes.GuildVaultInfo) ReadVaultInfo(code == EventCodes.GuildVaultInfo, p);
    }

    // 2 = identifiants des coffres, 3 = leurs noms.
    private void ReadVaultInfo(bool guild, Dictionary<byte, object> p)
    {
        if (_cluster.Length == 0 || !p.TryGetValue(2, out var ids)) return;
        var guids = ids is byte[] bytes
            ? bytes.Chunk(16).Where(c => c.Length == 16).Select(c => new Guid(c)).ToList()
            : ids is IEnumerable list ? list.Cast<object>().Select(ToGuid).OfType<Guid>().ToList() : new List<Guid>();
        if (guids.Count == 0) return;
        var names = p.TryGetValue(3, out var n) && n is IEnumerable texts and not string
            ? texts.Cast<object>().Select(x => x?.ToString() ?? "").ToList() : new List<string>();

        var place = AllVaults.FirstOrDefault(v => v.Cluster == _cluster);
        if (place is null) AllVaults.Add(place = new VaultPlace { Cluster = _cluster });
        place.Source = _visit?.Source ?? "";
        place.Instance = _visit?.Instance ?? "";

        var old = place.Boxes.Where(b => b.Guild == guild).ToDictionary(b => b.Id);
        place.Boxes.RemoveAll(b => b.Guild == guild);
        for (var i = 0; i < guids.Count; i++)
        {
            var box = old.GetValueOrDefault(guids[i]) ?? new VaultBox { Id = guids[i], Guild = guild };
            var name = i < names.Count ? names[i] : "";
            box.Name = name == "@BUILDINGS_T1_BANK" ? "Banque" : name.Length > 0 ? name : $"Coffre {i + 1}";
            place.Boxes.Add(box);
            _announced.Add(box.Id);
        }
        foreach (var guid in guids) FillBoxes(guid);
        SaveVaults();
    }

    private void FillBoxes(Guid id)
    {
        if (!_announced.Contains(id) || !_attached.TryGetValue(id, out var content)) return;
        var box = AllVaults.Where(v => v.Cluster == _cluster).SelectMany(v => v.Boxes).FirstOrDefault(b => b.Id == id);
        if (box is null) return;
        box.Items = content;
        box.LastUpdate = DateTime.UtcNow;
        SaveVaults();
    }

    private void SaveVaults()
    {
        _vaultVersion++;
        WriteJson(VaultFile, AllVaults);
    }

    // Copie pour l'affichage.
    public List<VaultPlace> Vaults()
    {
        lock (_sync)
            return AllVaults.Select(v => new VaultPlace
            {
                Cluster = v.Cluster, Source = v.Source, Instance = v.Instance,
                Boxes = v.Boxes.Select(b => new VaultBox
                {
                    Id = b.Id, Name = b.Name, Guild = b.Guild, LastUpdate = b.LastUpdate, Items = b.Items.ToList()
                }).ToList()
            }).ToList();
    }

    public void RemoveVault(string cluster)
    {
        lock (_sync)
        {
            AllVaults.RemoveAll(v => v.Cluster == cluster);
            SaveVaults();
        }
    }
}
