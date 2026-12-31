using System.Globalization;
using Mids_Reborn.Core;
using Mids_Reborn.Core.PlannerRulesets;

namespace MidsReborn.DatabaseBuilder.Core.DomainCompilation;

internal static class ImportedStackPolicyNormalizer
{
    // SCORE attribmod.h PowerEvent IDs are not the legacy Mids bit mask.
    internal static bool TryMapSuppressionEvent(string raw, out Enums.eSuppress flag)
    {
        flag = Enums.eSuppress.None;
        if (!int.TryParse(raw.Split(':')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) return false;
        flag = id switch
        {
            0 => Enums.eSuppress.ActivatedPower,
            1 => Enums.eSuppress.ActivateAttackClick,
            2 => Enums.eSuppress.Attacked,
            3 => Enums.eSuppress.AttackedNoException,
            4 => Enums.eSuppress.Helped,
            12 => Enums.eSuppress.AttackedByOther,
            15 => Enums.eSuppress.HitByOther,
            17 => Enums.eSuppress.HitByFoe,
            21 => Enums.eSuppress.Damaged,
            23 => Enums.eSuppress.Stunned,
            24 => Enums.eSuppress.Immobilized,
            25 => Enums.eSuppress.Held,
            26 => Enums.eSuppress.Sleep,
            27 => Enums.eSuppress.Terrorized,
            28 => Enums.eSuppress.Confused,
            29 => Enums.eSuppress.Untouchable,
            33 => Enums.eSuppress.Knocked,
            37 => Enums.eSuppress.MissionObjectClick,
            41 => Enums.eSuppress.CommandedPet,
            47 => Enums.eSuppress.PseudoPetAttacked,
            48 => Enums.eSuppress.PseudoPetHelped,
            _ => Enums.eSuppress.None
        };
        return flag != Enums.eSuppress.None;
    }

    internal static Enums.eSuppress GetSuppressionFlags(IEnumerable<string> events) => events.Aggregate(
        Enums.eSuppress.None, (flags, raw) => TryMapSuppressionEvent(raw, out var flag) ? flags | flag : flags);

    public static ImportedStackPolicy FromTemplate(OmniEffectTemplate template)
    {
        var suppressEvents = template.SuppressEvents
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var stackKey = (template.StackKey ?? string.Empty).Trim();
        var rawStack = (template.Stack ?? string.Empty).Trim();
        var rawCasterStack = (template.CasterStack ?? string.Empty).Trim();
        var stackLimit = template.StackLimit;
        var hasImportedMetadata =
            !string.IsNullOrWhiteSpace(rawStack) ||
            !string.IsNullOrWhiteSpace(rawCasterStack) ||
            stackLimit > 0 ||
            !string.IsNullOrWhiteSpace(stackKey) ||
            suppressEvents.Length > 0;

        if (!hasImportedMetadata)
        {
            return ImportedStackPolicy.Default;
        }

        return new ImportedStackPolicy(
            ParseMode(rawStack),
            ParseCasterMode(rawCasterStack),
            stackLimit > 0 ? stackLimit : 0,
            stackKey,
            suppressEvents,
            rawStack,
            rawCasterStack,
            HasImportedMetadata: true);
    }

    public static Enums.eStacking ToCompatibilityStacking(ImportedStackPolicy policy)
    {
        return policy.HasImportedMetadata && policy.Mode == ImportedStackMode.Stack
            ? Enums.eStacking.Yes
            : Enums.eStacking.No;
    }

    private static ImportedStackMode ParseMode(string? value)
    {
        var normalized = Normalize(value);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return ImportedStackMode.Unknown;
        }

        return normalized switch
        {
            // SCORE attribmod.h ordinals; our Unknown member shifts the runtime enum.
            // This declares current contributions, not Continuous expiration/tick simulation.
            "stack" or "0" => ImportedStackMode.Stack,
            "ignore" or "1" => ImportedStackMode.Ignore,
            "extend" or "2" => ImportedStackMode.Extend,
            "replace" or "3" => ImportedStackMode.Replace,
            "overlap" or "4" => ImportedStackMode.Overlap,
            "stackthenignore" or "5" => ImportedStackMode.StackThenIgnore,
            "refresh" or "6" => ImportedStackMode.Refresh,
            "refreshtocount" or "7" => ImportedStackMode.RefreshToCount,
            "maximize" or "8" => ImportedStackMode.Maximize,
            "suppress" or "9" => ImportedStackMode.Suppress,
            "continuous" or "10" => ImportedStackMode.Continuous,
            _ => ImportedStackMode.Unknown
        };
    }

    private static ImportedCasterStackMode ParseCasterMode(string? value)
    {
        var normalized = Normalize(value);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return ImportedCasterStackMode.Unknown;
        }

        return normalized switch
        {
            "individual" or "0" => ImportedCasterStackMode.Individual,
            "collective" or "1" => ImportedCasterStackMode.Collective,
            _ => ImportedCasterStackMode.Unknown
        };
    }

    private static string Normalize(string? value)
    {
        return (value ?? string.Empty)
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Trim()
            .ToLowerInvariant();
    }
}
