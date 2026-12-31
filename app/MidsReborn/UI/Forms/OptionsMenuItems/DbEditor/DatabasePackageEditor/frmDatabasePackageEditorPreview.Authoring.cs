using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.PlannerRulesets;
using MidsReborn.Data;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems.DbEditor.DatabasePackageEditor;

public sealed partial class frmDatabasePackageEditorPreview
{
    private async Task<string> MutateRecordAsync(JsonElement request, long requestId)
    {
        var section = ReadString(request, "section");
        var command = ReadString(request, "command");
        var id = ReadString(request, "id");
        var contextId = ReadString(request, "contextId");
        if (!await EnsureEditSessionAsync())
        {
            return Serialize(new { type = "actionResult", requestId, section, changed = false, refresh = false,
                message = "The editable database workspace could not be prepared." });
        }

        try
        {
            var selectedId = MutateRecord(section, command, id, contextId);
            LocalDatabaseEditorContext.RegisterFormMutation();
            DatabaseAPI.ResetForDatabaseSession();
            DatabaseAPI.MatchAllIDs();
            var record = selectedId is null ? null : BuildRecordObject(section, selectedId, requestId);
            return Serialize(new
            {
                type = "actionResult",
                requestId,
                section,
                changed = true,
                refresh = record is null,
                record,
                message = $"The {section} {MutationPastTense(command)} in the unified custom-draft workspace."
            });
        }
        catch (Exception ex)
        {
            return Serialize(new { type = "actionResult", requestId, section, changed = false, refresh = false,
                message = ex.Message });
        }
    }

