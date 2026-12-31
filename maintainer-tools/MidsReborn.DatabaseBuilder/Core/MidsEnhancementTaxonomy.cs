using System.Reflection;
using System.Text.Json;

namespace MidsReborn.DatabaseBuilder.Core;

internal sealed class MidsEnhancementTaxonomy
{
    private const string ResourceName = "MidsReborn.DatabaseBuilder.Core.Inputs.Mids.mids-enhancement-taxonomy-v1.json";
    private static readonly Lazy<MidsEnhancementTaxonomy> CurrentValue = new(Load);

    public static MidsEnhancementTaxonomy Current => CurrentValue.Value;

    public HashSet<string> UniqueSuperiorSetFamilies { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> UniqueAttunedSetFamilies { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> UniqueEnhancements { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> StealthMutexEnhancements { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> PairedMutexExclusions { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> PvpSetFamilies { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> CanonicalEnhancementClasses { get; } = [];
    public List<string> CanonicalSetTypes { get; } = [];
    public Dictionary<string, string[]> ClassicLogicalEnhancements { get; } = new(StringComparer.OrdinalIgnoreCase);

    private static MidsEnhancementTaxonomy Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
                           ?? throw new InvalidOperationException($"Embedded enhancement taxonomy '{ResourceName}' was not found.");
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (!root.GetProperty("identity").GetString()!.Equals("mids-enhancement-taxonomy-v1", StringComparison.Ordinal))
            throw new InvalidDataException("The embedded enhancement taxonomy has an unsupported identity.");

        var taxonomy = new MidsEnhancementTaxonomy();
        AddOrderedValues(root, "canonicalEnhancementClasses", taxonomy.CanonicalEnhancementClasses);
        AddOrderedValues(root, "canonicalSetTypes", taxonomy.CanonicalSetTypes);
        AddClassicLogicalEnhancements(root, taxonomy.ClassicLogicalEnhancements);
        AddValues(root, "uniqueSuperiorSetFamilies", taxonomy.UniqueSuperiorSetFamilies);
        AddValues(root, "uniqueAttunedSetFamilies", taxonomy.UniqueAttunedSetFamilies);
        AddValues(root, "uniqueEnhancements", taxonomy.UniqueEnhancements);
        AddValues(root, "stealthMutexEnhancements", taxonomy.StealthMutexEnhancements);
        AddValues(root, "pairedMutexExclusions", taxonomy.PairedMutexExclusions);
        AddValues(root, "pvpSetFamilies", taxonomy.PvpSetFamilies);
        return taxonomy;
    }

    private static void AddClassicLogicalEnhancements(
        JsonElement root,
        IDictionary<string, string[]> destination)
    {
        if (!root.TryGetProperty("classicLogicalEnhancements", out var values) || values.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("The embedded enhancement taxonomy is missing 'classicLogicalEnhancements'.");

        foreach (var value in values.EnumerateArray())
        {
            var identity = RequiredString(value, "identity");
            var presentation = new[]
            {
                RequiredString(value, "displayName"),
                RequiredString(value, "shortName"),
                RequiredString(value, "icon")
            };
            if (!destination.TryAdd(identity, presentation))
                throw new InvalidDataException($"The embedded enhancement taxonomy contains duplicate classic identity '{identity}'.");
        }
    }

    private static string RequiredString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) ||
            value.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidDataException($"The embedded enhancement taxonomy contains an invalid classic '{propertyName}'.");
        return value.GetString()!;
    }

    private static void AddOrderedValues(JsonElement root, string propertyName, ICollection<string> destination)
    {
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!root.TryGetProperty(propertyName, out var values) || values.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"The embedded enhancement taxonomy is missing '{propertyName}'.");
        foreach (var value in values.EnumerateArray())
        {
            var text = value.GetString();
            if (string.IsNullOrWhiteSpace(text) || !unique.Add(text))
                throw new InvalidDataException($"The embedded enhancement taxonomy contains an invalid or duplicate '{propertyName}' entry.");
            destination.Add(text);
        }
    }

    private static void AddValues(JsonElement root, string propertyName, ISet<string> destination)
    {
        if (!root.TryGetProperty(propertyName, out var values) || values.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"The embedded enhancement taxonomy is missing '{propertyName}'.");
        foreach (var value in values.EnumerateArray())
        {
            var text = value.GetString();
            if (string.IsNullOrWhiteSpace(text) || !destination.Add(text))
                throw new InvalidDataException($"The embedded enhancement taxonomy contains an invalid or duplicate '{propertyName}' entry.");
        }
    }
}
