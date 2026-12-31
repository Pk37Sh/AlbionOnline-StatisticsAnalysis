using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

// Onglet « Donjons ».
internal sealed class DungeonPanel : StackPanel
{
    private static readonly (string Label, string? Mode)[] Modes =
    [
        ("Aperçu", null), ("Donjon Solo", Contents.Solo), ("Donjon Groupe", Contents.Group), ("Donjons statiques", "Donjons statiques"),
        ("Donjon Avalonien", Contents.Avalon), ("Corrompu", "Donjon corrompu"), ("Hellgate", "Hellgate"), ("HCE (Expédition)", "Expédition"),
        ("Mists", "Mists"), ("Knightfall Abbey", "Knightfall Abbey"), ("Profondeurs Abyssales", "Profondeurs Abyssales"), ("Ancient Lands", "Ancient Lands")
    ];
    private static readonly (string Label, double Hours)[] Periods =
    [
        ("30 Minutes", .5), ("1 Heure", 1), ("3 Heures", 3), ("12 Heures", 12), ("24 Heures", 24),
        ("3 Jours", 72), ("7 Jours", 168), ("30 Jours", 720), ("365 Jours", 8760)
    ];

    private DamageMeter? _meter;
    private string? _mode;
    private int _tier = -1, _level = -1;
    private string _drawn = "";
    private readonly HashSet<Guid> _selected = new();
    private readonly ComboBox _period = new() { ItemsSource = Periods.Select(p => p.Label).ToArray(), SelectedIndex = 8, Width = 230 };
    private readonly CheckBox _tracking = new() { Content = "Le Traqueur est actif", IsChecked = true };
    private readonly StackPanel _body = new() { Spacing = 8 };

    public DungeonPanel()
    {
        Spacing = 8;
        _period.SelectionChanged += (_, _) => Draw(true);
        _tracking.IsCheckedChanged += (_, _) => { if (_meter is not null) _meter.TrackDungeons = _tracking.IsChecked == true; };
        static Control Field(string label, Control control) => new StackPanel
        {
            Spacing = 4, Margin = new Thickness(0, 0, 24, 6), Children = { Text(label), control }
        };
        Children.Add(Box(new WrapPanel
        {
            Children =
            {
                Field("Donjon", _tracking), Field("Période", _period),
                Field("Tiers", Choices(Enumerable.Range(1, 8).Select(i => ($"T{i}", i)).Prepend(("Tout", -1)), v => _tier = v, -1)),
                Field("Enchantement", Choices(Enumerable.Range(0, 5).Select(i => ($"{i}", i)).Prepend(("Tout", -1)), v => _level = v, -1))
            }
        }));
        Children.Add(Choices(Modes.Select((m, i) => (m.Label, i)), i => _mode = Modes[i].Mode, 0));
        Children.Add(_body);
    }

    // Rangée de boutons dont un seul est actif.
    private Control Choices(IEnumerable<(string Label, int Value)> choices, Action<int> set, int start)
    {
        var panel = new WrapPanel();
        var buttons = new List<ToggleButton>();
        foreach (var (label, value) in choices)
        {
            var button = new ToggleButton { Content = label, IsChecked = value == start, Margin = new Thickness(0, 0, 4, 4), MinWidth = 56, HorizontalContentAlignment = HorizontalAlignment.Center };
            button.Click += (_, _) =>
            {
                foreach (var other in buttons) other.IsChecked = other == button;
                set(value);
                Draw(true);
            };
            buttons.Add(button);
            panel.Children.Add(button);
        }
        return panel;
    }

    public void Update(DamageMeter meter)
    {
        _meter = meter;
        if (IsEffectivelyVisible) Draw(false);
    }

    private static TextBlock Text(string text, double size = 13, bool bold = false, string? color = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
        if (color is not null) block.Foreground = Brush.Parse(color);
        return block;
    }

