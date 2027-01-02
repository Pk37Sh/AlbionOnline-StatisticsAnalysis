using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

// Onglet « Récolte ».
internal sealed class GatherPanel : StackPanel
{
    private static readonly (string Label, string Key, string Color)[] Types =
    [
        ("Bois", "_WOOD", "#F37329"), ("Fibre", "_FIBER", "#F9C74F"), ("Minerai", "_ORE", "#F94144"),
        ("Peau", "_HIDE", "#43AA8B"), ("Pierre", "_ROCK", "#8A5A96"), ("Canne à pêche", "FISH", "#277DA1")
    ];
    private static readonly string[] Palette = ["#F37329", "#F9C74F", "#277DA1", "#F94144", "#43AA8B", "#8A5A96", "#90BE6D", "#4D908E"];
    private const string Blue = "#5EC8F2", Green = "#3AD66B", Gray = "#A2AFBA";

    private DamageMeter? _meter;
    private Dictionary<int, CatalogItem> _items = new();
    private bool _loading;
    private string _drawn = "";
    private readonly ToggleSwitch _tracking = new() { OnContent = "Le Traqueur est actif", OffContent = "Le Traqueur est inactif", IsChecked = true };
    private readonly ComboBox _period = new() { Width = 180, ItemsSource = new[] { "Aujourd'hui", "7 Jours", "30 Jours", "365 Jours", "Tout" }, SelectedIndex = 1 };
    private readonly ComboBox _session = new() { Width = 320 };
    private readonly ComboBox _metric = new() { ItemsSource = new[] { "Nombre de ressources récoltées", "Valeur", "Nombre de récoltes" }, SelectedIndex = 0 };
    private readonly CheckBox[] _series = Types.Select(t => new CheckBox { Content = t.Label, IsChecked = true, Foreground = Brush.Parse(t.Color), Margin = new Thickness(0, 0, 10, 0) }).ToArray();
    private readonly StackPanel[] _tabs = Enumerable.Range(0, 7).Select(_ => new StackPanel { Spacing = 8 }).ToArray();
    private List<Guid> _sessions = new();
    private bool _filling;

    public GatherPanel()
    {
        Spacing = 8;
        _tracking.IsCheckedChanged += (_, _) => { if (_meter is not null) _meter.TrackGathering = _tracking.IsChecked == true; };
        _period.SelectionChanged += (_, _) => Draw(true);
        _session.SelectionChanged += (_, _) => { if (!_filling) Draw(true); };
        _metric.SelectionChanged += (_, _) => Draw(true);
        foreach (var box in _series) box.IsCheckedChanged += (_, _) => Draw(true);
        var reset = new Button { Content = "⟳ Réinitialiser la session" };
        reset.Click += (_, _) => { _meter?.NewGatherSession(); Draw(true); };
        static Control Field(string label, Control control) => new StackPanel
        {
            Spacing = 4, Margin = new Thickness(0, 0, 24, 4), Children = { Text(label), control }
        };
        Children.Add(Box(new WrapPanel { Children = { Field("Récolte", _tracking), Field("Période", _period), Field("Session", _session), Field("Réinitialiser la session", reset) } }));
        Children.Add(new TabControl
        {
            ItemsSource = Types.Select(t => t.Label).Prepend("Général").Select((label, i) => new TabItem { Header = label, Content = _tabs[i] }).ToArray()
        });
    }

