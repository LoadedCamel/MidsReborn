using System.Collections.Frozen;

namespace MidsReborn.Data;

/// <summary>
/// Keeps source-only Omni fields available during Builder analysis, then removes them
/// from the canonical package. The source path and SHA-256 still identify the complete
/// export file; the compiled runtime never needs these fields.
/// </summary>
public static class OmniSourceFieldPolicy
{
    // This is also the old importer's list of reviewed, ignored JSON extension fields.
    // Two names are typed OmniPowerDefinition fields and must remain in the package:
    // local_available_level determines acquisition; stacking_lifetime is runtime policy.
    private static readonly FrozenSet<string> IgnoredPowerJsonFields = new[]
    {
        "abusive_buff", "ai_groups", "attrib_cache", "cancelable", "chain_delay", "chain_forks",
        "chain_into_optional", "chain_into_power_name", "custom_fx", "deletable",
        "destroy_on_last_use", "display_attacker_attack_floater",
        "display_attacker_attack_floater_defense", "display_confirm", "display_fullname",
        "display_target_hit_floater", "display_victim_hit_floater", "enforced_level_bought",
        "face_target", "fx", "fx_only_on_main_target", "highlight_color", "highlight_eval",
        "highlight_icon", "highlight_ring", "idea_cost", "ignore_level_gained", "ignore_stance",
        "ignore_toggle_max_distance", "instance_locked", "interrupt_like_sleep",
        "is_environment_hit", "local_available_level", "message_caster", "message_attacker_attack",
        "message_attacker_attack_floater", "message_attacker_hit", "message_attacker_hit_floater",
        "message_attacker_miss", "message_defense_avoidance", "message_floater",
        "message_float_reward", "message_target_confirm", "message_target_hit",
        "message_victim_hit", "message_victim_hit_floater", "message_victim_miss",
        "position_center", "position_distance", "position_distance_below", "position_distance_left",
        "position_distance_right", "position_distance_up", "position_height", "position_yaw",
        "refreshes_on_active_player_change", "reward_requires", "remember_stance",
        "server_tray_priority", "show_in_inventory", "self_confirm", "short_name",
        "shuffle_target_list", "stacking_lifetime", "target_untargetable", "time_to_confirm",
        "toggle_detoggle_time", "toggle_droppable", "toggle_ignores", "toggle_on_time",
        "tradeable", "tray_number", "tray_placement", "tray_slot", "travel_suppression_time",
        "vars_attribmods_can_reference", "vec_box_max", "vec_box_min", "vec_box_offset",
        "vec_box_size", "visibility", "works_on_untouchable", "works_through_vision_phase"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> TypedPowerFields = new[]
    {
        "local_available_level", "stacking_lifetime"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsIgnoredPowerJsonExtension(string name) => IgnoredPowerJsonFields.Contains(name);

    public static bool OmitPackagedPowerField(string name) =>
        IgnoredPowerJsonFields.Contains(name) && !TypedPowerFields.Contains(name);

    public static IReadOnlyCollection<string> OmittedPowerFieldNames =>
        IgnoredPowerJsonFields.Where(name => !TypedPowerFields.Contains(name))
            .Order(StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Projects a completed Builder package without modifying its staged source graph.
    /// Call after rules, scope, reference resolution and typed section compilation.
    /// </summary>
    public static void ProjectPackage(ProviderPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        package.Records = package.Records.Select(ProjectCopy).ToList();
    }

    public static void ProjectRecord(PackageRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Kind == RecordKind.Power)
        {
            record.Properties.RemoveAll(property => OmitPackagedPowerField(property.Name));
            return;
        }

        if (record.Kind != RecordKind.Entity) return;
        var index = record.Properties.FindIndex(property =>
            property.Name.Equals("levels", StringComparison.OrdinalIgnoreCase));
        if (index < 0 || record.Properties[index].Value.Kind != DataValueKind.List) return;
        var levels = record.Properties[index].Value;
        var changed = false;
        var rows = new List<DataValue>(levels.Items.Count);
        foreach (var row in levels.Items)
        {
            if (row.Kind != DataValueKind.Object ||
                !row.Properties.Any(property => property.Name.Equals("costumes", StringComparison.OrdinalIgnoreCase)))
            {
                rows.Add(row);
                continue;
            }

            changed = true;
            rows.Add(DataValue.FromObject(row.Properties.Where(property =>
                !property.Name.Equals("costumes", StringComparison.OrdinalIgnoreCase))));
        }

        if (changed)
            record.Properties[index] = new DataProperty
            {
                Name = record.Properties[index].Name,
                Value = DataValue.FromList(rows)
            };
    }

    private static PackageRecord ProjectCopy(PackageRecord source)
    {
        if (source.Kind is not (RecordKind.Power or RecordKind.Entity)) return source;
        var copy = new PackageRecord
        {
            Key = source.Key,
            Kind = source.Kind,
            InternalName = source.InternalName,
            DisplayName = source.DisplayName,
            Visibility = source.Visibility,
            Playable = source.Playable,
            Reachable = source.Reachable,
            PlannerOnly = source.PlannerOnly,
            SourcePath = source.SourcePath,
            SourceHash = source.SourceHash,
            References = source.References.ToList(),
            Properties = source.Properties.ToList(),
            Requirements = source.Requirements.ToList(),
            Conditions = source.Conditions.ToList()
        };
        ProjectRecord(copy);
        return copy;
    }
}
