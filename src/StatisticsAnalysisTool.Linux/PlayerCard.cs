using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

// Fiche d'un joueur : avatar et pseudo, puis ses statistiques sur fond de son apparence ou de son stuff.
internal static class PlayerCard
{
    // Place de chaque objet dans un dessin de 412 × 400, en forme de personnage.
    private static readonly (string Slot, double X, double Y, double Size)[] Places =
    [
        ("Bag", 90, 16, 66), ("Head", 164, 6, 84), ("Cape", 256, 16, 66),
        ("MainHand", 66, 96, 92), ("Armor", 160, 96, 92), ("OffHand", 254, 96, 92),
        ("Potion", 90, 200, 66), ("Shoes", 164, 194, 84), ("Food", 256, 200, 66),
        ("Mount", 148, 284, 116)
    ];

    // Les avatars ne sont pas sur le serveur d'images officiel : ils viennent d'un site de fans.
    private const string AvatarSite = "https://www.albiononlinebuilds.com/albion-player-hud/";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "albion-stats", "avatars");

    // Captures du personnage ajoutées à la main : <pseudo>.png ou .jpg.
    private static readonly string Looks = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "albion-stats", "apparences");

    public static Control Create(JsonElement player, PlayerLook look)
    {
        var name = PlayerApi.Read(player, "Name");
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10,
            Children =
            {
                Avatar(name, look),
                new TextBlock { Text = name, FontSize = 20, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center }
            }
        };

        var stats = new StackPanel { Spacing = 4, Children = { header } };
        foreach (var (label, path) in PlayerApi.Fields)
        {
            var value = new TextBlock { Text = PlayerApi.Read(player, path), FontWeight = FontWeight.Bold };
            Grid.SetColumn(value, 1);
            stats.Children.Add(new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Children = { new TextBlock { Text = label }, value }
            });
        }
        stats.Children.Add(new TextBlock
        {
            Text = look.Seen is { } date ? $"Stuff porté le {date:dd/MM/yyyy}" : "Aucun stuff trouvé dans les kills et morts récents",
            FontSize = 12, Opacity = .6, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
        });

        var layers = new Panel();
        if (Appearance(name) is { } appearance) layers.Children.Add(appearance);
        else if (look.Equipment is { } equipment) layers.Children.Add(Gear(equipment));
        layers.Children.Add(stats);
        return new Border
        {
            Child = layers, Background = Brush.Parse("#181E24"), BorderBrush = Brush.Parse("#323B44"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14), Margin = new Thickness(0, 0, 8, 0),
            Width = 420, VerticalAlignment = VerticalAlignment.Top
        };
    }

    // La capture entière du personnage, estompée ; null s'il n'y en a pas pour ce pseudo.
    private static Control? Appearance(string name)
    {
        try
        {
            if (!Directory.Exists(Looks)) return null;
            var file = Directory.EnumerateFiles(Looks).FirstOrDefault(path =>
                string.Equals(Path.GetFileNameWithoutExtension(path), name, StringComparison.OrdinalIgnoreCase)
                && Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg");
            if (file is null) return null;
            // Un pinceau ne change pas la taille de la fiche, quelle que soit celle de l'image.
            return new Border { Background = new ImageBrush(new Bitmap(file)) { Stretch = Stretch.Uniform }, Opacity = .35 };
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Apparence de {name} : {e.Message}");
            return null;
        }
    }

    // Les objets portés, estompés pour que le texte reste lisible.
    private static Control Gear(JsonElement equipment)
    {
        var canvas = new Canvas { Width = 412, Height = 400 };
        var weapon = equipment.TryGetProperty("MainHand", out var main) ? PlayerApi.Read(main, "Type") : "-";
        foreach (var (slot, x, y, size) in Places)
        {
            var type = equipment.TryGetProperty(slot, out var item) ? PlayerApi.Read(item, "Type") : "-";
            // Arme à deux mains : comme en jeu, sa copie pâlie occupe la main secondaire.
            var copy = slot == "OffHand" && type == "-" && weapon.Contains("_2H_");
            if (copy) type = weapon;
            if (type == "-") continue;
            var icon = Icons.ForName(type, size);
            if (copy) icon.Opacity = .4;
            Canvas.SetLeft(icon, x);
            Canvas.SetTop(icon, y);
            canvas.Children.Add(icon);
        }
        // Le dessin commence sous l'avatar et le pseudo.
        return new Viewbox
        {
            Child = canvas, Margin = new Thickness(0, 66, 0, 0), VerticalAlignment = VerticalAlignment.Top,
            Opacity = .22, IsHitTestVisible = false
        };
    }

    // Initiale du pseudo tant que l'image manque, puis portrait et cadre par-dessus.
    private static Control Avatar(string name, PlayerLook look)
    {
        var initial = new TextBlock
        {
            Text = name[..1].ToUpperInvariant(), FontSize = 24, FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        var portrait = new Image();
        var ring = new Image();
        // L'API ne donne pas le sexe du personnage : variante masculine par défaut.
        var file = look.Avatar.StartsWith("HUMAN_") ? look.Avatar : "HUMAN_MALE_" + look.Avatar;
        if (look.Avatar != "-") _ = ShowAsync(portrait, "avatars/" + file, initial);
        if (look.Ring != "-") _ = ShowAsync(ring, "avatar-rings/" + look.Ring, null);
        return new Panel { Width = 56, Height = 56, Children = { initial, portrait, ring } };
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
