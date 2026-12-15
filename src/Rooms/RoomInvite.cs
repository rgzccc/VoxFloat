using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace VoxFloat.Rooms;

internal sealed record LocalAddress(string Label, IPAddress Address)
{
    public override string ToString() => Label;

    public static List<LocalAddress> Available()
    {
        List<LocalAddress> results = [];
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
            {
                var props = nic.GetIPProperties();
                foreach (var address in props.UnicastAddresses.Select(u => u.Address))
                {
                    if (!RoomInvite.IsPrivate(address) || results.Any(a => a.Address.Equals(address))) continue;
                    var item = new LocalAddress($"{address}  ·  {nic.Name}", address);
                    if (props.GatewayAddresses.Count != 0) results.Insert(0, item);
                    else results.Add(item);
                }
            }
        }
        catch (NetworkInformationException) { }
        results.Add(new("127.0.0.1  ·  仅此电脑测试", IPAddress.Loopback));
        return results;
    }
}

/// <summary>Version + private IPv4 + port + a 128-bit secret + pinned SHA256 of the room certificate.</summary>
internal sealed class RoomInvite(IPEndPoint endpoint, byte[] pin)
{
    internal IPEndPoint Endpoint { get; } = endpoint;
    private readonly byte[] _pin = pin;
    private byte[] _secret = RandomNumberGenerator.GetBytes(16);
    internal string Ticket => Convert.ToHexString(_secret);
    internal void Rotate() => _secret = RandomNumberGenerator.GetBytes(16);

    internal bool Matches(string? ticket) => ticket is { Length: 32 } &&
        CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(Ticket),
            System.Text.Encoding.ASCII.GetBytes(ticket));

    internal bool Validate(X509Certificate? cert) => cert != null &&
        CryptographicOperations.FixedTimeEquals(cert.GetCertHash(HashAlgorithmName.SHA256), _pin);

    internal string Encode()
    {
        Span<byte> data = stackalloc byte[54];
        Endpoint.Address.GetAddressBytes().CopyTo(data);
        BinaryPrimitives.WriteUInt16BigEndian(data[4..], (ushort)Endpoint.Port);
        _secret.CopyTo(data[6..]);
        _pin.CopyTo(data[22..]);
        return "VF1-" + Convert.ToBase64String(data).Replace('+', '-').Replace('/', '_');
    }

    internal static RoomInvite Decode(string input)
    {
        var code = input.Trim();
        Span<byte> data = stackalloc byte[54];
        if (code.Length != 76 || !code.StartsWith("VF1-", StringComparison.Ordinal) ||
            !Convert.TryFromBase64String(code[4..].Replace('-', '+').Replace('_', '/'), data, out var count) || count != data.Length)
            throw new InvalidDataException("邀请格式不正确，请粘贴完整的 VF1 邀请。");
        var address = new IPAddress(data[..4]);
        var port = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
        if (!IsPrivate(address) || port < 1024)
            throw new InvalidDataException("仅支持本机、局域网或虚拟局域网邀请。");
        return new(new(address, port), data[22..].ToArray()) { _secret = data[6..22].ToArray() };
    }

    internal static bool IsPrivate(IPAddress address) => address.AddressFamily == AddressFamily.InterNetwork &&
        address.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _]
            or [100, >= 64 and <= 127, _, _] or [127, 0, 0, 1];
}
