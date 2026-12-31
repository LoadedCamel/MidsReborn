using System.Text.Json;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Audits the stable top-level Omni export contract plus the nested expression
/// fields that feed advanced requirements and conditions. Normalization retains
/// every raw property; newly observed fields are reported once per record kind.
/// </summary>
internal sealed class OmniSchemaAudit
{
    private static readonly HashSet<string> KnownEffectAspects = new(StringComparer.OrdinalIgnoreCase)
    {
        "Current", "Maximum", "Strength", "Resistance", "Absolute"
    };
    private readonly List<SchemaViolation> _violations = [];
    private readonly Dictionary<(OmniSchemaKind Kind, string Field), SchemaDrift> _drift = [];
    private readonly Dictionary<(OmniSchemaKind Kind, string Field), SchemaDrift> _expressionDrift = [];

    private static readonly IReadOnlyDictionary<OmniSchemaKind, IReadOnlyList<OmniFieldRule>> CriticalOptionalFields =
        new Dictionary<OmniSchemaKind, IReadOnlyList<OmniFieldRule>>
        {
            [OmniSchemaKind.Archetype] =
            [
                Optional("powersets", JsonValueKind.Array),
                Optional("power_pool_category", JsonValueKind.String, JsonValueKind.Null),
                Optional("epic_pool_category", JsonValueKind.String, JsonValueKind.Null),
                Optional("attrib_diminishing_str_outer", JsonValueKind.Array),
                Optional("attrib_diminishing_cur_outer", JsonValueKind.Array),
                Optional("attrib_diminishing_res_outer", JsonValueKind.Array),
                Optional("unresolved_attribute_channels", JsonValueKind.Array)
            ],
            [OmniSchemaKind.Powerset] =
            [
                Optional("requires", JsonValueKind.String, JsonValueKind.Array, JsonValueKind.Null)
            ],
            [OmniSchemaKind.Power] =
            [
                Optional("auto_issue", JsonValueKind.True, JsonValueKind.False),
                Optional("activation_effects", JsonValueKind.Array),
                Optional("redirect", JsonValueKind.Array),
                Optional("boosts_allowed", JsonValueKind.Array),
                Optional("allowed_boostset_cats", JsonValueKind.Array),
                Optional("group_membership", JsonValueKind.Array),
                Optional("recharge_groups", JsonValueKind.Array),
                Optional("modes_required", JsonValueKind.Array),
                Optional("modes_disallowed", JsonValueKind.Array),
                Optional("modes_suspended", JsonValueKind.Array),
                Optional("chain_into_power_name", JsonValueKind.String, JsonValueKind.Null)
            ],
            [OmniSchemaKind.Entity] =
            [
                Optional("power_ids", JsonValueKind.Array)
            ],
            [OmniSchemaKind.Enhancement] =
            [
                Optional("boosts_allowed", JsonValueKind.Array),
                Optional("slot_requires", JsonValueKind.String, JsonValueKind.Array, JsonValueKind.Null)
            ]
        };

