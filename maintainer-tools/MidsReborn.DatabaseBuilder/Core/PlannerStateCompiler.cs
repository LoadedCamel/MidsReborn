using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

internal static class PlannerStateCompiler
{
    private const string StaffPerfectionFamily = "staff_perfection";
    private const string StaffPerfectionResolver = "Redirects.Staff_Melee.Perfection_Level";
    private static readonly IReadOnlyDictionary<string, FamilySpec> Specifications = CreateSpecifications()
        .ToDictionary(spec => spec.Name, StringComparer.OrdinalIgnoreCase);

    internal static IReadOnlyList<string> RequiredOmniKeys(PlannerRuleSet rules, OmniSourceIndex sourceIndex)
    {
        var keys = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var enabled in rules.PlannerStateFamilies)
        {
            if (!Specifications.TryGetValue(enabled.Family, out var spec)) continue;
            foreach (var control in spec.Controls)
            {
                if (control.SourceKind == PlannerStateSourceKind.OmniPower)
                    keys.Add(new DataKey("power", control.FullName).Value);
                foreach (var payload in control.PayloadFullNames)
                    keys.Add(new DataKey("power", payload).Value);
            }

            if (enabled.Family.Equals(StaffPerfectionFamily, StringComparison.OrdinalIgnoreCase))
                keys.Add(new DataKey("power", StaffPerfectionResolver).Value);

        }
        foreach (var projection in rules.StaticProjectionOverrides)
        {
            foreach (var key in projection.RequiredControlPowers
                         .Concat(projection.PayloadPowers)
                         .Concat(projection.ResolverPowers))
                keys.Add(DataKey.Parse(key).Value);
        }
        return keys.OrderBy(key => key, DataKeyComparer.Instance).ToArray();
    }

    public static void Compile(
        StagedProviderGraph graph,
        PlannerRuleSet rules,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var section = new PlannerStateSection();
        foreach (var enabled in rules.PlannerStateFamilies.OrderBy(item => item.Family, StringComparer.OrdinalIgnoreCase))
        {
            if (!Specifications.TryGetValue(enabled.Family, out var spec))
            {
                AddError(diagnostics, provider, enabled, "MRBSTATE001", $"Unknown planner-state family '{enabled.Family}'.");
                continue;
            }

            var owningPowersets = enabled.Family.Equals("staff_perfection", StringComparison.OrdinalIgnoreCase)
                ? ResolveRetainedOwningPowersets(graph, spec.OwningSetTokens)
                : ResolveOwningPowersets(graph, spec.OwningSetTokens);
            if (spec.OwningSetTokens.Count > 0 && owningPowersets.Count == 0)
            {
                AddError(diagnostics, provider, enabled, "MRBSTATE002",
                    $"Planner-state family '{enabled.Family}' has no exact provider powerset prerequisite.");
                continue;
            }

            var requiredPowers = ResolveRequiredPowers(graph, spec.RequiredPowerNames, owningPowersets);
            if (spec.RequiredPowerNames.Count > 0 && requiredPowers.Count == 0)
            {
                AddError(diagnostics, provider, enabled, "MRBSTATE003",
                    $"Planner-state family '{enabled.Family}' has no exact provider power prerequisite.");
                continue;
            }

            var requiredArchetypes = ResolveRequiredArchetypes(graph, enabled.RequiredArchetypes);
            if (requiredArchetypes.Count != enabled.RequiredArchetypes.Count)
            {
                var missing = enabled.RequiredArchetypes
                    .Select(key => DataKey.Parse(key).Value)
                    .Except(requiredArchetypes, DataKeyComparer.Instance)
                    .OrderBy(key => key, DataKeyComparer.Instance);
                AddError(diagnostics, provider, enabled, "MRBSTATE016",
                    $"Planner-state family '{enabled.Family}' references absent required archetypes: {string.Join(", ", missing)}.");
                continue;
            }

            var importedArchetypeRequirements = ResolveImportedArchetypeRequirements(graph, spec);
            if (requiredArchetypes.Count == 0)
            {
                requiredArchetypes = importedArchetypeRequirements;
            }
            else if (importedArchetypeRequirements.Count > 0 &&
                     !requiredArchetypes.ToHashSet(DataKeyComparer.Instance)
                         .SetEquals(importedArchetypeRequirements))
            {
                AddError(diagnostics, provider, enabled, "MRBSTATE018",
                    $"Planner-state family '{enabled.Family}' declares archetypes [{string.Join(", ", requiredArchetypes)}], " +
                    $"but its imported control requires [{string.Join(", ", importedArchetypeRequirements)}].");
                continue;
            }

            if (enabled.Family.Equals("combat_engagement", StringComparison.OrdinalIgnoreCase))
            {
                requiredPowers = ResolveEngagementSourcePowers(graph);
                if (requiredPowers.Count == 0)
                {
                    AddError(diagnostics, provider, enabled, "MRBSTATE017",
                        "Engagement is enabled, but no retained playable power uses kEngaged, FastSnipe, or OutOfCombat state.");
                    continue;
                }
            }

            var requiredImportedControls = enabled.Family.Equals("staff_perfection", StringComparison.OrdinalIgnoreCase)
                ? ResolveAndValidateStaffForms(graph, owningPowersets, provider, enabled, diagnostics)
                : [];

            var provenance = new PackageProvenance
            {
                SourcePath = enabled.PackageRulePath.Replace('\\', '/'),
                SourceHash = enabled.RuleFileHash,
                SourceField = $"planner_state_families[{enabled.Family}]",
                SemanticReference = enabled.EvidenceReference.Replace('\\', '/'),
                Reason = enabled.Reason
            };
            var controlRuleKeys = new List<string>();
            var controlRulesByPowerKey = new Dictionary<string, string>(DataKeyComparer.Instance);
            foreach (var control in spec.Controls)
            {
                var powerKey = new DataKey("power", control.FullName).Value;
                if (!graph.TryGet(powerKey, out var power))
                {
                    if (control.SourceKind != PlannerStateSourceKind.PlannerOnly)
                    {
                        AddError(diagnostics, provider, enabled, "MRBSTATE004",
                            $"Planner-state family '{enabled.Family}' requires Omni power '{powerKey}', but it is absent.", powerKey);
                        continue;
                    }

                    power = CreatePlannerPower(control, enabled, provenance);
                    var outcome = graph.AddRecord(power);
                    if (outcome == AddRecordOutcome.ConflictingDuplicate)
                    {
                        AddError(diagnostics, provider, enabled, "MRBSTATE005",
                            $"Planner-state power '{powerKey}' conflicts with another record.", powerKey);
                        continue;
                    }
                }

                if (control.FullName.Equals("Inherent.Inherent.Engagement", StringComparison.OrdinalIgnoreCase))
                    RemodelEngagement(power);
                if (enabled.Family.Equals("storm_brewing", StringComparison.OrdinalIgnoreCase) &&
                    !power.SourceHash.Equals(
                        "A7235A3C06ACD48E31307697F59AA51323E7707EE2750BD67C6AC285B8A964A8",
                        StringComparison.OrdinalIgnoreCase))
                {
                    AddError(diagnostics, provider, enabled, "MRBSTATE019",
                        $"Storm Brewing source '{power.Key}' changed; review its stack limit and tagged chance modifiers.",
                        power.Key);
                    continue;
                }
                if (enabled.Family is "storm_high_winds" or "storm_high_winds_sentinel" &&
                    !PromoteHighWindsActivationEffect(power, enabled, provider, diagnostics))
                    continue;

                // Reused Omni records are still explicit Mids planner controls.
                // Mark the exact control as a scope root; its payloads remain
                // ordinary hidden mechanical dependencies reached below.
                SetProperty(power, "planner_state_control", DataValue.From(true));
                SetProperty(power, "planner_state_mode", DataValue.From(control.Mode));
                if (!string.IsNullOrWhiteSpace(control.RuntimeBehavior))
                    SetProperty(power, "planner_state_runtime_behavior", DataValue.From(control.RuntimeBehavior));
                if (!string.IsNullOrWhiteSpace(control.Grid))
                    SetProperty(power, "planner_state_grid", DataValue.From(control.Grid));
                if (!string.IsNullOrWhiteSpace(control.VariableName))
                {
                    SetProperty(power, "planner_state_variable_enabled", DataValue.From(control.VariableEnabled));
                    SetProperty(power, "planner_state_variable_name", DataValue.From(control.VariableName));
                    SetProperty(power, "planner_state_variable_min", DataValue.From((long)control.VariableMin));
                    SetProperty(power, "planner_state_variable_max", DataValue.From((long)control.VariableMax));
                    SetProperty(power, "planner_state_variable_start", DataValue.From((long)control.VariableStart));
                    SetProperty(power, "planner_state_variable_semantic", DataValue.From(control.VariableSemantic));
                }
                if (control.ConditionAliases.Count > 0)
                    SetProperty(power, "planner_state_condition_aliases", DataValue.FromList(
                        control.ConditionAliases.Select(DataValue.From)));
                if (control.VariableSyncTargets.Count > 0)
                    SetProperty(power, "planner_state_variable_sync_targets", DataValue.FromList(
                        control.VariableSyncTargets.Select(DataValue.From)));
                if (control.ActiveValue > 0)
                    SetProperty(power, "planner_state_active_value", DataValue.From((long)control.ActiveValue));
                if (!string.IsNullOrWhiteSpace(control.ActiveMode))
                    SetProperty(power, "planner_state_active_mode", DataValue.From(control.ActiveMode));
                if (!string.IsNullOrWhiteSpace(control.CountSource))
                    SetProperty(power, "planner_state_count_source", DataValue.From(control.CountSource));
                if (control.ApplyVariableScaling)
                    SetProperty(power, "planner_state_apply_variable_scaling", DataValue.From(true));
                power.Playable = true;
                power.Reachable = true;
                power.Visibility = control.Presentation == PlannerStatePresentation.DisplayOnly
                    ? RecordVisibility.DisplayOnly
                    : RecordVisibility.Selectable;

                var payloadKeys = new List<string>();
                var directPayloadsBelongToResolution = enabled.Family.Equals(
                    StaffPerfectionFamily,
                    StringComparison.OrdinalIgnoreCase);
                foreach (var payloadName in directPayloadsBelongToResolution ? [] : control.PayloadFullNames)
                {
                    var payloadKey = new DataKey("power", payloadName).Value;
                    if (!graph.TryGet(payloadKey, out _))
                    {
                        AddError(diagnostics, provider, enabled, "MRBSTATE006",
                            $"Planner-state control '{powerKey}' requires missing payload '{payloadKey}'.", powerKey);
                        continue;
                    }
                    payloadKeys.Add(payloadKey);
                    if (!power.References.Any(reference =>
                            reference.Relation.Equals("planner-state-payload", StringComparison.OrdinalIgnoreCase) &&
                            DataKeyComparer.Instance.Equals(reference.TargetKey, payloadKey)))
                    {
                        power.References.Add(new RecordReference
                        {
                            Relation = "planner-state-payload",
                            TargetKey = payloadKey,
                            Required = true
                        });
                    }
                }
                if (payloadKeys.Count > 0)
                    SetProperty(power, "planner_state_payloads", DataValue.FromList(payloadKeys.Select(DataValue.From)));

                foreach (var targetName in control.VariableSyncTargets)
                {
                    var targetKey = new DataKey("power", targetName).Value;
                    if (!graph.TryGet(targetKey, out var target))
                        continue;
                    SetProperty(target, "planner_state_runtime_behavior", DataValue.From("variable-payload"));
                    SetProperty(target, "planner_state_variable_enabled", DataValue.From(true));
                    SetProperty(target, "planner_state_variable_name", DataValue.From(control.VariableName));
                    SetProperty(target, "planner_state_variable_min", DataValue.From((long)control.VariableMin));
                    SetProperty(target, "planner_state_variable_max", DataValue.From((long)control.VariableMax));
                    SetProperty(target, "planner_state_variable_start", DataValue.From((long)control.VariableStart));
                    SetProperty(target, "planner_state_variable_semantic", DataValue.From(control.VariableSemantic));
                    SetProperty(target, "planner_state_variable_source", DataValue.From(control.FullName));

                    // Variable-only provider payloads such as Homecoming's Rage_Buff are
                    // intentionally omitted from the playable package. Preserve their
                    // imported formulae on the visible control before closure removes the
                    // alias record. Explicit planner-state payloads remain independent so
                    // actor/recipient routing and stack ownership are not duplicated.
                    if (control.SourceKind == PlannerStateSourceKind.OmniPower &&
                        !control.PayloadFullNames.Contains(targetName, StringComparer.OrdinalIgnoreCase) &&
                        target.TryGetProperty("effects", out var targetEffects) &&
                        targetEffects.Kind == DataValueKind.List &&
                        targetEffects.Items.Count > 0)
                    {
                        var effects = power.TryGetProperty("effects", out var controlEffects) &&
                                      controlEffects.Kind == DataValueKind.List
                            ? controlEffects.Items.Concat(targetEffects.Items)
                            : targetEffects.Items;
                        SetProperty(power, "effects", DataValue.FromList(effects));

                        var foldedSources = power.TryGetProperty("planner_state_folded_variable_payloads", out var existingSources) &&
                                            existingSources.Kind == DataValueKind.List
                            ? existingSources.Items.Concat([DataValue.From(targetKey)])
                            : [DataValue.From(targetKey)];
                        SetProperty(power, "planner_state_folded_variable_payloads", DataValue.FromList(foldedSources));
                    }
                }

                var ruleKey = new DataKey("planner-state", $"{provider.ToString().ToLowerInvariant()}:{enabled.Family}:{control.FullName}").Value;
                controlRuleKeys.Add(ruleKey);
                controlRulesByPowerKey[powerKey] = ruleKey;
                section.Controls.Add(new PlannerStateControlDefinition
                {
                    RuleKey = ruleKey,
                    PowerKey = powerKey,
                    SourceKind = control.SourceKind,
                    Presentation = control.Presentation,
                    Visibility = enabled.Family.Equals("combat_engagement", StringComparison.OrdinalIgnoreCase)
                        ? PlannerStateVisibilityPredicate.AnyRequiredPower
                        : control.Visibility,
                    Mode = control.Mode,
                    MutexGroupKey = string.IsNullOrWhiteSpace(control.MutexGroup)
                        ? string.Empty
                        : new DataKey("mutex-group", control.MutexGroup).Value,
                    RequiredArchetypeKeys = requiredArchetypes,
                    RequiredPowersetKeys = owningPowersets,
                    RequiredPowerKeys = requiredPowers,
                    PayloadPowerKeys = payloadKeys,
                    Provenance = provenance
                });
            }

            if (enabled.Family.Equals(StaffPerfectionFamily, StringComparison.OrdinalIgnoreCase))
            {
                AddImportedStaffFormControls(
                    graph,
                    provider,
                    enabled,
                    requiredImportedControls,
                    provenance,
                    section,
                    controlRuleKeys,
                    controlRulesByPowerKey);
            }

            if (controlRuleKeys.Count > 0)
            {
                var family = new PlannerStateFamilyDefinition
                {
                    FamilyKey = new DataKey("planner-state-family", $"{provider.ToString().ToLowerInvariant()}:{enabled.Family}").Value,
                    DisplayName = spec.DisplayName,
                    ControlRuleKeys = controlRuleKeys,
                    RequiredImportedControlPowerKeys = requiredImportedControls,
                    Provenance = provenance
                };
                family.Resolutions.AddRange(BuildResolutions(
                    graph,
                    provider,
                    enabled,
                    spec,
                    owningPowersets,
                    requiredArchetypes,
                    section.Controls,
                    controlRulesByPowerKey,
                    provenance,
                    diagnostics));
                section.Families.Add(family);
            }
        }

        ApplyStaticProjectionOverrides(graph, rules, provider, section, diagnostics);
        ApplyImpliedModeMetadata(graph, section);
        section.Canonicalize();
        graph.PlannerState = section;
    }

    private static void ApplyImpliedModeMetadata(StagedProviderGraph graph, PlannerStateSection section)
    {
        if (!section.Families.Any(family =>
                DataKey.Parse(family.FamilyKey).Identity.EndsWith(":street_justice_combo", StringComparison.OrdinalIgnoreCase)))
            return;

        foreach (var power in graph.Records.Where(record =>
                     record.Kind == RecordKind.Power &&
                     DataKey.Parse(record.Key).Identity.EndsWith(".Brawling.Combat_Readiness", StringComparison.OrdinalIgnoreCase)))
        {
            SetProperty(power, "planner_state_implied_modes", DataValue.FromList(
                [DataValue.From("combo_level_3")]));
        }
    }

    private static void ApplyStaticProjectionOverrides(
        StagedProviderGraph graph,
        PlannerRuleSet rules,
        ProviderId provider,
        PlannerStateSection section,
        ICollection<BuildDiagnostic> diagnostics)
    {
        foreach (var projection in rules.StaticProjectionOverrides.OrderBy(item => item.Id, DataKeyComparer.Instance))
        {
            var familyKey = new DataKey(
                "planner-state-family",
                $"{provider.ToString().ToLowerInvariant()}:{projection.Family}").Value;
            var family = section.Families.FirstOrDefault(candidate =>
                DataKeyComparer.Instance.Equals(candidate.FamilyKey, familyKey));
            if (family == null)
            {
                AddProjectionError(diagnostics, provider, projection, "MRBSTATE201",
                    $"Static projection '{projection.Id}' targets uncompiled family '{familyKey}'.", familyKey);
                continue;
            }

            var requiredControlRules = new List<string>();
            var invalid = false;
            foreach (var controlPowerKey in projection.RequiredControlPowers)
            {
                var control = section.Controls.FirstOrDefault(candidate =>
                    DataKeyComparer.Instance.Equals(candidate.PowerKey, controlPowerKey) &&
                    family.ControlRuleKeys.Contains(candidate.RuleKey, DataKeyComparer.Instance));
                if (control == null)
                {
                    AddProjectionError(diagnostics, provider, projection, "MRBSTATE202",
                        $"Static projection '{projection.Id}' requires power '{controlPowerKey}', but it is not a control in '{familyKey}'.",
                        controlPowerKey);
                    invalid = true;
                    continue;
                }
                requiredControlRules.Add(control.RuleKey);
            }

            invalid |= !ValidateProjectionTargets(graph, projection.RequiredArchetypes, RecordKind.Archetype,
                projection, provider, diagnostics);
            invalid |= !ValidateProjectionTargets(graph, projection.RequiredPowersets, RecordKind.Powerset,
                projection, provider, diagnostics);
            invalid |= !ValidateProjectionTargets(graph, projection.PayloadPowers, RecordKind.Power,
                projection, provider, diagnostics, requireImported: true);
            invalid |= !ValidateProjectionTargets(graph, projection.ResolverPowers, RecordKind.Power,
                projection, provider, diagnostics, requireImported: true);
            if (invalid)
                continue;

            var provenance = new PackageProvenance
            {
                SourcePath = projection.PackageRulePath.Replace('\\', '/'),
                SourceHash = projection.RuleFileHash,
                SourceField = $"static_projection_overrides[{projection.Id}]",
                SemanticReference = projection.EvidenceReference,
                Reason = projection.Reason,
                TemporaryFallback = true
            };
            family.Resolutions.Add(new PlannerStateResolutionDefinition
            {
                ResolutionKey = new DataKey(
                    "planner-state-resolution",
                    $"{provider.ToString().ToLowerInvariant()}:{projection.Family}:override:{DataKey.Parse(projection.Id).Identity}").Value,
                RequiredControlRuleKeys = requiredControlRules,
                RequiredArchetypeKeys = projection.RequiredArchetypes.Select(key => DataKey.Parse(key).Value).ToList(),
                RequiredPowersetKeys = projection.RequiredPowersets.Select(key => DataKey.Parse(key).Value).ToList(),
                PayloadPowerKeys = projection.PayloadPowers.Select(key => DataKey.Parse(key).Value).ToList(),
                ResolverPowerKeys = projection.ResolverPowers.Select(key => DataKey.Parse(key).Value).ToList(),
                Provenance = provenance
            });
        }
    }

    private static bool ValidateProjectionTargets(
        StagedProviderGraph graph,
        IEnumerable<string> keys,
        RecordKind kind,
        StaticProjectionOverride projection,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics,
        bool requireImported = false)
    {
        var valid = true;
        foreach (var rawKey in keys)
        {
            var key = DataKey.Parse(rawKey).Value;
            if (!graph.TryGet(key, out var record) || record.Kind != kind || requireImported && record.PlannerOnly)
            {
                AddProjectionError(diagnostics, provider, projection, "MRBSTATE203",
                    $"Static projection '{projection.Id}' requires an imported {kind} '{key}', but it is absent, has the wrong kind, or is planner-only.",
                    key);
                valid = false;
            }
        }
        return valid;
    }

    private static void AddProjectionError(
        ICollection<BuildDiagnostic> diagnostics,
        ProviderId provider,
        StaticProjectionOverride projection,
        string code,
        string message,
        string recordKey) => diagnostics.Add(new BuildDiagnostic
        {
            Severity = DiagnosticSeverity.Error,
            Code = code,
            Title = "Reviewed static projection is invalid",
            GroupKey = "planner-state:static-projection",
            Message = message,
            Provider = provider,
            RecordKey = recordKey,
            SourcePath = projection.RuleFile,
            SourceField = projection.Id,
            ContentCategory = "Planner state",
            SuggestedResolution = "Review the dynamic mechanic and choose existing imported controls and exactly one imported payload."
        });

    private static void AddImportedStaffFormControls(
        StagedProviderGraph graph,
        ProviderId provider,
        PlannerStateFamilyEnablement enabled,
        IReadOnlyCollection<string> formPowerKeys,
        PackageProvenance provenance,
        PlannerStateSection section,
        ICollection<string> familyRuleKeys,
        IDictionary<string, string> controlRulesByPowerKey)
    {
        foreach (var formPowerKey in formPowerKeys.OrderBy(key => key, DataKeyComparer.Instance))
        {
            if (!graph.TryGet(formPowerKey, out var form))
                continue;

            var identity = DataKey.Parse(formPowerKey).Identity;
            var powersetIdentity = string.Join('.', identity.Split('.').SkipLast(1));
            var powersetKey = new DataKey("powerset", powersetIdentity).Value;
            var staffMasteryKey = new DataKey("power", $"{powersetIdentity}.Staff_Mastery").Value;
            var axis = form.InternalName.EndsWith("Body", StringComparison.OrdinalIgnoreCase) ? "body" :
                form.InternalName.EndsWith("Mind", StringComparison.OrdinalIgnoreCase) ? "mind" : "soul";
            var ruleKey = new DataKey(
                "planner-state",
                $"{provider.ToString().ToLowerInvariant()}:{enabled.Family}:{identity}").Value;

            SetProperty(form, "planner_state_control", DataValue.From(true));
            SetProperty(form, "planner_state_mode", DataValue.From($"perfection_form_{axis}"));
            SetProperty(form, "planner_state_runtime_behavior", DataValue.From("mode-toggle"));
            SetProperty(form, "planner_state_grid", DataValue.From("powerset"));
            form.Playable = true;
            form.Reachable = true;
            form.Visibility = RecordVisibility.DisplayOnly;

            section.Controls.Add(new PlannerStateControlDefinition
            {
                RuleKey = ruleKey,
                PowerKey = formPowerKey,
                SourceKind = PlannerStateSourceKind.OmniPower,
                Presentation = PlannerStatePresentation.ExclusiveToggle,
                Visibility = PlannerStateVisibilityPredicate.AllRequiredPowers,
                Mode = $"perfection_form_{axis}",
                MutexGroupKey = new DataKey("mutex-group", "Ammo_Group").Value,
                RequiredPowersetKeys = [powersetKey],
                RequiredPowerKeys = [staffMasteryKey],
                Provenance = provenance
            });
            familyRuleKeys.Add(ruleKey);
            controlRulesByPowerKey[formPowerKey] = ruleKey;
        }
    }

    private static IReadOnlyList<PlannerStateResolutionDefinition> BuildResolutions(
        StagedProviderGraph graph,
        ProviderId provider,
        PlannerStateFamilyEnablement enabled,
        FamilySpec spec,
        IReadOnlyCollection<string> owningPowersets,
        IReadOnlyCollection<string> requiredArchetypes,
        IReadOnlyCollection<PlannerStateControlDefinition> allControls,
        IReadOnlyDictionary<string, string> controlRulesByPowerKey,
        PackageProvenance provenance,
        ICollection<BuildDiagnostic> diagnostics)
    {
        if (enabled.Family.Equals(StaffPerfectionFamily, StringComparison.OrdinalIgnoreCase))
        {
            return BuildStaffResolutions(
                graph,
                provider,
                enabled,
                owningPowersets,
                allControls,
                controlRulesByPowerKey,
                provenance,
                diagnostics);
        }

        var resolutions = new List<PlannerStateResolutionDefinition>();
        foreach (var controlSpec in spec.Controls.Where(control => control.PayloadFullNames.Count > 0))
        {
            var controlPowerKey = new DataKey("power", controlSpec.FullName).Value;
            if (!controlRulesByPowerKey.TryGetValue(controlPowerKey, out var controlRuleKey))
                continue;
            var payloadKeys = controlSpec.PayloadFullNames
                .Select(name => new DataKey("power", name).Value)
                .Where(key => graph.TryGet(key, out _))
                .ToList();
            if (payloadKeys.Count == 0)
                continue;

            resolutions.Add(new PlannerStateResolutionDefinition
            {
                ResolutionKey = new DataKey(
                    "planner-state-resolution",
                    $"{provider.ToString().ToLowerInvariant()}:{enabled.Family}:{controlSpec.Mode}").Value,
                RequiredControlRuleKeys = [controlRuleKey],
                RequiredArchetypeKeys = requiredArchetypes.ToList(),
                RequiredPowersetKeys = owningPowersets.ToList(),
                PayloadPowerKeys = payloadKeys,
                Provenance = provenance
            });
        }

        return resolutions;
    }

    private static IReadOnlyList<PlannerStateResolutionDefinition> BuildStaffResolutions(
        StagedProviderGraph graph,
        ProviderId provider,
        PlannerStateFamilyEnablement enabled,
        IReadOnlyCollection<string> owningPowersets,
        IReadOnlyCollection<PlannerStateControlDefinition> allControls,
        IReadOnlyDictionary<string, string> controlRulesByPowerKey,
        PackageProvenance provenance,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var resolverKey = new DataKey("power", StaffPerfectionResolver).Value;
        if (!graph.TryGet(resolverKey, out var resolver))
        {
            AddError(diagnostics, provider, enabled, "MRBSTATE011",
                $"Staff Perfection requires retained resolver '{resolverKey}'.", resolverKey);
            return [];
        }

        var payloads = new Dictionary<(string Axis, int Level), string>();
        foreach (var targetKey in resolver.References
                     .Where(reference => reference.Relation is "granted-power" or "grant-boosted-power")
                     .Select(reference => reference.TargetKey)
                     .Distinct(DataKeyComparer.Instance))
        {
            if (!graph.TryGet(targetKey, out var payload))
            {
                AddError(diagnostics, provider, enabled, "MRBSTATE012",
                    $"Staff resolver references missing GrantPower target '{targetKey}'.", resolverKey);
                continue;
            }

            var match = System.Text.RegularExpressions.Regex.Match(
                DataKey.Parse(payload.Key).Identity,
                @"Perfection_of_(Body|Mind|Soul)_Level_([123])$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!match.Success)
                continue;
            payloads[(match.Groups[1].Value.ToLowerInvariant(), int.Parse(match.Groups[2].Value))] = payload.Key;
        }

        if (payloads.Count != 9)
        {
            AddError(diagnostics, provider, enabled, "MRBSTATE013",
                $"Staff resolver '{resolverKey}' must grant exactly the nine Body/Mind/Soul Perfection payloads; found {payloads.Count}.",
                resolverKey);
            return [];
        }

        if (!ValidateStaffAdvanceGraph(resolver, payloads, provider, enabled, diagnostics))
            return [];

        var levelControls = allControls
            .Where(control => control.Mode.StartsWith("perfection_level_", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(
                control => int.Parse(control.Mode[^1].ToString()),
                control => control.RuleKey);
        var resolutions = new List<PlannerStateResolutionDefinition>();
        foreach (var formControl in allControls.Where(control =>
                     control.Mode.StartsWith("perfection_form_", StringComparison.OrdinalIgnoreCase)))
        {
            var axis = formControl.Mode["perfection_form_".Length..].ToLowerInvariant();
            foreach (var level in Enumerable.Range(1, 3))
            {
                resolutions.Add(CreateStaffResolution(
                    provider,
                    enabled.Family,
                    $"{DataKey.Parse(formControl.PowerKey).Identity}:{axis}:{level}",
                    [formControl.RuleKey, levelControls[level]],
                    [],
                    formControl.RequiredPowersetKeys,
                    [payloads[(axis, level)]],
                    [resolverKey, formControl.PowerKey],
                    provenance));
            }
        }

        var stalkerArchetypes = graph.Records
            .Where(record => record.Kind == RecordKind.Archetype &&
                             Normalize(record.Key).Contains("stalker", StringComparison.Ordinal))
            .Select(record => record.Key)
            .Distinct(DataKeyComparer.Instance)
            .ToArray();
        foreach (var stalkerSet in owningPowersets.Where(key =>
                     DataKey.Parse(key).Identity.StartsWith("Stalker_Melee.", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var level in Enumerable.Range(1, 3))
            {
                resolutions.Add(CreateStaffResolution(
                    provider,
                    enabled.Family,
                    $"{DataKey.Parse(stalkerSet).Identity}:body:{level}",
                    [levelControls[level]],
                    stalkerArchetypes,
                    [stalkerSet],
                    [payloads[("body", level)]],
                    [resolverKey],
                    provenance));
            }
        }

        foreach (var resolution in resolutions)
        {
            foreach (var sourceKey in resolution.ResolverPowerKeys.Concat(resolution.PayloadPowerKeys))
            {
                if (DataKeyComparer.Instance.Equals(sourceKey, resolverKey))
                    continue;
                if (resolver.References.Any(reference =>
                        reference.Relation.Equals("planner-state-resolution", StringComparison.OrdinalIgnoreCase) &&
                        DataKeyComparer.Instance.Equals(reference.TargetKey, sourceKey)))
                    continue;
                resolver.References.Add(new RecordReference
                {
                    Relation = "planner-state-resolution",
                    TargetKey = sourceKey,
                    Required = true
                });
            }
        }

        return resolutions;
    }

    private static bool ValidateStaffAdvanceGraph(
        PackageRecord resolver,
        IReadOnlyDictionary<(string Axis, int Level), string> payloads,
        ProviderId provider,
        PlannerStateFamilyEnablement enabled,
        ICollection<BuildDiagnostic> diagnostics)
    {
        if (!resolver.TryGetProperty("effects", out var effects))
        {
            AddError(diagnostics, provider, enabled, "MRBSTATE014",
                $"Staff resolver '{resolver.Key}' does not contain its imported effect graph.", resolver.Key);
            return false;
        }

        var steps = EnumerateObjects(effects)
            .Select(value => ReadTransition(value))
            .Where(step => step.Grants.Count > 0 || step.Revokes.Count > 0)
            .ToArray();
        var valid = true;
        foreach (var axis in new[] { "body", "mind", "soul" })
        {
            var level1 = payloads[(axis, 1)];
            var level2 = payloads[(axis, 2)];
            var level3 = payloads[(axis, 3)];
            var id1 = DataKey.Parse(level1).Identity;
            var id2 = DataKey.Parse(level2).Identity;
            var id3 = DataKey.Parse(level3).Identity;

            var grantsFirst = steps.Any(step =>
                step.Grants.Contains(level1, DataKeyComparer.Instance) &&
                step.Revokes.Count == 0 &&
                IsNegatedOwnPower(step.Condition, id1) &&
                IsNegatedOwnPower(step.Condition, id2) &&
                IsNegatedOwnPower(step.Condition, id3));
            var advancesToSecond = steps.Any(step =>
                step.Grants.Contains(level2, DataKeyComparer.Instance) &&
                step.Revokes.Contains(level1, DataKeyComparer.Instance) &&
                IsPositiveOwnPower(step.Condition, id1));
            var advancesToThird = steps.Any(step =>
                step.Grants.Contains(level3, DataKeyComparer.Instance) &&
                step.Revokes.Contains(level2, DataKeyComparer.Instance) &&
                IsPositiveOwnPower(step.Condition, id2) &&
                IsPositiveOwnPower(step.Condition, id3));

            if (grantsFirst && advancesToSecond && advancesToThird)
                continue;

            valid = false;
            AddError(diagnostics, provider, enabled, "MRBSTATE014",
                $"Staff resolver '{resolver.Key}' does not define a deterministic {axis} none→1→2→3 Grant/Revoke progression through source.ownPower? conditions.",
                resolver.Key);
        }

        return valid;

        static IEnumerable<DataValue> EnumerateObjects(DataValue value)
        {
            if (value.Kind == DataValueKind.Object)
            {
                yield return value;
                foreach (var property in value.Properties)
                foreach (var nested in EnumerateObjects(property.Value))
                    yield return nested;
            }
            foreach (var item in value.Items)
            foreach (var nested in EnumerateObjects(item))
                yield return nested;
        }

        static StaffTransition ReadTransition(DataValue value)
        {
            var condition = value.FindObjectProperty("requires_expression")?.StringOrEmpty() ?? string.Empty;
            var grants = new HashSet<string>(DataKeyComparer.Instance);
            var revokes = new HashSet<string>(DataKeyComparer.Instance);
            var templates = value.FindObjectProperty("templates");
            if (templates is not { Kind: DataValueKind.List })
                return new StaffTransition(condition, grants, revokes);

            foreach (var template in templates.Items.Where(item => item.Kind == DataValueKind.Object))
            {
                var attributes = template.FindObjectProperty("attribs")?.EnumerateStrings()
                    .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
                var target = attributes.Contains("Grant_Power") || attributes.Contains("Grant_Boosted_Power")
                    ? grants
                    : attributes.Contains("Revoke_Power")
                        ? revokes
                        : null;
                if (target is null) continue;
                var names = template.FindObjectProperty("params")?
                    .FindObjectProperty("power_names")?.EnumerateStrings() ?? [];
                foreach (var name in names.Where(name => !string.IsNullOrWhiteSpace(name)))
                    target.Add(new DataKey("power", name).Value);
            }
            return new StaffTransition(condition, grants, revokes);
        }

        static bool IsNegatedOwnPower(string expression, string identity) =>
            expression.Contains($"!source.ownPower?({identity})", StringComparison.OrdinalIgnoreCase);

        static bool IsPositiveOwnPower(string expression, string identity) =>
            expression.Contains($"source.ownPower?({identity})", StringComparison.OrdinalIgnoreCase) &&
            !expression.Contains($"!source.ownPower?({identity})", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record StaffTransition(
        string Condition,
        IReadOnlySet<string> Grants,
        IReadOnlySet<string> Revokes);

    private static PlannerStateResolutionDefinition CreateStaffResolution(
        ProviderId provider,
        string family,
        string identity,
        List<string> requiredControls,
        IEnumerable<string> requiredArchetypes,
        IEnumerable<string> requiredPowersets,
        List<string> payloads,
        List<string> resolvers,
        PackageProvenance provenance) => new()
    {
        ResolutionKey = new DataKey(
            "planner-state-resolution",
            $"{provider.ToString().ToLowerInvariant()}:{family}:{identity}").Value,
        RequiredControlRuleKeys = requiredControls,
        RequiredArchetypeKeys = requiredArchetypes.ToList(),
        RequiredPowersetKeys = requiredPowersets.ToList(),
        PayloadPowerKeys = payloads,
        ResolverPowerKeys = resolvers,
        Provenance = provenance
    };

    private static PackageRecord CreatePlannerPower(
        ControlSpec control,
        PlannerStateFamilyEnablement enabled,
        PackageProvenance provenance)
    {
        var fullName = control.FullName;
        var name = fullName.Split('.').Last();
        var powerset = string.Join('.', fullName.Split('.').Take(2));
        return new PackageRecord
        {
            Key = new DataKey("power", fullName).Value,
            Kind = RecordKind.Power,
            InternalName = name,
            DisplayName = control.DisplayName,
            Visibility = RecordVisibility.Selectable,
            Playable = true,
            Reachable = true,
            PlannerOnly = true,
            SourcePath = provenance.SourcePath,
            SourceHash = provenance.SourceHash,
            Properties =
            [
                Property("name", name),
                Property("full_name", fullName),
                Property("powerset", powerset),
                Property("display_name", control.DisplayName),
                Property("display_short_help", "Mids planner-state control."),
                Property("display_help", enabled.Reason),
                Property("icon", control.Icon),
                Property("available_level", 0L),
                Property("type", control.Presentation == PlannerStatePresentation.Toggle ? "Toggle" : "Auto"),
                Property("accuracy", 1d),
                Property("planner_state_mode", control.Mode),
                new DataProperty { Name = "planner_state_control", Value = DataValue.From(true) }
            ],
            References =
            [
                new RecordReference
                {
                    Relation = "powerset",
                    TargetKey = new DataKey("powerset", powerset).Value,
                    Required = false
                }
            ]
        };
    }

    private static void RemodelEngagement(PackageRecord record)
    {
        SetProperty(record, "display_name", DataValue.From("Engagement"));
        SetProperty(record, "display_short_help", DataValue.From("Planner combat-state toggle."));
        SetProperty(record, "display_help", DataValue.From(
            "Planner-only toggle. Turn this on to make Mids treat the character as engaged/in combat."));
        SetProperty(record, "type", DataValue.From("Toggle"));
        SetProperty(record, "planner_state_mode", DataValue.From("engaged"));
        record.PlannerOnly = true;
        record.Playable = true;
    }

    private static bool PromoteHighWindsActivationEffect(
        PackageRecord power,
        PlannerStateFamilyEnablement enabled,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var expectedHash = enabled.Family.Equals("storm_high_winds_sentinel", StringComparison.OrdinalIgnoreCase)
            ? "158A5AB82EADAD8E5E4D3053E205BAC0BF1CFD3D89379F0D54E9C4B7E235FE67"
            : "A24B1FE898C105A0053D952522FABBBAA98F58DC1301D7E51A0E14EAF5DAC4BB";
        if (!power.SourceHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase) ||
            !power.TryGetProperty("activation_effects", out var activation) ||
            activation.Kind != DataValueKind.List || activation.Items.Count != 1 ||
            !power.TryGetProperty("effects", out var effects) || effects.Kind != DataValueKind.List)
        {
            AddError(diagnostics, provider, enabled, "MRBSTATE019",
                $"High Winds source '{power.Key}' changed; review its timed chance modifier before rebuilding the scenario control.",
                power.Key);
            return false;
        }

        // This imported Auto power is presented as an explicitly selected planner
        // state. Its activated modifier must live on the same compiled Power as
        // its wind effects, since runtime compilation reads the effects array.
        SetProperty(power, "effects", DataValue.FromList(effects.Items.Concat(activation.Items)));
        SetProperty(power, "activation_effects", DataValue.FromList([]));
        return true;
    }

    private static void SetProperty(PackageRecord record, string name, DataValue value)
    {
        var property = record.Properties.FirstOrDefault(item => item.Name.Equals(name, StringComparison.Ordinal));
        if (property is null) record.Properties.Add(new DataProperty { Name = name, Value = value });
        else property.Value = value;
    }

    private static DataProperty Property(string name, string value) => new() { Name = name, Value = DataValue.From(value) };
    private static DataProperty Property(string name, long value) => new() { Name = name, Value = DataValue.From(value) };
    private static DataProperty Property(string name, double value) => new() { Name = name, Value = DataValue.From(value) };

    private static List<string> ResolveOwningPowersets(StagedProviderGraph graph, IReadOnlyList<string> tokens) => graph.Records
        .Where(record => record.Kind == RecordKind.Powerset && IsPlayableMaterialization(record))
        .Where(record => tokens.Any(token =>
            Normalize(record.Key).Contains(Normalize(token), StringComparison.Ordinal) ||
            Normalize(record.DisplayName).Contains(Normalize(token), StringComparison.Ordinal)))
        .Select(record => record.Key)
        .Distinct(DataKeyComparer.Instance)
        .OrderBy(key => key, DataKeyComparer.Instance)
        .ToList();

    private static List<string> ResolveRetainedOwningPowersets(
        StagedProviderGraph graph,
        IReadOnlyList<string> tokens) => graph.Records
        .Where(record => record.Kind == RecordKind.Powerset)
        .Where(record => tokens.Any(token =>
            Normalize(DataKey.Parse(record.Key).Identity.Split('.').Last())
                .Equals(Normalize(token), StringComparison.Ordinal)))
        .Select(record => record.Key)
        .Distinct(DataKeyComparer.Instance)
        .OrderBy(key => key, DataKeyComparer.Instance)
        .ToList();

    private static bool IsPlayableMaterialization(PackageRecord record) =>
        record.TryGetProperty("materialization_reason", out var reason) &&
        reason.StringOrEmpty() is nameof(MaterializationReason.PlayableRoot) or nameof(MaterializationReason.ProviderSystemRoot);

    private static List<string> ResolveRequiredArchetypes(
        StagedProviderGraph graph,
        IReadOnlyCollection<string> configuredKeys) => configuredKeys
        .Select(key => DataKey.Parse(key).Value)
        .Where(key => graph.TryGet(key, out var record) && record.Kind == RecordKind.Archetype)
        .Distinct(DataKeyComparer.Instance)
        .OrderBy(key => key, DataKeyComparer.Instance)
        .ToList();

    private static List<string> ResolveImportedArchetypeRequirements(
        StagedProviderGraph graph,
        FamilySpec spec)
    {
        var result = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var control in spec.Controls.Where(item => item.SourceKind == PlannerStateSourceKind.OmniPower))
        {
            if (!graph.TryGet(new DataKey("power", control.FullName).Value, out var power))
                continue;
            var expressions = power.Requirements
                .Where(requirement => requirement.Context.Equals("requires", StringComparison.OrdinalIgnoreCase))
                .Select(requirement => requirement.RawExpression)
                .Concat(power.TryGetProperty("requires", out var requires)
                    ? [requires.StringOrEmpty()]
                    : []);
            foreach (var expression in expressions.Where(expression => !string.IsNullOrWhiteSpace(expression)))
            {
                var matches = System.Text.RegularExpressions.Regex.Matches(
                    expression,
                    "['\"]?\\$archetype['\"]?\\s*(?:==|eq)\\s*@(?<class>Class_[A-Za-z0-9_-]+)",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                foreach (System.Text.RegularExpressions.Match match in matches)
                {
                    var archetypeKey = new DataKey("archetype", match.Groups["class"].Value).Value;
                    if (graph.TryGet(archetypeKey, out var archetype) && archetype.Kind == RecordKind.Archetype)
                        result.Add(archetypeKey);
                }
            }
        }

        return result.OrderBy(key => key, DataKeyComparer.Instance).ToList();
    }

    private static List<string> ResolveEngagementSourcePowers(StagedProviderGraph graph)
    {
        var playablePowersets = graph.Records
            .Where(record => record.Kind == RecordKind.Powerset && IsPlayableMaterialization(record))
            .Select(record => record.Key)
            .ToHashSet(DataKeyComparer.Instance);
        return graph.Records
            .Where(record => record.Kind == RecordKind.Power &&
                             !record.Key.Equals("power:Inherent.Inherent.Engagement", StringComparison.OrdinalIgnoreCase))
            .Where(record => HasPlayableOwningPowerset(record, playablePowersets))
            .Where(ReferencesEngagementState)
            .Select(record => record.Key)
            .Distinct(DataKeyComparer.Instance)
            .OrderBy(key => key, DataKeyComparer.Instance)
            .ToList();
    }

    internal static void FinalizeEngagementEligibility(
        StagedProviderGraph graph,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var engagement = graph.PlannerState.Controls.FirstOrDefault(control =>
            control.PowerKey.Equals("power:Inherent.Inherent.Engagement", StringComparison.OrdinalIgnoreCase));
        if (engagement == null)
            return;

        var selectablePowerKeys = graph.Projections
            .Where(projection => projection.Selectable)
            .Select(projection => projection.PowerKey)
            .ToHashSet(DataKeyComparer.Instance);
        engagement.RequiredPowerKeys = graph.Records
            .Where(record => record.Kind == RecordKind.Power && selectablePowerKeys.Contains(record.Key))
            .Where(record => !record.Key.Equals(engagement.PowerKey, StringComparison.OrdinalIgnoreCase))
            .Where(ReferencesEngagementState)
            .Select(record => record.Key)
            .Distinct(DataKeyComparer.Instance)
            .OrderBy(key => key, DataKeyComparer.Instance)
            .ToList();
        if (engagement.RequiredPowerKeys.Count == 0)
        {
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "MRBSTATE017",
                Message = "Engagement is enabled, but no retained selectable power uses kEngaged, FastSnipe, or OutOfCombat state.",
                Provider = provider,
                RecordKey = engagement.PowerKey,
                PlayableReachable = true
            });
        }

        if (graph.TryGet(engagement.PowerKey, out var engagementPower))
        {
            var forcingPowerKeys = ResolveEngagementForcingPowerKeys(graph);
            SetProperty(
                engagementPower,
                "planner_state_forced_by_power_keys",
                DataValue.FromList(forcingPowerKeys.Select(DataValue.From)));
        }

        graph.PlannerState.Canonicalize();
    }

    private static IReadOnlyList<string> ResolveEngagementForcingPowerKeys(StagedProviderGraph graph)
    {
        var result = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var power in graph.Records.Where(record =>
                     record.Kind == RecordKind.Power && ReferencesEngagementState(record)))
        {
            var expressions = power.Properties.SelectMany(property => property.Value.EnumerateStrings())
                .Concat(power.Requirements.Concat(power.Conditions).Select(condition => condition.RawExpression));
            foreach (var expression in expressions.Where(value =>
                         !string.IsNullOrWhiteSpace(value) &&
                         (value.Contains("kEngaged", StringComparison.OrdinalIgnoreCase) ||
                          value.Contains("FastSnipe", StringComparison.OrdinalIgnoreCase))))
            {
                var matches = System.Text.RegularExpressions.Regex.Matches(
                    expression,
                    "(?:source\\.)?ownPower\\?\\(\\s*(?<power>[A-Za-z0-9_.-]+)\\s*\\)",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant);
                foreach (System.Text.RegularExpressions.Match match in matches)
                {
                    var key = new DataKey("power", match.Groups["power"].Value).Value;
                    if (graph.TryGet(key, out var target) && target.Kind == RecordKind.Power)
                        result.Add(key);
                }
            }
        }

        return result.OrderBy(key => key, DataKeyComparer.Instance).ToArray();
    }

    private static bool HasPlayableOwningPowerset(
        PackageRecord power,
        IReadOnlySet<string> playablePowersets)
    {
        if (power.References.Any(reference =>
                reference.Relation.Equals("powerset", StringComparison.OrdinalIgnoreCase) &&
                playablePowersets.Contains(reference.TargetKey)))
            return true;

        var identity = DataKey.Parse(power.Key).Identity;
        return playablePowersets.Any(powerset =>
            identity.StartsWith($"{DataKey.Parse(powerset).Identity}.", StringComparison.OrdinalIgnoreCase));
    }

    private static bool ReferencesEngagementState(PackageRecord power)
    {
        static bool IsEngagementToken(string value) =>
            value.Contains("kEngaged", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("FastSnipe", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("OutOfCombat", StringComparison.OrdinalIgnoreCase);

        return power.Properties.Any(property => property.Value.EnumerateStrings().Any(IsEngagementToken)) ||
               power.Requirements.Concat(power.Conditions).Any(condition =>
                   IsEngagementToken(condition.RawExpression) ||
                   condition.ExpressionTree.EnumerateStrings().Any(IsEngagementToken));
    }

    private static List<string> ResolveRequiredPowers(
        StagedProviderGraph graph,
        IReadOnlyList<string> names,
        IReadOnlyCollection<string> owningPowersets) => graph.Records
        .Where(record => record.Kind == RecordKind.Power && names.Any(name =>
            Normalize(record.InternalName).Equals(Normalize(name), StringComparison.Ordinal) ||
            Normalize(DataKey.Parse(record.Key).Identity.Split('.').Last()).Equals(Normalize(name), StringComparison.Ordinal)))
        .Where(record => owningPowersets.Count == 0 || owningPowersets.Any(powersetKey =>
            record.Key.StartsWith($"power:{DataKey.Parse(powersetKey).Identity}.", StringComparison.OrdinalIgnoreCase)) ||
            record.References.Any(reference => reference.Relation.Equals("powerset", StringComparison.OrdinalIgnoreCase) &&
                                               owningPowersets.Contains(reference.TargetKey, DataKeyComparer.Instance)))
        .Select(record => record.Key)
        .Distinct(DataKeyComparer.Instance)
        .OrderBy(key => key, DataKeyComparer.Instance)
        .ToList();

    private static List<string> ResolveAndValidateStaffForms(
        StagedProviderGraph graph,
        IReadOnlyCollection<string> owningPowersets,
        ProviderId provider,
        PlannerStateFamilyEnablement enabled,
        ICollection<BuildDiagnostic> diagnostics)
    {
        string[] formNames = ["Form_of_the_Body", "Form_of_the_Mind", "Form_of_the_Soul"];
        var importedControls = new List<string>();
        foreach (var powersetKey in owningPowersets.OrderBy(key => key, DataKeyComparer.Instance))
        {
            var powersetIdentity = DataKey.Parse(powersetKey).Identity;
            var forms = formNames
                .Select(name => new DataKey("power", $"{powersetIdentity}.{name}").Value)
                .Where(key => graph.TryGet(key, out _))
                .ToArray();

            // Homecoming Stalker Staff Fighting uses implicit Body behavior and intentionally
            // has no Body/Mind/Soul selector. Every other retained Staff Fighting set must
            // carry the complete three-form provider contract.
            var isStalker = powersetIdentity.StartsWith("Stalker_Melee.", StringComparison.OrdinalIgnoreCase);
            if (isStalker && forms.Length == 0)
                continue;
            if (forms.Length != formNames.Length)
            {
                AddError(diagnostics, provider, enabled, "MRBSTATE007",
                    $"Staff Fighting powerset '{powersetKey}' has {forms.Length} of its three required provider Forms.",
                    powersetKey);
                continue;
            }

            var staffMasteryKey = new DataKey("power", $"{powersetIdentity}.Staff_Mastery").Value;
            foreach (var formKey in forms)
            {
                graph.TryGet(formKey, out var form);
                ValidateStaffFormRecord(graph, form!, staffMasteryKey, provider, enabled, diagnostics);
                importedControls.Add(formKey);
            }
        }

        if (importedControls.Count == 0 && owningPowersets.Any(key =>
                !DataKey.Parse(key).Identity.StartsWith("Stalker_Melee.", StringComparison.OrdinalIgnoreCase)))
        {
            AddError(diagnostics, provider, enabled, "MRBSTATE008",
                "Staff Perfection is enabled, but no complete provider-owned Staff Form controls were retained.");
        }

        return importedControls
            .Distinct(DataKeyComparer.Instance)
            .OrderBy(key => key, DataKeyComparer.Instance)
            .ToList();
    }

    private static void ValidateStaffFormRecord(
        StagedProviderGraph graph,
        PackageRecord form,
        string staffMasteryKey,
        ProviderId provider,
        PlannerStateFamilyEnablement enabled,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var validType = form.TryGetProperty("type", out var type) &&
                        type.StringOrEmpty().Equals("Toggle", StringComparison.OrdinalIgnoreCase);
        var autoIssued = form.TryGetProperty("auto_issue", out var autoIssue) &&
                         autoIssue.Kind == DataValueKind.Boolean && autoIssue.BooleanValue;
        var exactRequirement = form.TryGetProperty("requires", out var requires) &&
                               !string.IsNullOrWhiteSpace(requires.StringOrEmpty()) &&
                               DataKeyComparer.Instance.Equals(
                                   new DataKey("power", requires.StringOrEmpty()).Value,
                                   staffMasteryKey);
        var ammoGroup = form.TryGetProperty("group_membership", out var memberships) &&
                        memberships.Kind == DataValueKind.List &&
                        memberships.Items.Any(item => item.StringOrEmpty().Equals("Ammo_Group", StringComparison.OrdinalIgnoreCase));
        if (!validType || !autoIssued || !exactRequirement || !ammoGroup)
        {
            AddError(diagnostics, provider, enabled, "MRBSTATE009",
                $"Staff Form '{form.Key}' must be an auto-issued Toggle requiring '{staffMasteryKey}' and belonging to Ammo_Group.",
                form.Key);
        }

        var formName = DataKey.Parse(form.Key).Identity.Split('.').Last();
        var ownAxis = formName.EndsWith("Body", StringComparison.OrdinalIgnoreCase) ? "Body" :
            formName.EndsWith("Mind", StringComparison.OrdinalIgnoreCase) ? "Mind" : "Soul";
        var expectedForeignPayloads = new[] { "Body", "Mind", "Soul" }
            .Where(axis => !axis.Equals(ownAxis, StringComparison.OrdinalIgnoreCase))
            .SelectMany(axis => Enumerable.Range(1, 3).Select(level =>
                new DataKey("power", $"Temporary_Powers.Temporary_Powers.Perfection_of_{axis}_Level_{level}").Value))
            .ToArray();
        var referenced = form.References.Select(reference => reference.TargetKey).ToHashSet(DataKeyComparer.Instance);
        foreach (var payloadKey in expectedForeignPayloads)
        {
            if (!graph.TryGet(payloadKey, out _) || !referenced.Contains(payloadKey))
            {
                AddError(diagnostics, provider, enabled, "MRBSTATE010",
                    $"Staff Form '{form.Key}' does not preserve its provider relationship to payload '{payloadKey}'.",
                    form.Key);
            }
        }
    }

    private static string Normalize(string value) => new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static void AddError(
        ICollection<BuildDiagnostic> diagnostics,
        ProviderId provider,
        PlannerStateFamilyEnablement enabled,
        string code,
        string message,
        string recordKey = "") => diagnostics.Add(new BuildDiagnostic
        {
            Severity = DiagnosticSeverity.Error,
            Code = code,
            Title = "Planner-state compilation is incomplete",
            GroupKey = "planner-state:compile",
            Message = message,
            Provider = provider,
            RecordKey = recordKey,
            SourcePath = enabled.RuleFile,
            SourceField = enabled.Family,
            ContentCategory = "Planner state",
            SuggestedResolution = "Review the provider planner-state parity artifact and exact Omni prerequisites."
        });

    private static IReadOnlyList<FamilySpec> CreateSpecifications() =>
    [
        Family("combat_engagement", "Engagement", [], [],
            Omni("Inherent.Inherent.Engagement", "Engagement", PlannerStatePresentation.Toggle, PlannerStateVisibilityPredicate.Always, "engaged",
                runtimeBehavior: "mode-toggle", grid: "power")),
        Family("street_justice_combo", "Street Justice Combo", ["streetjustice"], [],
            Synthetic("Inherent.Inherent.Combo_Level_1", "Combo 1", "combo_level_1", "Planner.ComboLevel", ["Temporary_Powers.Temporary_Powers.Combo_Level_1"], icon: "brawling_combolevel1.png", runtimeBehavior: "mode-toggle", grid: "powerset"),
            Synthetic("Inherent.Inherent.Combo_Level_2", "Combo 2", "combo_level_2", "Planner.ComboLevel", ["Temporary_Powers.Temporary_Powers.Combo_Level_2"], icon: "brawling_combolevel2.png", runtimeBehavior: "mode-toggle", grid: "powerset"),
            Synthetic("Inherent.Inherent.Combo_Level_3", "Combo 3", "combo_level_3", "Planner.ComboLevel", ["Temporary_Powers.Temporary_Powers.Combo_Level_3"], icon: "brawling_combolevel3.png", runtimeBehavior: "mode-toggle", grid: "powerset")),
        Family("staff_perfection", "Staff Perfection", ["stafffighting"], ["staffmastery"],
            Synthetic("Inherent.Inherent.Perfection_Level_1", "Perfection 1", "perfection_level_1", "Planner.StaffPerfectionLevel", PerfectionPayloads(1), icon: "stafffighting_perfectionofbodylevel1.png", runtimeBehavior: "mode-toggle", grid: "powerset"),
            Synthetic("Inherent.Inherent.Perfection_Level_2", "Perfection 2", "perfection_level_2", "Planner.StaffPerfectionLevel", PerfectionPayloads(2), icon: "stafffighting_perfectionofbodylevel2.png", runtimeBehavior: "mode-toggle", grid: "powerset"),
            Synthetic("Inherent.Inherent.Perfection_Level_3", "Perfection 3", "perfection_level_3", "Planner.StaffPerfectionLevel", PerfectionPayloads(3), icon: "stafffighting_perfectionofbodylevel3.png", runtimeBehavior: "mode-toggle", grid: "powerset")),
        Family("assassination", "Assassination", [], [],
            Omni("Inherent.Inherent.Assassination", "Assassination", PlannerStatePresentation.DisplayOnly, PlannerStateVisibilityPredicate.Always, "assassination",
                runtimeBehavior: "computed-assassination", grid: "class",
                countSource: "Temporary_Powers.Temporary_Powers.Assassins_Focus"),
            Synthetic("Inherent.Inherent.Stalker_Hidden", "From Hide", "stalker_hidden", icon: "brawling_placate.png",
                runtimeBehavior: "mode-toggle", grid: "class")),
        Family("assassins_focus", "Assassin's Focus", [], [],
            Omni("Temporary_Powers.Temporary_Powers.Assassins_Focus", "Assassin's Focus", PlannerStatePresentation.StackSelector, PlannerStateVisibilityPredicate.Always, "assassins_focus",
                runtimeBehavior: "assassins-focus", grid: "hidden", variableName: "Stacks", variableMax: 3,
                variableSemantic: "count", activeMode: "assassination", applyVariableScaling: true)),
        Family("opportunity", "Opportunity", [], [],
            Omni("Inherent.Inherent.Opportunity", "Opportunity", PlannerStatePresentation.StackSelector, PlannerStateVisibilityPredicate.Always, "opportunity",
                runtimeBehavior: "combat-meter", grid: "class", variableName: "Meter", variableMax: 100,
                variableEnabled: false, variableSemantic: "meter-percent", conditionAliases: ["Inherent.Inherent.Opportunity_Meter"],
                variableSyncTargets: ["Inherent.Inherent.Opportunity_Meter"])),
        Family("domination", "Domination", [], [],
            Omni("Inherent.Inherent.Domination", "Domination", PlannerStatePresentation.Toggle, PlannerStateVisibilityPredicate.Always, "domination_active",
                runtimeBehavior: "active-click", grid: "class",
                conditionAliases: ["Inherent.Inherent.Domination_Meter", "Inherent.Inherent.Domination_Mode"], activeValue: 100)),
        Family("fury", "Fury", [], [],
            Omni("Inherent.Inherent.Rage", "Fury", PlannerStatePresentation.StackSelector, PlannerStateVisibilityPredicate.Always, "fury",
                runtimeBehavior: "variable-control", grid: "class", variableName: "Meter", variableMax: 100,
                variableSemantic: "meter-percent", conditionAliases: ["Inherent.Inherent.Rage_Buff"],
                variableSyncTargets: ["Inherent.Inherent.Rage_Buff"])),
        Family("containment", "Containment", [], [],
            Omni("Inherent.Inherent.Containment", "Containment", PlannerStatePresentation.Toggle, PlannerStateVisibilityPredicate.Always, "containment",
                runtimeBehavior: "mode-toggle", grid: "class")),
        Family("defiance", "Defiance", [], [],
            Omni("Inherent.Inherent.Defiance", "Defiance", PlannerStatePresentation.DisplayOnly, PlannerStateVisibilityPredicate.Always, "defiance",
                runtimeBehavior: "computed-defiance", grid: "class")),
        Family("blood_frenzy", "Blood Frenzy", ["savagemelee"], [],
            Synthetic("Inherent.Inherent.Blood_Frenzy", "Blood Frenzy", "blood_frenzy", payloads: ["Temporary_Powers.Temporary_Powers.Savage_Melee_Blood_Frenzy_Stalker"], presentation: PlannerStatePresentation.StackSelector, icon: "savagemelee_bloodfrenzy.png",
                runtimeBehavior: "variable-control", grid: "powerset", variableName: "Stacks", variableMax: 5,
                variableSemantic: "count", conditionAliases: ["Temporary_Powers.Temporary_Powers.Savage_Melee_Blood_Frenzy_Stalker"],
                variableSyncTargets: ["Temporary_Powers.Temporary_Powers.Savage_Melee_Blood_Frenzy_Stalker"])),
        Family("pack_mentality", "Pack Mentality", ["beastmastery"], [],
            Synthetic("Inherent.Inherent.Pack_Mentality", "Pack Mentality", "pack_mentality", payloads: ["Temporary_Powers.Temporary_Powers.Pack_Mentality"], presentation: PlannerStatePresentation.StackSelector, icon: "beastmastery_petwillofthewild.png",
                runtimeBehavior: "variable-control", grid: "powerset", variableName: "Stacks", variableMax: 10,
                variableSemantic: "count", conditionAliases: ["Temporary_Powers.Temporary_Powers.Pack_Mentality"],
                variableSyncTargets: ["Temporary_Powers.Temporary_Powers.Pack_Mentality"])),
        Family("street_cred", "Street Cred", ["mastermindsummonthugs"], ["Gang_War"],
            Omni("Temporary_Powers.Temporary_Powers.Street_Cred", "Street Cred", PlannerStatePresentation.StackSelector,
                PlannerStateVisibilityPredicate.AnyRequiredPower, "street_cred", runtimeBehavior: "variable-control",
                grid: "powerset", variableName: "Stacks", variableMax: 10, variableSemantic: "count")),
        Family("seismic_pressure", "Seismic Pressure", ["seismicblast"], [],
            Omni("Redirects.Seismic_Blast.Seismic_Stress", "Seismic Pressure", PlannerStatePresentation.StackSelector,
                PlannerStateVisibilityPredicate.AnyRequiredPowerset, "seismic_pressure", runtimeBehavior: "variable-control",
                grid: "powerset", variableName: "Stacks", variableMax: 10, variableSemantic: "count")),
        Family("storm_brewing", "Storm Brewing", ["stormblast"], [],
            Omni("Temporary_Powers.Temporary_Powers.StormBlast_StormBrewing", "Storm Brewing", PlannerStatePresentation.StackSelector,
                PlannerStateVisibilityPredicate.AnyRequiredPowerset, "storm_brewing", runtimeBehavior: "variable-control",
                grid: "powerset", variableName: "Stacks", variableMax: 5, variableSemantic: "count")),
        Family("storm_high_winds", "High Winds", ["blasterrangedstormblast", "corruptorrangedstormblast", "defenderrangedstormblast"], ["Storm_Cell"],
            Omni("Redirects.Storm_Blast.StormCell_WindSpeed", "High Winds", PlannerStatePresentation.Toggle,
                PlannerStateVisibilityPredicate.AnyRequiredPower, "storm_high_winds", runtimeBehavior: "mode-toggle",
                grid: "powerset")),
        Family("storm_high_winds_sentinel", "High Winds", ["sentinelrangedstormblast"], ["Storm_Cell"],
            Omni("Redirects.Storm_Blast.StormCell_WindSpeed_Sentinel", "High Winds", PlannerStatePresentation.Toggle,
                PlannerStateVisibilityPredicate.AnyRequiredPower, "storm_high_winds", runtimeBehavior: "mode-toggle",
                grid: "powerset")),
        Family("arcane_power", "Arcane Power", ["sorcery"], ["Arcane_Bolt"],
            Omni("Pool.Sorcery.Arcane_Proc", "Arcane Power", PlannerStatePresentation.Toggle,
                PlannerStateVisibilityPredicate.AnyRequiredPower, "arcane_power", runtimeBehavior: "mode-toggle",
                grid: "powerset")),
        Family("seismic_shockwaves_blaster", "Seismic Shockwaves", ["blasterrangedseismicblast"], [],
            Omni("Blaster_Ranged.Seismic_Blast.Shockwaves", "Seismic Shockwaves", PlannerStatePresentation.Toggle,
                PlannerStateVisibilityPredicate.AnyRequiredPowerset, "seismic_shockwaves", runtimeBehavior: "mode-toggle",
                grid: "powerset", payloads: ["Redirects.Seismic_Blast.Shockwaves_Buff"])),
        Family("seismic_shockwaves_corruptor", "Seismic Shockwaves", ["corruptorrangedseismicblast"], [],
            Omni("Corruptor_Ranged.Seismic_Blast.Shockwaves", "Seismic Shockwaves", PlannerStatePresentation.Toggle,
                PlannerStateVisibilityPredicate.AnyRequiredPowerset, "seismic_shockwaves", runtimeBehavior: "mode-toggle",
                grid: "powerset", payloads: ["Redirects.Seismic_Blast.Shockwaves_Buff"])),
        Family("seismic_shockwaves_defender", "Seismic Shockwaves", ["defenderrangedseismicblast"], [],
            Omni("Defender_Ranged.Seismic_Blast.Shockwaves", "Seismic Shockwaves", PlannerStatePresentation.Toggle,
                PlannerStateVisibilityPredicate.AnyRequiredPowerset, "seismic_shockwaves", runtimeBehavior: "mode-toggle",
                grid: "powerset", payloads: ["Redirects.Seismic_Blast.Shockwaves_Buff"])),
        Family("seismic_shockwaves_sentinel", "Seismic Shockwaves", ["sentinelrangedseismicblast"], [],
            Omni("Sentinel_Ranged.Seismic_Blast.Shockwaves", "Seismic Shockwaves", PlannerStatePresentation.Toggle,
                PlannerStateVisibilityPredicate.AnyRequiredPowerset, "seismic_shockwaves", runtimeBehavior: "mode-toggle",
                grid: "powerset", payloads: ["Redirects.Seismic_Blast.Shockwaves_Buff"])),
        Family("insight", "Insight", ["psionicmelee"], [],
            Synthetic("Inherent.Inherent.Insight", "Insight", "insight", payloads: ["Temporary_Powers.Temporary_Powers.Psionic_Melee_Insight"], icon: "psionicmelee_insight.png",
                runtimeBehavior: "mode-toggle", grid: "powerset")),
        Family("energy_focus", "Energy Focus", ["energymelee", "energyassault"], [],
            Synthetic("Inherent.Inherent.Energy_Focus", "Energy Focus", "energy_focus",
                presentation: PlannerStatePresentation.Toggle, icon: "powerpunch_totalfocus.png",
                runtimeBehavior: "mode-toggle", grid: "powerset",
                conditionAliases: ["Redirects.Energy_Melee.Energy_Store", "Redirects.Energy_Melee.Energy_Store_Assault"])),
        Family("fast_mode", "Momentum", ["titanweapons"], [],
            Synthetic("Inherent.Inherent.Fast_Mode", "Momentum", "fast_mode", icon: "titanweapons_buildup.png",
                runtimeBehavior: "mode-toggle", grid: "powerset"))
    ];

    private static FamilySpec Family(string name, string displayName, string[] setTokens, string[] requiredPowers, params ControlSpec[] controls) =>
        new(name, displayName, setTokens, requiredPowers, controls);

    private static ControlSpec Omni(
        string fullName,
        string displayName,
        PlannerStatePresentation presentation,
        PlannerStateVisibilityPredicate visibility,
        string mode,
        string runtimeBehavior = "",
        string grid = "",
        string variableName = "",
        int variableMin = 0,
        int variableMax = 0,
        int variableStart = 0,
        bool variableEnabled = true,
        string variableSemantic = "count",
        string[]? conditionAliases = null,
        string[]? variableSyncTargets = null,
        int activeValue = 0,
        string activeMode = "",
        string countSource = "",
        bool applyVariableScaling = false,
        string[]? payloads = null) => new(fullName, displayName, PlannerStateSourceKind.OmniPower, presentation, visibility, mode, string.Empty, payloads ?? [], string.Empty,
            runtimeBehavior, grid, variableName, variableMin, variableMax, variableStart, variableEnabled, variableSemantic,
            conditionAliases ?? [], variableSyncTargets ?? [], activeValue, activeMode, countSource, applyVariableScaling);

    private static ControlSpec Synthetic(
        string fullName,
        string displayName,
        string mode,
        string mutex = "",
        string[]? payloads = null,
        PlannerStatePresentation presentation = PlannerStatePresentation.ExclusiveToggle,
        string icon = "inherent_power.png",
        string runtimeBehavior = "",
        string grid = "",
        string variableName = "",
        int variableMin = 0,
        int variableMax = 0,
        int variableStart = 0,
        bool variableEnabled = true,
        string variableSemantic = "count",
        string[]? conditionAliases = null,
        string[]? variableSyncTargets = null,
        int activeValue = 0,
        string activeMode = "",
        string countSource = "",
        bool applyVariableScaling = false) =>
        new(fullName, displayName, PlannerStateSourceKind.PlannerOnly, presentation,
            PlannerStateVisibilityPredicate.AnyRequiredPowerset, mode, mutex, payloads ?? [], icon,
            runtimeBehavior, grid, variableName, variableMin, variableMax, variableStart, variableEnabled, variableSemantic,
            conditionAliases ?? [], variableSyncTargets ?? [], activeValue, activeMode, countSource, applyVariableScaling);

    private static string[] PerfectionPayloads(int level) =>
    [
        $"Temporary_Powers.Temporary_Powers.Perfection_of_Body_Level_{level}",
        $"Temporary_Powers.Temporary_Powers.Perfection_of_Mind_Level_{level}",
        $"Temporary_Powers.Temporary_Powers.Perfection_of_Soul_Level_{level}"
    ];

    private sealed record FamilySpec(
        string Name,
        string DisplayName,
        IReadOnlyList<string> OwningSetTokens,
        IReadOnlyList<string> RequiredPowerNames,
        IReadOnlyList<ControlSpec> Controls);

    private sealed record ControlSpec(
        string FullName,
        string DisplayName,
        PlannerStateSourceKind SourceKind,
        PlannerStatePresentation Presentation,
        PlannerStateVisibilityPredicate Visibility,
        string Mode,
        string MutexGroup,
        IReadOnlyList<string> PayloadFullNames,
        string Icon,
        string RuntimeBehavior,
        string Grid,
        string VariableName,
        int VariableMin,
        int VariableMax,
        int VariableStart,
        bool VariableEnabled,
        string VariableSemantic,
        IReadOnlyList<string> ConditionAliases,
        IReadOnlyList<string> VariableSyncTargets,
        int ActiveValue,
        string ActiveMode,
        string CountSource,
        bool ApplyVariableScaling);
}