    private static TextBlock Text(string text, double size = 13, string? color = null, bool bold = false)
    {
        var block = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal };
        if (color is not null) block.Foreground = Brush.Parse(color);
        return block;
    }

    private static TextBlock Cell(string text, double width, string? color = null)
    {
        var block = Text(text, 13, color);
        block.Width = width;
        block.TextTrimming = TextTrimming.CharacterEllipsis;
        return block;
    }

    private static Border Box(Control child) => new()
    {
        Child = child, Background = Brush.Parse("#181E24"), BorderBrush = Brush.Parse("#323B44"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6), Padding = new Thickness(10), Margin = new Thickness(0, 0, 6, 6)
    };

    private static Image Asset(string name, double size) => new() { Width = size, Height = size, Source = MeterWindow.Asset(name), VerticalAlignment = VerticalAlignment.Center };

    // Valeur précédée de son logo.
    private static Control With(string icon, string value, double width, string? color = Blue)
    {
        var row = Row(Asset(icon, 16), Text(value, 13, color));
        row.Spacing = 4;
        row.Width = width;
        return row;
    }

    private static Border Square(string color) => new() { Width = 14, Height = 14, Background = Brush.Parse(color), CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center };

    private static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.AddRange(controls);
        return row;
    }

    public void Update(DamageMeter meter)
    {
        _meter = meter;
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
            _items = catalog.Items.GroupBy(i => i.Index).ToDictionary(g => g.Key, g => g.First());
            Draw(true);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Noms des objets indisponibles : " + e.Message);
            await Task.Delay(TimeSpan.FromMinutes(1));
        }
        _loading = false;
    }

    private string Title(int item) => _items.TryGetValue(item, out var i) ? i.Name : $"Objet {item}";
    private string Tier(int item) => _items.TryGetValue(item, out var i) ? $"T{i.Tier}.{i.Level}" : "";

    private int TypeOf(int item)
    {
        var unique = _items.GetValueOrDefault(item)?.Unique ?? "";
        return Array.FindIndex(Types, t => unique.Contains(t.Key));
    }

    private Control Icon(int item, double size)
    {
        var icon = Icons.For(item);
        icon.Width = icon.Height = size;
        return icon;
    }

    private double Value(Harvest h) => Prices.Value([h.Item], _meter!.Server) * h.Total;
    private double Value(IEnumerable<Harvest> list) => list.Sum(Value);

    // Comme l'original : de la première à la dernière récolte, une heure au minimum.
    private static double Hours(List<Harvest> list) =>
        list.Count == 0 ? 1 : Math.Max(1, (list.Max(h => h.Time) - list.Min(h => h.Time)).TotalHours);

    private void FillSessions(List<Harvest> all)
    {
        var sessions = all.GroupBy(h => h.Session).OrderByDescending(g => g.Max(h => h.Time)).Take(50).ToList();
        var ids = sessions.Select(g => g.Key).ToList();
        if (ids.SequenceEqual(_sessions) && _session.ItemCount > 0) return;
        var selected = _session.SelectedIndex > 0 && _session.SelectedIndex <= _sessions.Count ? _sessions[_session.SelectedIndex - 1] : Guid.Empty;
        _sessions = ids;
        _filling = true;
        _session.ItemsSource = sessions.Select(g => $"{g.Min(h => h.Time).ToLocalTime():dd/MM HH:mm} - {g.Max(h => h.Time).ToLocalTime():HH:mm}").Prepend("Toutes les Sessions").ToArray();
        _session.SelectedIndex = ids.IndexOf(selected) + 1;
        _filling = false;
    }

    private void Draw(bool force)
    {
        if (_meter is not { } meter) return;
        var all = meter.Harvests();
        var signature = $"{all.Count}|{Prices.Version}|{DateTime.Today}";
        if (!force && signature == _drawn) return;
        _drawn = signature;
        FillSessions(all);

        int[] days = [0, 6, 29, 364, 100000];
        var from = DateTime.Today.AddDays(-Math.Min(days[Math.Max(0, _period.SelectedIndex)], 36500));
        var list = all.Where(h => h.Time.ToLocalTime() >= from).ToList();
        if (_session.SelectedIndex > 0 && _session.SelectedIndex <= _sessions.Count)
            list = list.Where(h => h.Session == _sessions[_session.SelectedIndex - 1]).ToList();

        DrawGeneral(list);
        for (var type = 0; type < Types.Length; type++) DrawType(_tabs[type + 1], type, list);
    }

    private void DrawType(StackPanel panel, int type, List<Harvest> list)
    {
        panel.Children.Clear();
        var part = list.Where(h => TypeOf(h.Item) == type).ToList();
        var value = Value(part);
        panel.Children.Add(Row(
            new StackPanel { Width = 220, Children = { Text("Valeur de la ressource", 16, Blue), Row(Asset("silver", 20), Text($"{value:N0}", 20, Blue, true)) } },
            new StackPanel { Children = { Text("Par heure", 16, Blue), Row(Asset("silver", 20), Text($"{(part.Count > 0 ? value / Hours(part) : 0):N0}/h", 20, Blue, true)) } }));
        var table = new StackPanel { Spacing = 8 };
        table.Children.Add(Row(Cell("", 40), Cell("Ressource", 300), Cell("Total", 90), Cell("Base", 90), Cell("Bonus", 90), Cell("Premium", 90), Cell("Récoltes", 90), Cell("Valeur", 110)));
        foreach (var g in part.GroupBy(h => h.Item).OrderByDescending(g => g.Sum(h => h.Total)))
            table.Children.Add(Row(Icon(g.Key, 40), Cell($"{Tier(g.Key)} {Title(g.Key)}", 300, Blue),
                With("pickaxe_box", $"{g.Sum(h => h.Total):N0}", 90), With("pickaxe", $"{g.Sum(h => h.Standard):N0}", 90),
                With("pickaxe_bonus", $"{g.Sum(h => h.Bonus):N0}", 90), With("pickaxe_premium", $"{g.Sum(h => h.Premium):N0}", 90),
                With("pickaxe_repeat", $"{g.Count():N0}", 90), With("silver", $"{Value(g):N0}", 110)));
        panel.Children.Add(Box(table));
    }

    private void DrawGeneral(List<Harvest> list)
    {
        var panel = _tabs[0];
        // Les contrôles réutilisés quittent leur ancien parent avant d'être replacés.
        foreach (var control in _series.Append<Control>(_metric))
            if (control.Parent is Panel parent) parent.Children.Remove(control);
        panel.Children.Clear();

        var total = Value(list);
        var quantity = list.Sum(h => h.Total);
        var unique = list.Select(h => h.Item).Distinct().Count();
        var byItem = list.GroupBy(h => h.Item).ToList();
        var byMap = list.Where(h => h.Map.Length > 0).GroupBy(h => h.Map).OrderByDescending(Value).ToList();
        var bestValue = byItem.MaxBy(Value);
        var most = byItem.MaxBy(g => g.Sum(h => h.Total));
        var map = byMap.FirstOrDefault();

        var cards = new WrapPanel();
        void Card(Control icon, string label, string value, string detail)
        {
            var card = Box(Row(icon, new StackPanel { Children = { Text(label), Text(value, 20, null, true), Text(detail, 12, Green) } }));
            card.MinWidth = 220;
            cards.Children.Add(card);
        }
        Card(Asset("silver", 36), "Valeur de la ressource", $"{total:N0}", $"Par heure: {(list.Count > 0 ? total / Hours(list) : 0):N0}/h");
        Card(Asset("pickaxe_box", 36), "Ressources totales", $"{quantity:N0}", $"{unique} Types de ressources uniques");
        Card(Asset("pickaxe_repeat", 36), "Total des récoltes", $"{list.Count:N0}", "Total des récoltes");
        Card(bestValue is null ? Asset("pickaxe", 36) : Icon(bestValue.Key, 44), "Meilleure ressource", bestValue is null ? "—" : Title(bestValue.Key), bestValue is null ? "" : $"Valeur : {Value(bestValue):N0}");
        Card(Asset("map_blue_icon", 36), "Meilleure carte", map?.Key ?? "—", map is null ? "" : $"Valeur : {Value(map):N0}");
        panel.Children.Add(cards);

        var details = new WrapPanel();
        static Control Line(string icon, string label, string value) => Row(Asset(icon, 16), Cell(label, 250), Cell(value, 150, Blue));
        details.Children.Add(Box(new StackPanel { Spacing = 8, Children =
        {
            Text("Aperçu", 15, null, true), Line("pickaxe_box", "Ressources totales récoltées", $"{quantity:N0}"), Line("pickaxe_repeat", "Total des récoltes", $"{list.Count:N0}"),
            Line("pickaxe", "Types de ressources uniques", $"{unique}"), Line("silver", "Valeur moyenne des ressources", $"{(quantity > 0 ? total / quantity : 0):N0}"),
            Line("silver", "Meilleure récolte individuelle", $"{(list.Count > 0 ? list.Max(Value) : 0):N0}")
        } }));
        var mostPanel = new StackPanel { Spacing = 8, Children = { Text("Ressource la plus récoltée", 15, null, true) } };
        if (most is not null)
        {
            mostPanel.Children.Add(Row(Icon(most.Key, 56), new StackPanel { Children = { Text(Tier(most.Key)), Text(Title(most.Key), 13, Blue) } }));
            mostPanel.Children.Add(Line("pickaxe_repeat", "Temps total de récolte", $"{most.Count():N0}"));
            mostPanel.Children.Add(Line("pickaxe_box", "Quantité totale", $"{most.Sum(h => h.Total):N0}"));
            mostPanel.Children.Add(Line("silver", "Valeur totale", $"{Value(most):N0}"));
            mostPanel.Children.Add(Line("silver", "Valeur moyenne par récolte", $"{Value(most) / most.Count():N0}"));
        }
        details.Children.Add(Box(mostPanel));
        var mapPanel = new StackPanel { Spacing = 8, Children = { Text("Meilleure carte de récolte", 15, null, true) } };
        if (map is not null)
        {
            mapPanel.Children.Add(Row(Asset("map_blue_icon", 40), Text(map.Key, 15)));
            mapPanel.Children.Add(Line("pickaxe_repeat", "Temps total de récolte", $"{map.Count():N0}"));
            mapPanel.Children.Add(Line("silver", "Valeur totale", $"{Value(map):N0}"));
            mapPanel.Children.Add(Line("pickaxe", "Types de ressources uniques", $"{map.Select(h => h.Item).Distinct().Count()}"));
            mapPanel.Children.Add(Line("pickaxe", "Ressource la plus récoltée", Title(map.GroupBy(h => h.Item).MaxBy(g => g.Sum(h => h.Total))!.Key)));
        }
        details.Children.Add(Box(mapPanel));
        panel.Children.Add(details);

        // Graphiques
        var charts = new WrapPanel();
        var byType = Types.Select((t, i) => (t.Label, Value: Value(list.Where(h => TypeOf(h.Item) == i)), t.Color))
            .Where(s => s.Value > 0).OrderByDescending(s => s.Value).ToList();
        charts.Children.Add(Donut("Valeur des ressources par type", byType));

        var dayList = list.Select(h => h.Time.ToLocalTime().Date).Distinct().OrderBy(d => d).ToList();
        if (dayList.Count > 0)
        {
            var first = dayList[0].AddDays(-1);
            dayList = Enumerable.Range(0, Math.Min(400, (int)(DateTime.Today - first).TotalDays + 1)).Select(i => DateTime.Today.AddDays(-i)).Reverse().ToList();
        }
        var lines = new List<(IBrush, List<(DateTime, double)>)>();
        for (var i = 0; i < Types.Length; i++)
        {
            if (_series[i].IsChecked != true) continue;
            var ofType = list.Where(h => TypeOf(h.Item) == i).ToLookup(h => h.Time.ToLocalTime().Date);
            if (ofType.Count == 0) continue;
            lines.Add((Brush.Parse(Types[i].Color), dayList.Select(d => (d, _metric.SelectedIndex switch
            {
                1 => Value(ofType[d]), 2 => ofType[d].Count(), _ => (double)ofType[d].Sum(h => h.Total)
            })).ToList()));
        }
        var legend = new WrapPanel();
        legend.Children.AddRange(_series);
        var chart = new PriceChart { Height = 240, Width = 520 };
        chart.Show(lines);
        var area = new Border { Background = Brushes.Transparent, Child = chart };
        area.PointerMoved += (_, e) =>
        {
            if (dayList.Count < 2 || lines.Count == 0 || chart.Bounds.Width <= 70) return;
            var ratio = (e.GetPosition(chart).X - 60) / (chart.Bounds.Width - 70);
            var index = (int)Math.Round(Math.Clamp(ratio, 0, 1) * (dayList.Count - 1));
            var day = dayList[index];
            var tip = $"{day:dd/MM/yyyy}";
            for (var i = 0; i < Types.Length; i++)
            {
                var found = list.Where(h => TypeOf(h.Item) == i && h.Time.ToLocalTime().Date == day).ToList();
                double shown = _metric.SelectedIndex switch { 1 => Value(found), 2 => found.Count, _ => found.Sum(h => h.Total) };
                if (_series[i].IsChecked == true) tip += $"\n{Types[i].Label} : {shown:N0}";
            }
            ToolTip.SetTip(area, tip);
            ToolTip.SetIsOpen(area, true);
        };
        area.PointerExited += (_, _) => ToolTip.SetIsOpen(area, false);
        charts.Children.Add(Box(new StackPanel { Width = 520, Spacing = 8, Children = { Text("Évolution de l'activité de récolte au fil du temps", 15, null, true), _metric, legend, area } }));
        charts.Children.Add(Donut("Activité de récolte par lieu",
            byMap.Take(8).Select((g, i) => (g.Key, Value(g), Palette[i])).ToList()));
        panel.Children.Add(charts);

        // Tableaux
        var tables = new WrapPanel();
        var types = new StackPanel { Spacing = 8, Children = { Text("Types de ressources récoltées", 15, null, true), Row(Cell("Type", 110), Cell("Montant", 80), Cell("Valeur", 90), Cell("% du total", 70)) } };
        foreach (var s in byType)
        {
            var amount = list.Where(h => TypeOf(h.Item) >= 0 && Types[TypeOf(h.Item)].Label == s.Label).Sum(h => h.Total);
            types.Children.Add(Row(Square(s.Color), Cell(s.Label, 88, s.Color), Cell($"{amount:N0}", 80, Blue), With("silver", $"{s.Value:N0}", 90), Cell($"{(total > 0 ? s.Value / total * 100 : 0):0.0}%", 70, Blue)));
        }
        tables.Children.Add(Box(types));

        var top = new StackPanel { Spacing = 8, Children = { Text("Ressources les plus récoltées", 15, null, true) } };
        var rank = 0;
        foreach (var g in byItem.OrderByDescending(g => g.Sum(h => h.Total)).Take(5))
            top.Children.Add(Row(Cell($"{++rank}", 16), Icon(g.Key, 34),
                new StackPanel { Width = 200, Children = { Cell(Title(g.Key), 200), Text(g.GroupBy(h => h.Map).MaxBy(m => m.Sum(h => h.Total))!.Key, 11, Gray) } },
                Square(TypeOf(g.Key) >= 0 ? Types[TypeOf(g.Key)].Color : Gray), With("pickaxe_box", $"{g.Sum(h => h.Total):N0}", 60), With("silver", $"{Value(g):N0}", 80)));
        tables.Children.Add(Box(top));

        var recent = new StackPanel { Spacing = 8, Children = { Text("Récoltes récentes", 15, null, true), Row(Cell("", 14), Cell("", 34), Cell("Tiers", 50), Cell("Montant", 70), Cell("Valeur", 80), Cell("Carte", 150), Cell("Temps", 130)) } };
        foreach (var h in list.OrderByDescending(h => h.Time).Take(10))
            recent.Children.Add(Row(Square(TypeOf(h.Item) >= 0 ? Types[TypeOf(h.Item)].Color : Gray), Icon(h.Item, 34), Cell(Tier(h.Item), 50), With("pickaxe_box", $"{h.Total:N0}", 70), With("silver", $"{Value(h):N0}", 80),
                Cell(h.Map, 150), Cell($"{h.Time.ToLocalTime():dd/MM/yyyy HH:mm}", 130)));
        tables.Children.Add(Box(recent));
        panel.Children.Add(tables);
    }

    private static Control Donut(string title, List<(string Label, double Value, string Color)> slices)
    {
        var legend = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        foreach (var s in slices)
        {
            var line = Row(Square(s.Color), Text(s.Label, 13, s.Color));
            ToolTip.SetTip(line, $"{s.Value:N0}");
            legend.Children.Add(line);
        }
        var chart = new DonutChart(slices.Select(s => (s.Label, (IBrush)Brush.Parse(s.Color), s.Value)).ToList()) { Width = 200, Height = 200 };
        return Box(new StackPanel { Width = 360, Spacing = 8, Children = { Text(title, 15, null, true), Row(chart, legend) } });
    }
}

