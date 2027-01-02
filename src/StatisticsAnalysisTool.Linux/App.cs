using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;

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

    private static readonly (string Label, TimeSpan Span)[] Periods =
    [
        ("10 Minutes", TimeSpan.FromMinutes(10)), ("30 Minutes", TimeSpan.FromMinutes(30)),
        ("60 dernières minutes", TimeSpan.FromMinutes(60)),
        ("1 Heure", TimeSpan.FromHours(1)), ("3 Heures", TimeSpan.FromHours(3)),
        ("12 Heures", TimeSpan.FromHours(12)), ("24 Heures", TimeSpan.FromHours(24)),
        ("3 Jours", TimeSpan.FromDays(3)), ("7 Jours", TimeSpan.FromDays(7)),
        ("30 Jours", TimeSpan.FromDays(30)), ("365 Jours", TimeSpan.FromDays(365))
    ];

    private static readonly (string Name, string Key)[] Factions =
    [
        ("Caerleon", "caerleon"), ("Fort Sterling", "fortsterling"), ("Thetford", "thetford"),
        ("Lymhurst", "lymhurst"), ("Bridgewatch", "bridgewatch"), ("Martlock", "martlock")
    ];

    private static readonly Dictionary<string, Bitmap> Bitmaps = new();
    private readonly ComboBox _faction = new() { ItemsSource = Factions.Select(f => f.Name).ToArray(), Width = 200 };
    private readonly Image _seal = new() { Width = 64, Height = 64, Margin = new Thickness(0, 0, 12, 0) };
    private readonly WrapPanel _factionCards = new();
    private bool _choosingFaction, _factionChosen;
    private static readonly string[] ChestContents =
    [
        Contents.Solo, Contents.Group, Contents.Avalon, "Donjons statiques", "Ancient Lands",
        "Routes avaloniennes", "Monde Ouvert", "Hellgate", "Donjon corrompu"
    ];
    private static readonly string[] ChestIcons = ["chest_green", "chest_blue", "chest_purple", "chest_gold"];

    private readonly UniformGrid _chestGrid = new() { Columns = 3 };
    private readonly HistoryChart _history = new();
    private readonly LootPanel _lootStats = new();
    private readonly CombatPanel _combat = new();
    private readonly EconomyPanel _economy = new();
    private readonly DungeonPanel _dungeons = new();
    private readonly SearchPanel _itemSearch = new();
    private readonly TradePanel _tradePanel = new();
    private readonly GatherPanel _gathering = new();
    private readonly MobPanel _mobStats = new();
    private readonly DamageMeter _meter;
    private readonly ComboBox _period = new() { ItemsSource = Periods.Select(p => p.Label).ToArray(), SelectedIndex = 10, Width = 170 };
    private readonly ComboBox _sessions = new() { Width = 270 };
    private List<(long Key, string Label)> _sessionList = new();
    private readonly StackPanel _status = new();
    private readonly ComboBox _content = new()
    {
        ItemsSource = Contents.All.Select(c => c.Name).Prepend("Tout le contenu").ToArray(), SelectedIndex = 0, Width = 180
    };
    private readonly Grid _sources = new() { ColumnDefinitions = new ColumnDefinitions("*,*"), Margin = new Thickness(0, 8, 0, 0) };
    private string? _captureError;
    private long? _sessionFilter; // null = toutes les sessions
    private bool _listing;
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
        _ = Task.Run(Contents.LoadAsync);
        _ = Task.Run(MobData.LoadAsync);
        _captureError = Capture.Start(meter);
        Icon = new WindowIcon(Asset("sat-icon"));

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
                new TabItem { Header = "Recherche d'objet", Content = _itemSearch },
                Tab("Traqueur de butin", clear, _loot),
                Tab("Donjons", _dungeons),
                Tab("Compteur de dégâts", party, reset, _damage),
                new TabItem { Header = "Supervision des transactions", Content = _tradePanel },
                Tab("Récolte", _gathering),
                Soon("Fabrication"),
                Soon("Groupe"),
                Soon("Guilde"),
                Soon("Historique de stockage"),
                Soon("Historique des cartes"),
                Tab("Information du joueur", CompareTab())
            }
        };

        var titleText = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "AlbionOnline - STATISTICS ANALYSIS TOOL", FontSize = 20, FontWeight = FontWeight.Bold },
                _name
            }
        };
        var title = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new Image { Width = 40, Height = 40, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top, Source = Asset("sat-icon") },
                titleText
            }
        };
        var state = new StackPanel { Children = { _status, _clock } };
        Grid.SetColumn(state, 1);
        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 8),
            Children = { title, state }
        };
        DockPanel.SetDock(header, Dock.Top);
        Content = new Panel
        {
            Children =
            {
                new Image { Source = Asset("bg01"), Width = 960, Height = 398, Opacity = .2, Stretch = Stretch.UniformToFill,
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false },
                new DockPanel { Children = { header, menu } }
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
        _clock.Text = (DateTime.Now - _opened).ToString(@"hh\:mm\:ss");
        RefreshStatus();
        RefreshSessions();
        _dungeons.Update(_meter);
        _itemSearch.Update(_meter);
        _tradePanel.Update(_meter);
        _gathering.Update(_meter);
        RefreshCards();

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
                var looks = await Task.WhenAll(players.Select(p => PlayerApi.LookAsync(server.SelectedIndex, p)));
                result.Children.Clear();
                var cards = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
                for (var i = 0; i < players.Length; i++)
                {
                    var card = PlayerCard.Create(players[i], looks[i]);
                    Grid.SetColumn(card, i);
                    cards.Children.Add(card);
                }
                result.Children.Add(cards);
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

    internal static Bitmap Asset(string name) =>
        Bitmaps.TryGetValue(name, out var cached)
            ? cached
            : Bitmaps[name] = new(AssetLoader.Open(new Uri($"avares://StatisticsAnalysisTool.Linux/Icons/{name}.png")));

    private void RefreshStatus()
    {
        _status.Children.Clear();
        _status.Children.Add(new TextBlock { Text = "STATUT", FontSize = 12, FontWeight = FontWeight.Bold });
        void Add(bool ok, string text) => _status.Children.Add(new TextBlock
        {
            Text = "● " + text, FontSize = 12, FontWeight = FontWeight.Bold,
            Foreground = Brush.Parse(ok ? "#4CC76A" : "#E8B23A"), TextWrapping = TextWrapping.Wrap, MaxWidth = 400
        });

        if (_captureError is not null) Add(false, _captureError);
        Add(_meter.GameData, _meter.GameData ? "Données de jeu détectées" : "En attente des données de jeu");
        Add(_meter.Server is not null, _meter.Server is { } server ? $"Serveur {server}" : "Serveur non détecté");
        Add(_meter.CharacterSeen, _meter.CharacterSeen ? $"Personnage {_meter.Self}" : "Personnage non détecté");
        Add(_meter.LocationSeen, _meter.LocationSeen ? "Emplacement détecté" : "Emplacement non détecté");
    }

    private sealed record SessionItem(long? Key, string Label);

    private void RefreshSessions()
    {
        var sessions = _meter.Sessions();
        if (_sessions.ItemsSource is not null && sessions.SequenceEqual(_sessionList)) return;
        _listing = true;
        _sessionList = sessions;
        var items = sessions.Select(s => new SessionItem(s.Key, s.Label))
            .Prepend(new SessionItem(null, "Toutes les Sessions"))
            .ToList();
        _sessions.ItemsSource = items;
        var index = items.FindIndex(i => i.Key == _sessionFilter);
        if (index < 0) _sessionFilter = null;
        _sessions.SelectedIndex = Math.Max(0, index);
        _listing = false;
    }

    // Une ligne du menu Session : libellé et croix de suppression (deux clics).
    private Control SessionRow(SessionItem? item)
    {
        var row = new DockPanel();
        if (item is null) return row;
        if (item.Key is { } key)
        {
            var delete = new Button { Content = "❌", Background = Brushes.Transparent, Padding = new Thickness(6, 0) };
            DockPanel.SetDock(delete, Dock.Right);
            // La croix n'apparaît que dans la liste ouverte.
            delete.AttachedToVisualTree += (_, _) => delete.IsVisible = delete.FindAncestorOfType<ComboBoxItem>() is not null;
            delete.Click += (_, _) =>
            {
                if (delete.Content is "❌")
                {
                    delete.Content = "Supprimer ?";
                    return;
                }
                _sessions.IsDropDownOpen = false;
                Dispatcher.UIThread.Post(() =>
                {
                    _meter.DeleteSession(key);
                    RefreshSessions();
                    RefreshCards();
                });
            };
            row.Children.Add(delete);
        }
        row.Children.Add(new TextBlock { Text = item.Label, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private void RefreshCards()
    {
        var period = Periods[Math.Max(0, _period.SelectedIndex)].Span;
        var content = _content.SelectedIndex > 0 ? Contents.All[_content.SelectedIndex - 1].Name : null;
        var totals = _meter.Totals(period, _sessionFilter, content);

        _sources.Children.Clear();
        var fameBox = SourceBox("Principales sources de Fame", "Renommée totale", _meter.Sources("fame", period, _sessionFilter, content));
        var silverBox = SourceBox("Principales sources de Silver", "Argent total", _meter.Sources("silver", period, _sessionFilter, content));
        Grid.SetColumn(silverBox, 1);
        _sources.Children.Add(fameBox);
        _sources.Children.Add(silverBox);

        RefreshChests(_meter.ByContent(period, _sessionFilter, content));
        _history.Update(_meter.Daily(period, _sessionFilter, content), period);
        var time = TimeSpan.FromSeconds(totals.GetValueOrDefault("time"));
        var hours = Math.Max(1.0 / 60, time.TotalHours);
        _lootStats.Update(_meter.Looted(period, _sessionFilter, content), _meter.Maps(period, _sessionFilter, content), hours);
        _combat.Update(_meter.Fights(period, _sessionFilter, content), totals.GetValueOrDefault("corpse"), _meter.Self, _meter.Server);
        var (sessions, highestRepair) = _meter.Spending(period, _sessionFilter, content);
        _economy.Update(totals, sessions, highestRepair);
        _mobStats.Update(_meter.Kills(period, _sessionFilter, content), hours);
        Control Gain(string label, string icon, string kind) =>
            Card(label, icon, totals.GetValueOrDefault(kind), totals.GetValueOrDefault(kind) / hours);

        _gains.Children.Clear();
        _gains.Children.Add(Gain("Renommée", "fame", "fame"));
        _gains.Children.Add(Gain("Re-Spécialisation", "respec", "respec"));
        _gains.Children.Add(Gain("Argent", "silver", "silver"));
        _gains.Children.Add(Gain("Force", "might", "might"));
        _gains.Children.Add(Gain("Faveur", "favor", "favor"));
        _gains.Children.Add(Gain("Points de Défi", "icon_daily_season_points", "challenge"));

        var duration = Box(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "Durée de la Session", FontSize = 13 },
                new TextBlock { Text = $"{(int)time.TotalHours}h {time.Minutes}m", FontSize = 26, FontWeight = FontWeight.Bold }
            }
        });
        duration.Width = 240;
        _gains.Children.Add(duration);

        // Tant que rien n'est choisi, on montre la faction qui a rapporté le plus.
        if (!_factionChosen)
        {
            var best = Factions.Select((f, i) => (i, Total: totals.GetValueOrDefault("coin:" + f.Key) + totals.GetValueOrDefault("standing:" + f.Key)))
                .OrderByDescending(x => x.Total).First();
            _choosingFaction = true;
            _faction.SelectedIndex = best.Total > 0 ? best.i : 3; // Lymhurst par défaut
            _choosingFaction = false;
        }

        var city = Factions[Math.Max(0, _faction.SelectedIndex)].Key;
        _seal.Source = Asset("seal_" + city);
        _factionCards.Children.Clear();
        _factionCards.Children.Add(Gain("Points de Faction", "factioncoin_" + city, "coin:" + city));
        _factionCards.Children.Add(Gain("Réputation de faction", "factionflag_" + city, "standing:" + city));
    }

    private static Border SourceBox(string title, string totalLabel, List<(string Content, double Total)> sources)
    {
        var total = sources.Sum(s => s.Total);
        var top = sources.Count > 0 ? sources[0].Total : 1;
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.Bold });
        static Control Row(string left, string right, double size)
        {
            var value = new TextBlock { Text = right, FontSize = size, FontWeight = FontWeight.Bold };
            DockPanel.SetDock(value, Dock.Right);
            return new DockPanel { Children = { value, new TextBlock { Text = left, FontSize = 13 } } };
        }

        foreach (var (name, amount) in sources.Take(6))
        {
            var color = Contents.All.FirstOrDefault(c => c.Name == name).Color ?? "#8A949E";
            panel.Children.Add(Row(name, $"{Short(amount)} ({amount / total:P1})", 13));
            panel.Children.Add(new ProgressBar
            {
                Maximum = top, Value = amount, Height = 5, MinHeight = 5, MinWidth = 0, Foreground = Brush.Parse(color)
            });
        }
        panel.Children.Add(Row(totalLabel, Short(total), 18));
        return Box(panel);
    }

    private static string Short(double v) => v >= 1_000_000 ? $"{v / 1_000_000:0.##}M" : v >= 1000 ? $"{v / 1000:0.##}K" : $"{v:0}";

    private void RefreshChests(Dictionary<(string Content, string Kind), double> counts)
    {
        _chestGrid.Children.Clear();
        foreach (var name in ChestContents)
        {
            var rarities = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
            double total = 0;
            for (var r = 0; r < 4; r++)
            {
                var count = counts.GetValueOrDefault((name, "chest:" + r));
                total += count;
                rarities.Children.Add(new StackPanel
                {
                    Children =
                    {
                        new Image { Width = 28, Height = 28, Source = Asset(ChestIcons[r]) },
                        new TextBlock { Text = $"{count:0}", HorizontalAlignment = HorizontalAlignment.Center }
                    }
                });
            }

            var visits = counts.GetValueOrDefault((name, "visit"));
            _chestGrid.Children.Add(Box(new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 8,
                        Children =
                        {
                            new Image { Width = 22, Height = 22, Source = Asset(name == "Monde Ouvert" ? "openworld_chests" : Contents.Icon(name)) },
                            new TextBlock { Text = name, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center }
                        }
                    },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 20,
                        Children = { new TextBlock { Text = $"{total:0}", FontSize = 26, FontWeight = FontWeight.Bold }, rarities }
                    },
                    new TextBlock { Text = $"En moyenne / Cartes {(visits > 0 ? total / visits : 0):0.00}", FontSize = 12, Foreground = Muted }
                }
            }));
        }
    }

    private Control Dashboard()
    {
        static Control Filter(string label, Control control) => new StackPanel
        {
            Margin = new Thickness(0, 0, 16, 0), Spacing = 4,
            Children = { new TextBlock { Text = label, FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxWidth = control.Width }, control }
        };

        _sessions.ItemTemplate = new FuncDataTemplate<SessionItem>((item, _) => SessionRow(item));
        _period.SelectionChanged += (_, _) => RefreshCards();
        _content.SelectionChanged += (_, _) => RefreshCards();
        _sessions.SelectionChanged += (_, _) =>
        {
            if (_listing || _sessions.SelectedIndex < 0) return;
            _sessionFilter = (_sessions.SelectedItem as SessionItem)?.Key;
            RefreshCards();
        };
        var onMapChange = new CheckBox { Width = 170 };
        onMapChange.IsCheckedChanged += (_, _) => _meter.ResetOnMapChange = onMapChange.IsChecked == true;
        var newSession = new Button { Content = "Réinitialiser", VerticalAlignment = VerticalAlignment.Bottom };
        newSession.Click += (_, _) =>
        {
            _meter.NewSession();
            RefreshCards();
        };

        var filters = Box(new WrapPanel
        {
            Children =
            {
                Filter("Période", _period),
                Filter("Sommaire", _content),
                Filter("Session", _sessions),
                Filter("Réinitialiser la session lors d'un changement de map", onMapChange),
                newSession
            }
        });

        _faction.SelectionChanged += (_, _) =>
        {
            if (_choosingFaction) return;
            _factionChosen = true;
            RefreshCards();
        };
        var choice = Filter("Faction", _faction);
        DockPanel.SetDock(_seal, Dock.Left);
        DockPanel.SetDock(choice, Dock.Right);
        var faction = Box(new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Faction", FontSize = 16, FontWeight = FontWeight.Bold },
                new DockPanel { Children = { _seal, choice, _factionCards } }
            }
        });

        var chests = Box(new StackPanel
        {
            Spacing = 8,
            Children = { new TextBlock { Text = "Coffres pillés", FontSize = 16, FontWeight = FontWeight.Bold }, _chestGrid }
        });

        var tabs = new TabControl
        {
            Items =
            {
                Tab("Tableau de bord", _gains, faction, _sources, chests, Box(_history)),
                Tab("Butin", _lootStats),
                Tab("Combat", _combat),
                Tab("Economie", _economy),
                Tab("Mobs", _mobStats)
            }
        };
        // Sous-onglets encadrés, comme dans l'original.
        tabs.Resources["TabItemHeaderBackgroundUnselected"] = Surface;
        tabs.Resources["TabItemHeaderBackgroundSelected"] = Brush.Parse("#123247");
        tabs.Styles.Add(new Style(x => x.OfType<TabItem>())
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Surface),
                new Setter(TemplatedControl.BorderBrushProperty, Line1),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(20, 6)),
                new Setter(Layoutable.MarginProperty, new Thickness(0, 0, 4, 0))
            }
        });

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
        var image = new Image
        {
            Width = 28, Height = 28, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top,
            Source = Asset(icon)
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
