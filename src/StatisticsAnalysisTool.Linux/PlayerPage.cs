using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

// Page « Information du joueur », disposée comme dans l'application d'origine.
internal static class PlayerPage
{
    private static readonly (string Slot, string Label)[] Slots =
    [
        ("MainHand", "Arme"), ("OffHand", "Main secondaire"), ("Head", "Tête"), ("Armor", "Armure"), ("Shoes", "Chaussures"),
        ("Cape", "Cape"), ("Bag", "Sac"), ("Mount", "Monture"), ("Potion", "Potion"), ("Food", "Nourriture")
    ];

    // Les avatars ne sont pas sur le serveur d'images officiel : ils viennent d'un site de fans.
    private const string AvatarSite = "https://www.albiononlinebuilds.com/albion-player-hud/";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "albion-stats", "avatars");

    private static readonly IBrush Muted = Brush.Parse("#9AA4AE");
    private static readonly IBrush Blue = Brush.Parse("#3AA6E8");

    public static Control Create(Func<(string? Name, string? Server)> local)
    {
        var name = new TextBox { Watermark = "Pseudo du joueur", Text = local().Name, MaxWidth = 580, MinHeight = 40, VerticalContentAlignment = VerticalAlignment.Center };
        var server = new ComboBox
        {
            ItemsSource = PlayerApi.Servers.Select(s => "Serveur " + s).ToArray(), SelectedIndex = 0,
            Width = 212, MinHeight = 40, Margin = new Thickness(0, 0, 20, 0)
        };
        var searched = Mode("Joueur recherché");
        var mine = Mode("Joueur local");
        var result = new StackPanel { Spacing = 8 };
        var request = 0;

        void Message(string text)
        {
            result.Children.Clear();
            result.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        }

        // Comme dans l'original, la recherche et le serveur sont grisés sur « Joueur local ».
        void Select(bool isLocal)
        {
            name.IsEnabled = server.IsEnabled = !isLocal;
            Highlight(searched, !isLocal);
            Highlight(mine, isLocal);
        }

        async Task Search(string? wanted, int index)
        {
            var current = ++request; // les réponses des recherches précédentes seront ignorées
            result.Children.Clear();
            if (string.IsNullOrEmpty(wanted)) return;
            Message("Recherche...");
            try
            {
                var (found, player) = await PlayerApi.FindFullAsync(index, wanted);
                var look = await PlayerApi.LookAsync(index, player);
                if (current != request) return;
                result.Children.Clear();
                Show(result, found, player, look, PlayerApi.Servers[index]);
            }
            catch (Exception e)
            {
                if (current == request) Message("Erreur : " + e.Message);
            }
        }

        Task SearchTyped() => Search(name.Text?.Trim(), server.SelectedIndex);

        searched.Click += async (_, _) =>
        {
            Select(false);
            await SearchTyped();
        };
        name.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await SearchTyped(); };
        mine.Click += async (_, _) =>
        {
            Select(true);
            var (self, where) = local();
            if (string.IsNullOrEmpty(self))
            {
                request++;
                Message("Personnage non détecté : change de zone en jeu, puis réessaie.");
                return;
            }
            var index = Array.IndexOf(PlayerApi.Servers, where);
            await Search(self, index >= 0 ? index : server.SelectedIndex);
        };
        Select(false);

        var magnifier = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M 8,2 A 6,6 0 1 1 7.9,2 M 12.5,12.5 L 18,18"), Stroke = Brushes.White,
            StrokeThickness = 2.5, Width = 20, Height = 20, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center
        };
        // La loupe et le champ sont centrés dans la place laissée à gauche.
        var field = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,10*,*"),
            Children = { magnifier, name }
        };
        Grid.SetColumn(magnifier, 1);
        Grid.SetColumn(name, 2);
        var label = new TextBlock { Text = "Serveur", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var modes = new StackPanel { Orientation = Orientation.Horizontal, Children = { searched, mine } };
        var bar = Columns("*,Auto,Auto,Auto", field, label, server, modes);
        bar.ColumnSpacing = 0;

        return new StackPanel { Spacing = 8, Children = { Box(bar), result } };
    }

    private static Button Mode(string text) => new()
    {
        Content = text, Width = 168, MinHeight = 42, BorderThickness = new Thickness(1),
        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
    };

    private static void Highlight(Button button, bool selected)
    {
        button.Background = Brush.Parse(selected ? "#123247" : "#1D2329");
        button.BorderBrush = selected ? Blue : Brush.Parse("#323B44");
    }

    private static void Show(StackPanel page, JsonElement found, JsonElement player, PlayerLook look, string server)
    {
        string Text(string path) => PlayerApi.Read(player, path);
        string Big(string path) => Short(Number(player, path));
        var name = Text("Name");

        var identity = new StackPanel
        {
            Spacing = 4, MinWidth = 180, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0),
            Children =
            {
                new TextBlock { Text = name, FontSize = 28, FontWeight = FontWeight.Bold },
                new TextBlock { Text = Text("Id"), FontSize = 11, Foreground = Muted },
                Pair("Guilde", Text("GuildName")), Pair("Alliance", Text("AllianceName"))
            }
        };

        // Équipement en ligne ; il passe à la ligne si la fenêtre est étroite.
        var gear = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        if (look.Equipment is { } equipment)
        {
            foreach (var (slot, label) in Slots)
                if (equipment.TryGetProperty(slot, out var item) && item.ValueKind == JsonValueKind.Object)
                    gear.Children.Add(Item(label, item));
        }
        var worn = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Spacing = 4,
            Children =
            {
                gear,
                new TextBlock
                {
                    Text = look.Seen is { } date ? $"Équipement porté le {date:dd/MM/yyyy}" : "Aucun équipement dans les kills et morts récents",
                    FontSize = 11, Foreground = Muted, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center
                }
            }
        };

        var api = new Border
        {
            BorderBrush = Blue, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Background = Brush.Parse("#1B2B3A"), Padding = new Thickness(10, 8), Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = "ⓘ API", FontWeight = FontWeight.Bold, Foreground = Blue },
                    new TextBlock { Text = "Données des serveurs Albion Online" },
                    new TextBlock { Text = "Serveur " + server, FontSize = 12, Foreground = Muted }
                }
            }
        };

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
        Control[] parts = [Avatar(name, look), identity, worn, api];
        for (var i = 0; i < parts.Length; i++)
        {
            Grid.SetColumn(parts[i], i);
            header.Children.Add(parts[i]);
        }
        page.Children.Add(Box(header));

        page.Children.Add(Columns("*,*,*,*,*",
            Tile("Renommée de kill", "fame", Big("KillFame")),
            Tile("Renommée de mort", "fame", Big("DeathFame")),
            Tile("PvE", "fame", Big("LifetimeStatistics.PvE.Total")),
            Tile("Récolte", "pickaxe", Big("LifetimeStatistics.Gathering.All.Total")),
            Tile("Ligue de Cristal", null, Big("LifetimeStatistics.CrystalLeague"))));

        page.Children.Add(Columns("*,*",
            Section("PvP",
                Row("Renommée de kill", Big("KillFame")), Row("Renommée de mort", Big("DeathFame")),
                Row("Ratio de renommée", Number(player, "FameRatio").ToString("N2")),
                Row("Total de joueurs tués", Short(Number(found, "totalKills"))),
                Row("Tués en GvG", Short(Number(found, "gvgKills"))),
                Row("GvG gagnés", Short(Number(found, "gvgWon")))),
            Section("PvE",
                Row("Continent Royal", Big("LifetimeStatistics.PvE.Royal")),
                Row("Terres Sauvages", Big("LifetimeStatistics.PvE.Outlands")),
                Row("Hellgate", Big("LifetimeStatistics.PvE.Hellgate")),
                Row("Total", Big("LifetimeStatistics.PvE.Total")))));

        var gathering = new List<Control> { Row("", "Continent Royal", "Terres Sauvages", "Total") };
        foreach (var (label, key) in new[] { ("Fibre", "Fiber"), ("Peau", "Hide"), ("Minerai", "Ore"), ("Pierre", "Rock"), ("Bois", "Wood") })
        {
            var root = $"LifetimeStatistics.Gathering.{key}.";
            gathering.Add(Row(label, Big(root + "Royal"), Big(root + "Outlands"), Big(root + "Total")));
        }
        page.Children.Add(Columns("2*,*",
            Section("Récolte", [.. gathering]),
            Section("API",
                Row("Avatar", look.Avatar), Row("Bordure", look.Ring), Row("Serveur", server),
                Row("Dernière mise à jour", DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss")))));
    }

    private static double Number(JsonElement element, string path)
    {
        foreach (var part in path.Split('.'))
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(part, out element)) return 0;
        return element.ValueKind == JsonValueKind.Number ? element.GetDouble() : 0;
    }

    private static string Short(double value) =>
        value >= 1e9 ? $"{value / 1e9:N2}B" : value >= 1e6 ? $"{value / 1e6:N2}M" : value >= 1e3 ? $"{value / 1e3:N2}K" : $"{value:N0}";

    // Une icône d'objet avec sa fiche au survol.
    private static Control Item(string slot, JsonElement item)
    {
        var type = PlayerApi.Read(item, "Type");
        var tip = new StackPanel { Spacing = 2, MinWidth = 220 };
        var cell = new Border
        {
            Background = Brushes.Transparent, Margin = new Thickness(0, 0, 4, 4), Child = Icons.ForName(type, 64)
        };
        ToolTip.SetTip(cell, tip);
        ToolTip.SetShowDelay(cell, 150);
        _ = DescribeAsync(tip, slot, type, (int)Number(item, "Quality"), (int)Number(item, "Count"));
        return cell;
    }

    private static async Task DescribeAsync(StackPanel tip, string slot, string type, int quality, int count)
    {
        void Add(string text, bool bold = false) => tip.Children.Add(new TextBlock
        {
            Text = text, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal
        });

        var loading = new TextBlock { Text = "Chargement de la fiche..." };
        Add(type, true);
        Add(slot);
        tip.Children.Add(loading);
        try
        {
            await ItemNames.LoadedAsync();
            ((TextBlock)tip.Children[0]).Text = ItemNames.Get(type);

            var data = await ItemData.SharedAsync();
            tip.Children.Remove(loading);
            // Qualité : 1 à 5, avec son bonus de puissance d'objet.
            string[] qualities = ["Normale", "Bonne", "Remarquable", "Excellente", "Chef-d'œuvre"];
            int[] bonus = [0, 20, 40, 60, 100];
            var grade = Math.Clamp(quality - 1, 0, 4);
            if (count > 1) Add($"Quantité : {count}");
            if (data.Item(type) is not { } raw) return;

            var level = type.Split('@') is [_, var enchant] && int.TryParse(enchant, out var n) ? n : 0;
            var power = ItemData.Power(raw, level);
            if (power > 0)
            {
                Add($"Qualité : {qualities[grade]}");
                Add($"Puissance d'objet : {power + bonus[grade]:N0} (sans spécialisation)");
            }
            if (ItemData.Num(raw, "@attackdamage") is > 0 and var damage) Add($"Dégâts d'auto-attaque : {damage:0}");
            if (ItemData.Num(raw, "@attackspeed") is > 0 and var speed) Add($"Vitesse d'auto-attaque : {speed:0.00}/s");
            if (ItemData.Num(raw, "@attackrange") is > 0 and var range) Add($"Portée d'attaque : {range:0.0} m");
            if (ItemData.Num(raw, "@hitpointsregenerationbonus") is > 0 and var regen) Add($"Régén. de santé bonus : +{regen:0.00}/s");
            if (ItemData.Num(raw, "@weight") is > 0 and var weight) Add($"Poids : {weight:0.##} kg");
        }
        catch (Exception e)
        {
            loading.Text = "Fiche indisponible : " + e.Message;
        }
    }

    private static Border Box(Control child) => new()
    {
        Child = child, Background = Brush.Parse("#181E24"), BorderBrush = Brush.Parse("#323B44"),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(14)
    };

    private static Grid Columns(string widths, params Control[] children)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(widths), ColumnSpacing = 8 };
        for (var i = 0; i < children.Length; i++)
        {
            Grid.SetColumn(children[i], i);
            grid.Children.Add(children[i]);
        }
        return grid;
    }

    private static Control Tile(string label, string? icon, string value)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (icon is not null) line.Children.Add(new Image { Width = 24, Height = 24, Source = MeterWindow.Asset(icon) });
        line.Children.Add(new TextBlock { Text = value, FontSize = 22, FontWeight = FontWeight.Bold });
        return Box(new StackPanel { Spacing = 8, Children = { new TextBlock { Text = label, Foreground = Muted }, line } });
    }

    private static Control Section(string title, params Control[] rows)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.Bold });
        panel.Children.AddRange(rows);
        return Box(panel);
    }

    private static Control Row(string label, params string[] values)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        grid.Children.Add(new TextBlock { Text = label, Foreground = Muted });
        for (var i = 0; i < values.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(values.Length > 1 ? new GridLength(130) : GridLength.Auto));
            var text = new TextBlock { Text = values[i], HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(text, i + 1);
            grid.Children.Add(text);
        }
        return grid;
    }

    private static Control Pair(string label, string value) => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Children = { new TextBlock { Text = label, Width = 70, Foreground = Muted }, new TextBlock { Text = value } }
    };

    // Initiale du pseudo tant que l'image manque, puis portrait et cadre par-dessus.
    private static Control Avatar(string name, PlayerLook look)
    {
        var initial = new TextBlock
        {
            Text = name[..1].ToUpperInvariant(), FontSize = 36, FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var portrait = new Image();
        var ring = new Image();
        // L'API ne donne pas le sexe du personnage : variante masculine par défaut.
        var file = look.Avatar.StartsWith("HUMAN_") ? look.Avatar : "HUMAN_MALE_" + look.Avatar;
        if (look.Avatar != "-") _ = ShowAsync(portrait, "avatars/" + file, initial);
        if (look.Ring != "-") _ = ShowAsync(ring, "avatar-rings/" + look.Ring, null);
        return new Panel { Width = 96, Height = 96, Children = { initial, portrait, ring } };
    }

    private static async Task ShowAsync(Image image, string path, Control? placeholder)
    {
        var file = Path.Combine(Folder, Path.GetFileName(path) + ".png");
        try
        {
            if (!File.Exists(file))
            {
                var bytes = await Client.GetByteArrayAsync(AvatarSite + path + ".png");
                Directory.CreateDirectory(Folder);
                await File.WriteAllBytesAsync(file, bytes);
            }
            image.Source = new Bitmap(file);
            if (placeholder is not null) placeholder.IsVisible = false;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Avatar {path} : {e.Message}");
            try { File.Delete(file); } catch (IOException) { }
        }
    }
}
