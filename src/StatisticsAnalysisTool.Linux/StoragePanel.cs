using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;

// Onglet « Historique de stockage », disposé comme l'original.
internal sealed class StoragePanel : Grid
{
    private sealed record Choice<T>(string Label, T Value)
    {
        public override string ToString() => Label;
    }

    private sealed record Found(VaultItem Item, string Box, string Location);

    private const string DeleteText = "Supprimer le stockage sélectionné";
    private static readonly IBrush Title = Brush.Parse("#3AA6E8");

    private readonly ComboBox _places = new() { Width = 260, MinHeight = 40 };
    private readonly ComboBox _boxes = new() { Width = 260, MinHeight = 40 };
    private readonly Button _delete = new() { Content = DeleteText, Background = Brush.Parse("#A82E3C"), HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _updated = new() { FontSize = 12, Margin = new Thickness(0, 6) };
    private readonly TextBlock _bankValue = Number(), _chestValue = Number(), _weight = Number(), _repair = Number();
    private readonly CheckBox _showPrices = new();
    private readonly WrapPanel _content = new() { Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _filter = new() { Width = 250, MinHeight = 40, Watermark = "Filtrer (2 caractères)" };
    private readonly ListBox _results = new() { Background = Brushes.Transparent };

    private DamageMeter? _meter;
    private ItemData? _data;
    private List<VaultPlace> _vaults = new();
    private List<Found> _all = new();
    private (int, bool, bool) _drawn = (-1, false, false);
    private bool _filling, _loadingData;

    public StoragePanel()
    {
        Margin = new Thickness(8);
        RowDefinitions = new RowDefinitions("Auto,Auto,3*,Auto,Auto,2*");

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*") };
        _boxes.Margin = new Thickness(12, 0, 0, 0);
        Put(top, _places, 0, 0);
        Put(top, _boxes, 0, 1);
        Put(top, _delete, 0, 2);
        Put(this, new Border
        {
            Child = top, Background = Brush.Parse("#181E24"), BorderBrush = Brush.Parse("#323B44"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12)
        }, 0);
        Put(this, _updated, 1);

        var stats = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                Label("Valeur totale de la banque"), _bankValue, Label("Valeur totale du coffre"), _chestValue,
                Label("Poids total"), _weight, Label("Coûts actuels des réparations"), _repair,
                Label("Afficher les prix moyens totaux de l'objet"), _showPrices
            }
        };
        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*") };
        Put(middle, new ScrollViewer { Content = stats }, 0, 0);
        Put(middle, new ScrollViewer { Content = _content, Width = 440 }, 0, 1);
        Put(this, middle, 2);

        Put(this, new GridSplitter { Height = 4, Background = Title, ResizeDirection = GridResizeDirection.Rows }, 3);
        Put(this, new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4), Children = { _filter } }, 4);
        _results.ItemTemplate = new FuncDataTemplate<Found>((found, _) => found is null ? new Panel() : Line(found), false);
        Put(this, _results, 5);

        _places.SelectionChanged += (_, _) => { if (!_filling) FillBoxChoices(null); };
        _boxes.SelectionChanged += (_, _) => { if (!_filling) DrawBox(); };
        _showPrices.IsCheckedChanged += (_, _) => DrawBox();
        _filter.TextChanged += (_, _) => Search();
        _delete.Click += (_, _) =>
        {
            if (_places.SelectedItem is not Choice<VaultPlace> place) return;
            // Deux clics, pour éviter une suppression par erreur.
            if (_delete.Content as string == DeleteText) { _delete.Content = "Confirmer la suppression ?"; return; }
            _delete.Content = DeleteText;
            _meter?.RemoveVault(place.Value.Cluster);
        };
        _delete.LostFocus += (_, _) => _delete.Content = DeleteText;
    }

    public void Update(DamageMeter meter)
    {
        _meter = meter;
        // La fiche des objets (poids, réparations) n'est chargée que s'il y a des coffres.
        if (_data is null && !_loadingData && _vaults.Count > 0) _ = LoadData();
        var state = (meter.VaultVersion, Contents.Loaded, ItemNames.Loaded);
        if (state == _drawn) return;
        _drawn = state;

        var place = (_places.SelectedItem as Choice<VaultPlace>)?.Value.Cluster;
        var box = (_boxes.SelectedItem as Choice<VaultBox>)?.Value.Id;
        _vaults = meter.Vaults();

        _filling = true;
        var choices = _vaults.Select(v => new Choice<VaultPlace>(Where(v), v)).OrderBy(c => c.Label).ToList();
        _places.ItemsSource = choices;
        _places.SelectedItem = choices.FirstOrDefault(c => c.Value.Cluster == place) ?? choices.FirstOrDefault();
        _filling = false;
        FillBoxChoices(box);

        _all = _vaults.SelectMany(v => v.Boxes.SelectMany(b => b.Items.Where(i => i.Quantity > 0).Select(i => new Found(i, b.Name, Where(v))))).ToList();
        Search();
    }

    private async Task LoadData()
    {
        _loadingData = true;
        try
        {
            _data = await ItemData.SharedAsync();
            DrawBox();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Fiches des objets indisponibles : " + e.Message);
            await Task.Delay(TimeSpan.FromMinutes(1));
        }
        _loadingData = false;
    }

    private static string Where(VaultPlace place)
    {
        var map = Contents.Describe(place.Cluster, place.Source, place.Instance);
        return map.Zone is "Île" or "Repaire" ? $"{map.Name} ({map.Zone})" : map.Name.Length > 0 ? map.Name : place.Cluster;
    }

    private void FillBoxChoices(Guid? wanted)
    {
        var place = (_places.SelectedItem as Choice<VaultPlace>)?.Value;
        var choices = place?.Boxes.Select(b => new Choice<VaultBox>(b.Guild ? b.Name + " (guilde)" : b.Name, b)).ToList() ?? new();
        _filling = true;
        _boxes.ItemsSource = choices;
        _boxes.SelectedItem = choices.FirstOrDefault(c => c.Value.Id == wanted) ?? choices.FirstOrDefault();
        _filling = false;
        DrawBox();
    }

    private void DrawBox()
    {
        var place = (_places.SelectedItem as Choice<VaultPlace>)?.Value;
        var box = (_boxes.SelectedItem as Choice<VaultBox>)?.Value;
        var items = box?.Items ?? new List<VaultItem>();

        _updated.Text = box is null ? "Ouvre ta banque en jeu pour la voir ici."
            : box.LastUpdate == default ? "Ce coffre n'a pas encore été ouvert."
            : $"Dernière mise à jour : {box.LastUpdate.ToUniversalTime():dd/MM/yyyy HH:mm:ss} UTC";
        _bankValue.Text = $"{place?.Boxes.SelectMany(b => b.Items).Sum(i => i.Price * i.Quantity) ?? 0:N0}";
        _chestValue.Text = $"{items.Sum(i => i.Price * i.Quantity):N0}";
        _weight.Text = _data is null ? "..." : $"{items.Sum(i => Weight(i.Item) * i.Quantity):N0}";
        _repair.Text = _data is null ? "..." : $"{items.Sum(i => RepairCost(i)):N0}";

        _content.Children.Clear();
        foreach (var item in items) _content.Children.Add(Cell(item));
    }

    private double Weight(int index) =>
        _data?.Item(ItemNames.Unique(index)) is { } raw ? ItemData.Num(raw, "@weight") : 0;

    // Même formule que l'original : valeur de l'objet / 6,0606 × pourcentage de durabilité perdue.
    private double RepairCost(VaultItem item)
    {
        var unique = ItemNames.Unique(item.Item);
        if (item.Durability <= 0 || _data?.Item(unique) is not { } raw) return 0;
        var level = unique.Split('@') is [_, var enchant] && int.TryParse(enchant, out var n) ? n : 0;
        var version = level > 0 && raw.TryGetProperty("enchantments", out var list)
            ? ItemData.Many(list, "enchantment").Where(e => ItemData.Num(e, "@enchantmentlevel") == level).Cast<JsonElement?>().FirstOrDefault() ?? raw
            : raw;
        var full = ItemData.Num(version, "@durability");
        if (full <= 0) return 0;
        var lost = (full - item.Durability) / full * 100;
        return lost <= 1 ? 0 : Math.Ceiling(Value(version, 0) / 6.0606 * lost) * item.Quantity;
    }

    // Valeur d'un objet : la somme des ressources de sa recette.
    private double Value(JsonElement item, int depth)
    {
        if (depth > 3 || ItemData.Many(item, "craftingrequirements").Cast<JsonElement?>().FirstOrDefault() is not { } recipe) return 0;
        double total = 0;
        foreach (var resource in ItemData.Many(recipe, "craftresource"))
        {
            if (_data?.Item(ItemData.Str(resource, "@uniquename")) is not { } raw) continue;
            var value = ItemData.Num(raw, "@itemvalue");
            total += (value > 0 ? value : Value(raw, depth + 1)) * ItemData.Num(resource, "@count");
        }
        return total;
    }

    private Control Cell(VaultItem item)
    {
        var cell = new Panel { Width = 80, Height = 80, Margin = new Thickness(2), Background = Brush.Parse("#181E24") };
        var icon = Icons.For(item.Item);
        icon.Width = icon.Height = 76;
        cell.Children.Add(icon);
        if (_showPrices.IsChecked == true && item.Price > 0)
            cell.Children.Add(Badge($"{item.Price * item.Quantity:N0}", HorizontalAlignment.Center, VerticalAlignment.Center, "#E8742C"));
        cell.Children.Add(Badge($"{item.Quantity}", HorizontalAlignment.Right, VerticalAlignment.Bottom, "#FFFFFF"));
        ToolTip.SetTip(cell, ItemNames.Get(item.Item));
        return cell;
    }

    private static Control Badge(string text, HorizontalAlignment x, VerticalAlignment y, string color) => new Border
    {
        Background = Brush.Parse("#CC15191E"), CornerRadius = new CornerRadius(8), Padding = new Thickness(5, 0),
        HorizontalAlignment = x, VerticalAlignment = y,
        Child = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Brush.Parse(color) }
    };

    private void Search()
    {
        var wanted = _filter.Text?.Trim() ?? "";
        _results.ItemsSource = wanted.Length < 2 ? _all : _all.Where(f =>
            f.Location.Contains(wanted, StringComparison.OrdinalIgnoreCase)
            || Tier(f.Item.Item).Contains(wanted, StringComparison.OrdinalIgnoreCase)
            || ItemNames.Get(f.Item.Item).Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private static string Tier(int index)
    {
        var unique = ItemNames.Unique(index);
        var tier = unique.Length > 1 && unique[0] == 'T' && char.IsDigit(unique[1]) ? unique[1].ToString() : "?";
        return $"T{tier}.{(unique.Split('@') is [_, var enchant] ? enchant : "0")}";
    }

    private static Control Line(Found found)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("60,250,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
        var icon = Icons.For(found.Item.Item);
        icon.Width = icon.Height = 52;
        Grid.SetRowSpan(icon, 3);
        Put(row, icon, 0, 0);
        var name = new TextBlock { Text = $"{found.Item.Quantity}x {Tier(found.Item.Item)} {ItemNames.Get(found.Item.Item)}", FontWeight = FontWeight.Bold };
        Grid.SetColumnSpan(name, 2);
        Put(row, name, 0, 1);
        Put(row, new TextBlock { Text = "Nom du stockage", Foreground = Brushes.Gray }, 1, 1);
        Put(row, new TextBlock { Text = found.Box }, 2, 1);
        Put(row, new TextBlock { Text = "Emplacement", Foreground = Brushes.Gray }, 1, 2);
        Put(row, new TextBlock { Text = found.Location, Foreground = Brush.Parse("#1FA971") }, 2, 2);
        return row;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text, Foreground = Title, FontSize = 18, TextWrapping = TextWrapping.Wrap, MaxWidth = 250,
        HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0)
    };

    private static TextBlock Number() => new() { Text = "0", FontSize = 15 };

    private static void Put(Grid grid, Control control, int row, int column = 0)
    {
        SetRow(control, row);
        SetColumn(control, column);
        grid.Children.Add(control);
    }
}
