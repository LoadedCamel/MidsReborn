using System;
using System.Collections.Generic;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core.Omni;

internal enum ImportedPowerPolicyDiagnosticCategory
{
    AppliedNow = 0,
    PreservedRuntimeOnly = 1,
    DeferredFutureMechanics = 2,
    UnknownInput = 3
}

internal sealed record ImportedPowerPolicyDiagnosticEntry(
    ImportedPowerPolicyDiagnosticCategory Category,
    string FieldName,
    string Detail);

internal static class ImportedPowerPolicyDiagnostics
{
    public static IReadOnlyList<ImportedPowerPolicyDiagnosticEntry> DescribeRuntime(Power power, ServerRulesProfile? profile)
    {
        var entries = new List<ImportedPowerPolicyDiagnosticEntry>();
        AppendProcDiagnostics(entries,
            power.ProcPolicy,
            recognizedProcAllowed: power.ProcPolicy.Eligibility != ImportedProcEligibilityMode.Unknown,
            hasProcInput: !power.ProcPolicy.IsDefault,
            profile);
        AppendLifetimeDiagnostics(entries, power);
        AppendBoostDiagnostics(entries, power);

        if (power.OmniStackingLifetime != null)
        {
            entries.Add(new ImportedPowerPolicyDiagnosticEntry(
                ImportedPowerPolicyDiagnosticCategory.PreservedRuntimeOnly,
                "stacking_lifetime",
                power.OmniStackingLifetime.Value.ToString()));
        }

        return entries;
    }

    private static void AppendProcDiagnostics(
        ICollection<ImportedPowerPolicyDiagnosticEntry> target,
        ImportedProcPolicy policy,
        bool recognizedProcAllowed,
        bool hasProcInput,
        ServerRulesProfile? profile)
    {
        if (!hasProcInput)
        {
            return;
        }

        var category = recognizedProcAllowed
            ? ImportedPowerPolicyDiagnosticCategory.AppliedNow
            : ImportedPowerPolicyDiagnosticCategory.UnknownInput;
        var detail = $"eligibility={policy.Eligibility}, allowance={policy.Allowance}, main_target_only={policy.MainTargetOnly}, ignore_chain_effect={policy.IgnoreChainEffect}, ignore_over_cap={policy.IgnoreOverCap}";
        if (policy.IgnoreOverCap)
        {
            var overCapMode = profile?.ProcOverCapHandling.ToString() ?? ProcOverCapHandlingMode.PreservedOnly.ToString();
            detail += $", over_cap_mode={overCapMode}";
        }

        if (!recognizedProcAllowed && !string.IsNullOrWhiteSpace(policy.RawEligibilityValue))
        {
            detail += $", raw={policy.RawEligibilityValue}";
        }

        target.Add(new ImportedPowerPolicyDiagnosticEntry(category, "proc_allowed", detail));
    }

    private static void AppendLifetimeDiagnostics(
        ICollection<ImportedPowerPolicyDiagnosticEntry> target,
        Power power)
    {
        if (power.MaxPowerLifetime.HasValue)
        {
            target.Add(new ImportedPowerPolicyDiagnosticEntry(
                ImportedPowerPolicyDiagnosticCategory.PreservedRuntimeOnly,
                "max_power_lifetime",
                power.MaxPowerLifetime.Value.ToString()));
        }

        if (power.MaxPowerLifetimeInGame.HasValue)
        {
            target.Add(new ImportedPowerPolicyDiagnosticEntry(
                ImportedPowerPolicyDiagnosticCategory.PreservedRuntimeOnly,
                "max_power_lifetime_ingame",
                power.MaxPowerLifetimeInGame.Value.ToString()));
        }
    }

    private static void AppendBoostDiagnostics(
        ICollection<ImportedPowerPolicyDiagnosticEntry> target,
        Power power)
    {
        if (!power.HasImportedBoostPolicy)
        {
            return;
        }

        if (power.AllowedBoostSetCategories.Count > 0)
        {
            target.Add(new ImportedPowerPolicyDiagnosticEntry(
                ImportedPowerPolicyDiagnosticCategory.AppliedNow,
                "allowed_boostset_cats",
                string.Join(", ", power.AllowedBoostSetCategories)));
        }

        var details = new List<string>
        {
            $"boostable={power.BoostBoostable}",
            $"attuned={power.BoostUsePlayerLevel}"
        };
        if (power.BoostMinSlotLevel.HasValue) details.Add($"min_slot_level={power.BoostMinSlotLevel}");
        if (power.BoostMaxSlotLevel.HasValue) details.Add($"max_slot_level={power.BoostMaxSlotLevel}");
        if (power.BoostMinimumUseLevel.HasValue) details.Add($"minimum_use_level={power.BoostMinimumUseLevel}");
        if (power.BoostMaximumUseLevel.HasValue) details.Add($"maximum_use_level={power.BoostMaximumUseLevel}");
        if (power.BoostMaxBoostLevel.HasValue) details.Add($"max_boost_level={power.BoostMaxBoostLevel}");
        if (power.LinkedGlobalBonusPowerNames.Count > 0)
            details.Add($"global_bonuses={string.Join(", ", power.LinkedGlobalBonusPowerNames)}");
        target.Add(new ImportedPowerPolicyDiagnosticEntry(
            ImportedPowerPolicyDiagnosticCategory.AppliedNow,
            "boost_info.planner_fields",
            string.Join("; ", details)));
        if (power.UnmodeledBoostInfoFields.Count > 0)
            target.Add(new ImportedPowerPolicyDiagnosticEntry(
                ImportedPowerPolicyDiagnosticCategory.DeferredFutureMechanics,
                "boost_info.unmodeled",
                string.Join(", ", power.UnmodeledBoostInfoFields)));
    }

}
