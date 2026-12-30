using System.Text.Json;

// Statistiques publiques des joueurs (API officielle d'Albion Online).
internal static class PlayerApi
{
    public static readonly string[] Servers = ["Europe", "Amériques", "Asie"];
    private static readonly string[] Hosts = ["gameinfo-ams", "gameinfo", "gameinfo-sgp"];
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static readonly (string Label, string Path)[] Fields =
    [
        ("Guilde", "GuildName"), ("Alliance", "AllianceName"), ("Fame de kills", "KillFame"),
        ("Fame de morts", "DeathFame"), ("Ratio", "FameRatio"), ("Fame PvE", "LifetimeStatistics.PvE.Total"),
        ("Récolte totale", "LifetimeStatistics.Gathering.All.Total"), ("Bois", "LifetimeStatistics.Gathering.Wood.Total"),
        ("Pierre", "LifetimeStatistics.Gathering.Rock.Total"), ("Minerai", "LifetimeStatistics.Gathering.Ore.Total"),
        ("Peau", "LifetimeStatistics.Gathering.Hide.Total"), ("Fibre", "LifetimeStatistics.Gathering.Fiber.Total"),
        ("Artisanat", "LifetimeStatistics.Crafting.Total")
    ];

    public static async Task<JsonElement> FindAsync(int server, string name)
    {
        var root = $"https://{Hosts[server]}.albiononline.com/api/gameinfo/";
        using var search = JsonDocument.Parse(await Client.GetStringAsync(root + "search?q=" + Uri.EscapeDataString(name)));
        foreach (var player in search.RootElement.GetProperty("players").EnumerateArray())
        {
            if (!string.Equals(player.GetProperty("Name").GetString(), name, StringComparison.OrdinalIgnoreCase)) continue;
            using var details = JsonDocument.Parse(await Client.GetStringAsync(root + "players/" + player.GetProperty("Id").GetString()));
            return details.RootElement.Clone();
        }
        throw new Exception($"joueur « {name} » introuvable");
    }

    public static async Task<JsonElement[]> ListAsync(int server, string path)
    {
        using var document = JsonDocument.Parse(await Client.GetStringAsync($"https://{Hosts[server]}.albiononline.com/api/gameinfo/{path}"));
        return document.RootElement.Clone().EnumerateArray().ToArray();
    }

    public static string Read(JsonElement player, string path)
    {
        foreach (var part in path.Split('.'))
            if (player.ValueKind != JsonValueKind.Object || !player.TryGetProperty(part, out player)) return "-";
        return player.ValueKind switch
        {
            JsonValueKind.Number => player.GetDouble() is var n && n % 1 == 0 ? $"{n:N0}" : $"{n:N2}",
            JsonValueKind.String => player.GetString() is { Length: > 0 } s ? s : "-",
            _ => "-"
        };
    }
}
