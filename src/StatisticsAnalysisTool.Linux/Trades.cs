using System.Globalization;
using System.Text.Json;
using StatisticsAnalysisTool.Network;

// Transactions : courriers du marché, ventes et achats directs, ajouts manuels (trades.json).
internal sealed class Trade
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long SourceId { get; set; }
    public DateTime Time { get; set; } // UTC
    public string Kind { get; set; } = "";
    public string City { get; set; } = "";
    public string Item { get; set; } = "";
    public int Quantity { get; set; }
    public double Total { get; set; } // silver, hors taxes
    public double Tax { get; set; }
    public double TaxRate { get; set; }
    public string Note { get; set; } = "";
    public bool IsSale => Kind.EndsWith("sell") || Kind.StartsWith("sell");
    public double Net => (IsSale ? Total : -Total) - Tax;
}

internal sealed class TradeSettings
{
    public bool Active { get; set; } = true;
    public bool IgnoreZero { get; set; }
    public double MarketTax { get; set; } = 4;
    public double SetupTax { get; set; } = 2.5;
    public int KeepDays { get; set; } // 0 : jamais supprimer
}

internal sealed partial class DamageMeter
{
    private static readonly string TradesFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "albion-stats", "trades.json");
    private static readonly string TradeSettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "albion-stats", "trade-settings.json");

    private List<Trade>? _trades;
    private TradeSettings? _tradeSettings;
    private string _tradeCluster = "";
    private readonly Dictionary<long, (string City, string Type, long Ticks)> _mails = new();
    private readonly Dictionary<long, (double Unit, double Fee, string Item)> _offers = new(), _orders = new();
    public int TradeVersion { get; private set; }

    public TradeSettings TradeOptions
    {
        get
        {
            lock (_sync) return _tradeSettings ??= ReadJson<TradeSettings>(TradeSettingsFile) ?? new();
        }
    }

    private static T? ReadJson<T>(string file) where T : class
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file)) : null; }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Fichier illisible {file} : {e.Message}");
            File.Copy(file, file + ".bak", true);
            return null;
        }
    }

    private static void WriteJson<T>(string file, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(value));
            File.Move(file + ".tmp", file, true);
        }
        catch (Exception e) { Console.Error.WriteLine($"Sauvegarde impossible {file} : {e.Message}"); }
    }

    private List<Trade> AllTrades => _trades ??= ReadJson<List<Trade>>(TradesFile) ?? new();

    private void SaveTrades()
    {
        var days = TradeOptions.KeepDays;
        if (days > 0) AllTrades.RemoveAll(t => t.Time < DateTime.UtcNow.AddDays(-days));
        WriteJson(TradesFile, AllTrades);
        TradeVersion++;
    }

    public List<Trade> Trades()
    {
        lock (_sync) return AllTrades.OrderByDescending(t => t.Time).ToList();
    }

    public void AddTrade(Trade trade)
    {
        lock (_sync)
        {
            AllTrades.Add(trade);
            SaveTrades();
        }
    }

    public void DeleteTrades(HashSet<Guid> ids)
    {
        lock (_sync)
        {
            AllTrades.RemoveAll(t => ids.Contains(t.Id));
            SaveTrades();
        }
    }

    public void SaveTradeOptions()
    {
        lock (_sync)
        {
            WriteJson(TradeSettingsFile, TradeOptions);
            SaveTrades();
        }
    }

    public static string CityName(string cluster) => cluster switch
    {
        "0007" or "0000-HellDen" => "Thetford", "1002" or "1000-HellDen" => "Lymhurst",
        "2004" or "2000-HellDen" => "Bridgewatch", "3008" or "3004-HellDen" => "Martlock",
        "4002" or "4000-HellDen" => "Fort Sterling", "0301" => "Thetford Portal", "1301" => "Lymhurst Portal",
        "2301" => "Bridgewatch Portal", "3301" => "Martlock Portal", "4301" => "Fort Sterling Portal",
        "5003" => "Brecilien", "3005" or "3013-Auction2" => "Caerleon", "3003" => "Black Market",
        _ => Contents.MapName(cluster[(cluster.LastIndexOf('@') + 1)..]) ?? cluster
    };

    private static string[] Texts(Dictionary<byte, object> p, byte key) =>
        p.TryGetValue(key, out var v) && v is IEnumerable<string> list ? list.ToArray() : [];

    public void TradeRequest(OperationCodes code, Dictionary<byte, object> p)
    {
        lock (_sync)
        {
            if (!TradeOptions.Active) return;
            // Achat direct : objet, quantité, enchère. Vente directe : objet, enchère, type, _, quantité.
            if (code == OperationCodes.AuctionBuyOffer && _offers.TryGetValue(Number(p, 2), out var offer))
                Instant("instant-buy", Number(p, 2), offer, (int)Number(p, 1));
            else if (code == OperationCodes.AuctionSellSpecificItemRequest && _orders.TryGetValue(Number(p, 1), out var order))
                Instant("instant-sell", Number(p, 1), order, (int)Number(p, 4));
        }
    }

    private void Instant(string kind, long id, (double Unit, double Fee, string Item) auction, int quantity)
    {
        if (quantity <= 0) return;
        var sale = kind == "instant-sell";
        var total = (auction.Unit + (sale ? 0 : auction.Fee)) * quantity;
        var rate = sale ? TradeOptions.MarketTax : 0;
        AllTrades.Add(new Trade
        {
            SourceId = id, Time = DateTime.UtcNow, Kind = kind, City = CityName(_tradeCluster),
            Item = auction.Item, Quantity = quantity, Total = total, Tax = total * rate / 100, TaxRate = rate
        });
        SaveTrades();
    }

    public void TradeResponse(OperationCodes code, Dictionary<byte, object> p)
    {
        lock (_sync)
        {
            if (code == OperationCodes.Join && p.TryGetValue(8, out var joined)) _tradeCluster = joined.ToString() ?? "";
            else if (code == OperationCodes.ChangeCluster && p.TryGetValue(0, out var cluster)) _tradeCluster = cluster.ToString() ?? "";
            else if (code is OperationCodes.AuctionGetOffers or OperationCodes.AuctionGetRequests)
            {
                var target = code == OperationCodes.AuctionGetOffers ? _offers : _orders;
                target.Clear();
                foreach (var json in Texts(p, 0))
                {
                    using var doc = JsonDocument.Parse(json);
                    var e = doc.RootElement;
                    double Money(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() / 10000 : 0;
                    target[e.GetProperty("Id").GetInt64()] = (Money("UnitPriceSilver"), Money("TotalDistanceFee"), e.GetProperty("ItemTypeId").GetString() ?? "");
                }
            }
            else if (code == OperationCodes.GetMailInfos)
            {
                long[] ids = Longs(p, 3), ticks = Longs(p, 12);
                string[] cities = Texts(p, 7), types = Texts(p, 11);
                for (var i = 0; i < new[] { ids.Length, ticks.Length, cities.Length, types.Length }.Min(); i++)
                    _mails[ids[i]] = (cities[i], types[i], ticks[i]);
            }
            else if (code == OperationCodes.ReadMail && TradeOptions.Active) ReadMail(Number(p, 0), Text(p, 1));
        }
    }

    private void ReadMail(long id, string content)
    {
        if (!_mails.TryGetValue(id, out var mail) || AllTrades.Any(t => t.SourceId == id && !t.Kind.StartsWith("instant"))) return;
        var kind = mail.Type switch
        {
            "MARKETPLACE_BUYORDER_FINISHED_SUMMARY" => "buy-order",
            "MARKETPLACE_SELLORDER_FINISHED_SUMMARY" => "sell-order",
            "MARKETPLACE_SELLORDER_EXPIRED_SUMMARY" or "BLACKMARKET_SELLORDER_EXPIRED_SUMMARY" => "sell-expired",
            "MARKETPLACE_BUYORDER_EXPIRED_SUMMARY" => "buy-expired",
            _ => ""
        };
        var part = content.Split('|');
        if (kind.Length == 0 || part.Length < 4) return;
        double N(int i) => double.TryParse(part[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;

        var expired = kind.EndsWith("expired");
        var quantity = (int)N(0);
        var item = expired ? part[3] : part[1];
        var total = N(2) / 10000;
        if (kind == "buy-expired")
        {
            // Le courrier donne l'argent rendu : on en déduit le prix de la partie achetée.
            var left = (int)N(1) - quantity;
            total = left > 0 ? total / left * quantity : 0;
        }
        if (TradeOptions.IgnoreZero && total == 0 && quantity == 0) return;
        var setup = TradeOptions.SetupTax;
        var rate = kind.StartsWith("sell") ? TradeOptions.MarketTax + setup : setup;
        var time = mail.Ticks > 0 && mail.Ticks < DateTime.MaxValue.Ticks ? new DateTime(mail.Ticks, DateTimeKind.Utc) : DateTime.UtcNow;
        AllTrades.Add(new Trade
        {
            SourceId = id, Time = time, Kind = kind, City = CityName(mail.City), Item = item,
            Quantity = quantity, Total = total, Tax = total * rate / 100, TaxRate = rate
        });
        SaveTrades();
    }
}
