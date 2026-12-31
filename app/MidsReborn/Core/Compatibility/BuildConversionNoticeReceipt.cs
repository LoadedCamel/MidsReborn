using System.Security.Cryptography;
using System.Text;
using Mids_Reborn.Core;

namespace Mids_Reborn.Core.Compatibility;

internal static class BuildConversionNoticeReceipt
{
    private const string ReceiptVersion = "v1";
    private const string FitnessConversionId = "legacy-fitness-to-inherent-v1";
    private const string AfterburnerConversionId = "homecoming-selectable-afterburner-to-grant-v1";
    private const string AssumedHomecomingLayoutId = "headerless-code-homecoming-3.8-layout-v1";

    internal static string ComputeSourceFingerprint(string sourcePayload)
    {
        var bytes = Encoding.UTF8.GetBytes(sourcePayload ?? string.Empty);
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    internal static bool ShouldShow(ConfigData config, CompatibilityLoadSummary summary)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(summary);
        var receiptKeys = GetReceiptKeys(summary);
        return receiptKeys.Count == 0 || receiptKeys.Any(key =>
            !config.HasAcknowledgedBuildConversionNotice(key));
    }

    internal static bool Acknowledge(ConfigData config, CompatibilityLoadSummary summary)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(summary);
        var changed = false;
        foreach (var receiptKey in GetReceiptKeys(summary))
        {
            if (config.HasAcknowledgedBuildConversionNotice(receiptKey)) continue;
            config.AcknowledgeBuildConversionNotice(receiptKey);
            changed = true;
        }

        return changed;
    }

    private static IReadOnlyList<string> GetReceiptKeys(CompatibilityLoadSummary summary)
    {
        if (!IsSha256(summary.SourceFingerprint)) return [];

        var conversionIds = new List<string>(3);
        if (summary.AssumedHistoricalLayout)
        {
            conversionIds.Add(AssumedHomecomingLayoutId);
        }
        if (summary.MigratedFitnessPowerCount > 0 || summary.RemovedLegacyFitnessPool)
        {
            conversionIds.Add(FitnessConversionId);
        }

        if (summary.MigratedAfterburnerPowerCount > 0 || summary.AddedGrantedAfterburner)
        {
            conversionIds.Add(AfterburnerConversionId);
        }

        return conversionIds
            .Select(conversionId => $"{ReceiptVersion}:{summary.SourceFingerprint}:{conversionId}")
            .ToArray();
    }

    private static bool IsSha256(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length == 64 && value.All(Uri.IsHexDigit);
}
