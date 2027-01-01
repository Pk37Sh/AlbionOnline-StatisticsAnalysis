using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

// Onglet « Supervision des transactions ».
internal sealed class TradePanel : Grid
{
    private static readonly (string Name, string Color)[] Places =
    [
        ("Arthurs Rest", "#F06A5C"), ("Black Market", "#B0304F"), ("Brecilien", "#E862B4"), ("Bridgewatch", "#E89B3A"),
        ("Caerleon", "#E0364F"), ("Fort Sterling", "#E8F0F4"), ("Lymhurst", "#2FB57F"), ("Martlock", "#5A70E0"),
        ("Merlyns Rest", "#3AA6E8"), ("Morganas Rest", "#8DB82F"), ("Smuggler's Den", "#C0303A"), ("Thetford", "#9B4FD0")
    ];
    private static readonly Dictionary<string, string> Kinds = new()
    {
        ["instant-sell"] = "Vente instantanée", ["instant-buy"] = "Achat instantané", ["sell-order"] = "Ordre de vente terminé",
        ["buy-order"] = "Ordre d'achat terminé", ["sell-expired"] = "Ordre de vente expiré", ["buy-expired"] = "Ordre d'achat expiré",
        ["manual-sell"] = "Vente manuelle", ["manual-buy"] = "Achat manuel"
    };
    private const string Green = "#3AD66B", Red = "#E5484D", Blue = "#3AA6E8", Gray = "#A2AFBA";

    private DamageMeter? _meter;
    private Dictionary<string, CatalogItem> _items = new();
    private Dictionary<string, string> _categoryNames = new();
    private bool _loading;
    private string _drawn = "";
    private int _tier = -1, _level = -1, _page;
    private string _place = "";
    private readonly HashSet<Guid> _selected = new();
    private List<Trade> _filtered = new();

    private readonly ToggleSwitch _tracking = new() { OnContent = "Le Traqueur est actif", OffContent = "Le Traqueur est inactif" };
    private readonly TextBox _search = new() { Width = 220, Watermark = "Rechercher" };
    private readonly CalendarDatePicker _from = new() { Width = 150 }, _to = new() { Width = 150 };
    private readonly StackPanel _overview = new() { Spacing = 8 }, _profit = new() { Spacing = 8 },
        _ranking = new() { Spacing = 8 }, _places = new(), _list = new() { Spacing = 4 };
    private readonly StackPanel _settings = new() { Spacing = 8 };
    private readonly ComboBox _step = new() { ItemsSource = new[] { "Heure", "Jour", "Semaine", "Mois", "Année" }, SelectedIndex = 1 };
    private readonly ComboBox _dayChart = new() { ItemsSource = new[] { "Carte thermique", "Barres horaires" }, SelectedIndex = 0 };
    private readonly ComboBox _metric = new() { ItemsSource = new[] { "Profit net", "Profit moyen par transaction", "Nombre de transactions" }, SelectedIndex = 0 };

