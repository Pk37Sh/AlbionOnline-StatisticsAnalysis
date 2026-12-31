using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

// Sous-onglet « Mobs » du tableau de bord.
internal sealed class MobPanel : StackPanel
{
    private const string AllTypes = "All mob types", AllFactions = "Toutes les factions";

    private readonly TextBox _search = new() { Width = 260 };
    private readonly ComboBox _type = new() { Width = 200 };
    private readonly ComboBox _faction = new() { Width = 200 };
    private readonly TextBlock _count = new() { FontSize = 20, FontWeight = FontWeight.Bold };
    private readonly StackPanel _cards = new();
    private readonly StackPanel _list = new() { Spacing = 6 };
    private List<(string Id, int Kills, DateTime First, DateTime Last)> _kills = new();
    private double _hours = 1;
    private string _drawn = "";
    private int _loaded;

    public MobPanel()
    {
        Spacing = 8;
        static Control Field(string label, Control control) => new StackPanel
        {
            Margin = new Thickness(0, 0, 16, 0), Spacing = 4, Children = { Text(label, 13, true), control }
        };
        var filters = Box(new WrapPanel
        {
            Children =
            {
                Field("Rechercher des monstres", _search), Field("Mob type", _type), Field("Faction", _faction), Field("Mobs", _count)
            }
        });
        _search.TextChanged += (_, _) => DrawList();
        _type.SelectionChanged += (_, _) => DrawList();
        _faction.SelectionChanged += (_, _) => DrawList();
        Children.Add(_cards);
        Children.Add(filters);
        Children.Add(_list);
    }