    private static string? MutateRecord(string section, string command, string id, string contextId)
    {
        if (section == "power-groups")
            throw new InvalidDataException("Power groups are derived from archetype and powerset identities. Edit those records in this workspace instead.");

        var database = DatabaseAPI.Database;
        var index = command == "add" && string.IsNullOrWhiteSpace(id) ? -1 : ParseIndex(id);
        switch (section)
        {
            case "powers":
                return MutatePowers(database, command, index, contextId);
            case "archetypes":
            {
                var source = database.Classes ?? [];
                if (command == "add")
                {
                    database.Classes = [.. source, new Archetype { IsNew = true }];
                    return (database.Classes.Length - 1).ToString(CultureInfo.InvariantCulture);
                }
                if (command == "clone")
                {
                    var clone = new Archetype(ItemAt(source, index, "archetype"))
                    {
                        IsNew = true,
                        DisplayName = UniqueText(source.Select(item => item.DisplayName), ItemAt(source, index, "archetype").DisplayName + " (Clone)"),
                        ClassName = UniqueText(source.Select(item => item.ClassName), ItemAt(source, index, "archetype").ClassName + "_Clone")
                    };
                    database.Classes = [.. source, clone];
                    return (database.Classes.Length - 1).ToString(CultureInfo.InvariantCulture);
                }
                if (command == "delete") { database.Classes = RemoveAt(source, index); return null; }
                database.Classes = MoveArray(source, index, command);
                return MovedIndex(index, command, database.Classes.Length).ToString(CultureInfo.InvariantCulture);
            }
            case "powersets":
            {
                var source = database.Powersets;
                if (command == "add")
                {
                    var created = new Powerset { FullName = UniqueText(source.Where(item => item is not null).Select(item => item!.FullName), "New_Category.New_Powerset") };
                    created.SetName = created.FullName.Split('.').Last();
                    created.GroupName = created.FullName.Split('.')[0];
                    database.Powersets = [.. source, created];
                    return (database.Powersets.Length - 1).ToString(CultureInfo.InvariantCulture);
                }
                if (command == "clone")
                {
                    var clone = new Powerset(ItemAt(source, index, "powerset"));
                    clone.FullName = UniqueText(source.Where(item => item is not null).Select(item => item!.FullName), clone.FullName + "_Clone");
                    clone.DisplayName = UniqueText(source.Where(item => item is not null).Select(item => item!.DisplayName), clone.DisplayName + " (Clone)");
                    clone.SetName += "_Clone";
                    clone.IsNew = true;
                    database.Powersets = [.. source, clone];
                    return (database.Powersets.Length - 1).ToString(CultureInfo.InvariantCulture);
                }
                if (command == "delete") { database.Powersets = RemoveAt(source, index); return null; }
                database.Powersets = MoveArray(source, index, command);
                return MovedIndex(index, command, database.Powersets.Length).ToString(CultureInfo.InvariantCulture);
            }
            case "entities":
            {
                var source = database.Entities;
                if (command == "add") { database.Entities = [.. source, SummonedEntity.AddEntity()]; return (database.Entities.Length - 1).ToString(CultureInfo.InvariantCulture); }
                if (command == "clone")
                {
                    var clone = new SummonedEntity(ItemAt(source, index, "entity"));
                    clone.UID = UniqueText(source.Select(item => item.UID), clone.UID + "_Clone");
                    clone.DisplayName = UniqueText(source.Select(item => item.DisplayName), clone.DisplayName + " (Clone)");
                    database.Entities = [.. source, clone];
                    return (database.Entities.Length - 1).ToString(CultureInfo.InvariantCulture);
                }
                if (command == "delete") { database.Entities = RemoveAt(source, index); return null; }
                database.Entities = MoveArray(source, index, command);
                return MovedIndex(index, command, database.Entities.Length).ToString(CultureInfo.InvariantCulture);
            }
            case "enhancements":
            {
                var source = database.Enhancements;
                if (command == "add") { database.Enhancements = [.. source, new Enhancement { IsNew = true }]; return (database.Enhancements.Length - 1).ToString(CultureInfo.InvariantCulture); }
                if (command == "clone")
                {
                    var clone = new Enhancement(ItemAt(source, index, "enhancement")) { IsNew = true };
                    clone.UID = UniqueText(source.Select(item => item.UID), clone.UID + "_Clone");
                    clone.Name = UniqueText(source.Select(item => item.Name), clone.Name + " (Clone)");
                    database.Enhancements = [.. source, clone];
                    return (database.Enhancements.Length - 1).ToString(CultureInfo.InvariantCulture);
                }
                if (command == "delete") { database.Enhancements = RemoveAt(source, index); return null; }
                database.Enhancements = MoveArray(source, index, command);
                return MovedIndex(index, command, database.Enhancements.Length).ToString(CultureInfo.InvariantCulture);
            }
            case "sets":
            {
                var source = database.EnhancementSets;
                if (command == "add") { source.Add(new EnhancementSet { DisplayName = "New Invention Set", Uid = UniqueText(source.Select(item => item.Uid), "New_Invention_Set") }); return (source.Count - 1).ToString(CultureInfo.InvariantCulture); }
                if (command == "clone")
                {
                    var clone = new EnhancementSet(ItemAt(source, index, "enhancement set"));
                    clone.Uid = UniqueText(source.Select(item => item.Uid), clone.Uid + "_Clone");
                    clone.DisplayName = UniqueText(source.Select(item => item.DisplayName), clone.DisplayName + " (Clone)");
                    source.Add(clone);
                    return (source.Count - 1).ToString(CultureInfo.InvariantCulture);
                }
                if (command == "delete") { source.RemoveAt(CheckedIndex(index, source.Count)); return null; }
                MoveList(source, index, command);
                return MovedIndex(index, command, source.Count).ToString(CultureInfo.InvariantCulture);
            }
            case "recipes":
            {
                var source = database.Recipes;
                if (command == "add") { database.Recipes = [.. source, new Recipe { InternalName = UniqueText(source.Select(item => item.InternalName), "New_Recipe"), ExternalName = "New Recipe" }]; return (database.Recipes.Length - 1).ToString(CultureInfo.InvariantCulture); }
                if (command == "clone")
                {
                    var original = ItemAt(source, index, "recipe");
                    var clone = new Recipe(ref original)
                    {
                        InternalName = UniqueText(source.Select(item => item.InternalName), original.InternalName + "_Clone"),
                        ExternalName = UniqueText(source.Select(item => item.ExternalName), original.ExternalName + " (Clone)")
                    };
                    database.Recipes = [.. source, clone];
                    return (database.Recipes.Length - 1).ToString(CultureInfo.InvariantCulture);
                }
                if (command == "delete") { database.Recipes = RemoveAt(source, index); return null; }
                database.Recipes = MoveArray(source, index, command);
                return MovedIndex(index, command, database.Recipes.Length).ToString(CultureInfo.InvariantCulture);
            }
            case "salvage":
            {
                var source = database.Salvage;
                if (command == "add") { database.Salvage = [.. source, new Salvage { InternalName = UniqueText(source.Select(item => item.InternalName), "New_Salvage"), ExternalName = "New Salvage" }]; return (database.Salvage.Length - 1).ToString(CultureInfo.InvariantCulture); }
                if (command == "clone")
                {
                    var original = ItemAt(source, index, "salvage");
                    var clone = new Salvage(ref original)
                    {
                        InternalName = UniqueText(source.Select(item => item.InternalName), original.InternalName + "_Clone"),
                        ExternalName = UniqueText(source.Select(item => item.ExternalName), original.ExternalName + " (Clone)")
                    };
                    database.Salvage = [.. source, clone];
                    return (database.Salvage.Length - 1).ToString(CultureInfo.InvariantCulture);
                }
                if (command == "delete") { database.Salvage = RemoveAt(source, index); return null; }
                database.Salvage = MoveArray(source, index, command);
                return MovedIndex(index, command, database.Salvage.Length).ToString(CultureInfo.InvariantCulture);
            }
            case "gcm":
            {
                var source = database.EffectIds;
                if (command == "add") { source.Add(UniqueText(source, "NewEffectId")); return (source.Count - 1).ToString(CultureInfo.InvariantCulture); }
                if (command == "clone") { source.Add(UniqueText(source, ItemAt(source, index, "global chance modifier") + "_Clone")); return (source.Count - 1).ToString(CultureInfo.InvariantCulture); }
                if (command == "delete") { source.RemoveAt(CheckedIndex(index, source.Count)); return null; }
                MoveList(source, index, command);
                return MovedIndex(index, command, source.Count).ToString(CultureInfo.InvariantCulture);
            }
            default:
                throw new InvalidDataException($"The unified {section} collection does not support {command} yet.");
        }
    }

