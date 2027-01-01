using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

// Onglet « Recherche d'objet » : liste et filtres à gauche, prix à droite.
internal sealed partial class SearchPanel : Grid
{
    private static readonly (string Name, string Color)[] Cities =
    [
        ("Smuggler's Den", "#A8243A"), ("Black Market", "#8E1F3E"), ("Brecilien", "#E862B4"), ("Caerleon", "#D9243F"),
        ("Forest Cross", "#20262C"), ("Highland Cross", "#20262C"), ("Mountain Cross", "#20262C"), ("Steppe Cross", "#20262C"),
        ("Swamp Cross", "#20262C"), ("Fort Sterling", "#8FA6AE"), ("Martlock", "#4A5FC8"), ("Lymhurst", "#1F9D6B"),
        ("Bridgewatch", "#D98E2B"), ("Thetford", "#7B3FA8")
    ];
    private static readonly string[] Qualities = ["Normale", "Acceptable", "Admirable", "Formidable", "Exceptionnelle"];
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly string FavoritesFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "albion-stats", "favorites.json");

    private DamageMeter? _meter;
    private Catalog? _catalog;
    private bool _loading, _resetting;
    private readonly HashSet<string> _favorites = new();

    private readonly TextBox _text = new() { Watermark = "Rechercher" };
    private readonly ComboBox[] _categories = Enumerable.Range(0, 4).Select(_ => Combo()).ToArray();
    private readonly ComboBox _tier = Combo(), _level = Combo(), _city = Combo();
    private readonly CheckBox _onlyFavorites = new() { Content = "Montrer seulement les favoris" };
    private readonly ListBox _list = new() { Background = Brushes.Transparent };
    private readonly TextBlock _count = new() { Text = "Chargement des objets…", Margin = new Thickness(8) };

    private CatalogItem? _item;
    private int _quality = 1, _days = 30, _request;
    private List<JsonElement> _prices = new(), _history = new();
    private DateTime _updated;
    private string _error = "";
    private readonly StackPanel _header = new() { Spacing = 4 };
    private readonly StackPanel _table = new(), _qualityTable = new(), _legend = new();
    private readonly PriceChart _chart = new() { Height = 240 };
    private readonly Control _detail;
    private readonly TabItem _infoTab = new() { Header = "Information" };

    private static ComboBox Combo() => new() { HorizontalAlignment = HorizontalAlignment.Stretch };

    public SearchPanel()
    {
        ColumnDefinitions = new ColumnDefinitions("520,*");
        Margin = new Thickness(8);
        try
        {
            if (File.Exists(FavoritesFile))
                _favorites.UnionWith(JsonSerializer.Deserialize<string[]>(File.ReadAllText(FavoritesFile))!);
        }
        catch (Exception e) { Console.Error.WriteLine("Favoris illisibles : " + e.Message); }

        // Filtres
        _tier.ItemsSource = Enumerable.Range(1, 8).Select(i => $"Tier {i}").Prepend("").ToArray();
        _level.ItemsSource = Enumerable.Range(0, 5).Select(i => $"{i}").Prepend("").ToArray();
        var filters = new UniformGrid { Columns = 3 };
        string[] labels = ["Catégorie", "Sous-catégorie 1", "Sous-catégorie 2", "Sous-catégorie 3", "Tiers", "Enchantement"];
        ComboBox[] boxes = [.. _categories, _tier, _level];
        for (var i = 0; i < boxes.Length; i++)
            filters.Children.Add(new StackPanel { Margin = new Thickness(0, 0, 8, 6), Children = { Label(labels[i]), boxes[i] } });
        for (var i = 0; i < 4; i++)
        {
            var depth = i;
            _categories[i].SelectionChanged += (_, _) => CategoryChanged(depth);
        }
        _tier.SelectionChanged += (_, _) => Filter();
        _level.SelectionChanged += (_, _) => Filter();
        _text.TextChanged += (_, _) => Filter();
        _onlyFavorites.IsCheckedChanged += (_, _) => Filter();
        _onlyAlerts.IsCheckedChanged += (_, _) => Filter();

        var reset = new Button { Content = "⟳", FontSize = 18, Margin = new Thickness(6, 0, 0, 0) };
        reset.Click += (_, _) =>
        {
            _resetting = true;
            _text.Text = "";
            _onlyFavorites.IsChecked = false;
            _onlyAlerts.IsChecked = false;
            _tier.SelectedIndex = _level.SelectedIndex = -1;
            _categories[0].SelectedIndex = -1;
            for (var i = 1; i < 4; i++) _categories[i].ItemsSource = null;
            _resetting = false;
            Filter();
        };
        var search = new DockPanel();
        DockPanel.SetDock(reset, Dock.Right);
        search.Children.Add(reset);
        search.Children.Add(_text);

        var left = new DockPanel { Margin = new Thickness(0, 0, 10, 0) };
        var top = Box(new StackPanel { Spacing = 8, Children = { search, filters, _onlyFavorites, _onlyAlerts } });
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_count, Dock.Bottom);
        left.Children.Add(top);
        left.Children.Add(_count);
        left.Children.Add(_list);
        _list.ItemTemplate = new FuncDataTemplate<CatalogItem>((item, _) => item is null ? new Panel() : ItemRow(item));
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedItem is CatalogItem item) Select(item);
        };
        Children.Add(left);

        // Détail
        _city.ItemsSource = Cities.Select(c => c.Name).Prepend("Tous les emplacements").ToArray();
        _city.SelectedIndex = 0;
        _city.Width = 230;
        _city.HorizontalAlignment = HorizontalAlignment.Left;
        _city.SelectionChanged += (_, _) => DrawPrices();
        var quality = Choices(Qualities.Select((q, i) => (q, i + 1)), 1, v => { _quality = v; DrawPrices(); _ = LoadHistory(); });
        var period = Choices([("7D", 7), ("30D", 30), ("90D", 90), ("180D", 180), ("1Y", 365), ("Tout", 2000)], 30, v => { _days = v; _ = LoadHistory(); });
        static Control Wide(Control child) => new ScrollViewer { Content = child, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var tabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = "Général", Content = new StackPanel { Spacing = 8, Children =
                {
                    new WrapPanel { Children = { _city, quality } }, Wide(_table),
                    Box(new StackPanel { Spacing = 6, Children = { Label("Historique"), period, _legend, _chart } })
                } } },
                new TabItem { Header = "Qualité", Content = Wide(_qualityTable) },
                new TabItem { Header = "Prix réel", Content = Wide(_realTable) },
                new TabItem { Header = "Suivi", Content = _tracking },
                _infoTab
            }
        };
        tabs.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, tabs) && _infoTab.IsSelected) _ = DrawInfo(); };
        _infoTab.Content = _info;
        _detail = new ScrollViewer { Content = new StackPanel { Spacing = 8, Children = { _header, tabs } }, IsVisible = false };
        SetColumn(_detail, 1);
        Children.Add(_detail);
    }

    private static TextBlock Label(string text, double size = 13, string? color = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        if (color is not null) block.Foreground = Brush.Parse(color);
        return block;
    }

    private static Border Box(Control child) => new()
    {
        Child = child, Background = Brush.Parse("#181E24"), BorderBrush = Brush.Parse("#323B44"),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10)
    };

    private static Control Choices(IEnumerable<(string Label, int Value)> choices, int start, Action<int> set)
    {
        var panel = new WrapPanel();
        var buttons = new List<ToggleButton>();
        foreach (var (label, value) in choices)
        {
            var button = new ToggleButton { Content = label, IsChecked = value == start, Margin = new Thickness(0, 0, 4, 4) };
            button.Click += (_, _) =>
            {
                foreach (var other in buttons) other.IsChecked = other == button;
                set(value);
            };
            buttons.Add(button);
            panel.Children.Add(button);
        }
        return panel;
    }

    public void Update(DamageMeter meter)
    {
        _meter = meter;
        CheckAlertsIfDue();
        if (_catalog is null && !_loading && IsEffectivelyVisible) _ = LoadCatalog();
    }

    private async Task LoadCatalog()
    {
        _loading = true;
        try
        {
            _catalog = await Task.Run(() => Catalog.LoadAsync());
            _categories[0].ItemsSource = _catalog.Categories;
            Filter();
        }
        catch (Exception e)
        {
            _count.Text = "Objets indisponibles : " + e.Message;
            await Task.Delay(TimeSpan.FromMinutes(1));
        }
        _loading = false;
    }

    private void CategoryChanged(int depth)
    {
        if (_resetting) return;
        _resetting = true;
        for (var i = depth + 1; i < 4; i++) _categories[i].ItemsSource = null;
        if (depth < 3 && _categories[depth].SelectedItem is CatalogNode node) _categories[depth + 1].ItemsSource = node.Children;
        _resetting = false;
        Filter();
    }

    private void Filter()
    {
        if (_resetting || _catalog is null) return;
        var text = _text.Text?.Trim() ?? "";
        var path = _categories.Select(c => (c.SelectedItem as CatalogNode)?.Id).ToArray();
        var found = _catalog.Items.Where(i =>
            (text.Length == 0 || i.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                || i.English.Contains(text, StringComparison.OrdinalIgnoreCase) || i.Unique.Contains(text, StringComparison.OrdinalIgnoreCase))
            && path.Select((id, d) => id is null || i.Path[d] == id).All(ok => ok)
            && (_tier.SelectedIndex <= 0 || i.Tier == _tier.SelectedIndex)
            && (_level.SelectedIndex <= 0 || i.Level == _level.SelectedIndex - 1)
            && (_onlyFavorites.IsChecked != true || _favorites.Contains(i.Unique))
            && (_onlyAlerts.IsChecked != true || Alerts.Any(a => a.Active && a.Unique == i.Unique))).ToList();
        _list.ItemsSource = found;
        _count.Text = $"{found.Count}/{_catalog.Items.Count}";
    }

    private Control ItemRow(CatalogItem item)
    {
        var icon = Icons.For(item.Index);
        icon.Width = icon.Height = 60;
        var favorite = new CheckBox { IsChecked = _favorites.Contains(item.Unique), VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(favorite, "Favori");
        favorite.IsCheckedChanged += (_, _) =>
        {
            if (favorite.IsChecked == true) _favorites.Add(item.Unique); else _favorites.Remove(item.Unique);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FavoritesFile)!);
                File.WriteAllText(FavoritesFile, JsonSerializer.Serialize(_favorites));
            }
            catch (Exception e) { Console.Error.WriteLine("Favoris non sauvegardés : " + e.Message); }
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("70,*,Auto") };
        var names = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Label(item.Name), Label(item.English), Label($"{_meter?.GamePrice(item.Index) ?? 0:N0}", 12, "#7C8894") }
        };
        SetColumn(names, 1);
        SetColumn(favorite, 2);
        grid.Children.AddRange([icon, names, favorite]);
        return grid;
    }

    private string Host => _meter?.Server switch { "Amériques" => "west", "Asie" => "east", _ => "europe" };

    private void Select(CatalogItem item)
    {
        _item = item;
        _prices = new();
        _history = new();
        _error = "";
        _detail.IsVisible = true;
        DrawHeader();
        DrawPrices();
        DrawChart();
        _ = LoadPrices();
        _ = LoadHistory();
        _ = LoadGold();
        DrawTracking();
        _ = DrawInfo();
    }

    private async Task LoadPrices()
    {
        if (_item is not { } item) return;
        try
        {
            using var doc = JsonDocument.Parse(await Aodp.GetStringAsync(
                $"https://{Host}.albion-online-data.com/api/v2/stats/prices/{Uri.EscapeDataString(item.Unique)}.json"));
            if (_item != item) return;
            _prices = doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToList();
            _updated = DateTime.Now;
            _error = "";
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Prix indisponibles : " + e.Message);
            _error = "Prix indisponibles : " + e.Message;
        }
        DrawHeader();
        DrawPrices();
    }

    private async Task LoadHistory()
    {
        if (_item is not { } item) return;
        var request = ++_request;
        var from = DateTime.UtcNow.AddDays(-_days).ToString("M-d-yyyy", CultureInfo.InvariantCulture);
        try
        {
            using var doc = JsonDocument.Parse(await Aodp.GetStringAsync(
                $"https://{Host}.albion-online-data.com/api/v2/stats/history/{Uri.EscapeDataString(item.Unique)}.json?time-scale=24&qualities={_quality}&date={from}"));
            if (request != _request) return; // une demande plus récente est partie
            _history = doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToList();
        }
        catch (Exception e) { Console.Error.WriteLine("Historique indisponible : " + e.Message); }
        DrawChart();
    }

    private void DrawHeader()
    {
        if (_item is not { } item) return;
        _header.Children.Clear();
        var icon = Icons.For(item.Index);
        icon.Width = icon.Height = 90;
        var refresh = new Button { Content = "⟳" };
        refresh.Click += (_, _) => { _ = LoadPrices(); _ = LoadHistory(); };
        var tags = new WrapPanel();
        var node = _catalog!.Categories;
        var words = new List<string> { $"T{item.Tier}.{item.Level}" };
        foreach (var id in item.Path)
        {
            if (node.FirstOrDefault(n => n.Id == id) is not { } found) break;
            words.Add(found.Name);
            node = found.Children;
        }
        foreach (var word in words)
            tags.Children.Add(new Border { Child = Label(word), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 2), Margin = new Thickness(0, 0, 4, 0) });
        var info = new StackPanel
        {
            Spacing = 3, Margin = new Thickness(12, 0),
            Children =
            {
                Label($"{item.Name} T{item.Tier}.{item.Level}", 20), tags, Label(item.Unique, 12),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
                {
                    Label(_prices.Count > 0 ? $"Dernière mise à jour : {_updated:dd/MM/yyyy HH:mm:ss}" : _error.Length > 0 ? _error : "Chargement des prix…"), refresh
                } }
            }
        };
        _header.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, info } });
    }

    private static string Key(string city) => new(city.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());

    private JsonElement? Price(string city, int quality)
    {
        foreach (var e in _prices)
            if (Key(e.GetProperty("city").GetString() ?? "") == Key(city) && e.GetProperty("quality").GetInt32() == quality) return e;
        return null;
    }

    private static (string Price, string Age) Cell(JsonElement? entry, string field)
    {
        if (entry is not { } e || !e.TryGetProperty(field, out var p) || p.GetDouble() <= 0) return ("-", "-");
        var age = "-";
        if (DateTime.TryParse(e.GetProperty(field + "_date").GetString(), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date))
        {
            var past = DateTime.UtcNow - date;
            age = past.TotalDays > 365 ? "Plus d'un an" : past.TotalDays >= 1 ? $"{past.TotalDays:0} Jours"
                : past.TotalHours >= 1 ? $"{past.TotalHours:0} Heures" : $"{Math.Max(0, past.TotalMinutes):0} Minutes";
        }
        return (p.GetDouble().ToString("N0"), age);
    }

    private static Control TableRow(string first, string color, IEnumerable<string> cells, double width)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 30 };
        row.Children.Add(new Border { Width = 140, Background = Brush.Parse(color), Padding = new Thickness(6, 0), Child = Label(first) });
        foreach (var cell in cells)
        {
            var text = Label(cell);
            text.Width = width;
            text.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(text);
        }
        return row;
    }

    private void DrawPrices()
    {
        _table.Children.Clear();
        _qualityTable.Children.Clear();
        DrawReal();
        string[] fields = ["sell_price_min", "sell_price_max", "buy_price_min", "buy_price_max"];
        _table.Children.Add(TableRow("Emplacement", "#181E24",
            ["Prix de vente MIN", "Date (vente MIN)", "Prix de vente MAX", "Date (vente MAX)", "Prix d'achat MIN", "Date (Achat MIN)", "Prix d'achat MAX", "Date (Achat MAX)"], 120));
        _qualityTable.Children.Add(TableRow("Emplacement", "#181E24", Qualities, 100));
        foreach (var (city, color) in Cities)
        {
            if (_city.SelectedIndex > 0 && (string?)_city.SelectedItem != city) continue;
            var entry = Price(city, _quality);
            _table.Children.Add(TableRow(city, color, fields.SelectMany(f =>
            {
                var cell = Cell(entry, f);
                return new[] { cell.Price, cell.Age };
            }), 120));
            _qualityTable.Children.Add(TableRow(city, color, Enumerable.Range(1, 5).Select(q => Cell(Price(city, q), "sell_price_min").Price), 100));
        }
    }

    private void DrawChart()
    {
        var series = new List<(IBrush, List<(DateTime, double)>)>();
        _legend.Children.Clear();
        var legend = new WrapPanel();
        foreach (var entry in _history)
        {
            var name = entry.GetProperty("location").GetString() ?? "";
            var color = Cities.FirstOrDefault(c => Key(c.Name) == Key(name)).Color;
            var brush = Brush.Parse(color is null or "#20262C" ? "#C8D0D8" : color);
            var points = entry.GetProperty("data").EnumerateArray()
                .Select(d => (d.GetProperty("timestamp").GetDateTime(), d.GetProperty("avg_price").GetDouble()))
                .OrderBy(p => p.Item1).ToList();
            if (points.Count == 0) continue;
            series.Add((brush, points));
            var text = Label("● " + name);
            text.Foreground = brush;
            text.Margin = new Thickness(0, 0, 14, 0);
            legend.Children.Add(text);
        }
        _legend.Children.Add(series.Count > 0 ? legend : Label("Pas d'historique."));
        _chart.Show(series);
    }
}

