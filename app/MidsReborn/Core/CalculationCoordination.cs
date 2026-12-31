using System.Runtime.CompilerServices;
using System.Threading;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.PlannerRulesets;

namespace Mids_Reborn.Core;

/// <summary>
/// One build's inputs for legacy static condition and expression evaluators. The
/// scope flows through Parallel.For, so a second build cannot borrow the first
/// build's selected powers, modes, or combat settings from MidsContext.Character.
/// New evaluators should accept these values as parameters directly.
/// </summary>
internal sealed class BuildEvaluationScope : IDisposable
{
    private static readonly AsyncLocal<BuildEvaluationScope?> Active = new();
    private readonly BuildEvaluationScope? _previous;

    private BuildEvaluationScope(Build build, Archetype? archetype, Character? character)
    {
        _previous = Active.Value;
        Build = build;
        Archetype = archetype ?? build.Archetype;
        Character = character;
        Level = build.Level;
        ForceLevel = MidsContext.Config?.ForceLevel ?? Level + 1;
        MathLevel = PlannerLevelContext.ForPlannerLevels(Level, ForceLevel - 1).CombatLevelZeroBased;
        IsPvp = MidsContext.Config?.Inc.DisablePvE == true;
        CombatState = CombatContextState.Clone(build.CombatContextState);
        CombatContext = CombatState.CombatContextSettings;
        BaseToHitScale = DatabaseAPI.GetClassBaseToHit(Archetype);
        var usesCharacterState = ReferenceEquals(build, character?.CurrentBuild);
        Active.Value = this;
        try
        {
            Conditions = BuildConditionSnapshot.Create(build,
                usesCharacterState ? build.ActiveSourceModes : null,
                usesCharacterState ? build.ActiveSourceModeFlags : Enums.eModeFlags.None);
            if (usesCharacterState)
            {
                foreach (var mode in build.ActivePlannerModes)
                {
                    Conditions.ActivePlannerModes.Add(mode);
                }
            }
        }
        catch
        {
            Active.Value = _previous;
            throw;
        }
    }

    internal static BuildEvaluationScope? Current => Active.Value;
    internal Build Build { get; }
    internal Archetype? Archetype { get; }
    internal Character? Character { get; }
    internal int Level { get; }
    internal int ForceLevel { get; }
    internal int MathLevel { get; }
    internal bool IsPvp { get; }
    internal BuildCombatContextState CombatState { get; }
    internal ConfigData.CombatContext CombatContext { get; }
    internal BuildConditionSnapshot Conditions { get; }
    internal float BaseToHitScale { get; }

    internal static BuildEvaluationScope Capture(Build build, Archetype? archetype, Character? character) =>
        new(build, archetype, character);

    public void Dispose() => Active.Value = _previous;
}

internal static class DatabaseGenerationIdentity
{
    public static string Current
    {
        get
        {
            var database = DatabaseAPI.Database;
            return database == null
                ? "none"
                : $"{DatabaseAPI.GetDataProviderId()}:{database.Version}:{RuntimeHelpers.GetHashCode(database)}";
        }
    }
}

internal readonly record struct CalculationSlotInput(
    int EnhancementId,
    int FlippedEnhancementId,
    int Level,
    SlotSourceKind Source,
    string GrantedRuleId,
    Enums.eEnhGrade EnhancementGrade,
    Enums.eEnhRelative EnhancementRelativeLevel,
    int EnhancementLevel,
    bool EnhancementObtained,
    Enums.eEnhGrade FlippedEnhancementGrade,
    Enums.eEnhRelative FlippedEnhancementRelativeLevel,
    int FlippedEnhancementLevel,
    bool FlippedEnhancementObtained);

internal sealed record CalculationPowerInput(
    int HistoryIndex,
    int Level,
    int PowersetId,
    int PowerId,
    bool StatIncluded,
    bool Active,
    bool ProcIncluded,
    int VariableValue,
    IReadOnlyDictionary<string, int> PlannerInputs,
    IReadOnlyList<CalculationSlotInput> Slots);

internal readonly record struct CalculationKey(
    BuildRevision Revision,
    string DatabaseGeneration,
    int ArchetypeId,
    int Origin,
    int ExemplarLevel,
    int ConfigurationFingerprint,
    int CombatContextFingerprint,
    int BuildFingerprint,
    string ExternalPowerState);