    private static Border Box(Control child) => new()
    {
        Child = child, Background = Brush.Parse("#181E24"), BorderBrush = Brush.Parse("#323B44"),
        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12),
        Margin = new Thickness(0, 0, 6, 0)
    };

    private static TextBlock Text(string text, double size = 13, bool bold = false, string? color = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
        if (color is not null) block.Foreground = Brush.Parse(color);
        return block;
    }

    private static string Nice(string code) =>
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase(code.Replace('_', ' ').ToLowerInvariant());

    private static Dictionary<string, Uri>? _avatars;
    private static readonly Dictionary<string, Bitmap> Avatars = new();

    private static Control Avatar(MobData.Mob? mob)
    {
        _avatars ??= AssetLoader.GetAssets(new Uri("avares://StatisticsAnalysisTool.Linux/MobAvatars"), null)
            .ToDictionary(u => Path.GetFileNameWithoutExtension(u.AbsolutePath), u => u, StringComparer.OrdinalIgnoreCase);
        var name = Path.GetFileNameWithoutExtension(mob?.Get("avatar") ?? "");
        if (!_avatars.ContainsKey(name)) name = "p_questgiver_client";
        var image = new Image { Width = 52, Height = 52, Margin = new Thickness(0, 0, 14, 0) };
        if (_avatars.TryGetValue(name, out var uri))
            image.Source = Avatars.TryGetValue(name, out var cached) ? cached : Avatars[name] = new Bitmap(AssetLoader.Open(uri));
        return image;
    }

    public void Update(List<(string Id, int Kills, DateTime First, DateTime Last)> kills, double hours)
    {
        _hours = hours;
        _kills = kills;
        var all = MobData.All;
        if (all.Count != _loaded)
        {
            _loaded = all.Count;
            _type.ItemsSource = all.Select(m => Nice(m.Get("mobtypecategory"))).Where(x => x.Length > 0).Distinct().Order().Prepend(AllTypes).ToList();
            _faction.ItemsSource = all.Select(m => Nice(m.Get("faction"))).Where(x => x.Length > 0).Distinct().Order().Prepend(AllFactions).ToList();
            _type.SelectedIndex = _faction.SelectedIndex = 0;
        }

        var signature = $"{_loaded}|" + string.Join(";", kills.Select(k => $"{k.Id}={k.Kills}"));
        if (signature == _drawn) return;
        _drawn = signature;

        var total = kills.Sum(k => k.Kills);
        var latest = kills.OrderByDescending(k => k.Last).FirstOrDefault();
        Control Card(string label, string? id, string right, string value)
        {
            var mob = id is null ? null : MobData.ById(id);
            var box = Box(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    Avatar(mob),
                    new StackPanel { Width = 190, VerticalAlignment = VerticalAlignment.Center, Children = { Text(label, 13, true), Text(mob?.Name ?? "-", 15, true) } },
                    new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Text(right, 13, true, "#3AA6E8"), Text(value, 15, true) } }
                }
            });
            return box;
        }
        _cards.Children.Clear();
        _cards.Children.Add(new WrapPanel
        {
            Children =
            {
                Card("Most killed mob", kills.Count > 0 ? kills[0].Id : null, "Victimes", kills.Count > 0 ? $"{kills[0].Kills}" : "0"),
                Card("Last killed mob", latest.Id, "Dernière victime", latest.Id is null ? "-" : latest.Last.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss")),
                Box(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new Image { Width = 40, Height = 40, Margin = new Thickness(0, 0, 14, 0), Source = MeterWindow.Asset("skull_gold") },
                        new StackPanel { Children = { Text("Monstres tués", 13, true), Text($"{total}  ({total / _hours:0} /h)", 22, true) } }
                    }
                })
            }
        });
        DrawList();
    }

    // Les monstres tués d'abord ; 50 lignes au plus pour rester fluide.
    private void DrawList()
    {
        var type = _type.SelectedItem as string ?? AllTypes;
        var faction = _faction.SelectedItem as string ?? AllFactions;
        var search = _search.Text?.Trim() ?? "";
        var byId = _kills.ToDictionary(k => k.Id);
        var found = MobData.All.Where(m =>
                (type == AllTypes || Nice(m.Get("mobtypecategory")) == type)
                && (faction == AllFactions || Nice(m.Get("faction")) == faction)
                && (search.Length == 0 || m.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || m.Id.Contains(search, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(m => byId.TryGetValue(m.Id, out var k) ? k.Kills : 0)
            .ToList();
        _count.Text = $"{found.Count:N0}";
        _list.Children.Clear();
        if (MobData.All.Count == 0) _list.Children.Add(Text("Téléchargement de la liste des monstres…"));

        foreach (var mob in found.Take(50))
        {
            var killed = byId.TryGetValue(mob.Id, out var k);
            static Control Column(string label, string value, double width) => new StackPanel
            {
                Width = width, VerticalAlignment = VerticalAlignment.Center,
                Children = { Text(label, 13, true, "#3AA6E8"), Text(value, 15, true) }
            };
            var tags = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            void Tag(string text, string color)
            {
                if (text.Length == 0) return;
                tags.Children.Add(new Border
                {
                    BorderBrush = Brush.Parse(color), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(10, 4), Margin = new Thickness(0, 0, 8, 0), Child = Text(text, 13, true, color)
                });
            }
            Tag(mob.Get("tier").Length > 0 ? "T" + mob.Get("tier") : "", "#FF5C5C");
            Tag(Nice(mob.Get("mobtypecategory")), "#3AA6E8");
            Tag(Nice(mob.Get("faction")), "#3AA6E8");
            Tag(Nice(mob.Get("attacktype")), "#3AA6E8");

            var header = new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8),
                Children =
                {
                    Avatar(mob),
                    new StackPanel { Width = 330, VerticalAlignment = VerticalAlignment.Center, Children = { Text(mob.Name, 17, true), Text(mob.Code, 11, true) } },
                    Column("First attacked", killed ? k.First.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss") : "-", 190),
                    Column("Victimes", $"{(killed ? k.Kills : 0)}", 90),
                    Column("Par heure", $"{(killed ? k.Kills / _hours : 0):0.0}/h", 100),
                    tags
                }
            };
            var row = new Expander
            {
                Header = header, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            // La fiche n'est construite qu'à l'ouverture.
            row.PropertyChanged += (_, e) =>
            {
                if (e.Property == Expander.IsExpandedProperty && row.IsExpanded) row.Content ??= Sheet(mob);
            };
            _list.Children.Add(row);
        }
    }

    private static Control Sheet(MobData.Mob mob)
    {
        string Value(string key, string unit = "")
        {
            var v = mob.Get(key);
            return v.Length == 0 ? "—" : Nice(v).Replace('.', ',') + unit;
        }
        string Range(string min, string max) => mob.Get(min).Length == 0 ? "—" : $"{Value(min)}–{Value(max)} s";

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*") };
        var column = 0;
        void Add(string title, params (string Label, string Value)[] rows)
        {
            var panel = new StackPanel { Margin = new Thickness(8, 0), Spacing = 6, Children = { Text(title, 14, true, "#3AA6E8") } };
            foreach (var (label, value) in rows)
            {
                var right = Text(value, 13, true);
                DockPanel.SetDock(right, Dock.Right);
                panel.Children.Add(new DockPanel { Children = { right, Text(label) } });
            }
            Grid.SetColumn(panel, column++);
            grid.Children.Add(panel);
        }

        Add("Aperçu", ("Renommée", Value("fame")), ("Ability power", Value("abilitypower")), ("Health", Value("hitpointsmax")),
            ("Energy", Value("energymax")), ("Move speed", Value("movespeed")), ("Danger state", Value("dangerstate")),
            ("Energy reward", Value("energyreward")), ("Mob value", Value("mobvalue")));
        Add("Combat stats", ("Attack damage", Value("attackdamage")), ("Attack range", Value("attackrange", " m")),
            ("Attack speed", Value("attackspeed", " s")), ("Melee damage time", Value("meleeattackdamagetime", " s")),
            ("Attack move speed", Value("attackmovespeed")), ("Physical armor", Value("physicalarmor")),
            ("Magic resistance", Value("magicresistance")), ("Crowd control resistance", Value("crowdcontrolresistance")),
            ("Attack collision radius", Value("attackcollisionradius")));
        Add("Aggro & behavior", ("Aggro radius", Value("aggroradius")), ("Alert radius", Value("alertradius")),
            ("Pursuit radius", Value("pursuitradius")), ("Roaming radius", Value("roamingradius")),
            ("Roaming idle time", Range("roamingidletimemin", "roamingidletimemax")),
            ("Damage aggro factor", Value("damageaggrofactor")), ("Healing aggro factor", Value("healingaggrofactor")),
            ("Shield aggro factor", Value("shieldaggrofactor")), ("Aggro delay after spawn", Value("aggrodelayafterspawn", " s")));
        Add("Spawn & charges", ("Respawn time", Range("respawntimesecondsmin", "respawntimesecondsmax")),
            ("Max charges", Value("maxcharges")), ("Time per charge", Value("timeperchargeseconds", " s")),
            ("Charges per charge-up", Value("chargesperchargeup")), ("Charge-up chance", Value("chargeupchance")),
            ("Ignore difficulty bonus", Value("ignoredifficultybonus")));
        return grid;
    }
}
