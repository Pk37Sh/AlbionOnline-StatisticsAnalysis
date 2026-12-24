using Avalonia;

internal static class Program
{
    public static readonly DamageMeter Meter = new();

    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
}
