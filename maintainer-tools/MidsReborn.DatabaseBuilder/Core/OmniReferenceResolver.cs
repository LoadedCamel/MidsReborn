using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

internal sealed class OmniReferenceResolver
{
    private readonly StagedProviderGraph _graph;
    private readonly ProviderId _provider;
    private readonly List<BuildDiagnostic> _diagnostics;
    private readonly OmniSourceIndex? _sourceIndex;
    private readonly IReadOnlySet<string> _dependencyOnlyPowersets;
    private readonly Dictionary<RecordKind, Dictionary<string, string>> _identity = [];
    private readonly Dictionary<RecordKind, HashSet<string>> _ambiguous = [];
    private readonly List<UnresolvedReference> _unresolved = [];

    public OmniReferenceResolver(
        StagedProviderGraph graph,
        ProviderId provider,
        List<BuildDiagnostic> diagnostics,
        OmniSourceIndex? sourceIndex = null,
        IReadOnlySet<string>? dependencyOnlyPowersets = null)
    {
        _graph = graph;
        _provider = provider;
        _diagnostics = diagnostics;
        _sourceIndex = sourceIndex;
        _dependencyOnlyPowersets = dependencyOnlyPowersets ?? new HashSet<string>(DataKeyComparer.Instance);
        BuildIdentityIndex();
    }

    public void ResolveAll()
    {
        foreach (var record in _graph.Records)
        {
            record.References.Clear();
            ResolveRecord(record);
        }
    }

    public void Resolve(PackageRecord record)
    {
        record.References.Clear();
        ResolveRecord(record);
    }

