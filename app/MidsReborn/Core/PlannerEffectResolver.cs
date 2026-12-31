using System.Text;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core;

public sealed class PlannerEffectResolutionContext
{
    public const int DefaultMaxExpansionDepth = 5;

    public PlannerEffectResolutionContext(bool useRulesetDefaults = true)
    {
        if (!useRulesetDefaults)
        {
            return;
        }

        var defaults = DatabaseAPI.GetPlannerRuleset().CreateDefaultResolutionContext();
        HistoryIndex = defaults.HistoryIndex;
        StackingOverride = defaults.StackingOverride;
        ApplyRedirects = defaults.ApplyRedirects;
        AbsorbPetEffects = defaults.AbsorbPetEffects;
        ExpandGrantPowers = defaults.ExpandGrantPowers;
        ExpandExecutePowers = defaults.ExpandExecutePowers;
        IncludeTrace = defaults.IncludeTrace;
        MaxExpansionDepth = defaults.MaxExpansionDepth;
    }

    public int HistoryIndex { get; init; } = -1;
    public int StackingOverride { get; init; } = -1;
    public bool ApplyRedirects { get; init; }
    public bool AbsorbPetEffects { get; init; }
    public bool ExpandGrantPowers { get; init; }
    public bool ExpandExecutePowers { get; init; }
    public bool IncludeTrace { get; init; }
    public int MaxExpansionDepth { get; init; } = DefaultMaxExpansionDepth;
    public Build? ActiveBuild { get; init; }
    public ConfigData.CombatContext? CombatContext { get; init; }
    public Enums.ePvX? DeclaredPvMode { get; init; }

    internal Build? ResolveBuild() =>
        ActiveBuild ?? BuildEvaluationScope.Current?.Build ?? MidsContext.Character?.CurrentBuild;

    internal ConfigData.CombatContext ResolveCombatContext()
    {
        return CombatContext ??
               ResolveBuild()?.CombatContextState?.CombatContextSettings ??
               BuildEvaluationScope.Current?.CombatContext ??
               MidsContext.Config?.CombatContextSettings ??
               new ConfigData.CombatContext();
    }

    internal bool ResolveIsPvp()
    {
        return DeclaredPvMode switch
        {
            Enums.ePvX.PvP => true,
            Enums.ePvX.PvE => false,
            _ => BuildEvaluationScope.Current?.IsPvp ?? MidsContext.Config?.Inc.DisablePvE == true
        };
    }
}

public sealed class PlannerEffectTraceEntry
{
    public PlannerEffectTraceEntry(string step, string message)
    {
        Step = step;
        Message = message;
    }

    public string Step { get; }
    public string Message { get; }

    public override string ToString()
    {
        return $"{Step}: {Message}";
    }
}

public enum PlannerEffectExpansionKind
{
    GrantPower,
    ExecutePower
}

public enum PlannerEffectExpansionStatus
{
    Expanded,
    PreservedRuntimeOrTarget,
    PreservedUnresolved,
    PreservedEmptyTarget,
    PreservedMaxDepth,
    PreservedCycle,
    PreservedInactive
}

public sealed class PlannerEffectExpansionEvent
{
    public PlannerEffectExpansionEvent(
        PlannerEffectExpansionKind kind,
        PlannerEffectExpansionStatus status,
        string ownerPower,
        string targetPower,
        Enums.eToWho target,
        float chance,
        float ppm,
        float delay,
        float duration,
        int ticks,
        int conditionCount,
        int childEffectCount)
    {
        Kind = kind;
        Status = status;
        OwnerPower = ownerPower;
        TargetPower = targetPower;
        Target = target;
        Chance = chance;
        Ppm = ppm;
        Delay = delay;
        Duration = duration;
        Ticks = ticks;
        ConditionCount = conditionCount;
        ChildEffectCount = childEffectCount;
    }

    public PlannerEffectExpansionKind Kind { get; }
    public PlannerEffectExpansionStatus Status { get; }
    public string OwnerPower { get; }
    public string TargetPower { get; }
    public Enums.eToWho Target { get; }
    public float Chance { get; }
    public float Ppm { get; }
    public float Delay { get; }
    public float Duration { get; }
    public int Ticks { get; }
    public int ConditionCount { get; }
    public int ChildEffectCount { get; }
}

public sealed class PlannerEffectResolution
{
    public PlannerEffectResolution(
        IPower resolvedPower,
        IPower? selectedRedirectPower,
        IReadOnlyList<PlannerEffectTraceEntry> trace,
        IReadOnlyList<PlannerEffectExpansionEvent> expansionEvents,
        IReadOnlyList<PlannerEffectTraceEntry> diagnostics)
    {
        ResolvedPower = resolvedPower;
        SelectedRedirectPower = selectedRedirectPower;
        Trace = trace;
        ExpansionEvents = expansionEvents;
        Diagnostics = diagnostics;
    }

    public IPower ResolvedPower { get; }
    public IPower? SelectedRedirectPower { get; }
    public IReadOnlyList<PlannerEffectTraceEntry> Trace { get; }
    public IReadOnlyList<PlannerEffectExpansionEvent> ExpansionEvents { get; }
    public IReadOnlyList<PlannerEffectTraceEntry> Diagnostics { get; }

    public string FormatTrace()
    {
        if (Trace.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var entry in Trace)
        {
            builder.AppendLine(entry.ToString());
        }

        return builder.ToString();
    }
}