    private static string MutatePowers(IDatabase database, string command, int index, string contextId)
    {
        var source = database.Power;
        if (command == "add")
        {
            IPowerset? powerset = null;
            if (int.TryParse(contextId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var powersetIndex) &&
                powersetIndex >= 0 && powersetIndex < database.Powersets.Length)
                powerset = database.Powersets[powersetIndex];
            if (powerset is null && index >= 0 && index < source.Length) powerset = source[index]?.GetPowerSet();
            if (powerset is null) throw new InvalidDataException("Select a powerset before adding a power.");
            var fullName = UniqueText(source.Where(item => item is not null).Select(item => item!.FullName), powerset.FullName + ".New_Power");
            var power = new Power
            {
                DisplayName = "New Power",
                FullName = fullName,
                StableKey = new DataKey("power", fullName).Value,
                GroupName = powerset.GroupName,
                SetName = powerset.SetName,
                PowerName = fullName.Split('.').Last(),
                IsNew = true
            };
            database.Power = [.. source, power];
            powerset.Powers = [.. powerset.Powers, power];
            return (database.Power.Length - 1).ToString(CultureInfo.InvariantCulture);
        }
        if (command == "clone")
        {
            var original = ItemAt(source, index, "power");
            var clone = new Power(original)
            {
                FullName = UniqueText(source.Where(item => item is not null).Select(item => item!.FullName), original.FullName + "_Clone"),
                DisplayName = UniqueText(source.Where(item => item is not null).Select(item => item!.DisplayName), original.DisplayName + " (Clone)"),
                PowerName = original.PowerName + "_Clone",
                IsNew = true,
                StableKey = string.Empty
            };
            clone.StableKey = new DataKey("power", clone.FullName).Value;
            database.Power = [.. source, clone];
            var set = original.GetPowerSet();
            if (set is not null) set.Powers = [.. set.Powers, clone];
            return (database.Power.Length - 1).ToString(CultureInfo.InvariantCulture);
        }
        if (command == "delete")
        {
            var removed = ItemAt(source, index, "power");
            database.Power = RemoveAt(source, index);
            foreach (var set in database.Powersets.Where(item => item is not null))
                set!.Powers = set.Powers.Where(item => item is not null && !ReferenceEquals(item, removed) &&
                                                       !item.FullName.Equals(removed.FullName, StringComparison.OrdinalIgnoreCase)).ToArray();
            return null!;
        }
        database.Power = MoveArray(source, index, command);
        return MovedIndex(index, command, database.Power.Length).ToString(CultureInfo.InvariantCulture);
    }

    private static T[] RemoveAt<T>(T[] source, int index)
    {
        CheckedIndex(index, source.Length);
        return source.Where((_, current) => current != index).ToArray();
    }

    private static T[] MoveArray<T>(T[] source, int index, string command)
    {
        CheckedIndex(index, source.Length);
        var destination = MovedIndex(index, command, source.Length);
        if (destination == index) return source;
        var result = (T[])source.Clone();
        (result[index], result[destination]) = (result[destination], result[index]);
        return result;
    }

    private static void MoveList<T>(IList<T> source, int index, string command)
    {
        CheckedIndex(index, source.Count);
        var destination = MovedIndex(index, command, source.Count);
        if (destination == index) return;
        (source[index], source[destination]) = (source[destination], source[index]);
    }

    private static int MovedIndex(int index, string command, int count) => command switch
    {
        "move-up" => Math.Max(0, index - 1),
        "move-down" => Math.Min(count - 1, index + 1),
        _ => throw new InvalidDataException($"Unknown unified record command '{command}'.")
    };

    private static int CheckedIndex(int index, int count) => index >= 0 && index < count
        ? index
        : throw new InvalidDataException("The selected record is no longer available.");

