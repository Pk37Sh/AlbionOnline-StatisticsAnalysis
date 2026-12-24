using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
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
        {
            desktop.MainWindow = new MeterWindow(Program.Meter);
        }
        base.OnFrameworkInitializationCompleted();
    }
}

internal sealed class MeterWindow : Window
{
    private readonly StackPanel _rows = new() { Spacing = 6 };
    private readonly TextBlock _loot = new() { TextWrapping = TextWrapping.Wrap };

    public MeterWindow(DamageMeter meter)
    {
        Title = "Albion - Damage meter";
        Width = 480;
        Height = 600;

        var reset = new Button { Content = "Remise à zéro", HorizontalAlignment = HorizontalAlignment.Left };
        reset.Click += (_, _) => meter.Reset();

        var partyOnly = new CheckBox { Content = "Mon groupe seulement", IsChecked = meter.PartyOnly };
        partyOnly.IsCheckedChanged += (_, _) => meter.PartyOnly = partyOnly.IsChecked == true;

        var gains = new TextBlock { FontSize = 15, FontWeight = FontWeight.Bold };

        _ = Task.Run(ItemNames.LoadAsync);
        var error = Capture.Start(meter);
        var status = new TextBlock
        {
            Text = error ?? "Capture active. Change de zone pour identifier ton personnage.",
            TextWrapping = TextWrapping.Wrap
        };

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(12),
                Spacing = 10,
                Children = { status, gains, reset, partyOnly, Line("Joueur", "Dégâts", "DPS", "Soins", FontWeight.Bold), _rows, new TextBlock { Text = "Loot", FontWeight = FontWeight.Bold }, _loot }
            }
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            var g = meter.Gains();
            gains.Text = $"Fame : {g.Fame:N0}  ({g.FamePerHour:N0}/h)\nSilver : {g.Silver:N0}  ({g.SilverPerHour:N0}/h)";
            var c = meter.Credits();
            gains.Text += $"\nCrédits de renommée : {c.Total:N0}  ({c.PerHour:N0}/h)";
            var d = meter.Challenge();
            gains.Text += $"\nPoints de Défi : {d.Total:N0}  ({d.PerHour:N0}/h)";
            _loot.Text = string.Join("\n", meter.Loot().Select(l => $"{l.Looter} : {l.Quantity} × {ItemNames.Get(l.Item)}"));
            _rows.Children.Clear();
            foreach (var row in meter.Snapshot())
            {
                _rows.Children.Add(Line(row.Name, $"{row.Damage:N0}", $"{row.Dps:N0}", $"{row.Heal:N0}", FontWeight.Normal));
            }
        };
        timer.Start();
    }

    private static Grid Line(string name, string damage, string dps, string heal, FontWeight weight)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,100,80,100") };
        string[] values = [name, damage, dps, heal];
        for (var i = 0; i < values.Length; i++)
        {
            var text = new TextBlock { Text = values[i], FontWeight = weight };
            Grid.SetColumn(text, i);
            grid.Children.Add(text);
        }
        return grid;
    }
}
