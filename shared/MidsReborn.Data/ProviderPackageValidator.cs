namespace MidsReborn.Data;

public static class ProviderPackageValidator
{
    private static readonly HashSet<string> NearbyPlayerAllyPowerKeys = new(DataKeyComparer.Instance)
    {
        "power:Brute_Defense.Shield_Defense.Phalanx_Fighting",
        "power:Scrapper_Defense.Shield_Defense.Phalanx_Fighting",
        "power:Tanker_Defense.Shield_Defense.Phalanx_Fighting"
    };

    public static PackageValidationResult Validate(ProviderPackage package) =>
        Validate(package, PackageValidationOptions.Development);

    public static PackageValidationResult Validate(ProviderPackage package, PackageValidationOptions options)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(options);
        var result = new PackageValidationResult();

        ValidateManifest(package.Manifest, options, result);
        ValidateAssets(package.Assets, result);

        var index = new Dictionary<string, PackageRecord>(DataKeyComparer.Instance);
        foreach (var record in package.Records)
        {
            if (!DataKey.TryParse(record.Key, out var parsedKey))
            {
                AddError(result, "MRBDB003", $"Record key '{record.Key}' is invalid.", record.Key, record.SourcePath);
                continue;
            }

            if (record.Kind == RecordKind.Unknown || !Enum.IsDefined(record.Kind) ||
                !Enum.IsDefined(record.Visibility))
            {
                AddError(result, "MRBDB073", $"Record '{record.Key}' has an invalid kind or visibility.", record.Key, record.SourcePath);
            }
            if ((record.Playable || record.Visibility == RecordVisibility.Selectable) && !record.Reachable)
            {
                AddError(result, "MRBDB074", $"Playable/selectable record '{record.Key}' is not reachable.", record.Key, record.SourcePath);
            }
            if (options.Profile == PackageValidationProfile.Release &&
                (string.IsNullOrWhiteSpace(record.SourcePath) || !IsSha256(record.SourceHash)))
            {
                AddError(result, "MRBDB075", $"Release record '{record.Key}' has incomplete source provenance.", record.Key, record.SourcePath);
            }

            if (!KeyKindMatches(record.Kind, parsedKey.Kind))
            {
                AddError(result, "MRBDB035", $"Record key '{record.Key}' does not match record kind '{record.Kind}'.", record.Key, record.SourcePath);
            }

            if (!index.TryAdd(record.Key, record))
            {
                AddError(result, "MRBDB004", $"Duplicate stable key '{record.Key}'.", record.Key, record.SourcePath);
            }

            var duplicateProperty = record.Properties
                .GroupBy(p => p.Name, StringComparer.Ordinal)
                .FirstOrDefault(g => string.IsNullOrWhiteSpace(g.Key) || g.Count() > 1);
            if (duplicateProperty is not null)
            {
                AddError(result, "MRBDB005", $"Record '{record.Key}' contains an empty or duplicate property '{duplicateProperty.Key}'.", record.Key, record.SourcePath);
            }

            var duplicateReference = record.References
                .GroupBy(reference => $"{reference.Relation}|{reference.TargetKey}", StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1);
            if (duplicateReference is not null)
            {
                AddError(result, "MRBDB036", $"Record '{record.Key}' contains duplicate relationship '{duplicateReference.Key}'.", record.Key, record.SourcePath);
            }

            foreach (var property in record.Properties)
            {
                ValidateDataValue(property.Value, $"{record.Key}.{property.Name}", result, record.Key, record.SourcePath);
            }

            ValidateConditions(record.Requirements, record, "requirement", options, result);
            ValidateConditions(record.Conditions, record, "condition", options, result);
            ValidatePowerRedirectFallbacks(record, result);
        }

        foreach (var record in package.Records)
        {
            foreach (var reference in record.References)
            {
                if (string.IsNullOrWhiteSpace(reference.Relation) || !DataKey.TryParse(reference.TargetKey, out _))
                {
                    AddError(result, "MRBDB006", $"Record '{record.Key}' contains an invalid relationship to '{reference.TargetKey}'.", record.Key, record.SourcePath);
                    continue;
                }

                if (!RelationPolicyRegistry.TryGet(reference.Relation, record.Kind, out var policy))
                {
                    AddError(result, "MRBDB077", $"Relationship '{reference.Relation}' is not allowed from {record.Kind} record '{record.Key}'.", record.Key, record.SourcePath);
                    continue;
                }

                if (policy.Required && !reference.Required)
                {
                    AddError(result, "MRBDB078", $"Relationship '{reference.Relation}' from '{record.Key}' is required by the package contract.", record.Key, record.SourcePath);
                }

                if (!index.TryGetValue(reference.TargetKey, out var target))
                {
                    AddError(result, "MRBDB007", $"Record '{record.Key}' refers to missing record '{reference.TargetKey}'.", record.Key, record.SourcePath);
                    continue;
                }

                if (target.Kind != policy.TargetKind)
                {
                    AddError(result, "MRBDB037", $"Relationship '{reference.Relation}' from '{record.Key}' must target {policy.TargetKind}, but '{reference.TargetKey}' is {target.Kind}.", record.Key, record.SourcePath);
                }

                if (record.Reachable && policy.Traverse && !target.Reachable)
                {
                    AddError(result, "MRBDB164", $"Reachable record '{record.Key}' has a traversing '{reference.Relation}' relationship to non-reachable record '{reference.TargetKey}'.", record.Key, record.SourcePath);
                }
            }

            ValidatePlannerRecordProperties(record, index, result);
        }

        ValidateProjections(package, index, options, result);
        ValidateAliases(package, index, result);

        if (!package.Records.Any(record => record.Kind == RecordKind.Origin))
        {
            AddError(result, "MRBDB027", "The package has no provider origins derived from reviewed source data.");
        }

        ValidateProgression(package, index, result);
        ValidateStaticPlannerProfile(package, result);
        ValidateRelationalPowerOrder(index, result);
        ValidatePoolInventory(index, result);
        ValidatePlannerState(package, index, result);
        ValidatePlannerInputs(package, index, result);
        ValidatePlayableArchetypeAttributes(package, index, options, result);
        ValidateRuntimeParameters(package, options, result);
        ValidateEnhancementCatalog(package, index, result);
        ValidateLegacyCompatibility(package, index, options, result);
        ValidateLocalEdits(package, index, result);
        ValidateRuntimeSnapshot(package, options, result);
        ValidateStatistics(package, options, result);

