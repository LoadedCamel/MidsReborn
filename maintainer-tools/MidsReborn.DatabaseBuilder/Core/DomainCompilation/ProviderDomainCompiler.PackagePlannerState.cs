using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using MidsReborn.Data;

using Mids_Reborn.Core;
using Mids_Reborn.Core.Omni;

namespace MidsReborn.DatabaseBuilder.Core.DomainCompilation;

internal sealed partial class ProviderDomainCompiler
{
    /// <summary>
    /// Compiles only the planner controls declared by the provider package. It
    /// deliberately cannot create a missing power; current packages must carry
    /// every canonical or synthetic control before runtime activation.
    /// </summary>
    internal static void CompilePackagePlannerState(IDatabase database, ProviderPackage package)
    {
        var section = package.PlannerState;
        var applyResult = new ProviderCompilationDiagnostics();
        var metadata = section.Powers.ToDictionary(item => item.PowerKey, DataKeyComparer.Instance);
        var powers = (database.Power ?? [])
            .Where(power => power != null)
            .ToDictionary(power => power!.FullName, power => power!, StringComparer.OrdinalIgnoreCase);
        var mutexGroups = section.Controls
            .Where(control => !string.IsNullOrWhiteSpace(control.MutexGroupKey))
            .Select(control => DataKey.Parse(control.MutexGroupKey).Identity)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        database.MutexList = (database.MutexList ?? [])
            .Concat(mutexGroups)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var resolvedControlRuleKeys = section.Families
            .SelectMany(family => family.Resolutions)
            .SelectMany(resolution => resolution.RequiredControlRuleKeys)
            .ToHashSet(DataKeyComparer.Instance);
        var packageDrivenControlNames = section.Controls
            .Where(control => resolvedControlRuleKeys.Contains(control.RuleKey) ||
                              HasPlannerRuntimeBehavior(metadata, control.PowerKey))
            .Select(control => DataKey.Parse(control.PowerKey).Identity)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var packagePayloadNames = section.Families
            .SelectMany(family => family.Resolutions)
            .SelectMany(resolution => resolution.PayloadPowerKeys)
            .Select(key => DataKey.Parse(key).Identity)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Apply generic calculation normalization before configuring controls.
        // Planner relationships and condition identities remain package-owned.
        foreach (var power in powers.Values)
        {
            var behavior = !string.IsNullOrWhiteSpace(power.StableKey) &&
                           metadata.TryGetValue(power.StableKey, out var semantics)
                ? semantics.RuntimeBehavior
                : string.Empty;
            _ = TryConfigureComputedInherentSupportPower(power, behavior);
        }

        foreach (var control in section.Controls.OrderBy(item => item.RuleKey, DataKeyComparer.Instance))
        {
            var fullName = DataKey.Parse(control.PowerKey).Identity;
            if (!powers.TryGetValue(fullName, out var power))
                throw new InvalidDataException($"Planner-state control '{control.RuleKey}' has no compiled power '{control.PowerKey}'.");
            if (packageDrivenControlNames.Contains(fullName))
            {
                ConfigurePackageDrivenControl(power, control, metadata[control.PowerKey], applyResult);
            }
            else if (control.SourceKind == PlannerStateSourceKind.OmniPower)
            {
                // Provider-owned controls (Staff Forms are the first family) keep their
                // imported power mechanics.  The package supplies visibility, mutex and
                // static-resolution behavior; no runtime name table is required.
                power.IncludeFlag = true;
                power.HiddenPower = false;
                power.ShowInSpecialPowerPicker = false;
                power.ShowStatToggle = control.Presentation is
                    PlannerStatePresentation.Toggle or PlannerStatePresentation.ExclusiveToggle;
                power.MutexAuto = !string.IsNullOrWhiteSpace(control.MutexGroupKey);
            }
            else
            {
                throw new InvalidDataException(
                    $"Planner-state control '{control.RuleKey}' has no compiled runtime behavior for '{control.PowerKey}'.");
            }
            if (!string.IsNullOrWhiteSpace(control.MutexGroupKey))
            {
                var mutex = DataKey.Parse(control.MutexGroupKey).Identity;
                power.GroupMembership = MergeMutexGroups(power.GroupMembership, mutex);
                power.NGroupMembership = ResolveMutexGroupIds(database, power.GroupMembership);
            }
        }

        // Validate the completed controls, including visibility and mutex state supplied
        // by this pass. Presentation projections are applied once afterward.
        ValidateImportedPlannerControls(database, section);

        foreach (var power in powers.Values)
        {
            if (string.IsNullOrWhiteSpace(power.StableKey) ||
                !metadata.TryGetValue(power.StableKey, out var semantics) ||
                !semantics.RuntimeBehavior.Equals(
                    "variable-payload",
                    StringComparison.OrdinalIgnoreCase))
                continue;
            ConfigurePackageVariablePower(power, semantics, variableEnabledFallback: true);
        }

        foreach (var payloadName in packagePayloadNames)
        {
            if (!powers.TryGetValue(payloadName, out var payload))
                throw new InvalidDataException($"Planner-state payload '{payloadName}' did not compile into the runtime database.");
            payload.IncludeFlag = false;
            payload.HiddenPower = true;
            payload.InherentType = Enums.eGridType.None;
            payload.ShowStatToggle = false;
            payload.ShowInSpecialPowerPicker = false;
            payload.AlwaysToggle = false;
        }
    }

