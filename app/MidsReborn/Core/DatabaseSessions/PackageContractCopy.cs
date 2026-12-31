namespace Mids_Reborn.Core.DatabaseSessions;

internal static class PackageContractCopy
{
    public static T Clone<T>(T source)
    {
        using var stream = new MemoryStream();
        ProtoBuf.Serializer.Serialize(stream, source);
        stream.Position = 0;
        return ProtoBuf.Serializer.Deserialize<T>(stream);
    }
}