    public TradePanel()
    {
        RowDefinitions = new RowDefinitions("*,230");
        Margin = new Thickness(8);

        var delete = new Button { Content = "Supprimer les transactions sélectionnées", Background = Brush.Parse("#A82E3C") };
        var armed = false;
        delete.Click += (_, _) =>
        {
            if (_meter is null || _selected.Count == 0) return;
            if (!armed) { armed = true; delete.Content = $"Cliquer encore pour supprimer ({_selected.Count})"; return; }
            armed = false;
            delete.Content = "Supprimer les transactions sélectionnées";
            _meter.DeleteTrades(_selected);
            _selected.Clear();
            Draw(true);
        };
        var all = new Button { Content = "Sélectionner / Tout Désélectionner" };
        all.Click += (_, _) =>
        {
            if (_filtered.All(t => _selected.Contains(t.Id))) _selected.Clear();
            else _selected.UnionWith(_filtered.Select(t => t.Id));
            Draw(true);
        };
        var presets = Choices([("Tout", 0), ("Aujourd'hui", 1), ("7 Jours", 7), ("30 Jours", 30), ("90 Jours", 90), ("1 Année", 365)], 0, days =>
        {
            _from.SelectedDate = days == 0 ? null : DateTime.Today.AddDays(1 - days);
            _to.SelectedDate = days == 0 ? null : DateTime.Today;
        });
        _tracking.IsCheckedChanged += (_, _) =>
        {
            if (_meter is null || _meter.TradeOptions.Active == (_tracking.IsChecked == true)) return;
            _meter.TradeOptions.Active = _tracking.IsChecked == true;
            _meter.SaveTradeOptions();
        };
        _search.TextChanged += (_, _) => Refilter();
        _from.SelectedDateChanged += (_, _) => Refilter();
        _to.SelectedDateChanged += (_, _) => Refilter();
        _step.SelectionChanged += (_, _) => Draw(true);
        _dayChart.SelectionChanged += (_, _) => Draw(true);
        _metric.SelectionChanged += (_, _) => Draw(true);

        var filter = new Expander
        {
            Header = "Filtre", IsExpanded = true, HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new WrapPanel { Children = { Field("STATUT", _tracking), Field("Rechercher", _search), Field("Période", Row(_from, Text("jusqu'à"), _to)), Field(" ", presets) } },
                    Row(delete, all),
                    new WrapPanel { Children =
                    {
                        Field("Tiers", Choices(Enumerable.Range(1, 8).Select(i => ($"T{i}", i)).Prepend(("Tout", -1)), -1, v => { _tier = v; Refilter(); })),
                        Field("Enchantement", Choices(Enumerable.Range(0, 5).Select(i => ($"{i}", i)).Prepend(("Tout", -1)), -1, v => { _level = v; Refilter(); }))
                    } },
                    Field("Lieux", Choices(Places.Select((p, i) => (p.Name, i)).Prepend(("Tout", -1)), -1, v => { _place = v < 0 ? "" : Places[v].Name; Refilter(); }))
                }
            }
        };
        var tabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = "Aperçu des transactions", Content = _overview },
                new TabItem { Header = "Profit au fil du temps", Content = _profit },
                new TabItem { Header = "Classement des articles", Content = _ranking },
                new TabItem { Header = "Lieux", Content = _places },
                new TabItem { Header = "Paramètres", Content = _settings }
            }
        };
        Children.Add(new ScrollViewer { Content = new StackPanel { Spacing = 8, Children = { filter, tabs } } });
        var bottom = new ScrollViewer { Content = _list };
        SetRow(bottom, 1);
        Children.Add(bottom);
    }

    private static TextBlock Text(string text, double size = 13, string? color = null, bool bold = false)
    {
        var block = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal };
        if (color is not null) block.Foreground = Brush.Parse(color);
        return block;
    }

    private static Border Box(Control child, string border = "#323B44") => new()
    {
        Child = child, Background = Brush.Parse("#181E24"), BorderBrush = Brush.Parse(border), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6), Padding = new Thickness(10), Margin = new Thickness(0, 0, 6, 6)
    };

    private static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.AddRange(controls);
        return row;
    }

    private static Control Field(string label, Control control) => new StackPanel
    {
        Spacing = 4, Margin = new Thickness(0, 0, 18, 4), Children = { Text(label), control }
    };

    private static TextBlock Cell(string text, double width, string? color = null)
    {
        var block = Text(text, 13, color);
        block.Width = width;
        return block;
    }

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
        var first = _meter is null;
        _meter = meter;
        if (first)
        {
            _tracking.IsChecked = meter.TradeOptions.Active;
            BuildSettings();
        }
        if (!IsEffectivelyVisible) return;
        if (_items.Count == 0 && !_loading) _ = LoadItems();
        Draw(false);
    }

    private async Task LoadItems()
    {
        _loading = true;
        try
        {
            var catalog = await Task.Run(() => Catalog.LoadAsync());
            _categoryNames = catalog.Categories.ToDictionary(c => c.Id, c => c.Name);
            _items = catalog.Items.GroupBy(i => i.Unique).ToDictionary(g => g.Key, g => g.First());
            Draw(true);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Noms des objets indisponibles : " + e.Message);
            await Task.Delay(TimeSpan.FromMinutes(1));
        }
        _loading = false;
    }

    private void BuildSettings()
    {
        var options = _meter!.TradeOptions;
        var ignore = new CheckBox { Content = "Ignorer les mails avec 0 en valeur", IsChecked = options.IgnoreZero };
        var market = new TextBox { Text = $"{options.MarketTax}", Width = 100 };
        var setup = new TextBox { Text = $"{options.SetupTax}", Width = 100 };
        int[] days = [0, 7, 14, 30, 60, 90, 180, 365];
        var keep = new ComboBox { Width = 260, ItemsSource = days.Select(d => d == 0 ? "Ne jamais supprimer" : $"Supprimer après {d} jours").ToArray(), SelectedIndex = Math.Max(0, Array.IndexOf(days, options.KeepDays)) };
        void Save()
        {
            options.IgnoreZero = ignore.IsChecked == true;
            if (double.TryParse(market.Text, out var m)) options.MarketTax = m;
            if (double.TryParse(setup.Text, out var s)) options.SetupTax = s;
            options.KeepDays = days[Math.Max(0, keep.SelectedIndex)];
            _meter!.SaveTradeOptions();
        }
        ignore.IsCheckedChanged += (_, _) => Save();
        market.LostFocus += (_, _) => Save();
        setup.LostFocus += (_, _) => Save();
        keep.SelectionChanged += (_, _) => Save();
        _settings.Children.Add(Box(new StackPanel
        {
            Spacing = 10,
            Children =
            {
                Text("Paramètres", 17), ignore, Row(Cell("Taxe du marché", 220), market),
                Row(Cell("Taxe d'entrée du marché", 220), setup), keep
            }
        }));
    }

    private void Refilter()
    {
        _page = 0;
        Draw(true);
    }

    private CatalogItem? Item(Trade t) => _items.GetValueOrDefault(t.Item);

    private string Title(Trade t) =>
        t.Item.Length == 0 ? t.Note : Item(t) is { } i ? $"T{i.Tier}.{i.Level} {i.Name}" : t.Item;

    private Control Icon(string unique, double size)
    {
        if (!_items.TryGetValue(unique, out var item)) return new Panel { Width = size, Height = size };
        var icon = Icons.For(item.Index);
        icon.Width = icon.Height = size;
        return icon;
    }

    private static string Money(double v) => v.ToString("N0");

    private static double Sold(IEnumerable<Trade> list) => list.Where(t => t.IsSale).Sum(t => t.Total);
    private static double Bought(IEnumerable<Trade> list) => list.Where(t => !t.IsSale).Sum(t => t.Total);

    private bool Matches(Trade t)
    {
        var text = _search.Text?.Trim() ?? "";
        var tier = t.Item.Length > 1 && t.Item[0] == 'T' && char.IsDigit(t.Item[1]) ? t.Item[1] - '0' : 0;
        var at = t.Item.IndexOf('@');
        var level = at >= 0 && int.TryParse(t.Item[(at + 1)..], out var l) ? l : 0;
        return (text.Length == 0 || Title(t).Contains(text, StringComparison.CurrentCultureIgnoreCase) || t.Item.Contains(text, StringComparison.OrdinalIgnoreCase))
            && (_tier < 0 || tier == _tier) && (_level < 0 || level == _level) && (_place.Length == 0 || t.City.Replace(" Portal", "") == _place);
    }

    private void Draw(bool force)
    {
        if (_meter is not { } meter) return;
        var signature = $"{meter.TradeVersion}|{DateTime.Today}";
        if (!force && signature == _drawn) return;
        _drawn = signature;

        var matching = meter.Trades().Where(Matches).ToList();
        var from = _from.SelectedDate?.Date;
        var to = _to.SelectedDate?.Date;
        _filtered = matching.Where(t => (from is null || t.Time.ToLocalTime().Date >= from) && (to is null || t.Time.ToLocalTime().Date <= to)).ToList();
        // Période précédente de même durée, pour les pourcentages.
        var previous = new List<Trade>();
        if (from is { } start)
        {
            var span = (to ?? DateTime.Today) - start + TimeSpan.FromDays(1);
            previous = matching.Where(t => t.Time.ToLocalTime().Date >= start - span && t.Time.ToLocalTime().Date < start).ToList();
        }
        DrawOverview(matching, previous);
        DrawProfit();
        DrawRanking();
        DrawPlaces();
        DrawList();
    }

    private void DrawOverview(List<Trade> matching, List<Trade> previous)
    {
        // La saisie manuelle reste en place pendant qu'on tape.
        var form = _overview.Children.Count > 0 ? _overview.Children[^1] : ManualForm();
        _overview.Children.Clear();

        var cards = new WrapPanel();
        void Card(string label, double value, double old, string color)
        {
            var percent = old != 0 ? (value - old) / Math.Abs(old) * 100 : value != 0 ? 100 : 0;
            var card = Box(new StackPanel { Children =
            {
                Text(label), Text(Money(value), 24, color, true),
                Text($"{(percent > 0 ? "▲ +" : percent < 0 ? "▼ " : "— ")}{percent:0.00}%", 12, percent > 0 ? Green : percent < 0 ? Red : Gray)
            } });
            card.MinWidth = 220;
            cards.Children.Add(card);
        }
        Card("Ventes totales", Sold(_filtered), Sold(previous), Green);
        Card("Achats totaux", Bought(_filtered), Bought(previous), Red);
        Card("Volume des échanges", Sold(_filtered) + Bought(_filtered), Sold(previous) + Bought(previous), Blue);
        Card("Profit", _filtered.Sum(t => t.Net), previous.Sum(t => t.Net), Green);
        _overview.Children.Add(cards);

        var table = new StackPanel { Spacing = 8, Children = { Text("Statistiques commerciales", 17), Row(Cell("", 190), Cell("Vendu", 120), Cell("Acheté", 120), Cell("Taxe", 120), Cell("Profit net", 120)) } };
        var today = DateTime.Today;
        var week = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var month = new DateTime(today.Year, today.Month, 1);
        foreach (var (label, begin, end) in new[]
        {
            ("Aujourd'hui", today, DateTime.MaxValue), ("Cette semaine", week, DateTime.MaxValue), ("La semaine dernière", week.AddDays(-7), week),
            ("Mois", month, DateTime.MaxValue), ("Le mois dernier", month.AddMonths(-1), month), ("Année", new DateTime(today.Year, 1, 1), DateTime.MaxValue),
            ("Total", DateTime.MinValue, DateTime.MaxValue)
        })
        {
            var part = matching.Where(t => t.Time.ToLocalTime() >= begin && t.Time.ToLocalTime() < end).ToList();
            var net = part.Sum(t => t.Net);
            table.Children.Add(Row(Cell(label, 190), Cell(Money(Sold(part)), 120, Green), Cell(Money(Bought(part)), 120, Red),
                Cell(Money(part.Sum(t => t.Tax)), 120, Red), Cell(Money(net), 120, net < 0 ? Red : Green)));
        }
        _overview.Children.Add(Box(table));

        var best = new WrapPanel();
        void Best(string title, Trade? t, string color)
        {
            var card = Box(Row(Icon(t?.Item ?? "", 56), new StackPanel
            {
                Children = { Text(title, 13, color), Text(t is null ? "—" : Title(t), 15), Text(t is null ? "" : Money(t.Total), 18, color, true) }
            }), color);
            card.MinWidth = 400;
            best.Children.Add(card);
        }
        Best("Vente la plus chère", _filtered.Where(t => t.IsSale).MaxBy(t => t.Total), Green);
        Best("Achat le plus cher", _filtered.Where(t => !t.IsSale).MaxBy(t => t.Total), Red);
        _overview.Children.Add(best);
        _overview.Children.Add(form);
    }

    private Control ManualForm()
    {
        var kind = new ComboBox { Width = 220, ItemsSource = new[] { "Vente manuelle", "Achat manuel" }, SelectedIndex = 0 };
        var note = new TextBox { Width = 380, Watermark = "Description" };
        var value = new TextBox { Width = 140, Watermark = "Valeur" };
        var add = new Button { Content = "Ajouter une transaction" };
        add.Click += (_, _) =>
        {
            if (_meter is null || !double.TryParse(value.Text, out var amount) || amount <= 0) return;
            _meter.AddTrade(new Trade { Time = DateTime.UtcNow, Kind = kind.SelectedIndex == 0 ? "manual-sell" : "manual-buy", Quantity = 1, Total = amount, Note = note.Text ?? "" });
            note.Text = value.Text = "";
            Draw(true);
        };
        var path = Text("", 12, Gray);
        var export = new Button { Content = "Exporter les échanges en CSV" };
        export.Click += (_, _) =>
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), $"transactions-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
            var csv = new StringBuilder("date;type;lieu;objet;nom;quantite;total;taxe;profit;description\n");
            static string Safe(string s) => "\"" + (s.Length > 0 && "=+-@".Contains(s[0]) ? "'" : "") + s.Replace("\"", "\"\"") + "\"";
            foreach (var t in _filtered)
                csv.AppendLine(string.Create(CultureInfo.InvariantCulture,
                    $"{t.Time.ToLocalTime():yyyy-MM-dd HH:mm:ss};{t.Kind};{Safe(t.City)};{Safe(t.Item)};{Safe(Title(t))};{t.Quantity};{t.Total:0};{t.Tax:0};{t.Net:0};{Safe(t.Note)}"));
            try
            {
                File.WriteAllText(file, csv.ToString(), new UTF8Encoding(true));
                path.Text = "Fichier créé : " + file;
            }
            catch (Exception e) { path.Text = "Export impossible : " + e.Message; }
        };
        return new WrapPanel { Children =
        {
            Box(new StackPanel { Spacing = 8, Children = { Text("Ajout d'une transaction manuellement", 17), kind, Row(note, value), add } }),
            Box(new StackPanel { Spacing = 8, Children = { Text("EXPORT", 17), export, path } })
        } };
    }

    private static Control Bars(List<(string Label, double Value)> data, string color)
    {
        var max = Math.Max(1, data.Count > 0 ? data.Max(d => Math.Abs(d.Value)) : 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var (label, value) in data)
        {
            var column = new StackPanel
            {
                Width = 38, VerticalAlignment = VerticalAlignment.Bottom,
                Children =
                {
                    new Border { Height = Math.Abs(value) / max * 200, Width = 18, Background = Brush.Parse(value < 0 ? Red : color) },
                    Text(label, 10, Gray)
                }
            };
            ToolTip.SetTip(column, $"{label} : {value:N0}");
            row.Children.Add(column);
        }
        return new ScrollViewer { Content = row, Height = 235, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private void DrawProfit()
    {
        _profit.Children.Clear();
        foreach (var combo in new Control[] { _step, _dayChart, _metric })
            if (combo.Parent is Panel parent) parent.Children.Remove(combo);

        DateTime Start(DateTime t) => _step.SelectedIndex switch
        {
            0 => t.Date.AddHours(t.Hour), 2 => t.Date.AddDays(-(((int)t.DayOfWeek + 6) % 7)),
            3 => new DateTime(t.Year, t.Month, 1), 4 => new DateTime(t.Year, 1, 1), _ => t.Date
        };
        var format = _step.SelectedIndex switch { 0 => "HH'h'", 3 => "MM.yy", 4 => "yyyy", _ => "dd.MM" };
        var series = _filtered.GroupBy(t => Start(t.Time.ToLocalTime())).OrderBy(g => g.Key).TakeLast(60)
            .Select(g => (g.Key.ToString(format), g.Sum(t => t.Net))).ToList();
        _profit.Children.Add(Box(new StackPanel { Spacing = 8, Children = { Text("Profit au fil du temps", 17), _step, Bars(series, Blue) } }));

        double Value(List<Trade> list) => _metric.SelectedIndex switch
        {
            1 => list.Count > 0 ? list.Average(t => t.Net) : 0, 2 => list.Count, _ => list.Sum(t => t.Net)
        };
        Control chart;
        if (_dayChart.SelectedIndex == 1)
            chart = Bars(Enumerable.Range(0, 24).Select(h => ($"{h:00}", Value(_filtered.Where(t => t.Time.ToLocalTime().Hour == h).ToList()))).ToList(), Green);
        else
        {
            var cells = Enumerable.Range(0, 7).Select(d => Enumerable.Range(0, 24).Select(h => Value(_filtered
                .Where(t => ((int)t.Time.ToLocalTime().DayOfWeek + 6) % 7 == d && t.Time.ToLocalTime().Hour == h).ToList())).ToArray()).ToArray();
            var max = Math.Max(1, cells.SelectMany(c => c).Max(Math.Abs));
            var map = new StackPanel { Spacing = 3 };
            string[] days = ["lun.", "mar.", "mer.", "jeu.", "ven.", "sam.", "dim."];
            for (var d = 0; d < 7; d++)
            {
                var line = Row(Cell(days[d], 36));
                line.Spacing = 3;
                for (var h = 0; h < 24; h++)
                {
                    var v = cells[d][h];
                    var square = new Border { Width = 22, Height = 24, Background = Brush.Parse(v == 0 ? "#10151A" : v < 0 ? Red : Green), Opacity = v == 0 ? 1 : .35 + .65 * Math.Abs(v) / max };
                    ToolTip.SetTip(square, $"{days[d]} {h:00}h : {v:N0}");
                    line.Children.Add(square);
                }
                map.Children.Add(line);
            }
            var hours = Row(Cell("", 36));
            hours.Spacing = 3;
            for (var h = 0; h < 24; h++) hours.Children.Add(Cell($"{h:00}", 22, Gray));
            map.Children.Add(hours);
            chart = map;
        }
        _profit.Children.Add(Box(new StackPanel { Spacing = 8, Children = { Text("Profit selon l'heure de la journée", 17), Row(_dayChart, _metric), chart } }));
    }

    private void DrawRanking()
    {
        _ranking.Children.Clear();
        var wrap = new WrapPanel();
        void Top(string title, IEnumerable<(string Item, string Label, double Value)> rows, string color, string format = "N0")
        {
            var panel = new StackPanel { Width = 400, Spacing = 6, Children = { Text(title, 16) } };
            var rank = 0;
            foreach (var r in rows.Take(5))
                panel.Children.Add(Row(Text($"{++rank}."), Icon(r.Item, 40), new StackPanel { Children = { Text(r.Label), Text(r.Value.ToString(format), 13, color) } }));
            wrap.Children.Add(Box(panel));
        }
        var groups = _filtered.Where(t => t.Item.Length > 0).GroupBy(t => t.Item)
            .Select(g => (Item: g.Key, Label: Title(g.First()), Net: g.Sum(t => t.Net), Sold: g.Where(t => t.IsSale).Sum(t => t.Quantity),
                Bought: g.Where(t => !t.IsSale).Sum(t => t.Quantity), Cost: Bought(g), Revenue: Sold(g))).ToList();
        Top("Meilleur transfert en termes de profit", groups.Where(g => g.Net > 0).OrderByDescending(g => g.Net).Select(g => (g.Item, g.Label, g.Net)), Green);
        Top("Meilleur transfert par perte", groups.Where(g => g.Net < 0).OrderBy(g => g.Net).Select(g => (g.Item, g.Label, g.Net)), Red);
        Top("Objets les plus vendus en volume", groups.Where(g => g.Sold > 0).OrderByDescending(g => g.Sold).Select(g => (g.Item, g.Label, (double)g.Sold)), Blue);
        Top("Objets les plus achetés en volume", groups.Where(g => g.Bought > 0).OrderByDescending(g => g.Bought).Select(g => (g.Item, g.Label, (double)g.Bought)), Blue);
        Top("Meilleurs articles par ROI (%)", groups.Where(g => g.Cost > 0 && g.Revenue > 0)
            .Select(g => (g.Item, g.Label, Value: g.Net / g.Cost * 100)).OrderByDescending(g => g.Value), Green, "0.0");
        _ranking.Children.Add(wrap);
    }

    private void DrawPlaces()
    {
        _places.Children.Clear();
        var table = new StackPanel { Spacing = 10, Children =
        {
            Text("Activité commerciale par lieu", 17),
            Row(Cell("Emplacement", 160), Cell("Ventes (nb / valeur)", 160), Cell("Achats (nb / valeur)", 160), Cell("Profit net", 100), Cell("Marge", 80), Cell("Taxes payées", 100), Cell("Catégorie la plus vendue", 200))
        } };
        foreach (var (name, color) in Places)
        {
            var part = _filtered.Where(t => t.City.Replace(" Portal", "") == name).ToList();
            var sales = part.Where(t => t.IsSale).ToList();
            var net = part.Sum(t => t.Net);
            var sold = Sold(part);
            var category = sales.Where(t => Item(t) is not null).GroupBy(t => Item(t)!.Path[0]).MaxBy(g => g.Sum(t => t.Quantity))?.Key ?? "—";
            category = _categoryNames.GetValueOrDefault(category, category);
            table.Children.Add(Row(Cell(name, 160, color), Cell($"{sales.Count} / {Money(sold)}", 160), Cell($"{part.Count - sales.Count} / {Money(Bought(part))}", 160),
                Cell(Money(net), 100, net < 0 ? Red : Green), Cell($"{(sold > 0 ? net / sold * 100 : 0):0.0}%", 80), Cell(Money(part.Sum(t => t.Tax)), 100, Red), Cell(category, 200)));
        }
        _places.Children.Add(new ScrollViewer { Content = Box(table), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
    }

    private void DrawList()
    {
        _list.Children.Clear();
        var pages = Math.Max(1, (_filtered.Count + 49) / 50);
        _page = Math.Clamp(_page, 0, pages - 1);
        foreach (var t in _filtered.Skip(_page * 50).Take(50))
        {
            var check = new CheckBox { IsChecked = _selected.Contains(t.Id) };
            check.IsCheckedChanged += (_, _) => { if (check.IsChecked == true) _selected.Add(t.Id); else _selected.Remove(t.Id); };
            var color = t.IsSale ? Green : Red;
            static Control Value(string label, string value, string valueColor) => new StackPanel { Width = 150, Children = { Text(label, 12, Gray), Text(value, 13, valueColor) } };
            _list.Children.Add(Box(Row(check, Icon(t.Item, 44),
                new StackPanel { Width = 300, Children = { Text(Kinds.GetValueOrDefault(t.Kind, t.Kind), 13, color), Text($"{t.Quantity}x {Title(t)}") } },
                Value("Coût par objet", Money(t.Quantity > 0 ? t.Total / t.Quantity : 0), Gray),
                Value($"Taxe ({t.TaxRate:0.#}%)", Money(t.Tax), Red),
                Value(t.IsSale ? "Revenu total" : "Coût total", Money(Math.Abs(t.Net)), color),
                new StackPanel { Children = { Text($"{t.Time.ToLocalTime():dd/MM/yyyy HH:mm:ss}", 12), Text(t.City, 12, Gray) } }), color));
        }
        var before = new Button { Content = "◀", IsEnabled = _page > 0 };
        var after = new Button { Content = "▶", IsEnabled = _page < pages - 1 };
        before.Click += (_, _) => { _page--; DrawList(); };
        after.Click += (_, _) => { _page++; DrawList(); };
        _list.Children.Add(Row(before, Text($"{_page + 1} / {pages}"), after));
    }
}
