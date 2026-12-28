using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

internal sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MeterWindow(Program.Meter);
        base.OnFrameworkInitializationCompleted();
    }
}

internal sealed class MeterWindow : Window
{
    private static readonly (string Label, string Key)[] ResourceTypes =
        [("Bois", "_WOOD"), ("Pierre", "_ROCK"), ("Minerai", "_ORE"), ("Peau", "_HIDE"), ("Fibre", "_FIBER")];

    private readonly DamageMeter _meter;
    private readonly DateTime _opened = DateTime.Now;
    private readonly TextBlock _name = new() { FontSize = 14, Foreground = Muted };
    private readonly TextBlock _clock = new() { FontSize = 14, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly WrapPanel _gains = new();
    private static readonly IBrush Accent = Brush.Parse("#3AA6E8");
    private static readonly IBrush Muted = Brush.Parse("#A2AFBA");
    private static readonly IBrush Surface = Brush.Parse("#181E24");
    private static readonly IBrush Line1 = Brush.Parse("#323B44");
    private readonly StackPanel _damage = new() { Spacing = 6 };
    private readonly StackPanel _loot = new() { Spacing = 4 };
    private readonly StackPanel _gather = new() { Spacing = 6 };
    private int _seconds;

    public MeterWindow(DamageMeter meter)
    {
        _meter = meter;
        Title = "AlbionOnline - Statistics Analysis Tool";
        Width = 1280;
        Height = 760;
        Background = Brush.Parse("#1D2329");
        Resources["TabItemHeaderSelectedPipeFill"] = Accent;
        Styles.Add(new Style(x => x.OfType<TabItem>())
        {
            Setters =
            {
                new Setter(TemplatedControl.FontSizeProperty, 15.0),
                new Setter(Layoutable.MinHeightProperty, 40.0)
            }
        });

        _ = Task.Run(ItemNames.LoadAsync);
        var status = new TextBlock
        {
            Text = Capture.Start(meter) ?? "Capture active.", Foreground = Brush.Parse("#E8B23A"),
            HorizontalAlignment = HorizontalAlignment.Right, TextWrapping = TextWrapping.Wrap, MaxWidth = 500
        };

        var reset = new Button { Content = "Réinitialiser dégâts et soins" };
        reset.Click += (_, _) => meter.Reset();
        var party = new CheckBox { Content = "Mon groupe seulement", IsChecked = meter.PartyOnly };
        party.IsCheckedChanged += (_, _) => meter.PartyOnly = party.IsChecked == true;
        var clear = new Button { Content = "Vider le loot" };
        clear.Click += (_, _) => meter.ClearLoot();

        var menu = new TabControl
        {
            TabStripPlacement = Dock.Left,
            Items =
            {
                Page("Tableau de bord", Dashboard()),
                Soon("Recherche d'objet"),
                Tab("Traqueur de butin", clear, _loot),
                Soon("Donjons"),
                Tab("Compteur de dégâts", party, reset, _damage),
                Soon("Supervision des transactions"),
                Tab("Récolte", _gather),
                Soon("Fabrication"),
                Soon("Groupe"),
                Soon("Guilde"),
                Soon("Historique de stockage"),
                Soon("Historique des cartes"),
                Tab("Information du joueur", CompareTab())
            }
        };

        var title = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "AlbionOnline - STATISTICS ANALYSIS TOOL", FontSize = 20, FontWeight = FontWeight.Bold },
                _name
            }
        };
        var state = new StackPanel { Children = { status, _clock } };
        Grid.SetColumn(state, 1);
        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 8),
            Children = { title, state }
        };
        DockPanel.SetDock(header, Dock.Top);
        Content = new DockPanel { Children = { header, menu } };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        Closing += (_, _) => meter.Save();
        Refresh();
    }

    private void Refresh()
    {
        _meter.Tick();
        if (++_seconds % 10 == 0) _meter.Save();

        _name.Text = _meter.Self is { Length: > 0 } self ? self : "Change de zone pour t'identifier";
        _clock.Text = (DateTime.Now - _opened).ToString(@"hh\:mm\:ss");
        var (fame, famePerHour, silver, silverPerHour) = _meter.Gains();
        var credits = _meter.Credits();
        var challenge = _meter.Challenge();
        _gains.Children.Clear();
        _gains.Children.Add(Card("Renommée", "fame", fame, famePerHour));
        _gains.Children.Add(Card("Re-Spécialisation", "respec", credits.Total, credits.PerHour));
        _gains.Children.Add(Card("Argent", "silver", silver, silverPerHour));
        _gains.Children.Add(Card("Points de Défi", "icon_daily_season_points", challenge.Total, challenge.PerHour));

        _damage.Children.Clear();
        _damage.Children.Add(Line(true, "Joueur", "Dégâts", "DPS", "Soins"));
        foreach (var r in _meter.Snapshot())
            _damage.Children.Add(Line(false, r.Name, $"{r.Damage:N0}", $"{r.Dps:N0}", $"{r.Heal:N0}"));

        _loot.Children.Clear();
        foreach (var l in _meter.Loot())
            _loot.Children.Add(WithIcon(l.Item, Line(false, $"{l.Looter} : {l.Quantity} × {ItemNames.Get(l.Item)}")));

        _gather.Children.Clear();
        _gather.Children.Add(Line(true, "Ressource", "Quantité", "Coups"));
        var all = _meter.Gathered();
        foreach (var (label, key) in ResourceTypes)
        {
            var found = all.Where(x => ItemNames.Unique(x.Item).Contains(key)).ToList();
            _gather.Children.Add(Line(true, label, $"{found.Sum(x => x.Quantity):N0}", $"{found.Sum(x => x.Hits):N0}"));
            foreach (var x in found)
                _gather.Children.Add(WithIcon(x.Item, Line(false, ItemNames.Get(x.Item), $"{x.Quantity:N0}", $"{x.Hits:N0}")));
        }
    }

    private Control CompareTab()
    {
        var first = new TextBox { Watermark = "Pseudo 1", Text = _meter.Self, Width = 180 };
        var second = new TextBox { Watermark = "Pseudo 2 (pour comparer)", Width = 200 };
        var server = new ComboBox { ItemsSource = PlayerApi.Servers, SelectedIndex = 0 };
        var search = new Button { Content = "Rechercher" };
        var result = new StackPanel { Spacing = 6 };

        search.Click += async (_, _) =>
        {
            var names = new[] { first.Text?.Trim(), second.Text?.Trim() }.OfType<string>().Where(n => n.Length > 0).ToArray();
            if (names.Length == 0) return;
            search.IsEnabled = false;
            result.Children.Clear();
            result.Children.Add(new TextBlock { Text = "Recherche..." });
            try
            {
                var players = await Task.WhenAll(names.Select(n => PlayerApi.FindAsync(server.SelectedIndex, n)));
                result.Children.Clear();
                result.Children.Add(Line(true, ["", .. names]));
                foreach (var (label, path) in PlayerApi.Fields)
                    result.Children.Add(Line(false, [label, .. players.Select(p => PlayerApi.Read(p, path))]));
            }
            catch (Exception e)
            {
                result.Children.Clear();
                result.Children.Add(new TextBlock { Text = "Erreur : " + e.Message, TextWrapping = TextWrapping.Wrap });
            }
            search.IsEnabled = true;
        };

        var bar = new WrapPanel { Children = { first, second, server, search } };
        return new StackPanel { Spacing = 10, Children = { bar, result } };
    }

    private static Control WithIcon(int item, Grid line)
    {
        var icon = Icons.For(item);
        icon.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(icon, Dock.Left);
        line.VerticalAlignment = VerticalAlignment.Center;
        return new DockPanel { Children = { icon, line } };
    }

    private Control Dashboard()
    {
        static Control Filter(string label, string value, double width) => new StackPanel
        {
            Margin = new Thickness(0, 0, 16, 0), Spacing = 4,
            Children =
            {
                new TextBlock { Text = label, FontSize = 13 },
                new ComboBox { ItemsSource = new[] { value }, SelectedIndex = 0, Width = width, IsEnabled = false }
            }
        };

        var filters = Box(new WrapPanel
        {
            Children =
            {
                Filter("Période", "365 Jours", 160),
                Filter("Sommaire", "Tout le contenu", 180),
                Filter("Session", "Toutes les Sessions", 260),
                new CheckBox { Content = "Réinitialiser la session lors d'un changement de map", IsEnabled = false, VerticalAlignment = VerticalAlignment.Bottom },
                new Button { Content = "Réinitialiser la session", IsEnabled = false, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 0, 0) }
            }
        });

        var tabs = new TabControl
        {
            Items =
            {
                Tab("Tableau de bord", _gains),
                Soon("Butin"),
                Soon("Combat"),
                Soon("Economie"),
                Soon("Mobs")
            }
        };

        DockPanel.SetDock(filters, Dock.Top);
        return new DockPanel { Margin = new Thickness(12, 0), Children = { filters, tabs } };
    }

    private static Border Box(Control child) => new()
    {
        Child = child, Background = Surface, BorderBrush = Line1, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6), Padding = new Thickness(12), Margin = new Thickness(0, 0, 6, 8)
    };

    private static Control Card(string label, string icon, double total, double perHour)
    {
        static string Short(double v) => v >= 1_000_000 ? $"{v / 1_000_000:0.##}M" : v >= 1000 ? $"{v / 1000:0.##}K" : $"{v:0}";
        var image = new Image
        {
            Width = 28, Height = 28, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top,
            Source = new Bitmap(AssetLoader.Open(new Uri($"avares://StatisticsAnalysisTool.Linux/Icons/{icon}.png")))
        };
        var text = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = label, FontSize = 13 },
                new TextBlock { Text = Short(total), FontSize = 26, FontWeight = FontWeight.Bold },
                new TextBlock { Text = $"{Short(perHour)} /h", FontSize = 14, Foreground = Muted }
            }
        };
        var box = Box(new StackPanel { Orientation = Orientation.Horizontal, Children = { image, text } });
        box.Width = 240;
        return box;
    }

    private static TabItem Page(string header, Control content) => new() { Header = header, Content = content };

    private static TabItem Soon(string header) =>
        Tab(header, new TextBlock { Text = "Pas encore porté.", Foreground = Muted });

    private static TabItem Tab(string header, params Control[] controls)
    {
        var panel = new StackPanel { Margin = new Thickness(12), Spacing = 10 };
        panel.Children.AddRange(controls);
        return new TabItem { Header = header, Content = new ScrollViewer { Content = panel } };
    }

    private static Grid Line(bool bold, params string[] values)
    {
        var grid = new Grid();
        for (var i = 0; i < values.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(i == 0 ? 2 : 1, GridUnitType.Star));
            var text = new TextBlock { Text = values[i], FontWeight = bold ? FontWeight.Bold : FontWeight.Normal };
            Grid.SetColumn(text, i);
            grid.Children.Add(text);
        }
        return grid;
    }
}