public static class PlannerEffectResolver
{
    public static PlannerEffectResolution ResolvePower(IPower sourcePower, PlannerEffectResolutionContext? context = null)
    {
        context ??= new PlannerEffectResolutionContext();
        var trace = new List<PlannerEffectTraceEntry>();
        var diagnostics = new List<PlannerEffectTraceEntry>();
        var expansionEvents = new List<PlannerEffectExpansionEvent>();
        var resolvedPower = new Power(sourcePower);
        IPower? selectedRedirectPower = null;

        if (context.ApplyRedirects && !resolvedPower.AppliedPowersOverride)
        {
            var redirected = ResolveRedirect(resolvedPower, context, trace, diagnostics);
            if (redirected != null)
            {
                var level = resolvedPower.Level;
                var stacks = resolvedPower.Stacks;
                selectedRedirectPower = redirected;
                resolvedPower = new Power(redirected)
                {
                    Level = level,
                    Active = sourcePower.Active,
                    Stacks = stacks,
                    // The selected shell owns the build-wide on/off decision.
                    // Keep it on the calculation copy after choosing a payload.
                    ClickBuff = sourcePower.ClickBuff
                };
            }

            resolvedPower.AppliedPowersOverride = true;
        }

        PlannerResolvedEffectSemantics.MarkBaseEffects(resolvedPower.Effects);

        if (context.AbsorbPetEffects && !resolvedPower.AbsorbedPetEffects)
        {
            trace.Add(new PlannerEffectTraceEntry("EntCreate", $"Absorbing pseudo pet effects for {resolvedPower.FullName}."));
            resolvedPower.AbsorbPetEffects(ResolvePetStacking(sourcePower, context), pseudoOnly: true);
        }

        if (resolvedPower.ClickBuff && context.AbsorbPetEffects)
            ProjectOwnerAuras(resolvedPower, context, trace);

        ExpandEffects(resolvedPower, context, trace, expansionEvents);
        SetEffectPower(resolvedPower);
        CaptureOwnerCombatSettings(resolvedPower, context);

        return new PlannerEffectResolution(
            resolvedPower,
            selectedRedirectPower,
            context.IncludeTrace ? trace : Array.Empty<PlannerEffectTraceEntry>(),
            context.IncludeTrace ? expansionEvents : Array.Empty<PlannerEffectExpansionEvent>(),
            diagnostics);
    }

    private static void ProjectOwnerAuras(IPower owner, PlannerEffectResolutionContext context,
        List<PlannerEffectTraceEntry> trace)
    {
        var effects = owner.Effects.ToList();

        // A pseudo-pet's Auto ally aura includes its creator. The ordinary
        // absorbed Target row remains available for ally previews; this Self
        // copy is the owner's contribution when the click-buff is enabled.
        foreach (var child in owner.Effects.Where(effect =>
                     effect.ToWho == Enums.eToWho.Target &&
                     effect.HasResolvedEffectKind(PlannerResolvedEffectKind.PseudoPetChild) &&
                     !effect.HasResolvedEffectKind(PlannerResolvedEffectKind.ConditionalPseudoPetChild)))
        {
            var source = ResolveAbsorbedAuraSource(child);
            if (source is not { PowerType: Enums.ePowerType.Auto_ } ||
                !source.EntitiesAffected.HitsFriends() || source.EntitiesAffected.HitsFoes())
                continue;
            var self = CloneEffect(child);
            self.ToWho = Enums.eToWho.Self;
            effects.Add(self);
        }

        foreach (var wrapper in owner.Effects.OfType<Effect>().Where(effect =>
                     effect.EffectType == Enums.eEffectType.EntCreate &&
                     effect.NamedEmitterPowerNames.Length > 0))
        {
            foreach (var name in wrapper.NamedEmitterPowerNames)
            {
                var emitter = DatabaseAPI.GetPowerByFullName(name);
                if (emitter is not { PowerType: Enums.ePowerType.Auto_ } ||
                    !emitter.EntitiesAffected.HitsFriends() || emitter.EntitiesAffected.HitsFoes() ||
                    emitter.EffectArea != Enums.eEffectArea.Sphere)
                    continue;

                foreach (var effect in emitter.Effects.Where(effect => effect.ToWho == Enums.eToWho.Target))
                {
                    var ally = CloneEffect(effect);
                    InheritEffectMetadata(wrapper, ally, inheritToWho: false);
                    ally.AddResolvedEffectKind(PlannerResolvedEffectKind.PseudoPetChild);
                    effects.Add(ally);
                    var self = CloneEffect(ally);
                    self.ToWho = Enums.eToWho.Self;
                    effects.Add(self);
                }
                trace.Add(new PlannerEffectTraceEntry("OwnerAura", $"{owner.FullName} includes {name} while its click-buff is active."));
            }
        }

        // Traps Time Bomb redirects to an alternate placement payload. The
        // remote-bomb mode is not live build state; the enabled click-buff
        // explicitly assumes the placed bomb's Auto ally aura is in range.
        if (owner.FullName.EndsWith("_Buff.Traps.Time_Bomb", StringComparison.OrdinalIgnoreCase))
        {
            var placement = owner.Effects
                .Where(effect => effect.EffectType == Enums.eEffectType.PowerRedirect &&
                                 effect.Override.EndsWith(".Remote_Bomb_Self", StringComparison.OrdinalIgnoreCase))
                .Select(effect => DatabaseAPI.GetPowerByFullName(effect.Override))
                .FirstOrDefault(power => power != null);
            if (placement != null)
            {
                var placed = new Power(placement) { ClickBuff = true };
                placed.AbsorbPetEffects(ResolvePetStacking(owner, context), pseudoOnly: true);
                foreach (var child in placed.Effects.Where(effect =>
                             effect.ToWho == Enums.eToWho.Target &&
                             effect.HasResolvedEffectKind(PlannerResolvedEffectKind.PseudoPetChild) &&
                             !effect.HasResolvedEffectKind(PlannerResolvedEffectKind.ConditionalPseudoPetChild)))
                {
                    var source = ResolveAbsorbedAuraSource(child);
                    if (source is not { PowerType: Enums.ePowerType.Auto_ } ||
                        !source.EntitiesAffected.HitsFriends() || source.EntitiesAffected.HitsFoes())
                        continue;
                    var self = CloneEffect(child);
                    self.ToWho = Enums.eToWho.Self;
                    // Repeated aura pulses refresh one current buff; their
                    // tick count is not a stack count in a static build.
                    self.Ticks = 0;
                    // The exported Temporal Bubble group has chance zero; the
                    // enabled planner bubble is the explicit post-detonation
                    // scenario, not an attempt to simulate that trigger.
                    if (child.OmniSource.Contains(".Temporal_Bubble:", StringComparison.OrdinalIgnoreCase) &&
                        self.BaseProbability <= 0f)
                        self.BaseProbability = 1f;
                    if (self is Effect scenarioEffect)
                    {
                        // The build planner has no target token state. Assume
                        // the owner lacks the speed-blocking token in this
                        // declared aura-active scenario.
                        scenarioEffect.AdvancedConditions.Rows.RemoveAll(row =>
                            row.EvaluationMode == AdvancedConditionEvaluationMode.ReportOnly &&
                            row.RawExpression.Trim().Equals("!target.TokenOwned?(Power_DisallowSpeedBoost)",
                                StringComparison.OrdinalIgnoreCase));
                        scenarioEffect.NormalizeConditionState();
                    }
                    effects.Add(self);
                }
            }
        }

        owner.Effects = effects.ToArray();
    }

