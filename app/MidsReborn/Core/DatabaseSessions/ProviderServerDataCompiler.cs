using MidsReborn.Data;

namespace Mids_Reborn.Core.DatabaseSessions;

internal static class ProviderServerDataCompiler
{
    public static ServerData Compile(ProviderPackage package, bool strict)
    {
        var blocks = package.RuntimeParameters.Blocks
            .GroupBy(block => block.Category)
            .ToDictionary(group => group.Key, group => group.First());
        var result = new ServerData
        {
            MaxSlots = package.Progression.CharacterLevels.Sum(row => Math.Max(0, row.EnhancementSlotPicks)),
            EnableInherentSlotting = false,
            HealthSlots = 0,
            HealthSlot1Level = 0,
            HealthSlot2Level = 0,
            StaminaSlots = 0,
            StaminaSlot1Level = 0,
            StaminaSlot2Level = 0
        };

        var enabledIncarnates = TextValues(blocks, RuntimeParameterCategory.IncarnateBranches, "enabled");
        if (strict && enabledIncarnates.Count == 0)
        {
            throw new InvalidDataException("The provider runtime profile has no explicit enabled Incarnate branches.");
        }

        foreach (var incarnate in result.EnabledIncarnates.Keys.ToArray())
        {
            result.EnabledIncarnates[incarnate] = enabledIncarnates.Count > 0
                ? enabledIncarnates.Contains(incarnate, StringComparer.OrdinalIgnoreCase)
                : package.Projections.Any(projection => projection.Surface == PlannerSurface.Incarnate &&
                                                       projection.DisplayGroup.Equals(incarnate, StringComparison.OrdinalIgnoreCase));
        }
        return result;
    }

    private static IReadOnlyList<string> TextValues(
        IReadOnlyDictionary<RuntimeParameterCategory, RuntimeParameterBlock> blocks,
        RuntimeParameterCategory category,
        string name)
    {
        return blocks.GetValueOrDefault(category)?.Text
                   .FirstOrDefault(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Values ?? [];
    }

}
