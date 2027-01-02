using System.Text.Json;

internal sealed record PlayerLook(string Avatar, string Ring, JsonElement? Equipment, DateTime? Seen);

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

    // Avatar et dernier stuff connu : lus dans les kills et morts récents du joueur.
    public static async Task<PlayerLook> LookAsync(int server, JsonElement player)
    {
        var id = player.GetProperty("Id").GetString();
        var events = new List<JsonElement>();
        foreach (var kind in new[] { "kills", "deaths" })
        {
            // Une liste indisponible ne doit pas empêcher d'afficher les statistiques.
            try { events.AddRange(await ListAsync(server, $"players/{id}/{kind}")); }
            catch (Exception e) { Console.Error.WriteLine($"Apparence ({kind}) : {e.Message}"); }
        }

        var avatar = Read(player, "Avatar");
        var ring = Read(player, "AvatarRing");
        JsonElement? equipment = null;
        DateTime? seen = null;
        foreach (var fight in events.OrderByDescending(x => x.GetProperty("TimeStamp").GetDateTime()))
        {
            foreach (var role in new[] { "Killer", "Victim" })
            {
                if (!fight.TryGetProperty(role, out var who) || Read(who, "Id") != id) continue;
                if (avatar == "-") avatar = Read(who, "Avatar");
                if (ring == "-") ring = Read(who, "AvatarRing");
                if (equipment is null && who.TryGetProperty("Equipment", out var worn) && worn.ValueKind == JsonValueKind.Object
                    && worn.EnumerateObject().Any(slot => slot.Value.ValueKind == JsonValueKind.Object))
                {
                    equipment = worn;
                    seen = fight.GetProperty("TimeStamp").GetDateTime().ToLocalTime();
                }
            }
        }
        return new PlayerLook(avatar, ring, equipment, seen);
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
