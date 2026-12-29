using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

// Sous-onglet « Butin » du tableau de bord.
internal sealed class LootPanel : StackPanel
{
    private string _drawn = "";

    private static string Short(double v) => v >= 1_000_000 ? $"{v / 1_000_000:0.##}M" : v >= 1000 ? $"{v / 1000:0.##}K" : $"{v:0}";

    private static Border Box(Control child) => new()
    {
        Child = child, Background = Brush.Parse("#181E24"), BorderBrush = Brush.Parse("#323B44"),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12),
        Margin = new Thickness(0, 0, 6, 8)
    };

    private static TextBlock Text(string text, double size = 13, bool bold = false) => new()
    {
        Text = text, FontSize = size, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };

    // Une ligne de tableau : la première colonne est large, les autres alignées à droite.
    private static Grid Row(string columns, bool bold, params string[] cells)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns), Margin = new Thickness(0, 3) };
        for (var i = 0; i < cells.Length; i++)
        {
            var cell = Text(cells[i], 13, bold);
            if (i > 0) cell.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }
        return grid;
    }

    private static Image Icon(string name) => new()
    {
        Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0), Source = MeterWindow.Asset(name)
    };

    private static Control Section(string icon, string title, params Control[] content)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { Icon(icon), Text(title, 16, true) }
        });
        panel.Children.AddRange(content);
        return Box(panel);
    }

    private static Control Columns(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private static Control Items(string title, IEnumerable<(DateTime Time, int Item, long Quantity, double Value)> loot, bool unit)
    {
        var list = loot.Select(l =>
        {
            var icon = Icons.For(l.Item);
            icon.Margin = new Thickness(0, 0, 10, 0);
            var price = Text(Short(unit ? l.Value / Math.Max(1, l.Quantity) : l.Value), 13, true);
            DockPanel.SetDock(icon, Dock.Left);
            DockPanel.SetDock(price, Dock.Right);
            var date = l.Time.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
            var text = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { Text(ItemNames.Get(l.Item), 13, true), Text(unit ? date : $"x{l.Quantity} | {date}", 12) }
            };
            return (Control)Box(new DockPanel { Children = { icon, price, text } });
        }).ToArray();
        return Section("bag", title, list);
    }

    public void Update(
        List<(DateTime Time, int Item, long Quantity, double Value)> loot,
        List<(string Map, string Content, double Value, double Items, int Visits, double Hours)> maps,
        double hours)
    {
        var total = loot.Sum(l => l.Value);
        var count = loot.Sum(l => l.Quantity);
        // Reconstruit seulement quand le butin ou les noms changent.
        var signature = $"{loot.Count}|{count}|{total:0}|{(loot.Count > 0 ? ItemNames.Get(loot[^1].Item) : "")}|"
            + string.Join(";", maps.Select(m => $"{m.Map}{m.Visits}"));
        if (signature == _drawn) return;
        _drawn = signature;
        Children.Clear();

        static Control Figure(string image, string label, string value) => Box(new StackPanel { Orientation = Orientation.Horizontal, Children = { Icon(image), new StackPanel { Children = { Text(label), Text(value, 26, true) } } } });
        Children.Add(Section("bag", "Butin important",
            Columns(
                Figure("silver", "Valeur totale pillée", $"{Short(total)} ({Short(total / hours)} /h)"),
                Figure("bag", "Valeur moyenne du butin", Short(count > 0 ? total / count : 0))),
            Columns(
                Items("Objets récemment pillés", loot.OrderByDescending(l => l.Time).Take(10), false),
                Items("Butin le plus précieux", loot.OrderByDescending(l => l.Value / Math.Max(1, l.Quantity)).Take(10), true))));

        // Répartition par valeur unitaire, mêmes seuils que l'original.
        string[] classes = ["En dessous de 10 000", "10 000 - 100 000", "100 000 - 500 000", "Plus de 500 000"];
        var values = new List<Control> { Row("*,90,160", true, "Catégorie de valeur (Silver)", "Objets", "Part de la valeur totale") };
        for (var i = 0; i < classes.Length; i++)
        {
            var group = loot.Where(l =>
            {
                var unit = l.Value / Math.Max(1, l.Quantity);
                return i == (unit < 10_000 ? 0 : unit < 100_000 ? 1 : unit <= 500_000 ? 2 : 3);
            }).ToList();
            var share = total > 0 ? group.Sum(l => l.Value) / total : 0;
            values.Add(Row("*,90,160", false, classes[i], $"{group.Sum(l => l.Quantity)}", $"{share:P1}"));
        }

        var graded = loot.Select(l =>
        {
            var name = ItemNames.Unique(l.Item);
            var tier = name.Length > 2 && name[0] == 'T' && char.IsDigit(name[1]) ? name[1] - '0' : 0;
            var at = name.IndexOf('@');
            var enchant = at >= 0 && at + 1 < name.Length ? name[at + 1] - '0' : 0;
            return (Tier: tier, Enchant: enchant, l.Quantity);
        }).Where(x => x.Tier >= 4).ToList();
        var all = Math.Max(1, graded.Sum(x => x.Quantity));
        var tiers = new List<Control> { Row("*,100,*,100", true, "Répartition par niveaux", "", "Enchantement", "") };
        for (var i = 0; i < 5; i++)
        {
            var tier = (double)graded.Where(x => x.Tier == i + 4).Sum(x => x.Quantity) / all;
            var enchant = (double)graded.Where(x => x.Enchant == i).Sum(x => x.Quantity) / all;
            tiers.Add(Row("*,100,*,100", false, $"T{i + 4}", $"{tier:P1}", $"      .{i}", $"{enchant:P1}"));
        }

        Children.Add(Columns(
            Section("silver", "Répartition du butin par valeur", values.ToArray()),
            Section("bag", "Butin par niveau et enchantement", tiers.ToArray())));

        const string columns = "*,110,90,100,70,70,80";
        var rows = new List<Control> { Row(columns, true, "Carte/Région", "Valeur du butin", "Butin/h", "Butin/map", "Objets", "Visites", "Part") };
        ((Grid)rows[0]).Children[0].Margin = new Thickness(34, 0, 0, 0);
        rows.AddRange(maps.Select(m =>
        {
            var row = Row(columns, false,
                m.Map, Short(m.Value), Short(m.Value / Math.Max(1.0 / 60, m.Hours)), Short(m.Value / Math.Max(1, m.Visits)),
                $"{m.Items:0}", $"{Math.Max(1, m.Visits)}", $"{(total > 0 ? m.Value / total : 0):P1}");
            row.Children[0].Margin = new Thickness(34, 0, 0, 0); // place de l'icône
            var icon = Icon(Contents.Icon(m.Content, m.Map));
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(icon);
            return (Control)row;
        }));
        Children.Add(Section("map_white_icon", "Meilleures cartes et zones de butin classées par valeur de butin", rows.ToArray()));
    }
}
