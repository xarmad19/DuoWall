using System;
using System.Linq;
using System.Net.NetworkInformation;

namespace DuoWall.Core.Services;

/// <summary>
/// Strictly filters Windows network adapters down to physical wired Ethernet cards,
/// excluding Wi-Fi, Bluetooth PAN, VPN/tunnels, loopback, and virtual adapters even
/// when disabled or given custom user connection names.
/// </summary>
public static class EthernetAdapterClassifier
{
    private static readonly string[] ExcludedKeywords =
    {
        "wi-fi", "wifi", "wireless", "wlan", "802.11", "wi-fi direct",
        "bluetooth", "personal area network", "bthpan",
        "wan miniport", "kernel debugger", "loopback",
        "virtual", "vmware", "virtualbox", "hyper-v", "vethernet", "km-test",
        "tap-windows", "tap adapter", "tap-win", "wintun",
        "wireguard", "openvpn", "nordlynx", "zerotier", "tailscale", "hamachi", "radmin",
        "tunnel", "vpn", "teredo", "isatap",
        "remote ndis", "npcap", "winpcap"
    };

    private static readonly string[] WiredDescriptionMarkers =
    {
        "ethernet", "gbe", "gigabit", "fast ethernet", "lan controller",
        "10/100", "2.5g", "5gbe", "10gbe",
        "i219", "i225", "i226", "rtl8111", "rtl8125", "rtl8168"
    };

    public static bool IsPhysicalEthernet(
        string name,
        string? description,
        string? adapterType,
        bool? physicalAdapter,
        string? pnpDeviceId,
        NetworkInterfaceType? managedType)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        string combined = $"{name} {description} {adapterType}".ToLowerInvariant();
        if (ExcludedKeywords.Any(keyword => combined.Contains(keyword, StringComparison.Ordinal)))
            return false;

        if (!string.IsNullOrWhiteSpace(pnpDeviceId))
        {
            string pnp = pnpDeviceId.Trim();
            if (pnp.StartsWith("BTH\\", StringComparison.OrdinalIgnoreCase) ||
                pnp.StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase) ||
                pnp.StartsWith("SWD\\", StringComparison.OrdinalIgnoreCase) ||
                pnp.Contains("BTHPAN", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (physicalAdapter == false)
            return false;

        if (managedType.HasValue)
        {
            return managedType.Value is NetworkInterfaceType.Ethernet
                or NetworkInterfaceType.GigabitEthernet
                or NetworkInterfaceType.FastEthernetFx
                or NetworkInterfaceType.FastEthernetT
                or NetworkInterfaceType.Ethernet3Megabit;
        }

        if (!string.IsNullOrWhiteSpace(adapterType) &&
            adapterType.Contains("ethernet", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (WiredDescriptionMarkers.Any(marker => combined.Contains(marker, StringComparison.Ordinal)))
            return true;

        // A disabled PCI physical NIC with non-wireless/non-Bluetooth drivers (e.g. renamed Ethernet port)
        return physicalAdapter == true &&
               !string.IsNullOrWhiteSpace(pnpDeviceId) &&
               pnpDeviceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase);
    }
}
