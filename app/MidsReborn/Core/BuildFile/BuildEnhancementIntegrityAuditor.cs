using System.Text;
using Mids_Reborn.Core.BuildFile.DataModels;
using Mids_Reborn.Core.DatabaseSessions;
using MidsReborn.Data;

namespace Mids_Reborn.Core.BuildFile;

public enum BuildEnhancementIntegrityIssueKind
{
    MissingIdentity,
    InvalidForPower,
    InvalidSlotAssignment,
    InvalidMetadata
}

public sealed class BuildEnhancementIntegrityIssue
{
    public BuildEnhancementIntegrityIssueKind Kind { get; init; }
    public string PowerName { get; init; } = string.Empty;
    public int PowerIndex { get; init; }
    public int SlotIndex { get; init; }
    public bool IsFlipped { get; init; }
    public string EnhancementIdentity { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;

    public string Location => $"{PowerName} — slot {SlotIndex + 1}{(IsFlipped ? " (alternate)" : string.Empty)}";
}

public sealed class BuildEnhancementIntegrityReport
{
    public List<BuildEnhancementIntegrityIssue> Issues { get; } = [];
    public bool HasIssues => Issues.Count > 0;
    public int MissingCount => Issues.Count(issue => issue.Kind == BuildEnhancementIntegrityIssueKind.MissingIdentity);
    public int InvalidForPowerCount => Issues.Count(issue => issue.Kind == BuildEnhancementIntegrityIssueKind.InvalidForPower);
    public int InvalidSlotCount => Issues.Count(issue => issue.Kind == BuildEnhancementIntegrityIssueKind.InvalidSlotAssignment);
    public int InvalidMetadataCount => Issues.Count(issue => issue.Kind == BuildEnhancementIntegrityIssueKind.InvalidMetadata);

    public string BuildSummary()
    {
        var counts = new List<string>();
        if (MissingCount > 0) counts.Add($"{MissingCount} missing");
        if (InvalidForPowerCount > 0) counts.Add($"{InvalidForPowerCount} invalid for power");
        if (InvalidSlotCount > 0) counts.Add($"{InvalidSlotCount} invalid slot assignment");
        if (InvalidMetadataCount > 0) counts.Add($"{InvalidMetadataCount} invalid metadata");
        return string.Join(" • ", counts);
    }

    public string BuildDetailedReport()
    {
        var builder = new StringBuilder();
        builder.AppendLine("Mids Reborn build enhancement integrity report");
        builder.AppendLine($"Generated: {DateTime.Now:G}");
        builder.AppendLine($"Summary: {BuildSummary()}");
        builder.AppendLine();
        foreach (var issue in Issues)
        {
            builder.AppendLine($"[{issue.Kind}] {issue.Location}");
            builder.AppendLine($"  Enhancement: {issue.EnhancementIdentity}");
            builder.AppendLine($"  {issue.Detail}");
        }

        return builder.ToString();
    }
}

public sealed class BuildEnhancementIntegrityAuditor
{
    public BuildEnhancementIntegrityReport Audit(CharacterBuildData build)
    {
        ArgumentNullException.ThrowIfNull(build);
        var report = new BuildEnhancementIntegrityReport();
        var session = DatabaseSessionManager.Instance.Current;
        for (var powerIndex = 0; powerIndex < build.PowerEntries.Count; powerIndex++)
        {
            var powerData = build.PowerEntries[powerIndex];
            if (powerData == null) continue;

            var powerName = ResolvePowerName(session, powerData);
            var powerId = string.IsNullOrWhiteSpace(powerName) ? -1 : DatabaseAPI.PiDFromUidPower(powerName);
            var power = powerId >= 0 && powerId < DatabaseAPI.Database.Power.Length
                ? DatabaseAPI.Database.Power[powerId]
                : null;
            for (var slotIndex = 0; slotIndex < powerData.SlotEntries.Count; slotIndex++)
            {
                var slot = powerData.SlotEntries[slotIndex];
                AuditEnhancement(report, session, powerData.PowerName, powerIndex, slotIndex, false, slot.Enhancement, power);
                AuditEnhancement(report, session, powerData.PowerName, powerIndex, slotIndex, true, slot.FlippedEnhancement, power);
            }
        }

        return report;
    }

