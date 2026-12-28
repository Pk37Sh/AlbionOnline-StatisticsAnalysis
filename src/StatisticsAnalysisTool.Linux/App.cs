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
    private readonly TextBlock _name = new() { FontSize = 20, FontWeight = FontWeight.Bold };
    private readonly UniformGrid _gains = new() { Columns = 4 };
    private static readonly IBrush Accent = Brush.Parse("#2080C0");
    private readonly StackPanel _damage = new() { Spacing = 6 };
    private readonly StackPanel _loot = new() { Spacing = 4 };
    private readonly StackPanel _gather = new() { Spacing = 6 };
    private int _seconds;

    public MeterWindow(DamageMeter meter)
    {
        _meter = meter;
        Title = "Albion Stats";
        Width = 860;
        Background = Brush.Parse("#1F2127");
        Height = 620;

        _ = Task.Run(ItemNames.LoadAsync);
        var status = new TextBlock { Text = Capture.Start(meter) ?? "Capture active.", Opacity = 0.6 };

        var reset = new Button { Content = "Réinitialiser dégâts et soins" };
        reset.Click += (_, _) => meter.Reset();
        var party = new CheckBox { Content = "Mon groupe seulement", IsChecked = meter.PartyOnly };
        party.IsCheckedChanged += (_, _) => meter.PartyOnly = party.IsChecked == true;
        var clear = new Button { Content = "Vider le loot" };
        clear.Click += (_, _) => meter.ClearLoot();

        Content = new TabControl
        {
            TabStripPlacement = Dock.Left,
            Items =
            {
                Tab("Accueil", status, _name, _gains, party, reset, _damage),
                Tab("Stats joueurs", CompareTab()),
                Tab("Loot", clear, _loot),
                Tab("Récolte", _gather)
            }
        };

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
        var (fame, famePerHour, silver, silverPerHour) = _meter.Gains();
        var credits = _meter.Credits();
        var challenge = _meter.Challenge();
        _gains.Children.Clear();
        _gains.Children.Add(Card("Fame", "fame", fame, famePerHour));
        _gains.Children.Add(Card("Silver", "silver", silver, silverPerHour));
        _gains.Children.Add(Card("Crédits de renommée", "respec", credits.Total, credits.PerHour));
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

    private static Control Card(string label, string icon, double total, double perHour)
    {
        TextBlock Text(string value, double size, IBrush? brush = null) => new()
        {
            Text = value, FontSize = size, Foreground = brush ?? Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap
        };
        return new Border
        {
            Margin = new Thickness(4), Padding = new Thickness(8), CornerRadius = new CornerRadius(6),
            Background = Brush.Parse("#2A2D35"),
            Child = new StackPanel
            {
                Children =
                {
                    new Image
                    {
                        Width = 36, Height = 36,
                        Source = new Bitmap(AssetLoader.Open(new Uri($"avares://StatisticsAnalysisTool.Linux/Icons/{icon}.png")))
                    },
                    Text($"{total:N0}", 22),
                    Text($"{perHour:N0} /h", 14, Accent), Text(label, 12, Brushes.Gray)
                }
            }
        };
    }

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
