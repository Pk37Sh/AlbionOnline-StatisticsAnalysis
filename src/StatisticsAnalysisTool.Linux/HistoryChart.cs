using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

// Graphique « Historique », présenté comme celui d'origine.
internal sealed class HistoryChart : StackPanel
{
    private static readonly (string Label, string Kind, string Color)[] Series =
    [
        ("Renommée", "fame", "#D62027"), ("Argent", "silver", "#B8B8B8"), ("Re-Spécialisation", "respec", "#FFC107"),
        ("Réputation de faction", "standing", "#A2404D"), ("Points de Faction", "coin", "#81436F"),
        ("Force", "might", "#5DADE2"), ("Faveur", "favor", "#2176AE")
    ];

    private const double Left = 75, Right = 45, Top = 15, Bottom = 270;

    private readonly CheckBox[] _checks;
    private readonly Canvas _canvas = new() { Height = 330, Background = Brushes.Transparent };
    private readonly List<Control> _hover = new(); // infobulle et points du jour survolé
    private SortedDictionary<DateTime, Dictionary<string, double>> _days = new();
    private int _length = 2;
    private int _hovered = -1;
    private double _max = 1;
    private string _drawn = "";

    public HistoryChart()
    {
        Spacing = 10;
        _checks = Series.Select(s => new CheckBox
        {
            Content = s.Label, IsChecked = true, Foreground = Brush.Parse(s.Color), FontWeight = FontWeight.Bold, FontSize = 13
        }).ToArray();

        var bar = new WrapPanel();
        foreach (var check in _checks)
        {
            check.IsCheckedChanged += (_, _) => Draw();
            bar.Children.Add(new Border
            {
                Child = check, Background = Brush.Parse("#1D2329"), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 0), Margin = new Thickness(0, 0, 8, 8)
            });
        }

        _canvas.SizeChanged += (_, _) => Draw();
        _canvas.PointerMoved += (_, e) =>
        {
            var step = (_canvas.Bounds.Width - Left - Right) / (_length - 1);
            var day = Math.Clamp((int)Math.Round((e.GetPosition(_canvas).X - Left) / step), 0, _length - 1);
            if (day == _hovered) return;
            _hovered = day;
            ShowHover();
        };
        _canvas.PointerExited += (_, _) =>
        {
            _hovered = -1;
            ShowHover();
        };