// Anneau de répartition : la part survolée ressort et affiche sa valeur.
internal sealed class DonutChart(List<(string Label, IBrush Brush, double Value)> slices) : Control
{
    private int _hover = -1;

    private Point Center => new(Bounds.Width / 2, Bounds.Height / 2);
    private double Outer => Math.Min(Bounds.Width, Bounds.Height) / 2 - 8;

    protected override void OnPointerMoved(Avalonia.Input.PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var total = slices.Sum(s => s.Value);
        var offset = e.GetPosition(this) - Center;
        var turn = Math.Atan2(offset.X, -offset.Y) / Math.Tau;
        if (turn < 0) turn += 1;
        var found = -1;
        var end = 0.0;
        for (var i = 0; i < slices.Count && found < 0 && total > 0; i++)
        {
            end += slices[i].Value / total;
            if (turn <= end) found = i;
        }
        if (found >= 0) ToolTip.SetTip(this, $"{slices[found].Label} : {slices[found].Value:N0}");
        ToolTip.SetIsOpen(this, found >= 0);
        if (found == _hover) return;
        _hover = found;
        InvalidateVisual();
    }

    protected override void OnPointerExited(Avalonia.Input.PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ToolTip.SetIsOpen(this, false);
        _hover = -1;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var total = slices.Sum(s => s.Value);
        if (total <= 0) return;
        var start = 0.0;
        for (var n = 0; n < slices.Count; n++)
        {
            var end = start + slices[n].Value / total;
            var shift = n == _hover ? new Vector(Math.Sin((start + end) * Math.PI), -Math.Cos((start + end) * Math.PI)) * 8 : default;
            var center = Center + shift;
            Point At(double turn, double radius) => center + new Vector(Math.Sin(turn * Math.Tau), -Math.Cos(turn * Math.Tau)) * radius;
            var steps = Math.Max(2, (int)((end - start) * 360));
            var shape = new StreamGeometry();
            using (var path = shape.Open())
            {
                path.BeginFigure(At(start, Outer), true);
                for (var i = 1; i <= steps; i++) path.LineTo(At(start + (end - start) * i / steps, Outer));
                for (var i = steps; i >= 0; i--) path.LineTo(At(start + (end - start) * i / steps, Outer * .58));
                path.EndFigure(true);
            }
            context.DrawGeometry(slices[n].Brush, null, shape);
            start = end;
        }
    }
}
