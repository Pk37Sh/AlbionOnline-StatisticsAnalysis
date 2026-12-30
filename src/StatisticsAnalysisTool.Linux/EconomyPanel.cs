using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

// Sous-onglet « Economie » du tableau de bord.
internal sealed class EconomyPanel : UserControl
{
    private string _drawn = "";

    private static string Short(double v) => v >= 1_000_000 ? $"{v / 1_000_000:0.##}M" : v >= 1000 ? $"{v / 1000:0.##}K" : $"{v:0}";

    private static Border Box(Control child, string background = "#181E24") => new()
    {
        Child = child, Background = Brush.Parse(background), BorderBrush = Brush.Parse("#323B44"),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12),
        Margin = new Thickness(0, 0, 6, 8)
    };

    private static TextBlock Text(string text, double size = 13, bool bold = false, string? color = null)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
        };
        if (color is not null) block.Foreground = Brush.Parse(color);
        return block;
    }

    private static Control Icon(string name, double size = 28) => name == "⚡"
        ? new TextBlock { Text = name, FontSize = size - 4, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center }
        : new Image { Width = size, Height = size, Margin = new Thickness(0, 0, 10, 0), Source = MeterWindow.Asset(name) };

    private static Control Figure(string icon, string label, string value) => Box(new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Children = { Icon(icon), new StackPanel { Children = { Text(label), Text(value, 24, true) } } }
    });

    private static Control Small(string label, string icon, string value) => Box(new StackPanel
    {
        Spacing = 6,
        Children =
        {
            Text(label, 13, true),
            new StackPanel { Orientation = Orientation.Horizontal, Children = { Icon(icon, 20), Text(value, 18, true, "#FF5C5C") } }
        }
    });

    private static Control Pair(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private static Control Section(string icon, string title, params Control[] content)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { Icon(icon), Text(title, 16, true) } });
        panel.Children.AddRange(content);
        return Box(panel);
    }

    public void Update(Dictionary<string, double> totals, int sessions, double highestRepair)
    {
        double Get(string key) => totals.GetValueOrDefault(key);
        var signature = string.Join("|", new[] { "respec", "respecpaid", "repair", "reroll", "awaken", "trait", "proc" }.Select(k => $"{Get(k):0}"))
            + $"|{sessions}|{highestRepair:0}|" + string.Join(",", Enumerable.Range(1, 5).Select(q => $"{Get("try:" + q)}/{Get("rerolled:" + q)}"));
        if (signature == _drawn) return;
        _drawn = signature;
        var count = Math.Max(1, sessions);

        var respec = Section("respec", "Re-Spécialisation",
            Figure("respec", "Re-Spécialisation", Short(Get("respec"))),
            Pair(Small("Silver dépensés en Respec", "silver", Short(Get("respecpaid"))),
                Small("Coût moyen en Silver d'une session de Respec", "silver", Short(Get("respecpaid") / count))));
        var repair = Section("repair_cross", "Coût de réparation",
            Figure("repair_cross", "Coût de réparation", Short(Get("repair"))),
            Pair(Small("Coût moyen des réparations par session", "silver", Short(Get("repair") / count)),
                Small("Coût de réparation le plus élevé", "silver", Short(highestRepair))));

        // Qualités : 2 acceptable, 3 admirable, 4 formidable, 5 exceptionnelle.
        (string Name, string Color)[] qualities =
            [("Acceptable", "#8FA8C8"), ("Admirable", "#C07A3E"), ("Formidable", "#D5D9DE"), ("Exceptionnelle", "#F0A818")];
        var frames = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*") };
        double improved = 0;
        for (var i = 0; i < 4; i++)
        {
            var quality = i + 2;
            var success = Get("rerolled:" + quality);
            var tries = Enumerable.Range(1, quality - 1).Sum(q => Get("try:" + q));
            improved += success;
            var frame = new StackPanel
            {
                Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new Border
                    {
                        Width = 66, Height = 66, BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(10),
                        BorderBrush = Brush.Parse(qualities[i].Color), HorizontalAlignment = HorizontalAlignment.Center,
                        Child = new StackPanel
                        {
                            VerticalAlignment = VerticalAlignment.Center,
                            Children = { Centered($"{success:0}", 18), Centered($"{(tries > 0 ? success / tries : 0):P1}", 11) }
                        }
                    },
                    Centered(qualities[i].Name, 12)
                }
            };
            Grid.SetColumn(frame, i);
            frames.Children.Add(frame);
        }
        var quality4 = Section("quality_border", "Améliorer la qualité",
            Pair(Figure("silver", "Silver dépensés pour des finitions de qualité", Short(Get("reroll"))),
                Figure("quality_border", "Objets améliorés", $"{improved:0}")),
            Box(frames, "#14191F"));
        var awakened = Section("⚡", "Arme éveillée",
            Figure("silver", "Silver dépensés pour les Armes éveillées", Short(Get("awaken"))),
            Pair(Small("Caractéristiques améliorées", "⚡", $"{Get("trait"):0}"),
                Small("Effets de renforcement", "⚡", $"{Get("proc"):0}")));

        var page = new StackPanel { Children = { Pair(respec, repair), Pair(quality4, awakened) } };
        Content = page;
    }

    private static TextBlock Centered(string text, double size)
    {
        var block = Text(text, size, true);
        block.HorizontalAlignment = HorizontalAlignment.Center;
        return block;
    }
}
