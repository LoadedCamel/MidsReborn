using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed record BuildTranslationTargetMetadata(
    string ClassName,
    string ContainerName,
    string Variant,
    string TypeLabel,
    string SetName)
{
    private static readonly IReadOnlyDictionary<string, string> ArchetypePrefixes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Arachnos_Soldiers"] = "Arachnos Soldier",
            ["Blaster"] = "Blaster",
            ["Brute"] = "Brute",
            ["Controller"] = "Controller",
            ["Corruptor"] = "Corruptor",
            ["Defender"] = "Defender",
            ["Dominator"] = "Dominator",
            ["Mastermind"] = "Mastermind",
            ["Peacebringer"] = "Peacebringer",
            ["Scrapper"] = "Scrapper",
            ["Sentinel"] = "Sentinel",
            ["Stalker"] = "Stalker",
            ["Tanker"] = "Tanker",
            ["Warshade"] = "Warshade",
            ["Widow"] = "Widow"
        };

    public static BuildTranslationTargetMetadata Create(
        ProviderPackage package,
        PackageRecord record,
        IReadOnlyList<PowerProjection>? placements) =>
        new BuildTranslationTargetMetadataResolver(package).Resolve(record, placements);

    internal static string ArchetypeLabel(string sourceCategory)
    {
        foreach (var (prefix, displayName) in ArchetypePrefixes.OrderByDescending(item => item.Key.Length))
        {
            if (sourceCategory.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
                sourceCategory.StartsWith(prefix + "_", StringComparison.OrdinalIgnoreCase))
                return displayName;
        }

        return string.Empty;
    }

    internal static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;

    internal static string Humanize(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        return value.Replace('_', ' ').Trim();
    }
}

internal sealed class BuildTranslationTargetMetadataResolver
{
    private readonly IReadOnlyDictionary<string, PackageRecord> _records;
    private readonly IReadOnlyDictionary<string, EnhancementContract> _enhancements;
    private readonly IReadOnlyDictionary<string, EnhancementClassContract> _classes;
    private readonly IReadOnlyDictionary<string, EnhancementSetContract> _sets;
    private readonly IReadOnlyDictionary<string, EnhancementSetTypeContract> _setTypes;

    public BuildTranslationTargetMetadataResolver(ProviderPackage package)
    {
        _records = package.Records
            .GroupBy(item => item.Key, DataKeyComparer.Instance)
            .ToDictionary(group => group.Key, group => group.First(), DataKeyComparer.Instance);
        _enhancements = package.EnhancementCatalog.Enhancements
            .GroupBy(item => item.Key, DataKeyComparer.Instance)
            .ToDictionary(group => group.Key, group => group.First(), DataKeyComparer.Instance);
        _classes = package.EnhancementCatalog.Classes
            .GroupBy(item => item.Key, DataKeyComparer.Instance)
            .ToDictionary(group => group.Key, group => group.First(), DataKeyComparer.Instance);
        _sets = package.EnhancementCatalog.Sets
            .GroupBy(item => item.Key, DataKeyComparer.Instance)
            .ToDictionary(group => group.Key, group => group.First(), DataKeyComparer.Instance);
        _setTypes = package.EnhancementCatalog.SetTypes
            .GroupBy(item => item.Key, DataKeyComparer.Instance)
            .ToDictionary(group => group.Key, group => group.First(), DataKeyComparer.Instance);
    }

    public BuildTranslationTargetMetadata Resolve(
        PackageRecord record,
        IReadOnlyList<PowerProjection>? placements)
    {
        return record.Kind switch
        {
            RecordKind.Power => ForPower(record, placements),
            RecordKind.Enhancement => ForEnhancement(record),
            RecordKind.EnhancementSet => ForEnhancementSet(record),
            _ => new(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty)
        };
    }

    private BuildTranslationTargetMetadata ForPower(
        PackageRecord record,
        IReadOnlyList<PowerProjection>? placements)
    {
        if (!DataKey.TryParse(record.Key, out var key))
            return new(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);

        var identityParts = key.Identity.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var sourceCategory = identityParts.ElementAtOrDefault(0) ?? string.Empty;
        var className = BuildTranslationTargetMetadata.ArchetypeLabel(sourceCategory);

        var containerKey = placements?.Select(item => item.ContainerKey)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        if (string.IsNullOrWhiteSpace(containerKey) && identityParts.Length >= 2)
            containerKey = new DataKey("powerset", $"{identityParts[0]}.{identityParts[1]}").Value;

        _records.TryGetValue(containerKey ?? string.Empty, out var container);
        var containerName = container is null || container.Kind != RecordKind.Powerset
            ? BuildTranslationTargetMetadata.Humanize(identityParts.ElementAtOrDefault(1) ?? string.Empty)
            : BuildTranslationTargetMetadata.FirstNonEmpty(container.DisplayName, container.InternalName, container.Key);

        return new(className, containerName, string.Empty, string.Empty, string.Empty);
    }

    private BuildTranslationTargetMetadata ForEnhancement(PackageRecord record)
    {
        if (!_enhancements.TryGetValue(record.Key, out var enhancement))
            return new(string.Empty, string.Empty, string.Empty, "Enhancement", string.Empty);

        var variant = enhancement.Superior ? "Superior" : enhancement.Attuned ? "Attuned" : string.Empty;
        var className = string.Join(", ", enhancement.ClassKeys
            .Select(key => _classes.TryGetValue(key, out var item)
                ? BuildTranslationTargetMetadata.FirstNonEmpty(item.DisplayName, item.ShortName, item.InternalName)
                : BuildTranslationTargetMetadata.Humanize(DataKey.TryParse(key, out var parsed) ? parsed.Identity : key))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase));
        _sets.TryGetValue(enhancement.SetKey, out var set);
        var setName = set is null
            ? string.Empty
            : BuildTranslationTargetMetadata.FirstNonEmpty(set.DisplayName, set.ShortName, set.Uid);

        var typeLabel = enhancement.Kind switch
        {
            EnhancementRuntimeKind.SpecialOrigin => "Special Origin",
            EnhancementRuntimeKind.None => "Enhancement",
            _ => BuildTranslationTargetMetadata.Humanize(enhancement.Kind.ToString())
        };
        return new(className, string.Empty, variant, typeLabel, setName);
    }

    private BuildTranslationTargetMetadata ForEnhancementSet(PackageRecord record)
    {
        if (!_sets.TryGetValue(record.Key, out var set))
            return new(string.Empty, string.Empty, string.Empty, "Enhancement Set", string.Empty);

        _setTypes.TryGetValue(set.SetTypeKey, out var setType);
        var typeLabel = setType is null
            ? "Enhancement Set"
            : BuildTranslationTargetMetadata.FirstNonEmpty(setType.Name, setType.ShortName, "Enhancement Set");
        return new(string.Empty, string.Empty, string.Empty, typeLabel,
            BuildTranslationTargetMetadata.FirstNonEmpty(set.DisplayName, set.ShortName, set.Uid));
    }
}
