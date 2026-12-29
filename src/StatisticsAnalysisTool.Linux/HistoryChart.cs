using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

// Graphique « Historique » : une courbe par type de gain, un point par jour.
internal sealed class HistoryChart : StackPanel
{
    private static readonly (string Label, string Kind, string Color)[] Series =
    [
        ("Renommée", "fame", "#E5484D"), ("Argent", "silver", "#C8CDD2"), ("Re-Spécialisation", "respec", "#F5B301"),
        ("Réputation de faction", "standing", "#A8434F"), ("Points de Faction", "coin", "#8E5A8C"),
        ("Force", "might", "#63B3ED"), ("Faveur", "favor", "#2B7BB9")
    ];

    private readonly CheckBox[] _checks;
    private readonly Canvas _canvas = new() { Height = 260 };
    private SortedDictionary<DateTime, Dictionary<string, double>> _days = new();
    private int _length = 2;
    private string _drawn = "";

    public HistoryChart()
    {
        Spacing = 8;
        _checks = Series.Select(s => new CheckBox { Content = s.Label, IsChecked = true, Foreground = Brush.Parse(s.Color), Margin = new Thickness(0, 0, 12, 0) }).ToArray();
        var bar = new WrapPanel();
        foreach (var check in _checks)
        {
            check.IsCheckedChanged += (_, _) => Draw();
            bar.Children.Add(check);
        }
        _canvas.SizeChanged += (_, _) => Draw();
        Children.Add(new TextBlock { Text = "Historique", FontSize = 16, FontWeight = FontWeight.Bold });
        Children.Add(bar);
        Children.Add(_canvas);
    }

    public void Update(SortedDictionary<DateTime, Dictionary<string, double>> days, TimeSpan period)
    {
        _days = days;
        _length = Math.Clamp((int)period.TotalDays + 1, 2, 366);
        Draw();
    }

    private void Draw()
    {
        var width = _canvas.Bounds.Width;
        if (width < 100) return;
        var today = DateTime.Today;
        // Redessine seulement si quelque chose change, pour garder les infobulles.
        var signature = $"{width:0}|{today:d}|{_length}|{string.Join(",", _checks.Select(c => c.IsChecked))}|"
            + string.Join(";", _days.Select(d => d.Key.ToString("d") + string.Join(",", d.Value.Select(v => $"{v.Key}={v.Value:0}"))));
        if (signature == _drawn) return;
        _drawn = signature;
        _canvas.Children.Clear();

        const double left = 70, bottom = 230, top = 10;
        var shown = Series.Where((_, i) => _checks[i].IsChecked == true).ToArray();
        var max = Math.Max(1, _days.Values.SelectMany(d => shown.Select(s => d.GetValueOrDefault(s.Kind))).DefaultIfEmpty().Max());
        var start = today.AddDays(1 - _length);
        double X(int day) => left + day * (width - left - 10) / (_length - 1);
        double Y(double value) => bottom - value / max * (bottom - top);

        void Text(string text, double x, double y)
        {
            var label = new TextBlock { Text = text, FontSize = 11, Foreground = Brush.Parse("#A2AFBA") };
            Canvas.SetLeft(label, x);
            Canvas.SetTop(label, y);
            _canvas.Children.Add(label);
        }

        foreach (var part in new[] { 0, 0.5, 1 })
        {
            _canvas.Children.Add(new Line { StartPoint = new Point(left, Y(max * part)), EndPoint = new Point(width - 10, Y(max * part)), Stroke = Brush.Parse("#323B44") });
            Text($"{max * part:N0}", 0, Y(max * part) - 8);
        }
        for (var i = 0; i < 4; i++)
        {
            var day = (_length - 1) * i / 3;
            Text(start.AddDays(day).ToString("dd/MM/yyyy"), Math.Min(X(day), width - 70), bottom + 8);
        }

        foreach (var (_, kind, color) in shown)
        {
            var points = Enumerable.Range(0, _length)
                .Select(i => new Point(X(i), Y(_days.GetValueOrDefault(start.AddDays(i))?.GetValueOrDefault(kind) ?? 0)))
                .ToList();
            _canvas.Children.Add(new Polyline { Points = points, Stroke = Brush.Parse(color), StrokeThickness = 1.5 });
        }

        foreach (var (date, values) in _days.Where(d => d.Key >= start))
        {
            var tip = date.ToString("dd/MM/yyyy") + "\n" + string.Join("\n", shown.Select(s => $"{s.Label} : {values.GetValueOrDefault(s.Kind):N0}"));
            foreach (var (_, kind, color) in shown)
            {
                var dot = new Ellipse { Width = 8, Height = 8, Fill = Brush.Parse(color) };
                Canvas.SetLeft(dot, X((date - start).Days) - 4);
                Canvas.SetTop(dot, Y(values.GetValueOrDefault(kind)) - 4);
                ToolTip.SetTip(dot, tip);
                _canvas.Children.Add(dot);
            }
        }
    }
}