    public void AddRuntimeSlotIssues(BuildEnhancementIntegrityReport report, Build? runtimeBuild)
    {
        if (runtimeBuild == null) return;
        for (var powerIndex = 0; powerIndex < runtimeBuild.Powers.Count; powerIndex++)
        {
            var power = runtimeBuild.Powers[powerIndex];
            if (power?.Power == null) continue;
            for (var slotIndex = 0; slotIndex < power.Slots.Length; slotIndex++)
            {
                var enhancementId = power.Slots[slotIndex].Enhancement.Enh;
                if (enhancementId < 0) continue;
                var validation = DatabaseAPI.ValidateEnhancementSlot(runtimeBuild, powerIndex, slotIndex, enhancementId);
                if (validation.IsValid) continue;
                AddUnique(report, new BuildEnhancementIntegrityIssue
                {
                    Kind = BuildEnhancementIntegrityIssueKind.InvalidSlotAssignment,
                    PowerName = power.Power.FullName,
                    PowerIndex = powerIndex,
                    SlotIndex = slotIndex,
                    EnhancementIdentity = DatabaseAPI.Database.Enhancements[enhancementId].UID,
                    Detail = $"The assignment conflicts with another slot ({validation.Reason})."
                });
            }
        }
    }

    public BuildEnhancementIntegrityReport AuditRuntimeBuild(Build? runtimeBuild)
    {
        var report = new BuildEnhancementIntegrityReport();
        if (runtimeBuild == null) return report;
        for (var powerIndex = 0; powerIndex < runtimeBuild.Powers.Count; powerIndex++)
        {
            var power = runtimeBuild.Powers[powerIndex];
            if (power?.Power == null) continue;
            for (var slotIndex = 0; slotIndex < power.Slots.Length; slotIndex++)
            {
                AuditRuntimeSlot(report, runtimeBuild, power, powerIndex, slotIndex, false,
                    power.Slots[slotIndex].Enhancement.Enh);
                AuditRuntimeSlot(report, runtimeBuild, power, powerIndex, slotIndex, true,
                    power.Slots[slotIndex].FlippedEnhancement.Enh);
            }
        }

        return report;
    }

    private static void AuditRuntimeSlot(
        BuildEnhancementIntegrityReport report,
        Build build,
        PowerEntry power,
        int powerIndex,
        int slotIndex,
        bool flipped,
        int enhancementId)
    {
        if (enhancementId < 0) return;
        if (enhancementId >= DatabaseAPI.Database.Enhancements.Length)
        {
            report.Issues.Add(new BuildEnhancementIntegrityIssue
            {
                Kind = BuildEnhancementIntegrityIssueKind.MissingIdentity,
                PowerName = power.Power?.DisplayName ?? power.Name,
                PowerIndex = powerIndex,
                SlotIndex = slotIndex,
                IsFlipped = flipped,
                EnhancementIdentity = $"legacy index {enhancementId}",
                Detail = "The enhancement index does not exist in the active database."
            });
            return;
        }

        var validation = flipped
            ? DatabaseAPI.ValidateEnhancementForPower(power.Power, enhancementId)
            : DatabaseAPI.ValidateEnhancementSlot(build, powerIndex, slotIndex, enhancementId);
        if (validation.IsValid) return;
        report.Issues.Add(new BuildEnhancementIntegrityIssue
        {
            Kind = flipped
                ? BuildEnhancementIntegrityIssueKind.InvalidForPower
                : BuildEnhancementIntegrityIssueKind.InvalidSlotAssignment,
            PowerName = power.Power?.DisplayName ?? power.Name,
            PowerIndex = powerIndex,
            SlotIndex = slotIndex,
            IsFlipped = flipped,
            EnhancementIdentity = DatabaseAPI.Database.Enhancements[enhancementId].UID,
            Detail = $"The legacy assignment is not valid in the active database ({validation.Reason})."
        });
    }

    public bool NormalizeInvalidMetadata(CharacterBuildData build)
    {
        var changed = false;
        foreach (var enhancement in build.PowerEntries
                     .Where(power => power != null)
                     .SelectMany(power => power!.SlotEntries)
                     .SelectMany(slot => new[] { slot.Enhancement, slot.FlippedEnhancement })
                     .Where(enhancement => enhancement != null))
        {
            if (!Enum.TryParse<Enums.eEnhGrade>(enhancement!.Grade, true, out _))
            {
                enhancement.Grade = Enums.eEnhGrade.None.ToString();
                changed = true;
            }

            if (!Enum.TryParse<Enums.eEnhRelative>(enhancement.RelativeLevel, true, out _))
            {
                enhancement.RelativeLevel = Enums.eEnhRelative.Even.ToString();
                changed = true;
            }

            var normalizedLevel = Math.Clamp(enhancement.IoLevel, 0,
                Math.Max(0, DatabaseAPI.Database.MultIO.Length - 1));
            if (normalizedLevel != enhancement.IoLevel)
            {
                enhancement.IoLevel = normalizedLevel;
                changed = true;
            }
        }

        return changed;
    }