        return result;
    }

    private static void ValidatePlannerRecordProperties(
        PackageRecord record,
        IReadOnlyDictionary<string, PackageRecord> index,
        PackageValidationResult result)
    {
        var recognized = record.Properties.Where(property => property.Name is
            "planner_click_buff" or
            "planner_auto_grant_policy" or
            "planner_auto_grant_requirements" or
            "planner_state_forced_by_power_keys" or
            "planner_inherent_owner_archetype_key" or
            "planner_inherent_presentation" or
            "planner_inherent_behavior" or
            "planner_team_adjustment_power_key" or
            "planner_primary_payload" or
            "planner_level_shift" or
            "planner_inputs" or
            "planner_input_bindings" or
            "planner_primary_outcome_family").ToArray();
        if (recognized.Length == 0)
            return;
        if (record.Kind != RecordKind.Power)
        {
            AddError(result, "MRBDB166", $"Planner runtime metadata is only valid on power records ('{record.Key}').", record.Key, record.SourcePath);
            return;
        }

        foreach (var property in recognized)
        {
            switch (property.Name)
            {
                case "planner_click_buff" when property.Value.Kind != DataValueKind.Boolean:
                    AddError(result, "MRBDB166", $"Power '{record.Key}' property '{property.Name}' must be boolean.", record.Key, record.SourcePath);
                    break;
                case "planner_auto_grant_policy":
                    if (property.Value.Kind != DataValueKind.String ||
                        property.Value.StringValue is not ("after_any_primary_choice" or "always" or
                            "after_required_powerset_choice" or "after_required_power"))
                        AddError(result, "MRBDB167", $"Power '{record.Key}' has an invalid planner auto-grant policy.", record.Key, record.SourcePath);
                    break;
                case "planner_auto_grant_requirements":
                    var policy = recognized.FirstOrDefault(item => item.Name == "planner_auto_grant_policy")?.Value.StringValue;
                    var kind = policy == "after_required_power" ? "power" : "powerset";
                    var sourceRequires = record.Properties.FirstOrDefault(item => item.Name == "requires")?.Value.StringValue ?? string.Empty;
                    var sourceKeys = sourceRequires.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(identity => $"{kind}:{identity}").ToArray();
                    if (policy is not ("after_required_powerset_choice" or "after_required_power") ||
                        record.Properties.FirstOrDefault(item => item.Name == "auto_issue")?.Value.BooleanValue != true ||
                        property.Value.Kind != DataValueKind.List || property.Value.Items.Count == 0 ||
                        policy == "after_required_power" && property.Value.Items.Count != 1 ||
                        property.Value.Items.Any(item => item.Kind != DataValueKind.String) ||
                        !sourceKeys.ToHashSet(DataKeyComparer.Instance).SetEquals(
                            property.Value.Items.Select(item => item.StringValue)))
                        AddError(result, "MRBDB167", $"Power '{record.Key}' has auto-grant prerequisites inconsistent with its source requires expression.", record.Key, record.SourcePath);
                    else
                        ValidateKeyList(property.Value, kind, property.Name);
                    break;
                case "planner_state_forced_by_power_keys":
                    ValidateKeyList(property.Value, "power", property.Name);
                    break;
                case "planner_inherent_owner_archetype_key":
                    ValidateKey(property.Value, "archetype", property.Name);
                    break;
                case "planner_team_adjustment_power_key":
                    ValidateKey(property.Value, "power", property.Name);
                    break;
                case "planner_inherent_presentation" or "planner_inherent_behavior":
                    if (property.Value.Kind != DataValueKind.String ||
                        !property.Value.StringValue.Equals("computed-team-context", StringComparison.Ordinal))
                        AddError(result, "MRBDB167", $"Power '{record.Key}' has an unsupported value for '{property.Name}'.", record.Key, record.SourcePath);
                    break;
                case "planner_primary_outcome_family":
                    if (property.Value.Kind != DataValueKind.String ||
                        property.Value.StringValue is not ("Damage" or "Heal" or "Absorb" or "Endurance" or "Defense"))
                        AddError(result, "MRBDB169", $"Power '{record.Key}' has an unsupported primary outcome family.", record.Key, record.SourcePath);
                    break;
            }
        }

        var primaryPayload = recognized.FirstOrDefault(property => property.Name == "planner_primary_payload")?.Value;
        if (primaryPayload != null)
        {
            var payloadKey = Field(primaryPayload, "payload_power_key")?.StringValue ?? string.Empty;
            var sourceSelector = Field(primaryPayload, "source_selector")?.StringValue ?? string.Empty;
            var validPayload = primaryPayload.Kind == DataValueKind.Object &&
                               Field(primaryPayload, "kind")?.StringValue == "execute-power" &&
                               index.TryGetValue(payloadKey, out var payloadRecord) &&
                               payloadRecord.Kind == RecordKind.Power &&
                               ResolveSelector(record, sourceSelector) is { } sourceTemplate &&
                               TemplateHasAttribute(sourceTemplate, "Execute_Power") &&
                               TemplateNamesPower(sourceTemplate, payloadKey) &&
                               record.References.Any(reference =>
                                   reference.Relation.Equals("executed-power", StringComparison.OrdinalIgnoreCase) &&
                                   DataKeyComparer.Instance.Equals(reference.TargetKey, payloadKey));
            if (!validPayload)
                AddError(result, "MRBDB169", $"Power '{record.Key}' has an invalid executed primary-payload binding.", record.Key, record.SourcePath);
        }

        var levelShift = recognized.FirstOrDefault(property => property.Name == "planner_level_shift")?.Value;
        if (levelShift != null)
        {
            var branch = Field(levelShift, "branch")?.StringValue ?? string.Empty;
            var amount = Field(levelShift, "amount");
            var eligibility = Field(levelShift, "eligibility")?.StringValue ?? string.Empty;
            var sourceSelector = Field(levelShift, "source_selector")?.StringValue ?? string.Empty;
            var payloadKey = Field(levelShift, "payload_power_key")?.StringValue ?? string.Empty;
            var sourceTemplate = ResolveSelector(record, sourceSelector);
            var identity = DataKey.Parse(record.Key).Identity;
            var valid = levelShift.Kind == DataValueKind.Object &&
                        branch is "Alpha" or "Lore" or "Destiny" &&
                        identity.StartsWith($"Incarnate.{branch}.", StringComparison.OrdinalIgnoreCase) &&
                        amount?.Kind == DataValueKind.Integer && amount.IntegerValue is > 0 and <= int.MaxValue &&
                        sourceTemplate != null;
            if (valid && branch == "Alpha")
            {
                valid = eligibility == "alpha-or-incarnate" && string.IsNullOrWhiteSpace(payloadKey) &&
                        TemplateHasAttribute(sourceTemplate!, "Level_Shift") &&
                        TemplateMagnitude(sourceTemplate!) == amount!.IntegerValue;
            }
            else if (valid)
            {
                valid = eligibility == "incarnate" &&
                        index.TryGetValue(payloadKey, out var payload) && payload.Kind == RecordKind.Power &&
                        TemplateHasAttribute(sourceTemplate!, "Grant_Power") &&
                        TemplateNamesPower(sourceTemplate!, payloadKey) &&
                        record.References.Any(reference =>
                            reference.Relation.Equals("granted-power", StringComparison.OrdinalIgnoreCase) &&
                            DataKeyComparer.Instance.Equals(reference.TargetKey, payloadKey)) &&
                        Property(payload, "effects") is { } payloadEffects &&
                        EnumerateTemplates(payloadEffects).Count(template =>
                            TemplateHasAttribute(template, "Level_Shift") &&
                            TemplateMagnitude(template) == amount!.IntegerValue) == 1;
            }
            if (!valid)
                AddError(result, "MRBDB170", $"Power '{record.Key}' has invalid Incarnate level-shift metadata.", record.Key, record.SourcePath);
        }

        var inputs = recognized.FirstOrDefault(property => property.Name == "planner_inputs")?.Value;
        var bindings = recognized.FirstOrDefault(property => property.Name == "planner_input_bindings")?.Value;
        if (inputs != null || bindings != null)
        {
            var noLocalInput = inputs == null && bindings?.Kind == DataValueKind.List &&
                              bindings.Items.Count > 0 && bindings.Items.All(binding =>
                                  Field(binding, "kind")?.StringValue is
                                      "combat-context-team-count" or "shared-stack-recharge");
            if (!noLocalInput && (inputs?.Kind != DataValueKind.List || bindings?.Kind != DataValueKind.List ||
                                 inputs.Items.Count == 0 || bindings.Items.Count == 0))
            {
                AddError(result, "MRBDB169", $"Power '{record.Key}' must pair planner inputs with exact bindings.", record.Key, record.SourcePath);
            }
            else
            {
                var keys = new HashSet<string>(StringComparer.Ordinal);
                var sharedLimits = new List<(string Group, long Maximum, long Minimum, long Default, long InputMaximum)>();
                foreach (var input in inputs?.Items ?? [])
                {
                    var key = Field(input, "key");
                    var owner = Field(input, "owner");
                    var label = Field(input, "label");
                    var kind = Field(input, "kind");
                    var minimum = Field(input, "minimum");
                    var maximum = Field(input, "maximum");
                    var fallback = Field(input, "default");
                    var increment = Field(input, "increment");
                    var sharedGroup = Field(input, "shared_limit_group");
                    var sharedMaximum = Field(input, "shared_limit_maximum");
                    if (input.Kind != DataValueKind.Object || key?.Kind != DataValueKind.String ||
                        string.IsNullOrWhiteSpace(key.StringValue) || !keys.Add(key.StringValue) ||
                        owner?.Kind != DataValueKind.String || owner.StringValue != record.Key ||
                        label?.Kind != DataValueKind.String || string.IsNullOrWhiteSpace(label.StringValue) ||
                        kind?.StringValue is not ("targets-affected" or "target-distance" or "existing-stacks" or "recast-overlap" or "application-count" or "elapsed-seconds") ||
                        minimum?.Kind != DataValueKind.Integer || maximum?.Kind != DataValueKind.Integer ||
                        fallback?.Kind != DataValueKind.Integer || increment?.Kind != DataValueKind.Integer ||
                        minimum.IntegerValue < 0 || maximum.IntegerValue > int.MaxValue ||
                        maximum.IntegerValue < minimum.IntegerValue ||
                        fallback.IntegerValue < minimum.IntegerValue || fallback.IntegerValue > maximum.IntegerValue ||
                        increment.IntegerValue <= 0 || increment.IntegerValue > int.MaxValue)
                        AddError(result, "MRBDB169", $"Power '{record.Key}' has an invalid planner input descriptor.", record.Key, record.SourcePath);
                    if (kind?.StringValue == "recast-overlap" &&
                        (minimum?.IntegerValue != 1 || fallback?.IntegerValue != 1 ||
                         maximum?.IntegerValue is < 2 or > 5 ||
                         Field(input, "duration_seconds") is not { Kind: DataValueKind.Integer, IntegerValue: > 0 and <= int.MaxValue }))
                        AddError(result, "MRBDB169", $"Power '{record.Key}' has an invalid recast-overlap descriptor.", record.Key, record.SourcePath);
                    if (kind?.StringValue == "application-count" &&
                        (minimum?.IntegerValue != 1 || fallback?.IntegerValue != 1 ||
                         maximum?.IntegerValue is < 2 or > 5))
                        AddError(result, "MRBDB169", $"Power '{record.Key}' has an invalid application-count descriptor.", record.Key, record.SourcePath);
                    if (kind?.StringValue == "elapsed-seconds" &&
                        (minimum?.IntegerValue != 0 || maximum?.IntegerValue is < 1 or > 3600))
                        AddError(result, "MRBDB169", $"Power '{record.Key}' has an invalid elapsed-time descriptor.", record.Key, record.SourcePath);
                    if (sharedGroup != null || sharedMaximum != null)
                    {
                        if (sharedGroup?.Kind != DataValueKind.String ||
                            string.IsNullOrWhiteSpace(sharedGroup.StringValue) ||
                            sharedMaximum?.Kind != DataValueKind.Integer ||
                            sharedMaximum.IntegerValue < 1 || sharedMaximum.IntegerValue > int.MaxValue ||
                            minimum?.Kind != DataValueKind.Integer || fallback?.Kind != DataValueKind.Integer ||
                            maximum?.Kind != DataValueKind.Integer)
                            AddError(result, "MRBDB169", $"Power '{record.Key}' has an invalid shared planner limit.", record.Key, record.SourcePath);
                        else
                            sharedLimits.Add((sharedGroup.StringValue, sharedMaximum.IntegerValue,
                                minimum.IntegerValue, fallback.IntegerValue, maximum.IntegerValue));
                    }
                }

                foreach (var group in sharedLimits.GroupBy(item => item.Group, StringComparer.Ordinal))
                {
                    var maximum = group.First().Maximum;
                    if (group.Count() < 2 || group.Any(item => item.Maximum != maximum ||
                            item.InputMaximum > maximum) ||
                        group.Sum(item => item.Minimum) > maximum ||
                        group.Sum(item => item.Default) > maximum)
                        AddError(result, "MRBDB169", $"Power '{record.Key}' has an inconsistent shared planner limit.", record.Key, record.SourcePath);
                }

                var boundKeys = new HashSet<string>(StringComparer.Ordinal);
                var uniqueBindings = new HashSet<string>(StringComparer.Ordinal);
                foreach (var binding in bindings.Items)
                {
                    var inputKey = Field(binding, "input_key")?.StringValue;
                    var source = Field(binding, "source_selector")?.StringValue;
                    var kind = Field(binding, "kind")?.StringValue ?? string.Empty;
                    var powerKey = Field(binding, "power_key")?.StringValue ?? string.Empty;
                    var priorInputKey = Field(binding, "prior_input_key")?.StringValue;
                    var bindingIdentity = $"{inputKey}\0{kind}\0{powerKey}\0{source}";
                    DataValue? template = null;
                    var bindingWithoutInput = kind is "combat-context-team-count" or "shared-stack-recharge";
                    var valid = binding.Kind == DataValueKind.Object &&
                                (bindingWithoutInput
                                    ? string.IsNullOrWhiteSpace(inputKey)
                                    : keys.Contains(inputKey ?? "")) &&
                                (string.IsNullOrWhiteSpace(priorInputKey) || keys.Contains(priorInputKey)) &&
                                index.TryGetValue(powerKey, out var bindingPower) &&
                                bindingPower.Kind == RecordKind.Power &&
                                !string.IsNullOrWhiteSpace(source) &&
                                (template = ResolveSelector(bindingPower, source)) != null &&
                                uniqueBindings.Add(bindingIdentity);
                    if (valid)
                    {
                        valid = kind switch
                        {
                            "adjust-recharge-timer" => ValidateRechargeBinding(binding, template!),
                            "set-recharge-on-hit" => ValidateSetRechargeOnHitBinding(binding, template!),
                            "assumed-self-grant" => ValidateAssumedSelfGrant(binding, template!),
                            "shared-stack-recharge" => ValidateSharedStackRecharge(binding, template!),
                            "expression-variable" => ValidateExpressionBinding(binding, template!),
                            "aggregate-recipient-count" => IsTargetDamageTemplate(template!),
                            "derived-grant-count" => ValidateGrantBinding(binding, template!),
                            "repeat-source-count" => ValidateCountBinding(binding, template!, repeatable: true),
                            "source-group-total-count" => ValidateCountBinding(binding, template!, repeatable: true) &&
                                                          ValidateGroupTotalBinding(binding, inputs),
                            "source-presence-count" => ValidateCountBinding(binding, template!, repeatable: false),
                            "combat-context-team-count" => ValidateCountBinding(binding, template!, repeatable: true),
                            "additional-endurance-cost" => ValidateCountBinding(
                                binding, template!, repeatable: true, requiredAttribute: "Endurance"),
                            "source-active-until" => ValidateTimedBinding(binding, template!),
                            _ => false
                        };
                        if (valid && kind == "source-active-until")
                            valid = inputs?.Items.FirstOrDefault(input =>
                                        Field(input, "key")?.StringValue == inputKey) is { } elapsedInput &&
                                    Field(elapsedInput, "kind")?.StringValue == "elapsed-seconds" &&
                                    DataKeyComparer.Instance.Equals(powerKey, record.Key) &&
                                    Field(elapsedInput, "maximum")?.IntegerValue >= Field(binding, "minimum")?.IntegerValue;
                        if (valid && kind == "set-recharge-on-hit")
                            valid = record.Key.EndsWith(".Psionic_Armor.Memento_Mori", StringComparison.Ordinal) &&
                                    (powerKey == "power:Redirects.Psionic_Armor.Memento_Mori" ||
                                     powerKey == "power:Redirects.Psionic_Armor.Memento_Mori_Dead") &&
                                    source == "effects[0].templates[0]" && inputKey == "foes-hit" &&
                                    inputs?.Items.Any(input => Field(input, "key")?.StringValue == inputKey &&
                                        Field(input, "kind")?.StringValue == "targets-affected" &&
                                        Field(input, "minimum")?.IntegerValue == 0 &&
                                        Field(input, "maximum")?.IntegerValue == 10) == true;
                        if (valid && kind == "assumed-self-grant")
                            valid = record.Key.EndsWith(".Marine_Affinity.Shifting_Tides", StringComparison.Ordinal) &&
                                    DataKeyComparer.Instance.Equals(powerKey, record.Key) &&
                                    inputKey == "rising-tide-stacks" &&
                                    inputs?.Items.Any(input => Field(input, "key")?.StringValue == inputKey &&
                                        Field(input, "kind")?.StringValue == "existing-stacks" &&
                                        Field(input, "minimum")?.IntegerValue == 0 &&
                                        Field(input, "maximum")?.IntegerValue == 10) == true;
                        if (valid && kind == "shared-stack-recharge")
                            valid = record.Key.EndsWith(".Marine_Affinity.Brine", StringComparison.Ordinal) &&
                                    powerKey == "power:Redirects.Marine_Affinity.Rising_Tide" &&
                                    source == "activation_effects[0].templates[0]";
                        if (valid && kind == "repeat-source-count" &&
                            inputs?.Items.FirstOrDefault(input => Field(input, "key")?.StringValue == inputKey) is { } recastInput &&
                            Field(recastInput, "kind")?.StringValue == "recast-overlap")
                        {
                            var seconds = Field(recastInput, "duration_seconds")?.IntegerValue;
                            var duration = Field(template!, "duration")?.StringValue ?? string.Empty;
                            valid = Field(template!, "stack")?.StringValue == "Stack" &&
                                    seconds is > 0 && duration == $"{seconds} seconds";
                        }
                    }
                    if (!valid)
                        AddError(result, "MRBDB169", $"Power '{record.Key}' has an invalid planner input source binding.", record.Key, record.SourcePath);
                    else
                    {
                        if (!bindingWithoutInput) boundKeys.Add(inputKey!);
                        if (!string.IsNullOrWhiteSpace(priorInputKey)) boundKeys.Add(priorInputKey);
                    }
                }

                if (keys.Any(key => !boundKeys.Contains(key)))
                    AddError(result, "MRBDB169", $"Power '{record.Key}' has a planner input without an exact source binding.", record.Key, record.SourcePath);
            }
        }

        static DataValue? Field(DataValue? value, string name) => value?.Kind == DataValueKind.Object
            ? value.Properties.FirstOrDefault(property => property.Name == name)?.Value
            : null;

        DataValue? ResolveSelector(PackageRecord sourceRecord, string selector)
        {
            DataValue? current = DataValue.FromObject(sourceRecord.Properties);
            foreach (var segment in selector.Split('.'))
            {
                var bracket = segment.IndexOf('[');
                var name = bracket < 0 ? segment : segment[..bracket];
                current = Field(current, name);
                if (current == null) return null;
                if (bracket >= 0)
                {
                    if (!segment.EndsWith(']') || current.Kind != DataValueKind.List ||
                        !int.TryParse(segment[(bracket + 1)..^1], out var indexInList) ||
                        indexInList < 0 || indexInList >= current.Items.Count) return null;
                    current = current.Items[indexInList];
                }
            }
            return current;
        }

        static bool TemplateHasAttribute(DataValue template, string attribute) =>
            Field(template, "attribs")?.Items.Any(item =>
                item.Kind == DataValueKind.String &&
                item.StringValue.Equals(attribute, StringComparison.OrdinalIgnoreCase)) == true;

        static long TemplateMagnitude(DataValue template) => Field(template, "magnitude") switch
        {
            { Kind: DataValueKind.Integer } value => value.IntegerValue,
            { Kind: DataValueKind.Number } value when value.NumberValue >= long.MinValue &&
                                                       value.NumberValue <= long.MaxValue &&
                                                       value.NumberValue == Math.Truncate(value.NumberValue) => (long)value.NumberValue,
            _ => long.MinValue
        };

        static IEnumerable<DataValue> EnumerateTemplates(DataValue value)
        {
            if (value.Kind == DataValueKind.Object)
            {
                var templates = Field(value, "templates");
                if (templates?.Kind == DataValueKind.List)
                    foreach (var template in templates.Items.Where(item => item.Kind == DataValueKind.Object))
                        yield return template;
                foreach (var property in value.Properties)
                    foreach (var nested in EnumerateTemplates(property.Value))
                        yield return nested;
            }
            else if (value.Kind == DataValueKind.List)
            {
                foreach (var item in value.Items)
                    foreach (var nested in EnumerateTemplates(item))
                        yield return nested;
            }
        }

        static bool TemplateNamesPower(DataValue template, string powerKey)
        {
            if (!DataKey.TryParse(powerKey, out var parsed)) return false;
            return Field(Field(template, "params"), "power_names")?.Items.Any(item =>
                item.Kind == DataValueKind.String &&
                item.StringValue.Equals(parsed.Identity, StringComparison.OrdinalIgnoreCase)) == true;
        }

        static bool IsTargetDamageTemplate(DataValue template)
        {
            var target = Field(template, "target")?.StringValue ?? string.Empty;
            return !target.Contains("self", StringComparison.OrdinalIgnoreCase) &&
                   (Field(template, "aspect")?.StringValue ?? string.Empty)
                       .Equals("Absolute", StringComparison.OrdinalIgnoreCase) &&
                   Field(template, "attribs")?.Items.Any(item =>
                       item.Kind == DataValueKind.String &&
                       new string(item.StringValue.Where(char.IsLetterOrDigit).ToArray())
                           .EndsWith("dmg", StringComparison.OrdinalIgnoreCase)) == true;
        }

        static bool ValidateRechargeBinding(DataValue binding, DataValue template)
        {
            var seconds = Field(binding, "seconds_per_foe");
            var value = seconds?.Kind == DataValueKind.Number ? seconds.NumberValue : seconds?.IntegerValue ?? double.NaN;
            return seconds?.Kind is DataValueKind.Number or DataValueKind.Integer &&
                   double.IsFinite(value) && value is > 0 and <= float.MaxValue &&
                   TemplateHasAttribute(template, "Recharge_Power") &&
                   Field(template, "flags")?.Items.Any(item =>
                       item.Kind == DataValueKind.String &&
                       item.StringValue.StartsWith("AdjustTimer", StringComparison.OrdinalIgnoreCase)) == true;
        }

        static bool ValidateSetRechargeOnHitBinding(DataValue binding, DataValue template) =>
            Field(binding, "copy_limit")?.IntegerValue == 1 &&
            Field(binding, "seconds_per_foe") is { } seconds &&
            (seconds.Kind == DataValueKind.Integer ? seconds.IntegerValue : seconds.NumberValue) == 290d &&
            TemplateHasAttribute(template, "Recharge_Power") &&
            Field(template, "scale") is { } scale &&
            (scale.Kind == DataValueKind.Integer ? scale.IntegerValue : scale.NumberValue) == 290d &&
            Field(template, "flags")?.Items.Any(item => item.Kind == DataValueKind.String &&
                item.StringValue.StartsWith("SetTimer", StringComparison.OrdinalIgnoreCase)) == true;

        bool ValidateAssumedSelfGrant(DataValue binding, DataValue template)
        {
            var grantedKey = Field(binding, "granted_power_key")?.StringValue ?? string.Empty;
            return grantedKey == "power:Temporary_Powers.Temporary_Powers.Rising_Tide" &&
                   index.TryGetValue(grantedKey, out var target) && target.Kind == RecordKind.Power &&
                   TemplateHasAttribute(template, "Grant_Power") &&
                   Field(template, "target")?.StringValue == "Self" &&
                   TemplateNamesPower(template, grantedKey);
        }

        static bool ValidateSharedStackRecharge(DataValue binding, DataValue template) =>
            Field(binding, "granted_power_key")?.StringValue ==
                "power:Temporary_Powers.Temporary_Powers.Rising_Tide" &&
            Field(binding, "copy_limit")?.IntegerValue == 3 &&
            Field(binding, "seconds_per_foe") is { } seconds &&
            (seconds.Kind == DataValueKind.Integer ? seconds.IntegerValue : seconds.NumberValue) == 15d &&
            TemplateHasAttribute(template, "Recharge_Power") &&
            Field(template, "target")?.StringValue == "Self" &&
            Field(template, "scale") is { } scale &&
            (scale.Kind == DataValueKind.Integer ? scale.IntegerValue : scale.NumberValue) == -15d &&
            Field(template, "flags")?.Items.Any(item => item.Kind == DataValueKind.String &&
                item.StringValue.StartsWith("AdjustTimer", StringComparison.OrdinalIgnoreCase)) == true;

        static bool ValidateTimedBinding(DataValue binding, DataValue template)
        {
            var expiration = Field(binding, "minimum");
            var duration = (Field(template, "duration")?.StringValue ?? string.Empty)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var target = Field(template, "target")?.StringValue;
            return expiration?.Kind == DataValueKind.Integer && expiration.IntegerValue is > 0 and <= 3600 &&
                   duration.Length == 2 && duration[1] == "seconds" &&
                   double.TryParse(duration[0], System.Globalization.NumberStyles.Float,
                       System.Globalization.CultureInfo.InvariantCulture, out var seconds) &&
                   seconds > 0 && double.IsFinite(seconds) && Math.Ceiling(seconds) == expiration.IntegerValue &&
                   (target is "Self" or "AnyAffected") &&
                   Field(template, "attribs")?.Items.Count > 0;
        }

        static bool ValidateExpressionBinding(DataValue binding, DataValue template)
        {
            var variable = Field(binding, "variable")?.StringValue ?? string.Empty;
            var expression = Field(template, "magnitude_expression")?.StringValue ?? string.Empty;
            return variable == "distance" && IsTargetDamageTemplate(template) &&
                   expression.Contains("distance", StringComparison.OrdinalIgnoreCase);
        }

        static bool ValidateCountBinding(
            DataValue binding,
            DataValue template,
            bool repeatable,
            string requiredAttribute = "")
        {
            var target = Field(template, "target")?.StringValue ?? string.Empty;
            var stack = NormalizeToken(Field(template, "stack")?.StringValue ?? string.Empty);
            var priorInput = Field(binding, "prior_input_key");
            var copyLimit = Field(binding, "copy_limit");
            var attributes = Field(template, "attribs")?.Items
                .Where(item => item.Kind == DataValueKind.String)
                .Select(item => item.StringValue)
                .ToArray() ?? [];
            var validStack = repeatable
                ? stack is "stack" or "0" or "continuous" or "10" or "refreshtocount" or "7" or "stackthenignore" or "5"
                : stack is "replace" or "maximize" or "suppress" or "ignore" or "nostack" or "";
            var validPrior = priorInput == null || priorInput.Kind == DataValueKind.String;
            var validLimit = copyLimit == null || copyLimit.Kind == DataValueKind.Integer &&
                copyLimit.IntegerValue is > 0 and <= 32;
            return (target.Contains("self", StringComparison.OrdinalIgnoreCase) ||
                    target.Equals("AnyAffected", StringComparison.OrdinalIgnoreCase)) &&
                   validStack && validPrior && validLimit && attributes.Length > 0 &&
                   (string.IsNullOrWhiteSpace(requiredAttribute) || attributes.Any(attribute =>
                       attribute.Equals(requiredAttribute, StringComparison.OrdinalIgnoreCase)));
        }

        static bool ValidateGroupTotalBinding(DataValue binding, DataValue? inputs)
        {
            if (inputs?.Kind != DataValueKind.List || Field(binding, "prior_input_key") != null)
                return false;
            var key = Field(binding, "input_key")?.StringValue;
            var input = inputs.Items.FirstOrDefault(item => Field(item, "key")?.StringValue == key);
            var group = Field(input, "shared_limit_group")?.StringValue;
            var maximum = Field(input, "shared_limit_maximum")?.IntegerValue;
            return !string.IsNullOrWhiteSpace(group) && maximum is > 0 and <= 32 &&
                   Field(binding, "copy_limit")?.IntegerValue == maximum &&
                   inputs.Items.Count(item => Field(item, "shared_limit_group")?.StringValue == group) >= 2;
        }

        static string NormalizeToken(string value) => new(value
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());

        bool ValidateGrantBinding(DataValue binding, DataValue template)
        {
            var count = Field(binding, "grant_count");
            var minimum = Field(binding, "minimum");
            var maximum = Field(binding, "maximum_exclusive");
            var grantedKey = Field(binding, "granted_power_key")?.StringValue ?? string.Empty;
            var templateCount = Field(Field(template, "params"), "count");
            return TemplateHasAttribute(template, "Grant_Power") &&
                   count?.Kind == DataValueKind.Integer && count.IntegerValue is > 0 and <= int.MaxValue &&
                   templateCount?.Kind == DataValueKind.Integer && templateCount.IntegerValue == count.IntegerValue &&
                   minimum?.Kind == DataValueKind.Integer && minimum.IntegerValue is >= 0 and <= int.MaxValue &&
                   (maximum == null || maximum.Kind == DataValueKind.Integer &&
                       maximum.IntegerValue > minimum.IntegerValue && maximum.IntegerValue <= int.MaxValue) &&
                   index.TryGetValue(grantedKey, out var grantedPower) && grantedPower.Kind == RecordKind.Power &&
                   TemplateNamesPower(template, grantedKey);
        }

        void ValidateKeyList(DataValue value, string expectedKind, string propertyName)
        {
            if (value.Kind != DataValueKind.List || value.Items.Any(item => item.Kind != DataValueKind.String))
            {
                AddError(result, "MRBDB166", $"Power '{record.Key}' property '{propertyName}' must be a string list.", record.Key, record.SourcePath);
                return;
            }
            foreach (var item in value.Items)
                ValidateKey(item, expectedKind, propertyName);
        }

        void ValidateKey(DataValue value, string expectedKind, string propertyName)
        {
            if (value.Kind != DataValueKind.String ||
                !DataKey.TryParse(value.StringValue, out var key) ||
                !key.Kind.Equals(expectedKind, StringComparison.Ordinal) ||
                !index.TryGetValue(key.Value, out var target) ||
                !KeyKindMatches(target.Kind, expectedKind))
            {
                AddError(result, "MRBDB168",
                    $"Power '{record.Key}' property '{propertyName}' must target a retained {expectedKind} record.",
                    record.Key,
                    record.SourcePath);
            }
        }
    }

    internal static void ValidatePlannerInputs(
        ProviderPackage package,
        IReadOnlyDictionary<string, PackageRecord> index,
        PackageValidationResult result)
    {
        var section = package.PlannerInputs;
        var authored = package.Records.Where(PlannerInputCatalogSection.HasAuthoredProperties).ToArray();
        var runtimeMetadataOnly = package.Runtime.HasContent &&
                                  ReferenceEquals(package.Records, package.Runtime.MetadataRecords);
        if (authored.Length > 0 && authored.Length != section.Powers.Count)
            AddError(result, "MRBDB226", "Typed planner inputs do not cover every authored power-local input.");

        var seenPowers = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var power in section.Powers)
        {
            if (!DataKey.TryParse(power.PowerKey, out var key) || key.Kind != "power" ||
                !seenPowers.Add(power.PowerKey))
            {
                AddError(result, "MRBDB226", $"Typed planner input power key '{power.PowerKey}' is invalid or duplicated.", power.PowerKey);
                continue;
            }
            if (!index.TryGetValue(power.PowerKey, out var source) || source.Kind != RecordKind.Power)
                AddError(result, "MRBDB226", $"Typed planner inputs refer to missing power '{power.PowerKey}'.", power.PowerKey);
            else if (power.Provenance is null ||
                     !string.Equals(source.SourcePath, power.Provenance.SourcePath, StringComparison.Ordinal) ||
                     !string.Equals(source.SourceHash, power.Provenance.SourceHash, StringComparison.OrdinalIgnoreCase))
                AddError(result, "MRBDB226", $"Power '{power.PowerKey}' has mismatched planner-input provenance.", power.PowerKey);
            if (power.Bindings.Count == 0 ||
                (power.Definitions.Count == 0 && power.Bindings.Any(binding =>
                    binding.Kind is not ("combat-context-team-count" or "shared-stack-recharge"))))
                AddError(result, "MRBDB226", $"Power '{power.PowerKey}' has unpaired typed planner inputs or bindings.", power.PowerKey);

            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var definition in power.Definitions)
            {
                if (string.IsNullOrWhiteSpace(definition.Key) || !keys.Add(definition.Key) ||
                    string.IsNullOrWhiteSpace(definition.Label) ||
                    definition.Kind is not ("targets-affected" or "target-distance" or "existing-stacks" or "recast-overlap" or "application-count" or "elapsed-seconds") ||
                    definition.Minimum < 0 || definition.Maximum < definition.Minimum ||
                    definition.DefaultValue < definition.Minimum || definition.DefaultValue > definition.Maximum ||
                    definition.Increment <= 0 || definition.SharedLimitMaximum < 0 || definition.DurationSeconds < 0 ||
                    (definition.Kind == "recast-overlap" &&
                     (definition.Minimum != 1 || definition.DefaultValue != 1 ||
                      definition.Maximum is < 2 or > 5 || definition.DurationSeconds <= 0)) ||
                    (definition.Kind == "application-count" &&
                     (definition.Minimum != 1 || definition.DefaultValue != 1 || definition.Maximum is < 2 or > 5)) ||
                    (definition.Kind == "elapsed-seconds" &&
                     (definition.Minimum != 0 || definition.Maximum is < 1 or > 3600)) ||
                    (definition.SharedLimitGroup.Length == 0) != (definition.SharedLimitMaximum == 0))
                    AddError(result, "MRBDB226", $"Power '{power.PowerKey}' has an invalid typed planner input '{definition.Key}'.", power.PowerKey);
            }
            foreach (var group in power.Definitions.Where(input => input.SharedLimitGroup.Length > 0)
                         .GroupBy(input => input.SharedLimitGroup, StringComparer.Ordinal))
            {
                var limit = group.First().SharedLimitMaximum;
                if (group.Count() < 2 || group.Any(input => input.SharedLimitMaximum != limit || input.Maximum > limit) ||
                    group.Sum(input => (long)input.Minimum) > limit || group.Sum(input => (long)input.DefaultValue) > limit)
                    AddError(result, "MRBDB226", $"Power '{power.PowerKey}' has an inconsistent typed shared input limit.", power.PowerKey);
            }

            var bound = new HashSet<string>(StringComparer.Ordinal);
            var unique = new HashSet<string>(StringComparer.Ordinal);
            foreach (var binding in power.Bindings)
            {
                var noLocalInput = binding.Kind is "combat-context-team-count" or "shared-stack-recharge";
                var identity = $"{binding.InputKey}\0{binding.Kind}\0{binding.PowerKey}\0{binding.SourceSelector}";
                if ((!noLocalInput && !keys.Contains(binding.InputKey)) ||
                    (noLocalInput && binding.InputKey.Length > 0) ||
                    (binding.PriorInputKey.Length > 0 && !keys.Contains(binding.PriorInputKey)) ||
                    !DataKey.TryParse(binding.PowerKey, out var targetKey) || targetKey.Kind != "power" ||
                    string.IsNullOrWhiteSpace(binding.SourceSelector) || !unique.Add(identity) ||
                    binding.Kind is not ("adjust-recharge-timer" or "set-recharge-on-hit" or
                        "assumed-self-grant" or "shared-stack-recharge" or "expression-variable" or
                        "aggregate-recipient-count" or "derived-grant-count" or "repeat-source-count" or
                        "source-group-total-count" or "source-presence-count" or "combat-context-team-count" or "additional-endurance-cost" or
                        "source-active-until") ||
                    binding.GrantCount < 0 || binding.Minimum < 0 || binding.CopyLimit < 0 ||
                    (binding.HasMaximumExclusive && binding.MaximumExclusive <= binding.Minimum) ||
                    (binding.Kind == "source-active-until" &&
                     (binding.Minimum <= 0 || !power.Definitions.Any(input =>
                         input.Key == binding.InputKey && input.Kind == "elapsed-seconds" &&
                         input.Maximum >= binding.Minimum) ||
                      !DataKeyComparer.Instance.Equals(binding.PowerKey, power.PowerKey))) ||
                    !double.IsFinite(binding.SecondsPerFoe) || Math.Abs(binding.SecondsPerFoe) > float.MaxValue ||
                    (binding.Kind == "adjust-recharge-timer" && binding.SecondsPerFoe <= 0))
                    AddError(result, "MRBDB226", $"Power '{power.PowerKey}' has an invalid typed source binding.", power.PowerKey);
                if (binding.Kind == "set-recharge-on-hit" &&
                    (package.Manifest.Provider != ProviderId.Homecoming ||
                     !power.PowerKey.EndsWith(".Psionic_Armor.Memento_Mori", StringComparison.Ordinal) ||
                     binding.InputKey != "foes-hit" || binding.CopyLimit != 1 ||
                     binding.SecondsPerFoe != 290f ||
                     binding.SourceSelector != "effects[0].templates[0]" ||
                     binding.PowerKey is not ("power:Redirects.Psionic_Armor.Memento_Mori" or
                         "power:Redirects.Psionic_Armor.Memento_Mori_Dead")))
                    AddError(result, "MRBDB226", $"Power '{power.PowerKey}' has an invalid hit-timer binding.", power.PowerKey);
                if (binding.Kind == "assumed-self-grant" &&
                    (package.Manifest.Provider != ProviderId.Homecoming ||
                     !power.PowerKey.EndsWith(".Marine_Affinity.Shifting_Tides", StringComparison.Ordinal) ||
                     binding.InputKey != "rising-tide-stacks" ||
                     binding.PowerKey != power.PowerKey ||
                     binding.GrantedPowerKey != "power:Temporary_Powers.Temporary_Powers.Rising_Tide" ||
                     !power.Definitions.Any(input => input.Key == binding.InputKey &&
                         input.Kind == "existing-stacks" && input.Minimum == 0 && input.Maximum == 10)))
                    AddError(result, "MRBDB226", $"Power '{power.PowerKey}' has an invalid Rising Tide self grant.", power.PowerKey);
                if (binding.Kind == "shared-stack-recharge" &&
                    (package.Manifest.Provider != ProviderId.Homecoming ||
                     !power.PowerKey.EndsWith(".Marine_Affinity.Brine", StringComparison.Ordinal) ||
                     binding.InputKey.Length != 0 || binding.CopyLimit != 3 ||
                     binding.SecondsPerFoe != 15f ||
                     binding.PowerKey != "power:Redirects.Marine_Affinity.Rising_Tide" ||
                     binding.GrantedPowerKey != "power:Temporary_Powers.Temporary_Powers.Rising_Tide" ||
                     binding.SourceSelector != "activation_effects[0].templates[0]"))
                    AddError(result, "MRBDB226", $"Power '{power.PowerKey}' has an invalid shared-stack recharge.", power.PowerKey);
                if (binding.Kind == "source-group-total-count" &&
                    (binding.PriorInputKey.Length > 0 ||
                     !power.Definitions.Any(input => input.Key == binding.InputKey &&
                         input.SharedLimitGroup.Length > 0 && input.SharedLimitMaximum == binding.CopyLimit &&
                         power.Definitions.Count(other => other.SharedLimitGroup == input.SharedLimitGroup) >= 2)))
                    AddError(result, "MRBDB226", $"Power '{power.PowerKey}' has an invalid shared-group total binding.", power.PowerKey);
                if (!Enum.IsDefined(binding.TargetQualification) ||
                    (binding.TargetQualification == PlannerInputTargetQualification.NearbyPlayerAlly &&
                     (package.Manifest.Provider != ProviderId.Homecoming ||
                      !NearbyPlayerAllyPowerKeys.Contains(power.PowerKey) ||
                      binding.InputKey != "nearby-allies" ||
                      binding.Kind != "repeat-source-count" ||
                      !DataKeyComparer.Instance.Equals(binding.PowerKey, power.PowerKey) ||
                      binding.SourceSelector != "effects[0].templates[0]" ||
                      !index.TryGetValue(binding.PowerKey, out var allySource) ||
                      (!runtimeMetadataOnly && !HasNearbyPlayerAllySourceCondition(allySource)))))
                    AddError(result, "MRBDB226",
                        $"Power '{power.PowerKey}' has an invalid player-ally qualification or changed authored target condition.",
                        power.PowerKey);
                if (binding.TargetQualification == PlannerInputTargetQualification.SourceAssignedTargetRank &&
                    (package.Manifest.Provider != ProviderId.Homecoming ||
                     power.PowerKey != "power:Warshade_Defensive.Umbral_Aura.Stygian_Circle" ||
                     binding.Kind != "repeat-source-count" || binding.PowerKey != power.PowerKey ||
                     binding.SourceSelector is not ("effects[1].templates[0]" or
                         "effects[2].templates[0]" or "effects[3].templates[0]" or
                         "effects[4].templates[0]")))
                    AddError(result, "MRBDB226", $"Power '{power.PowerKey}' has an invalid rank-qualified source binding.", power.PowerKey);
                if (!noLocalInput) bound.Add(binding.InputKey);
                if (binding.PriorInputKey.Length > 0) bound.Add(binding.PriorInputKey);
            }
            if (keys.Any(input => !bound.Contains(input)))
                AddError(result, "MRBDB226", $"Power '{power.PowerKey}' has a typed input without a source binding.", power.PowerKey);
        }

        // ProtoBuf gives the newly added qualifier its default value when reading an
        // older schema-9 package. Reject that package explicitly: its Phalanx slider
        // would otherwise load but contribute zero defense in both modes.
        if (package.Manifest.Provider == ProviderId.Homecoming)
            foreach (var key in NearbyPlayerAllyPowerKeys)
            {
                if (!index.TryGetValue(key, out var source) ||
                    source.Visibility != RecordVisibility.Selectable) continue;
                if (section.Powers.Where(power => DataKeyComparer.Instance.Equals(power.PowerKey, key))
                        .SelectMany(power => power.Bindings)
                        .Count(binding => binding.TargetQualification ==
                            PlannerInputTargetQualification.NearbyPlayerAlly) != 1)
                    AddError(result, "MRBDB226",
                        $"Power '{key}' needs a typed nearby-player-ally qualifier. Rebuild this Homecoming package.",
                        key, source.SourcePath);
            }

        if (authored.Length > 0 && section.Powers.Count > 0)
        {
            try
            {
                var fromSource = PlannerInputCatalogSection.FromReviewedRecords(authored);
                var typed = PackageSerialization.Clone(section);
                typed.Canonicalize();
                if (!PackageSerialization.Serialize(fromSource).AsSpan().SequenceEqual(
                        PackageSerialization.Serialize(typed)))
                    AddError(result, "MRBDB226", "Typed planner input section differs from reviewed power metadata.");
            }
            catch (Exception exception) when (exception is InvalidDataException or FormatException or ArgumentException)
            {
                AddError(result, "MRBDB226", $"Planner input metadata cannot be typed: {exception.Message}");
            }
        }
    }

    private static bool HasNearbyPlayerAllySourceCondition(PackageRecord power)
    {
        static DataValue? Field(DataValue? value, string name) =>
            value?.Kind == DataValueKind.Object
                ? value.Properties.FirstOrDefault(property => property.Name == name)?.Value
                : null;
        var effects = power.Properties.FirstOrDefault(property => property.Name == "effects")?.Value;
        if (effects?.Kind != DataValueKind.List || effects.Items.Count < 1)
            return false;
        var group = effects.Items[0];
        var templates = Field(group, "templates");
        return Field(group, "requires_expression")?.StringValue ==
               "(!target>entref eq source>entref) && (target>enttype eq 'player')" &&
               templates?.Kind == DataValueKind.List && templates.Items.Count == 1 &&
               Field(templates.Items[0], "target")?.StringValue == "Self" &&
               Field(templates.Items[0], "jit_requires")?.StringValue == string.Empty &&
               Field(group, "child_effects") is { Kind: DataValueKind.List, Items.Count: 0 };
    }

    private static void ValidateRelationalPowerOrder(
        IReadOnlyDictionary<string, PackageRecord> index,
        PackageValidationResult result)
    {
        foreach (var powerset in index.Values.Where(record => record.Kind == RecordKind.Powerset))
        {
            foreach (var relationName in new[] { "powers", "power_names" })
            {
                var powers = powerset.Properties.FirstOrDefault(property =>
                    property.Name.Equals(relationName, StringComparison.Ordinal))?.Value;
                if (powers is not { Kind: DataValueKind.List, Items.Count: > 1 })
                    continue;

                var previous = int.MinValue;
                foreach (var placement in powers.Items)
                {
                    var powerNameValue = ObjectProperty(placement, "name");
                    var powerName = placement.Kind == DataValueKind.String
                        ? placement.StringValue
                        : powerNameValue?.Kind == DataValueKind.String
                            ? powerNameValue.StringValue
                            : string.Empty;
                    var level = EffectiveLevel(placement, powerName);
                    if (level < previous)
                    {
                        AddError(result, "MRBDB161",
                            $"Powerset '{powerset.Key}' relation '{relationName}' is not monotonically ordered by obtainable level at '{powerName}'.",
                            powerset.Key,
                            powerset.SourcePath);
                        break;
                    }
                    previous = level;
                }
            }

            int EffectiveLevel(DataValue placement, string powerName)
            {
                if (TryLevel(ObjectProperty(placement, "available_level"), out var value))
                    return value;
                if (TryLevel(ObjectProperty(placement, "local_available_level"), out value))
                    return value;
                if (!string.IsNullOrWhiteSpace(powerName) &&
                    index.TryGetValue(new DataKey("power", powerName).Value, out var power))
                {
                    var available = power.Properties.FirstOrDefault(property =>
                        property.Name.Equals("available_level", StringComparison.Ordinal))?.Value;
                    if (TryLevel(available, out value))
                        return value;
                    var local = power.Properties.FirstOrDefault(property =>
                        property.Name.Equals("local_available_level", StringComparison.Ordinal))?.Value;
                    if (TryLevel(local, out value))
                        return value;
                }
                return int.MaxValue;
            }

            static DataValue? ObjectProperty(DataValue value, string name) =>
                value.Kind == DataValueKind.Object
                    ? value.Properties.FirstOrDefault(property =>
                        property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value
                    : null;

            static bool TryLevel(DataValue? value, out int level)
            {
                level = 0;
                if (value is null || value.Kind == DataValueKind.Null)
                    return false;
                if (value.Kind == DataValueKind.Integer)
                {
                    level = checked((int)value.IntegerValue);
                    return true;
                }
                if (value.Kind == DataValueKind.Number)
                {
                    level = checked((int)value.NumberValue);
                    return true;
                }
                return value.Kind == DataValueKind.String &&
                       int.TryParse(
                           value.StringValue,
                           System.Globalization.NumberStyles.Integer,
                           System.Globalization.CultureInfo.InvariantCulture,
                           out level);
            }
        }
    }

    private static void ValidatePoolInventory(
        IReadOnlyDictionary<string, PackageRecord> index,
        PackageValidationResult result)
    {
        var poolCount = index.Values.Count(record =>
            record.Kind == RecordKind.Powerset &&
            record.Visibility == RecordVisibility.Selectable &&
            DataKey.Parse(record.Key).Identity.StartsWith("Pool.", StringComparison.OrdinalIgnoreCase));
        if (poolCount >= 4)
            return;
        AddError(
            result,
            "MRBDB162",
            $"The provider package contains only {poolCount} selectable regular pool powersets; the planner requires four unique pool selections.",
            "package-section:powersets",
            string.Empty);
    }

    private static void ValidateEnhancementCatalog(
        ProviderPackage package,
        IReadOnlyDictionary<string, PackageRecord> records,
        PackageValidationResult result)
    {
        var catalog = package.EnhancementCatalog;
        if (catalog.ContractVersion != EnhancementCatalogSection.CurrentContractVersion)
        {
            AddError(result, "MRBDB200",
                $"Enhancement catalog contract {catalog.ContractVersion} is not supported; schema-{ProviderManifest.CurrentSchemaVersion} development databases must be regenerated with contract {EnhancementCatalogSection.CurrentContractVersion}.");
            return;
        }

        var classKeys = ValidateUniqueKeys(catalog.Classes.Select(item => item.Key), "enhancement class", "MRBDB201", result);
        var setTypeKeys = ValidateUniqueKeys(catalog.SetTypes.Select(item => item.Key), "enhancement set type", "MRBDB202", result);
        var enhancementKeys = ValidateUniqueKeys(catalog.Enhancements.Select(item => item.Key), "enhancement", "MRBDB203", result);
        var setKeys = ValidateUniqueKeys(catalog.Sets.Select(item => item.Key), "enhancement set", "MRBDB204", result);
        var specialSubtypeCodes = package.RuntimeParameters.Blocks
            .Where(block => block.Category == RuntimeParameterCategory.EnhancementSpecialTypes)
            .SelectMany(block => block.Text)
            .Where(parameter => parameter.Name.Equals("special_types", StringComparison.OrdinalIgnoreCase))
            .SelectMany(parameter => parameter.Values)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var enhancement in catalog.Enhancements)
        {
            if (!records.TryGetValue(enhancement.Key, out var source) || source.Kind != RecordKind.Enhancement)
                AddError(result, "MRBDB205", $"Compiled enhancement '{enhancement.Key}' has no matching source record.", enhancement.Key);
            if (enhancement.Kind == EnhancementRuntimeKind.None || enhancement.LevelMin < 0 || enhancement.LevelMax < enhancement.LevelMin)
                AddError(result, "MRBDB206", $"Compiled enhancement '{enhancement.Key}' has an invalid kind or level range.", enhancement.Key);
            foreach (var classKey in enhancement.ClassKeys.Where(key => !classKeys.Contains(key)))
                AddError(result, "MRBDB207", $"Enhancement '{enhancement.Key}' refers to unknown enhancement class '{classKey}'.", enhancement.Key);
            if (!string.IsNullOrWhiteSpace(enhancement.SetKey) && !setKeys.Contains(enhancement.SetKey))
                AddError(result, "MRBDB208", $"Enhancement '{enhancement.Key}' refers to unknown set '{enhancement.SetKey}'.", enhancement.Key);
            ValidateTarget(enhancement.Key, enhancement.BoostPowerKey, RecordKind.Power, records, "Boost power", result);
            foreach (var key in enhancement.EffectPowerKeys)
                ValidateTarget(enhancement.Key, key, RecordKind.Power, records, "effect power", result);
            if (!string.IsNullOrWhiteSpace(enhancement.RecipeKey))
                ValidateTarget(enhancement.Key, enhancement.RecipeKey, RecordKind.Recipe, records, "recipe", result);
            if (enhancement.Effects.Any(effect => effect.Attribute == EnhancementAttribute.None ||
                                                  !double.IsFinite(effect.Multiplier)))
                AddError(result, "MRBDB209", $"Enhancement '{enhancement.Key}' contains an invalid compiled effect.", enhancement.Key);
            if (!string.IsNullOrWhiteSpace(enhancement.SlotRequires) &&
                (enhancement.SlotRequirement == null || enhancement.SlotRequirement.EvaluationMode == EvaluationMode.Unsupported))
                AddError(result, "MRBDB210", $"Enhancement '{enhancement.Key}' has an unsupported slot restriction.", enhancement.Key);
            if (enhancement.Kind == EnhancementRuntimeKind.SpecialOrigin)
            {
                if (string.IsNullOrWhiteSpace(enhancement.SpecialSubtypeCode) ||
                    !specialSubtypeCodes.Contains(enhancement.SpecialSubtypeCode))
                {
                    AddError(result, "MRBDB230",
                        $"Special Origin enhancement '{enhancement.Key}' has blank or unsupported subtype code '{enhancement.SpecialSubtypeCode}'.",
                        enhancement.Key);
                }
            }
            else if (!string.IsNullOrWhiteSpace(enhancement.SpecialSubtypeCode))
            {
                AddError(result, "MRBDB231",
                    $"Non-Special enhancement '{enhancement.Key}' declares Special subtype code '{enhancement.SpecialSubtypeCode}'.",
                    enhancement.Key);
            }
        }

        foreach (var set in catalog.Sets)
        {
            if (!records.TryGetValue(set.Key, out var source) || source.Kind != RecordKind.EnhancementSet)
                AddError(result, "MRBDB211", $"Compiled enhancement set '{set.Key}' has no matching source record.", set.Key);
            if (!setTypeKeys.Contains(set.SetTypeKey))
                AddError(result, "MRBDB212", $"Enhancement set '{set.Key}' refers to unknown set type '{set.SetTypeKey}'.", set.Key);
            if (set.LevelMin < 0 || set.LevelMax < set.LevelMin)
                AddError(result, "MRBDB213", $"Enhancement set '{set.Key}' has an invalid level range.", set.Key);
            foreach (var member in set.MemberKeys.Where(key => !enhancementKeys.Contains(key)))
                AddError(result, "MRBDB214", $"Enhancement set '{set.Key}' refers to missing member '{member}'.", set.Key);
            foreach (var bonus in set.Bonuses.Concat(set.SpecialBonuses))
            {
                if (bonus.Slotted < 0 || bonus.PowerKeys.Count == 0)
                    AddError(result, "MRBDB215", $"Enhancement set '{set.Key}' contains an invalid or empty bonus.", set.Key);
                foreach (var powerKey in bonus.PowerKeys)
                    ValidateTarget(set.Key, powerKey, RecordKind.Power, records, "set-bonus power", result);
                if (!string.IsNullOrWhiteSpace(bonus.TargetMemberKey) && !set.MemberKeys.Contains(bonus.TargetMemberKey, DataKeyComparer.Instance))
                    AddError(result, "MRBDB216", $"Enhancement set '{set.Key}' special bonus targets non-member '{bonus.TargetMemberKey}'.", set.Key);
            }
        }

        foreach (var type in catalog.SetTypes)
            foreach (var classKey in type.ClassKeys.Where(key => !classKeys.Contains(key)))
                AddError(result, "MRBDB217", $"Enhancement set type '{type.Key}' refers to unknown class '{classKey}'.", type.Key);

        foreach (var group in catalog.ClassicVariantGroups)
        {
            if (!enhancementKeys.Contains(group.CanonicalEnhancementKey))
                AddError(result, "MRBDB218", $"Classic enhancement group refers to missing canonical enhancement '{group.CanonicalEnhancementKey}'.", group.CanonicalEnhancementKey);
            if (group.SourceEnhancementKeys.Count == 0 || group.SourceNames.Count == 0)
                AddError(result, "MRBDB219", $"Classic enhancement group '{group.CanonicalEnhancementKey}' has no source variants.", group.CanonicalEnhancementKey);
            if (group.SourceEnhancementKeys.Count != group.SourceNames.Count)
                AddError(result, "MRBDB232", $"Classic enhancement group '{group.CanonicalEnhancementKey}' has mismatched source key/name counts.", group.CanonicalEnhancementKey);
            foreach (var sourceKey in group.SourceEnhancementKeys)
            {
                if (!records.TryGetValue(sourceKey, out var sourceRecord) || sourceRecord.Kind != RecordKind.Enhancement)
                    AddError(result, "MRBDB233", $"Classic enhancement group '{group.CanonicalEnhancementKey}' refers to missing source enhancement '{sourceKey}'.", group.CanonicalEnhancementKey);
            }
        }

        var representedEnhancementSources = enhancementKeys
            .Concat(catalog.ClassicVariantGroups.SelectMany(group => group.SourceEnhancementKeys))
            .ToHashSet(DataKeyComparer.Instance);
        foreach (var source in records.Values.Where(record => record.Kind == RecordKind.Enhancement && !representedEnhancementSources.Contains(record.Key)))
            AddError(result, "MRBDB220", $"Retained enhancement source '{source.Key}' is absent from the typed enhancement catalog.", source.Key);
        foreach (var source in records.Values.Where(record => record.Kind == RecordKind.EnhancementSet && !setKeys.Contains(record.Key)))
            AddError(result, "MRBDB221", $"Retained enhancement-set source '{source.Key}' is absent from the typed enhancement catalog.", source.Key);
    }

    private static HashSet<string> ValidateUniqueKeys(
        IEnumerable<string> values,
        string description,
        string code,
        PackageValidationResult result)
    {
        var keys = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var value in values)
        {
            if (!DataKey.TryParse(value, out _) || !keys.Add(value))
                AddError(result, code, $"The typed {description} key '{value}' is invalid or duplicated.", value);
        }
        return keys;
    }

    private static void ValidateTarget(
        string owner,
        string target,
        RecordKind kind,
        IReadOnlyDictionary<string, PackageRecord> records,
        string description,
        PackageValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(target) || !records.TryGetValue(target, out var record) || record.Kind != kind)
            AddError(result, "MRBDB222", $"{description} '{target}' required by '{owner}' is missing or has the wrong kind.", owner);
    }

    private static void ValidateLocalEdits(
        ProviderPackage package,
        IReadOnlyDictionary<string, PackageRecord> packageRecords,
        PackageValidationResult result)
    {
        var edits = package.LocalEdits;
        if (!edits.HasContent) return;
        if (!package.Manifest.DevelopmentPackage || !package.Manifest.LocalDatabase.LocallyModified)
        {
            AddError(result, "MRBDB112",
                "Local database edits are allowed only in an explicitly locally modified development database.");
        }
        // Version 1 overlays remain readable; version 2 adds the indexed enhancement-class
        // taxonomy and version 3 adds the indexed enhancement-set taxonomy required to
        // restore power/set legality without changing its numerical meaning.
        if (edits.FormatVersion is < 1 or > LocalDatabaseEditSection.CurrentFormatVersion)
            AddError(result, "MRBDB113", $"Local database edit format {edits.FormatVersion} is not supported.");
        if (edits.EnhancementSetTypes.Count > 0)
        {
            var orderedSetTypes = edits.EnhancementSetTypes.OrderBy(item => item.Index).ToArray();
            for (var index = 0; index < orderedSetTypes.Length; index++)
            {
                var setType = orderedSetTypes[index];
                if (setType.Index != index || string.IsNullOrWhiteSpace(setType.Name) ||
                    string.IsNullOrWhiteSpace(setType.ShortName))
                {
                    AddError(result, "MRBDB138",
                        "The local enhancement-set taxonomy must contain contiguous indexes with a name and short name.");
                    break;
                }
            }
        }
        var supportedKinds = new HashSet<RecordKind>
        {
            RecordKind.Archetype, RecordKind.Powerset, RecordKind.Power, RecordKind.Entity,
            RecordKind.Enhancement, RecordKind.EnhancementSet, RecordKind.Recipe, RecordKind.Salvage
        };
        var keys = new HashSet<string>(DataKeyComparer.Instance);
        var localRecords = edits.Records
            .Where(edit => DataKey.TryParse(edit.Key, out _))
            .GroupBy(edit => edit.Key, DataKeyComparer.Instance)
            .ToDictionary(group => group.Key, group => group.First(), DataKeyComparer.Instance);
        var compiledRuntimeRecords = package.Runtime.Snapshot.Records
            .Where(record => DataKey.TryParse(record.Key, out _))
            .GroupBy(record => record.Key, DataKeyComparer.Instance)
            .ToDictionary(group => group.Key, group => group.First(), DataKeyComparer.Instance);
        foreach (var edit in edits.Records)
        {
            if (!DataKey.TryParse(edit.Key, out var key) || !supportedKinds.Contains(edit.Kind) ||
                !KeyKindMatches(edit.Kind, key.Kind))
            {
                AddError(result, "MRBDB114", $"Local edit '{edit.Key}' has an invalid or unsupported record kind.", edit.Key);
                continue;
            }
            if (!keys.Add(edit.Key))
                AddError(result, "MRBDB115", $"Local edit key '{edit.Key}' is duplicated.", edit.Key);
            var hasSource = packageRecords.TryGetValue(edit.Key, out var source) && source.Kind == edit.Kind;
            var hasCompiledSource = compiledRuntimeRecords.TryGetValue(edit.Key, out var compiled) &&
                                    compiled.Kind == edit.Kind;
            if (!hasSource && !hasCompiledSource && !edit.LocalAddition)
                AddError(result, "MRBDB116", $"Local edit '{edit.Key}' does not correspond to an existing provider record and is not marked as a local addition.", edit.Key);
            if (hasSource && edit.LocalAddition)
                AddError(result, "MRBDB118", $"Local edit '{edit.Key}' is marked as an addition but shadows an existing provider record.", edit.Key);
            if (edit.Payload.Length == 0 || edit.Payload.Length > 64 * 1024 * 1024)
                AddError(result, "MRBDB117", $"Local edit '{edit.Key}' has an empty or oversized payload.", edit.Key);
            if (edit.LocalAddition && edit.Kind == RecordKind.Power)
            {
                if (!DataKey.TryParse(edit.PlacementKey, out var placement) ||
                    !placement.Kind.Equals("powerset", StringComparison.OrdinalIgnoreCase) ||
                    (!packageRecords.ContainsKey(edit.PlacementKey) &&
                     (!localRecords.TryGetValue(edit.PlacementKey, out var localPlacement) ||
                      localPlacement.Kind != RecordKind.Powerset)))
                {
                    AddError(result, "MRBDB126",
                        $"New local power '{edit.Key}' requires an explicit existing or locally added powerset placement.", edit.Key);
                }
            }
        }

        ValidateLocalProjections(edits, packageRecords, localRecords, compiledRuntimeRecords, result);
    }

    private static void ValidateLocalProjections(
        LocalDatabaseEditSection edits,
        IReadOnlyDictionary<string, PackageRecord> packageRecords,
        IReadOnlyDictionary<string, LocalDatabaseRecordEdit> localRecords,
        IReadOnlyDictionary<string, LocalDatabaseRecordEdit> runtimeRecords,
        PackageValidationResult result)
    {
        var projectionKeys = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var projection in edits.Projections)
        {
            if (!DataKey.TryParse(projection.ProjectionKey, out var projectionKey) ||
                !projectionKey.Kind.Equals("projection", StringComparison.OrdinalIgnoreCase) ||
                !projectionKeys.Add(projection.ProjectionKey))
            {
                AddError(result, "MRBDB127", $"Local projection key '{projection.ProjectionKey}' is invalid or duplicated.");
            }
            var powerExists = packageRecords.TryGetValue(projection.PowerKey, out var powerRecord) &&
                              powerRecord.Kind == RecordKind.Power ||
                              localRecords.TryGetValue(projection.PowerKey, out var localPower) &&
                              localPower.Kind == RecordKind.Power ||
                              runtimeRecords.TryGetValue(projection.PowerKey, out var runtimePower) &&
                              runtimePower.Kind == RecordKind.Power;
            if (!powerExists)
                AddError(result, "MRBDB128", $"Local projection '{projection.ProjectionKey}' targets missing power '{projection.PowerKey}'.");
            if (!string.IsNullOrWhiteSpace(projection.ContainerKey))
            {
                var containerExists = packageRecords.ContainsKey(projection.ContainerKey) ||
                                      localRecords.ContainsKey(projection.ContainerKey) ||
                                      runtimeRecords.ContainsKey(projection.ContainerKey);
                if (!containerExists)
                    AddError(result, "MRBDB129", $"Local projection '{projection.ProjectionKey}' targets missing container '{projection.ContainerKey}'.");
            }
        }

        foreach (var addition in localRecords.Values.Where(item => item.LocalAddition && item.Kind == RecordKind.Power))
        {
            if (!edits.Projections.Any(item => DataKeyComparer.Instance.Equals(item.PowerKey, addition.Key) &&
                                               DataKeyComparer.Instance.Equals(item.ContainerKey, addition.PlacementKey)))
            {
                AddError(result, "MRBDB130",
                    $"New local power '{addition.Key}' has no explicit projection for placement '{addition.PlacementKey}'.", addition.Key);
            }
        }
    }

    private static void ValidateRuntimeSnapshot(
        ProviderPackage package,
        PackageValidationOptions options,
        PackageValidationResult result)
    {
        var runtime = package.Runtime;
        var supplied = runtime.RuntimeFingerprint.Length > 0 ||
                       runtime.MetadataRecords.Count > 0 || runtime.Snapshot.HasContent;
        if (!runtime.HasContent)
        {
            if (supplied || !package.Manifest.DevelopmentPackage && options.RequireManifestInventory)
            {
                AddError(result, "MRBDB176",
                    $"Schema-{ProviderManifest.CurrentSchemaVersion} packages require a complete compiled Mids runtime snapshot when one is supplied; official packages always require one.");
            }
            if (supplied && runtime.FormatVersion != ProviderRuntimeSection.CurrentFormatVersion)
                AddError(result, "MRBDB177",
                    $"Mids runtime snapshot format {runtime.FormatVersion} is not supported.");
            if (supplied && !LocalDatabaseEditSection.IsSupportedRuntimeFormat(runtime.Snapshot.FormatVersion))
                AddError(result, "MRBDB179", "The Mids runtime snapshot uses an unsupported typed-record format.");
            return;
        }

        if (runtime.FormatVersion != ProviderRuntimeSection.CurrentFormatVersion)
        {
            AddError(result, "MRBDB177",
                $"Mids runtime snapshot format {runtime.FormatVersion} is not supported.");
        }
        if (!IsSha256(runtime.RuntimeFingerprint))
            AddError(result, "MRBDB178", "The Mids runtime snapshot fingerprint is invalid.");
        if (!LocalDatabaseEditSection.IsSupportedRuntimeFormat(runtime.Snapshot.FormatVersion))
            AddError(result, "MRBDB179", "The Mids runtime snapshot uses an unsupported typed-record format.");
        if (runtime.Snapshot.RuntimeMetadata.Length == 0)
            AddError(result, "MRBDB182", "The Mids runtime snapshot has no compiled database metadata.");
        if (runtime.PowerStaticIndexHighWater < 0 || runtime.EnhancementStaticIndexHighWater < 0)
            AddError(result, "MRBDB183", "The Mids runtime snapshot has a negative reserved static-index boundary.");
        if (runtime.IndexOrigin.Length > 0 &&
            runtime.IndexOrigin != ProviderRuntimeSection.Homecoming38IndexOrigin &&
            runtime.IndexOrigin != ProviderRuntimeSection.FreshOmniIndexOrigin)
            AddError(result, "MRBDB184", $"The Mids runtime snapshot has an unknown index origin '{runtime.IndexOrigin}'.");
        if (runtime.IndexOrigin == ProviderRuntimeSection.Homecoming38IndexOrigin &&
            package.Manifest.Provider != ProviderId.Homecoming)
            AddError(result, "MRBDB185", "Only Homecoming may use the reviewed 3.8 index seed.");

        var metadataKeys = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var record in runtime.MetadataRecords)
        {
            if (!DataKey.TryParse(record.Key, out var key) ||
                record.Kind == RecordKind.Unknown ||
                !KeyKindMatches(record.Kind, key.Kind) ||
                !metadataKeys.Add(record.Key))
            {
                AddError(result, "MRBDB180",
                    $"Runtime metadata record '{record.Key}' is invalid or duplicated.", record.Key);
            }
        }

        var duplicateCoverage = runtime.Coverage
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => string.IsNullOrWhiteSpace(group.Key) || group.Count() > 1);
        if (duplicateCoverage is not null)
            AddError(result, "MRBDB181", $"Runtime coverage key '{duplicateCoverage.Key}' is empty or duplicated.");
    }

    private static void ValidateManifest(ProviderManifest manifest, PackageValidationOptions options, PackageValidationResult result)
    {
        if (manifest.Provider == ProviderId.Unknown || !Enum.IsDefined(manifest.Provider))
        {
            AddError(result, "MRBDB001", "The package provider is not specified.");
        }

        if (manifest.SchemaVersion != ProviderManifest.CurrentSchemaVersion)
        {
            AddError(result, "MRBDB002", $"Schema version {manifest.SchemaVersion} is not supported.");
        }

        if (string.IsNullOrWhiteSpace(manifest.PackageVersion) || !IsSemanticVersion(manifest.PackageVersion))
        {
            AddError(result, "MRBDB131", "The database manifest requires a valid database version.");
        }

        var identity = manifest.DatabaseIdentity;
        var missingExperimentalIdentity = identity.Issue == 0 && identity.ContentUnit == 0 &&
                                          identity.ContentUnitNumber == 0 &&
                                          string.IsNullOrWhiteSpace(identity.DatabaseDate);
        if (missingExperimentalIdentity)
        {
            AddError(result, "MRBDB137",
                $"This experimental schema-{ProviderManifest.CurrentSchemaVersion} database predates required provider database identity and must be regenerated.");
        }
        else
        {
            if (identity.Issue < 1)
                AddError(result, "MRBDB132", "The database manifest requires an Issue number of at least 1.");
            if (!Enum.IsDefined(identity.ContentUnit))
                AddError(result, "MRBDB133", "The database manifest content unit must be Page or Volume.");
            if (identity.ContentUnitNumber < 1)
                AddError(result, "MRBDB134", "The database manifest requires a positive Page or Volume number.");
            if (!DateOnly.TryParseExact(identity.DatabaseDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out _))
                AddError(result, "MRBDB135", "The database manifest requires a database date formatted as yyyy-MM-dd.");
        }

        var sectionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sectionPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in manifest.Sections)
        {
            if (string.IsNullOrWhiteSpace(section.Name) || !sectionNames.Add(section.Name))
            {
                AddError(result, "MRBDB038", $"Manifest section name '{section.Name}' is empty or duplicated.");
            }

            if (!IsSafeEntryPath(section.EntryPath) || !sectionPaths.Add(section.EntryPath))
            {
                AddError(result, "MRBDB039", $"Manifest section path '{section.EntryPath}' is unsafe or duplicated.");
            }

            if (!IsSha256(section.Sha256) || section.RecordCount < 0 || section.UncompressedLength < 0)
            {
                AddError(result, "MRBDB040", $"Manifest section '{section.EntryPath}' has invalid hash, count, or length metadata.");
            }
        }

        var duplicateStatistic = manifest.Statistics
            .GroupBy(statistic => statistic.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => string.IsNullOrWhiteSpace(group.Key) || group.Count() > 1);
        if (duplicateStatistic is not null)
        {
            AddError(result, "MRBDB041", $"Manifest statistic '{duplicateStatistic.Key}' is empty or duplicated.");
        }

        if (options.RequireManifestInventory)
        {
            foreach (var requiredPath in new[]
                     {
                         ProviderPackageWriter.PresentationEntryPath,
                         ProviderPackageWriter.ProgressionEntryPath,
                         ProviderPackageWriter.StaticPlannerEntryPath,
                         ProviderPackageWriter.PlannerStateEntryPath,
                         ProviderPackageWriter.PlannerInputsEntryPath,
                         ProviderPackageWriter.RuntimeParametersEntryPath,
                         ProviderPackageWriter.LegacyCompatibilityEntryPath
                     })
            {
                if (!sectionPaths.Contains(requiredPath))
                {
                    AddError(result, "MRBDB042", $"Manifest is missing required package section '{requiredPath}'.");
                }
            }
            if (!manifest.DevelopmentPackage &&
                !sectionPaths.Contains(ProviderPackageWriter.RuntimeSnapshotEntryPath))
            {
                AddError(result, "MRBDB176",
                    $"Manifest is missing required package section '{ProviderPackageWriter.RuntimeSnapshotEntryPath}'.");
            }
            if (sectionPaths.Contains(ProviderPackageWriter.RuntimeSnapshotEntryPath))
            {
                foreach (var kind in ProviderPackageWriter.RuntimeSnapshotRecordKinds)
                {
                    var runtimePath = ProviderPackageWriter.RuntimeSnapshotSegmentPath(kind);
                    if (!sectionPaths.Contains(runtimePath))
                        AddError(result, "MRBDB183", $"Manifest is missing required compiled runtime segment '{runtimePath}'.");
                }
            }
        }

        foreach (var (name, hash) in new[]
                 {
                     ("catalog", manifest.CatalogSha256),
                     ("rules", manifest.RulesSha256),
                     ("input", manifest.InputDigestSha256),
                     ("local base package", manifest.LocalDatabase.BasePackageSha256),
                     ("local parent content", manifest.LocalDatabase.ParentContentSha256)
                 })
        {
            if (!string.IsNullOrWhiteSpace(hash) && !IsSha256(hash))
            {
                AddError(result, "MRBDB045", $"The manifest {name} digest is not a SHA-256 value.");
            }
        }

        var local = manifest.LocalDatabase;
        if (local.IsCustom)
        {
            if (!manifest.DevelopmentPackage || !local.LocallyModified)
            {
                AddError(result, "MRBDB223", "A custom database must be an explicitly locally modified development package.");
            }
            if (local.Kind != CustomDatabaseKind.Unspecified && !Enum.IsDefined(local.Kind))
            {
                AddError(result, "MRBDB224", "The custom database kind is invalid.");
            }
            if (local.BaseProvider == ProviderId.Unknown || !Enum.IsDefined(local.BaseProvider))
            {
                AddError(result, "MRBDB225", "A custom database must retain a supported root provider.");
            }
            if (!string.IsNullOrWhiteSpace(local.CreatedAtUtc) && !DateTimeOffset.TryParse(local.CreatedAtUtc, out _))
            {
                AddError(result, "MRBDB226", "The custom database creation timestamp is invalid.");
            }
            if (!string.IsNullOrWhiteSpace(local.ModifiedAtUtc) && !DateTimeOffset.TryParse(local.ModifiedAtUtc, out _))
            {
                AddError(result, "MRBDB227", "The custom database modification timestamp is invalid.");
            }
        }

        if (options.Profile == PackageValidationProfile.Release)
        {
            if (manifest.DevelopmentPackage)
            {
                AddError(result, "MRBDB046", "A development package cannot pass release validation.");
            }

            if (manifest.LocalDatabase.LocallyModified || manifest.LocalDatabase.IsCustom)
            {
                AddError(result, "MRBDB111", "A locally modified or custom database cannot pass release validation.");
            }

            if (local.Kind != CustomDatabaseKind.Unspecified ||
                !string.IsNullOrWhiteSpace(local.ParentDatabaseId) ||
                !string.IsNullOrWhiteSpace(local.ParentDisplayName) ||
                !string.IsNullOrWhiteSpace(local.ParentPackageVersion) ||
                !string.IsNullOrWhiteSpace(local.ParentContentSha256) ||
                !string.IsNullOrWhiteSpace(local.CreatedAtUtc))
            {
                AddError(result, "MRBDB228", "Official release databases cannot contain custom-database provenance fields.");
            }

            if (string.IsNullOrWhiteSpace(manifest.PackageVersion) ||
                string.IsNullOrWhiteSpace(manifest.SourceRevision) ||
                string.IsNullOrWhiteSpace(manifest.MinimumApplicationVersion) ||
                string.IsNullOrWhiteSpace(manifest.BuilderVersion) ||
                manifest.CatalogRevision <= 0 ||
                string.IsNullOrWhiteSpace(manifest.RuntimeProfileId) ||
                !IsSha256(manifest.CatalogSha256) ||
                !IsSha256(manifest.RulesSha256) ||
                !IsSha256(manifest.InputDigestSha256))
            {
                AddError(result, "MRBDB047", "A release manifest requires package, source, builder, catalog, rules, input-digest, application, and runtime-profile identities.");
            }

            if (!IsSemanticVersion(manifest.PackageVersion) ||
                !IsSemanticVersion(manifest.MinimumApplicationVersion) ||
                !IsBuilderVersion(manifest.BuilderVersion))
            {
                AddError(result, "MRBDB079", "Release package, minimum application, and builder versions must use stable semantic/version identities.");
            }

            if (manifest.CatalogEntryCount <= 0 || manifest.CatalogCoverageCount < manifest.CatalogEntryCount)
            {
                AddError(result, "MRBDB083", "A release package requires non-empty, internally consistent catalog entry and coverage counts.");
            }
        }

        if (!Enum.IsDefined(manifest.CatalogReviewStatus) || manifest.CatalogEntryCount < 0 ||
            manifest.CatalogCoverageCount < 0 || manifest.CatalogOrphanCount < 0 ||
            manifest.CatalogUnresolvedCount < 0 ||
            manifest.CatalogOrphanCount + manifest.CatalogUnresolvedCount > manifest.CatalogCoverageCount)
        {
            AddError(result, "MRBDB084", "The manifest contains invalid catalog readiness metadata.");
        }
    }

    private static void ValidateAssets(IEnumerable<PackageAsset> assets, PackageValidationResult result)
    {
        var normalizedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in assets)
        {
            try
            {
                var normalized = ProviderPackageWriter.NormalizeAssetPath(asset.Path);
                if (!normalizedPaths.Add(normalized) || asset.Content is null)
                {
                    AddError(result, "MRBDB076", $"Asset path '{asset.Path}' is duplicated or has no content.");
                }
            }
            catch (InvalidDataException exception)
            {
                AddError(result, "MRBDB076", exception.Message);
            }
        }
    }

    private static void ValidateConditions(
        IEnumerable<AdvancedConditionContract> conditions,
        PackageRecord record,
        string contractKind,
        PackageValidationOptions options,
        PackageValidationResult result)
    {
        foreach (var condition in conditions)
        {
            if (string.IsNullOrWhiteSpace(condition.Context) || string.IsNullOrWhiteSpace(condition.RawExpression) ||
                !Enum.IsDefined(condition.EvaluationMode))
            {
                AddError(result, "MRBDB048", $"Record '{record.Key}' contains an incomplete advanced {contractKind} contract.", record.Key, record.SourcePath);
            }

            ValidateDataValue(condition.ExpressionTree, $"{record.Key}.{contractKind}.{condition.Context}", result, record.Key, record.SourcePath);
            if (options.Profile == PackageValidationProfile.Release && record.Reachable &&
                condition.EvaluationMode == EvaluationMode.Unsupported)
            {
                AddError(result, "MRBDB049", $"Reachable record '{record.Key}' contains an unsupported advanced {contractKind}.", record.Key, record.SourcePath);
            }

            if (record.Reachable &&
                contractKind.Equals("requirement", StringComparison.Ordinal) &&
                condition.EvaluationMode == EvaluationMode.Unsupported)
            {
                AddError(result, "MRBDB165", $"Reachable record '{record.Key}' contains an unsupported required condition.", record.Key, record.SourcePath);
            }
        }
    }

    private static void ValidatePowerRedirectFallbacks(PackageRecord record, PackageValidationResult result)
    {
        if (record.Kind != RecordKind.Power)
        {
            return;
        }

        var redirects = record.Properties.FirstOrDefault(property =>
            property.Name.Equals("redirect", StringComparison.Ordinal))?.Value;
        if (redirects is not { Kind: DataValueKind.List, Items.Count: > 1 })
        {
            return;
        }

        var unconditionalCount = redirects.Items.Count(item =>
        {
            if (item.Kind != DataValueKind.Object)
            {
                return false;
            }

            var requires = item.Properties.FirstOrDefault(property =>
                property.Name.Equals("requires", StringComparison.Ordinal))?.Value;
            return requires == null ||
                   requires.Kind == DataValueKind.Null ||
                   requires.Kind == DataValueKind.String && string.IsNullOrWhiteSpace(requires.StringValue);
        });

        if (unconditionalCount > 1)
        {
            AddError(
                result,
                "MRBDB163",
                $"Power '{record.Key}' contains {unconditionalCount} unconditional redirect fallbacks.",
                record.Key,
                record.SourcePath);
        }
    }

    private static void ValidateDataValue(DataValue? value, string path, PackageValidationResult result, string recordKey, string sourcePath)
    {
        if (value is null || !Enum.IsDefined(value.Kind))
        {
            AddError(result, "MRBDB050", $"Data value '{path}' is null or has an invalid kind.", recordKey, sourcePath);
            return;
        }

        if (value.Kind == DataValueKind.Number && !double.IsFinite(value.NumberValue) ||
            value.Kind == DataValueKind.List && value.Properties.Count != 0 ||
            value.Kind == DataValueKind.Object && value.Items.Count != 0 ||
            value.Kind is not (DataValueKind.List or DataValueKind.Object) &&
            (value.Items.Count != 0 || value.Properties.Count != 0))
        {
            AddError(result, "MRBDB117", $"Data value '{path}' has an invalid payload for kind {value.Kind}.", recordKey, sourcePath);
        }

        var duplicateProperty = value.Properties
            .GroupBy(property => property.Name, StringComparer.Ordinal)
            .FirstOrDefault(group => string.IsNullOrWhiteSpace(group.Key) || group.Count() > 1);
        if (duplicateProperty is not null)
        {
            AddError(result, "MRBDB051", $"Data value '{path}' contains an empty or duplicate property '{duplicateProperty.Key}'.", recordKey, sourcePath);
        }

        foreach (var property in value.Properties)
        {
            ValidateDataValue(property.Value, $"{path}.{property.Name}", result, recordKey, sourcePath);
        }
        for (var index = 0; index < value.Items.Count; index++)
        {
            ValidateDataValue(value.Items[index], $"{path}[{index}]", result, recordKey, sourcePath);
        }
    }

    private static void ValidateProjections(
        ProviderPackage package,
        IReadOnlyDictionary<string, PackageRecord> index,
        PackageValidationOptions options,
        PackageValidationResult result)
    {
        var projectionKeys = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var projection in package.Projections)
        {
            if (!DataKey.TryParse(projection.ProjectionKey, out var projectionKey) ||
                !projectionKey.Kind.Equals("projection", StringComparison.OrdinalIgnoreCase) ||
                !projectionKeys.Add(projection.ProjectionKey))
            {
                AddError(result, "MRBDB008", $"Projection key '{projection.ProjectionKey}' is invalid or duplicated.", projection.ProjectionKey);
            }

            if (!DataKey.TryParse(projection.PowerKey, out var powerKey) ||
                !powerKey.Kind.Equals("power", StringComparison.OrdinalIgnoreCase) ||
                !index.TryGetValue(projection.PowerKey, out var power) || power.Kind != RecordKind.Power)
            {
                AddError(result, "MRBDB009", $"Projection '{projection.ProjectionKey}' refers to missing or non-power record '{projection.PowerKey}'.", projection.ProjectionKey);
                continue;
            }

            PackageRecord? container = null;
            if (!string.IsNullOrWhiteSpace(projection.ContainerKey) &&
                (!DataKey.TryParse(projection.ContainerKey, out _) || !index.TryGetValue(projection.ContainerKey, out container)))
            {
                AddError(result, "MRBDB052", $"Projection '{projection.ProjectionKey}' refers to missing container '{projection.ContainerKey}'.", projection.ProjectionKey);
            }

            if (projection.Surface == PlannerSurface.Unspecified || !Enum.IsDefined(projection.Surface))
            {
                AddError(result, "MRBDB028", $"Projection '{projection.ProjectionKey}' has no valid typed planner surface.", projection.ProjectionKey);
            }
            else if (!ProjectionContainerPolicyRegistry.TryGet(projection.Surface, out var containerPolicy))
            {
                AddError(result, "MRBDB085", $"Projection surface '{projection.Surface}' has no registered container policy.", projection.ProjectionKey);
            }
            else if (containerPolicy.ContainerRequired && string.IsNullOrWhiteSpace(projection.ContainerKey))
            {
                AddError(result, "MRBDB086", $"Projection '{projection.ProjectionKey}' on {projection.Surface} requires a container.", projection.ProjectionKey);
            }
            else if (container is not null && !containerPolicy.AllowedContainerKinds.Contains(container.Kind))
            {
                AddError(result, "MRBDB087", $"Projection '{projection.ProjectionKey}' on {projection.Surface} cannot use {container.Kind} container '{container.Key}'.", projection.ProjectionKey);
            }

            if (projection.Selectable && power.Visibility != RecordVisibility.Selectable)
            {
                AddError(result, "MRBDB053", $"Projection '{projection.ProjectionKey}' makes non-selectable power '{power.Key}' selectable.", projection.ProjectionKey, power.SourcePath);
            }
            if (power.Visibility == RecordVisibility.Excluded)
            {
                AddError(result, "MRBDB054", $"Excluded power '{power.Key}' must not have a projection.", projection.ProjectionKey, power.SourcePath);
            }

            if (!string.IsNullOrWhiteSpace(projection.CatalogEntryId) &&
                (!DataKey.TryParse(projection.CatalogEntryId, out var catalogKey) ||
                 !catalogKey.Kind.Equals("catalog", StringComparison.OrdinalIgnoreCase)))
            {
                AddError(result, "MRBDB055", $"Projection '{projection.ProjectionKey}' has invalid catalog entry ID '{projection.CatalogEntryId}'.", projection.ProjectionKey);
            }

            if (options.Profile == PackageValidationProfile.Release &&
                (projection.AudienceScope == ProjectionAudienceScope.Unspecified || !Enum.IsDefined(projection.AudienceScope)))
            {
                AddError(result, "MRBDB056", $"Release projection '{projection.ProjectionKey}' has no audience scope.", projection.ProjectionKey);
            }

            if (options.Profile == PackageValidationProfile.Release && IsCatalogSurface(projection.Surface) &&
                string.IsNullOrWhiteSpace(projection.CatalogEntryId))
            {
                AddError(result, "MRBDB057", $"Release projection '{projection.ProjectionKey}' on {projection.Surface} has no provider catalog entry.", projection.ProjectionKey);
            }
        }
    }

    private static void ValidateAliases(
        ProviderPackage package,
        IReadOnlyDictionary<string, PackageRecord> index,
        PackageValidationResult result)
    {
        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var alias in package.Aliases)
        {
            var aliasIdentity = $"{alias.SourceProvider}|{alias.SourceKey}|{alias.TargetProvider}";
            if (alias.SourceProvider == ProviderId.Unknown || alias.TargetProvider == ProviderId.Unknown ||
                alias.TargetProvider != package.Manifest.Provider ||
                !DataKey.TryParse(alias.SourceKey, out _) || !DataKey.TryParse(alias.TargetKey, out _))
            {
                AddError(result, "MRBDB010", $"Alias '{aliasIdentity}' contains an invalid provider or stable key.", alias.SourceKey);
            }
            else if (!aliases.Add(aliasIdentity))
            {
                AddError(result, "MRBDB011", $"Alias '{aliasIdentity}' has more than one target.", alias.SourceKey);
            }

            if (!index.ContainsKey(alias.TargetKey))
            {
                AddError(result, "MRBDB058", $"Alias '{aliasIdentity}' targets missing current-provider record '{alias.TargetKey}'.", alias.SourceKey);
            }
            if (string.IsNullOrWhiteSpace(alias.Reason))
            {
                AddError(result, "MRBDB059", $"Alias '{aliasIdentity}' requires a reason.", alias.SourceKey);
            }
        }
    }

    private static void ValidateRuntimeParameters(
        ProviderPackage package,
        PackageValidationOptions options,
        PackageValidationResult result)
    {
        var runtime = package.RuntimeParameters;
        if (!string.IsNullOrWhiteSpace(runtime.ProfileId) &&
            !string.IsNullOrWhiteSpace(package.Manifest.RuntimeProfileId) &&
            !runtime.ProfileId.Equals(package.Manifest.RuntimeProfileId, StringComparison.Ordinal))
        {
            AddError(result, "MRBDB063", $"Runtime parameter profile '{runtime.ProfileId}' does not match manifest profile '{package.Manifest.RuntimeProfileId}'.");
        }

        var blockIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var blockCategories = new HashSet<RuntimeParameterCategory>();
        foreach (var block in runtime.Blocks)
        {
            if (string.IsNullOrWhiteSpace(block.Id) || !blockIds.Add(block.Id) ||
                block.Category == RuntimeParameterCategory.Unknown || !Enum.IsDefined(block.Category) ||
                !blockCategories.Add(block.Category))
            {
                AddError(result, "MRBDB064", $"Runtime parameter block '{block.Id}' has an invalid/duplicate identity or category.");
            }

            ValidateNamedValues(block.Numbers.Select(value => value.Name), block.Id, "number", result);
            ValidateNamedValues(block.Integers.Select(value => value.Name), block.Id, "integer", result);
            ValidateNamedValues(block.Booleans.Select(value => value.Name), block.Id, "boolean", result);
            ValidateNamedValues(block.Text.Select(value => value.Name), block.Id, "text", result);
            ValidateNamedValues(block.Tables.Select(value => value.Name), block.Id, "table", result);

            if (block.Numbers.Any(value => !double.IsFinite(value.Value)))
            {
                AddError(result, "MRBDB065", $"Runtime parameter block '{block.Id}' contains a non-finite number.");
            }
            foreach (var table in block.Tables)
            {
                var expectedCount = (long)table.Rows * table.Columns;
                if (table.Rows <= 0 || table.Columns <= 0 || expectedCount != table.Values.Count ||
                    table.Values.Any(value => !double.IsFinite(value)))
                {
                    AddError(result, "MRBDB066", $"Runtime table '{block.Id}.{table.Name}' has invalid dimensions or values.");
                }
            }

            if (block.Complete && (string.IsNullOrWhiteSpace(block.Provenance.SourcePath) ||
                                   !IsSha256(block.Provenance.SourceHash) ||
                                   string.IsNullOrWhiteSpace(block.Provenance.Reason)))
            {
                AddError(result, "MRBDB067", $"Complete runtime parameter block '{block.Id}' is missing provenance.");
            }
            if (block.Complete && !HasExpectedRuntimePayload(block))
            {
                AddError(result, "MRBDB071", $"Complete runtime parameter block '{block.Id}' contains no typed {block.Category} values.");
            }

            foreach (var text in block.Text)
            {
                if (text.Values.Count == 0 || text.Values.Any(string.IsNullOrWhiteSpace) ||
                    text.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != text.Values.Count)
                {
                    AddError(result, "MRBDB072", $"Runtime text parameter '{block.Id}.{text.Name}' is empty or contains duplicate values.");
                }
            }
        }

        if (options.Profile != PackageValidationProfile.Release)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(runtime.ProfileId))
        {
            AddError(result, "MRBDB068", "A release package has no typed provider runtime profile.");
        }

        else if (!runtime.ProfileId.StartsWith($"{package.Manifest.Provider.ToString().ToLowerInvariant()}-", StringComparison.Ordinal))
        {
            AddError(result, "MRBDB092", $"Release runtime profile '{runtime.ProfileId}' does not identify {package.Manifest.Provider}.");
        }

        // Base to-hit, movement, perception, and their caps are provider/AT/level
        // data on playable archetype attribute arrays. Global scalar blocks are
        // accepted for transitional development data but are not a release source.
        var requiresCombatModifiers = runtime.ProfileId.EndsWith("-runtime-v2", StringComparison.Ordinal);
        var requiredCategories = Enum.GetValues<RuntimeParameterCategory>()
            .Where(category => category is not (RuntimeParameterCategory.Unknown or
                RuntimeParameterCategory.ServerScalars or RuntimeParameterCategory.MovementAndPerception))
            .Where(category => requiresCombatModifiers || category is not
                (RuntimeParameterCategory.CombatLevelBounds or RuntimeParameterCategory.CombatModifierTables));
        foreach (var category in requiredCategories)
        {
            if (!runtime.Blocks.Any(block => block.Category == category && block.Complete))
            {
                AddError(result, "MRBDB069", $"Release runtime profile is missing a complete '{category}' parameter block.");
            }
        }


        foreach (var block in runtime.Blocks.Where(block => block.Complete))
        {
            ValidateReleaseRuntimeBlock(package, block, result);
        }
    }

    private static void ValidatePlayableArchetypeAttributes(
        ProviderPackage package,
        IReadOnlyDictionary<string, PackageRecord> index,
        PackageValidationOptions options,
        PackageValidationResult result)
    {
        if (options.Profile != PackageValidationProfile.Release) return;

        var playableArchetypes = package.Records.Where(record =>
            record.Kind == RecordKind.Archetype && record.Playable && record.Reachable).ToArray();
        if (playableArchetypes.Length == 0)
        {
            AddError(result, "MRBDB113", "A release package contains no reachable provider-playable archetype.");
            return;
        }

        var requiredLevels = package.Progression.CharacterLevels.Select(row => row.Level).DefaultIfEmpty(0).Max();
        var attributeFields = new[]
        {
            "to_hit", "speed_running", "speed_flying", "speed_jumping", "jump_height", "perception_radius"
        };
        foreach (var archetype in playableArchetypes)
        {
            foreach (var propertyName in new[] { "attrib_base", "attrib_max", "attrib_max_max" })
            {
                var property = Property(archetype, propertyName);
                if (property is not { Kind: DataValueKind.List, Items.Count: > 0 } ||
                    property.Items.Any(item => item.Kind != DataValueKind.Object))
                {
                    AddError(result, "MRBDB107", $"Playable archetype '{archetype.Key}' has no typed {propertyName} attribute data.", archetype.Key, archetype.SourcePath);
                    continue;
                }

                var first = property.Items[0];
                foreach (var field in attributeFields)
                {
                    var value = first.Properties.FirstOrDefault(property =>
                        property.Name.Equals(field, StringComparison.OrdinalIgnoreCase))?.Value;
                    if (value is null)
                    {
                        AddError(result, "MRBDB108", $"Playable archetype '{archetype.Key}' {propertyName} data is missing '{field}'.", archetype.Key, archetype.SourcePath);
                    }
                    else if (propertyName.Equals("attrib_base", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryFiniteNumber(value, out var number) || number <= 0)
                            AddError(result, "MRBDB114", $"Playable archetype '{archetype.Key}' {propertyName}.{field} must be a positive finite scalar.", archetype.Key, archetype.SourcePath);
                    }
                    else if (value.Kind != DataValueKind.List || value.Items.Count < requiredLevels ||
                             value.Items.Any(item => !TryFiniteNumber(item, out var number) || number <= 0))
                    {
                        AddError(result, "MRBDB115", $"Playable archetype '{archetype.Key}' {propertyName}.{field} must provide positive finite values through level {requiredLevels}.", archetype.Key, archetype.SourcePath);
                    }
                }
            }

            var normalCaps = Property(archetype, "attrib_max")?.Items.FirstOrDefault();
            var absoluteCaps = Property(archetype, "attrib_max_max")?.Items.FirstOrDefault();
            if (normalCaps is not null && absoluteCaps is not null)
            foreach (var field in attributeFields)
            {
                var normal = normalCaps.Properties.FirstOrDefault(property => property.Name.Equals(field, StringComparison.OrdinalIgnoreCase))?.Value;
                var absolute = absoluteCaps.Properties.FirstOrDefault(property => property.Name.Equals(field, StringComparison.OrdinalIgnoreCase))?.Value;
                if (normal is not { Kind: DataValueKind.List } || absolute is not { Kind: DataValueKind.List }) continue;
                var count = Math.Min(Math.Min(normal.Items.Count, absolute.Items.Count), requiredLevels);
                for (var level = 0; level < count; level++)
                {
                    if (TryFiniteNumber(normal.Items[level], out var normalValue) &&
                        TryFiniteNumber(absolute.Items[level], out var absoluteValue) && normalValue > absoluteValue)
                    {
                        AddError(result, "MRBDB116", $"Playable archetype '{archetype.Key}' normal {field} cap exceeds its absolute cap at level {level + 1}.", archetype.Key, archetype.SourcePath);
                        break;
                    }
                }
            }

            var classReferences = archetype.References.Where(reference =>
                reference.Relation.Equals("archetype-class-table", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (classReferences.Length != 1 || !index.TryGetValue(classReferences[0].TargetKey, out var classTable) ||
                classTable.Kind != RecordKind.ClassTable ||
                Property(classTable, "named_tables") is not { Kind: DataValueKind.Object, Properties.Count: > 0 })
            {
                AddError(result, "MRBDB109", $"Playable archetype '{archetype.Key}' must resolve one populated provider class table.", archetype.Key, archetype.SourcePath);
            }
        }
    }

    private static bool TryFiniteNumber(DataValue value, out double number)
    {
        number = value.Kind switch
        {
            DataValueKind.Integer => value.IntegerValue,
            DataValueKind.Number => value.NumberValue,
            _ => double.NaN
        };
        return double.IsFinite(number);
    }

    private static void ValidateReleaseRuntimeBlock(
        ProviderPackage package,
        RuntimeParameterBlock block,
        PackageValidationResult result)
    {
        if (!RuntimeParameterSchemaRegistry.TryGet(block.Category, out var schema))
        {
            AddError(result, "MRBDB093", $"Runtime category '{block.Category}' has no release schema.");
            return;
        }

        var actual = EnumerateRuntimeFields(block).ToArray();
        foreach (var field in schema.Fields.Where(field => field.Required))
        {
            if (!actual.Any(value => value.Kind == field.Kind && value.Name.Equals(field.Name, StringComparison.OrdinalIgnoreCase)))
            {
                AddError(result, "MRBDB094", $"Complete runtime block '{block.Id}' is missing required {field.Kind} '{field.Name}'.");
            }
        }

        foreach (var field in actual)
        {
            var expected = schema.Fields.FirstOrDefault(candidate =>
                candidate.Kind == field.Kind && candidate.Name.Equals(field.Name, StringComparison.OrdinalIgnoreCase));
            if (expected is null)
            {
                AddError(result, "MRBDB095", $"Complete runtime block '{block.Id}' contains unsupported {field.Kind} '{field.Name}'.");
                continue;
            }

            if (field.Table is not null &&
                (expected.Rows.HasValue && field.Table.Rows != expected.Rows.Value ||
                 expected.Columns.HasValue && field.Table.Columns != expected.Columns.Value))
            {
                AddError(result, "MRBDB096", $"Runtime table '{block.Id}.{field.Name}' is {field.Table.Rows}x{field.Table.Columns}; schema requires {(expected.Rows?.ToString() ?? "one or more")}x{(expected.Columns?.ToString() ?? "one or more")}.");
            }
        }

        ValidateRuntimeSemantics(block, result);
    }

    private static IEnumerable<(RuntimeParameterValueKind Kind, string Name, RuntimeNumericTable? Table)> EnumerateRuntimeFields(
        RuntimeParameterBlock block)
    {
        foreach (var value in block.Numbers) yield return (RuntimeParameterValueKind.Number, value.Name, null);
        foreach (var value in block.Integers) yield return (RuntimeParameterValueKind.Integer, value.Name, null);
        foreach (var value in block.Booleans) yield return (RuntimeParameterValueKind.Boolean, value.Name, null);
        foreach (var value in block.Text) yield return (RuntimeParameterValueKind.Text, value.Name, null);
        foreach (var value in block.Tables) yield return (RuntimeParameterValueKind.Table, value.Name, value);
    }

    private static void ValidateRuntimeSemantics(RuntimeParameterBlock block, PackageValidationResult result)
    {
        double? Number(string name) => block.Numbers.FirstOrDefault(value =>
            value.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
        switch (block.Category)
        {
            case RuntimeParameterCategory.ServerScalars:
                if (Number("base_to_hit") is not (> 0 and <= 1.5))
                    AddError(result, "MRBDB097", "Runtime base_to_hit must be greater than zero and no greater than 1.5.");
                break;
            case RuntimeParameterCategory.MovementAndPerception:
                if (block.Numbers.Any(value => value.Value <= 0) ||
                    !GreaterOrEqual(Number("max_fly_speed"), Number("base_fly_speed")) ||
                    !GreaterOrEqual(Number("max_jump_speed"), Number("base_jump_speed")) ||
                    !GreaterOrEqual(Number("max_jump_height"), Number("base_jump_height")) ||
                    !GreaterOrEqual(Number("max_run_speed"), Number("base_run_speed")) ||
                    !GreaterOrEqual(Number("max_max_fly_speed"), Number("max_fly_speed")) ||
                    !GreaterOrEqual(Number("max_max_jump_speed"), Number("max_jump_speed")) ||
                    !GreaterOrEqual(Number("max_max_run_speed"), Number("max_run_speed")))
                    AddError(result, "MRBDB098", "Movement runtime values must be positive and each cap must be no lower than its corresponding base/lower cap.");
                break;
            case RuntimeParameterCategory.CombatLevelBounds:
                var levelMods = block.Tables.FirstOrDefault(table =>
                    table.Name.Equals("player_to_hit_level_mod", StringComparison.OrdinalIgnoreCase));
                if (Number("pvp_to_hit_mod") is not (>= -1 and <= 1) ||
                    Number("pvp_elusivity_mod") is not (>= -1 and <= 1) ||
                    levelMods is null || levelMods.Rows != 1 || levelMods.Columns < 1 ||
                    levelMods.Values.Any(value => value is < -1 or > 1))
                    AddError(result, "MRBDB125", "Combat level modifiers contain an invalid PvP scalar or player level ToHit row.");
                break;
            case RuntimeParameterCategory.CombatModifierTables:
                ValidateCombatModifierTables(block, result);
                break;
            case RuntimeParameterCategory.EnhancementDiversification:
                var thresholds = block.Tables.FirstOrDefault(table => table.Name.Equals("thresholds", StringComparison.OrdinalIgnoreCase));
                if (thresholds is not null && Enumerable.Range(0, thresholds.Rows).Any(row =>
                        !IsStrictlyIncreasing(thresholds.Values.Skip(row * thresholds.Columns).Take(thresholds.Columns)) ||
                        thresholds.Values.Skip(row * thresholds.Columns).Take(thresholds.Columns).Any(value => value is <= 0 or > 5)))
                    AddError(result, "MRBDB100", "Each ED threshold row must contain three strictly increasing positive values no greater than 5.");
                break;
            case RuntimeParameterCategory.EnhancementEffectiveness:
                foreach (var table in block.Tables)
                {
                    var allowsPreIoZeros = table.Name.Equals("mult_io", StringComparison.OrdinalIgnoreCase);
                    if (table.Values.Any(value => value < 0 || value > 10 || !allowsPreIoZeros && value == 0))
                    {
                        AddError(result, "MRBDB101", $"Enhancement effectiveness table '{table.Name}' contains a multiplier outside its valid range.");
                    }
                    if (allowsPreIoZeros && (table.Rows < 10 ||
                        Enumerable.Range(0, Math.Min(9, table.Rows)).Any(row =>
                            Enumerable.Range(0, table.Columns).Any(column => table.Values[row * table.Columns + column] != 0)) ||
                        Enumerable.Range(9, table.Rows - 9).Any(row =>
                            Enumerable.Range(0, table.Columns).Any(column => table.Values[row * table.Columns + column] <= 0))))
                    {
                        AddError(result, "MRBDB101", "The IO effectiveness table must be zero below enhancement level 10 and positive from level 10 onward.");
                    }
                }
                break;
            case RuntimeParameterCategory.EnhancementExemplarScaling:
                var exemplar = block.Tables.FirstOrDefault(table => table.Name.Equals("combat_levels", StringComparison.OrdinalIgnoreCase));
                if (exemplar is not null && (exemplar.Rows <= 0 || !IsStrictlyIncreasing(
                        Enumerable.Range(0, exemplar.Rows).Select(row => exemplar.Values[row * exemplar.Columns]))))
                    AddError(result, "MRBDB102", "Exemplar combat-level rows must be non-empty and strictly ordered by level.");
                break;
            case RuntimeParameterCategory.EnhancementGrades:
                var grades = block.Text.FirstOrDefault(value => value.Name.Equals("grades", StringComparison.OrdinalIgnoreCase))?.Values;
                if (grades is null || !grades.SequenceEqual(new[] { "TO", "DO", "SO" }, StringComparer.OrdinalIgnoreCase))
                    AddError(result, "MRBDB113", "Enhancement grades must be the provider-backed TO, DO, and SO codes in runtime index order.");
                break;
            case RuntimeParameterCategory.EnhancementSpecialTypes:
                var specialTypes = block.Text.FirstOrDefault(value => value.Name.Equals("special_types", StringComparison.OrdinalIgnoreCase))?.Values ?? [];
                var knownSpecialTypes = new HashSet<string>(
                    new[] { "Hamidon", "Hydra", "Titan", "DSync", "Synthetic", "Yin" },
                    StringComparer.OrdinalIgnoreCase);
                if (specialTypes.Count == 0 || specialTypes.Any(value => !knownSpecialTypes.Contains(value)))
                    AddError(result, "MRBDB114", "Special enhancement types contain an unknown or empty provider type code.");
                break;
            case RuntimeParameterCategory.IncarnateBranches:
                long? Integer(string name) => block.Integers.FirstOrDefault(value =>
                    value.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
                var noShifts = Integer("no_shifts_max_enemy_relative_level");
                var alphaEligible = Integer("alpha_eligible_max_enemy_relative_level");
                var incarnate = Integer("incarnate_max_enemy_relative_level");
                if (noShifts.HasValue || alphaEligible.HasValue || incarnate.HasValue)
                {
                    if (noShifts is not (>= 0 and <= 8) || alphaEligible is not (>= 0 and <= 8) ||
                        incarnate is not (>= 0 and <= 8) || noShifts > alphaEligible || alphaEligible > incarnate)
                        AddError(result, "MRBDB126", "Incarnate encounter ceilings must provide three ordered relative levels between 0 and 8.");
                }
                break;
        }
    }

    private static bool GreaterOrEqual(double? left, double? right) => left.HasValue && right.HasValue && left >= right;

    private static bool IsStrictlyIncreasing(IEnumerable<double> values)
    {
        using var enumerator = values.GetEnumerator();
        if (!enumerator.MoveNext()) return false;
        var previous = enumerator.Current;
        while (enumerator.MoveNext())
        {
            if (enumerator.Current <= previous) return false;
            previous = enumerator.Current;
        }
        return true;
    }

    private static void ValidateNamedValues(
        IEnumerable<string> names,
        string blockId,
        string valueKind,
        PackageValidationResult result)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name) || !seen.Add(name))
            {
                AddError(result, "MRBDB070", $"Runtime parameter block '{blockId}' contains an empty or duplicate {valueKind} name '{name}'.");
            }
        }
    }

    private static bool HasExpectedRuntimePayload(RuntimeParameterBlock block) => block.Category switch
    {
        RuntimeParameterCategory.ServerScalars => block.Numbers.Count > 0 || block.Integers.Count > 0 || block.Booleans.Count > 0,
        RuntimeParameterCategory.MovementAndPerception => block.Numbers.Count > 0 || block.Tables.Count > 0,
        RuntimeParameterCategory.CombatLevelBounds => block.Numbers.Count > 0 && block.Tables.Count > 0,
        RuntimeParameterCategory.CombatModifierTables => block.Tables.Count > 0,
        RuntimeParameterCategory.EnhancementDiversification => block.Numbers.Count > 0 || block.Tables.Count > 0,
        RuntimeParameterCategory.EnhancementEffectiveness => block.Tables.Count > 0,
        RuntimeParameterCategory.EnhancementExemplarScaling => block.Tables.Count > 0,
        RuntimeParameterCategory.EnhancementGrades or
        RuntimeParameterCategory.EnhancementSpecialTypes or
        RuntimeParameterCategory.EnhancementSetTaxonomy or
        RuntimeParameterCategory.Origins or
        RuntimeParameterCategory.IncarnateBranches => block.Text.Count > 0,
        _ => false
    };

    private static void ValidateStaticPlannerProfile(
        ProviderPackage package,
        PackageValidationResult result)
    {
        var profile = package.StaticPlannerProfile;
        if (!profile.ProfileId.Equals(StaticPlannerProfile.SupportedProfileId, StringComparison.Ordinal))
        {
            AddError(result, "MRBDB118", $"Static planner profile '{profile.ProfileId}' is not recognized.");
            return;
        }

        var appliesProviderCombat = profile.AppliesTargetAccuracyScaling && profile.AppliesTargetMagnitudeScaling &&
                                    profile.AppliesTargetDurationScaling && profile.AppliesTeamSizeCombatBands;
        var appliesNoProviderCombat = !profile.AppliesTargetAccuracyScaling && !profile.AppliesTargetMagnitudeScaling &&
                                      !profile.AppliesTargetDurationScaling && !profile.AppliesTeamSizeCombatBands;
        if (!appliesProviderCombat && !appliesNoProviderCombat)
        {
            AddError(result, "MRBDB119",
                "Static planner combat scaling axes must be enabled or disabled together.");
        }

        if (profile.MinimumEnemyRelativeLevel > profile.MaximumEnemyRelativeLevel ||
            profile.MinimumEnemyRelativeLevel > 0 || profile.MaximumEnemyRelativeLevel < 0)
        {
            AddError(result, "MRBDB120", "The static planner relative-level range is invalid or does not include level zero.");
            return;
        }

        var expectedLevels = Enumerable.Range(
            profile.MinimumEnemyRelativeLevel,
            profile.MaximumEnemyRelativeLevel - profile.MinimumEnemyRelativeLevel + 1).ToArray();
        var actualLevels = profile.RelativeLevelToHitCurve.Select(point => point.RelativeLevel).ToArray();
        if (!actualLevels.SequenceEqual(expectedLevels))
        {
            AddError(result, "MRBDB121",
                "The static planner to-hit curve must contain every relative level exactly once and in ascending order.");
        }

        if (profile.RelativeLevelToHitCurve.Any(point =>
                !double.IsFinite(point.BaseToHit) || point.BaseToHit is < 0 or > 1))
        {
            AddError(result, "MRBDB122", "Static planner to-hit values must be finite values between zero and one.");
        }

        if (appliesNoProviderCombat)
        {
            var supported = StaticPlannerProfile.CreateMidsDefault();
            if (profile.MinimumEnemyRelativeLevel != supported.MinimumEnemyRelativeLevel ||
                profile.MaximumEnemyRelativeLevel != supported.MaximumEnemyRelativeLevel ||
                profile.RelativeLevelToHitCurve.Count != supported.RelativeLevelToHitCurve.Count ||
                profile.RelativeLevelToHitCurve.Zip(supported.RelativeLevelToHitCurve)
                    .Any(pair => pair.First.RelativeLevel != pair.Second.RelativeLevel ||
                                 Math.Abs(pair.First.BaseToHit - pair.Second.BaseToHit) > 1e-12))
            {
                AddError(result, "MRBDB123", $"The schema-{ProviderManifest.CurrentSchemaVersion} legacy package does not contain the supported Mids relative-level curve.");
            }
            if (!profile.Provenance.SourcePath.Equals(StaticPlannerProfile.ProvenanceUri, StringComparison.Ordinal))
                AddError(result, "MRBDB124", "The legacy static planner profile does not identify its Mids planner provenance.");
            return;
        }

        var modifiers = package.RuntimeParameters.Blocks.FirstOrDefault(block =>
            block.Category == RuntimeParameterCategory.CombatModifierTables && block.Complete);
        if (modifiers is null || !IsSha256(profile.Provenance.SourceHash) ||
            !profile.Provenance.SourceHash.Equals(modifiers.Provenance.SourceHash, StringComparison.OrdinalIgnoreCase))
        {
            AddError(result, "MRBDB124", "The provider static planner profile is not tied to its combat-modifier block provenance.");
            return;
        }
        var higher = modifiers.Tables.FirstOrDefault(table => table.Name.Equals("player_higher_to_hit", StringComparison.OrdinalIgnoreCase));
        var lower = modifiers.Tables.FirstOrDefault(table => table.Name.Equals("player_lower_to_hit", StringComparison.OrdinalIgnoreCase));
        if (profile.MinimumEnemyRelativeLevel != -4 || profile.MaximumEnemyRelativeLevel != 8 ||
            higher is null || lower is null || higher.Columns < 9 || lower.Columns < 5 ||
            profile.RelativeLevelToHitCurve.Any(point =>
            {
                var table = point.RelativeLevel > 0 ? higher : lower;
                var expected = Math.Clamp(0.75d + table.Values[Math.Abs(point.RelativeLevel)] - 1d, 0.05d, 0.95d);
                return Math.Abs(point.BaseToHit - expected) > 1e-12;
            }))
        {
            AddError(result, "MRBDB123", "The provider static planner curve does not match its packaged player combat-modifier table.");
        }
    }

    private static void ValidateCombatModifierTables(RuntimeParameterBlock block, PackageValidationResult result)
    {
        RuntimeNumericTable? Table(string name) => block.Tables.FirstOrDefault(table =>
            table.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        var bands = Table("player_team_bands");
        if (bands is null || bands.Columns != 2 || bands.Rows < 1)
        {
            AddError(result, "MRBDB126", "Player combat modifiers require one or more two-column team bands.");
            return;
        }
        var expectedMin = 1;
        for (var row = 0; row < bands.Rows; row++)
        {
            var min = bands.Values[row * 2];
            var max = bands.Values[row * 2 + 1];
            if (min != expectedMin || max < min || max > 8 || min != Math.Truncate(min) || max != Math.Truncate(max))
            {
                AddError(result, "MRBDB126", "Player combat team bands must cover integer sizes 1 through 8 exactly once.");
                return;
            }
            expectedMin = (int)max + 1;
        }
        if (expectedMin != 9)
        {
            AddError(result, "MRBDB126", "Player combat team bands must end at team size 8.");
            return;
        }

        int? columns = null;
        foreach (var owner in new[] { "player", "villain" })
        foreach (var direction in new[] { "higher", "lower" })
        foreach (var metric in new[] { "to_hit", "magnitude", "duration", "accuracy" })
        {
            var table = Table($"{owner}_{direction}_{metric}");
            var expectedRows = owner == "player" ? bands.Rows : 1;
            if (table is null || table.Rows != expectedRows || table.Columns < 9 ||
                table.Values.Any(value => value < 0))
            {
                AddError(result, "MRBDB127", $"Combat table '{owner}_{direction}_{metric}' has invalid dimensions or values.");
                continue;
            }
            columns ??= table.Columns;
            if (table.Columns != columns)
                AddError(result, "MRBDB127", "Combat modifier rows must share one relative-level width.");
        }
    }

    private static void ValidatePlannerState(
        ProviderPackage package,
        IReadOnlyDictionary<string, PackageRecord> index,
        PackageValidationResult result)
    {
        var familyKeys = new HashSet<string>(DataKeyComparer.Instance);
        var ruleKeys = new HashSet<string>(DataKeyComparer.Instance);
        var rulesByFamily = new HashSet<string>(DataKeyComparer.Instance);
        var resolutionKeys = new HashSet<string>(DataKeyComparer.Instance);

        foreach (var family in package.PlannerState.Families)
        {
            if (!DataKey.TryParse(family.FamilyKey, out var familyKey) ||
                !familyKey.Kind.Equals("planner-state-family", StringComparison.OrdinalIgnoreCase) ||
                !familyKeys.Add(familyKey.Value))
            {
                AddError(result, "MRBDB125", $"Planner-state family '{family.FamilyKey}' has an invalid or duplicate stable key.");
            }

            if (string.IsNullOrWhiteSpace(family.DisplayName) || family.ControlRuleKeys.Count == 0)
                AddError(result, "MRBDB126", $"Planner-state family '{family.FamilyKey}' has no display name or controls.");

            foreach (var ruleKey in family.ControlRuleKeys)
            {
                if (!rulesByFamily.Add(ruleKey))
                    AddError(result, "MRBDB127", $"Planner-state control '{ruleKey}' belongs to more than one family.");
            }

            foreach (var powerKey in family.RequiredImportedControlPowerKeys)
            {
                if (!DataKey.TryParse(powerKey, out var parsedPowerKey) ||
                    !parsedPowerKey.Kind.Equals("power", StringComparison.OrdinalIgnoreCase) ||
                    !index.TryGetValue(parsedPowerKey.Value, out var importedControl) ||
                    importedControl.Kind != RecordKind.Power)
                {
                    AddError(result, "MRBDB147",
                        $"Planner-state family '{family.FamilyKey}' requires missing imported control '{powerKey}'.",
                        powerKey);
                }
            }

            foreach (var resolution in family.Resolutions)
            {
                if (!DataKey.TryParse(resolution.ResolutionKey, out var resolutionKey) ||
                    !resolutionKey.Kind.Equals("planner-state-resolution", StringComparison.OrdinalIgnoreCase) ||
                    !resolutionKeys.Add(resolutionKey.Value))
                {
                    AddError(result, "MRBDB155",
                        $"Planner-state resolution '{resolution.ResolutionKey}' has an invalid or duplicate stable key.");
                }

                if (resolution.RequiredControlRuleKeys.Count == 0 || resolution.PayloadPowerKeys.Count == 0)
                {
                    AddError(result, "MRBDB156",
                        $"Planner-state resolution '{resolution.ResolutionKey}' must require controls and resolve at least one payload.");
                }

                foreach (var controlRuleKey in resolution.RequiredControlRuleKeys)
                {
                    if (!family.ControlRuleKeys.Contains(controlRuleKey, DataKeyComparer.Instance))
                    {
                        AddError(result, "MRBDB157",
                            $"Planner-state resolution '{resolution.ResolutionKey}' references control '{controlRuleKey}' outside its family.");
                    }
                }

                ValidateResolutionKeys(resolution.RequiredArchetypeKeys, RecordKind.Archetype, "archetype");
                ValidateResolutionKeys(resolution.RequiredPowersetKeys, RecordKind.Powerset, "powerset");
                ValidateResolutionKeys(resolution.PayloadPowerKeys, RecordKind.Power, "payload power");
                ValidateResolutionKeys(resolution.ResolverPowerKeys, RecordKind.Power, "resolver power");

                void ValidateResolutionKeys(IEnumerable<string> keys, RecordKind kind, string label)
                {
                    foreach (var key in keys)
                    {
                        if (!index.TryGetValue(key, out var record) || record.Kind != kind)
                        {
                            AddError(result, "MRBDB158",
                                $"Planner-state resolution '{resolution.ResolutionKey}' references missing {label} '{key}'.",
                                key);
                        }
                    }
                }
            }

            if (DataKey.TryParse(family.FamilyKey, out var parsedFamilyKey) &&
                parsedFamilyKey.Identity.EndsWith(":staff_perfection", StringComparison.OrdinalIgnoreCase))
            {
                ValidateStaffPlannerFamily(package, family, index, result);
            }
        }

        foreach (var control in package.PlannerState.Controls)
        {
            if (!DataKey.TryParse(control.RuleKey, out var ruleKey) ||
                !ruleKey.Kind.Equals("planner-state", StringComparison.OrdinalIgnoreCase) ||
                !ruleKeys.Add(ruleKey.Value))
                AddError(result, "MRBDB128", $"Planner-state control '{control.RuleKey}' has an invalid or duplicate rule key.");

            if (!DataKey.TryParse(control.PowerKey, out var powerKey) ||
                !powerKey.Kind.Equals("power", StringComparison.OrdinalIgnoreCase) ||
                !index.TryGetValue(powerKey.Value, out var power) || power.Kind != RecordKind.Power)
                AddError(result, "MRBDB129", $"Planner-state control '{control.RuleKey}' targets missing power '{control.PowerKey}'.", control.PowerKey);

            if (control.SourceKind == PlannerStateSourceKind.Unknown ||
                control.Presentation == PlannerStatePresentation.Unspecified ||
                control.Visibility == PlannerStateVisibilityPredicate.Unspecified ||
                string.IsNullOrWhiteSpace(control.Mode))
                AddError(result, "MRBDB130", $"Planner-state control '{control.RuleKey}' has incomplete typed behavior.", control.PowerKey);

            foreach (var key in control.RequiredArchetypeKeys)
            {
                if (!index.TryGetValue(key, out var archetype) || archetype.Kind != RecordKind.Archetype)
                    AddError(result, "MRBDB159", $"Planner-state control '{control.RuleKey}' requires missing archetype '{key}'.", control.PowerKey);
            }

            foreach (var key in control.RequiredPowersetKeys)
            {
                if (!index.TryGetValue(key, out var powerset) || powerset.Kind != RecordKind.Powerset)
                    AddError(result, "MRBDB131", $"Planner-state control '{control.RuleKey}' requires missing powerset '{key}'.", control.PowerKey);
            }

            foreach (var key in control.RequiredPowerKeys.Concat(control.PayloadPowerKeys))
            {
                if (!index.TryGetValue(key, out var dependency) || dependency.Kind != RecordKind.Power)
                    AddError(result, "MRBDB132", $"Planner-state control '{control.RuleKey}' requires missing power '{key}'.", control.PowerKey);
            }
        }

        foreach (var ruleKey in rulesByFamily)
        {
            if (!ruleKeys.Contains(ruleKey))
                AddError(result, "MRBDB133", $"Planner-state family references missing control '{ruleKey}'.");
        }

        foreach (var ruleKey in ruleKeys)
        {
            if (!rulesByFamily.Contains(ruleKey))
                AddError(result, "MRBDB134", $"Planner-state control '{ruleKey}' is not assigned to a family.");
        }

        var metadataKeys = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var metadata in package.PlannerState.Powers)
        {
            if (!DataKey.TryParse(metadata.PowerKey, out var key) ||
                key.Kind != "power" || !metadataKeys.Add(metadata.PowerKey) ||
                !index.TryGetValue(metadata.PowerKey, out var record) || record.Kind != RecordKind.Power)
                AddError(result, "MRBDB234", $"Planner-state metadata has a missing or duplicate power '{metadata.PowerKey}'.", metadata.PowerKey);
            if (metadata.RuntimeBehavior is not ("" or "mode-toggle" or "active-click" or
                    "variable-control" or "assassins-focus" or "combat-meter" or
                    "computed-assassination" or "computed-defiance" or "variable-payload") ||
                metadata.Grid is not ("" or "class" or "powerset" or "hidden" or "power"))
                AddError(result, "MRBDB235", $"Power '{metadata.PowerKey}' has unsupported typed planner behavior or grid.", metadata.PowerKey);
            if (metadata.LevelShiftAmount < 0 ||
                metadata.LevelShiftAmount > 0 && metadata.LevelShiftBranch is not ("Alpha" or "Lore" or "Destiny") ||
                metadata.InherentBehavior is not ("" or "computed-team-context") ||
                metadata.VariableMinimum > metadata.VariableMaximum && metadata.VariableName.Length > 0)
                AddError(result, "MRBDB236", $"Power '{metadata.PowerKey}' has invalid typed planner values.", metadata.PowerKey);
        }

        if (package.PlannerState.Controls.Count > 0 && package.PlannerState.Powers.Count == 0)
            AddError(result, "MRBDB237", "The planner-state typed power metadata is missing; rebuild this provider package.");

        // Full canonical packages carry the reviewed Builder properties. Their
        // typed projection must match exactly. The lightweight installed runtime
        // intentionally carries only source identity stubs in Records.
        if (!ReferenceEquals(package.Records, package.Runtime.MetadataRecords))
        {
            try
            {
                var expected = PlannerStatePowerMetadata.FromReviewedRecords(package.Records);
                var actual = PackageSerialization.Clone(package.PlannerState);
                actual.Canonicalize();
                var expectedBytes = PackageSerialization.Serialize(new PlannerStateSection { Powers = expected });
                var actualBytes = PackageSerialization.Serialize(new PlannerStateSection { Powers = actual.Powers });
                if (!expectedBytes.AsSpan().SequenceEqual(actualBytes))
                    AddError(result, "MRBDB238", "Typed planner-state metadata differs from reviewed source records; rebuild the package.");
            }
            catch (InvalidDataException exception)
            {
                AddError(result, "MRBDB238", exception.Message);
            }
        }
    }

    private static void ValidateStaffPlannerFamily(
        ProviderPackage package,
        PlannerStateFamilyDefinition family,
        IReadOnlyDictionary<string, PackageRecord> index,
        PackageValidationResult result)
    {
        string[] expectedFormNames = ["Form_of_the_Body", "Form_of_the_Mind", "Form_of_the_Soul"];
        var importedForms = family.RequiredImportedControlPowerKeys
            .Where(index.ContainsKey)
            .Select(key => index[key])
            .ToArray();
        if (importedForms.Length == 0 || importedForms.Length % expectedFormNames.Length != 0)
        {
            AddError(result, "MRBDB148",
                $"Staff planner-state family '{family.FamilyKey}' does not declare complete Body/Mind/Soul Form triplets.");
        }

        foreach (var formsBySet in importedForms.GroupBy(record =>
                     string.Join('.', DataKey.Parse(record.Key).Identity.Split('.').SkipLast(1)),
                     StringComparer.OrdinalIgnoreCase))
        {
            var actualNames = formsBySet.Select(record => DataKey.Parse(record.Key).Identity.Split('.').Last())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (formsBySet.Count() != expectedFormNames.Length || expectedFormNames.Any(name => !actualNames.Contains(name)))
            {
                AddError(result, "MRBDB149",
                    $"Staff powerset '{formsBySet.Key}' does not provide exactly one Body, Mind, and Soul Form.");
            }

            var staffMastery = $"{formsBySet.Key}.Staff_Mastery";
            foreach (var form in formsBySet)
            {
                var type = PropertyString(form, "type");
                var requires = PropertyString(form, "requires");
                var autoIssue = Property(form, "auto_issue") is { Kind: DataValueKind.Boolean, BooleanValue: true };
                var ammoGroup = Property(form, "group_membership") is { Kind: DataValueKind.List } groups &&
                                groups.Items.Any(value => value.Kind == DataValueKind.String &&
                                    value.StringValue.Equals("Ammo_Group", StringComparison.OrdinalIgnoreCase));
                if (!type.Equals("Toggle", StringComparison.OrdinalIgnoreCase) || !autoIssue ||
                    !requires.Equals(staffMastery, StringComparison.OrdinalIgnoreCase) || !ammoGroup)
                {
                    AddError(result, "MRBDB150",
                        $"Staff Form '{form.Key}' must be an auto-issued Toggle requiring '{staffMastery}' and using Ammo_Group.",
                        form.Key);
                }

                var projections = package.Projections.Where(projection =>
                    DataKeyComparer.Instance.Equals(projection.PowerKey, form.Key)).ToArray();
                if (projections.Length != 1 || projections[0].Selectable ||
                    projections[0].Surface != PlannerSurface.Inherent)
                {
                    AddError(result, "MRBDB151",
                        $"Staff Form '{form.Key}' must have exactly one non-selectable Inherent projection.",
                        form.Key);
                }

                var ownAxis = form.InternalName.EndsWith("Body", StringComparison.OrdinalIgnoreCase) ? "Body" :
                    form.InternalName.EndsWith("Mind", StringComparison.OrdinalIgnoreCase) ? "Mind" : "Soul";
                var references = form.References.Select(reference => reference.TargetKey)
                    .ToHashSet(DataKeyComparer.Instance);
                foreach (var foreignPayload in new[] { "Body", "Mind", "Soul" }
                             .Where(axis => !axis.Equals(ownAxis, StringComparison.OrdinalIgnoreCase))
                             .SelectMany(axis => Enumerable.Range(1, 3).Select(level =>
                                 new DataKey("power", $"Temporary_Powers.Temporary_Powers.Perfection_of_{axis}_Level_{level}").Value)))
                {
                    if (!references.Contains(foreignPayload))
                    {
                        AddError(result, "MRBDB152",
                            $"Staff Form '{form.Key}' is missing its provider payload relationship to '{foreignPayload}'.",
                            form.Key);
                    }
                }
            }
        }

        var controls = package.PlannerState.Controls
            .Where(control => family.ControlRuleKeys.Contains(control.RuleKey, DataKeyComparer.Instance))
            .ToArray();
        var perfectionControls = controls.Where(control =>
            DataKey.Parse(control.PowerKey).Identity.Contains(".Perfection_Level_", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (perfectionControls.Length != 3 || perfectionControls.Any(control =>
                !DataKey.TryParse(control.MutexGroupKey, out var mutexKey) ||
                !mutexKey.Identity.Equals("Planner.StaffPerfectionLevel", StringComparison.OrdinalIgnoreCase) ||
                control.RequiredPowerKeys.Count == 0 || control.PayloadPowerKeys.Count != 0))
        {
            AddError(result, "MRBDB153",
                $"Staff planner-state family '{family.FamilyKey}' must contain three mutually exclusive Perfection controls with Staff Mastery prerequisites and no hard-coded payload mapping.");
        }

        var expectedPayloads = new[] { "Body", "Mind", "Soul" }
            .SelectMany(axis => Enumerable.Range(1, 3).Select(level =>
                new DataKey("power", $"Temporary_Powers.Temporary_Powers.Perfection_of_{axis}_Level_{level}").Value))
            .ToHashSet(DataKeyComparer.Instance);
        var actualPayloads = family.Resolutions.SelectMany(resolution => resolution.PayloadPowerKeys)
            .ToHashSet(DataKeyComparer.Instance);
        if (!actualPayloads.SetEquals(expectedPayloads))
        {
            AddError(result, "MRBDB154",
                $"Staff planner-state family '{family.FamilyKey}' does not reference exactly the nine Body/Mind/Soul payload powers.");
        }

        var resolverKey = new DataKey("power", "Redirects.Staff_Melee.Perfection_Level").Value;
        if (family.Resolutions.Count == 0 || family.Resolutions.Any(resolution =>
                !resolution.ResolverPowerKeys.Contains(resolverKey, DataKeyComparer.Instance) ||
                resolution.RequiredControlRuleKeys.Count is < 1 or > 2 ||
                resolution.PayloadPowerKeys.Count != 1))
        {
            AddError(result, "MRBDB159",
                $"Staff planner-state family '{family.FamilyKey}' must resolve each static state through the imported Perfection resolver to exactly one payload.");
        }

        var importedFormRuleKeys = controls
            .Where(control => family.RequiredImportedControlPowerKeys.Contains(control.PowerKey, DataKeyComparer.Instance))
            .Select(control => control.RuleKey)
            .ToHashSet(DataKeyComparer.Instance);
        if (importedFormRuleKeys.Count != family.RequiredImportedControlPowerKeys.Count)
        {
            AddError(result, "MRBDB160",
                $"Staff planner-state family '{family.FamilyKey}' must expose every imported Staff Form as a typed planner control.");
        }

        static DataValue? Property(PackageRecord record, string name) => record.Properties
            .FirstOrDefault(property => property.Name.Equals(name, StringComparison.Ordinal))?.Value;

        static string PropertyString(PackageRecord record, string name) =>
            Property(record, name) is { Kind: DataValueKind.String } value ? value.StringValue : string.Empty;
    }

    private static void ValidateLegacyCompatibility(
        ProviderPackage package,
        IReadOnlyDictionary<string, PackageRecord> index,
        PackageValidationOptions options,
        PackageValidationResult result)
    {
        var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in package.LegacyCompatibility.Entries)
        {
            if (entry.Kind == LegacyRecordKind.Unknown || !Enum.IsDefined(entry.Kind) || !Enum.IsDefined(entry.Status) ||
                !Enum.IsDefined(entry.Applicability) ||
                !Enum.IsDefined(entry.ResolutionMethod))
                AddError(result, "MRBDB029", "A legacy compatibility entry has no record kind.");
            if (!identities.Add(entry.Identity))
                AddError(result, "MRBDB030", $"Duplicate legacy compatibility identity '{entry.Identity}'.");

            if (entry.Status == LegacyResolutionStatus.Resolved)
            {
                if (!DataKey.TryParse(entry.TargetDataKey, out _) || !index.ContainsKey(entry.TargetDataKey))
                    AddError(result, "MRBDB031", $"Resolved legacy entry '{entry.Identity}' targets missing record '{entry.TargetDataKey}'.", entry.TargetDataKey);
                if (options.Profile == PackageValidationProfile.Release && entry.ResolutionMethod == LegacyResolutionMethod.None)
                    AddError(result, "MRBDB060", $"Resolved legacy entry '{entry.Identity}' has no deterministic resolution method.", entry.TargetDataKey);
            }
            else if (!string.IsNullOrWhiteSpace(entry.TargetDataKey))
            {
                AddError(result, "MRBDB032", $"Unresolved legacy entry '{entry.Identity}' must not contain a target key.", entry.TargetDataKey);
            }

            if (entry.Status == LegacyResolutionStatus.IntentionallyUnmapped && string.IsNullOrWhiteSpace(entry.Reason))
                AddError(result, "MRBDB033", $"Intentionally unmapped legacy entry '{entry.Identity}' requires a reason.");
            if (entry.Status == LegacyResolutionStatus.NotApplicable &&
                (entry.Applicability != LegacyCompatibilityApplicability.DependencyOnlyNotSerialized ||
                 string.IsNullOrWhiteSpace(entry.ApplicabilityEvidence) ||
                 string.IsNullOrWhiteSpace(entry.Reason)))
                AddError(result, "MRBDB135", $"Not-applicable legacy entry '{entry.Identity}' requires dependency-only applicability evidence and a reason.");
            if (entry.Applicability == LegacyCompatibilityApplicability.DependencyOnlyNotSerialized &&
                entry.Status != LegacyResolutionStatus.NotApplicable)
                AddError(result, "MRBDB136", $"Dependency-only legacy entry '{entry.Identity}' must be marked NotApplicable.");
        }

        if (package.Manifest.Provider != ProviderId.Homecoming && package.LegacyCompatibility.Entries.Any(entry =>
                entry.ResolutionMethod != LegacyResolutionMethod.ProviderBuildTranslation))
            AddError(result, "MRBDB034", $"{package.Manifest.Provider} may contain provider build translations, but must not contain the Homecoming LegacyLoadMap snapshot.");
        if (options.Profile == PackageValidationProfile.Release && package.Manifest.Provider == ProviderId.Homecoming &&
            package.LegacyCompatibility.Entries.Count == 0)
            AddError(result, "MRBDB062", "A Homecoming release package must contain its reviewed legacy compatibility section.");

        var scoped = package.LegacyCompatibility.ScopedTranslations;
        if (scoped.ContractVersion != ScopedBuildTranslationSection.CurrentContractVersion)
            AddError(result, "MRBDB151", $"Scoped build translation contract {scoped.ContractVersion} is unsupported.");
        var scopedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scopedReferences = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in scoped.Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.RuleId) || !scopedIds.Add(rule.RuleId))
                AddError(result, "MRBDB152", $"Duplicate or empty scoped translation ID '{rule.RuleId}'.");
            var sourceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in new[] { new ScopedBuildTranslationSource
                         { SourceId = rule.SourceId, SourceHash = rule.SourceHash, DatabaseVersion = rule.DatabaseVersion } }
                         .Concat(rule.CoveredSources))
            {
                if (string.IsNullOrWhiteSpace(source.SourceId) || !sourceIds.Add(source.SourceId) ||
                    !IsSha256(source.SourceHash) || string.IsNullOrWhiteSpace(source.DatabaseVersion))
                    AddError(result, "MRBDB159", $"Scoped translation '{rule.RuleId}' has duplicate or invalid covered-source evidence.");
                var reference = $"{source.SourceId}|{rule.Kind}|{rule.ReferenceType}|{rule.StaticIndex}|{rule.LegacyUid}|{rule.LegacyDisplayName}|{rule.SavedReference}|{rule.SavedContext}";
                if (!scopedReferences.Add(reference))
                    AddError(result, "MRBDB153", $"Overlapping scoped build translations for '{reference}'.");
            }
            if (string.IsNullOrWhiteSpace(rule.SourceId) || !IsSha256(rule.SourceHash) ||
                string.IsNullOrWhiteSpace(rule.DatabaseVersion) || string.IsNullOrWhiteSpace(rule.Evidence) ||
                string.IsNullOrWhiteSpace(rule.Reason) || rule.Kind is not (LegacyRecordKind.Power or LegacyRecordKind.Enhancement))
                AddError(result, "MRBDB154", $"Scoped translation '{rule.RuleId}' lacks valid source evidence or kind.");
            if (rule.ReferenceType is not ("Index" or "Uid" or "Display") ||
                (rule.ReferenceType == "Display" && (rule.Kind != LegacyRecordKind.Enhancement ||
                    string.IsNullOrWhiteSpace(rule.LegacyDisplayName) || string.IsNullOrWhiteSpace(rule.SavedReference))) ||
                (rule.ReferenceType == "Index" && rule.StaticIndex is null or < 0) ||
                (rule.ReferenceType != "Index" && rule.StaticIndex.HasValue) ||
                (rule.ReferenceType != "Display" && string.IsNullOrWhiteSpace(rule.LegacyUid)))
                AddError(result, "MRBDB155", $"Scoped translation '{rule.RuleId}' has an invalid historical reference.");
            if (rule.IntentionallyRetired == !string.IsNullOrWhiteSpace(rule.TargetDataKey))
                AddError(result, "MRBDB156", $"Scoped translation '{rule.RuleId}' must choose a target or intentional retirement.");
            if (!rule.IntentionallyRetired)
            {
                if (!index.TryGetValue(rule.TargetDataKey, out var target) ||
                    (rule.Kind == LegacyRecordKind.Power && target?.Kind != RecordKind.Power) ||
                    (rule.Kind == LegacyRecordKind.Enhancement && target?.Kind != RecordKind.Enhancement))
                    AddError(result, "MRBDB157", $"Scoped translation '{rule.RuleId}' targets a missing or wrong-kind record.", rule.TargetDataKey);
                else if (!ScopedBuildTranslation.ComputeTargetIdentityHash(target).Equals(rule.TargetIdentityHash, StringComparison.OrdinalIgnoreCase))
                    AddError(result, "MRBDB158", $"Scoped translation '{rule.RuleId}' is stale: its target identity changed.", rule.TargetDataKey);
            }
        }

        ValidateHistoricalCompatibilityEpochs(package, result);
    }

    private static void ValidateHistoricalCompatibilityEpochs(
        ProviderPackage package,
        PackageValidationResult result)
    {
        HistoricalEpochBundleData bundle;
        try
        {
            bundle = package.LegacyCompatibility.GetHistoricalEpochBundle();
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            AddError(result, "MRBDB137", $"The historical character-build index catalog is unreadable: {ex.Message}");
            return;
        }
        var epochs = bundle.Epochs;
        if (bundle.Provider != ProviderId.Unknown && bundle.Provider != package.Manifest.Provider)
            AddError(result, "MRBDB146",
                $"The embedded historical index catalog is for {bundle.Provider}, not {package.Manifest.Provider}.");
        if (package.Manifest.Provider is ProviderId.Homecoming or ProviderId.Rebirth && epochs.Count == 0)
        {
            AddError(result, "MRBDB137",
                $"The {package.Manifest.Provider} package is missing its historical character-build index layouts.");
            return;
        }

        var epochIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var epoch in epochs)
        {
            if (string.IsNullOrWhiteSpace(epoch.EpochId) || !epochIds.Add(epoch.EpochId))
                AddError(result, "MRBDB138", $"Historical compatibility epoch ID '{epoch.EpochId}' is empty or duplicated.");
            if (!HistoricalVersion.TryParse(epoch.SortVersion, out _))
                AddError(result, "MRBDB139", $"Historical compatibility epoch '{epoch.EpochId}' has invalid sort version '{epoch.SortVersion}'.");
            if (epoch.BuildVersions.Count == 0 || epoch.BuildVersions.Any(version => !HistoricalVersion.TryParse(version, out _)))
                AddError(result, "MRBDB140", $"Historical compatibility epoch '{epoch.EpochId}' has no valid build-version aliases.");
            if (!IsSha256(epoch.PowerLayoutDigest) || !IsSha256(epoch.EnhancementLayoutDigest))
                AddError(result, "MRBDB141", $"Historical compatibility epoch '{epoch.EpochId}' has an invalid layout digest.");
            if (epoch.Powers.Count == 0 || epoch.Enhancements.Count == 0)
                AddError(result, "MRBDB142", $"Historical compatibility epoch '{epoch.EpochId}' has an empty power or enhancement layout.");

            ValidateHistoricalIdentities(epoch, LegacyRecordKind.Power, epoch.Powers, result);
            ValidateHistoricalIdentities(epoch, LegacyRecordKind.Enhancement, epoch.Enhancements, result);
            foreach (var evidence in epoch.Evidence)
            {
                if (!HistoricalVersion.TryParse(evidence.BuildVersion, out _) ||
                    !IsSha256(evidence.I12Sha256) || !IsSha256(evidence.EnhDbSha256))
                {
                    AddError(result, "MRBDB143",
                        $"Historical compatibility epoch '{epoch.EpochId}' contains invalid source evidence.");
                }
            }
        }

        if (package.Manifest.Provider == ProviderId.Homecoming && epochs.Count(epoch => epoch.CoversEarlierVersions) != 1)
            AddError(result, "MRBDB144",
                "Homecoming historical compatibility requires exactly one conservative pre-1.9.2 baseline epoch.");
    }

    private static void ValidateHistoricalIdentities(
        HistoricalDatabaseEpoch epoch,
        LegacyRecordKind kind,
        IReadOnlyList<HistoricalIndexIdentity> entries,
        PackageValidationResult result)
    {
        var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (entry.StaticIndex < 0 || string.IsNullOrWhiteSpace(entry.LegacyUid) ||
                !identities.Add($"{entry.StaticIndex}|{entry.LegacyUid}"))
            {
                AddError(result, "MRBDB145",
                    $"Historical compatibility epoch '{epoch.EpochId}' has an invalid or duplicate {kind} identity at index {entry.StaticIndex}.");
            }
        }
    }

    private static void ValidateProgression(
        ProviderPackage package,
        IReadOnlyDictionary<string, PackageRecord> index,
        PackageValidationResult result)
    {
        var progression = package.Progression;
        if (progression.CharacterLevels.Count == 0)
        {
            AddError(result, "MRBDB012", "The package has no typed character progression.");
        }

        if (progression.PowerOwnedLevels.Count == 0)
        {
            AddError(result, "MRBDB013", "The package has no typed power-owned slot progression.");
        }

        var maxLevel = progression.CharacterLevels.Select(row => row.Level).DefaultIfEmpty(0).Max();
        if (progression.CharacterLevels.Any(row => row.Level <= 0) ||
            progression.CharacterLevels.Select(row => row.Level).Distinct().Count() != progression.CharacterLevels.Count)
        {
            AddError(result, "MRBDB014", "Character progression levels must be positive and unique.");
        }

        var ruleKeys = new HashSet<string>(DataKeyComparer.Instance);
        var targetLevels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var initialSlots = progression.PowerOwnedLevels
            .Where(row => row.Level <= 1)
            .Sum(row => Math.Max(0, row.FreeEnhancementSlotsOnPower));
        foreach (var grant in progression.FixedPowerSlotGrants)
        {
            if (!DataKey.TryParse(grant.RuleKey, out var ruleKey) ||
                !ruleKey.Kind.Equals("slotgrant", StringComparison.OrdinalIgnoreCase) ||
                !ruleKeys.Add(grant.RuleKey))
            {
                AddError(result, "MRBDB015", $"Fixed-slot rule key '{grant.RuleKey}' is invalid or duplicated.", grant.RuleKey);
            }

            if (!DataKey.TryParse(grant.TargetPowerKey, out var targetKey) ||
                !targetKey.Kind.Equals("power", StringComparison.OrdinalIgnoreCase) ||
                !index.TryGetValue(grant.TargetPowerKey, out var target) ||
                target.Kind != RecordKind.Power)
            {
                AddError(result, "MRBDB016", $"Fixed-slot target '{grant.TargetPowerKey}' is missing or is not a power.", grant.TargetPowerKey);
                continue;
            }

            if (!target.Reachable)
                AddError(result, "MRBDB017", $"Fixed-slot target '{grant.TargetPowerKey}' is not playable-reachable.", grant.TargetPowerKey, target.SourcePath);
            if (!IsSlottable(target))
                AddError(result, "MRBDB025", $"Fixed-slot target '{grant.TargetPowerKey}' is not slottable.", grant.TargetPowerKey, target.SourcePath);
            if (grant.LevelBasis == GrantLevelBasis.Unknown || !Enum.IsDefined(grant.LevelBasis))
                AddError(result, "MRBDB018", $"Fixed-slot rule '{grant.RuleKey}' has no level basis.", grant.RuleKey);
            if (grant.GrantLevels.Count == 0 || grant.GrantLevels.Any(level => level <= 0 || level > maxLevel) ||
                !grant.GrantLevels.SequenceEqual(grant.GrantLevels.OrderBy(level => level)) ||
                grant.GrantLevels.Distinct().Count() != grant.GrantLevels.Count)
                AddError(result, "MRBDB019", $"Fixed-slot rule '{grant.RuleKey}' has invalid grant levels.", grant.RuleKey);
            foreach (var level in grant.GrantLevels)
                if (!targetLevels.Add($"{grant.TargetPowerKey}|{level}"))
                    AddError(result, "MRBDB020", $"More than one fixed-slot rule targets '{grant.TargetPowerKey}' at level {level}.", grant.RuleKey);
            if (string.IsNullOrWhiteSpace(grant.Provenance.SourcePath) || string.IsNullOrWhiteSpace(grant.Provenance.SourceHash) ||
                string.IsNullOrWhiteSpace(grant.Provenance.SourceField) || string.IsNullOrWhiteSpace(grant.Provenance.SemanticReference) ||
                string.IsNullOrWhiteSpace(grant.Provenance.Reason))
                AddError(result, "MRBDB021", $"Fixed-slot rule '{grant.RuleKey}' is missing provenance.", grant.RuleKey);

            var totalFixedForTarget = progression.FixedPowerSlotGrants
                .Where(candidate => DataKeyComparer.Instance.Equals(candidate.TargetPowerKey, grant.TargetPowerKey))
                .Sum(candidate => candidate.GrantLevels.Count);
            var cap = PositiveInteger(target, "max_boosts") ?? 6;
            if (initialSlots + totalFixedForTarget > cap)
                AddError(result, "MRBDB026", $"Initial plus fixed slots exceed the {cap}-slot cap for '{grant.TargetPowerKey}'.", grant.RuleKey, target.SourcePath);
        }

        switch (package.Manifest.Provider)
        {
            case ProviderId.Homecoming or ProviderId.Thunderspy when progression.FixedPowerSlotGrants.Count != 0:
                AddError(result, "MRBDB022", $"{package.Manifest.Provider} must not contain unverified fixed power slot grants.");
                break;
            case ProviderId.Rebirth:
                ValidateRebirthFixedSlots(progression, result);
                break;
        }
    }

    private static bool IsCatalogSurface(PlannerSurface surface) => surface is
        PlannerSurface.Accolade or PlannerSurface.Prestige or PlannerSurface.Temporary or PlannerSurface.DayJob;

    private static bool KeyKindMatches(RecordKind kind, string keyKind)
    {
        var expected = kind switch
        {
            RecordKind.Archetype => new[] { "archetype" },
            RecordKind.ClassTable => ["class-table"],
            RecordKind.Powerset => ["powerset"],
            RecordKind.Power => ["power"],
            RecordKind.Effect => ["effect"],
            RecordKind.Entity => ["entity"],
            RecordKind.Enhancement => ["enhancement"],
            RecordKind.EnhancementSet => ["enhancement-set"],
            RecordKind.Recipe => ["recipe"],
            RecordKind.Salvage => ["salvage"],
            RecordKind.Progression => ["progression", "metadata"],
            RecordKind.CalculationRule => ["calculation-rule", "metadata"],
            RecordKind.Origin => ["origin"],
            RecordKind.EnhancementClass => ["enhancement-class"],
            RecordKind.GroupMembership => ["mutex-group", "group-membership"],
            RecordKind.RechargeGroup => ["recharge-group"],
            RecordKind.SetBonus => ["set-bonus"],
            RecordKind.Projection => ["projection"],
            RecordKind.Alias => ["alias"],
            RecordKind.LegacyMap => ["legacy-map"],
            RecordKind.Metadata => ["metadata", "tag", "entity_tag", "entity-tag"],
            _ => []
        };
        return expected.Contains(keyKind, StringComparer.OrdinalIgnoreCase);
    }

    private static void ValidateStatistics(
        ProviderPackage package,
        PackageValidationOptions options,
        PackageValidationResult result)
    {
        var statistics = package.Manifest.Statistics
            .Where(statistic => !string.IsNullOrWhiteSpace(statistic.Name))
            .GroupBy(statistic => statistic.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Value, StringComparer.OrdinalIgnoreCase);
        foreach (var statistic in package.Manifest.Statistics.Where(statistic => statistic.Value < 0))
        {
            AddError(result, "MRBDB088", $"Manifest statistic '{statistic.Name}' cannot be negative.");
        }

        var exact = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            ["records"] = package.Records.Count,
            ["player-powers"] = package.Records.Count(record =>
                record.Kind == RecordKind.Power && record.Visibility == RecordVisibility.Selectable),
            ["pet-entities"] = package.Records.Count(record => record.Kind == RecordKind.Entity),
            ["legacy-mappings"] = package.LegacyCompatibility.Entries.Count
        };
        foreach (var (name, expected) in exact)
        {
            if (statistics.TryGetValue(name, out var actual) && actual != expected)
            {
                AddError(result, "MRBDB089", $"Manifest statistic '{name}' is {actual:N0}; package contents require {expected:N0}.");
            }
        }

        if (statistics.TryGetValue("hidden-dependencies", out var hidden) &&
            statistics.TryGetValue("compatibility-only-records", out var compatibilityOnly))
        {
            var hiddenRecords = package.Records.LongCount(record => record.Visibility == RecordVisibility.HiddenDependency);
            if (hidden + compatibilityOnly != hiddenRecords)
            {
                AddError(result, "MRBDB090", $"Hidden dependency ({hidden:N0}) and compatibility-only ({compatibilityOnly:N0}) statistics do not match {hiddenRecords:N0} hidden package records.");
            }
        }

        if (options.Profile != PackageValidationProfile.Release) return;
        foreach (var required in new[]
                 {
                     "records", "player-powers", "hidden-dependencies", "pet-entities", "pruned",
                     "legacy-mappings", "compatibility-only-records"
                 })
        {
            if (!statistics.ContainsKey(required))
            {
                AddError(result, "MRBDB091", $"Release manifest is missing required statistic '{required}'.");
            }
        }
    }

    private static bool IsSemanticVersion(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        System.Text.RegularExpressions.Regex.IsMatch(
            value,
            @"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static bool IsBuilderVersion(string value) => IsSemanticVersion(value);

    private static bool IsSafeEntryPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\') || path.StartsWith('/') || path.EndsWith('/'))
            return false;
        return path.Split('/').All(segment => segment.Length > 0 && segment is not "." and not "..");
    }

    private static bool IsSha256(string value) =>
        value.Length == 64 && value.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');

    private static bool IsSlottable(PackageRecord record)
    {
        var boosts = Property(record, "boosts_allowed");
        if (boosts is { Kind: DataValueKind.List } && boosts.Items.Count > 0)
            return true;
        return PositiveInteger(record, "max_boosts") > 0;
    }

    private static int? PositiveInteger(PackageRecord record, string propertyName)
    {
        var value = Property(record, propertyName);
        if (value == null) return null;
        return value.Kind switch
        {
            DataValueKind.Integer when value.IntegerValue is > 0 and <= int.MaxValue => (int)value.IntegerValue,
            DataValueKind.String when int.TryParse(value.StringValue, out var parsed) && parsed > 0 => parsed,
            _ => null
        };
    }

    private static DataValue? Property(PackageRecord record, string propertyName) =>
        record.Properties.FirstOrDefault(property =>
            property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))?.Value;

    private static void ValidateRebirthFixedSlots(ProviderProgressionSection progression, PackageValidationResult result)
    {
        var expected = new Dictionary<string, int[]>(DataKeyComparer.Instance)
        {
            ["slotgrant:rebirth:Inherent.Fitness.Health"] = [8, 16],
            ["slotgrant:rebirth:Inherent.Fitness.Stamina"] = [12, 22]
        };
        if (progression.FixedPowerSlotGrants.Count != expected.Count)
        {
            AddError(result, "MRBDB023", "Rebirth must contain exactly the reviewed Health and Stamina fixed-slot rules.");
            return;
        }

        foreach (var (key, levels) in expected)
        {
            var grant = progression.FixedPowerSlotGrants.FirstOrDefault(candidate => DataKeyComparer.Instance.Equals(candidate.RuleKey, key));
            if (grant == null || grant.LevelBasis != GrantLevelBasis.CharacterLevel || !grant.GrantLevels.SequenceEqual(levels))
                AddError(result, "MRBDB024", $"Rebirth fixed-slot rule '{key}' does not match its reviewed schedule.", key);
        }
    }

    private static void AddError(PackageValidationResult result, string code, string message, string recordKey = "", string sourcePath = "")
    {
        result.Diagnostics.Add(new PackageDiagnostic
        {
            Severity = DiagnosticSeverity.Error,
            Code = code,
            Message = message,
            RecordKey = recordKey,
            SourcePath = sourcePath
        });
    }
}