    private static void ConfigurePackageDrivenControl(
        IPower power,
        MidsReborn.Data.PlannerStateControlDefinition control,
        PlannerStatePowerMetadata metadata,
        ProviderCompilationDiagnostics applyResult)
    {
        power.IncludeFlag = true;
        power.HiddenPower = false;
        power.ShowInSpecialPowerPicker = false;
        power.ShowStatToggle = control.Presentation is
            PlannerStatePresentation.Toggle or
            PlannerStatePresentation.ExclusiveToggle or
            PlannerStatePresentation.StackSelector;
        power.MutexAuto = !string.IsNullOrWhiteSpace(control.MutexGroupKey);
        if (control.SourceKind == PlannerStateSourceKind.PlannerOnly)
        {
            power.InherentType = Enums.eGridType.Powerset;
            power.PowerType = Enums.ePowerType.Auto_;
            power.AlwaysToggle = false;
        }

        var behavior = metadata.RuntimeBehavior;
        if (string.IsNullOrWhiteSpace(behavior))
            return;
        var grid = metadata.Grid;
        if (!string.IsNullOrWhiteSpace(grid))
            power.InherentType = grid.ToLowerInvariant() switch
        {
            "class" => Enums.eGridType.Class,
            "powerset" => Enums.eGridType.Powerset,
            "hidden" => Enums.eGridType.None,
            _ => Enums.eGridType.Power
        };
        power.HiddenPower = grid.Equals("hidden", StringComparison.OrdinalIgnoreCase);
        power.ShowStatToggle = !power.HiddenPower;
        // Package eligibility is evaluated by RuntimePlannerStateCatalog during
        // automatic grants. Keeping a second legacy requirement tree here would
        // make visibility depend on two independently evaluated contracts.
        power.AdvancedRequirements = new AdvancedConditionSet();

        switch (behavior.ToLowerInvariant())
        {
            case "mode-toggle":
                power.PowerType = Enums.ePowerType.Toggle;
                power.AlwaysToggle = false;
                ConfigurePackageModePayload(power, control, applyResult);
                break;
            case "active-click":
                power.PowerType = Enums.ePowerType.Click;
                power.ClickBuff = true;
                power.AlwaysToggle = false;
                power.ModesRequired = Enums.eModeFlags.None;
                ConfigurePackageModePayload(power, control, applyResult);
                break;
            case "variable-control":
            case "assassins-focus":
                power.PowerType = Enums.ePowerType.Auto_;
                power.AlwaysToggle = true;
                ConfigurePackageVariablePower(power, metadata, variableEnabledFallback: true);
                break;
            case "combat-meter":
                power.PowerType = Enums.ePowerType.Auto_;
                power.AlwaysToggle = true;
                ConfigurePackageVariablePower(power, metadata, variableEnabledFallback: false);
                break;
            case "computed-assassination":
            case "computed-defiance":
                power.PowerType = Enums.ePowerType.Auto_;
                power.AlwaysToggle = true;
                power.ShowStatToggle = false;
                break;
        }
        power.IsModified = true;
    }

