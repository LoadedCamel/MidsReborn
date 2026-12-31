using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using MidsReborn.Data;

namespace Mids_Reborn.Core.DatabaseSessions;

public sealed class RuntimePlannerStateCatalog
{
    private readonly IReadOnlyDictionary<string, RuntimePlannerStateControl> _byRuleKey;
    private readonly IReadOnlyDictionary<string, RuntimePlannerStateControl> _controlsByPowerName;
    private readonly IReadOnlySet<string> _payloadPowerKeys;
    private readonly IReadOnlySet<string> _payloadPowerNames;
    private readonly IReadOnlySet<string> _importedControlPowerKeys;
    private readonly IReadOnlyList<RuntimePlannerStateResolution> _resolutions;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<RuntimePlannerStateResolution>> _resolutionsByPayloadName;
    private readonly IReadOnlyDictionary<string, VariablePowerLookup> _variablePowerLookup;
    private readonly IReadOnlySet<string> _combatMeterSyncTargetPowerNames;
    private readonly IReadOnlyDictionary<PlannerMode, PlannerMode[]> _exclusiveModeFamilies;
    private readonly IReadOnlyDictionary<string, string> _legacyPowerTargets;
    private readonly IReadOnlySet<string> _excludedPowerNames;
    private readonly IReadOnlyDictionary<string, (IPower Main, IPower Adjustment)> _computedTeamPowersByClassName;
    private readonly IReadOnlyDictionary<string, ComputedTeamPowerRole> _computedTeamPowerRolesByName;

    [Flags]
    private enum ComputedTeamPowerRole : byte
    {
        None = 0,
        Main = 1,
        Adjustment = 2
    }

    // A name may be a source control, condition alias, or mirrored power. This is
    // only an index into the metadata owned by the source Power, not a second
    // store of planner rules. Null means no authored variable semantic.
    private sealed record VariablePowerLookup(string SourceName, string? Semantic);