    public void ReportUnresolved(IReadOnlySet<string> retained)
    {
        foreach (var unresolved in _unresolved.Where(item => retained.Contains(item.Source.Key)))
        {
            _diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "MRBREF001",
                Title = "Retained mechanical reference cannot be resolved",
                GroupKey = $"reference:unresolved:{unresolved.Relation}",
                Message = $"'{unresolved.Source.Key}' uses {unresolved.Relation} to reference missing {unresolved.TargetKind} '{unresolved.Candidate}'.",
                Provider = _provider,
                RecordKey = unresolved.Source.Key,
                SourcePath = unresolved.Source.SourcePath,
                SourceField = unresolved.Field,
                PlayableReachable = true,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                SuggestedResolution = "Correct the export reference or add a guarded planner rule."
            });
        }
    }

    private void BuildIdentityIndex()
    {
        foreach (var record in _graph.Records)
        {
            AddIdentity(record.Kind, record.Key, record.Key);
            if (DataKey.TryParse(record.Key, out var key))
            {
                AddIdentity(record.Kind, key.Identity, record.Key);
            }

            AddIdentity(record.Kind, record.InternalName, record.Key);
            foreach (var propertyName in new[] { "full_name", "display_fullname", "canonical_id", "record_id", "internal_name", "storage_key", "name" })
            {
                if (record.TryGetProperty(propertyName, out var property))
                {
                    AddIdentity(record.Kind, property.StringOrEmpty(), record.Key);
                }
            }
        }
    }

    private void AddIdentity(RecordKind kind, string value, string key)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (!_identity.TryGetValue(kind, out var index))
        {
            index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _identity.Add(kind, index);
            _ambiguous.Add(kind, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        }

        if (index.TryGetValue(value, out var existing) && !DataKeyComparer.Instance.Equals(existing, key))
        {
            _ambiguous[kind].Add(value);
            return;
        }

        index[value] = key;
    }

    private void ResolveRecord(PackageRecord record)
    {
        switch (record.Kind)
        {
            case RecordKind.Archetype:
                // Nonplayable classes retained for a summon contribute their
                // attribute vectors. Their unrelated selection tree is not a
                // source of that entity's powers; entity-power links are.
                if (record.Playable)
                {
                    AddFieldReferences(record, RecordKind.Powerset, "archetype-powerset", true,
                        "primary_powersets", "secondary_powersets", "epic_powersets", "powersets");
                    AddFieldReferences(record, RecordKind.Metadata, "archetype-power-category", true, "power_pool_category");
                }
                AddDomainClassTableReference(record, "archetypes", "internal_name", "archetype-class-table");
                break;
            case RecordKind.Powerset:
                AddFieldReferences(record, RecordKind.Power, "powerset-power", true, "power_names");
                break;
            case RecordKind.Power:
                // The owning powerset is presentation/containment metadata. Some
                // source powers retained solely for mechanics or legacy loading
                // legitimately name a client powerset that was not exported. A
                // selectable projection still has to target a retained container,
                // but a hidden canonical power does not require one to calculate.
                AddFieldReferences(record, RecordKind.Powerset, "powerset", false, "powerset");
                AddFieldReferences(record, RecordKind.Power, "chain-power", false, "chain_into_power_name");
                AddFieldReferences(record, RecordKind.GroupMembership, "mutex-group", false, "group_membership", "exclusion_groups");
                AddFieldReferences(record, RecordKind.RechargeGroup, "recharge-group", false, "recharge_groups");
                AddFieldReferences(record, RecordKind.Power, "planner-state-payload", true, "planner_state_payloads");
                ResolveRedirectsAndEffects(record);
                ResolveExpressionPowerReferences(record);
                break;
            case RecordKind.Entity:
                AddFieldReferences(record, RecordKind.Power, "entity-power", false, "power_ids");
                AddDomainClassTableReference(record, "villain_classes", "class_id", "entity-class-table");
                AddFieldReferences(record, RecordKind.Archetype, "entity-archetype", false, "class_id");
                ResolveEntityPowersets(record);
                break;
            case RecordKind.Enhancement:
                AddFieldReferences(record, RecordKind.EnhancementSet, "enhancement-set", false, "enhancement_set");
                AddFieldReferences(record, RecordKind.Recipe, "enhancement-recipe", false, "recipe");
                AddFieldReferences(record, RecordKind.Power, "enhancement-power", false, "power_full_name");
                break;
            case RecordKind.EnhancementSet:
                AddFieldReferences(record, RecordKind.Enhancement, "set-enhancement", false,
                    "boost_lists", "enhancements", "attuned_enhancements", "superior_attuned_enhancements");
                AddResolved(record, RecordKind.SetBonus, record.InternalName, "enhancement-set-bonus", false, "name");
                AddNestedNamedReferences(record, RecordKind.Power, "set-bonus-power", false, "auto_powers", "bonus_power");
                AddFieldReferences(record, RecordKind.Power, "slotting-power", false, "slotting_power_refs");
                break;
            case RecordKind.Recipe:
                AddFieldReferences(record, RecordKind.Enhancement, "recipe-output", false, "enhancement_reward");
                AddFieldReferences(record, RecordKind.Power, "recipe-power", false, "power_reward", "power_required");
                AddNestedNamedReferences(record, RecordKind.Salvage, "recipe-salvage", false, "salvage", "salvage_required");
                break;
            case RecordKind.GroupMembership:
                AddFieldReferences(record, RecordKind.Power, "membership-member", false, "powers");
                break;
            case RecordKind.RechargeGroup:
                AddFieldReferences(record, RecordKind.Power, "recharge-member", false, "powers");
                break;
            case RecordKind.SetBonus:
                AddNestedNamedReferences(record, RecordKind.Power, "set-bonus-power", false, "auto_powers", "bonus_power", "power");
                break;
            case RecordKind.Metadata when record.TryGetProperty("record_type", out var recordType) &&
                                          recordType.StringOrEmpty().Equals("power_category", StringComparison.OrdinalIgnoreCase):
                AddFieldReferences(record, RecordKind.Powerset, "power-category-powerset", true, "powerset_names");
                break;
        }
    }

    private void AddDomainClassTableReference(PackageRecord source, string ownerDomain, string field, string relation)
    {
        if (!source.TryGetProperty(field, out var value)) return;
        foreach (var name in value.EnumerateStrings().Where(name => !string.IsNullOrWhiteSpace(name)))
            AddResolved(source, RecordKind.ClassTable, $"{ownerDomain}.{name}", relation, true, field);
    }

    private void ResolveRedirectsAndEffects(PackageRecord record)
    {
        if (record.TryGetProperty("redirect", out var redirects))
        {
            foreach (var redirect in redirects.Items)
            {
                var name = redirect.FindObjectProperty("name")?.StringOrEmpty() ?? string.Empty;
                AddResolved(record, RecordKind.Power, name, "redirect", false, "redirect.name");
            }
        }

        foreach (var propertyName in new[] { "effects", "activation_effects" })
        {
            if (!record.TryGetProperty(propertyName, out var effects))
            {
                continue;
            }

            ResolveEffectValue(record, effects, propertyName);
        }
    }

    private void ResolveEffectValue(PackageRecord record, DataValue value, string path)
    {
        if (value.Kind == DataValueKind.Object)
        {
            var type = value.FindObjectProperty("type")?.StringOrEmpty() ?? string.Empty;
            var parameterType = value.FindObjectProperty("params")?.FindObjectProperty("type")?.StringOrEmpty() ?? string.Empty;
            var normalizedType = string.IsNullOrWhiteSpace(parameterType) ? type : parameterType;
            var parameters = value.FindObjectProperty("params");
            if (parameters is not null && normalizedType.Equals("EntCreate", StringComparison.OrdinalIgnoreCase))
            {
                AddResolved(record, RecordKind.Entity, parameters.FindObjectProperty("entity_def")?.StringOrEmpty() ?? string.Empty,
                    "summon-entity", true, $"{path}.params.entity_def");
                AddNestedRelationValues(record, parameters, RecordKind.Power, "summon-power-override", true, path, "power_names");
                AddNestedRelationValues(record, parameters, RecordKind.Powerset, "summon-powerset-override", true, path, "powerset_names");
                AddNestedRelationValues(record, parameters, RecordKind.Metadata, "summon-category-constraint", false, path, "category_names");
            }

            if (parameters is not null && normalizedType.Equals("EffectFilter", StringComparison.OrdinalIgnoreCase))
            {
                AddNestedRelationValues(record, parameters, RecordKind.Power, "effect-filter-power", false, path, "power_names");
                AddNestedRelationValues(record, parameters, RecordKind.Powerset, "effect-filter-powerset", false, path, "powerset_names");
                AddNestedRelationValues(record, parameters, RecordKind.Metadata, "effect-filter-category", false, path, "category_names");
            }

            var attributeNames = value.FindObjectProperty("attribs")?.EnumerateStrings()
                .Where(attribute => !string.IsNullOrWhiteSpace(attribute))
                .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            var isBoostedPowerGrant = normalizedType.Equals("GrantBoostedPower", StringComparison.OrdinalIgnoreCase) ||
                                      attributeNames.Contains("Grant_Boosted_Power");
            var isPowerGrant = normalizedType.Equals("GrantPower", StringComparison.OrdinalIgnoreCase) ||
                               isBoostedPowerGrant ||
                               normalizedType.Equals("Power", StringComparison.OrdinalIgnoreCase) &&
                               attributeNames.Any(attribute =>
                                   attribute.Equals("Grant_Power", StringComparison.OrdinalIgnoreCase) ||
                                   attribute.Equals("Grant_Boosted_Power", StringComparison.OrdinalIgnoreCase));
            if (parameters is not null && isPowerGrant)
            {
                foreach (var field in new[] { "power_names", "power", "power_name", "power_full_name" })
                {
                    var candidate = parameters.FindObjectProperty(field);
                    if (candidate is null) continue;
                    foreach (var name in candidate.EnumerateStrings())
                    {
                        AddResolved(
                            record,
                            RecordKind.Power,
                            name,
                            isBoostedPowerGrant ? "grant-boosted-power" : "granted-power",
                            true,
                            $"{path}.params.{field}");
                    }
                }
            }

            var isPowerRevoke = normalizedType.Equals("RevokePower", StringComparison.OrdinalIgnoreCase) ||
                                attributeNames.Contains("Revoke_Power");
            var isPowerExecute = normalizedType.Equals("ExecutePower", StringComparison.OrdinalIgnoreCase) ||
                                 attributeNames.Contains("Execute_Power");
            if (parameters is not null && (isPowerRevoke || isPowerExecute))
            {
                foreach (var field in new[] { "power_names", "power", "power_name", "power_full_name" })
                {
                    var candidate = parameters.FindObjectProperty(field);
                    if (candidate is null) continue;
                    foreach (var name in candidate.EnumerateStrings())
                    {
                        AddResolved(
                            record,
                            RecordKind.Power,
                            name,
                            isPowerRevoke ? "revoked-power" : "executed-power",
                            true,
                            $"{path}.params.{field}");
                    }
                }
            }

            // Params.type=Power is also used by Recharge_Power and similar
            // operations as a selector. A one-segment value is a power category,
            // two segments identify a powerset, and only three segments identify
            // an exact power. These selectors describe which existing powers the
            // effect operates on; they do not grant or retain those powers.
            if (parameters is not null && normalizedType.Equals("Power", StringComparison.OrdinalIgnoreCase) &&
                !isPowerGrant && !isPowerRevoke && !isPowerExecute)
            {
                foreach (var field in new[] { "power_names", "power", "power_name", "power_full_name" })
                {
                    var candidate = parameters.FindObjectProperty(field);
                    if (candidate is null) continue;
                    foreach (var name in candidate.EnumerateStrings().Where(name => !string.IsNullOrWhiteSpace(name)))
                    {
                        var segmentCount = name.Split('.', StringSplitOptions.RemoveEmptyEntries).Length;
                        if (segmentCount >= 3)
                        {
                            // An exact Power selector into a reviewed dependency-only
                            // family is an implementation payload/state helper, not a
                            // broad membership filter. Retain that one target hidden so
                            // the player-facing parent remains mechanically complete;
                            // never traverse the target powerset's sibling placements.
                            var isPayload = IsRedirectPower(name) ||
                                            attributeNames.Contains("Reward_Source_Team") ||
                                            attributeNames.Contains("Clear_Fog") ||
                                            IsDependencyOnlyFamilyPower(name);
                            AddResolved(record, RecordKind.Power, name,
                                isPayload ? "effect-power-payload" : "effect-filter-power",
                                isPayload,
                                $"{path}.params.{field}");
                        }
                        else if (segmentCount == 2)
                            AddResolved(record, RecordKind.Powerset, name, "effect-filter-powerset", false, $"{path}.params.{field}");
                        else
                            AddResolved(record, RecordKind.Metadata, name, "effect-filter-category", false, $"{path}.params.{field}");
                    }
                }
            }

            foreach (var property in value.Properties)
            {
                ResolveEffectValue(record, property.Value, $"{path}.{property.Name}");
            }
        }

        foreach (var item in value.Items)
        {
            ResolveEffectValue(record, item, path);
        }
    }

    private bool IsDependencyOnlyFamilyPower(string powerName)
    {
        var identity = powerName.StartsWith("power:", StringComparison.OrdinalIgnoreCase)
            ? powerName[6..]
            : powerName;
        var segments = identity.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 3) return false;
        var powersetKey = new DataKey("powerset", $"{segments[0]}.{segments[1]}").Value;
        return _dependencyOnlyPowersets.Contains(powersetKey);
    }

    private static bool IsRedirectPower(string powerName)
    {
        var identity = powerName.StartsWith("power:", StringComparison.OrdinalIgnoreCase)
            ? powerName[6..]
            : powerName;
        return identity.StartsWith("Redirects.", StringComparison.OrdinalIgnoreCase) &&
               identity.Split('.', StringSplitOptions.RemoveEmptyEntries).Length >= 3;
    }

    private void AddNestedRelationValues(
        PackageRecord source,
        DataValue container,
        RecordKind targetKind,
        string relation,
        bool required,
        string path,
        string field)
    {
        var value = container.FindObjectProperty(field);
        if (value is null) return;
        foreach (var candidate in value.EnumerateStrings().Where(candidate => !string.IsNullOrWhiteSpace(candidate)))
            AddResolved(source, targetKind, candidate, relation, required, $"{path}.params.{field}");
    }

    private void ResolveExpressionPowerReferences(PackageRecord record)
    {
        foreach (var condition in record.Requirements.Concat(record.Conditions))
        {
            // Reward acquisition evidence is retained for catalog auditing, but
            // it must not seed playable mechanics or pull reward-only powers
            // into dependency closure.
            if (condition.Context.Equals("reward_requires", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var powerReference in OmniExpressionParser.Parse(condition.RawExpression).PowerReferences)
            {
                AddResolved(record, RecordKind.Power, powerReference, "expression-power", false, condition.Context);
            }
        }
    }

    private void ResolveEntityPowersets(PackageRecord record)
    {
        if (!record.TryGetProperty("power_references", out var references))
        {
            return;
        }

        foreach (var item in references.Items)
        {
            var category = item.FindObjectProperty("power_category")?.StringOrEmpty() ?? string.Empty;
            var set = item.FindObjectProperty("power_set")?.StringOrEmpty() ?? string.Empty;
            var power = item.FindObjectProperty("power")?.StringOrEmpty() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(category) || string.IsNullOrWhiteSpace(set))
            {
                continue;
            }

            if (power == "*" || string.IsNullOrWhiteSpace(power))
            {
                AddResolved(record, RecordKind.Powerset, $"{category}.{set}", "entity-powerset", false, "power_references");
            }
            else
            {
                AddResolved(record, RecordKind.Power, $"{category}.{set}.{power}", "entity-power", false, "power_references");
            }
        }
    }

    private void AddFieldReferences(PackageRecord record, RecordKind targetKind, string relation, bool required, params string[] fields)
    {
        foreach (var field in fields)
        {
            if (!record.TryGetProperty(field, out var value))
            {
                continue;
            }

            foreach (var candidate in value.EnumerateStrings())
            {
                AddResolved(record, targetKind, candidate, relation, required, field);
            }
        }
    }

    private void AddNestedNamedReferences(PackageRecord record, RecordKind targetKind, string relation, bool required, params string[] propertyNames)
    {
        foreach (var property in record.Properties)
        {
            AddNestedNamedReferences(record, property.Value, property.Name, targetKind, relation, required, propertyNames);
        }
    }

    private void AddNestedNamedReferences(
        PackageRecord record,
        DataValue value,
        string path,
        RecordKind targetKind,
        string relation,
        bool required,
        IReadOnlyCollection<string> propertyNames)
    {
        foreach (var property in value.Properties)
        {
            var childPath = $"{path}.{property.Name}";
            if (propertyNames.Contains(property.Name, StringComparer.OrdinalIgnoreCase))
            {
                foreach (var candidate in property.Value.EnumerateStrings())
                {
                    AddResolved(record, targetKind, candidate, relation, required, childPath);
                }
            }
            else
            {
                AddNestedNamedReferences(record, property.Value, childPath, targetKind, relation, required, propertyNames);
            }
        }

        foreach (var item in value.Items)
        {
            AddNestedNamedReferences(record, item, path, targetKind, relation, required, propertyNames);
        }
    }

    private void AddResolved(PackageRecord source, RecordKind targetKind, string candidate, string relation, bool required, string field)
    {
        var policy = RelationPolicyRegistry.Get(relation, source.Kind);
        if (policy.TargetKind != targetKind)
        {
            throw new InvalidDataException($"Relation '{relation}' from {source.Kind} was resolved as {targetKind}; policy requires {policy.TargetKind}.");
        }
        required |= policy.Required;
        candidate = NormalizeCandidate(candidate, targetKind);
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return;
        }

        if (TryResolve(targetKind, candidate, out var targetKey))
        {
            if (!source.References.Any(r => StringComparer.OrdinalIgnoreCase.Equals(r.Relation, relation) && DataKeyComparer.Instance.Equals(r.TargetKey, targetKey)))
            {
                source.References.Add(new RecordReference { Relation = relation, TargetKey = targetKey, Required = required });
            }
            return;
        }

        // Optional in the source schema does not mean calculation-optional. An
        // exact redirect, entity power, set-bonus power, expression power, or
        // other traversing mechanical target must resolve whenever its source is
        // retained. Non-traversing membership/filter selectors are deliberately
        // ignored because they may name broad categories outside the package.
        if (required || policy.Role == RelationRole.Mechanical && policy.Traverse)
        {
            _unresolved.Add(new UnresolvedReference(source, targetKind, candidate, relation, field));
        }
    }

    private bool TryResolve(RecordKind kind, string candidate, out string key)
    {
        key = string.Empty;
        if (_identity.TryGetValue(kind, out var index) && !_ambiguous[kind].Contains(candidate))
        {
            if (index.TryGetValue(candidate, out key)) return true;
            var prefixed = kind switch
            {
                RecordKind.Power => $"power:{candidate}",
                RecordKind.Powerset => $"powerset:{candidate}",
                RecordKind.Entity => $"entity:{candidate}",
                RecordKind.EnhancementSet => $"enhancement-set:{candidate}",
                RecordKind.GroupMembership => $"mutex-group:{candidate}",
                RecordKind.RechargeGroup => $"recharge-group:{candidate}",
                _ => candidate
            };
            if (index.TryGetValue(prefixed, out key)) return true;
        }

        // Indexed-but-unmaterialized power, powerset and entity identities are
        // legitimate exact targets. The graph materializer decides whether the
        // typed edge is allowed to load them; the resolver only records the link.
        return _sourceIndex?.TryResolve(kind, candidate, out key) == true;
    }

    private static string NormalizeCandidate(string candidate, RecordKind kind)
    {
        var value = candidate.Trim();
        if (kind == RecordKind.Power && value.StartsWith("power:", StringComparison.OrdinalIgnoreCase))
        {
            value = value[6..];
        }

        if (kind == RecordKind.Entity && value.StartsWith("entity:", StringComparison.OrdinalIgnoreCase))
        {
            value = value[7..];
        }

        return value;
    }

    private sealed record UnresolvedReference(
        PackageRecord Source,
        RecordKind TargetKind,
        string Candidate,
        string Relation,
        string Field);
}