    private static void ConfigurePackageModePayload(
        IPower power,
        MidsReborn.Data.PlannerStateControlDefinition control,
        ProviderCompilationDiagnostics applyResult)
    {
        if (!PlannerModeMapper.TryGetPlannerMode(control.Mode, out var mode) || mode == PlannerMode.None)
            throw new InvalidDataException(
                $"Planner-state control '{control.RuleKey}' declares unsupported mode '{control.Mode}'.");
        StripPackagePlannerModeEffects(power);
        AddPackagePlannerModePayload(power, mode, applyResult);
    }

    private static void ConfigurePackageVariablePower(
        IPower power,
        PlannerStatePowerMetadata metadata,
        bool variableEnabledFallback)
    {
        power.VariableEnabled = metadata.HasVariableEnabled ? metadata.VariableEnabled : variableEnabledFallback;
        power.VariableName = metadata.VariableName;
        power.VariableMin = metadata.VariableMinimum;
        power.VariableMax = metadata.VariableMaximum;
        power.VariableStart = metadata.VariableStart;
        power.VariableDisplayDivisor = 1d;
        power.VariableDisplayPrecision = 0;
        power.VariableDisplayStep = 1d;
        power.IsModified = true;
    }

    private static bool HasPlannerRuntimeBehavior(
        IReadOnlyDictionary<string, PlannerStatePowerMetadata> metadata,
        string powerKey) =>
        metadata.TryGetValue(powerKey, out var semantics) &&
        !string.IsNullOrWhiteSpace(semantics.RuntimeBehavior);

    private static void StripPackagePlannerModeEffects(IPower power)
    {
        power.Effects = (power.Effects ?? [])
            .Where(effect => effect == null ||
                             effect.EffectType != Enums.eEffectType.SetMode ||
                             !PlannerModeMapper.TryGetPlannerMode(effect.ModeName, out _))
            .ToArray();
    }

    private static void AddPackagePlannerModePayload(IPower power, PlannerMode mode, ProviderCompilationDiagnostics applyResult)
    {
        var modeName = PlannerModeMapper.ToCanonicalName(mode);
        var effects = power.Effects ?? [];
        var nextUniqueId = effects
            .Where(effect => effect != null)
            .Select(effect => effect.UniqueID)
            .DefaultIfEmpty(0)
            .Max() + 1;
        var modeEffect = new Effect
        {
            PowerFullName = power.FullName,
            UniqueID = nextUniqueId,
            EffectClass = Enums.eEffectClass.Primary,
            EffectType = Enums.eEffectType.SetMode,
            ToWho = Enums.eToWho.Self,
            BaseProbability = 1f,
            nMagnitude = 1,
            ModeName = modeName,
            ModeId = OmniModeMapper.TryFromModeName(modeName, out var modeId, out var modeFlag) ? modeId : -1,
            ModeFlag = modeFlag,
            AdvancedConditions = new AdvancedConditionSet()
        };
        Array.Resize(ref effects, effects.Length + 1);
        effects[^1] = modeEffect;
        power.Effects = effects;
        applyResult.PlannerModePayloadsAdded++;
        applyResult.AddLimited(applyResult.PlannerModePayloadDetails,
            $"{power.FullName}: package SetMode {modeName}, InherentType={power.InherentType}");
    }

    private static void ValidateImportedPlannerControls(IDatabase database, PlannerStateSection section)
    {
        var powersByKey = (database.Power ?? [])
            .Where(power => power is not null && !string.IsNullOrWhiteSpace(power.StableKey))
            .Cast<IPower>()
            .ToDictionary(power => power.StableKey, DataKeyComparer.Instance);
        foreach (var family in section.Families)
        {
            foreach (var requiredPowerKey in family.RequiredImportedControlPowerKeys)
            {
                if (!powersByKey.TryGetValue(requiredPowerKey, out var power))
                    throw new InvalidDataException(
                        $"Planner-state family '{family.FamilyKey}' is missing imported control '{requiredPowerKey}'.");

                if (!DataKey.Parse(family.FamilyKey).Identity.EndsWith(":staff_perfection", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (power is not Power staffForm ||
                    staffForm.PowerType != Enums.ePowerType.Toggle ||
                    staffForm.Acquisition.ServerAutoIssue != true ||
                    staffForm.HiddenPower ||
                    !staffForm.IncludeFlag ||
                    !staffForm.MutexAuto ||
                    !staffForm.GroupMembership.Contains("Ammo_Group", StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"Staff planner control '{requiredPowerKey}' did not compile as an auto-issued, visible, mutually exclusive Staff Form.");
                }
            }
        }
    }
}
