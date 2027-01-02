using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

// Icônes officielles des objets, téléchargées une fois puis gardées en cache.
internal static class Icons
{
    private static readonly Dictionary<string, Task<Bitmap?>> Cache = new(); // utilisé par l'interface seulement
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "albion-stats", "icons");

    public static Image For(int index) => ForName(ItemNames.Unique(index), 36);

    public static Image ForName(string name, double size)
    {
        var image = new Image { Width = size, Height = size };
        if (name.Length == 0) return image;
        if (!Cache.TryGetValue(name, out var task)) Cache[name] = task = LoadAsync(name);
        _ = ShowAsync(image, task);
        return image;
    }

    private static async Task ShowAsync(Image image, Task<Bitmap?> task) => image.Source = await task;

    private static async Task<Bitmap?> LoadAsync(string name)
    {
        try
        {
            // Icônes fournies avec l'application, pour les objets absents du serveur officiel.
            var bundled = new Uri($"avares://StatisticsAnalysisTool.Linux/ItemIcons/{name}.png");
            if (AssetLoader.Exists(bundled)) return new Bitmap(AssetLoader.Open(bundled));

            var file = Path.Combine(Folder, name + ".png");
            if (!File.Exists(file))
            {
                Directory.CreateDirectory(Folder);
                var url = $"https://render.albiononline.com/v1/item/{Uri.EscapeDataString(name)}.png?size=64";
                await File.WriteAllBytesAsync(file, await Client.GetByteArrayAsync(url));
            }
            return new Bitmap(file);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Icône {name} : {e.Message}");
            return null;
        }
    }
}