    private static IPower? ResolveAbsorbedAuraSource(IEffect child)
    {
        if (child.Absorbed_Power_nID >= 0 && child.Absorbed_Power_nID < DatabaseAPI.Database.Power.Length)
            return DatabaseAPI.Database.Power[child.Absorbed_Power_nID];
        // Entity powers are not selectable and may have no runtime static index.
        // The imported provenance still identifies their exact source power.
        var source = child.OmniSource.Split(':', 2)[0];
        return string.IsNullOrWhiteSpace(source) ? null : DatabaseAPI.GetPowerByFullName(source);
    }

    private static int ResolvePetStacking(IPower sourcePower, PlannerEffectResolutionContext context)
    {
        if (context.StackingOverride >= 0) return context.StackingOverride;
        var build = context.ActiveBuild;
        var historyIndex = context.HistoryIndex;
        if (build == null || historyIndex < 0 || historyIndex >= build.Powers.Count ||
            build.Powers[historyIndex]?.NIDPower != sourcePower.PowerIndex)
        {
            // With no owner build, Power.AbsorbPetEffects uses the calculation
            // copy's own Stacks. Never consult the selected UI character here.
            return -1;
        }

        return build.Powers[historyIndex]!.GetPlannerStackCount();
    }

    public static IPower ApplyRedirect(
        IPower sourcePower,
        List<PlannerEffectTraceEntry>? trace = null,
        PlannerEffectResolutionContext? context = null)
    {
        context ??= new PlannerEffectResolutionContext();
        var redirected = ResolveRedirect(sourcePower, context, trace, trace);
        if (redirected == null)
        {
            return sourcePower;
        }

        var level = sourcePower.Level;
        var stacks = sourcePower.Stacks;
        return new Power(redirected)
        {
            Level = level,
            Active = sourcePower.Active,
            Stacks = stacks,
            ClickBuff = sourcePower.ClickBuff
        };
    }

    public static void ExpandEffects(
        IPower power,
        PlannerEffectResolutionContext? context = null,
        List<PlannerEffectTraceEntry>? trace = null,
        List<PlannerEffectExpansionEvent>? expansionEvents = null)
    {
        context ??= new PlannerEffectResolutionContext();

        var expanded = power.Effects.Select(CloneEffect).ToList();
        PlannerResolvedEffectSemantics.MarkBaseEffects(expanded);
        var expansionPath = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(power.FullName))
        {
            expansionPath.Add(power.FullName);
        }
        if (context.ExpandGrantPowers)
        {
            expanded = ExpandGrantPowerEffects(power, power, expanded, context, trace, expansionEvents, expansionPath, 0);
        }

        if (context.ExpandExecutePowers && !power.AppliedExecutes)
        {
            expanded = ExpandExecutePowerEffects(power, power, expanded, context, trace, expansionEvents, expansionPath, 0);
        }

