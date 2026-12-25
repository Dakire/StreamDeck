using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace StreamDak.Remote;

/// <summary>Ce qui compte comme « réseau local » pour la télécommande : adresses IPv4 privées (RFC 1918), de lien local et de bouclage. Rien d'autre n'est servi.</summary>
public static class LocalNetwork
{
    /// <summary>Plages acceptées (adresse, masque) : elles servent aussi de limite à l'autorité de certification (<see cref="RemoteIdentity"/>).</summary>
    internal static readonly (byte[] Address, byte[] Mask)[] Ranges =
    {
        (new byte[] { 10, 0, 0, 0 }, new byte[] { 255, 0, 0, 0 }),
        (new byte[] { 172, 16, 0, 0 }, new byte[] { 255, 240, 0, 0 }),
        (new byte[] { 192, 168, 0, 0 }, new byte[] { 255, 255, 0, 0 }),
        (new byte[] { 169, 254, 0, 0 }, new byte[] { 255, 255, 0, 0 }),
        (new byte[] { 127, 0, 0, 0 }, new byte[] { 255, 0, 0, 0 }),
    };

    /// <summary>true si l'adresse appartient au réseau local ; toujours false pour une adresse publique ou IPv6.</summary>
    public static bool IsLocal(IPAddress? address)
    {
        if (address == null) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var bytes = address.GetAddressBytes();
        return Ranges.Any(r => Enumerable.Range(0, 4).All(i => (bytes[i] & r.Mask[i]) == r.Address[i]));
    }

    /// <summary>
    /// Adresses du PC joignables par un téléphone, la plus probable d'abord : une carte qui a une passerelle (box, routeur) passe avant les cartes virtuelles
    /// (machines virtuelles, WSL), qui n'en ont pas.
    /// </summary>
    public static IReadOnlyList<IPAddress> Addresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => n.GetIPProperties())
                .SelectMany(p => p.UnicastAddresses.Select(a => (a.Address, Gateway: p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))))
                .Where(a => IsLocal(a.Address) && !IPAddress.IsLoopback(a.Address))
                .OrderByDescending(a => a.Gateway).ThenBy(a => a.Address.GetAddressBytes()[0] == 169)
                .Select(a => a.Address).Distinct().ToList();
        }
        catch (NetworkInformationException ex)
        {
            Log.Warn("Adresses du réseau local illisibles : " + ex.Message);
            return new List<IPAddress>();
        }
    }
}