    private static Border Box(Control child, string border = "#323B44") => new()
    {
        Child = child, Background = Brush.Parse("#181E24"), BorderBrush = Brush.Parse(border), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6), Padding = new Thickness(12), Margin = new Thickness(0, 0, 6, 6)
    };

    private static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.AddRange(controls);
        return row;
    }

    private static Image Icon(string name, double size) => new() { Width = size, Height = size, Source = MeterWindow.Asset(name), VerticalAlignment = VerticalAlignment.Top };

    private static string Short(double v) =>
        Math.Abs(v) >= 1e6 ? $"{v / 1e6:0.00}M" : Math.Abs(v) >= 1e3 ? $"{v / 1e3:0.00}K" : $"{v:0}";

    private static string Duration(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"hh\:mm\:ss");

    private static string TierName(Run r) => r.Tier == 0 ? "T?" : r.Level > 0 ? $"T{r.Tier}.{r.Level}" : $"T{r.Tier}";

    private void Draw(bool force)
    {
        if (_meter is not { } meter) return;
        var span = TimeSpan.FromHours(Periods[Math.Max(0, _period.SelectedIndex)].Hours);
        var now = DateTime.UtcNow;
        var all = meter.Runs().Where(r => (_mode is null || r.Mode == _mode)
            && (_tier < 0 || r.Tier == _tier) && (_level < 0 || r.Level == _level)).ToList();
        var runs = all.Where(r => r.Start >= now - span).ToList();
        var before = all.Where(r => r.Start < now - span && r.Start >= now - span - span).ToList();

        var signature = $"{Prices.Version}|" + string.Join(";", runs.Select(r =>
            $"{r.Id}{r.Mode}{r.Tier}{r.Fame}{r.Silver}{r.Respec}{r.Items.Values.Sum()}{r.KilledBy}{r.End}"));
        if (!force && signature == _drawn) return;
        _drawn = signature;
        _body.Children.Clear();

        var values = runs.ToDictionary(r => r.Id, meter.RunValue);
        var hours = runs.Sum(r => r.Seconds) / 3600;
        string PerHour(double v) => $"({Short(hours > 0 ? v / hours : 0)} /h)";

        // Cartes de totaux, comparées à la période précédente.
        var cards = new WrapPanel();
        void Card(string label, string icon, double total, double old, string shown, string rate = "", bool bad = false)
        {
            var delta = total - old;
            var percent = old != 0 ? delta / old * 100 : delta > 0 ? 100 : 0;
            var color = delta == 0 ? "#A2AFBA" : delta > 0 != bad ? "#3AD66B" : "#E5484D";
            var mark = delta > 0 ? "▲ " : delta < 0 ? "▼ " : "— ";
            var card = Box(Row(Icon(icon, 28), new StackPanel
            {
                Children =
                {
                    Text(label), Row(Text(shown, 24, true), Text(rate, 14, true, "#A2AFBA")),
                    Text($"{mark}{Short(Math.Abs(delta))} ({percent:0.00}%)", 13, false, color)
                }
            }));
            card.MinWidth = 260;
            cards.Children.Add(card);
        }
        void Total(string label, string icon, Func<Run, double> get)
        {
            var sum = runs.Sum(get);
            Card(label, icon, sum, before.Sum(get), Short(sum), PerHour(sum));
        }
        Card("Nombre total de Run", "dungeon", runs.Count, before.Count, $"{runs.Count}");
        Total("Renommée totale", "fame", r => r.Fame);
        Total("Total Re-Spécialisation", "respec", r => r.Respec);
        Total("Puissance totale", "might", r => r.Might);
        Total("Faveur totale", "favor", r => r.Favor);
        Total("Argent total", "silver", r => r.Silver);
        var loot = values.Values.Sum();
        Card("Valeur totale pillée", "bag", loot, before.Sum(meter.RunValue), Short(loot), PerHour(loot));
        var deaths = runs.Count(r => r.KilledBy is not null);
        Card("Morts en donjons", "skull", deaths, before.Count(r => r.KilledBy is not null), $"{deaths}", bad: true);
        var average = runs.Count > 0 ? runs.Average(r => r.Seconds) : 0;
        var oldAverage = before.Count > 0 ? before.Average(r => r.Seconds) : 0;
        Card("Durée moyenne de Run", "dungeon", average, oldAverage, $"{average / 60:0}m", bad: true);
        _body.Children.Add(cards);

        // Aperçu des donjons.
        var tiers = runs.GroupBy(TierName).ToList();
        var rich = tiers.MaxBy(g => g.Sum(r => values[r.Id]));
        var played = tiers.MaxBy(g => g.Count());
        var item = runs.SelectMany(r => r.Items.Keys).Distinct().DefaultIfEmpty().MaxBy(i => Prices.Value([i], meter.Server));
        var map = runs.Where(r => r.Map.Length > 0).GroupBy(r => r.Map).MaxBy(g => g.Average(r => values[r.Id]));
        var fastest = runs.Where(r => r.End is not null).MinBy(r => r.Seconds);
        var overview = new UniformGrid { Columns = 3 };
        void Tile(string title, string value, string detail) => overview.Children.Add(Box(new StackPanel
        {
            Spacing = 4, Children = { Text(title), Text(value, 20, true), Text(detail, 12, false, "#A2AFBA") }
        }));
        Tile("Tiers le plus rentable", rich is null ? "—" : $"{rich.Key}  {Short(rich.Sum(r => values[r.Id]))}", "Valeur du butin");
        Tile("Tiers le plus joué", played is null ? "—" : $"{played.Key}  {played.Count()}", "tours");
        Tile("Butin le plus précieux", runs.Any(r => r.Items.Count > 0) ? ItemNames.Get(item) : "—",
            runs.Any(r => r.Items.Count > 0) ? Short(Prices.Value([item], meter.Server)) : "0");
        Tile("Meilleure carte de donjon", map?.Key ?? "—", "Moyenne de butin");
        Tile("Run le plus rapide", fastest is null ? "—" : Duration(fastest.Seconds), fastest is null ? "" : TierName(fastest));
        // Les coffres par run ne sont pas encore suivis (étape 2).
        Tile("Moyenne de coffre / Run", "—", "à venir");

        // Efficacité de run.
        var table = new StackPanel { Spacing = 8, Children = { Text("Efficacité de run", 16, true, "#3AA6E8") } };
        var maxLoot = tiers.Count > 0 ? tiers.Max(g => g.Average(r => values[r.Id])) : 0;
        var maxFame = tiers.Count > 0 ? tiers.Max(g => g.Average(r => r.Fame)) : 0;
        static Control Bar(double value, double max, string color) => new Panel
        {
            Width = 180, Margin = new Thickness(0, 0, 8, 0),
            Children =
            {
                new Border { Background = Brush.Parse("#10151A") },
                new Border { Background = Brush.Parse(color), Width = max > 0 ? 180 * value / max : 0, HorizontalAlignment = HorizontalAlignment.Left },
                new TextBlock { Text = Short(value), Margin = new Thickness(8, 4) }
            }
        };
        static TextBlock Head(string text, double width) => new() { Text = text, Width = width, FontSize = 12 };
        table.Children.Add(Row(Head("", 50), Head("Moyenne de butins / Run", 180), Head("Moyenne de Fame / Run", 180), Head("Durée moyenne", 100)));
        foreach (var g in tiers.OrderByDescending(g => g.Key))
        {
            var name = Text(g.Key, 14, true);
            name.Width = 50;
            table.Children.Add(Row(name, Bar(g.Average(r => values[r.Id]), maxLoot, "#3AA6E8"),
                Bar(g.Average(r => r.Fame), maxFame, "#F9484A"), Text($"{g.Average(r => r.Seconds) / 60:0}m")));
        }
        _body.Children.Add(new WrapPanel
        {
            Children =
            {
                Box(new StackPanel { Width = 620, Spacing = 8, Children = { Text("Aperçu des donjons", 16, true), overview } }),
                Box(table)
            }
        });

        // Paramètres et réinitialisation.
        Button Red(string label, Func<Run, bool> match)
        {
            var button = new Button { Content = label, Background = Brush.Parse("#A82E3C"), Margin = new Thickness(0, 0, 6, 6), Width = 320, HorizontalContentAlignment = HorizontalAlignment.Center };
            var armed = false; // deuxième clic pour confirmer
            button.Click += (_, _) =>
            {
                if (!armed) { armed = true; button.Content = "Cliquer encore pour confirmer"; return; }
                meter.DeleteRuns(match);
                Draw(true);
            };
            return button;
        }
        _body.Children.Add(Box(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Text("Paramètres et Réinitialisation", 16, true, "#3AA6E8"),
                new WrapPanel
                {
                    Children =
                    {
                        Red("Effacer les donjons sélectionnés", r => _selected.Contains(r.Id)),
                        Red("Supprimer les donjons sans renommée", r => r.Fame <= 0),
                        Red("Réinitialiser le Traqueur de donjons", _ => true),
                        Red("Réinitialiser les donjons d'aujourd'hui", r => r.Start.ToLocalTime().Date == DateTime.Today)
                    }
                }
            }
        }));

        // Résumé des runs (50 au plus pour rester fluide).
        _body.Children.Add(Text("Résumé des Runs", 16, true, "#3AA6E8"));
        foreach (var run in runs.Take(50))
        {
            var head = new StackPanel { Width = 250, Spacing = 4, Children =
            {
                Row(Icon(Contents.Icon(run.Mode), 40), new StackPanel { Children =
                {
                    Text($"{run.Start.ToLocalTime():dd/MM/yyyy HH:mm}", 12),
                    Text(run.Mode == Contents.Others ? "Donjon" : run.Mode, 17, true), Text(run.Map)
                } }),
                Text(TierName(run), 13, true, "#FF5C5C")
            } };
            var gains = new StackPanel { Width = 330, Spacing = 4 };
            var h = run.Seconds / 3600;
            void Gain(string label, string icon, double v)
            {
                var name = Text(label); name.Width = 130;
                var amount = Text(Short(v), 13, true); amount.Width = 70;
                gains.Children.Add(Row(Icon(icon, 18), name, amount, Text($"({Short(h > 0 ? v / h : 0)} /h)", 13, false, "#A2AFBA")));
            }
            Gain("Renommée", "fame", run.Fame);
            Gain("Re-Spécialisation", "respec", run.Respec);
            Gain("Argent", "silver", run.Silver);
            Gain("Valeur totale", "bag", values[run.Id]);

            var middle = new StackPanel { Width = 360, Spacing = 4 };
            if (run.KilledBy is { } killer) middle.Children.Add(Box(Row(Icon("skull_red", 28), Text($"tué(e) par {killer}")), "#E5484D"));
            foreach (var (index, quantity) in run.Items.OrderByDescending(i => Prices.Value([i.Key], meter.Server) * i.Value).Take(5))
                middle.Children.Add(Row(Icons.For(index), Text($"{ItemNames.Get(index)}  x{quantity}")));
            if (run.Items.Count > 5) middle.Children.Add(Text($"+{run.Items.Count - 5} autres objets", 13, false, "#3AA6E8"));

            var check = new CheckBox { IsChecked = _selected.Contains(run.Id) };
            check.IsCheckedChanged += (_, _) => { if (check.IsChecked == true) _selected.Add(run.Id); else _selected.Remove(run.Id); };
            var side = new StackPanel { Spacing = 4, Children = { check, Text(Duration(run.Seconds)) } };

            _body.Children.Add(Box(new WrapPanel { Children = { head, gains, middle, side } }));
        }
    }
}
