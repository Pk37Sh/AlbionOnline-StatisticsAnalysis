// Ce que la barre de statut affiche.
internal sealed partial class DamageMeter
{
    private long _lastPacket; // en millisecondes depuis le démarrage du système
    public volatile string? Server;
    public volatile bool CharacterSeen, LocationSeen;

    public bool GameData => Interlocked.Read(ref _lastPacket) is > 0 and var last && Environment.TickCount64 - last < 30_000;

    public void Seen(string? sourcePrefix)
    {
        Interlocked.Exchange(ref _lastPacket, Environment.TickCount64);
        Server = sourcePrefix switch
        {
            "5.188.125." or "85.234.70." => "Amériques",
            "5.45.187." => "Asie",
            "193.169.238." => "Europe",
            _ => Server
        };
    }

    private void Joined(bool hasLocation)
    {
        CharacterSeen = true;
        LocationSeen = hasLocation;
    }
}
