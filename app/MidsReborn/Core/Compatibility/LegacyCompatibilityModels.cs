using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace Mids_Reborn.Core.Compatibility
{
    public enum LegacyLineage
    {
        Unknown = 0,
        Homecoming = 1,
        Rebirth = 2,
        Thunderspy = 3
    }

    internal enum LegacyMapKind
    {
        Power = 0,
        Enhancement = 1,
        EnhancementSet = 2
    }

    internal enum LegacyEnhancementEncoding
    {
        None = 0,
        NormalLike = 1,
        InventLike = 2
    }

    internal sealed record LegacyMapEntry(
        LegacyMapKind Kind,
        int? StaticIndex,
        string LegacyName,
        string LegacyFullName,
        string CurrentTarget,
        int SourceLine,
        MidsReborn.Data.LegacyResolutionMethod ResolutionMethod = MidsReborn.Data.LegacyResolutionMethod.None);

    public sealed class CompatibilityFailureItem
    {
        public string Category { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public int? PowerIndex { get; set; }
        public int? SlotIndex { get; set; }
        public int? StaticIndex { get; set; }
        public string LegacyName { get; set; } = string.Empty;
        public string LegacyFullName { get; set; } = string.Empty;
        public string CurrentTarget { get; set; } = string.Empty;
    }

    public sealed class CompatibilityFailureReport
    {
        public string Title { get; set; } = "Compatibility Load Failed";
        public string SourceName { get; set; } = string.Empty;
        public LegacyLineage Lineage { get; set; } = LegacyLineage.Unknown;
        public string LegacyTag { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public List<CompatibilityFailureItem> Items { get; } = [];

        public bool HasItems => Items.Count > 0;

        public string BuildDisplayMessage()
        {
            var lines = new List<string>();
            if (!string.IsNullOrWhiteSpace(Summary))
            {
                lines.Add(Summary.Trim());
            }

            if (!string.IsNullOrWhiteSpace(LegacyTag))
            {
                var versionLabel = Title.Contains("Legacy", StringComparison.OrdinalIgnoreCase)
                    ? "Legacy version"
                    : "Build database version";
                lines.Add($"{versionLabel}: {LegacyTag}");
            }

            if (HasItems)
            {
                lines.Add(string.Empty);
                foreach (var item in Items.Take(10))
                {
                    lines.Add("- " + item.Message);
                }

                if (Items.Count > 10)
                {
                    lines.Add($"- ...and {Items.Count - 10} more issue(s).");
                }
            }

            return string.Join(Environment.NewLine, lines.Where(line => line != null));
        }

        public string BuildDiagnosticJson()
        {
            return JsonConvert.SerializeObject(this, Formatting.Indented);
        }
    }

    public sealed class CompatibilityLoadSummary
    {
        [JsonIgnore]
        public string SourceFingerprint { get; set; } = string.Empty;

        public string SourceName { get; set; } = string.Empty;
        public LegacyLineage Lineage { get; set; } = LegacyLineage.Unknown;
        public string LegacyTag { get; set; } = string.Empty;
        public int RemappedPowerCount { get; set; }
        public int RemappedEnhancementCount { get; set; }
        public int MigratedFitnessPowerCount { get; set; }
        public bool RemovedLegacyFitnessPool { get; set; }
        public int MigratedAfterburnerPowerCount { get; set; }
        public int RefundedAfterburnerPurchasedSlotCount { get; set; }
        public int RemovedAfterburnerEnhancementCount { get; set; }
        public bool AddedGrantedAfterburner { get; set; }
        public int RemovedLegacySpeedPhaseCount { get; set; }
        public bool AssumedHistoricalLayout { get; set; }

        public bool HasUserVisibleChanges =>
            AssumedHistoricalLayout || MigratedFitnessPowerCount > 0 || RemovedLegacyFitnessPool ||
            MigratedAfterburnerPowerCount > 0 || AddedGrantedAfterburner;

        public bool HasChanges =>
            AssumedHistoricalLayout ||
            RemappedPowerCount > 0 ||
            RemappedEnhancementCount > 0 ||
            MigratedFitnessPowerCount > 0 ||
            RemovedLegacyFitnessPool ||
            MigratedAfterburnerPowerCount > 0 ||
            AddedGrantedAfterburner ||
            RemovedLegacySpeedPhaseCount > 0;

        public string BuildDisplayMessage()
        {
            if (!HasUserVisibleChanges)
            {
                return string.Empty;
            }

            var lines = new List<string>();
            if (AssumedHistoricalLayout)
            {
                lines.Add("This build code did not identify its Mids version. Mids used the Homecoming 3.8 database indexes to load it. Check its powers and enhancement slots before saving.");
            }
            if (MigratedFitnessPowerCount > 0)
            {
                lines.Add(
                    $"Legacy Fitness pool powers were moved to the current inherent Fitness set. {MigratedFitnessPowerCount} old power pick(s) were cleared from the main build grid and their slots/enhancements were kept on the inherent versions.");
            }

            if (RemovedLegacyFitnessPool)
            {
                lines.Add("The obsolete Fitness pool itself was removed from the build.");
            }

            if (MigratedAfterburnerPowerCount > 0)
            {
                var slotText = RefundedAfterburnerPurchasedSlotCount == 1
                    ? "1 purchased enhancement slot was refunded"
                    : $"{RefundedAfterburnerPurchasedSlotCount} purchased enhancement slots were refunded";
                lines.Add(
                    $"The old selectable Afterburner power was removed from the main build grid and its power pick was refunded. {slotText}. " +
                    "Homecoming now grants Afterburner automatically from Fly and displays it in the Inherent section.");

                if (RemovedAfterburnerEnhancementCount > 0)
                {
                    lines.Add(
                        $"{RemovedAfterburnerEnhancementCount} enhancement selection(s) attached to the obsolete chosen Afterburner entry were removed because the granted Afterburner is not slottable.");
                }
            }

            if (MigratedFitnessPowerCount > 0 ||
                RemovedLegacyFitnessPool ||
                MigratedAfterburnerPowerCount > 0 ||
                AddedGrantedAfterburner)
            {
                lines.Add("You will likely want to revisit or respec this build to use the refunded power picks and correct any powers that are placed in a way not possible in-game.");
            }

            return string.Join(Environment.NewLine + Environment.NewLine, lines);
        }
    }
}
