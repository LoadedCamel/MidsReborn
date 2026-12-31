using System.Security.Cryptography;
using System.Text.Json;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

internal sealed class OmniRecordNormalizer
{
    private readonly OmniSchemaAudit? _schemaAudit;

    public OmniRecordNormalizer(OmniSchemaAudit? schemaAudit = null)
    {
        _schemaAudit = schemaAudit;
    }

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 256
    };

    public async Task<IReadOnlyList<NormalizedOmniFile>> ReadAsync(string exportRoot, string path, CancellationToken cancellationToken)
    {
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(bytes, JsonOptions);
        var relativePath = Path.GetRelativePath(exportRoot, path).Replace('\\', '/');
        _schemaAudit?.AuditDocument(relativePath, document.RootElement);
        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            return NormalizeArray(relativePath, document.RootElement, bytes);
        }

        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var classification = Classify(relativePath, document.RootElement);
        if (classification is null)
        {
            return [];
        }

        return [CreateNormalized(relativePath, document.RootElement, classification.Value, bytes)];
    }

    private static IReadOnlyList<NormalizedOmniFile> NormalizeArray(string relativePath, JsonElement root, byte[] fileBytes)
    {
        var stem = Path.GetFileNameWithoutExtension(relativePath);
        if (stem is "diagnostics" or "entity_names")
        {
            return [];
        }

        if (stem == "set_bonuses")
        {
            var records = new List<NormalizedOmniFile>();
            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var name = FirstString(item, "name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var itemBytes = System.Text.Encoding.UTF8.GetBytes(item.GetRawText());
                records.Add(CreateNormalized(
                    $"{relativePath}#{name}",
                    item,
                    new Classification(RecordKind.SetBonus, new DataKey("set-bonus", name).Value, "set-bonus"),
                    itemBytes));
            }

            return records;
        }

        var kind = stem == "gcm" ? RecordKind.CalculationRule : RecordKind.Metadata;
        var classification = new Classification(kind, new DataKey("metadata", stem).Value, "metadata");
        var record = new PackageRecord
        {
            Key = classification.Key,
            Kind = classification.Kind,
            InternalName = stem,
            DisplayName = stem,
            SourcePath = relativePath,
            SourceHash = Convert.ToHexString(SHA256.HashData(fileBytes)).ToLowerInvariant(),
            Visibility = RecordVisibility.HiddenDependency,
            Properties = [new DataProperty { Name = "items", Value = root.ToDataValue() }]
        };
        return [new NormalizedOmniFile(record, classification.Category)];
    }

    private static NormalizedOmniFile CreateNormalized(
        string relativePath,
        JsonElement root,
        Classification classification,
        byte[] sourceBytes)
    {
        var internalName = FirstString(root, "full_name", "display_fullname", "internal_name", "canonical_id", "record_id", "name", "storage_key");
        if (string.IsNullOrWhiteSpace(internalName))
        {
            // Provider-wide tables such as attribmods.json and the root metadata
            // files do not carry a record-level name.  Their stable DataKey is the
            // typed identity, so use that identity rather than compiling a blank
            // runtime name and later reporting the record as silently dropped.
            internalName = DataKey.Parse(classification.Key).Identity;
        }

        var displayName = FirstString(root, "display_name", "name", "internal_name");
        if (string.IsNullOrWhiteSpace(displayName)) displayName = internalName;
        var record = new PackageRecord
        {
            Key = classification.Key,
            Kind = classification.Kind,
            InternalName = internalName,
            DisplayName = displayName,
            SourcePath = relativePath,
            SourceHash = Convert.ToHexString(SHA256.HashData(sourceBytes)).ToLowerInvariant(),
            Playable = GetBoolean(root, "playable"),
            Visibility = RecordVisibility.HiddenDependency,
            Properties = root.EnumerateObject()
                .Select(p => new DataProperty { Name = p.Name, Value = p.Value.ToDataValue() })
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .ToList()
        };

        if (classification.Category.Equals("power-category", StringComparison.OrdinalIgnoreCase))
        {
            record.Properties.Add(new DataProperty { Name = "record_type", Value = DataValue.From("power_category") });
            record.Properties = record.Properties.OrderBy(property => property.Name, StringComparer.Ordinal).ToList();
        }

        AddExpressionContracts(record);
        return new NormalizedOmniFile(record, classification.Category);
    }

    public static string ReadSourceRevision(string sourceDirectory) =>
        OmniSourceGuard.ReadSourceRevision(sourceDirectory);

    private static Classification? Classify(string relativePath, JsonElement root)
    {
        var segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var fileName = Path.GetFileName(relativePath);
        var stem = Path.GetFileNameWithoutExtension(relativePath);
        var top = segments[0].ToLowerInvariant();

        if (top == "powers")
        {
            if (segments.Length == 1 || segments.Length == 2 && fileName.Equals("index.json", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (fileName.Equals("index.json", StringComparison.OrdinalIgnoreCase))
            {
                if (segments.Length == 3)
                {
                    var categoryName = FirstString(root, "name", "display_name");
                    if (string.IsNullOrWhiteSpace(categoryName)) return null;
                    return new Classification(
                        RecordKind.Metadata,
                        new DataKey("metadata", $"power-category.{categoryName}").Value,
                        "power-category");
                }

                if (segments.Length < 4)
                {
                    return null;
                }

                var fullName = FirstString(root, "display_fullname");
                if (string.IsNullOrWhiteSpace(fullName))
                {
                    fullName = $"{segments[^3]}.{FirstString(root, "name")}";
                }

                return new Classification(RecordKind.Powerset, new DataKey("powerset", fullName).Value, fullName.Split('.')[0]);
            }

            var powerName = FirstString(root, "full_name");
            return string.IsNullOrWhiteSpace(powerName)
                ? null
                : new Classification(RecordKind.Power, new DataKey("power", powerName).Value, powerName.Split('.')[0]);
        }

        if (fileName.Equals("index.json", StringComparison.OrdinalIgnoreCase))
        {
            if (top == "enhancements" && segments.Length >= 3)
            {
                var catalogName = FirstString(root, "name", "display_name");
                return string.IsNullOrWhiteSpace(catalogName)
                    ? null
                    : new Classification(
                        RecordKind.Metadata,
                        new DataKey("metadata", $"enhancement-catalog.{catalogName}").Value,
                        "enhancement-catalog");
            }

            return null;
        }

        return top switch
        {
            "archetypes" => Create(RecordKind.Archetype, "archetype", FirstString(root, "internal_name", "name")),
            "enhancements" => CreateFromExternalId(RecordKind.Enhancement, "enhancement", FirstString(root, "canonical_id"), FirstString(root, "enhancement_type")),
            "enhancement_sets" => Create(RecordKind.EnhancementSet, "enhancement-set", FirstString(root, "name", "canonical_id")),
            "entities" => Create(RecordKind.Entity, "entity", FirstString(root, "internal_name", "name")),
            "group_memberships" => Create(RecordKind.GroupMembership, "mutex-group", FirstString(root, "group", "name")),
            "recharge_groups" => Create(RecordKind.RechargeGroup, "recharge-group", FirstString(root, "group", "name")),
            "recipes" => CreateFromExternalId(RecordKind.Recipe, "recipe", FirstString(root, "record_id")),
            "salvage" => CreateFromExternalId(RecordKind.Salvage, "salvage", FirstString(root, "record_id")),
            "tables" => CreateClassTable(root, stem),
            "tags" or "entity_tags" => new Classification(RecordKind.Metadata, new DataKey(top.TrimEnd('s'), stem).Value, top),
            _ when segments.Length == 1 => ClassifyRootFile(stem),
            _ => null
        };
    }

    private static Classification? ClassifyRootFile(string stem)
    {
        var kind = stem switch
        {
            "attribmods" or "enhancement_diversification" or "enhancement_effectiveness" or "enhancement_exemplar_scaling" or "gcm" => RecordKind.CalculationRule,
            "progression_schedules" => RecordKind.Progression,
            "set_bonuses" => RecordKind.SetBonus,
            "attribute_names" or "enhancement_set_groups" or "set_conversions" => RecordKind.Metadata,
            "diagnostics" or "entity_names" => RecordKind.Unknown,
            _ => RecordKind.Metadata
        };

        return kind == RecordKind.Unknown
            ? null
            : new Classification(kind, new DataKey(kind == RecordKind.SetBonus ? "set-bonus" : "metadata", stem).Value, "metadata");
    }

    private static Classification? Create(RecordKind kind, string? prefix, string identity, string category = "")
    {
        if (string.IsNullOrWhiteSpace(identity))
        {
            return null;
        }

        var key = prefix is null && DataKey.TryParse(identity, out var existing)
            ? existing.Value
            : new DataKey(prefix ?? kind.ToString(), identity).Value;
        return new Classification(kind, key, category);
    }

    private static Classification? CreateFromExternalId(RecordKind kind, string prefix, string externalId, string category = "")
    {
        if (string.IsNullOrWhiteSpace(externalId)) return null;
        var identity = DataKey.TryParse(externalId, out var parsed) ? parsed.Identity : externalId;
        return new Classification(kind, new DataKey(prefix, identity).Value, category);
    }

    private static Classification CreateClassTable(JsonElement root, string fallbackName)
    {
        var ownerDomain = FirstString(root, "owner_domain");
        var name = FirstString(root, "name", "internal_name");
        if (string.IsNullOrWhiteSpace(ownerDomain)) ownerDomain = "unknown";
        if (string.IsNullOrWhiteSpace(name)) name = fallbackName;
        return new Classification(
            RecordKind.ClassTable,
            new DataKey("class-table", $"{ownerDomain}.{name}").Value,
            "tables");
    }

    private static void AddExpressionContracts(PackageRecord record)
    {
        foreach (var property in record.Properties)
        {
            AddExpressionContracts(record, property.Value, property.Name, property.Name);
        }

        record.Requirements = record.Requirements
            .GroupBy(condition => (condition.Context, condition.RawExpression))
            .Select(group => group.First())
            .OrderBy(condition => condition.Context, StringComparer.Ordinal)
            .ThenBy(condition => condition.RawExpression, StringComparer.Ordinal)
            .ToList();
        record.Conditions = record.Conditions
            .GroupBy(condition => (condition.Context, condition.RawExpression))
            .Select(group => group.First())
            .OrderBy(condition => condition.Context, StringComparer.Ordinal)
            .ThenBy(condition => condition.RawExpression, StringComparer.Ordinal)
            .ToList();
    }

    // Builder exclusions can remove a source effect group after normalization.
    // Its indexed expression paths must then describe the compiled group list.
    internal static void RebuildExpressionContracts(PackageRecord record)
    {
        record.Requirements.Clear();
        record.Conditions.Clear();
        AddExpressionContracts(record);
    }

    private static void AddExpressionContracts(
        PackageRecord record,
        DataValue value,
        string path,
        string propertyName)
    {
        var destination = GetExpressionDestination(record, path, propertyName);
        if (destination is not null)
        {
            var expression = ReadExpression(value);
            if (!string.IsNullOrWhiteSpace(expression))
            {
                (destination == ExpressionDestination.Condition ? record.Conditions : record.Requirements)
                    .Add(CreateExpression(
                        path,
                        expression,
                        forceReportOnly: destination == ExpressionDestination.ReportOnlyRequirement));
            }
            return;
        }

        foreach (var property in value.Properties)
        {
            AddExpressionContracts(record, property.Value, $"{path}.{property.Name}", property.Name);
        }

        for (var index = 0; index < value.Items.Count; index++)
            AddExpressionContracts(record, value.Items[index], $"{path}[{index}]", propertyName);
    }

    private static ExpressionDestination? GetExpressionDestination(PackageRecord record, string path, string propertyName)
    {
        if (record.Kind == RecordKind.Power)
        {
            if (path.Equals("requires", StringComparison.OrdinalIgnoreCase) ||
                propertyName.Equals("activate_requires", StringComparison.OrdinalIgnoreCase) ||
                propertyName.Equals("target_requires", StringComparison.OrdinalIgnoreCase) ||
                propertyName.Equals("server_tray_requires", StringComparison.OrdinalIgnoreCase) ||
                propertyName.Equals("confirm_requires", StringComparison.OrdinalIgnoreCase) ||
                propertyName.Equals("slot_requires", StringComparison.OrdinalIgnoreCase))
                return ExpressionDestination.Requirement;

            // reward_requires controls whether the game may issue this power or
            // inspiration. It is useful catalog/provenance evidence, but it is
            // not an activation or effect-calculation predicate in a static
            // build. Preserve it as a typed report-only requirement.
            if (path.Equals("reward_requires", StringComparison.OrdinalIgnoreCase))
                return ExpressionDestination.ReportOnlyRequirement;

            if (propertyName.Equals("requires", StringComparison.OrdinalIgnoreCase) ||
                IsCalculationExpressionField(propertyName))
                return ExpressionDestination.Condition;
        }

        if (record.Kind == RecordKind.Powerset && path.Equals("requires", StringComparison.OrdinalIgnoreCase))
            return ExpressionDestination.Requirement;

        if (record.Kind == RecordKind.Enhancement && propertyName.Equals("slot_requires", StringComparison.OrdinalIgnoreCase))
            return ExpressionDestination.Requirement;

        if (record.Kind is RecordKind.EnhancementSet or RecordKind.SetBonus &&
            propertyName.Equals("requires", StringComparison.OrdinalIgnoreCase))
            return ExpressionDestination.Condition;

        if (record.Kind == RecordKind.Metadata &&
            record.TryGetProperty("record_type", out var recordType) &&
            recordType.StringOrEmpty().Equals("power_category", StringComparison.OrdinalIgnoreCase) &&
            propertyName.Equals("requires", StringComparison.OrdinalIgnoreCase))
            return ExpressionDestination.Requirement;

        return null;
    }

    private static bool IsCalculationExpressionField(string propertyName) => propertyName.Equals("requires_expression", StringComparison.OrdinalIgnoreCase) ||
        propertyName.Equals("jit_requires", StringComparison.OrdinalIgnoreCase) ||
        propertyName.Equals("magnitude_expression", StringComparison.OrdinalIgnoreCase) ||
        propertyName.Equals("duration_expression", StringComparison.OrdinalIgnoreCase) ||
        propertyName.Equals("highlight_expression", StringComparison.OrdinalIgnoreCase) ||
        propertyName.Equals("chain_effect_expr", StringComparison.OrdinalIgnoreCase) ||
        propertyName.Equals("chain_target_expr", StringComparison.OrdinalIgnoreCase) ||
        propertyName.Equals("max_targets_expression", StringComparison.OrdinalIgnoreCase);

    private static string ReadExpression(DataValue value)
    {
        if (value.Kind == DataValueKind.String) return value.StringValue.Trim();
        if (value.Kind != DataValueKind.List || value.Items.Any(item => item.Kind != DataValueKind.String))
            return string.Empty;
        return string.Join(' ', value.Items.Select(item => item.StringValue)).Trim();
    }

    private static AdvancedConditionContract CreateExpression(
        string context,
        string expression,
        bool forceReportOnly = false)
    {
        var parsed = OmniExpressionParser.Parse(expression);
        return new AdvancedConditionContract
        {
            Context = context,
            EvaluationMode = parsed.UnsupportedTokens.Count > 0
                ? EvaluationMode.Unsupported
                : forceReportOnly
                    ? EvaluationMode.ReportOnly
                    : parsed.EvaluationMode,
            RawExpression = expression,
            ExpressionTree = parsed.Tree,
            Explanation = parsed.UnsupportedTokens.Count == 0
                ? forceReportOnly
                    ? "Parsed as a typed acquisition/reporting requirement; it is preserved as evidence and does not gate playable calculations."
                    : "Parsed from the provider expression into a typed AST without legacy Requirement conversion."
                : $"Unsupported provider expression syntax: {string.Join("; ", parsed.UnsupportedTokens)}"
        };
    }

    private static string FirstString(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            {
                var text = value.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }

        return string.Empty;
    }

    private static bool GetBoolean(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    }

    private readonly record struct Classification(RecordKind Kind, string Key, string Category);
    private enum ExpressionDestination
    {
        Requirement,
        ReportOnlyRequirement,
        Condition
    }
}

internal sealed record NormalizedOmniFile(PackageRecord Record, string Category);