// Courbes des prix moyens par ville.
internal sealed class PriceChart : Control
{
    private List<(IBrush Brush, List<(DateTime Time, double Price)> Points)> _series = new();

    public void Show(List<(IBrush, List<(DateTime, double)>)> series)
    {
        _series = series;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_series.Count == 0) return;
        var all = _series.SelectMany(s => s.Points).ToList();
        DateTime first = all.Min(p => p.Time), last = all.Max(p => p.Time);
        var sorted = all.Select(p => p.Price).OrderBy(v => v).ToList();
        double max = Math.Max(1, Math.Min(sorted[^1], sorted[(int)(sorted.Count * .9)] * 2.5)), span = Math.Max(1, (last - first).TotalSeconds);
        var width = Bounds.Width - 70;
        var height = Bounds.Height - 30;
        Point At((DateTime Time, double Price) p) => new(60 + (p.Time - first).TotalSeconds / span * width, 5 + height - Math.Min(p.Price, max) / max * height);
        void Write(string text, double x, double y) => context.DrawText(
            new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 11, Brushes.Gray), new Point(x, y));
        Write($"{max:N0}", 0, 0);
        Write("0", 0, height - 5);
        Write($"{first:dd/MM/yyyy}", 60, height + 12);
        Write($"{last:dd/MM/yyyy}", Math.Max(60, Bounds.Width - 75), height + 12);
        context.DrawLine(new Pen(Brushes.DimGray), new Point(60, height + 5), new Point(60 + width, height + 5));
        foreach (var (brush, points) in _series)
        {
            var pen = new Pen(brush, 1.5);
            for (var i = 0; i < points.Count; i++)
            {
                if (i > 0) context.DrawLine(pen, At(points[i - 1]), At(points[i]));
                context.DrawEllipse(brush, null, At(points[i]), 2.5, 2.5);
            }
        }
    }
}