    private RuntimePlannerStateCatalog(
        IReadOnlyDictionary<string, RuntimePlannerStateControl> byRuleKey,
        IReadOnlySet<string> payloadPowerKeys,
        IReadOnlySet<string> importedControlPowerKeys,
        IReadOnlyList<RuntimePlannerStateResolution> resolutions,
        ProviderPackage? package,
        IDatabase database)
    {
        _byRuleKey = byRuleKey;
        _controlsByPowerName = byRuleKey.Values.ToDictionary(
            control => control.Power.FullName,
            control => control,
            StringComparer.OrdinalIgnoreCase);
        _payloadPowerKeys = payloadPowerKeys;
        _importedControlPowerKeys = importedControlPowerKeys;
        _resolutions = Array.AsReadOnly(resolutions.ToArray());
        _resolutionsByPayloadName = resolutions
            .SelectMany(resolution => resolution.PayloadPowers.Select(power => (power.FullName, Resolution: resolution)))
            .GroupBy(item => item.FullName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<RuntimePlannerStateResolution>)group.Select(item => item.Resolution).Distinct().ToArray(),
                StringComparer.OrdinalIgnoreCase);
        _payloadPowerNames = payloadPowerKeys
            .Select(key => DataKey.Parse(key).Identity)
            .Concat(_resolutionsByPayloadName.Keys)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var variableLookup = new Dictionary<string, VariablePowerLookup>(StringComparer.OrdinalIgnoreCase);
        void SetSource(string name, string source)
        {
            variableLookup[name] = variableLookup.TryGetValue(name, out var existing)
                ? existing with { SourceName = source }
                : new VariablePowerLookup(source, null);
        }
        void SetSemantic(string name, string semantic)
        {
            variableLookup[name] = variableLookup.TryGetValue(name, out var existing)
                ? existing with { Semantic = semantic }
                : new VariablePowerLookup(name, semantic);
        }
        var powerMetadata = (package?.PlannerState.Powers ?? [])
            .ToDictionary(item => item.PowerKey, DataKeyComparer.Instance);
        var runtimePowersByKey = package == null
            ? new Dictionary<string, IPower>(DataKeyComparer.Instance)
            : database.Power
                .Where(power => power != null && !string.IsNullOrWhiteSpace(power.StableKey))
                .ToDictionary(power => power!.StableKey, power => power!, DataKeyComparer.Instance);
        foreach (var metadata in powerMetadata.Values)
        {
            if (!runtimePowersByKey.TryGetValue(metadata.PowerKey, out var runtimePower) ||
                runtimePower is not Power power)
                continue;

            var impliedModes = metadata.ImpliedModes
                .Select(name => PlannerModeMapper.TryGetPlannerMode(name, out var mode)
                    ? mode
                    : PlannerMode.None)
                .Where(mode => mode != PlannerMode.None);
            var levelShift = metadata.LevelShiftAmount > 0 &&
                             metadata.LevelShiftBranch is "Alpha" or "Lore" or "Destiny"
                ? new PowerLevelShiftMetadata(
                    metadata.LevelShiftBranch, metadata.LevelShiftAmount,
                    metadata.LevelShiftEligibility)
                : null;
            power.AttachPlannerStateMetadata(new PowerPlannerStateMetadata(
                metadata.RuntimeBehavior,
                Array.AsReadOnly(impliedModes.Distinct().ToArray()),
                levelShift,
                metadata.VariableName,
                metadata.VariableSemantic,
                Array.AsReadOnly(metadata.ConditionAliases.ToArray()),
                Array.AsReadOnly(metadata.VariableSyncTargets.ToArray()),
                metadata.ActiveValue,
                metadata.ActiveMode,
                metadata.CountSource,
                metadata.ApplyVariableScaling,
                Array.AsReadOnly(metadata.ForcedByPowerKeys
                    .Where(runtimePowersByKey.ContainsKey)
                    .Select(key => DataKey.Parse(key).Identity)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray())));
        }
        var computedByClass = new Dictionary<string, (IPower Main, IPower Adjustment)>(StringComparer.OrdinalIgnoreCase);
        foreach (var metadata in powerMetadata.Values.Where(item =>
                     item.InherentBehavior.Equals("computed-team-context", StringComparison.Ordinal)))
        {
            if (!DataKey.TryParse(metadata.InherentOwnerArchetypeKey, out var owner) ||
                !runtimePowersByKey.TryGetValue(metadata.PowerKey, out var mainPower) ||
                !runtimePowersByKey.TryGetValue(metadata.TeamAdjustmentPowerKey, out var adjustmentPower))
            {
                continue;
            }

            computedByClass[owner.Identity] = (mainPower, adjustmentPower);
        }
        _computedTeamPowersByClassName = computedByClass;
        var computedRoles = new Dictionary<string, ComputedTeamPowerRole>(StringComparer.OrdinalIgnoreCase);
        foreach (var powers in computedByClass.Values)
        {
            computedRoles.TryGetValue(powers.Main.FullName, out var mainRole);
            computedRoles[powers.Main.FullName] = mainRole | ComputedTeamPowerRole.Main;
            computedRoles.TryGetValue(powers.Adjustment.FullName, out var adjustmentRole);
            computedRoles[powers.Adjustment.FullName] = adjustmentRole | ComputedTeamPowerRole.Adjustment;
        }
        _computedTeamPowerRolesByName = computedRoles;
        foreach (var control in byRuleKey.Values)
        {
            var sourceName = control.Power.FullName;
            var planner = (control.Power as Power)?.PlannerStateMetadata ?? PowerPlannerStateMetadata.Empty;
            var variableName = planner.VariableName;
            var semantic = planner.VariableSemantic;
            if (!string.IsNullOrWhiteSpace(variableName))
            {
                SetSource(sourceName, sourceName);
                SetSemantic(sourceName, semantic);
            }
            foreach (var alias in planner.ConditionAliases)
            {
                SetSource(alias, sourceName);
                if (!string.IsNullOrWhiteSpace(semantic)) SetSemantic(alias, semantic);
            }
            var targets = planner.VariableSyncTargets;
            if (targets.Count > 0)
            {
                foreach (var target in targets)
                {
                    SetSource(target, sourceName);
                    if (!string.IsNullOrWhiteSpace(semantic)) SetSemantic(target, semantic);
                }
            }
            var countSource = planner.CountSource;
            if (!string.IsNullOrWhiteSpace(countSource))
            {
                SetSource(sourceName, countSource);
            }
        }
        _variablePowerLookup = variableLookup;
        _combatMeterSyncTargetPowerNames = byRuleKey.Values
            .Where(control => HasRuntimeBehavior(control.Power, "combat-meter"))
            .SelectMany(control => (control.Power as Power)?.PlannerStateMetadata.VariableSyncTargets ?? [])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _exclusiveModeFamilies = byRuleKey.Values
            .Where(control => !string.IsNullOrWhiteSpace(control.RuntimeDefinition.MutexGroupKey) &&
                              PlannerModeMapper.TryGetPlannerMode(control.RuntimeDefinition.Mode, out _))
            .GroupBy(control => control.RuntimeDefinition.MutexGroupKey, DataKeyComparer.Instance)
            .Select(group => group
                .Select(control => PlannerModeMapper.TryGetPlannerMode(control.RuntimeDefinition.Mode, out var mode)
                    ? mode
                    : PlannerMode.None)
                .Where(mode => mode != PlannerMode.None)
                .Distinct()
                .ToArray())
            .Where(modes => modes.Length > 1)
            .SelectMany(modes => modes.Select(mode => (mode, modes)))
            .ToDictionary(item => item.mode, item => item.modes);
        var legacyPowerTargets = package?.LegacyCompatibility.Entries
            .Where(entry => entry.Kind == LegacyRecordKind.Power &&
                            entry.Status == LegacyResolutionStatus.Resolved &&
                            !string.IsNullOrWhiteSpace(entry.TargetDataKey))
            .Select(entry => new
            {
                entry.LegacyName,
                entry.LegacyFullName,
                Target = DataKey.Parse(entry.TargetDataKey).Identity
            })
            .ToArray() ?? [];
        _legacyPowerTargets = legacyPowerTargets
            .SelectMany(entry => new[] { entry.LegacyName, entry.LegacyFullName }
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => (name, entry.Target)))
            .GroupBy(entry => entry.name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Target, StringComparer.OrdinalIgnoreCase);
        var catalogExcluded = powerMetadata.Values
            .Where(metadata => metadata.CatalogExcluded)
            .Select(metadata => DataKey.Parse(metadata.PowerKey).Identity)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _excludedPowerNames = catalogExcluded
            .Concat(legacyPowerTargets
                .Where(entry => catalogExcluded.Contains(entry.Target))
                .SelectMany(entry => new[] { entry.LegacyName, entry.LegacyFullName }))
            .Concat(package?.LegacyCompatibility.Entries
                .Where(entry => entry.Kind == LegacyRecordKind.Power &&
                                entry.ResolutionMethod == LegacyResolutionMethod.PlannerIrrelevantOmission)
                .SelectMany(entry => new[]
                {
                    entry.LegacyName,
                    entry.LegacyFullName,
                    entry.OriginalTarget.StartsWith("power:", StringComparison.OrdinalIgnoreCase)
                        ? DataKey.Parse(entry.OriginalTarget).Identity
                        : entry.OriginalTarget
                }) ?? [])
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public bool SupportsComputedTeamContext(Archetype? archetype)
    {
        return archetype != null &&
               _computedTeamPowersByClassName.ContainsKey(archetype.ClassName);
    }

    public bool IsComputedTeamMainPower(IPower? power) =>
        power != null &&
        _computedTeamPowerRolesByName.TryGetValue(power.FullName, out var role) &&
        (role & ComputedTeamPowerRole.Main) != 0;

    public bool IsComputedTeamAdjustmentPower(IPower? power) =>
        power != null &&
        _computedTeamPowerRolesByName.TryGetValue(power.FullName, out var role) &&
        (role & ComputedTeamPowerRole.Adjustment) != 0;

    public bool TryGetComputedTeamPowers(Archetype? archetype, out IPower mainPower, out IPower adjustmentPower)
    {
        mainPower = null!;
        adjustmentPower = null!;
        if (archetype == null || !_computedTeamPowersByClassName.TryGetValue(archetype.ClassName, out var powers))
            return false;

        mainPower = powers.Main;
        adjustmentPower = powers.Adjustment;
        return true;
    }

    public static RuntimePlannerStateCatalog Empty { get; } = new(
        new Dictionary<string, RuntimePlannerStateControl>(DataKeyComparer.Instance),
        new HashSet<string>(DataKeyComparer.Instance),
        new HashSet<string>(DataKeyComparer.Instance),
        [],
        null,
        new Database());

    public IReadOnlyCollection<RuntimePlannerStateControl> Controls => _byRuleKey.Values.ToArray();
    public IReadOnlyCollection<RuntimePlannerStateResolution> Resolutions => _resolutions;
    public int ResolutionPassCount { get; private set; }

    public (int Alpha, int Lore, int Destiny) GetSelectedLevelShifts(Build? build)
    {
        if (build == null)
            return (0, 0, 0);

        var alpha = 0;
        var lore = 0;
        var destiny = 0;
        var ownedPowers = build.Powers
            .Where(entry => entry?.Power != null)
            .Select(entry => entry!.Power)
            .Concat(build.SetBonusPowers);
        foreach (var power in ownedPowers)
        {
            var shift = (power as Power)?.PlannerStateMetadata.LevelShift;
            if (shift == null)
                continue;

            switch (shift.Branch)
            {
                case "Alpha": alpha = Math.Max(alpha, shift.Amount); break;
                case "Lore": lore = Math.Max(lore, shift.Amount); break;
                case "Destiny": destiny = Math.Max(destiny, shift.Amount); break;
            }
        }

        return (alpha, lore, destiny);
    }

    public bool TryGet(string ruleKey, out RuntimePlannerStateControl control) =>
        _byRuleKey.TryGetValue(ruleKey, out control!);

    public bool ContainsPayload(IPower? power) =>
        power != null && !string.IsNullOrWhiteSpace(power.StableKey) && _payloadPowerKeys.Contains(power.StableKey);

    public bool ContainsImportedControl(IPower? power) =>
        power != null && !string.IsNullOrWhiteSpace(power.StableKey) && _importedControlPowerKeys.Contains(power.StableKey);

    public bool ContainsControl(IPower? power) =>
        power != null && _controlsByPowerName.ContainsKey(power.FullName);

    public bool TryGetControl(string? powerFullName, out RuntimePlannerStateControl control)
    {
        control = null!;
        return !string.IsNullOrWhiteSpace(powerFullName) &&
               _controlsByPowerName.TryGetValue(powerFullName, out control);
    }

    public bool TryGetControlByMode(string? mode, out RuntimePlannerStateControl control)
    {
        control = _byRuleKey.Values.FirstOrDefault(candidate =>
            candidate.RuntimeDefinition.Mode.Equals(mode, StringComparison.OrdinalIgnoreCase))!;
        return control != null;
    }

    public bool TryGetControlByBehavior(string? behavior, out RuntimePlannerStateControl control)
    {
        control = _byRuleKey.Values.FirstOrDefault(candidate =>
            HasRuntimeBehavior(candidate.Power, behavior))!;
        return control != null;
    }

    public bool IsControlBehavior(string? powerFullName, string behavior) =>
        !string.IsNullOrWhiteSpace(powerFullName) &&
        _controlsByPowerName.TryGetValue(powerFullName, out var control) &&
        HasRuntimeBehavior(control.Power, behavior);

    public bool TryGetExclusiveModeFamily(PlannerMode mode, out PlannerMode[] familyModes)
    {
        if (_exclusiveModeFamilies.TryGetValue(mode, out var storedModes))
        {
            familyModes = storedModes.ToArray();
            return true;
        }

        familyModes = [];
        return false;
    }

    public bool IsPlannerStatePower(string? powerFullName) =>
        !string.IsNullOrWhiteSpace(powerFullName) &&
        (_controlsByPowerName.ContainsKey(powerFullName) || _payloadPowerNames.Contains(powerFullName));

    public bool IsCombatStateControl(IPower? power) =>
        power != null &&
        TryGetControl(power.FullName, out var control) &&
        PlannerModeMapper.TryGetPlannerMode(control.RuntimeDefinition.Mode, out var mode) &&
        mode == PlannerMode.Engaged;

    public bool IsControlForced(IPower? controlPower, Build? build) =>
        controlPower != null &&
        !IsCombatStateControl(controlPower) &&
        build != null &&
        _controlsByPowerName.TryGetValue(controlPower.FullName, out var control) &&
        (control.Power as Power)?.PlannerStateMetadata.ForcedByPowerNames
            .Any(build.OwnsPowerByFullName) == true;

    public bool IsExcludedPower(string? powerFullName) =>
        !string.IsNullOrWhiteSpace(powerFullName) && _excludedPowerNames.Contains(powerFullName);

    public string ResolveLegacyPowerName(string? powerFullName) =>
        !string.IsNullOrWhiteSpace(powerFullName) && _legacyPowerTargets.TryGetValue(powerFullName, out var target)
            ? target
            : powerFullName ?? string.Empty;

    public bool ShouldForceVariableScaling(IPower? power) =>
        power is Power concrete && concrete.PlannerStateMetadata.ApplyVariableScaling;

    public bool TryEvaluateOwnPowerState(
        string? powerFullName,
        Build? build,
        Func<PlannerMode, bool> isModeActive,
        out bool active)
    {
        active = false;
        if (string.IsNullOrWhiteSpace(powerFullName))
            return false;

        var sourceName = _controlsByPowerName.ContainsKey(powerFullName)
            ? powerFullName
            : ResolveVariableSourcePower(powerFullName);
        if (_controlsByPowerName.TryGetValue(sourceName, out var control))
        {
            if (TryGetVariableValue(sourceName, build, isModeActive, out var variableValue, out _))
            {
                active = variableValue > control.Power.VariableMin;
                return true;
            }
            if (PlannerModeMapper.TryGetPlannerMode(control.RuntimeDefinition.Mode, out var mode) && mode != PlannerMode.None)
            {
                active = isModeActive(mode);
                return true;
            }

            var entry = build?.Powers?.FirstOrDefault(candidate =>
                candidate?.Power?.StaticIndex == control.Power.StaticIndex);
            active = entry?.StatInclude == true;
            return true;
        }

        return TryEvaluatePayloadState(powerFullName, build, out active);
    }

    public bool IsVariablePlannerPower(string? powerFullName) =>
        !string.IsNullOrWhiteSpace(powerFullName) &&
        _variablePowerLookup.ContainsKey(powerFullName);

    public string ResolveVariableSourcePower(string? powerFullName) =>
        !string.IsNullOrWhiteSpace(powerFullName) &&
        _variablePowerLookup.TryGetValue(powerFullName, out var lookup)
            ? lookup.SourceName
            : powerFullName ?? string.Empty;

    public bool TryGetVariableSyncTargets(string? powerFullName, out IReadOnlyList<string> targets)
    {
        targets = [];
        if (string.IsNullOrWhiteSpace(powerFullName) ||
            !_controlsByPowerName.TryGetValue(powerFullName, out var control) ||
            control.Power is not Power concrete ||
            concrete.PlannerStateMetadata.VariableSyncTargets.Count == 0)
            return false;

        targets = concrete.PlannerStateMetadata.VariableSyncTargets;
        return true;
    }

    // Meter mirrors carry calculation effects, but are not a second build tile.
    public bool IsCombatMeterSyncTarget(string? powerFullName) =>
        !string.IsNullOrWhiteSpace(powerFullName) &&
        _combatMeterSyncTargetPowerNames.Contains(powerFullName);

    public bool IsCombatMeterControl(string? powerFullName) =>
        !string.IsNullOrWhiteSpace(powerFullName) &&
        _controlsByPowerName.TryGetValue(powerFullName, out var control) &&
        HasRuntimeBehavior(control.Power, "combat-meter");

    private static bool HasRuntimeBehavior(IPower? power, string? behavior) =>
        power is Power concrete &&
        !string.IsNullOrWhiteSpace(behavior) &&
        concrete.PlannerStateMetadata.RuntimeBehavior.Equals(
            behavior, StringComparison.OrdinalIgnoreCase);

    public bool TryGetVariableValue(
        string? powerFullName,
        Build? build,
        Func<PlannerMode, bool> isModeActive,
        out int value,
        out IPower? sourcePower)
    {
        value = 0;
        sourcePower = null;
        if (string.IsNullOrWhiteSpace(powerFullName))
            return false;
        var sourceName = ResolveVariableSourcePower(powerFullName);
        if (!_controlsByPowerName.TryGetValue(sourceName, out var control) ||
            !_variablePowerLookup.ContainsKey(powerFullName) &&
            (control.Power as Power)?.PlannerStateMetadata.ActiveValue is not > 0)
            return false;
        sourcePower = control.Power;
        var activeValue = (control.Power as Power)?.PlannerStateMetadata.ActiveValue ?? 0;
        if (activeValue > 0)
        {
            value = PlannerModeMapper.TryGetPlannerMode(control.RuntimeDefinition.Mode, out var mode) && isModeActive(mode)
                ? activeValue
                : 0;
            return true;
        }
        var entry = build?.Powers?.FirstOrDefault(candidate =>
            candidate?.Power?.StaticIndex == control.Power.StaticIndex);
        value = entry?.StatInclude == true ? Math.Max(control.Power.VariableMin, entry.VariableValue) : 0;
        return true;
    }

    public bool TryEvaluatePlannerPowerCount(
        string? powerFullName,
        Build? build,
        Func<PlannerMode, bool> isModeActive,
        out int count)
    {
        if (TryGetVariableValue(powerFullName, build, isModeActive, out count, out _))
            return true;
        count = 0;
        if (!TryEvaluateOwnPowerState(powerFullName, build, isModeActive, out var active))
            return false;
        count = active ? 1 : 0;
        return true;
    }

    public double GetExpressionVariableValue(IPower? power, int variableValue, bool absoluteValue)
    {
        if (power == null || absoluteValue)
            return power == null ? 0d : variableValue;
        var semantic = _variablePowerLookup.TryGetValue(power.FullName, out var lookup) && lookup.Semantic != null
            ? lookup.Semantic
            : power.VariableName.Equals("Meter", StringComparison.OrdinalIgnoreCase)
                ? "meter-percent"
                : "count";
        return semantic.Equals("meter-percent", StringComparison.OrdinalIgnoreCase)
            ? power.VariableMax <= power.VariableMin
                ? 0d
                : (variableValue - power.VariableMin) * 100d / (power.VariableMax - power.VariableMin)
            : variableValue;
    }

    public bool TryGetActiveMode(IPower? power, int variableValue, out PlannerMode mode)
    {
        mode = PlannerMode.None;
        if (power == null || !TryGetControl(ResolveVariableSourcePower(power.FullName), out var control))
            return false;
        var activeMode = (control.Power as Power)?.PlannerStateMetadata.ActiveMode;
        var configuredMode = !string.IsNullOrWhiteSpace(activeMode)
            ? activeMode
            : control.RuntimeDefinition.Mode;
        return PlannerModeMapper.TryGetPlannerMode(configuredMode, out mode) &&
               (!IsVariablePlannerPower(power.FullName) || variableValue > power.VariableMin);
    }

    public int GetMirroredStackValue(IPower? power, int variableValue)
    {
        if (power == null || !power.VariableEnabled)
            return 0;
        var semantic = _variablePowerLookup.TryGetValue(power.FullName, out var lookup) && lookup.Semantic != null
            ? lookup.Semantic
            : power.VariableName.Equals("Meter", StringComparison.OrdinalIgnoreCase) ||
              power.VariableDisplayPrecision > 0 ||
              Math.Abs(power.VariableDisplayDivisor - 1d) > 0.0000001d
                ? "meter-percent"
                : "count";
        return semantic.Equals("count", StringComparison.OrdinalIgnoreCase)
            ? Math.Max(0, variableValue)
            : 0;
    }

    public IReadOnlyDictionary<string, int> EvaluateVariableStates(
        Build? build,
        Func<PlannerMode, bool> isModeActive)
    {
        var values = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in _variablePowerLookup.Keys)
        {
            if (TryGetVariableValue(name, build, isModeActive, out var value, out _) && value > 0)
                values[name] = value;
        }
        foreach (var name in _controlsByPowerName.Values
                     .Where(control => (control.Power as Power)?.PlannerStateMetadata.ActiveValue is > 0)
                     .Select(control => control.Power.FullName))
        {
            if (TryGetVariableValue(name, build, isModeActive, out var value, out _) && value > 0)
                values[name] = value;
        }
        return values;
    }

    public bool TryEvaluatePayloadState(string? powerFullName, Build? build, out bool active)
    {
        active = false;
        if (string.IsNullOrWhiteSpace(powerFullName) ||
            !_resolutionsByPayloadName.TryGetValue(powerFullName, out var resolutions))
        {
            return false;
        }

        active = resolutions.Any(resolution => Matches(resolution, build));
        return true;
    }

    public bool IsPayloadActive(IPower? power, Build? build) =>
        power != null &&
        TryEvaluatePayloadState(power.FullName, build, out var active) &&
        active;

    public bool TryRefreshAffectedFamily(Build? build, IPower? changedControl)
    {
        if (build == null || changedControl == null)
            return false;
        var familyKeys = _resolutions
            .Where(resolution => resolution.RequiredControls.Any(control =>
                control.Power.StaticIndex == changedControl.StaticIndex))
            .Select(resolution => resolution.FamilyKey)
            .Distinct(DataKeyComparer.Instance)
            .ToArray();
        if (familyKeys.Length == 0)
            return false;

        ResolutionPassCount++;
        var familyResolutions = _resolutions
            .Where(resolution => familyKeys.Contains(resolution.FamilyKey, DataKeyComparer.Instance))
            .ToArray();
        var activePayloads = familyResolutions
            .Where(resolution => Matches(resolution, build))
            .SelectMany(resolution => resolution.PayloadPowers)
            .Select(power => power.StaticIndex)
            .ToHashSet();
        foreach (var payload in familyResolutions.SelectMany(resolution => resolution.PayloadPowers)
                     .DistinctBy(power => power.StaticIndex))
        {
            foreach (var entry in build.Powers.Where(entry =>
                         entry?.Power?.StaticIndex == payload.StaticIndex))
            {
                entry!.Active = activePayloads.Contains(payload.StaticIndex) &&
                                (entry.StatInclude || IsControlForced(entry.Power, build));
            }
        }
        return true;
    }

    public bool HasAutoGrantedPowers(IPowerset? powerset) =>
        powerset?.Powers.Any(power => power != null &&
            !IsCombatStateControl(power) &&
            (ContainsControl(power) || ContainsPayload(power))) == true;

    public bool ShouldAutoGrantPower(Build build, IPower? power)
    {
        if (power == null)
            return false;

        if (IsCombatStateControl(power))
            return false;

        if (ContainsPayload(power))
        {
            return _resolutions
                .Where(resolution => resolution.PayloadPowers.Any(payload => payload.StaticIndex == power.StaticIndex))
                .Any(resolution =>
                    MatchesEligibility(resolution.RuntimeDefinition, build) &&
                    resolution.RequiredControls.All(control =>
                        ControlEligibilityMatches(control.RuntimeDefinition, build)));
        }

        var control = _byRuleKey.Values.FirstOrDefault(candidate =>
            candidate.Power.StaticIndex == power.StaticIndex);
        if (control == null)
            return false;

        var resolutionCases = _resolutions.Where(resolution =>
            resolution.RequiredControls.Any(required => required.RuntimeDefinition.RuleKey.Equals(
                control.RuntimeDefinition.RuleKey,
                StringComparison.OrdinalIgnoreCase))).ToArray();
        return resolutionCases.Length == 0
            ? ControlEligibilityMatches(control.RuntimeDefinition, build)
            : resolutionCases.Any(resolution =>
                MatchesEligibility(resolution.RuntimeDefinition, build) &&
                resolution.RequiredControls.All(required =>
                    ControlEligibilityMatches(required.RuntimeDefinition, build)));
    }

    private static bool Matches(RuntimePlannerStateResolution resolution, Build? build)
    {
        if (build?.Powers == null)
            return false;

        foreach (var control in resolution.RequiredControls)
        {
            var entry = build.Powers.FirstOrDefault(candidate =>
                candidate?.Power?.StaticIndex == control.Power.StaticIndex);
            if (entry?.StatInclude != true ||
                control.Power.VariableEnabled && entry.VariableValue <= control.Power.VariableMin)
                return false;
        }

        return MatchesEligibility(resolution.RuntimeDefinition, build);
    }

    private static bool MatchesEligibility(PlannerStateResolutionDefinition definition, Build? build)
    {
        var session = DatabaseSessionManager.Instance.Current;
        if (definition.RequiredArchetypeKeys.Count > 0)
        {
            var archetypeName = build?.Archetype?.ClassName ?? string.Empty;
            if (!definition.RequiredArchetypeKeys.Any(key =>
                    session.RuntimeArchetypeNamesByKey.TryGetValue(key, out var name) &&
                    name.Equals(archetypeName, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
        }

        if (definition.RequiredPowersetKeys.Count > 0)
        {
            var selectedNames = (build?.Powersets ?? [])
                .Where(powerset => powerset != null)
                .Select(powerset => powerset!.FullName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!definition.RequiredPowersetKeys.Any(key =>
                    session.RuntimePowersetNamesByKey.TryGetValue(key, out var name) &&
                    selectedNames.Contains(name)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ControlEligibilityMatches(PlannerStateControlDefinition definition, Build build)
    {
        var session = DatabaseSessionManager.Instance.Current;
        if (definition.RequiredArchetypeKeys.Count > 0)
        {
            var archetypeName = build.Archetype?.ClassName ?? string.Empty;
            if (!definition.RequiredArchetypeKeys.Any(key =>
                    session.RuntimeArchetypeNamesByKey.TryGetValue(key, out var name) &&
                    name.Equals(archetypeName, StringComparison.OrdinalIgnoreCase)))
                return false;
        }

        var selectedSets = build.Powersets
            .Where(powerset => powerset != null)
            .Select(powerset => powerset!.FullName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var matchingSet = definition.RequiredPowersetKeys.Count == 0 ||
                          definition.RequiredPowersetKeys.Any(key =>
                              session.RuntimePowersetNamesByKey.TryGetValue(key, out var name) &&
                              selectedSets.Contains(name));
        if (!matchingSet)
            return false;

        var requiredPowerNames = definition.RequiredPowerKeys
            .Select(key => session.RuntimePowerNamesByKey.TryGetValue(key, out var name) ? name : string.Empty)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToArray();
        return definition.Visibility switch
        {
            PlannerStateVisibilityPredicate.Always => true,
            PlannerStateVisibilityPredicate.AnyRequiredPowerset => matchingSet,
            PlannerStateVisibilityPredicate.AnyRequiredPower =>
                requiredPowerNames.Length == 0 || requiredPowerNames.Any(build.OwnsPowerByFullName),
            PlannerStateVisibilityPredicate.AllRequiredPowers =>
                requiredPowerNames.Length == 0 || requiredPowerNames.All(build.OwnsPowerByFullName),
            _ => false
        };
    }

    public static RuntimePlannerStateCatalog Create(ProviderPackage package, IDatabase database)
    {
        var powers = (database.Power ?? [])
            .Where(power => power != null && !string.IsNullOrWhiteSpace(power!.StableKey))
            .ToDictionary(power => power!.StableKey, power => power!, DataKeyComparer.Instance);
        var archetypeKeys = (database.Classes ?? [])
            .Where(archetype => archetype != null && !string.IsNullOrWhiteSpace(archetype.ClassName))
            .Select(archetype => new DataKey("archetype", archetype.ClassName).Value)
            .ToHashSet(DataKeyComparer.Instance);
        var powersetKeys = (database.Powersets ?? [])
            .Where(powerset => powerset != null && !string.IsNullOrWhiteSpace(powerset.FullName))
            .Select(powerset => new DataKey("powerset", powerset!.FullName).Value)
            .ToHashSet(DataKeyComparer.Instance);
        var controls = new Dictionary<string, RuntimePlannerStateControl>(DataKeyComparer.Instance);
        var payloadPowerKeys = new HashSet<string>(DataKeyComparer.Instance);
        var importedControlPowerKeys = package.PlannerState.Families
            .SelectMany(family => family.RequiredImportedControlPowerKeys)
            .ToHashSet(DataKeyComparer.Instance);
        foreach (var definition in package.PlannerState.Controls.OrderBy(item => item.RuleKey, DataKeyComparer.Instance))
        {
            if (!powers.TryGetValue(definition.PowerKey, out var power))
                throw new InvalidDataException($"Planner-state power '{definition.PowerKey}' did not compile into the runtime database.");
            foreach (var key in definition.PayloadPowerKeys.Concat(definition.RequiredPowerKeys))
                if (!powers.ContainsKey(key))
                    throw new InvalidDataException($"Planner-state control '{definition.RuleKey}' references absent power '{key}'.");
            foreach (var key in definition.RequiredArchetypeKeys)
                if (!archetypeKeys.Contains(key))
                    throw new InvalidDataException($"Planner-state control '{definition.RuleKey}' references absent archetype '{key}'.");
            payloadPowerKeys.UnionWith(definition.PayloadPowerKeys);
            foreach (var key in definition.RequiredPowersetKeys)
                if (!powersetKeys.Contains(key))
                    throw new InvalidDataException($"Planner-state control '{definition.RuleKey}' references absent powerset '{key}'.");
            controls.Add(definition.RuleKey, new RuntimePlannerStateControl(definition, power));
        }

        var resolutions = new List<RuntimePlannerStateResolution>();
        foreach (var family in package.PlannerState.Families)
        {
            foreach (var definition in family.Resolutions)
            {
                var requiredControls = definition.RequiredControlRuleKeys.Select(ruleKey =>
                    controls.TryGetValue(ruleKey, out var control)
                        ? control
                        : throw new InvalidDataException(
                            $"Planner-state resolution '{definition.ResolutionKey}' references absent control '{ruleKey}'."))
                    .ToArray();
                var payloadPowers = definition.PayloadPowerKeys.Select(powerKey =>
                    powers.TryGetValue(powerKey, out var power)
                        ? power
                        : throw new InvalidDataException(
                            $"Planner-state resolution '{definition.ResolutionKey}' references absent payload '{powerKey}'."))
                    .ToArray();
                foreach (var resolverPowerKey in definition.ResolverPowerKeys)
                {
                    if (!powers.ContainsKey(resolverPowerKey))
                        throw new InvalidDataException(
                            $"Planner-state resolution '{definition.ResolutionKey}' references absent resolver '{resolverPowerKey}'.");
                }

                payloadPowerKeys.UnionWith(definition.PayloadPowerKeys);
                resolutions.Add(new RuntimePlannerStateResolution(
                    family.FamilyKey,
                    definition,
                    requiredControls,
                    payloadPowers));
            }
        }

        return new RuntimePlannerStateCatalog(
            controls,
            payloadPowerKeys,
            importedControlPowerKeys,
            resolutions,
            package,
            database);
    }

}

public sealed class RuntimePlannerStateControl
{
    private readonly PlannerStateControlDefinition _definition;

    public RuntimePlannerStateControl(PlannerStateControlDefinition definition, IPower power)
    {
        _definition = PackageContractCopy.Clone(definition);
        Power = power;
    }

    // The package contract is editable. Return a copy so consumers cannot change
    // the rule used by an active database session.
    public PlannerStateControlDefinition Definition => PackageContractCopy.Clone(_definition);
    internal PlannerStateControlDefinition RuntimeDefinition => _definition;
    public IPower Power { get; }
}

public sealed class RuntimePlannerStateResolution
{
    private readonly PlannerStateResolutionDefinition _definition;

    public RuntimePlannerStateResolution(
        string familyKey,
        PlannerStateResolutionDefinition definition,
        IReadOnlyList<RuntimePlannerStateControl> requiredControls,
        IReadOnlyList<IPower> payloadPowers)
    {
        FamilyKey = familyKey;
        _definition = PackageContractCopy.Clone(definition);
        RequiredControls = Array.AsReadOnly(requiredControls.ToArray());
        PayloadPowers = Array.AsReadOnly(payloadPowers.ToArray());
    }

    public string FamilyKey { get; }
    public PlannerStateResolutionDefinition Definition => PackageContractCopy.Clone(_definition);
    internal PlannerStateResolutionDefinition RuntimeDefinition => _definition;
    public IReadOnlyList<RuntimePlannerStateControl> RequiredControls { get; }
    public IReadOnlyList<IPower> PayloadPowers { get; }
}
