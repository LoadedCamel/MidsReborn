using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;

namespace Mids_Reborn.Core.PlannerRulesets;

// Keep earned and combat levels distinct. Exemplar planning can supply a lower combat level
// without changing the level at which an attuned enhancement gets its base schedule value.
internal readonly record struct PlannerLevelContext(int EarnedLevelZeroBased, int CombatLevelZeroBased)
{
    internal static PlannerLevelContext ForPlannerLevels(int earnedLevelZeroBased, int selectedLevelZeroBased) =>
        new(Math.Max(0, earnedLevelZeroBased),
            Math.Min(Math.Max(0, earnedLevelZeroBased), Math.Max(0, selectedLevelZeroBased)));

    internal static PlannerLevelContext Current
    {
        get
        {
            var evaluation = BuildEvaluationScope.Current;
            var selectedLevel = Math.Max(0,
                (evaluation?.ForceLevel ?? MidsContext.Config?.ForceLevel ?? Character.MaxLevel + 1) - 1);
            var earnedLevel = evaluation?.Level ?? MidsContext.Character?.Level ?? selectedLevel;
            return ForPlannerLevels(earnedLevel, selectedLevel);
        }
    }
}

internal static class EnhancementLevelPolicy
{
    // Slotting is a separate server rule, not the first level of the enhancement schedule.
    // An absent imported rule remains unknown rather than being inferred from the set range.
    internal static int? GetMinimumSlotLevelZeroBased(IEnhancement enhancement) =>
        (enhancement.GetPower() as Power)?.ImportedMinSlotLevelZeroBased;

    internal static bool UsesEarnedLevel(IEnhancement enhancement)
    {
        if (enhancement.TypeID is not (Enums.eType.InventO or Enums.eType.SetO))
        {
            return false;
        }

        return UsesEarnedLevel(enhancement, enhancement.GetPower());
    }

    private static bool UsesEarnedLevel(IEnhancement enhancement, IPower? power)
    {
        return (power as Power)?.UsesPlayerLevelForBoostMath == true ||
               power?.BoostUsePlayerLevel == true ||
               (enhancement.UID?.StartsWith("Attuned_", StringComparison.OrdinalIgnoreCase) ?? false) ||
               (enhancement.UID?.StartsWith("Superior_Attuned_", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    internal static int ResolveIoLevel(
        IEnhancement enhancement,
        int storedIoLevel,
        PlannerLevelContext context,
        int scheduleLevelCount) =>
        ResolveIoLevel(enhancement, storedIoLevel, context, scheduleLevelCount, out _);

    internal static int ResolveIoLevel(
        IEnhancement enhancement,
        int storedIoLevel,
        PlannerLevelContext context,
        int scheduleLevelCount,
        out bool isAttuned)
    {
        isAttuned = false;
        var lastScheduleLevel = Math.Max(0, scheduleLevelCount - 1);
        var storedLevel = Math.Clamp(storedIoLevel, 0, lastScheduleLevel);
        if (enhancement.TypeID is not (Enums.eType.InventO or Enums.eType.SetO))
        {
            return storedLevel;
        }

        var boostPower = enhancement.GetPower();
        var power = boostPower as Power;
        isAttuned = UsesEarnedLevel(enhancement, boostPower);
        var minimumLevel = Math.Clamp(enhancement.LevelMin, 0, lastScheduleLevel);
        var maximumLevel = Math.Clamp(enhancement.LevelMax, minimumLevel, lastScheduleLevel);
        if (isAttuned)
        {
            if (power?.ImportedMaxBoostLevelZeroBased is int importedMaximum)
            {
                maximumLevel = Math.Clamp(importedMaximum, minimumLevel, lastScheduleLevel);
            }
            else if (enhancement.TypeID == Enums.eType.SetO &&
                     enhancement.nIDSet >= 0 &&
                     enhancement.nIDSet < DatabaseAPI.Database.EnhancementSets.Count)
            {
                maximumLevel = Math.Clamp(
                    DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet].LevelMax,
                    minimumLevel,
                    lastScheduleLevel);
            }

            return Math.Clamp(context.EarnedLevelZeroBased, minimumLevel, maximumLevel);
        }

        if (power?.AllowsBoostersForBoostMath == true &&
            power.ImportedMaxBoostLevelZeroBased is int fixedMaximum)
        {
            maximumLevel = Math.Clamp(fixedMaximum, minimumLevel, maximumLevel);
        }

        return Math.Clamp(storedLevel, minimumLevel, maximumLevel);
    }
}
