using System.Security.Cryptography;
using ProtoBuf;

namespace MidsReborn.Data;

internal static class PackageSerialization
{
    public static byte[] Serialize<T>(T value)
    {
        using var stream = new MemoryStream();
        Serialize(stream, value);
        return stream.ToArray();
    }

    public static void Serialize<T>(Stream destination, T value) =>
        Serializer.Serialize(destination, value);

    public static T Deserialize<T>(Stream stream) => Serializer.Deserialize<T>(stream);

    public static T Clone<T>(T value)
    {
        using var stream = new MemoryStream(Serialize(value), writable: false);
        return Deserialize<T>(stream);
    }

    public static string Sha256(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static async Task<string> Sha256Async(Stream stream, CancellationToken cancellationToken)
    {
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
