using System.Runtime.InteropServices;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.PhotonPackageParser;

internal static class Capture
{
    // Renvoie null si la capture a démarré, sinon le message d'erreur.
    public static string? Start(DamageMeter meter)
    {
        var error = new byte[256];
        var handle = Pcap.OpenLive("any", 65535, 0, 500, error);
        if (handle == IntPtr.Zero) return System.Text.Encoding.UTF8.GetString(error).TrimEnd('\0');

        int linkLength = Pcap.DataLink(handle) switch { 1 => 14, 113 => 16, 276 => 20, _ => -1 };
        if (linkLength < 0) return "Type d'interface non pris en charge.";

        new Thread(() => Run(handle, linkLength, new MeterParser(meter), meter)) { IsBackground = true }.Start();
        return null;
    }

    private static void Run(IntPtr handle, int linkLength, MeterParser parser, DamageMeter meter)
    {
        int result;
        while ((result = Pcap.Next(handle, out var headerPointer, out var dataPointer)) >= 0)
        {
            if (result == 0) continue;

            // struct pcap_pkthdr 64 bits : timeval (16 octets), puis caplen.
            int length = Marshal.ReadInt32(headerPointer, 16);
            var frame = new byte[length];
            Marshal.Copy(dataPointer, frame, 0, length);

            if (length < linkLength + 28) continue;
            var ip = frame.AsSpan(linkLength);
            int ipLength = (ip[0] & 0x0F) * 4;
            // IPv4 + UDP uniquement ; les fragments IP ne sont pas encore réassemblés.
            if (ip[0] >> 4 != 4 || ip[9] != 17 || (ip[6] & 0x3F) != 0 || ip[7] != 0 || ip.Length < ipLength + 8) continue;

            var udp = ip[ipLength..];
            int source = udp[0] << 8 | udp[1], destination = udp[2] << 8 | udp[3];
            int udpLength = udp[4] << 8 | udp[5];
            if (!IsAlbion(source) && !IsAlbion(destination)) continue;
            if (udpLength < 8 || udpLength > udp.Length) continue;

            meter.Seen(IsAlbion(source) ? $"{ip[12]}.{ip[13]}.{ip[14]}." : null);

            try
            {
                parser.ReceivePacket(udp[8..udpLength]);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("Paquet illisible : " + e.Message);
            }
        }
        // Fin de capture : le processus libère la poignée en quittant.
    }

    private static bool IsAlbion(int port) => port is 5055 or 5056 or 5058;
}

internal sealed class MeterParser(DamageMeter meter) : PhotonParser
{
    protected override void OnEvent(byte code, Dictionary<byte, object> parameters)
    {
        if (parameters.TryGetValue(252, out var value)) meter.OnEvent((EventCodes)Convert.ToInt32(value), parameters);
    }

    protected override void OnRequest(byte operationCode, Dictionary<byte, object> parameters)
    {
        if (parameters.TryGetValue(253, out var value))
        {
            meter.OnRequest((OperationCodes)Convert.ToInt32(value), parameters);
            meter.EconomyRequest((OperationCodes)Convert.ToInt32(value), parameters);
            meter.TradeRequest((OperationCodes)Convert.ToInt32(value), parameters);
            meter.FishingRequest((OperationCodes)Convert.ToInt32(value), parameters);
        }
    }

    protected override void OnResponse(byte operationCode, short returnCode, string debugMessage, Dictionary<byte, object> parameters)
    {
        if (!parameters.TryGetValue(253, out var value)) return;
        var code = (OperationCodes)Convert.ToInt32(value);
        meter.TradeResponse(code, parameters);
        if (code == OperationCodes.Join) meter.OnJoin(parameters);
        else if (code == OperationCodes.ChangeCluster && parameters.TryGetValue(0, out var cluster)) meter.SetCluster(cluster.ToString() ?? "", parameters.TryGetValue(2, out var island) ? island.ToString() ?? "" : "");
    }
}

internal static partial class Pcap
{
    private const string Library = "libpcap.so.0.8";

    // Ce nom est propre à Debian et Ubuntu : Fedora et Arch fournissent « libpcap.so.1 ».
    static Pcap() => NativeLibrary.SetDllImportResolver(typeof(Pcap).Assembly, (name, assembly, path) =>
    {
        if (name != Library) return IntPtr.Zero;
        foreach (var candidate in new[] { Library, "libpcap.so.1", "libpcap.so" })
            if (NativeLibrary.TryLoad(candidate, assembly, path, out var handle)) return handle;
        return IntPtr.Zero;
    });

    [LibraryImport(Library, EntryPoint = "pcap_open_live", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr OpenLive(string device, int snapLength, int promiscuous, int timeout, [Out] byte[] error);

    [LibraryImport(Library, EntryPoint = "pcap_open_offline", StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr OpenOffline(string path, [Out] byte[] error);

    [LibraryImport(Library, EntryPoint = "pcap_datalink")]
    public static partial int DataLink(IntPtr handle);

    [LibraryImport(Library, EntryPoint = "pcap_next_ex")]
    public static partial int Next(IntPtr handle, out IntPtr header, out IntPtr data);

    [LibraryImport(Library, EntryPoint = "pcap_close")]
    public static partial void Close(IntPtr handle);
}
