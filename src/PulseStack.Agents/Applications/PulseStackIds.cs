using System.Security.Cryptography;
using System.Text;

namespace PulseStack.Agents.Applications;

/// <summary>Deterministic (name-based, RFC 4122 version 5) identities for declared assets.</summary>
internal static class PulseStackIds
{
    private static readonly Guid Namespace = new("6f1c2d3e-5a47-4b8e-9c10-7d2e4a8b1f53");

    public static Guid Create(params string[] parts)
    {
        if (parts.Any(part => part.Contains('\u001f')))
        {
            throw new ArgumentException(
                "ID parts cannot contain the U+001F unit separator.", nameof(parts));
        }

        return CreateVersion5(Namespace, string.Join('\u001f', parts));
    }

    public static Guid CreateVersion5(Guid namespaceId, string value)
    {
        var name = Encoding.UTF8.GetBytes(value);
        var namespaceBytes = ToNetworkOrder(namespaceId.ToByteArray());

        var input = new byte[namespaceBytes.Length + name.Length];
        namespaceBytes.CopyTo(input, 0);
        name.CopyTo(input, namespaceBytes.Length);

        var hash = SHA1.HashData(input);
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);

        return new Guid(ToNetworkOrder(bytes));
    }

    // Guid stores its first three fields little-endian; RFC 4122 hashing uses big-endian.
    // The swap is its own inverse.
    private static byte[] ToNetworkOrder(byte[] bytes)
    {
        var result = (byte[])bytes.Clone();
        (result[0], result[3]) = (result[3], result[0]);
        (result[1], result[2]) = (result[2], result[1]);
        (result[4], result[5]) = (result[5], result[4]);
        (result[6], result[7]) = (result[7], result[6]);
        return result;
    }
}
