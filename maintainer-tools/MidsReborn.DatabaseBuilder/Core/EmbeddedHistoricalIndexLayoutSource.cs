using System.Reflection;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

internal static class EmbeddedHistoricalIndexLayoutSource
{
    private const string ResourcePrefix =
        "MidsReborn.DatabaseBuilder.Core.Inputs.Historical";

    public static IReadOnlyList<HistoricalDatabaseEpoch> Load(ProviderId provider)
    {
        var compressed = LoadCompressed(provider);
        return compressed.Length == 0 ? [] : HistoricalEpochBundleCodec.DecodeGzip(compressed).Epochs;
    }

    public static byte[] LoadCompressed(ProviderId provider)
    {
        var providerName = provider switch
        {
            ProviderId.Homecoming => "Homecoming",
            ProviderId.Rebirth => "Rebirth",
            _ => string.Empty
        };
        if (providerName.Length == 0)
            return [];

        var resourceName = $"{ResourcePrefix}.{providerName}.index-layouts-v1.json.gz";
        var assembly = typeof(EmbeddedHistoricalIndexLayoutSource).Assembly;
        using var stream = assembly.GetManifestResourceStream(resourceName)
                           ?? throw new InvalidDataException(
                               $"The embedded {provider} historical build-index catalog '{resourceName}' is missing.");
        using var target = new MemoryStream();
        stream.CopyTo(target);
        return target.ToArray();
    }
}
