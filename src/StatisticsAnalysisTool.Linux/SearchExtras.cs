using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

internal sealed class PriceAlert
{
    public string Unique { get; set; } = "";
    public string Name { get; set; } = "";
    public int Kind { get; set; } // 0 prix, 1 disponibilité, 2 marché noir
    public double Price { get; set; }
    public int Minutes { get; set; } = 5;
    public bool Active { get; set; }
}

// Sous-onglets « Prix réel », « Suivi » et « Information ».
internal sealed partial class SearchPanel
{
    private static readonly string AlertsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "albion-stats", "alerts.json");

    private readonly StackPanel _realTable = new(), _tracking = new() { Spacing = 8 }, _info = new() { Spacing = 8 };
    private readonly CheckBox _onlyAlerts = new() { Content = "Montrer seulement les objets avec alerte" };
    private readonly List<string> _notices = new();
    private List<PriceAlert>? _alerts;
    private DateTime _nextCheck, _goldAt;
    private double _gold;
    private bool _checking;
    private Task<ItemData>? _data;

    private List<PriceAlert> Alerts
    {
        get
        {
            if (_alerts is not null) return _alerts;
            try { if (File.Exists(AlertsFile)) _alerts = JsonSerializer.Deserialize<List<PriceAlert>>(File.ReadAllText(AlertsFile)); }
            catch (Exception e) { Console.Error.WriteLine("Alertes illisibles : " + e.Message); }
            return _alerts ??= new();
        }
    }

    private void SaveAlerts()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AlertsFile)!);
            File.WriteAllText(AlertsFile, JsonSerializer.Serialize(Alerts));
        }
        catch (Exception e) { Console.Error.WriteLine("Alertes non sauvegardées : " + e.Message); }
    }

    // Prix réel : silver -> or -> dollars, même calcul que l'application d'origine.
    private async Task LoadGold()
    {
        if (DateTime.UtcNow - _goldAt < TimeSpan.FromHours(1)) return;
        _goldAt = DateTime.UtcNow;
        try
        {
            using var doc = JsonDocument.Parse(await Aodp.GetStringAsync($"https://{Host}.albion-online-data.com/api/v2/stats/gold.json?count=1"));
            _gold = doc.RootElement[0].GetProperty("price").GetDouble();
            DrawReal();
        }
        catch (Exception e)
        {
            _goldAt = default;
            Console.Error.WriteLine("Cours de l'or indisponible : " + e.Message);
        }
    }

    private string Dollars(int quality, string city)
    {
        var entry = Price(city, quality);
        if (_gold <= 0 || entry is not { } e || e.GetProperty("sell_price_min").GetDouble() <= 0) return "0";
        var gold = Math.Floor(e.GetProperty("sell_price_min").GetDouble() / _gold);
        return $"{gold * 99.95 / 19000:0.00} - {gold * 4.95 / 800:0.00} $";
    }

    private void DrawReal()
    {
        _realTable.Children.Clear();
        _realTable.Children.Add(TableRow("Ville", "#181E24", Qualities, 130));
        foreach (var (city, color) in Cities)
        {
            if (_city.SelectedIndex > 0 && (string?)_city.SelectedItem != city) continue;
            _realTable.Children.Add(TableRow(city, color, Enumerable.Range(1, 5).Select(q => Dollars(q, city)), 130));
        }
    }

    // Suivi
    private void DrawTracking()
    {
        _tracking.Children.Clear();
        if (_item is not { } item) return;
        _tracking.Children.Add(Label("Suivez cet article et recevez une notification unique lorsqu'une condition sera remplie."));
        foreach (var notice in _notices.TakeLast(5)) _tracking.Children.Add(Label(notice, 13, "#5CE08A"));
        Section(item, 0, "Suivi des prix", "Vous avertit lorsqu'une offre de vente atteint ou passe sous le prix défini.", "Plafond de prix");
        Section(item, 1, "Disponibilité sur le marché", "Vous avertit dès qu'une offre de vente est signalée.", null);
        Section(item, 2, "Ordres d'achat du marché noir", "Vous avertit quand l'ordre d'achat le plus élevé atteint le prix minimum.", "Prix minimum de l'ordre d'achat");
    }

    private void Section(CatalogItem item, int kind, string title, string help, string? priceLabel)
    {
        var alert = Alerts.FirstOrDefault(a => a.Unique == item.Unique && a.Kind == kind)
            ?? new PriceAlert { Unique = item.Unique, Name = item.Name, Kind = kind };
        var price = new TextBox { Text = alert.Price > 0 ? $"{alert.Price:0}" : "", Width = 180 };
        var age = new TextBox { Text = $"{alert.Minutes}", Width = 90 };
        var active = new CheckBox { Content = "Alerte ON/OFF", IsChecked = alert.Active };
        void Changed()
        {
            alert.Price = double.TryParse(price.Text, out var p) ? p : 0;
            alert.Minutes = int.TryParse(age.Text, out var m) && m > 0 ? m : 5;
            alert.Active = active.IsChecked == true;
            if (!Alerts.Contains(alert)) Alerts.Add(alert);
            SaveAlerts();
            _nextCheck = DateTime.UtcNow.AddSeconds(5);
        }
        price.LostFocus += (_, _) => Changed();
        age.LostFocus += (_, _) => Changed();
        active.IsCheckedChanged += (_, _) => Changed();
        static Control Line(string label, Control control, string after = "") => new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Children = { Label(label), control, Label(after) }
        };
        var panel = new StackPanel { Spacing = 6, Children = { Label(title, 15), Label(help, 12) } };
        if (priceLabel is not null) panel.Children.Add(Line(priceLabel, price));
        panel.Children.Add(Line("Âge maximal pour le prix", age, "Minutes"));
        panel.Children.Add(active);
        _tracking.Children.Add(Box(panel));
    }

    // Appelé chaque seconde : vérifie les alertes actives toutes les 5 minutes.
    private void CheckAlertsIfDue()
    {
        if (_checking || DateTime.UtcNow < _nextCheck) return;
        _nextCheck = DateTime.UtcNow.AddMinutes(5);
        if (Alerts.Any(a => a.Active)) _ = CheckAlerts();
    }

    private async Task CheckAlerts()
    {
        _checking = true;
        try
        {
            var names = string.Join(",", Alerts.Where(a => a.Active).Select(a => a.Unique).Distinct().Take(80).Select(Uri.EscapeDataString));
            using var doc = JsonDocument.Parse(await Aodp.GetStringAsync($"https://{Host}.albion-online-data.com/api/v2/stats/prices/{names}.json"));
            foreach (var alert in Alerts.Where(a => a.Active).ToList())
            {
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    if (e.GetProperty("item_id").GetString() != alert.Unique) continue;
                    var city = e.GetProperty("city").GetString() ?? "";
                    var black = Key(city) == Key("Black Market");
                    if (black != (alert.Kind == 2)) continue;
                    var field = black ? "buy_price_max" : "sell_price_min";
                    var value = e.GetProperty(field).GetDouble();
                    if (value <= 0 || !DateTime.TryParse(e.GetProperty(field + "_date").GetString(), CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
                        || DateTime.UtcNow - date > TimeSpan.FromMinutes(alert.Minutes)) continue;
                    if (alert.Kind == 0 && !(value <= alert.Price)) continue;
                    if (alert.Kind == 2 && !(alert.Price > 0 && value >= alert.Price)) continue;
                    alert.Active = false; // une seule notification
                    Notify($"{alert.Name} : {value:N0} à {city}");
                    SaveAlerts();
                    break;
                }
            }
        }
        catch (Exception e) { Console.Error.WriteLine("Alertes non vérifiées : " + e.Message); }
        _checking = false;
    }

    private void Notify(string message)
    {
        _notices.Add($"{DateTime.Now:HH:mm} {message}");
        try
        {
            var start = new ProcessStartInfo("notify-send") { UseShellExecute = false };
            start.ArgumentList.Add("Albion Stats");
            start.ArgumentList.Add(message);
            Process.Start(start)?.Dispose();
        }
        catch (Exception e) { Console.Error.WriteLine("Notification impossible : " + e.Message); }
        DrawTracking();
    }

    // Information
    private static readonly HttpClient Images = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly Dictionary<string, Task<Bitmap?>> SpellIcons = new();

    private static Image SpellIcon(string id)
    {
        var image = new Image { Width = 56, Height = 56 };
        async Task<Bitmap?> Download()
        {
            try { return new Bitmap(new MemoryStream(await Images.GetByteArrayAsync($"https://render.albiononline.com/v1/spell/{Uri.EscapeDataString(id)}.png?size=64"))); }
            catch (Exception e) { Console.Error.WriteLine($"Icône de sort {id} indisponible : {e.Message}"); return null; }
        }
        async Task Show()
        {
            if (!SpellIcons.TryGetValue(id, out var task)) SpellIcons[id] = task = Download();
            image.Source = await task;
        }
        _ = Show();
        return image;
    }

    private async Task DrawInfo()
    {
        _info.Children.Clear();
        if (_item is not { } item || !_infoTab.IsSelected) return;
        _info.Children.Add(Label("Chargement de la fiche (long la première fois)…"));
        ItemData data;
        try
        {
            if (_data is null || _data.IsFaulted) _data = Task.Run(() => ItemData.LoadAsync());
            data = await _data;
        }
        catch (Exception e)
        {
            _info.Children.Clear();
            _info.Children.Add(Label("Fiche indisponible : " + e.Message));
            return;
        }
        if (_item != item) return;
        _info.Children.Clear();
        if (data.Item(item.Unique) is not { } raw)
        {
            _info.Children.Add(Label("Pas d'information pour cet objet."));
            return;
        }

        var facts = new StackPanel { Spacing = 6, Children = { Label("Information", 16) } };
        static string YesNo(string v) => v == "true" ? "Oui" : "Non";
        foreach (var (label, value) in new[]
        {
            ("Catégorie", ItemData.Str(raw, "@shopcategory")), ("Sous-catégorie", ItemData.Str(raw, "@shopsubcategory1")),
            ("Durabilité", ItemData.Str(raw, "@durability")), ("Peut être surchargé(e)", YesNo(ItemData.Str(raw, "@canbeovercharged"))),
            ("Montrer dans l'hôtel des ventes", YesNo(ItemData.Str(raw, "@showinmarketplace"))), ("Poids", ItemData.Str(raw, "@weight"))
        })
        {
            var name = Label(label);
            name.Width = 280;
            facts.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { name, Label(value.Length > 0 ? value : "-") } });
        }
        _info.Children.Add(Box(facts));

        var stats = new StackPanel { Spacing = 8, Children = { Label("Statistiques", 16) } };
        string[] names = ["Puissance d'objet", "Dégâts d'auto-attaque", "Vitesse d'auto-attaque", "Portée d'attaque", "Régén. de santé bonus"];
        for (var i = 0; i < ItemData.Stats.Length; i++)
        {
            var stat = ItemData.Stats[i];
            var value = i == 0 ? ItemData.Power(raw, item.Level) : ItemData.Num(raw, stat);
            var shown = i == 2 ? $"{value:0.00}/s" : i == 3 ? $"{value:0.0} m" : i == 4 ? $"+{value:0.00}/s" : $"{value:0}";
            var name = Label(names[i]);
            name.Width = 220;
            var number = Label(shown);
            number.Width = 80;
            var max = data.Max.GetValueOrDefault(stat);
            var bar = new Panel
            {
                Width = 220, Height = 8, Children =
                {
                    new Border { Background = Brush.Parse("#10151A") },
                    new Border { Background = Brush.Parse("#22C05A"), HorizontalAlignment = HorizontalAlignment.Left, Width = max > 0 ? Math.Min(220, 220 * value / max) : 0 }
                }
            };
            stats.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { name, number, bar } });
        }
        _info.Children.Add(Box(stats));

        var spells = data.Spells(raw);
        if (spells.Count == 0) return;
        var all = new StackPanel { Spacing = 6, Children = { Label("Sorts", 16) } };
        foreach (var group in spells.GroupBy(s => s.Passive).OrderBy(g => g.Key))
        {
            all.Children.Add(Label(group.Key ? "PASSIF" : "ACTIF", 12));
            var wrap = new WrapPanel();
            foreach (var spell in group)
            {
                var name = Label(spell.Name, 12);
                name.TextWrapping = TextWrapping.Wrap;
                name.HorizontalAlignment = HorizontalAlignment.Center;
                var card = Box(new StackPanel { Width = 120, Spacing = 6, Children = { SpellIcon(spell.Id), name } });
                card.Margin = new Thickness(0, 0, 6, 6);
                var text = Label(spell.Description);
                text.TextWrapping = TextWrapping.Wrap;
                ToolTip.SetTip(card, new StackPanel
                {
                    Width = 340, Spacing = 4, Children =
                    {
                        Label(spell.Name, 17), Label(spell.Category, 12, "#E8B84F"), text,
                        Label($"Coût en énergie : {spell.Energy}"), Label($"Incantation : {spell.Casting}s"),
                        Label($"Portée : {spell.Range}m"), Label($"Recharge : {spell.Cooldown}s")
                    }
                });
                wrap.Children.Add(card);
            }
            all.Children.Add(wrap);
        }
        _info.Children.Add(Box(all));
    }
}
