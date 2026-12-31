using System;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core;

// Mutable working arrays live only for one calculation. Toon may read them
// while expressions are evaluated, then retains the published snapshot alone.
internal sealed class PowerCalculationResult
{
    internal IPower?[] BasePowers { get; set; } = Array.Empty<IPower?>();
    internal IPower?[] AssembledBasePowers { get; set; } = Array.Empty<IPower?>();
    internal IPower?[] MathPowers { get; set; } = Array.Empty<IPower?>();
    internal IPower?[] PreBuffPowers { get; set; } = Array.Empty<IPower?>();
    internal IPower?[] BuffedPowers { get; set; } = Array.Empty<IPower?>();
    internal int ActorAggregationBuildCount { get; set; }
    internal int ReusedAssemblyPowerCount { get; set; }
    // The calculator mutates these structs through ref aliases while building
    // this result; keeping them here avoids a second bucket owner.
    internal Enums.BuffsX SelfEnhanceBuckets;
    internal Enums.BuffsX SelfBuffBuckets;
    internal PlannerCombatContext CombatContext { get; set; } = PlannerCombatContext.Default;
    internal BuildCalculationSnapshot? CalculationSnapshot { get; set; }
    internal ActorPowerAssemblyResult? ActorAssembly { get; set; }
    internal PlannerPowerAssemblyCache? PowerAssemblyCache { get; set; }
}
