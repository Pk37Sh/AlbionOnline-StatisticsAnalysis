using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using System.Collections.ObjectModel;

// Onglet « Historique des cartes », disposé comme l'original, plus la colonne « Récolte ».
internal sealed class MapPanel : DockPanel
{
    // Largeurs : icône, temps, tiers, zone, nom, type, note, récolte.
    private const string Widths = "24,140,40,140,170,100,130,*";
    private static readonly (string Label, string Key)[] Kinds =
        [("Bois", "_WOOD"), ("Fibre", "_FIBER"), ("Minerai", "_ORE"), ("Peau", "_HIDE"), ("Pierre", "_ROCK"), ("Poisson", "FISH")];
    private static readonly IBrush Selected = Brush.Parse("#3AA6E8");

    private readonly ObservableCollection<MapVisit> _rows = new();
    private readonly HashSet<Guid> _selected = new();
    private readonly Button _copy = new() { Content = "Copier dans le presse-papier", IsEnabled = false };
    private readonly Button _delete = new() { Content = DeleteText, Background = Brush.Parse("#A82E3C") };
    private const string DeleteText = "Supprimer toutes les entrées de l'historique de carte";
    private DamageMeter? _meter;
    private (int, bool, bool) _drawn = (-1, false, false);

    public MapPanel()
    {
        Margin = new Thickness(8);
        _copy.Click += async (_, _) => await CopyAsync();
        _delete.Click += (_, _) =>
        {
            // Deux clics, pour éviter une suppression par erreur.
            if (_delete.Content as string == DeleteText)
            {
                _delete.Content = "Confirmer la suppression ?";
                return;
            }
            _meter?.ClearMapVisits();
            _delete.Content = DeleteText;
            _selected.Clear();
            _copy.IsEnabled = false;
        };
        _delete.LostFocus += (_, _) => _delete.Content = DeleteText;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 0, 0, 6), Children = { _copy, _delete }
        };
        SetDock(buttons, Dock.Top);
        Children.Add(buttons);

        var titles = new Grid { ColumnDefinitions = new ColumnDefinitions(Widths), Height = 32, Background = Brush.Parse("#15191E") };
        string[] names = ["", "Temps", "Tiers", "Zone", "Nom", "Type", "Note", "Récolte"];
        for (var i = 1; i < names.Length; i++)
            Place(titles, i, new TextBlock { Text = names[i], FontSize = 12, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center });
        SetDock(titles, Dock.Top);
        Children.Add(titles);

        // ListBox pour n'afficher que les lignes visibles (jusqu'à 1000).
        var list = new ListBox
        {
            ItemsSource = _rows, Background = Brushes.Transparent, Padding = new Thickness(0),
            ItemTemplate = new FuncDataTemplate<MapVisit>((visit, _) => visit is null ? new Panel() : Line(visit), false)
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(ListBoxItem.PaddingProperty, new Thickness(0)),
                new Setter(ListBoxItem.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch)
            }
        });
        Children.Add(list);
    }

    public void Update(DamageMeter meter)
    {
        _meter = meter;
        meter.SaveMapVisits();
        // Redessine aussi quand les noms des cartes et des objets finissent de charger.
        var state = (meter.MapVersion, Contents.Loaded, ItemNames.Loaded);
        if (state == _drawn) return;
        var reload = state.Item2 != _drawn.Item2 || state.Item3 != _drawn.Item3;
        _drawn = state;

        var visits = meter.MapVisits();
        if (reload) _rows.Clear();
        // Seules les lignes modifiées sont remplacées : le défilement reste en place.
        var known = _rows.Select(r => r.Id).ToHashSet();
        var at = 0;
        foreach (var visit in visits)
        {
            if (!known.Contains(visit.Id)) _rows.Insert(at, visit);
            else if (_rows[at].Id == visit.Id && !_rows[at].Harvest.OrderBy(x => x.Key).SequenceEqual(visit.Harvest.OrderBy(x => x.Key)))
                _rows[at] = visit;
            at++;
        }
        while (_rows.Count > visits.Count) _rows.RemoveAt(_rows.Count - 1);
    }

    private Control Line(MapVisit visit)
    {
        var map = Contents.Describe(visit.Cluster, visit.Source, visit.Instance);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Widths), MinHeight = 40 };
        Place(grid, 0, Asset(map.Icon, 20));
        string[] values = [visit.Time.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss"), map.Tier, map.Zone, map.Name, map.Type];
        for (var i = 0; i < values.Length; i++)
            Place(grid, i + 1, new TextBlock
            {
                Text = values[i], FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
            });

        var note = new TextBox
        {
            Text = visit.Note, FontSize = 12, BorderThickness = new Thickness(0), Background = Brush.Parse("#22C0C0C0"),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        note.TextChanged += (_, _) =>
        {
            visit.Note = note.Text ?? "";
            _meter?.SetMapNote(visit.Id, visit.Note);
        };
        Place(grid, 6, note);
        Place(grid, 7, Harvest(visit));

        var content = new StackPanel { Children = { grid } };
        if (map.Markers.Count > 0)
        {
            var markers = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(2, 0, 0, 4) };
            foreach (var marker in map.Markers) markers.Children.Add(Asset("minimapmarker_" + marker, 28));
            content.Children.Add(markers);
        }

        var row = new Border
        {
            Child = content, BorderThickness = new Thickness(1),
            BorderBrush = _selected.Contains(visit.Id) ? Selected : Brushes.Transparent,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative), EndPoint = new RelativePoint(0.9, 0.5, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse(map.Color), 0), new GradientStop(Color.Parse("#1D2329"), 1) }
            }
        };
        // Un clic sur la ligne la sélectionne, sauf dans la note.
        row.PointerPressed += (_, _) =>
        {
            if (note.IsPointerOver) return;
            if (!_selected.Remove(visit.Id)) _selected.Add(visit.Id);
            row.BorderBrush = _selected.Contains(visit.Id) ? Selected : Brushes.Transparent;
            _copy.IsEnabled = _selected.Count > 0;
        };
        return row;
    }

    // Une entrée par ressource, palier et enchantement, par exemple « Bois T4.1 × 35 ».
    private static Control Harvest(MapVisit visit)
    {
        var panel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        foreach (var (item, quantity) in visit.Harvest.OrderBy(x => ItemNames.Unique(x.Key)))
        {
            var unique = ItemNames.Unique(item);
            var label = Kinds.FirstOrDefault(r => unique.Contains(r.Key)).Label;
            var tier = unique.Length > 1 && unique[0] == 'T' && char.IsDigit(unique[1]) ? $" T{unique[1]}" : "";
            if (tier.Length > 0 && unique.Split('@') is [_, var enchant]) tier += "." + enchant;
            var icon = Icons.For(item);
            icon.Width = icon.Height = 24;
            panel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 0, 10, 0),
                Children =
                {
                    icon,
                    new TextBlock
                    {
                        Text = $"{(label is null ? ItemNames.Get(item) : label + tier)} × {quantity:N0}",
                        FontSize = 12, VerticalAlignment = VerticalAlignment.Center
                    }
                }
            });
        }
        return panel;
    }

    private async Task CopyAsync()
    {
        var text = string.Join(" -> ", _rows.Where(v => _selected.Contains(v.Id)).OrderBy(v => v.Time).Select(v =>
        {
            var map = Contents.Describe(v.Cluster, v.Source, v.Instance);
            var name = map.Name.Length > 0 ? map.Name : map.Zone;
            return string.IsNullOrWhiteSpace(v.Note) ? name : $"{name} [{v.Note.Trim()}]";
        }));
        if (text.Length > 0 && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
    }

    private static Image Asset(string name, double size) =>
        new() { Width = size, Height = size, Source = MeterWindow.Asset(name), VerticalAlignment = VerticalAlignment.Center };

    private static void Place(Grid grid, int column, Control control)
    {
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }
}
