using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core;

public sealed class PowerDisplaySnapshot
{
    // These copies belong to the cached display snapshot. Its public IPower
    // properties hand each consumer a separate copy so a HUD edit cannot alter
    // either this cached view or a database-owned redirect root.
    private readonly IPower? _basePower;
    private readonly IPower? _enhancedPower;
    private readonly IPower? _rootPowerBase;
    private readonly IPower? _rootPowerEnh;
    private PowerCalculationSnapshot? _previewCalculation;
    private PlannerCombatContext? _previewCombatContext;

    public PowerDisplaySnapshot(
        IPower? basePower,
        IPower? enhancedPower,
        IPower? rootPowerBase,
        IPower? rootPowerEnh,
        int historyIndex,
        bool baseWasResolvedForDisplay,
        bool enhancedWasResolvedForDisplay,
        bool baseWasPaddedOrRepaired,
        bool enhancedWasPaddedOrRepaired)
    {
        var copies = new Dictionary<IPower, IPower>(ReferenceEqualityComparer.Instance);
        IPower? Capture(IPower? source)
        {
            if (source == null)
                return null;
            if (!copies.TryGetValue(source, out var copy))
            {
                copy = new Power(source);
                copies.Add(source, copy);
            }

            return copy;
        }

        _basePower = Capture(basePower);
        _enhancedPower = Capture(enhancedPower);
        _rootPowerBase = Capture(rootPowerBase);
        _rootPowerEnh = Capture(rootPowerEnh);
        HistoryIndex = historyIndex;
        BaseWasResolvedForDisplay = baseWasResolvedForDisplay;
        EnhancedWasResolvedForDisplay = enhancedWasResolvedForDisplay;
        BaseWasPaddedOrRepaired = baseWasPaddedOrRepaired;
        EnhancedWasPaddedOrRepaired = enhancedWasPaddedOrRepaired;
    }

    public IPower? BasePower => _basePower == null ? null : new Power(_basePower);
    public IPower? EnhancedPower => _enhancedPower == null ? null : new Power(_enhancedPower);
    public IPower? RootPowerBase => _rootPowerBase == null ? null : new Power(_rootPowerBase);
    public IPower? RootPowerEnh => _rootPowerEnh == null ? null : new Power(_rootPowerEnh);
    public string? DescriptionPowerFullName => _rootPowerBase?.FullName ?? _basePower?.FullName;
    public int HistoryIndex { get; }
    public bool BaseWasResolvedForDisplay { get; }
    public bool EnhancedWasResolvedForDisplay { get; }
    public bool BaseWasPaddedOrRepaired { get; }
    public bool EnhancedWasPaddedOrRepaired { get; }
    // Selected powers read one published build evaluation. A picker preview has
    // no build entry, so it carries only its local power result and context.
    internal BuildCalculationSnapshot? BuildEvaluation { get; init; }
    internal PowerCalculationSnapshot? PowerCalculationSnapshot
    {
        get => _previewCalculation ??
               (HistoryIndex >= 0 && BuildEvaluation?.PowerSnapshots.Count > HistoryIndex
                   ? BuildEvaluation.PowerSnapshots[HistoryIndex]
                   : null);
        init => _previewCalculation = value;
    }
    internal CalculationContributionSnapshot? ContributionSnapshot =>
        BuildEvaluation?.PlayerActorSnapshot.Contributions;
    internal PlannerCombatContext? CombatContext
    {
        get => BuildEvaluation?.CombatContext ?? _previewCombatContext;
        init => _previewCombatContext = value;
    }
}