/// <summary>
/// Immutable description of the model and calculation context at a revision.
/// It is used for cache identity and stale-result rejection; no WinForms state
/// is read by the calculation coordinator.
/// </summary>
internal sealed record CalculationInputSnapshot(
    CalculationKey Key,
    BuildMutationKind MutationKind,
    IReadOnlyList<int> PowersetIds,
    IReadOnlyList<CalculationPowerInput> Powers)
{
    public static CalculationInputSnapshot Capture(
        Character character,
        BuildRevision revision,
        BuildMutationKind mutationKind,
        string externalPowerState = "")
    {
        var build = character.CurrentBuild;
        var powers = build.Powers
            .Select((entry, index) => CapturePower(entry, index))
            .ToArray();
        var powersetIds = build.Powersets
            .Select(powerset => powerset?.nID ?? -1)
            .ToArray();
        var config = MidsContext.Config;
        var buildContext = build.CombatContextState;
        var key = new CalculationKey(
            revision,
            DatabaseGenerationIdentity.Current,
            build.Archetype?.Idx ?? -1,
            build.Origin,
            character.GetEffectiveStaticBuildLevel(),
            CreateConfigurationFingerprint(config),
            CreateCombatContextFingerprint(buildContext),
            CreateBuildFingerprint(powersetIds, powers),
            externalPowerState ?? string.Empty);

        return new CalculationInputSnapshot(key, mutationKind, powersetIds, powers);
    }

    private static CalculationPowerInput CapturePower(PowerEntry? entry, int index)
    {
        if (entry == null)
        {
            return new CalculationPowerInput(index, -1, -1, -1, false, false, false, 0,
                new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(new Dictionary<string, int>()),
                Array.Empty<CalculationSlotInput>());
        }

        return new CalculationPowerInput(
            index,
            entry.Level,
            entry.NIDPowerset,
            entry.NIDPower,
            entry.StatInclude,
            entry.Active,
            entry.ProcInclude,
            entry.VariableValue,
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(
                new Dictionary<string, int>(entry.PlannerInputs, StringComparer.Ordinal)),
            entry.Slots
                .Select(slot => new CalculationSlotInput(
                    slot.Enhancement.Enh,
                    slot.FlippedEnhancement.Enh,
                    slot.Level,
                    slot.Source,
                    slot.GrantedRuleId ?? string.Empty,
                    slot.Enhancement.Grade,
                    slot.Enhancement.RelativeLevel,
                    slot.Enhancement.IOLevel,
                    slot.Enhancement.Obtained,
                    slot.FlippedEnhancement.Grade,
                    slot.FlippedEnhancement.RelativeLevel,
                    slot.FlippedEnhancement.IOLevel,
                    slot.FlippedEnhancement.Obtained))
                .ToArray());
    }

    private static int CreateBuildFingerprint(
        IEnumerable<int> powersetIds,
        IEnumerable<CalculationPowerInput> powers)
    {
        var hash = new HashCode();
        foreach (var powersetId in powersetIds)
        {
            hash.Add(powersetId);
        }

        foreach (var power in powers)
        {
            hash.Add(power.HistoryIndex);
            hash.Add(power.Level);
            hash.Add(power.PowersetId);
            hash.Add(power.PowerId);
            hash.Add(power.StatIncluded);
            hash.Add(power.Active);
            hash.Add(power.ProcIncluded);
            hash.Add(power.VariableValue);
            foreach (var input in power.PlannerInputs.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                hash.Add(input.Key, StringComparer.Ordinal);
                hash.Add(input.Value);
            }
            foreach (var slot in power.Slots)
            {
                hash.Add(slot);
            }
        }

        return hash.ToHashCode();
    }

    private static int CreateConfigurationFingerprint(ConfigData? config)
    {
        if (config == null)
        {
            return 0;
        }

        return HashCode.Combine(
            config.BuildMode,
            config.BuildOption,
            config.CalcEnhLevel,
            config.ForceLevel,
            config.ExempLow,
            config.ExempHigh,
            config.Inc.DisablePvE);
    }

    private static int CreateCombatContextFingerprint(BuildCombatContextState? state)
    {
        if (state == null)
        {
            return 0;
        }

        var hash = new HashCode();
        hash.Add(state.EnemyRelativeLevel);
        hash.Add(state.LevelShiftRules);
        hash.Add(state.InCombat);
        foreach (var slot in state.TeamRoster)
        {
            hash.Add(slot.Archetype, StringComparer.OrdinalIgnoreCase);
            hash.Add(slot.HpPercent);
            hash.Add(slot.InRange);
        }
        foreach (var contributor in state.CombatContextSettings.Defiance.Contributors)
        {
            hash.Add(contributor.SourcePowerFullName, StringComparer.OrdinalIgnoreCase);
            hash.Add(contributor.ResolvedPowerFullName, StringComparer.OrdinalIgnoreCase);
            hash.Add(contributor.ActiveCount);
        }
        foreach (var member in state.TeamMembers.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
        {
            hash.Add(member.Key, StringComparer.OrdinalIgnoreCase);
            hash.Add(member.Value);
        }

        var context = state.CombatContextSettings;
        hash.Add(context?.PlayerSettings?.HpPercent ?? 100);
        hash.Add(context?.PlayerSettings?.EndPercent ?? 100);
        hash.Add(context?.PlayerSettings?.IsAlive ?? true);
        hash.Add(context?.PlayerSettings?.NearGround ?? true);
        hash.Add(context?.TargetSettings?.HpPercent ?? 100);
        hash.Add(context?.TargetSettings?.EndPercent ?? 100);
        hash.Add(context?.TargetSettings?.ProfileId ?? 0);
        hash.Add(context?.TargetSettings?.NearGround ?? true);
        hash.Add(context?.TargetSettings?.SleptRecently ?? false);
        hash.Add(context?.TargetSettings?.Held ?? false);
        hash.Add(context?.TargetSettings?.Immobilized ?? false);
        hash.Add(context?.TargetSettings?.Stunned ?? false);
        hash.Add(context?.TargetSettings?.Terrorized ?? false);
        hash.Add(context?.TargetSettings?.VulnerabilityActive ?? false);
        hash.Add(context?.TargetSettings?.Disintegrating ?? false);
        hash.Add(context?.TargetSettings?.OpportunityState ?? 0);
        hash.Add(context?.Opportunity?.MeterPercent ?? 0);
        hash.Add(context?.Assassination?.FocusStacks ?? 0);
        return hash.ToHashCode();
    }
}