    private static readonly HashSet<string> TypedExpressionFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "requires", "activate_requires", "target_requires", "server_tray_requires", "confirm_requires",
        "reward_requires",
        "requires_expression", "jit_requires", "magnitude_expression", "duration_expression",
        "highlight_expression", "chain_effect_expr", "chain_target_expr", "max_targets_expression", "slot_requires"
    };

    // These fields describe acquisition/recipe or display behavior and are kept
    // raw intentionally. They are named here so they cannot be mistaken for an
    // unreviewed calculation expression.
    private static readonly HashSet<string> ReviewedRawExpressionFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "class_requires", "auction_requires", "open_requires", "create_requires",
        "receive_requires", "never_receive_requires", "visible_requires", "display_receive_requires_fail",
        "display_create_requires_fail", "display_open_requires_failed", "raw_display_open_requires_failed"
    };

    public void AuditDocument(string relativePath, JsonElement root)
    {
        var kind = OmniSchemaRegistry.Classify(relativePath);
        if (kind is null) return;

        if (kind == OmniSchemaKind.SetBonus)
        {
            if (root.ValueKind != JsonValueKind.Array)
            {
                AddRootViolation(kind.Value, relativePath, JsonValueKind.Array, root.ValueKind);
                return;
            }

            var index = 0;
            foreach (var item in root.EnumerateArray())
            {
                var itemPath = $"{relativePath}#{index}";
                if (item.ValueKind != JsonValueKind.Object)
                {
                    AddRootViolation(kind.Value, itemPath, JsonValueKind.Object, item.ValueKind);
                }
                else
                {
                    AuditRecord(kind.Value, itemPath, item);
                }
                index++;
            }
            return;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            AddRootViolation(kind.Value, relativePath, JsonValueKind.Object, root.ValueKind);
            return;
        }
        AuditRecord(kind.Value, relativePath, root);
    }

    public IReadOnlyList<BuildDiagnostic> CreateDiagnostics(ProviderId provider)
    {
        var required = _violations
            .OrderBy(violation => violation.Kind)
            .ThenBy(violation => violation.Field, StringComparer.Ordinal)
            .ThenBy(violation => violation.SourcePath, StringComparer.OrdinalIgnoreCase)
            .Select(violation => new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "MRBSCHEMA001",
                Title = "Omni record does not match its required schema",
                GroupKey = $"schema:invalid:{OmniSchemaRegistry.Name(violation.Kind)}:{violation.Field}",
                Message = violation.Message,
                Provider = provider,
                RecordKey = violation.RecordKey,
                SourcePath = violation.SourcePath,
                SourceField = violation.Field,
                ContentCategory = OmniSchemaRegistry.Name(violation.Kind),
                Impact = DiagnosticImpactKind.UnresolvedSourceAssociation,
                SuggestedResolution = "Correct the Omni export contract or update the typed schema after reviewing the provider change."
            });

        var drift = _drift.Values
            .OrderBy(item => item.Kind)
            .ThenBy(item => item.Field, StringComparer.Ordinal)
            .Select(item =>
            {
                var samples = item.SourcePaths.Order(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
                return new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Warning,
                    Code = "MRBSCHEMA002",
                    Title = "Omni contains a new or unmodeled top-level field",
                    GroupKey = $"schema:drift:{OmniSchemaRegistry.Name(item.Kind)}:{item.Field}",
                    Message = $"Top-level field '{item.Field}' appeared on {item.Count:N0} {OmniSchemaRegistry.Name(item.Kind)} record(s) but is not in the reviewed schema. " +
                              $"The raw value is preserved. Sample source(s): {string.Join(", ", samples)}.",
                    Provider = provider,
                    SourcePath = samples.FirstOrDefault() ?? string.Empty,
                    SourceField = item.Field,
                    ContentCategory = OmniSchemaRegistry.Name(item.Kind),
                    Impact = DiagnosticImpactKind.UnresolvedSourceAssociation,
                    SuggestedResolution = "Review the provider field, add typed normalization when it affects Mids, then add it to the reviewed schema."
                };
            });

        var expressionDrift = _expressionDrift.Values
            .OrderBy(item => item.Kind)
            .ThenBy(item => item.Field, StringComparer.Ordinal)
            .Select(item =>
            {
                var samples = item.SourcePaths.Order(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
                return new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Warning,
                    Code = "MRBSCHEMA003",
                    Title = "Omni contains an unmodeled nested expression field",
                    GroupKey = $"schema:expression-drift:{OmniSchemaRegistry.Name(item.Kind)}:{item.Field}",
                    Message = $"Nested expression-like field '{item.Field}' appeared {item.Count:N0} time(s) on {OmniSchemaRegistry.Name(item.Kind)} records but has no reviewed typed normalization. " +
                              $"The raw value is preserved. Sample source(s): {string.Join(", ", samples)}.",
                    Provider = provider,
                    SourcePath = samples.FirstOrDefault() ?? string.Empty,
                    SourceField = item.Field,
                    ContentCategory = OmniSchemaRegistry.Name(item.Kind),
                    Impact = DiagnosticImpactKind.UnresolvedSourceAssociation,
                    SuggestedResolution = "Review the expression semantics and add it to typed advanced requirement/condition normalization."
                };
            });

        return required.Concat(drift).Concat(expressionDrift).ToArray();
    }

    private void AuditRecord(OmniSchemaKind kind, string sourcePath, JsonElement record)
    {
        var schema = OmniSchemaRegistry.Get(kind);
        var recordKey = schema.CreateRecordKey(record);
        foreach (var required in schema.RequiredFields)
        {
            if (!record.TryGetProperty(required.Name, out var value))
            {
                _violations.Add(new SchemaViolation(
                    kind,
                    sourcePath,
                    recordKey,
                    required.Name,
                    $"{OmniSchemaRegistry.Name(kind)} record '{sourcePath}' is missing required field '{required.Name}' (expected {Describe(required.AllowedKinds)})."));
                continue;
            }

            if (!required.AllowedKinds.Contains(value.ValueKind))
            {
                _violations.Add(new SchemaViolation(
                    kind,
                    sourcePath,
                    recordKey,
                    required.Name,
                    $"{OmniSchemaRegistry.Name(kind)} record '{sourcePath}' field '{required.Name}' is {value.ValueKind}, expected {Describe(required.AllowedKinds)}."));
                continue;
            }

            if (required.NonEmpty && value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString()))
            {
                _violations.Add(new SchemaViolation(
                    kind,
                    sourcePath,
                    recordKey,
                    required.Name,
                    $"{OmniSchemaRegistry.Name(kind)} record '{sourcePath}' field '{required.Name}' must not be empty."));
            }
        }

        if (CriticalOptionalFields.TryGetValue(kind, out var optionalFields))
        {
            foreach (var optional in optionalFields)
            {
                if (!record.TryGetProperty(optional.Name, out var value) || optional.AllowedKinds.Contains(value.ValueKind))
                    continue;
                _violations.Add(new SchemaViolation(
                    kind,
                    sourcePath,
                    recordKey,
                    optional.Name,
                    $"{OmniSchemaRegistry.Name(kind)} record '{sourcePath}' field '{optional.Name}' is {value.ValueKind}, expected {Describe(optional.AllowedKinds)} when present."));
            }
        }

        foreach (var property in record.EnumerateObject())
        {
            if (schema.KnownFields.Contains(property.Name)) continue;
            var key = (kind, property.Name);
            if (!_drift.TryGetValue(key, out var drift))
            {
                drift = new SchemaDrift(kind, property.Name);
                _drift.Add(key, drift);
            }
            drift.Count++;
            if (drift.SourcePaths.Count < 3) drift.SourcePaths.Add(sourcePath);
        }

        AuditExpressionFields(kind, sourcePath, recordKey, record, string.Empty);
        if (kind == OmniSchemaKind.Power)
            AuditEffectAspects(sourcePath, recordKey, record, string.Empty);
    }

    private void AuditEffectAspects(string sourcePath, string recordKey, JsonElement value, string path)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                AuditEffectAspects(sourcePath, recordKey, item, $"{path}[{index++}]");
            }
            return;
        }
        if (value.ValueKind != JsonValueKind.Object) return;

        foreach (var property in value.EnumerateObject())
        {
            var propertyPath = string.IsNullOrEmpty(path) ? property.Name : $"{path}.{property.Name}";
            if (property.Name != "templates" || property.Value.ValueKind != JsonValueKind.Array)
            {
                AuditEffectAspects(sourcePath, recordKey, property.Value, propertyPath);
                continue;
            }

            var templateIndex = 0;
            foreach (var template in property.Value.EnumerateArray())
            {
                if (template.ValueKind == JsonValueKind.Object &&
                    template.TryGetProperty("attribs", out var attribs) &&
                    attribs.ValueKind == JsonValueKind.Array &&
                    attribs.GetArrayLength() > 0 &&
                    (!template.TryGetProperty("aspect", out var aspect) ||
                     aspect.ValueKind != JsonValueKind.String ||
                     !KnownEffectAspects.Contains(aspect.GetString()?.Trim() ?? string.Empty)))
                {
                    var field = $"{propertyPath}[{templateIndex}].aspect";
                    var raw = template.TryGetProperty("aspect", out var rawAspect) ? rawAspect.ToString() : "<missing>";
                    _violations.Add(new SchemaViolation(
                        OmniSchemaKind.Power,
                        sourcePath,
                        recordKey,
                        field,
                        $"Power '{recordKey}' has unrecognized effect aspect '{raw}' at {field}; expected Current, Maximum, Strength, Resistance, or Absolute. Correct the Omni export before compiling this provider."));
                }
                templateIndex++;
            }
        }
    }

    private void AuditExpressionFields(
        OmniSchemaKind kind,
        string sourcePath,
        string recordKey,
        JsonElement value,
        string path)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
            {
                var propertyPath = string.IsNullOrEmpty(path) ? property.Name : $"{path}.{property.Name}";
                if (TypedExpressionFields.Contains(property.Name))
                {
                    ValidateExpressionValue(kind, sourcePath, recordKey, propertyPath, property.Name, property.Value);
                }
                else if (!ReviewedRawExpressionFields.Contains(property.Name) &&
                         !string.IsNullOrEmpty(path) &&
                         LooksExpressionLike(property.Name))
                {
                    var normalizedPath = NormalizeCollectionPath(propertyPath);
                    var key = (kind, normalizedPath);
                    if (!_expressionDrift.TryGetValue(key, out var drift))
                    {
                        drift = new SchemaDrift(kind, normalizedPath);
                        _expressionDrift.Add(key, drift);
                    }
                    drift.Count++;
                    if (drift.SourcePaths.Count < 3) drift.SourcePaths.Add(sourcePath);
                }
                AuditExpressionFields(kind, sourcePath, recordKey, property.Value, propertyPath);
            }
            return;
        }

        if (value.ValueKind != JsonValueKind.Array) return;
        var index = 0;
        foreach (var item in value.EnumerateArray())
            AuditExpressionFields(kind, sourcePath, recordKey, item, $"{path}[{index++}]");
    }

    private void ValidateExpressionValue(
        OmniSchemaKind kind,
        string sourcePath,
        string recordKey,
        string path,
        string fieldName,
        JsonElement value)
    {
        var valid = value.ValueKind is JsonValueKind.String or JsonValueKind.Null ||
                    fieldName.Equals("requires", StringComparison.OrdinalIgnoreCase) &&
                    value.ValueKind == JsonValueKind.Array &&
                    value.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String);
        if (valid) return;
        _violations.Add(new SchemaViolation(
            kind,
            sourcePath,
            recordKey,
            path,
            $"{OmniSchemaRegistry.Name(kind)} record '{sourcePath}' expression field '{path}' is not a string, null, or string-token array."));
    }

    private static bool LooksExpressionLike(string fieldName) =>
        fieldName.Equals("requires", StringComparison.OrdinalIgnoreCase) ||
        fieldName.EndsWith("_requires", StringComparison.OrdinalIgnoreCase) ||
        fieldName.EndsWith("_expression", StringComparison.OrdinalIgnoreCase) ||
        fieldName.EndsWith("_expr", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeCollectionPath(string path)
    {
        var builder = new System.Text.StringBuilder(path.Length);
        for (var index = 0; index < path.Length; index++)
        {
            if (path[index] != '[')
            {
                builder.Append(path[index]);
                continue;
            }
            var end = path.IndexOf(']', index + 1);
            if (end < 0)
            {
                builder.Append(path[index]);
                continue;
            }
            builder.Append("[]");
            index = end;
        }
        return builder.ToString();
    }

    private void AddRootViolation(OmniSchemaKind kind, string sourcePath, JsonValueKind expected, JsonValueKind actual) =>
        _violations.Add(new SchemaViolation(
            kind,
            sourcePath,
            string.Empty,
            "$root",
            $"{OmniSchemaRegistry.Name(kind)} source '{sourcePath}' has a {actual} root, expected {expected}."));

    private static string Describe(IReadOnlySet<JsonValueKind> kinds) =>
        string.Join(" or ", kinds.Order().Select(kind => kind.ToString()));

    private static OmniFieldRule Optional(string name, params JsonValueKind[] kinds) =>
        new(name, kinds.ToHashSet(), false);

    private sealed record SchemaViolation(
        OmniSchemaKind Kind,
        string SourcePath,
        string RecordKey,
        string Field,
        string Message);

    private sealed class SchemaDrift(OmniSchemaKind kind, string field)
    {
        public OmniSchemaKind Kind { get; } = kind;
        public string Field { get; } = field;
        public int Count { get; set; }
        public HashSet<string> SourcePaths { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}

internal enum OmniSchemaKind
{
    Archetype,
    PowerCategory,
    Powerset,
    Power,
    Entity,
    Enhancement,
    EnhancementSet,
    Recipe,
    Salvage,
    ClassTable,
    MutexGroup,
    RechargeGroup,
    SetBonus
}

internal static class OmniSchemaRegistry
{
    private static readonly IReadOnlyDictionary<OmniSchemaKind, OmniRecordSchema> Schemas =
        new Dictionary<OmniSchemaKind, OmniRecordSchema>
        {
            [OmniSchemaKind.Archetype] = Schema(
                OmniSchemaKind.Archetype,
                "archetype",
                "internal_name",
                "internal_name display_name display_help display_short_help class_requires primary_category secondary_category power_pool_category epic_pool_category class_key playable primary_powersets secondary_powersets epic_powersets powersets attrib_base attrib_min attrib_strength_min attrib_resistance_min attrib_max attrib_max_max attrib_strength_max attrib_resistance_max attrib_diminishing_str attrib_diminishing_cur attrib_diminishing_res attrib_diminishing_str_outer attrib_diminishing_cur_outer attrib_diminishing_res_outer unresolved_attribute_channels named_tables",
                RequiredString("internal_name"), RequiredString("display_name"), Required("playable", JsonValueKind.True, JsonValueKind.False),
                Required("primary_powersets", JsonValueKind.Array), Required("secondary_powersets", JsonValueKind.Array), Required("epic_powersets", JsonValueKind.Array)),

            [OmniSchemaKind.PowerCategory] = Schema(
                OmniSchemaKind.PowerCategory,
                "metadata",
                "name",
                "name display_name display_help display_short_help source_file archetypes powerset_names powerset_display_names powersets powersets_with_requirements",
                RequiredString("name"), Required("powerset_names", JsonValueKind.Array)),

            [OmniSchemaKind.Powerset] = Schema(
                OmniSchemaKind.Powerset,
                "powerset",
                "display_fullname",
                "name display_name display_fullname display_help display_short_help available_level enforced_level_bought source_file icon requires archetypes power_names power_display_names power_short_helps powers power_category",
                RequiredString("name"), RequiredString("display_fullname"), RequiredString("power_category"), Required("power_names", JsonValueKind.Array)),

            [OmniSchemaKind.Power] = Schema(
                OmniSchemaKind.Power,
                "power",
                "full_name",
                PowerFields,
                RequiredString("name"), RequiredString("full_name"), RequiredString("powerset"), Required("effects", JsonValueKind.Array)),

            [OmniSchemaKind.Entity] = Schema(
                OmniSchemaKind.Entity,
                "entity",
                "internal_name",
                "name internal_name display_name group_name class_id rank rank_value description group_description display_class_name ai_config ally gang favorite_weapon special_pet_power file_name custom_badge_stat min_level max_level gender group exclusion_flags definition_flags ignore_combat_mods copy_creator_mods ignore_reduction can_zone spawn_limit spawn_limit_mission reward_scale file_age pet_visibility pet_commandability power_ids additional_rewards skill_hit_point_rewards skill_status_rewards power_tags power_references",
                RequiredString("internal_name"), RequiredString("class_id"), Required("power_references", JsonValueKind.Array)),

            [OmniSchemaKind.Enhancement] = Schema(
                OmniSchemaKind.Enhancement,
                "enhancement",
                "canonical_id",
                "canonical_id storage_key name full_name display_name display_fullname enhancement_type enhancement_display_type enhancement_family attuned superior_attuned allowed_origin_count boosts_allowed slot_requires enhancement_set recipe power_full_name level min_level max_level level_variants minimum_use_level_raw minimum_use_level maximum_use_level_raw maximum_use_level min_slot_level_raw min_slot_level max_slot_level_raw max_slot_level max_boost_level boost_license_level_raw boost_license_level icon source_file enhancement_names enhancement_display_names",
                RequiredString("canonical_id"), RequiredString("enhancement_type"), Required("level_variants", JsonValueKind.Array)),

            [OmniSchemaKind.EnhancementSet] = Schema(
                OmniSchemaKind.EnhancementSet,
                "enhancement-set",
                "name",
                "name display_name group_name icon conversion_groups boost_lists slotting_power_refs enhancements attuned_enhancements superior_attuned_enhancements base_variant_set superior_variant_set min_level max_level bonuses",
                RequiredString("name"), Required("enhancements", JsonValueKind.Array), Required("bonuses", JsonValueKind.Array)),

            [OmniSchemaKind.Recipe] = Schema(
                OmniSchemaKind.Recipe,
                "recipe",
                "record_id",
                "record_id storage_key source_file name display_name display_help display_short_help icon detail_icon display_tab_name display_receive display_receive_requires_fail display_create_requires_fail display_floater display_account_item_purchase display_buy_string display_claim_confirmation rarity rarity_name type type_name workshops num_uses max_inventory_amount flags flag_names level_variants reward_tables contact_reward detail_reward enhancement_reward inspiration_reward incarnate_reward power_reward recipe_reward salvage_reward creates_enhancement creates_inspiration creates_recipe creates_salvage group",
                RequiredString("record_id"), RequiredString("storage_key"), Required("level_variants", JsonValueKind.Array)),

            [OmniSchemaKind.Salvage] = Schema(
                OmniSchemaKind.Salvage,
                "salvage",
                "record_id",
                "record_id storage_key source_file source_index name display_name display_help display_short_help icon display_tab_name display_drop_message rarity rarity_name type type_name workshops challenge_points reward_tables open_requires auction_requires display_open_requires_failed min_reverse_engineer_level max_inventory_amount sell_amount flags flag_names store_product raw_display_name raw_display_help raw_display_short_help raw_display_tab_name raw_display_drop_message raw_display_open_requires_failed",
                RequiredString("record_id"), RequiredString("storage_key"), RequiredString("name")),

            [OmniSchemaKind.ClassTable] = Schema(
                OmniSchemaKind.ClassTable,
                "class-table",
                "name",
                "name owner_domain primary_category secondary_category base_perception named_tables",
                RequiredString("name"), RequiredString("owner_domain"), Required("named_tables", JsonValueKind.Object)),

            [OmniSchemaKind.MutexGroup] = Schema(
                OmniSchemaKind.MutexGroup,
                "mutex-group",
                "group",
                "group powers",
                RequiredString("group"), Required("powers", JsonValueKind.Array)),

            [OmniSchemaKind.RechargeGroup] = Schema(
                OmniSchemaKind.RechargeGroup,
                "recharge-group",
                "group",
                "group powers",
                RequiredString("group"), Required("powers", JsonValueKind.Array)),

            [OmniSchemaKind.SetBonus] = Schema(
                OmniSchemaKind.SetBonus,
                "set-bonus",
                "name",
                "name canonical_id bonuses",
                RequiredString("name"), Required("canonical_id", JsonValueKind.String, JsonValueKind.Object), Required("bonuses", JsonValueKind.Array))
        };

    // The reviewed power contract is intentionally broad: these fields are retained
    // verbatim today even when their eventual runtime compiler is still being made
    // typed. A newly named top-level field will still be reported as schema drift.
    private const string PowerFields =
        "name full_name short_name powerset display_name display_fullname display_help display_short_help icon type auto_issue auto_issue_keeps_level number_allowed attack_types requires activate_requires target_requires reward_requires accuracy caster_near_ground target_near_ground cast_when_dead cast_through toggle_ignores ignore_level_gained works_on_untouchable target_untargetable interrupt_like_sleep notify_ai_when effect_area max_targets_hit max_targets_expression radius arc chain_delay chain_effect_expr chain_target_expr chain_forks vec_box_offset vec_box_size range range_secondary activation_time root_time recharge_time activate_period endurance_cost max_toggle_on_time time_to_confirm self_confirm confirm_requires destroy_on_last_use stacking_lifetime number_of_charges max_num_charges toggle_on_time toggle_detoggle_time power_lifetime max_power_lifetime power_lifetime_ingame max_power_lifetime_ingame interrupt_time target_visibility target_type target_type_secondary targets_autohit targets_affected works_through_vision_phase boosts_allowed allowed_boostset_cats group_membership recharge_groups modes_required modes_disallowed modes_suspended redirect ignore_strength show_buff_icon show_in_inventory show_in_manage show_in_info deletable tradeable max_boosts max_boosts_raw do_not_save boost_info available_level local_available_level enforced_level_bought archetypes vars_attribmods_can_reference toggle_droppable proc_allowed strengths_disallowed global_strengths_disallowed proc_ignore_over_cap proc_ignore_chain_effect procs_only_on_main_target highlight_expression highlight_icon highlight_color travel_suppression_time chain_into_power_name chain_into_optional instance_locked is_environment_hit shuffle_target_list refreshes_on_active_player_change cancelable ignore_toggle_max_distance server_tray_priority server_tray_requires tray_placement tray_number tray_slot abusive_buff position_center position_distance position_height position_yaw face_target ignore_stance remember_stance attrib_cache message_attacker_hit message_target_hit message_target_confirm message_float_reward message_defense_avoidance message_caster message_floater effects activation_effects fx custom_fx fx_only_on_main_target source_file";

    public static OmniSchemaKind? Classify(string relativePath)
    {
        var normalized = relativePath.Replace('\\', '/');
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return null;
        var top = segments[0].ToLowerInvariant();
        var fileName = Path.GetFileName(normalized);

        if (top == "powers")
        {
            if (fileName.Equals("index.json", StringComparison.OrdinalIgnoreCase))
            {
                return segments.Length switch
                {
                    3 => OmniSchemaKind.PowerCategory,
                    >= 4 => OmniSchemaKind.Powerset,
                    _ => null
                };
            }
            return segments.Length >= 4 ? OmniSchemaKind.Power : null;
        }

        if (fileName.Equals("index.json", StringComparison.OrdinalIgnoreCase)) return null;
        return top switch
        {
            "archetypes" => OmniSchemaKind.Archetype,
            "entities" => OmniSchemaKind.Entity,
            "enhancements" => OmniSchemaKind.Enhancement,
            "enhancement_sets" => OmniSchemaKind.EnhancementSet,
            "recipes" => OmniSchemaKind.Recipe,
            "salvage" => OmniSchemaKind.Salvage,
            "tables" => OmniSchemaKind.ClassTable,
            "group_memberships" => OmniSchemaKind.MutexGroup,
            "recharge_groups" => OmniSchemaKind.RechargeGroup,
            _ when normalized.Equals("set_bonuses.json", StringComparison.OrdinalIgnoreCase) => OmniSchemaKind.SetBonus,
            _ => null
        };
    }

    public static OmniRecordSchema Get(OmniSchemaKind kind) => Schemas[kind];

    public static string Name(OmniSchemaKind kind) => kind switch
    {
        OmniSchemaKind.PowerCategory => "power-category",
        OmniSchemaKind.EnhancementSet => "enhancement-set",
        OmniSchemaKind.ClassTable => "class-table",
        OmniSchemaKind.MutexGroup => "mutex-group",
        OmniSchemaKind.RechargeGroup => "recharge-group",
        OmniSchemaKind.SetBonus => "set-bonus",
        _ => kind.ToString().ToLowerInvariant()
    };

    private static OmniRecordSchema Schema(
        OmniSchemaKind kind,
        string keyPrefix,
        string identityField,
        string knownFields,
        params OmniFieldRule[] requiredFields) =>
        new(
            kind,
            keyPrefix,
            identityField,
            knownFields.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal),
            requiredFields);

    private static OmniFieldRule RequiredString(string name) => new(name, new HashSet<JsonValueKind> { JsonValueKind.String }, true);
    private static OmniFieldRule Required(string name, params JsonValueKind[] kinds) => new(name, kinds.ToHashSet(), false);
}

internal sealed record OmniRecordSchema(
    OmniSchemaKind Kind,
    string KeyPrefix,
    string IdentityField,
    IReadOnlySet<string> KnownFields,
    IReadOnlyList<OmniFieldRule> RequiredFields)
{
    public string CreateRecordKey(JsonElement record)
    {
        if (!record.TryGetProperty(IdentityField, out var identity) || identity.ValueKind != JsonValueKind.String)
            return string.Empty;
        var value = identity.GetString();
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        if (DataKey.TryParse(value, out var existing)) value = existing.Identity;
        try
        {
            return new DataKey(KeyPrefix, value).Value;
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }
}

internal sealed record OmniFieldRule(
    string Name,
    IReadOnlySet<JsonValueKind> AllowedKinds,
    bool NonEmpty);