    private static string UniqueText(IEnumerable<string> existing, string candidate)
    {
        var values = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!values.Contains(candidate)) return candidate;
        for (var suffix = 2; ; suffix++)
        {
            var value = candidate + "_" + suffix.ToString(CultureInfo.InvariantCulture);
            if (!values.Contains(value)) return value;
        }
    }

    private static string MutationPastTense(string command) => command switch
    {
        "add" => "was added",
        "clone" => "was cloned",
        "delete" => "was deleted",
        "move-up" or "move-down" => "was reordered",
        _ => "was updated"
    };

    private async Task<string> UpdateRecordAsync(JsonElement request, long requestId)
    {
        var section = ReadString(request, "section");
        var id = ReadString(request, "id");
        if (!await EnsureEditSessionAsync())
        {
            return Serialize(new
            {
                type = "actionResult",
                requestId,
                section,
                changed = false,
                refresh = false,
                message = "The editable database workspace could not be prepared."
            });
        }

        try
        {
            if (!request.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The unified editor did not provide record values.");

            var target = GetEditableRecord(section, id);
            var originalPowerName = target is IPower power ? power.FullName : string.Empty;
            try
            {
                ApplyEditorValues(section, target, values);
            }
            finally
            {
                // The editor changes the mutable wire record in place. Rebuild its
                // derived runtime profile on the next lookup, including after errors.
                if (section == "class-attributes" && DatabaseAPI.Database is Database editableDatabase)
                    editableDatabase.InvalidateClassAttributeProfiles();
            }

            if (target is IPower editedPower)
            {
                ApplyEffectValues(editedPower, request);
                editedPower.IsModified = true;
                editedPower.StableKey = string.IsNullOrWhiteSpace(editedPower.StableKey)
                    ? new DataKey("power", editedPower.FullName).Value
                    : editedPower.StableKey;
                foreach (var effect in editedPower.Effects)
                {
                    effect.PowerFullName = editedPower.FullName;
                    effect.SetPower(editedPower);
                    effect.NormalizeConditionState();
                }

                if (!originalPowerName.Equals(editedPower.FullName, StringComparison.OrdinalIgnoreCase))
                    DatabaseAPI.UidReferencingPowerFix(originalPowerName, editedPower.FullName);
            }

            LocalDatabaseEditorContext.RegisterFormMutation();
            DatabaseAPI.ResetForDatabaseSession();
            DatabaseAPI.MatchAllIDs();

            return Serialize(new
            {
                type = "actionResult",
                requestId,
                section,
                changed = true,
                refresh = false,
                record = BuildRecordObject(section, id, requestId),
                message = _editSession!.SourceIsCustom
                    ? "Changes are retained in the custom database workspace. Save & Close writes and validates the package."
                    : "Changes are retained in a provider editing draft. Save & Close writes and validates the selected database."
            });
        }
        catch (Exception ex)
        {
            return Serialize(new
            {
                type = "actionResult",
                requestId,
                section,
                changed = false,
                refresh = false,
                message = ex.Message
            });
        }
    }

    private static object BuildRecordObject(string section, string id, long requestId) => section switch
    {
        "archetypes" => BuildArchetypeRecord(ParseIndex(id), requestId),
        "powersets" => BuildPowersetRecord(ParseIndex(id), requestId),
        "powers" => BuildPowerRecord(ParseIndex(id), requestId),
        "entities" => BuildEntityRecord(ParseIndex(id), requestId),
        "enhancements" => BuildEnhancementRecord(ParseIndex(id), requestId),
        "sets" => BuildEnhancementSetRecord(ParseIndex(id), requestId),
        "recipes" => BuildRecipeRecord(ParseIndex(id), requestId),
        "salvage" => BuildSalvageRecord(ParseIndex(id), requestId),
        "class-attributes" => BuildClassAttributeRecord(id, requestId),
        "gcm" => BuildGlobalChanceModifierRecord(ParseIndex(id), requestId),
        _ => throw new InvalidDataException($"The '{section}' area does not expose record authoring.")
    };

    private static object? BuildRecordEditor(string section, string id)
    {
        if (section == "gcm")
        {
            var index = ParseIndex(id);
            var value = ItemAt(DatabaseAPI.Database.EffectIds, index, "global chance modifier");
            return new
            {
                groups = new[]
                {
                    new
                    {
                        id = "identity",
                        title = "Modifier identity",
                        fields = new[] { EditorField("Value", "Identifier", value, typeof(string), section) }
                    }
                },
                effects = Array.Empty<object>()
            };
        }

        var groups = EditorMemberGroups(section);
        if (groups.Length == 0)
            return null;

        object target;
        try
        {
            target = GetEditableRecord(section, id);
        }
        catch
        {
            return null;
        }

        return new
        {
            groups = groups.Select(group => new
            {
                id = group.Id,
                title = group.Title,
                fields = group.Members.Select(member => EditorField(target, member, section)).ToArray()
            }).ToArray(),
            effects = target is IPower power
                ? power.Effects.Select((effect, index) => EffectEditor(effect, index)).ToArray()
                : Array.Empty<object>(),
            effectTemplate = target is IPower ? EffectEditor(NewEffectTemplate(), -1) : null
        };
    }

    private static IEffect NewEffectTemplate() => new Effect
    {
        Scale = 1,
        nMagnitude = 1
    };

    private static (string Id, string Title, string[] Members)[] EditorMemberGroups(string section) => section switch
    {
        "archetypes" =>
        [
            ("identity", "Identity", ["DisplayName", "ClassName", "ClassType", "Playable", "Pet", "Column", "PrimaryGroup", "SecondaryGroup", "DescShort", "DescLong", "Origin"]),
            ("limits", "Base values & caps", ["Hitpoints", "HPCap", "DamageCap", "ResCap", "RechargeCap", "RegenCap", "RecoveryCap", "PerceptionCap", "BaseRecovery", "BaseRegen", "BaseThreat"])
        ],
        "powersets" =>
        [
            ("identity", "Identity", ["DisplayName", "FullName", "SetName", "GroupName", "SetType", "ATClass", "ImageName", "SubName", "Description"]),
            ("links", "Links & exclusions", ["UIDTrunkSet", "UIDLinkSecondary", "UIDMutexSets"])
        ],
        "powers" =>
        [
            ("identity", "Identity", ["DisplayName", "FullName", "StableKey", "GroupName", "SetName", "PowerName", "IconName", "Available", "PowerType", "HiddenPower", "DescShort", "DescLong"]),
            ("targeting", "Targeting & geometry", ["Accuracy", "AccuracyMult", "Range", "RangeSecondary", "EffectArea", "Radius", "Arc", "MaxTargets", "Target", "TargetSecondary", "EntitiesAffected", "EntitiesAutoHit", "AttackTypes", "TargetLoS"]),
            ("timing", "Activation & costing", ["EndCost", "RechargeTime", "BaseRechargeTime", "ActivatePeriod", "InterruptTime", "RootTime", "NumCharges", "UsageTime", "LifeTime", "LifeTimeInGame", "NumAllowed"]),
            ("enhancements", "Enhancement rules", ["BoostsAllowed", "SetTypes", "MaxBoosts", "IgnoreStrength", "ClickBuff", "AllowFrontLoading", "VariableEnabled", "VariableOverride", "VariableName", "VariableMin", "VariableMax", "VariableStart", "VariableDisplayDivisor", "VariableDisplayPrecision", "VariableDisplayStep"]),
            ("requirements", "Requirements & planner behavior", ["ModesRequired", "ModesDisallowed", "CastFlags", "RechargeGroups", "CastThroughHold", "AlwaysToggle", "MutexAuto", "MutexIgnore", "DoNotSave", "ShowInSpecialPowerPicker", "ShowStatToggle", "IncludeFlag", "ForcedClass", "InherentType"])
        ],
        "entities" =>
        [
            ("identity", "Identity", ["DisplayName", "UID", "EntityType", "ClassName"]),
            ("assignments", "Powers & tags", ["PowersetFullName", "UpgradePowerFullName", "ActorTags"])
        ],
        "enhancements" =>
        [
            ("identity", "Identity", ["Name", "ShortName", "UID", "StaticIndex", "TypeID", "SubTypeID", "UIDSet", "Image", "Desc"]),
            ("availability", "Availability", ["LevelMin", "LevelMax", "Unique", "Superior", "IsScalable", "IsProc", "EffectChance", "RecipeName", "MutExID", "BuffMode", "ClassID"])
        ],
        "sets" =>
        [
            ("identity", "Identity", ["DisplayName", "ShortName", "Uid", "SetType", "LevelMin", "LevelMax", "Image", "Desc"]),
            ("members", "Membership", ["Enhancements"])
        ],
        "recipes" =>
        [
            ("identity", "Identity", ["ExternalName", "InternalName", "Enhancement", "Rarity", "IsGeneric", "IsVirtual", "IsHidden"])
        ],
        "salvage" =>
        [
            ("identity", "Identity", ["ExternalName", "InternalName", "Rarity", "Origin", "LevelMin", "LevelMax"])
        ],
        "class-attributes" =>
        [
            ("identity", "Identity", ["ClassName", "DisplayName", "Playable", "PrimaryCategory", "SecondaryCategory"])
        ],
        _ => []
    };

    private static (string Id, string Title, string[] Members)[] EffectMemberGroups() =>
    [
        ("outcome", "Outcome", ["EffectClass", "EffectType", "DamageType", "MezType", "ETModifies", "nMagnitude", "Scale", "ModifierTable", "AttribType", "Aspect", "nDuration", "Ticks", "DelayedTime"]),
        ("application", "Application", ["BaseProbability", "ProcsPerMinute", "PvMode", "ToWho", "RequiresToHitCheck", "CancelOnMiss", "Stacking", "Suppression", "Buffable", "Resistible"]),
        ("payload", "Payload & identity", ["EffectId", "Reward", "Summon", "PowerFullName", "OmniSource", "ModeName", "ModeId", "ModeFlag", "RevokedPower"]),
        ("policy", "Planner policy", ["IgnoreED", "IgnoreStrength", "IgnoreScaling", "GrantBoosted", "UseCombatModMagnitude", "UseCombatModDuration", "Expressions.Magnitude", "Expressions.Duration", "Expressions.Probability"])
    ];

    private static object EffectEditor(IEffect effect, int index) => new
    {
        index,
        title = $"Effect {index + 1} · {effect.EffectType}",
        groups = EffectMemberGroups().Select(group => new
        {
            id = group.Id,
            title = group.Title,
            fields = group.Members.Select(member => EditorField(effect, member, "effects")).ToArray()
        }).ToArray()
    };

    private static object EditorField(object target, string member, string section)
    {
        if (member.StartsWith("Expressions.", StringComparison.Ordinal))
        {
            var expressionMember = member["Expressions.".Length..];
            var expressionValue = typeof(Expressions).GetProperty(expressionMember)?.GetValue(((IEffect)target).Expressions) ?? string.Empty;
            return EditorField(member, EditorLabel(expressionMember) + " expression", expressionValue, typeof(string), section);
        }

        var memberInfo = FindEditableMember(target.GetType(), member)
                         ?? throw new InvalidDataException($"Editable member '{member}' is unavailable on {target.GetType().Name}.");
        var (value, type) = memberInfo switch
        {
            PropertyInfo property => (property.GetValue(target), property.PropertyType),
            FieldInfo field => (field.GetValue(target), field.FieldType),
            _ => throw new InvalidDataException($"Unsupported editable member '{member}'.")
        };
        return EditorField(member,
            member == nameof(IEffect.Suppression) ? "Suppress this effect when" : EditorLabel(member),
            value, type, section);
    }

    private static object EditorField(string key, string label, object? value, Type valueType, string section)
    {
        var underlying = Nullable.GetUnderlyingType(valueType) ?? valueType;
        var offset = UsesOneBasedEditorLevel(section, key) ? 1 : 0;
        var isFlags = underlying.IsEnum && underlying.GetCustomAttribute<FlagsAttribute>() is not null;
        var type = underlying == typeof(bool)
            ? "checkbox"
            : isFlags
                ? "flags"
            : underlying.IsEnum
                ? "select"
                : IsNumberType(underlying)
                    ? "number"
                    : IsLongEditorText(key)
                        ? "textarea"
                        : IsDelimitedType(underlying)
                            ? "csv"
                            : "text";
        var options = type == "select" ? Enum.GetNames(underlying) : Array.Empty<string>();
        var flagOptions = type == "flags" ? EditorFlagOptions(underlying) : Array.Empty<object>();
        return new
        {
            key,
            label,
            type,
            value = FormatEditorValue(value, offset),
            options,
            flagOptions,
            step = IsNumberType(underlying) ? "any" : null,
            hint = type == "flags"
                ? "Select every server event that suppresses this effect."
                : IsDelimitedType(underlying) ? "Comma-separated values" : null
        };
    }

    private static object[] EditorFlagOptions(Type enumType) => Enum.GetValues(enumType)
        .Cast<object>()
        .Where(value => Convert.ToInt64(value, CultureInfo.InvariantCulture) != 0)
        .Select(value => new
        {
            value = value.ToString(),
            label = value is Enums.eSuppress suppression
                ? PlannerEffectSourceSupport.DescribeSuppression(suppression)
                : EditorLabel(value.ToString() ?? string.Empty)
        })
        .Cast<object>()
        .ToArray();

    private static object GetEditableRecord(string section, string id)
    {
        var database = DatabaseAPI.Database;
        object? record = section switch
        {
            "archetypes" => ItemAt(database.Classes ?? [], ParseIndex(id), "archetype"),
            "powersets" => ItemAt(database.Powersets, ParseIndex(id), "powerset"),
            "powers" => ItemAt(database.Power, ParseIndex(id), "power"),
            "entities" => ItemAt(database.Entities, ParseIndex(id), "entity"),
            "enhancements" => ItemAt(database.Enhancements, ParseIndex(id), "enhancement"),
            "sets" => ItemAt(database.EnhancementSets, ParseIndex(id), "enhancement set"),
            "recipes" => ItemAt(database.Recipes, ParseIndex(id), "recipe"),
            "salvage" => ItemAt(database.Salvage, ParseIndex(id), "salvage"),
            "class-attributes" when database.ClassAttributes.TryGetValue(id, out var table) => table,
            "gcm" => ItemAt(database.EffectIds, ParseIndex(id), "global chance modifier"),
            _ => throw new InvalidDataException($"The '{section}' area does not expose record authoring.")
        };
        return record ?? throw new InvalidDataException($"The '{section}' record '{id}' is missing.");
    }

    private static void ApplyEditorValues(string section, object target, JsonElement values)
    {
        var allowed = EditorMemberGroups(section)
            .SelectMany(group => group.Members)
            .ToHashSet(StringComparer.Ordinal);
        if (section == "gcm")
        {
            if (!values.TryGetProperty("Value", out var modifierValue))
                throw new InvalidDataException("A global chance modifier requires an identifier.");
            var index = DatabaseAPI.Database.EffectIds.FindIndex(item => item.Equals((string)target, StringComparison.Ordinal));
            if (index < 0) throw new InvalidDataException("The selected global chance modifier is no longer available.");
            DatabaseAPI.Database.EffectIds[index] = RequiredString(modifierValue, "Identifier");
            return;
        }

        foreach (var value in values.EnumerateObject())
        {
            if (!allowed.Contains(value.Name))
                throw new InvalidDataException($"'{value.Name}' is not editable in the {section} workspace.");
            SetEditorMember(target, value.Name, value.Value, UsesOneBasedEditorLevel(section, value.Name));
        }
    }

    private static void ApplyEffectValues(IPower power, JsonElement request)
    {
        if (!request.TryGetProperty("effects", out var effects) || effects.ValueKind != JsonValueKind.Array)
            return;

        var sourceEffects = power.Effects;
        var nextUniqueId = sourceEffects.Length == 0 ? 1 : sourceEffects.Max(effect => effect.UniqueID) + 1;
        var sourceUses = new Dictionary<int, int>();
        var rebuilt = new List<IEffect>();
        var allowed = EffectMemberGroups().SelectMany(group => group.Members).ToHashSet(StringComparer.Ordinal);
        foreach (var effectPayload in effects.EnumerateArray())
        {
            var sourceIndex = -1;
            var hasSourceIndex = effectPayload.TryGetProperty("sourceIndex", out var sourceIndexValue) &&
                                 sourceIndexValue.TryGetInt32(out sourceIndex);
            if (!hasSourceIndex && effectPayload.TryGetProperty("index", out var legacyIndexValue) &&
                legacyIndexValue.TryGetInt32(out var legacyIndex))
                sourceIndex = legacyIndex;
            else if (!hasSourceIndex)
                sourceIndex = -1;

            if (sourceIndex < -1 || sourceIndex >= sourceEffects.Length)
                throw new InvalidDataException("The edited effect no longer matches this power.");
            if (!effectPayload.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Effect {rebuilt.Count + 1} has no editable values.");

            IEffect effect;
            if (sourceIndex >= 0)
            {
                effect = (IEffect)sourceEffects[sourceIndex].Clone();
                sourceUses.TryGetValue(sourceIndex, out var useCount);
                sourceUses[sourceIndex] = useCount + 1;
                if (useCount > 0) effect.UniqueID = nextUniqueId++;
            }
            else
            {
                effect = NewEffectTemplate();
                effect.UniqueID = nextUniqueId++;
            }

            foreach (var value in values.EnumerateObject())
            {
                if (!allowed.Contains(value.Name))
                    throw new InvalidDataException($"'{value.Name}' is not an editable effect field.");
                if (value.Name.StartsWith("Expressions.", StringComparison.Ordinal))
                {
                    var expressionName = value.Name["Expressions.".Length..];
                    var expressionProperty = typeof(Expressions).GetProperty(expressionName)
                                             ?? throw new InvalidDataException($"Unknown effect expression '{expressionName}'.");
                    expressionProperty.SetValue(effect.Expressions, ReadEditorString(value.Value));
                }
                else
                {
                    SetEditorMember(effect, value.Name, value.Value, false);
                }
            }

            effect.PowerFullName = power.FullName;
            effect.SetPower(power);
            effect.NormalizeConditionState();
            rebuilt.Add(effect);
        }

        power.Effects = rebuilt.ToArray();
    }

    private static void SetEditorMember(object target, string member, JsonElement value, bool oneBasedLevel)
    {
        var memberInfo = FindEditableMember(target.GetType(), member)
                         ?? throw new InvalidDataException($"Editable member '{member}' is unavailable on {target.GetType().Name}.");
        var targetType = memberInfo switch
        {
            PropertyInfo property => property.PropertyType,
            FieldInfo field => field.FieldType,
            _ => throw new InvalidDataException($"Unsupported editable member '{member}'.")
        };
        var converted = ConvertEditorValue(value, targetType, oneBasedLevel);
        switch (memberInfo)
        {
            case PropertyInfo property:
                property.SetValue(target, converted);
                break;
            case FieldInfo field:
                field.SetValue(target, converted);
                break;
        }
    }

    private static MemberInfo? FindEditableMember(Type targetType, string member) =>
        targetType.GetProperty(member, BindingFlags.Instance | BindingFlags.Public) as MemberInfo ??
        targetType.GetField(member, BindingFlags.Instance | BindingFlags.Public);

    private static object? ConvertEditorValue(JsonElement value, Type targetType, bool oneBasedLevel)
    {
        var type = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (type == typeof(string)) return ReadEditorString(value);
        if (type == typeof(bool))
            return value.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? value.GetBoolean()
                : bool.Parse(ReadEditorString(value));
        if (type.IsEnum)
            return Enum.Parse(type, ReadEditorString(value), true);
        if (type == typeof(string[])) return SplitEditorValues(ReadEditorString(value));
        if (type == typeof(int[])) return SplitEditorValues(ReadEditorString(value))
            .Select(item => int.Parse(item, NumberStyles.Integer, CultureInfo.InvariantCulture)).ToArray();
        if (type == typeof(List<string>)) return SplitEditorValues(ReadEditorString(value)).ToList();
        if (type == typeof(List<int>)) return SplitEditorValues(ReadEditorString(value))
            .Select(item => int.Parse(item, NumberStyles.Integer, CultureInfo.InvariantCulture)).ToList();

        var text = ReadEditorString(value);
        if (type == typeof(int))
        {
            var parsed = int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
            return oneBasedLevel ? parsed - 1 : parsed;
        }
        if (type == typeof(float)) return float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (type == typeof(double)) return double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (type == typeof(long)) return long.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);
        throw new InvalidDataException($"The unified editor cannot convert a {type.Name} field.");
    }

    private static string ReadEditorString(JsonElement value) => value.ValueKind == JsonValueKind.String
        ? value.GetString() ?? string.Empty
        : value.ToString();

    private static string RequiredString(JsonElement value, string label)
    {
        var result = ReadEditorString(value).Trim();
        return result.Length == 0 ? throw new InvalidDataException($"{label} cannot be empty.") : result;
    }

    private static string[] SplitEditorValues(string value) => value
        .Split([',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string FormatEditorValue(object? value, int numericOffset)
    {
        if (value is null) return string.Empty;
        if (numericOffset != 0 && value is int number) return (number + numericOffset).ToString(CultureInfo.InvariantCulture);
        if (value is bool boolean) return boolean ? "true" : "false";
        if (value is IEnumerable<string> strings) return string.Join(", ", strings);
        if (value is IEnumerable<int> numbers) return string.Join(", ", numbers);
        if (value is IFormattable formattable) return formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty;
        return value.ToString() ?? string.Empty;
    }

    private static bool UsesOneBasedEditorLevel(string section, string member) =>
        member is "LevelMin" or "LevelMax" && section is "enhancements" or "sets" or "salvage";

    private static bool IsNumberType(Type type) => type == typeof(byte) || type == typeof(short) ||
                                                   type == typeof(int) || type == typeof(long) ||
                                                   type == typeof(float) || type == typeof(double) ||
                                                   type == typeof(decimal);

    private static bool IsDelimitedType(Type type) => type == typeof(string[]) || type == typeof(int[]) ||
                                                      type == typeof(List<string>) || type == typeof(List<int>);

    private static bool IsLongEditorText(string member) => member.Contains("Desc", StringComparison.OrdinalIgnoreCase) ||
                                                           member.Contains("Description", StringComparison.OrdinalIgnoreCase);

    private static string EditorLabel(string member)
    {
        var builder = new StringBuilder(member.Length + 8);
        for (var index = 0; index < member.Length; index++)
        {
            var character = member[index];
            if (index > 0 && char.IsUpper(character) && !char.IsUpper(member[index - 1])) builder.Append(' ');
            builder.Append(character);
        }
        var label = builder.ToString()
            .Replace("UID", "UID", StringComparison.Ordinal)
            .Replace("Pv Mode", "PvP/PvE mode", StringComparison.Ordinal)
            .Replace("To Who", "Recipient", StringComparison.Ordinal)
            .Replace("n Magnitude", "Magnitude", StringComparison.Ordinal)
            .Replace("n Duration", "Duration", StringComparison.Ordinal);
        return char.ToUpperInvariant(label[0]) + label[1..];
    }
}
