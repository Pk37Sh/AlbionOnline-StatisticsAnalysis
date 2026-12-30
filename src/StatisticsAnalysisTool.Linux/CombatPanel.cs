using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

// Sous-onglet « Combat » du tableau de bord.
internal sealed class CombatPanel : StackPanel
{
    private readonly StackPanel _local = new();
    private readonly StackPanel _server = new();
    private string _drawn = "", _player = "";
    private DateTime _fetched;

    public CombatPanel()
    {
        Children.Add(_local);
        Children.Add(_server);
    }

    private static string Short(double v) => v >= 1_000_000 ? $"{v / 1_000_000:0.##}M" : v >= 1000 ? $"{v / 1000:0.##}K" : $"{v:0}";

    private static Border Box(Control child) => new()
    {
        Child = child, Background = Brush.Parse("#181E24"), BorderBrush = Brush.Parse("#323B44"),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12),
        Margin = new Thickness(0, 0, 6, 8)
    };

    private static TextBlock Text(string text, double size = 13, bool bold = false, string? color = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
        if (color is not null) block.Foreground = Brush.Parse(color);
        return block;
    }

    private static Image Icon(string name, double size = 24) => new()
    {
        Width = size, Height = size, Margin = new Thickness(0, 0, 10, 0), Source = MeterWindow.Asset(name)
    };

    private static Grid Row(string columns, params Control[] cells)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns), Margin = new Thickness(0, 3) };
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }
        return grid;
    }

    private static Border Section(string? icon, string title, params Control[] content)
    {
        var panel = new StackPanel { Spacing = 6 };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        if (icon is not null) header.Children.Add(Icon(icon));
        header.Children.Add(Text(title, 16, true));
        panel.Children.Add(header);
        panel.Children.AddRange(content);
        return Box(panel);
    }

    public void Update(List<(DateTime Time, string Kind, string Map, string Opponent, int[] Theirs, int[] Mine)> fights,
        double corpses, string self, string? server)
    {
        _ = LoadServerStatsAsync(self, server);
        var valued = fights.Select(f => (Fight: f, Theirs: Prices.Value(f.Theirs, server), Mine: Prices.Value(f.Mine, server))).ToList();
        var signature = $"{fights.Count}|{(fights.Count > 0 ? fights[0].Time.Ticks : 0)}|{corpses:0}|{Prices.Version}|{DateTime.Now:HHmm}";
        if (signature == _drawn) return;
        _drawn = signature;
        _local.Children.Clear();

        int Count(string kind) => fights.Count(f => f.Kind == kind);
        var cards = new WrapPanel();
        void Card(string icon, string label, string value, string color)
        {
            var box = Box(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { Icon(icon, 36), new StackPanel { Children = { Text(label), Text(value, 30, true, color) } } }
            });
            box.Width = 190;
            cards.Children.Add(box);
        }
        Card("combat_swords", "Victimes", $"{Count("Kill")}", "#4CC76A");
        Card("skull_red", "Morts", $"{Count("Death")}", "#FF5C5C");
        Card("combat_swords", "Knockouts", $"{Count("Knockout")}", "#E8B23A");
        Card("skull_gold", "Knocked out", $"{Count("KnockedOut")}", "#6CC0E5");
        Card("skull", "K/D ratio", $"{(double)Count("Kill") / Math.Max(1, Count("Death")):0.00}", "#F3F6F8");
        Card("silver", "Player corpse loot", Short(corpses), "#F3F6F8");
        _local.Children.Add(cards);

        // La valeur d'un lieu est celle de l'équipement du perdant.
        Control Locations(string icon, string title, string column, string kind, bool theirs)
        {
            var rows = new List<Control> { Row("*,80,90", Text("Carte"), Text(column), Text("Est. value")) };
            var chosen = valued.Where(v => v.Fight.Kind == kind).ToList();
            rows.AddRange(chosen.GroupBy(v => v.Fight.Map).OrderByDescending(g => g.Count()).Take(5).Select(g =>
                (Control)Row("*,80,90", Text(g.Key), Text($"{g.Count()}"), Text(Short(g.Sum(v => theirs ? v.Theirs : v.Mine))))));
            rows.Add(Row("*,80,90", Text("Total", 13, true), Text($"{chosen.Count}", 13, true), Text(Short(chosen.Sum(v => theirs ? v.Theirs : v.Mine)), 13, true)));
            return Section(icon, title, rows.ToArray());
        }
        var places = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        var kills = Locations("combat_swords", "Top kill locations", "Victimes", "Kill", true);
        var deaths = Locations("skull_red", "Top death locations", "Morts", "Death", false);
        Grid.SetColumn(deaths, 1);
        places.Children.Add(kills);
        places.Children.Add(deaths);
        _local.Children.Add(places);

        const string columns = "90,110,160,*,90";
        var results = new StackPanel { Spacing = 6 };
        results.Children.Add(Row(columns, Text("Temps"), Text("Result"), Text("Carte"), Text("Target / Killer"), Text("Est. value")));
        foreach (var (f, theirs, mine) in valued.Take(20))
        {
            var age = DateTime.UtcNow - f.Time;
            var ago = age.TotalMinutes < 60 ? $"{(int)age.TotalMinutes} min ago" : age.TotalHours < 24 ? $"{(int)age.TotalHours} h ago" : $"{(int)age.TotalDays} d ago";
            var (label, color) = f.Kind switch
            {
                "Kill" => ("Kill", "#4CC76A"), "Death" => ("Death", "#FF5C5C"),
                "Knockout" => ("Knockout", "#E8B23A"), _ => ("Knocked out", "#FF5C5C")
            };
            var won = f.Kind is "Kill" or "Knockout";
            var details = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    Gear(f.Opponent, f.Theirs, theirs),
                    new TextBlock { Text = "VS", FontWeight = FontWeight.Bold, Foreground = Brush.Parse("#3AA6E8"), HorizontalAlignment = HorizontalAlignment.Center },
                    Gear(self, f.Mine, mine)
                }
            };
            results.Children.Add(new Expander
            {
                IsExpanded = results.Children.Count == 1,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Header = Row(columns, Text(ago, 13, true), Text(label, 13, true, color), Text(f.Map, 13, true), Text(f.Opponent, 13, true), Text(Short(won ? theirs : mine), 13, true)),
                Content = details
            });
        }
        _local.Children.Add(Section("skull_gold", "Recent combat results", results));
    }

    private static Control Gear(string name, int[] items, double value)
    {
        var icons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        icons.Children.AddRange(items.Select(Icons.For));
        var price = Text(Short(value), 13, true);
        price.HorizontalAlignment = HorizontalAlignment.Right;
        return Row("180,*,90", Text(name, 13, true), icons, price);
    }

    // « Tués / Morts » : données des serveurs Albion, relues toutes les 10 minutes.
    private async Task LoadServerStatsAsync(string self, string? server)
    {
        var index = Array.IndexOf(PlayerApi.Servers, server);
        if (self.Length == 0 || index < 0) return;
        if (self == _player && DateTime.UtcNow - _fetched < TimeSpan.FromMinutes(10)) return;
        _player = self;
        _fetched = DateTime.UtcNow;
        try
        {
            var player = await PlayerApi.FindAsync(index, self);
            var id = player.GetProperty("Id").GetString();
            string[] ranges = ["day", "week", "month"];
            var solo = new List<JsonElement[]>();
            var kills = new List<JsonElement[]>();
            foreach (var range in ranges)
            {
                solo.Add(await PlayerApi.ListAsync(index, $"players/{id}/solokills?range={range}&offset=0&limit=51"));
                kills.Add(await PlayerApi.ListAsync(index, $"players/{id}/topkills?range={range}&offset=0&limit=51"));
            }
            Complete(solo);
            Complete(kills);
            var allDeaths = await PlayerApi.ListAsync(index, $"players/{id}/deaths");
            var deaths = new[] { 1, 7, 30 }.Select(days => allDeaths.Where(d =>
                d.GetProperty("TimeStamp").GetDateTime().ToUniversalTime() > DateTime.UtcNow.AddDays(-days)).ToArray()).ToList();

            // La liste « semaine » du serveur est parfois vide : on la complète avec les deux autres.
            static void Complete(List<JsonElement[]> lists)
            {
                var limit = DateTime.UtcNow.AddDays(-7);
                lists[1] = lists.SelectMany(x => x)
                    .Where(e => e.GetProperty("TimeStamp").GetDateTime().ToUniversalTime() > limit)
                    .DistinctBy(e => e.GetProperty("EventId").GetInt64())
                    .ToArray();
            }

            static double Power(IEnumerable<JsonElement> events, string who) =>
                events.Select(e => e.GetProperty(who).GetProperty("AverageItemPower").GetDouble()).Where(x => x > 0).DefaultIfEmpty().Average();

            static Control Block(string title, string color, List<JsonElement[]> data)
            {
                var panel = new StackPanel { Spacing = 4, Children = { Text(title, 15, true, color) } };
                string[] labels = ["aujourd'hui", "semaine", "mois"];
                for (var i = 0; i < 3; i++)
                    panel.Children.Add(Row("*,40", Text(labels[i]), Text($"{data[i].Length}", 16, true, color)));
                var box = Box(panel);
                box.Width = 220;
                return box;
            }

            var power = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    Text($"Puissance moyenne d'objets lors de l'exécution : {Power(kills[2], "Killer"):N0}"),
                    Text($"Puissance moyenne d'objets des ennemis tués : {Power(kills[2], "Victim"):N0}"),
                    Text($"Puissance moyenne d'objets lors de la mort : {Power(deaths[2], "Victim"):N0}")
                }
            };
            _server.Children.Clear();
            _server.Children.Add(Section(null, "Tués / Morts",
                new WrapPanel { Children = { Block("Victimes en solo", "#6CC0E5", solo), Block("Victimes", "#6CC0E5", kills), Block("Morts", "#FF5C5C", deaths), Box(power) } },
                Text($"*Données des serveurs Albion Online | Dernière mise à jour : {DateTime.UtcNow:HH:mm} UTC", 12)));
        }
        catch (Exception e)
        {
            _fetched = DateTime.UtcNow.AddMinutes(-9); // nouvel essai dans une minute
            _server.Children.Clear();
            _server.Children.Add(Section(null, "Tués / Morts", Text("Données du serveur indisponibles : " + e.Message)));
        }
    }
}