        power.Effects = expanded.ToArray();
        power.HasGrantPowerEffect = power.Effects.Any(effect => effect.EffectType == Enums.eEffectType.GrantPower);
        power.AppliedExecutes = context.ExpandExecutePowers;
        SetEffectPower(power);
    }

    public static AdvancedConditionSet MergeConditions(AdvancedConditionSet? parent, AdvancedConditionSet? child)
    {
        var merged = new AdvancedConditionSet();
        AppendRows(merged, parent);
        AppendRows(merged, child);
        return merged;
    }

    public static void InheritEffectMetadata(IEffect parent, IEffect child, bool inheritToWho = true, IPower? owner = null)
    {
        if (inheritToWho &&
            child.EffectType != Enums.eEffectType.GrantPower &&
            parent.EffectType == Enums.eEffectType.GrantPower)
        {
            if (child.ToWho == Enums.eToWho.Unspecified)
            {
                child.ToWho = parent.ToWho;
            }
        }
        else if (inheritToWho &&
                 child.EffectType != Enums.eEffectType.GrantPower &&
                 child.ToWho == Enums.eToWho.Unspecified)
        {
            child.ToWho = parent.ToWho;
        }

        child.isEnhancementEffect = parent.isEnhancementEffect;
        if (parent.Enhancement != null && child.Enhancement == null)
        {
            child.Enhancement = parent.Enhancement;
        }
        child.BaseProbability = ClampProbability(child.BaseProbability * parent.BaseProbability);
        child.DelayedTime += parent.DelayedTime;
        if (child.PvMode == Enums.ePvX.Any && parent.PvMode != Enums.ePvX.Any)
        {
            child.PvMode = parent.PvMode;
        }
        child.Absorbed_Effect = child.Absorbed_Effect || parent.Absorbed_Effect;
        child.Absorbed_Power_nID = parent.Absorbed_Power_nID > -1 ? parent.Absorbed_Power_nID : child.Absorbed_Power_nID;
        child.Absorbed_PowerType = parent.Absorbed_PowerType;
        child.Absorbed_Class_nID = parent.Absorbed_Class_nID > -1 ? parent.Absorbed_Class_nID : child.Absorbed_Class_nID;

        if (parent.ProcsPerMinute > 0 && child.ProcsPerMinute <= 0)
        {
            child.ProcsPerMinute = parent.ProcsPerMinute;
        }

        if (parent.isEnhancementEffect &&
            (parent.IgnoreScaling || parent.IsFromProc) &&
            child is Effect childEffect)
        {
            childEffect.ProcContributionFlags |= ProcContributionFlags.InheritedFromProcWrapper |
                                                 ProcContributionFlags.ChildResultView;
            if (PlannerProcSupport.IsAssumedActiveProcEffect(parent))
            {
                childEffect.ProcContributionFlags |=
                    ProcContributionFlags.AssumedActiveByPlannerToggle;
            }
            if (parent.EffectType == Enums.eEffectType.ExecutePower)
            {
                childEffect.ProcContributionFlags |= ProcContributionFlags.ChainExpandedView;
            }
        }

        if (!string.IsNullOrWhiteSpace(parent.EffectId) && string.IsNullOrWhiteSpace(child.EffectId))
        {
            child.EffectId = parent.EffectId;
        }

        foreach (var tag in parent.EffectTags.Where(tag => !string.IsNullOrWhiteSpace(tag)))
        {
            if (!child.EffectTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                child.EffectTags.Add(tag);
            }
        }

        if (parent.Ticks > 0 && child.Ticks == 0)
        {
            child.Ticks = parent.Ticks;
        }

        if (parent is Effect { ApplicationPeriodSeconds: > 0f } parentEffect &&
            child is Effect { ApplicationPeriodSeconds: <= 0f } timedChild)
        {
            timedChild.ApplicationPeriodSeconds = parentEffect.ApplicationPeriodSeconds;
        }

        if (parent.nDuration > 0)
        {
            child.nDuration = parent.nDuration;
        }

        if (parent.AdvancedConditions is { Rows.Count: > 0 })
        {
            child.AdvancedConditions = MergeConditions(parent.AdvancedConditions, child.AdvancedConditions);
            child.NormalizeConditionState();
        }

        if (owner != null &&
            parent.EffectType == Enums.eEffectType.GrantPower &&
            parent.GrantBoosted)
        {
            child.Absorbed_Effect = true;
            child.Absorbed_Power_nID = owner.PowerIndex > -1 ? owner.PowerIndex : child.Absorbed_Power_nID;
            child.Absorbed_PowerType = owner.PowerType;
            if (child.Absorbed_Class_nID < 0 && owner.GetPowerSet() is { nArchetype: >= 0 } powerset)
            {
                child.Absorbed_Class_nID = powerset.nArchetype;
            }
        }
    }

    private static List<IEffect> ExpandGrantPowerEffects(
        IPower owner,
        IPower activationRoot,
        IReadOnlyList<IEffect> sourceEffects,
        PlannerEffectResolutionContext context,
        List<PlannerEffectTraceEntry>? trace,
        List<PlannerEffectExpansionEvent>? expansionEvents,
        HashSet<string> expansionPath,
        int depth)
    {
        if (depth > context.MaxExpansionDepth)
        {
            trace?.Add(new PlannerEffectTraceEntry("GrantPower", $"{owner.FullName}: max expansion depth reached; preserving remaining grants."));
            foreach (var grant in sourceEffects.Where(e => e.EffectType == Enums.eEffectType.GrantPower))
            {
                expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.GrantPower, PlannerEffectExpansionStatus.PreservedMaxDepth, owner, grant, childEffectCount: 0));
            }

            return sourceEffects.Select(CloneEffect).ToList();
        }

        var expanded = new List<IEffect>();
        foreach (var effect in sourceEffects)
        {
            if (effect.EffectType != Enums.eEffectType.GrantPower)
            {
                expanded.Add(CloneEffect(effect));
                continue;
            }

            if (!IsStaticallyBuildRelevantRelationship(effect, context, excludeTarget: true, out var relationshipActive))
            {
                var status = relationshipActive
                    ? PlannerEffectExpansionStatus.PreservedRuntimeOrTarget
                    : PlannerEffectExpansionStatus.PreservedInactive;
                var reason = relationshipActive ? "target/runtime" : "inactive or unsupported";
                trace?.Add(new PlannerEffectTraceEntry("GrantPower", $"{owner.FullName}: preserving {reason} grant '{FormatPowerReference(effect)}'."));
                expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.GrantPower, status, owner, effect, childEffectCount: 0));
                expanded.Add(CloneEffect(effect));
                continue;
            }

            if (!TryResolveReferencedPower(effect, out var grantedPower))
            {
                trace?.Add(new PlannerEffectTraceEntry("GrantPower", $"{owner.FullName}: unresolved grant target '{FormatPowerReference(effect)}'; preserving wrapper."));
                expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.GrantPower, PlannerEffectExpansionStatus.PreservedUnresolved, owner, effect, childEffectCount: 0));
                expanded.Add(CloneEffect(effect));
                continue;
            }

            if (!string.IsNullOrWhiteSpace(grantedPower.FullName) && expansionPath.Contains(grantedPower.FullName))
            {
                trace?.Add(new PlannerEffectTraceEntry("GrantPower", $"{owner.FullName}: cycle detected through {grantedPower.FullName}; preserving wrapper."));
                expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.GrantPower, PlannerEffectExpansionStatus.PreservedCycle, owner, effect, childEffectCount: 0, grantedPower.FullName));
                expanded.Add(CloneEffect(effect));
                continue;
            }

            var childEffects = new Power(grantedPower).Effects.Select(CloneEffect).ToList();
            if (childEffects.Count == 0)
            {
                trace?.Add(new PlannerEffectTraceEntry("GrantPower", $"{owner.FullName}: grant target {grantedPower.FullName} has no effects; preserving wrapper."));
                expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.GrantPower, PlannerEffectExpansionStatus.PreservedEmptyTarget, owner, effect, childEffectCount: 0));
                expanded.Add(CloneEffect(effect));
                continue;
            }

            var addedToPath = !string.IsNullOrWhiteSpace(grantedPower.FullName) && expansionPath.Add(grantedPower.FullName);
            childEffects = ExpandGrantPowerEffects(grantedPower, activationRoot, childEffects, context, trace, expansionEvents, expansionPath, depth + 1);
            childEffects = ExpandExecutePowerEffects(grantedPower, activationRoot, childEffects, context, trace, expansionEvents, expansionPath, depth + 1);
            if (addedToPath)
            {
                expansionPath.Remove(grantedPower.FullName);
            }
            childEffects = childEffects
                .Where(child => IsStaticallyBuildRelevantExpandedChild(child, context, grantedPower))
                .ToList();
            if (childEffects.Count == 0)
            {
                trace?.Add(new PlannerEffectTraceEntry("GrantPower", $"{owner.FullName}: grant target {grantedPower.FullName} has no statically relevant effects; preserving wrapper."));
                expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.GrantPower, PlannerEffectExpansionStatus.PreservedRuntimeOrTarget, owner, effect, childEffectCount: 0, grantedPower.FullName));
                expanded.Add(CloneEffect(effect));
                continue;
            }
            foreach (var child in childEffects)
            {
                InheritEffectMetadata(effect, child, owner: owner);
                child.AddResolvedEffectKind(PlannerResolvedEffectKind.GrantChild);
                PlannerProcSupport.AppendProcEvaluationLineage(child, activationRoot, grantedPower);
                child.SetPower(owner);
                expanded.Add(child);
            }

            trace?.Add(new PlannerEffectTraceEntry("GrantPower", $"{owner.FullName}: expanded grant {grantedPower.FullName} into {childEffects.Count} effects."));
            expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.GrantPower, PlannerEffectExpansionStatus.Expanded, owner, effect, childEffects.Count, grantedPower.FullName));
        }

        return expanded;
    }

    private static List<IEffect> ExpandExecutePowerEffects(
        IPower owner,
        IPower activationRoot,
        IReadOnlyList<IEffect> sourceEffects,
        PlannerEffectResolutionContext context,
        List<PlannerEffectTraceEntry>? trace,
        List<PlannerEffectExpansionEvent>? expansionEvents,
        HashSet<string> expansionPath,
        int depth)
    {
        if (depth > context.MaxExpansionDepth)
        {
            trace?.Add(new PlannerEffectTraceEntry("ExecutePower", $"{owner.FullName}: max expansion depth reached; preserving remaining executes."));
            foreach (var execute in sourceEffects.Where(e => e.EffectType == Enums.eEffectType.ExecutePower))
            {
                expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.ExecutePower, PlannerEffectExpansionStatus.PreservedMaxDepth, owner, execute, childEffectCount: 0));
            }

            return sourceEffects.Select(CloneEffect).ToList();
        }

        var expanded = new List<IEffect>();
        foreach (var effect in sourceEffects)
        {
            if (effect.EffectType != Enums.eEffectType.ExecutePower)
            {
                expanded.Add(CloneEffect(effect));
                continue;
            }

            if (!IsStaticallyBuildRelevantRelationship(effect, context, excludeTarget: false, out var relationshipActive))
            {
                var status = relationshipActive
                    ? PlannerEffectExpansionStatus.PreservedRuntimeOrTarget
                    : PlannerEffectExpansionStatus.PreservedInactive;
                var reason = relationshipActive ? "target/runtime" : "inactive or unsupported";
                trace?.Add(new PlannerEffectTraceEntry("ExecutePower", $"{owner.FullName}: preserving {reason} execute '{FormatPowerReference(effect)}'."));
                expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.ExecutePower, status, owner, effect, childEffectCount: 0));
                expanded.Add(CloneEffect(effect));
                continue;
            }

            if (!TryResolveReferencedPower(effect, out var executedPower))
            {
                trace?.Add(new PlannerEffectTraceEntry("ExecutePower", $"{owner.FullName}: unresolved execute target '{FormatPowerReference(effect)}'; preserving wrapper."));
                expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.ExecutePower, PlannerEffectExpansionStatus.PreservedUnresolved, owner, effect, childEffectCount: 0));
                expanded.Add(CloneEffect(effect));
                continue;
            }

            if (!string.IsNullOrWhiteSpace(executedPower.FullName) && expansionPath.Contains(executedPower.FullName))
            {
                trace?.Add(new PlannerEffectTraceEntry("ExecutePower", $"{owner.FullName}: cycle detected through {executedPower.FullName}; preserving wrapper."));
                expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.ExecutePower, PlannerEffectExpansionStatus.PreservedCycle, owner, effect, childEffectCount: 0, executedPower.FullName));
                expanded.Add(CloneEffect(effect));
                continue;
            }

            var childEffects = new Power(executedPower).Effects.Select(CloneEffect).ToList();
            if (childEffects.Count == 0)
            {
                trace?.Add(new PlannerEffectTraceEntry("ExecutePower", $"{owner.FullName}: execute target {executedPower.FullName} has no effects; preserving wrapper."));
                expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.ExecutePower, PlannerEffectExpansionStatus.PreservedEmptyTarget, owner, effect, childEffectCount: 0));
                expanded.Add(CloneEffect(effect));
                continue;
            }

            var addedToPath = !string.IsNullOrWhiteSpace(executedPower.FullName) && expansionPath.Add(executedPower.FullName);
            childEffects = ExpandGrantPowerEffects(executedPower, activationRoot, childEffects, context, trace, expansionEvents, expansionPath, depth + 1);
            childEffects = ExpandExecutePowerEffects(executedPower, activationRoot, childEffects, context, trace, expansionEvents, expansionPath, depth + 1);
            if (addedToPath)
            {
                expansionPath.Remove(executedPower.FullName);
            }
            childEffects = childEffects
                .Where(child => IsStaticallyBuildRelevantExpandedChild(child, context, executedPower))
                .ToList();
            if (childEffects.Count == 0)
            {
                trace?.Add(new PlannerEffectTraceEntry("ExecutePower", $"{owner.FullName}: execute target {executedPower.FullName} has no statically relevant effects; preserving wrapper."));
                expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.ExecutePower, PlannerEffectExpansionStatus.PreservedRuntimeOrTarget, owner, effect, childEffectCount: 0, executedPower.FullName));
                expanded.Add(CloneEffect(effect));
                continue;
            }
            foreach (var child in childEffects)
            {
                InheritEffectMetadata(effect, child);
                child.AddResolvedEffectKind(PlannerResolvedEffectKind.ExecuteChild);
                PlannerProcSupport.AppendProcEvaluationLineage(child, activationRoot, executedPower);
                child.SetPower(owner);
                expanded.Add(child);
            }

            trace?.Add(new PlannerEffectTraceEntry("ExecutePower", $"{owner.FullName}: expanded execute {executedPower.FullName} into {childEffects.Count} effects."));
            expansionEvents?.Add(CreateExpansionEvent(PlannerEffectExpansionKind.ExecutePower, PlannerEffectExpansionStatus.Expanded, owner, effect, childEffects.Count, executedPower.FullName));
        }

        return expanded;
    }

    private static bool IsStaticallyBuildRelevantRelationship(
        IEffect effect,
        PlannerEffectResolutionContext context,
        bool excludeTarget,
        out bool runtimeOrTargetOnly)
    {
        runtimeOrTargetOnly = false;
        if (!EffectMatchesDeclaredMode(effect, context))
        {
            return false;
        }

        // A yellow proc toggle is itself the planner's explicit declaration that
        // the runtime trigger occurred. Its delivery target and preserved server
        // predicates still belong on the expanded child, but they must not prevent
        // a statically selected owner buff from being surfaced.
        if (PlannerProcSupport.IsAssumedActiveProcEffect(effect))
        {
            return true;
        }

        if (excludeTarget && effect.ToWho == Enums.eToWho.Target)
        {
            runtimeOrTargetOnly = true;
            return false;
        }

        if (effect.HasConditions && effect.AdvancedConditions.Rows.Count == 0)
        {
            runtimeOrTargetOnly = true;
            return false;
        }

        if (!AdvancedConditionEvaluator.TryEvaluateForPlannerScenario(
                effect,
                effect.AdvancedConditions,
                context.ResolveBuild(),
                context.ResolveCombatContext(),
                context.ResolveIsPvp(),
                out var active))
        {
            runtimeOrTargetOnly = effect.AdvancedConditions.Rows.Any(row =>
                row.EvaluationMode is AdvancedConditionEvaluationMode.RuntimeTargetOnly or AdvancedConditionEvaluationMode.ReportOnly ||
                row.Unsupported);
            return false;
        }

        return active;
    }

    private static bool IsStaticallyBuildRelevantExpandedChild(
        IEffect effect,
        PlannerEffectResolutionContext context,
        IPower relationshipPower)
    {
        if (!EffectMatchesDeclaredMode(effect, context))
        {
            return false;
        }

        if (effect.HasConditions && effect.AdvancedConditions.Rows.Count == 0)
        {
            return false;
        }

        // A selected self relationship can deliver a conditional payload to an
        // attack target (such as a selected target proc). The planner cannot
        // resolve target-only or report-only predicates as character state, but
        // it must retain the annotated target effect so attack calculations can
        // carry it without contributing it to actor totals.
        var hasRuntimeTargetPredicate = effect.AdvancedConditions.Rows.Any(row =>
                row.EvaluationMode is AdvancedConditionEvaluationMode.RuntimeTargetOnly or
                    AdvancedConditionEvaluationMode.ReportOnly ||
                row.Unsupported);
        if (hasRuntimeTargetPredicate &&
            (effect.ToWho == Enums.eToWho.Target ||
             relationshipPower.PowerType == Enums.ePowerType.GlobalBoost))
        {
            return true;
        }

        return AdvancedConditionEvaluator.TryEvaluateForPlannerScenario(
                   effect,
                   effect.AdvancedConditions,
                   context.ResolveBuild(),
                   context.ResolveCombatContext(),
                   context.ResolveIsPvp(),
                   out var active) &&
               active;
    }

    private static bool TryResolveReferencedPower(IEffect effect, out IPower power)
    {
        power = null!;
        if (effect.nSummon >= 0 && effect.nSummon < DatabaseAPI.Database.Power.Length)
        {
            power = DatabaseAPI.Database.Power[effect.nSummon];
            return power != null;
        }

        foreach (var reference in new[] { effect.Summon, effect.RevokedPower, effect.Override }.Where(value => !string.IsNullOrWhiteSpace(value)))
        {
            var resolved = DatabaseAPI.GetPowerByFullName(reference);
            if (resolved != null)
            {
                power = resolved;
                return true;
            }
        }

        return false;
    }

    private static string FormatPowerReference(IEffect effect)
    {
        if (!string.IsNullOrWhiteSpace(effect.Summon))
        {
            return effect.Summon;
        }

        if (!string.IsNullOrWhiteSpace(effect.RevokedPower))
        {
            return effect.RevokedPower;
        }

        if (!string.IsNullOrWhiteSpace(effect.Override))
        {
            return effect.Override;
        }

        return effect.nSummon >= 0 ? $"#{effect.nSummon}" : "(none)";
    }

    private static PlannerEffectExpansionEvent CreateExpansionEvent(
        PlannerEffectExpansionKind kind,
        PlannerEffectExpansionStatus status,
        IPower owner,
        IEffect wrapper,
        int childEffectCount,
        string? resolvedTarget = null)
    {
        return new PlannerEffectExpansionEvent(
            kind,
            status,
            owner.FullName,
            string.IsNullOrWhiteSpace(resolvedTarget) ? FormatPowerReference(wrapper) : resolvedTarget,
            wrapper.ToWho,
            wrapper.BaseProbability,
            wrapper.ProcsPerMinute,
            wrapper.DelayedTime,
            wrapper.nDuration,
            wrapper.Ticks,
            wrapper.AdvancedConditions.Rows.Count,
            childEffectCount);
    }

    private static IEffect CloneEffect(IEffect effect)
    {
        return (IEffect)effect.Clone();
    }

    private static IPower? ResolveRedirect(
        IPower sourcePower,
        PlannerEffectResolutionContext context,
        List<PlannerEffectTraceEntry>? trace,
        List<PlannerEffectTraceEntry>? diagnostics)
    {
        var hasResolvableRedirect = sourcePower.Effects.Any(fx =>
            fx.EffectType == Enums.eEffectType.PowerRedirect &&
            (fx.nOverride > -1 || !string.IsNullOrWhiteSpace(fx.Override)));
        if (!sourcePower.HasPowerOverrideEffect && !hasResolvableRedirect)
        {
            return null;
        }

        var candidates = sourcePower.Effects
            .Where(fx => fx.EffectType == Enums.eEffectType.PowerRedirect &&
                         (fx.nOverride > -1 || !string.IsNullOrWhiteSpace(fx.Override)))
            .ToList();

        if (candidates.Count == 0)
        {
            trace?.Add(new PlannerEffectTraceEntry("Redirect", $"{sourcePower.FullName} has no resolvable redirect target."));
            return null;
        }

        var conditionalCandidates = candidates
            .Where(HasMeaningfulRedirectConditions)
            .ToList();
        var active = conditionalCandidates
            .Where(effect => CanSelectRedirectCandidate(effect, context))
            .ToList();

        IEffect? selected = null;
        if (active.Count == 1)
        {
            selected = active[0];
        }
        else if (active.Count > 1)
        {
            AddDiagnostic(
                trace,
                diagnostics,
                new PlannerEffectTraceEntry(
                    "RedirectAmbiguous",
                    $"{sourcePower.FullName} matched {active.Count} conditional redirects; preserving the source power."));
            return null;
        }
        else
        {
            var fallbacks = candidates
                .Where(effect => !HasMeaningfulRedirectConditions(effect) && EffectMatchesDeclaredMode(effect, context))
                .ToList();

            if (fallbacks.Count > 1)
            {
                AddDiagnostic(
                    trace,
                    diagnostics,
                    new PlannerEffectTraceEntry(
                        "RedirectAmbiguous",
                        $"{sourcePower.FullName} has {fallbacks.Count} unconditional redirects for the declared mode; preserving the source power."));
                return null;
            }

            selected = fallbacks.SingleOrDefault();
            if (selected == null)
            {
                trace?.Add(new PlannerEffectTraceEntry("Redirect", $"{sourcePower.FullName} has redirects, but none are active in the current planner context."));
                return null;
            }
        }

        if (!TryResolveReferencedPower(selected, out var redirectPower))
        {
            trace?.Add(new PlannerEffectTraceEntry("Redirect", $"{sourcePower.FullName} selected redirect {selected.Override}, but the target could not be resolved."));
            return null;
        }

        trace?.Add(new PlannerEffectTraceEntry("Redirect", $"{sourcePower.FullName} resolves to {redirectPower.FullName}."));
        return redirectPower;
    }

    private static void AppendRows(AdvancedConditionSet target, AdvancedConditionSet? source)
    {
        if (source is not { Rows.Count: > 0 })
        {
            return;
        }

        var first = true;
        foreach (var row in source.Rows)
        {
            var clone = row.Clone();
            // Join groups with AND without replacing an authored OR inside
            // the appended group (for example Controller OR Defender).
            if (first && target.Rows.Count > 0)
            {
                clone.Link = AdvancedConditionLink.And;
            }

            target.Rows.Add(clone);
            first = false;
        }
    }

    private static float ClampProbability(float value)
    {
        return Math.Max(0, Math.Min(1, value));
    }

    private static bool HasMeaningfulRedirectConditions(IEffect effect)
    {
        var rows = effect.AdvancedConditions?.Rows;
        return rows is { Count: > 0 } && !rows.All(IsAlwaysTrueBooleanLiteral);
    }

    private static bool IsAlwaysTrueBooleanLiteral(AdvancedConditionRow row)
    {
        if (row.Kind != AdvancedConditionKind.BooleanLiteral)
        {
            return false;
        }

        bool literal;
        if (string.Equals(row.Value, "1", StringComparison.OrdinalIgnoreCase))
        {
            literal = true;
        }
        else if (string.Equals(row.Value, "0", StringComparison.OrdinalIgnoreCase))
        {
            literal = false;
        }
        else if (!bool.TryParse(row.Value, out literal))
        {
            return false;
        }

        return row.Negated ? !literal : literal;
    }

    private static bool CanSelectRedirectCandidate(
        IEffect effect,
        PlannerEffectResolutionContext context)
    {
        return (!effect.HasConditions || effect.AdvancedConditions.Rows.Count > 0) &&
               EffectMatchesDeclaredMode(effect, context) &&
               AdvancedConditionEvaluator.TryEvaluateForPlannerScenario(
                   effect,
                   effect.AdvancedConditions,
                   context.ResolveBuild(),
                   context.ResolveCombatContext(),
                   context.ResolveIsPvp(),
                   out var active) &&
               active;
    }

    private static bool EffectMatchesDeclaredMode(
        IEffect effect,
        PlannerEffectResolutionContext context)
    {
        var isPvp = context.ResolveIsPvp();
        if (effect.PvMode == Enums.ePvX.PvE && isPvp ||
            effect.PvMode == Enums.ePvX.PvP && !isPvp)
        {
            return false;
        }

        var scope = BuildEvaluationScope.Current;
        var archetype = context.ResolveBuild()?.Archetype ??
                        (scope is null ? MidsContext.Archetype : scope.Archetype);
        return effect.nIDClassName < 0 || archetype == null ||
               effect.nIDClassName == archetype.Idx;
    }

    private static void AddDiagnostic(
        List<PlannerEffectTraceEntry>? trace,
        List<PlannerEffectTraceEntry>? diagnostics,
        PlannerEffectTraceEntry entry)
    {
        trace?.Add(entry);
        if (!ReferenceEquals(trace, diagnostics))
        {
            diagnostics?.Add(entry);
        }
    }

    private static void SetEffectPower(IPower power)
    {
        foreach (var effect in power.Effects)
        {
            effect.SetPower(power);
        }
    }

    private static void CaptureOwnerCombatSettings(IPower power, PlannerEffectResolutionContext context)
    {
        if (context.ActiveBuild == null)
        {
            return;
        }

        foreach (var effect in power.Effects.OfType<Effect>())
        {
            var rows = effect.AdvancedConditions.Rows;
            if (rows.Count == 0 || rows.Any(row =>
                    row.Kind != AdvancedConditionKind.CombatSetting ||
                    row.EvaluationMode != AdvancedConditionEvaluationMode.BuildEvaluated ||
                    row.Unsupported))
            {
                continue;
            }

            if (AdvancedConditionEvaluator.TryEvaluateForPlannerScenario(
                    effect,
                    effect.AdvancedConditions,
                    context.ActiveBuild,
                    context.ResolveCombatContext(),
                    context.ResolveIsPvp(),
                    out var included))
            {
                effect.ResolvedCombatSettingIncluded = included;
            }
        }
    }
}
