using System.Globalization;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

// Onglet « Traqueur de butin ».
internal sealed class LootTrackerPanel : StackPanel
{
    private static readonly (string Label, string Key)[] Filters =
    [
        ("Renommée", "fame"), ("Argent", "silver"), ("Faction", "faction"), ("Butin de consommables", "consumable"),
        ("Butin d'équipement", "equipment"), ("Butin simple", "simple"), ("Butin inconnu", "unknown"),
        ("Montrer le butin sur les monstres", "monster"), ("Afficher les victimes", "kill")
    ];

    private DamageMeter? _meter;
    private string _drawn = "";
    private readonly HashSet<string> _filter = new();
    private readonly List<ToggleButton> _filterButtons = new();
    private readonly ToggleButton _all = new() { Content = "Tout", IsChecked = true, Margin = new Thickness(0, 0, 6, 6) };
    private readonly ToggleSwitch _active = new() { OnContent = "Le Traqueur est actif", OffContent = "Le Traqueur est inactif", IsChecked = true };
    private readonly TextBox _search = new() { Width = 360 };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly WrapPanel _trackers = new();
    private readonly StackPanel _list = new() { Spacing = 4 }, _stats = new() { Spacing = 8 };

    public LootTrackerPanel()
    {
        Spacing = 8;
        _active.IsCheckedChanged += (_, _) => { if (_meter is not null) _meter.TrackLoot = _active.IsChecked == true; };
        _search.TextChanged += (_, _) => Draw(true);

        var filters = new WrapPanel { Children = { _all } };
        foreach (var (label, key) in Filters)
        {
            var button = new ToggleButton { Content = label, Margin = new Thickness(0, 0, 6, 6) };
            button.Click += (_, _) =>
            {
                if (button.IsChecked == true) _filter.Add(key); else _filter.Remove(key);
                _all.IsChecked = _filter.Count == 0;
                Draw(true);
            };
            _filterButtons.Add(button);
            filters.Children.Add(button);
        }
        _all.Click += (_, _) =>
        {
            _filter.Clear();
            _all.IsChecked = true;
            foreach (var button in _filterButtons) button.IsChecked = false;
            Draw(true);
        };

        Tracker("Traquer le butin de groupe uniquement", false, (m, v) => m.NoteGroupOnly = v);
        Tracker("Traquer l'argent", true, (m, v) => m.NoteSilver = v);
        Tracker("Traquer la renommée", true, (m, v) => m.NoteFame = v);
        Tracker("Traquer le butin sur les monstres", true, (m, v) => m.NoteMonsterLoot = v);
        Tracker("Suivre le butin des joueurs", true, (m, v) => m.NotePlayerLoot = v);
        Tracker("Traquer les éliminations", true, (m, v) => m.NoteKills = v);

        var csv = new Button { Content = "CSV", Background = Brush.Parse("#1FA855"), Height = 44, FontWeight = FontWeight.Bold };
        csv.Click += (_, _) => Export(false);
        var json = new Button { Content = "< >", Background = Brush.Parse("#1FA855"), Height = 44, FontWeight = FontWeight.Bold };
        json.Click += (_, _) => Export(true);
        var reset = new Button { Content = "Réinitialiser les notifications de Traqueur", Background = Brush.Parse("#A82E3C"), Height = 44 };
        var armed = false;
        reset.Click += (_, _) =>
        {
            if (!armed) { armed = true; reset.Content = "Cliquer encore pour confirmer"; return; }
            armed = false;
            reset.Content = "Réinitialiser les notifications de Traqueur";
            _meter?.ClearNotes();
            Draw(true);
        };

        var top = Box(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Row(Field("Traqueur de butin", _active), Field("Rechercher", _search)),
                Field("Filtre", filters), Field("Traqueur", _trackers), Field("Action", Row(csv, json, reset, _status))
            }
        });
        var tracker = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                top,
                new TabControl { ItemsSource = new[] { new TabItem { Header = "Notifications", Content = _list }, new TabItem { Header = "Stats", Content = _stats } } }
            }
        };
        Children.Add(new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = "Traqueur de butin", Content = tracker },
                new TabItem { Header = "Comparateur de butin", Content = new TextBlock { Text = "Le comparateur arrive à l'étape suivante.", Margin = new Thickness(12) } }
            }
        });
    }

    private void Tracker(string label, bool start, Action<DamageMeter, bool> set)
    {
        var button = new ToggleButton { Content = label, IsChecked = start, Margin = new Thickness(0, 0, 6, 6) };
        button.Click += (_, _) => { if (_meter is not null) set(_meter, button.IsChecked == true); };
        _trackers.Children.Add(button);
    }

    private static TextBlock Text(string text, double size = 13, string? color = null, bool bold = false)
    {
        var block = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal };
        if (color is not null) block.Foreground = Brush.Parse(color);
        return block;
    }

    private static Border Box(Control child) => new()
    {
        Child = child, Background = Brush.Parse("#181E24"), BorderBrush = Brush.Parse("#323B44"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6), Padding = new Thickness(12)
    };

    private static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.AddRange(controls);
        return row;
    }

    private static Control Field(string label, Control control) => new StackPanel
    {
        Spacing = 4, Margin = new Thickness(0, 0, 24, 0), Children = { Text(label, 13, null, true), control }
    };

    public void Update(DamageMeter meter)
    {
        _meter = meter;
        if (IsEffectivelyVisible) Draw(false);
    }

    private static string Category(int item)
    {
        var name = ItemNames.Unique(item);
        if (name.Length == 0) return "unknown";
        if (name.Contains("_MEAL") || name.Contains("_POTION") || name.Contains("_FISH")) return "consumable";
        string[] gear = ["_HEAD_", "_ARMOR_", "_SHOES_", "_MAIN_", "_2H_", "_OFF_", "_BAG", "_CAPE", "_MOUNT"];
        return gear.Any(name.Contains) ? "equipment" : "simple";
    }

    private bool Shown(LootNote n)
    {
        var text = _search.Text?.Trim() ?? "";
        if (text.Length > 0 && !$"{n.Who} {n.From} {(n.Item > 0 ? ItemNames.Get(n.Item) : "")}".Contains(text, StringComparison.CurrentCultureIgnoreCase))
            return false;
        if (_filter.Count == 0) return true;
        return n.Kind == "loot"
            ? _filter.Contains(Category(n.Item)) || (_filter.Contains("monster") && DamageMeter.IsMonster(n.From))
            : _filter.Contains(n.Kind);
    }

    private double Value(LootNote n) => n.Kind == "loot" ? Prices.Value([n.Item], _meter!.Server) * n.Quantity : 0;

    private static Control Icon(int item, double size)
    {
        var icon = Icons.For(item);
        icon.Width = icon.Height = size;
        return icon;
    }

    private void Draw(bool force)
    {
        if (_meter is not { } meter) return;
        var signature = $"{meter.NoteVersion}|{Prices.Version}";
        if (!force && signature == _drawn) return;
        _drawn = signature;
        var notes = meter.Notes();

        _list.Children.Clear();
        foreach (var n in notes.Where(Shown).Reverse().Take(100))
        {
            var time = Text($"{n.Time.ToLocalTime():HH:mm:ss}", 12, "#A2AFBA");
            time.Width = 70;
            Control line = n.Kind switch
            {
                "loot" => Row(Icon(n.Item, 40), new StackPanel { Children =
                {
                    Text($"{n.Who} a ramassé {n.Quantity}x {ItemNames.Get(n.Item)}", 14),
                    Text(n.From.Length > 0 ? $"sur {n.From}" : "", 12, "#A2AFBA")
                } }, Text($"{Value(n):N0}", 14, "#E8A317", true)),
                "kill" => Text($"{n.Who} a tué {n.From}", 14, "#F46262"),
                "fame" => Text($"Renommée : +{n.Value:N0}", 14, "#C76BE8"),
                "silver" => Text($"Argent : +{n.Value:N0}", 14, "#D0D8E0"),
                _ => Text($"Faction {n.From} : +{n.Value:N0}", 14, "#5EC8F2")
            };
            _list.Children.Add(Box(Row(time, line)));
        }
        DrawStats(notes);
    }

    private void DrawStats(List<LootNote> notes)
    {
        _stats.Children.Clear();
        var loot = notes.Where(n => n.Kind == "loot").ToList();
        var total = loot.Sum(Value);
        var hours = loot.Count > 0 ? Math.Max(1, (loot[^1].Time - loot[0].Time).TotalHours) : 1;
        var kills = notes.Where(n => n.Kind == "kill").ToList();

        Control Card(string title, string color, params Control[] content)
        {
            var panel = new StackPanel { Spacing = 6, Width = 520, Children = { new Border { Height = 2, Background = Brush.Parse(color) }, Text(title, 17, color, true) } };
            panel.Children.AddRange(content);
            panel.Margin = new Thickness(0, 0, 24, 12);
            return panel;
        }
        static Control Line(string label, string value)
        {
            var left = Text(label, 14);
            left.Width = 320;
            var right = Text(value, 14, "#E8A317", true);
            right.Width = 190;
            right.TextAlignment = TextAlignment.Right;
            return Row(left, right);
        }
        var best = loot.Count > 0 ? loot.MaxBy(n => Prices.Value([n.Item], _meter!.Server)) : null;
        var kill = loot.Where(n => n.From.Length > 0 && !DamageMeter.IsMonster(n.From)).GroupBy(n => n.From)
            .Select(g => (g.Key, Sum: g.Sum(Value))).OrderByDescending(g => g.Sum).Take(1);
        Control[] Ranking(IEnumerable<(string Name, double Value)> rows) =>
            rows.Take(5).Select((r, i) => Line($"{i + 1}. {r.Name}", $"{r.Value:N0}")).ToArray();

        var wrap = new WrapPanel();
        wrap.Children.Add(Card("Loot", "#E8A317", Line("Valeur totale pillée", $"{total:N0}"), Line("Valeur du butin par heure", $"{total / hours:N0}/h")));
        wrap.Children.Add(Card("Meilleur Objet", "#E8A317", best is null ? new Control[0] : new Control[] { Row(Icon(best.Item, 48), Text($"{ItemNames.Get(best.Item)} ({Prices.Value([best.Item], _meter!.Server):N0})", 14)) }));
        wrap.Children.Add(Card("Meilleur valeur de Kill", "#B8C0C8", Ranking(kill.Select(k => (k.Key, k.Sum)))));
        wrap.Children.Add(Card("Valeur maximale de butin", "#3AD66B", Ranking(loot.GroupBy(n => n.Who).Select(g => (g.Key, g.Sum(Value))).OrderByDescending(g => g.Item2))));
        wrap.Children.Add(Card("Meilleurs Objets Obtenus", "#6FC3EE", loot.OrderByDescending(Value).Take(5)
            .Select(n => (Control)Row(Icon(n.Item, 34), Text($"{n.Quantity}x {ItemNames.Get(n.Item)} : {Value(n):N0}  ({n.Who})"))).ToArray()));
        wrap.Children.Add(Card("Le plus grand nombre de Kills", "#F46262", Ranking(kills.GroupBy(n => n.Who).Select(g => (g.Key, (double)g.Count())).OrderByDescending(g => g.Item2))));
        wrap.Children.Add(Card("Le plus grand nombre de Morts", "#F4774A", Ranking(kills.GroupBy(n => n.From).Select(g => (g.Key, (double)g.Count())).OrderByDescending(g => g.Item2))));
        _stats.Children.Add(wrap);
    }

    // CSV au format habituel des journaux de butin (lu par le comparateur), ou JSON.
    private void Export(bool json)
    {
        if (_meter is null) return;
        var notes = _meter.Notes();
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            $"butin-{DateTime.Now:yyyyMMdd-HHmmss}.{(json ? "json" : "csv")}");
        try
        {
            if (json) File.WriteAllText(file, JsonSerializer.Serialize(notes));
            else
            {
                var csv = new StringBuilder("timestamp_utc;looted_by__alliance;looted_by__guild;looted_by__name;item_id;item_name;quantity;looted_from__alliance;looted_from__guild;looted_from__name\n");
                static string Safe(string s) => s.Replace(';', ',').Replace('\n', ' ');
                foreach (var n in notes.Where(n => n.Kind == "loot"))
                    csv.AppendLine(string.Create(CultureInfo.InvariantCulture,
                        $"{n.Time:yyyy-MM-ddTHH:mm:ss.fffZ};;;{Safe(n.Who)};{ItemNames.Unique(n.Item)};{Safe(ItemNames.Get(n.Item))};{n.Quantity};;;{Safe(n.From)}"));
                File.WriteAllText(file, csv.ToString(), new UTF8Encoding(false));
            }
            _status.Text = "Fichier créé : " + file;
        }
        catch (Exception e) { _status.Text = "Export impossible : " + e.Message; }
    }
}