    private static void AuditEnhancement(
        BuildEnhancementIntegrityReport report,
        DatabaseSession session,
        string serializedPowerName,
        int powerIndex,
        int slotIndex,
        bool flipped,
        EnhancementData? data,
        IPower? power)
    {
        if (data == null || string.IsNullOrWhiteSpace(data.Uid) && string.IsNullOrWhiteSpace(data.EnhancementKey)) return;
        var identity = string.IsNullOrWhiteSpace(data.EnhancementKey) ? data.Uid : data.EnhancementKey;
        var uid = DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
            session,
            RecordKind.Enhancement,
            data.EnhancementKey,
            data.Uid,
            "canonical_id",
            "name");
        var enhancementId = DatabaseAPI.Database.Enhancements.TryFindIndex(enhancement =>
            enhancement != null && string.Equals(enhancement.UID, uid, StringComparison.OrdinalIgnoreCase));
        if (enhancementId < 0)
        {
            report.Issues.Add(new BuildEnhancementIntegrityIssue
            {
                Kind = BuildEnhancementIntegrityIssueKind.MissingIdentity,
                PowerName = serializedPowerName,
                PowerIndex = powerIndex,
                SlotIndex = slotIndex,
                IsFlipped = flipped,
                EnhancementIdentity = identity,
                Detail = "The enhancement is not present in the active database and will be removed during normalization."
            });
            return;
        }

        var powerValidation = DatabaseAPI.ValidateEnhancementForPower(power, enhancementId);
        if (!powerValidation.IsValid)
        {
            report.Issues.Add(new BuildEnhancementIntegrityIssue
            {
                Kind = BuildEnhancementIntegrityIssueKind.InvalidForPower,
                PowerName = serializedPowerName,
                PowerIndex = powerIndex,
                SlotIndex = slotIndex,
                IsFlipped = flipped,
                EnhancementIdentity = identity,
                Detail = $"This enhancement cannot be assigned to the power ({powerValidation.Reason})."
            });
        }

        var metadataProblems = new List<string>();
        if (!Enum.TryParse<Enums.eEnhGrade>(data.Grade, true, out _)) metadataProblems.Add($"grade '{data.Grade}'");
        if (!Enum.TryParse<Enums.eEnhRelative>(data.RelativeLevel, true, out _)) metadataProblems.Add($"relative level '{data.RelativeLevel}'");
        if (data.IoLevel < 0 || data.IoLevel >= DatabaseAPI.Database.MultIO.Length) metadataProblems.Add($"IO level {data.IoLevel}");
        if (metadataProblems.Count > 0)
        {
            report.Issues.Add(new BuildEnhancementIntegrityIssue
            {
                Kind = BuildEnhancementIntegrityIssueKind.InvalidMetadata,
                PowerName = serializedPowerName,
                PowerIndex = powerIndex,
                SlotIndex = slotIndex,
                IsFlipped = flipped,
                EnhancementIdentity = identity,
                Detail = $"Invalid {string.Join(", ", metadataProblems)} will be normalized."
            });
        }
    }

    private static string ResolvePowerName(DatabaseSession session, PowerData data)
    {
        return DatabaseBuildSnapshotService.ResolveRuntimeIdentity(
            session,
            RecordKind.Power,
            data.PowerKey,
            data.PowerName);
    }

    private static void AddUnique(BuildEnhancementIntegrityReport report, BuildEnhancementIntegrityIssue issue)
    {
        if (report.Issues.Any(existing =>
                AreEquivalentValidationKinds(existing.Kind, issue.Kind) &&
                (existing.PowerName.Equals(issue.PowerName, StringComparison.OrdinalIgnoreCase) ||
                 string.IsNullOrWhiteSpace(existing.PowerName) &&
                 string.IsNullOrWhiteSpace(issue.PowerName) &&
                 existing.PowerIndex == issue.PowerIndex) &&
                existing.SlotIndex == issue.SlotIndex &&
                existing.IsFlipped == issue.IsFlipped)) return;
        report.Issues.Add(issue);
    }

    private static bool AreEquivalentValidationKinds(
        BuildEnhancementIntegrityIssueKind left,
        BuildEnhancementIntegrityIssueKind right)
    {
        if (left == right) return true;
        return left is BuildEnhancementIntegrityIssueKind.InvalidForPower or
                   BuildEnhancementIntegrityIssueKind.InvalidSlotAssignment &&
               right is BuildEnhancementIntegrityIssueKind.InvalidForPower or
                   BuildEnhancementIntegrityIssueKind.InvalidSlotAssignment;
    }
}