        Children.Add(new TextBlock { Text = "Historique", FontSize = 18, FontWeight = FontWeight.Bold });
        Children.Add(bar);
        Children.Add(_canvas);
    }

    public void Update(SortedDictionary<DateTime, Dictionary<string, double>> days, TimeSpan period)
    {
        _days = days;
        _length = Math.Clamp((int)period.TotalDays + 1, 2, 366);
        Draw();
    }

    private DateTime Start => DateTime.Today.AddDays(1 - _length);
    private double X(int day) => Left + day * (_canvas.Bounds.Width - Left - Right) / (_length - 1);
    private double Y(double value) => Bottom - value / _max * (Bottom - Top);
    private double Value(int day, string kind) => _days.GetValueOrDefault(Start.AddDays(day))?.GetValueOrDefault(kind) ?? 0;
    private IEnumerable<(string Label, string Kind, string Color)> Shown => Series.Where((_, i) => _checks[i].IsChecked == true);

    private void Draw()
    {
        var width = _canvas.Bounds.Width;
        if (width < 200) return;
        // Redessine seulement si quelque chose change.
        var signature = $"{width:0}|{DateTime.Today:d}|{_length}|{string.Join(",", _checks.Select(c => c.IsChecked))}|"
            + string.Join(";", _days.Select(d => d.Key.ToString("d") + string.Join(",", d.Value.Select(v => $"{v.Key}={v.Value:0}"))));
        if (signature == _drawn) return;
        _drawn = signature;
        _canvas.Children.Clear();
        _hover.Clear();

        // Graduations rondes (1, 2 ou 5 fois une puissance de 10).
        var highest = Math.Max(1, Enumerable.Range(0, _length).SelectMany(i => Shown.Select(s => Value(i, s.Kind))).DefaultIfEmpty().Max());
        var power = Math.Pow(10, Math.Floor(Math.Log10(highest / 3)));
        var step = new[] { 1.0, 2, 5, 10 }.Select(f => f * power).First(s => s * 3 >= highest);
        _max = Math.Ceiling(highest / step) * step;

        for (var value = 0.0; value <= _max + step / 2; value += step)
        {
            _canvas.Children.Add(new Line
            {
                StartPoint = new Point(Left, Y(value)), EndPoint = new Point(width - Right, Y(value)),
                Stroke = Brush.Parse("#C8CDD2"), StrokeThickness = 1, Opacity = 0.6
            });
            Label($"{value:0.##}", 5, Y(value) - 10, 0);
        }

        for (var i = 0; i < 4; i++)
        {
            var day = (_length - 1) * i / 3;
            Label(Start.AddDays(day).ToString("dd/MM/yyyy"), X(day) - 40, Bottom + 24, 15);
        }

        foreach (var (_, kind, color) in Shown)
        {
            var points = Enumerable.Range(0, _length).Select(i => new Point(X(i), Y(Value(i, kind)))).ToList();
            _canvas.Children.Add(new Polyline { Points = points, Stroke = Brush.Parse(color), StrokeThickness = 2 });
            foreach (var point in points) Dot(point, color, 7);
        }

        ShowHover();
    }

    private void Label(string text, double x, double y, double angle)
    {
        var label = new TextBlock { Text = text, FontSize = 13, Foreground = Brush.Parse("#A2AFBA") };
        if (angle != 0) label.RenderTransform = new RotateTransform(angle);
        Canvas.SetLeft(label, x);
        Canvas.SetTop(label, y);
        _canvas.Children.Add(label);
    }

    private Ellipse Dot(Point point, string color, double size)
    {
        var dot = new Ellipse { Width = size, Height = size, Fill = Brush.Parse(color), IsHitTestVisible = false };
        Canvas.SetLeft(dot, point.X - size / 2);
        Canvas.SetTop(dot, point.Y - size / 2);
        _canvas.Children.Add(dot);
        return dot;
    }

    // Infobulle claire : date, puis une ligne par courbe.
    private void ShowHover()
    {
        foreach (var control in _hover) _canvas.Children.Remove(control);
        _hover.Clear();
        if (_hovered < 0 || _hovered >= _length || _canvas.Bounds.Width < 200) return;

        var ink = Brush.Parse("#20262C");
        var rows = new StackPanel { Spacing = 4 };
        rows.Children.Add(new TextBlock
        {
            Text = Start.AddDays(_hovered).ToString("dd/MM/yyyy"), Foreground = ink, FontSize = 14,
            FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center
        });

        var highest = 0.0;
        foreach (var (label, kind, color) in Shown)
        {
            var value = Value(_hovered, kind);
            highest = Math.Max(highest, value);
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Width = 250 };
            var number = new TextBlock { Text = $"{value:N0}", Foreground = ink, FontSize = 13 };
            var name = new TextBlock { Text = label, Foreground = ink, FontSize = 13 };
            row.Children.Add(new Ellipse { Width = 11, Height = 11, Fill = Brush.Parse(color), Margin = new Thickness(0, 0, 8, 0) });
            Grid.SetColumn(name, 1);
            Grid.SetColumn(number, 2);
            row.Children.Add(name);
            row.Children.Add(number);
            rows.Children.Add(row);
            _hover.Add(Dot(new Point(X(_hovered), Y(value)), color, 12));
        }

        var tip = new Border
        {
            Child = rows, Background = Brush.Parse("#DDDDDD"), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10), IsHitTestVisible = false
        };
        _canvas.Children.Add(tip);
        _hover.Add(tip);
        // À gauche du point si possible, sinon à droite.
        var x = X(_hovered) - 285;
        Canvas.SetLeft(tip, x >= 0 ? x : X(_hovered) + 15);
        Canvas.SetTop(tip, Math.Clamp(Y(highest) - 40, 0, 100));
    }
}
