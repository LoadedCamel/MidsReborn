using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;

namespace Mids_Reborn.Core;

/// <summary>
/// Completed assembly-stage templates retained between revisions. Reuse is deliberately
/// limited to proc-only mutations whose database, context, powers, and slotting are
/// otherwise byte-for-byte equivalent. Enhanced and post-buff math is never cached:
/// every revision reapplies build-wide contributions to all powers.
/// </summary>
internal sealed class PlannerPowerAssemblyCache
{
    public PlannerPowerAssemblyCache(
        CalculationInputSnapshot input,
        IPower?[] basePowers,
        IPower?[] assembledBasePowers)
    {
        Input = input;
        BasePowers = ClonePowers(basePowers);
        AssembledBasePowers = ClonePowers(assembledBasePowers);
    }

    public CalculationInputSnapshot Input { get; }
    public IPower?[] BasePowers { get; }
    public IPower?[] AssembledBasePowers { get; }

    private static IPower?[] ClonePowers(IEnumerable<IPower?> powers) =>
        powers.Select(power => power == null ? null : new Power(power)).ToArray();

    public static bool[]? CreateReuseMap(
        PlannerPowerAssemblyCache? previous,
        CalculationInputSnapshot? current,
        int expectedPowerCount)
    {
        if (previous == null ||
            current == null ||
            !IsProcOnly(current.MutationKind) ||
            previous.BasePowers.Length != expectedPowerCount ||
            previous.AssembledBasePowers.Length != expectedPowerCount ||
            previous.Input.Powers.Count != current.Powers.Count ||
            current.Powers.Count != expectedPowerCount ||
            !HasEquivalentContext(previous.Input.Key, current.Key) ||
            !previous.Input.PowersetIds.SequenceEqual(current.PowersetIds))
        {
            return null;
        }

        var reuse = new bool[expectedPowerCount];
        var changedProcCount = 0;
        for (var index = 0; index < expectedPowerCount; index++)
        {
            var oldPower = previous.Input.Powers[index];
            var newPower = current.Powers[index];
            if (!EquivalentExceptProc(oldPower, newPower))
            {
                return null;
            }

            if (oldPower.ProcIncluded != newPower.ProcIncluded)
            {
                changedProcCount++;
                continue;
            }

            reuse[index] = true;
        }

        return changedProcCount > 0 ? reuse : null;
    }

    private static bool IsProcOnly(BuildMutationKind mutationKind)
    {
        const BuildMutationKind allowed =
            BuildMutationKind.ProcToggle |
            BuildMutationKind.DerivedRefresh;
        return mutationKind.HasFlag(BuildMutationKind.ProcToggle) &&
               (mutationKind & ~allowed) == BuildMutationKind.None;
    }

    private static bool HasEquivalentContext(CalculationKey previous, CalculationKey current)
    {
        return previous.DatabaseGeneration == current.DatabaseGeneration &&
               previous.ArchetypeId == current.ArchetypeId &&
               previous.Origin == current.Origin &&
               previous.ExemplarLevel == current.ExemplarLevel &&
               previous.ConfigurationFingerprint == current.ConfigurationFingerprint &&
               previous.CombatContextFingerprint == current.CombatContextFingerprint &&
               previous.ExternalPowerState == current.ExternalPowerState;
    }

    private static bool EquivalentExceptProc(
        CalculationPowerInput previous,
        CalculationPowerInput current)
    {
        return previous.HistoryIndex == current.HistoryIndex &&
               previous.Level == current.Level &&
               previous.PowersetId == current.PowersetId &&
               previous.PowerId == current.PowerId &&
               previous.StatIncluded == current.StatIncluded &&
               previous.Active == current.Active &&
               previous.VariableValue == current.VariableValue &&
               previous.PlannerInputs.Count == current.PlannerInputs.Count &&
               previous.PlannerInputs.All(item => current.PlannerInputs.TryGetValue(item.Key, out var value) && value == item.Value) &&
               previous.Slots.SequenceEqual(current.Slots);
    }
}
