using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Magizine.Shared.Security;

/// <summary>
/// In Development, a loopback frontend origin is also reachable from other devices on the LAN
/// through this machine's private IPv4 addresses. Production keeps the exact configured origins.
/// </summary>
public static class DevelopmentCorsOrigins
{
    public static string[] Expand(string[] origins, bool isDevelopment)
    {
        if (!isDevelopment || origins.Length == 0)
        {
            return origins;
        }

        var expanded = new HashSet<string>(origins, StringComparer.OrdinalIgnoreCase);
        var localHosts = LocalHostNames();

        foreach (var origin in origins)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || !IsLoopbackHost(uri.Host))
            {
                continue;
            }

            foreach (var host in localHosts)
            {
                expanded.Add(BuildOrigin(uri, host));
            }
        }

        return [.. expanded];
    }

    private static bool IsLoopbackHost(string host)
        => host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
           || host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
           || host.Equals("::1", StringComparison.OrdinalIgnoreCase)
           || host.Equals("[::1]", StringComparison.OrdinalIgnoreCase);

    private static List<string> LocalHostNames()
    {
        var hosts = new List<string> { "localhost", "127.0.0.1", "[::1]" };

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            foreach (var address in nic.GetIPProperties().UnicastAddresses)
            {
                if (address.Address.AddressFamily != AddressFamily.InterNetwork
                    || IPAddress.IsLoopback(address.Address))
                {
                    continue;
                }

                var ip = address.Address.ToString();
                if (ip.StartsWith("169.254.", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!hosts.Contains(ip, StringComparer.OrdinalIgnoreCase))
                {
                    hosts.Add(ip);
                }
            }
        }

        return hosts;
    }

    private static string BuildOrigin(Uri origin, string host)
    {
        var builder = new UriBuilder(origin.Scheme, host, origin.IsDefaultPort ? -1 : origin.Port);
        return builder.Uri.GetLeftPart(UriPartial.Authority);
    }
}
