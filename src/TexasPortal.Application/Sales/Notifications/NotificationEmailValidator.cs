using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Mail;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TexasPortal.Application.Sales.Notifications;

public sealed record EmailValidationResult(bool IsValid, string? ErrorMessage = null);

public enum DomainMxStatus
{
    Valid,
    NullMx,
    NonExistentDomain,
    NoMailRecords,
    LookupUnavailable
}

public sealed record DomainMxCheckResult(DomainMxStatus Status, string? Detail = null);

/// <summary>
/// Validates recipient email addresses before SMTP submission using syntax rules,
/// known dummy/disposable domains, and DNS MX (including RFC 7505 Null MX) verification.
/// </summary>
public static class NotificationEmailValidator
{
    private static readonly HashSet<string> BlockedDummyDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "example.com",
        "example.org",
        "example.net",
        "example.edu",
        "test.com",
        "test.org",
        "test.net",
        "dummy.com",
        "fake.com",
        "fakemail.com",
        "invalid.com",
        "na.com",
        "none.com",
        "noemail.com",
        "nomail.com",
        "localhost",
        "localhost.localdomain",
        "mailinator.com",
        "guerrillamail.com",
        "yopmail.com",
        "tempmail.com",
        "10minutemail.com",
        "trashmail.com",
        "sharklasers.com"
    };

    private static readonly string[] BlockedDomainSuffixes =
    {
        ".local",
        ".localhost",
        ".invalid",
        ".test",
        ".example"
    };

    private static readonly ConcurrentDictionary<string, (DateTime ExpiresAtUtc, DomainMxCheckResult Result)> MxCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(15);

    public static async Task<EmailValidationResult> ValidateAsync(
        string? email,
        CancellationToken ct = default,
        Func<string, CancellationToken, Task<DomainMxCheckResult>>? domainLookupOverride = null)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return new EmailValidationResult(false, "Recipient email address is empty.");
        }

        var trimmed = email.Trim();
        if (trimmed.Contains(' ') || trimmed.Contains("..", StringComparison.Ordinal))
        {
            return new EmailValidationResult(false, $"Invalid recipient email syntax: '{trimmed}'.");
        }

        if (!MailAddress.TryCreate(trimmed, out var parsed) ||
            !string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return new EmailValidationResult(false, $"Invalid recipient email syntax: '{trimmed}'.");
        }

        var host = parsed.Host?.Trim().TrimEnd('.').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(host) || !host.Contains('.'))
        {
            return new EmailValidationResult(false, $"Invalid recipient email domain: '{host}'.");
        }

        var labels = host.Split('.');
        var tld = labels[^1];
        if (tld.Length < 2 || Array.Exists(labels, l => l.Length == 0))
        {
            return new EmailValidationResult(false, $"Invalid recipient email domain: '{host}'.");
        }

        if (BlockedDummyDomains.Contains(host) || Array.Exists(BlockedDomainSuffixes, s => host.EndsWith(s, StringComparison.OrdinalIgnoreCase)))
        {
            return new EmailValidationResult(false, $"Dummy/disposable recipient email domain '{host}' is not deliverable.");
        }

        var mxResult = domainLookupOverride != null
            ? await domainLookupOverride(host, ct)
            : await CheckDomainMxCachedAsync(host, ct);
        return mxResult.Status switch
        {
            DomainMxStatus.NullMx => new EmailValidationResult(false, $"Invalid/dummy domain '{host}': domain publishes Null MX and does not accept email."),
            DomainMxStatus.NonExistentDomain => new EmailValidationResult(false, $"Invalid recipient domain '{host}': domain does not exist (NXDOMAIN)."),
            DomainMxStatus.NoMailRecords => new EmailValidationResult(false, $"Invalid recipient domain '{host}': no mail server (MX/A) DNS records found."),
            _ => new EmailValidationResult(true)
        };
    }

    private static async Task<DomainMxCheckResult> CheckDomainMxCachedAsync(string host, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        if (MxCache.TryGetValue(host, out var cached) && cached.ExpiresAtUtc > now)
        {
            return cached.Result;
        }

        var result = await QueryDomainMxDefaultAsync(host, ct);
        if (result.Status != DomainMxStatus.LookupUnavailable)
        {
            MxCache[host] = (now.Add(CacheDuration), result);
        }
        return result;
    }

    private static async Task<DomainMxCheckResult> QueryDomainMxDefaultAsync(string domain, CancellationToken ct)
    {
        try
        {
            foreach (var dnsServer in GetDnsServers())
            {
                try
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));

                    var response = await QueryMxPacketAsync(domain, dnsServer, timeoutCts.Token);
                    if (response != null)
                    {
                        if (response.Value.Rcode == 3)
                        {
                            return new DomainMxCheckResult(DomainMxStatus.NonExistentDomain);
                        }

                        if (response.Value.HasNullMx && !response.Value.HasValidMx)
                        {
                            return new DomainMxCheckResult(DomainMxStatus.NullMx);
                        }

                        if (response.Value.HasValidMx)
                        {
                            return new DomainMxCheckResult(DomainMxStatus.Valid);
                        }

                        if (response.Value.Rcode == 0)
                        {
                            // Fallback per RFC 5321 when no MX exists: check if host resolves A/AAAA
                            try
                            {
                                var addrs = await Dns.GetHostAddressesAsync(domain, timeoutCts.Token);
                                if (addrs.Length > 0)
                                {
                                    return new DomainMxCheckResult(DomainMxStatus.Valid, "Fallback A/AAAA record found.");
                                }
                            }
                            catch (SocketException)
                            {
                                return new DomainMxCheckResult(DomainMxStatus.NoMailRecords);
                            }

                            return new DomainMxCheckResult(DomainMxStatus.NoMailRecords);
                        }
                    }
                }
                catch
                {
                    // Try next DNS server
                }
            }
        }
        catch
        {
            // Fail open on unexpected network failures
        }

        return new DomainMxCheckResult(DomainMxStatus.LookupUnavailable);
    }

    private static IEnumerable<IPAddress> GetDnsServers()
    {
        var seen = new HashSet<IPAddress>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var addr in ni.GetIPProperties().DnsAddresses)
                {
                    if (addr.AddressFamily == AddressFamily.InterNetwork && seen.Add(addr))
                    {
                        yield return addr;
                    }
                }
            }
        }
        finally
        {
            // Also yield public resolvers as fallback
        }

        var cloudflare = IPAddress.Parse("1.1.1.1");
        if (seen.Add(cloudflare)) yield return cloudflare;
        var google = IPAddress.Parse("8.8.8.8");
        if (seen.Add(google)) yield return google;
    }

    internal readonly record struct DnsMxPacketParseResult(int Rcode, bool HasValidMx, bool HasNullMx);

    private static async Task<DnsMxPacketParseResult?> QueryMxPacketAsync(string domain, IPAddress dnsServer, CancellationToken ct)
    {
        var queryId = (ushort)Random.Shared.Next(1, ushort.MaxValue);
        var packet = BuildMxQueryPacket(queryId, domain);

        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Connect(dnsServer, 53);
        await udp.SendAsync(packet, ct);

        var receiveResult = await udp.ReceiveAsync(ct);
        return ParseMxResponsePacket(receiveResult.Buffer, queryId);
    }

    private static byte[] BuildMxQueryPacket(ushort queryId, string domain)
    {
        var bytes = new List<byte>(64)
        {
            (byte)(queryId >> 8), (byte)(queryId & 0xFF),
            0x01, 0x00, // Standard query with recursion desired
            0x00, 0x01, // QDCOUNT = 1
            0x00, 0x00, // ANCOUNT = 0
            0x00, 0x00, // NSCOUNT = 0
            0x00, 0x00  // ARCOUNT = 0
        };

        foreach (var label in domain.Split('.'))
        {
            var encoded = Encoding.ASCII.GetBytes(label);
            bytes.Add((byte)encoded.Length);
            bytes.AddRange(encoded);
        }
        bytes.Add(0x00); // Root label
        bytes.Add(0x00); bytes.Add(0x0F); // QTYPE = MX (15)
        bytes.Add(0x00); bytes.Add(0x01); // QCLASS = IN (1)
        return bytes.ToArray();
    }

    internal static DnsMxPacketParseResult? ParseMxResponsePacket(byte[] buf, ushort expectedQueryId)
    {
        if (buf.Length < 12) return null;
        var id = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(0, 2));
        if (id != expectedQueryId) return null;

        var flags = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(2, 2));
        var rcode = flags & 0x000F;
        var qdCount = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(4, 2));
        var anCount = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(6, 2));

        var offset = 12;
        for (var i = 0; i < qdCount; i++)
        {
            if (!SkipDnsName(buf, ref offset) || offset + 4 > buf.Length) return null;
            offset += 4;
        }

        var hasValidMx = false;
        var hasNullMx = false;

        for (var i = 0; i < anCount; i++)
        {
            if (!SkipDnsName(buf, ref offset) || offset + 10 > buf.Length) break;
            var type = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(offset, 2));
            var rdLength = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(offset + 8, 2));
            offset += 10;

            if (offset + rdLength > buf.Length) break;

            if (type == 15 && rdLength >= 3) // MX record: 2-byte preference + exchange name
            {
                var pref = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(offset, 2));
                var exchOffset = offset + 2;
                var firstLabelLen = exchOffset < offset + rdLength ? buf[exchOffset] : (byte)0;
                if (pref == 0 && firstLabelLen == 0)
                {
                    hasNullMx = true;
                }
                else
                {
                    hasValidMx = true;
                }
            }

            offset += rdLength;
        }

        return new DnsMxPacketParseResult(rcode, hasValidMx, hasNullMx);
    }

    private static bool SkipDnsName(byte[] buf, ref int offset)
    {
        var steps = 0;
        while (offset < buf.Length && steps++ < 64)
        {
            var len = buf[offset];
            if (len == 0)
            {
                offset++;
                return true;
            }
            if ((len & 0xC0) == 0xC0)
            {
                offset += 2;
                return offset <= buf.Length;
            }
            offset += 1 + len;
        }
        return false;
    }
}
