using Newtonsoft.Json;

namespace Mids_Reborn.Core.Omni;

public sealed class OmniClassAttributeTable
{
    public string ClassName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string PrimaryCategory { get; set; } = string.Empty;
    public string SecondaryCategory { get; set; } = string.Empty;
    public bool Playable { get; set; }

    public Dictionary<string, float> Base { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float> Min { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float[]> Max { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float[]> MaxMax { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float> StrengthMin { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float[]> StrengthMax { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float> ResistanceMin { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float[]> ResistanceMax { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float> DiminishingStrength { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float> DiminishingStrengthOuter { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float> DiminishingCurrent { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float> DiminishingCurrentOuter { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float> DiminishingResistance { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float> DiminishingResistanceOuter { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, float[]> NamedTables { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public bool HasAttributes => Base.Count > 0 || Max.Count > 0 || MaxMax.Count > 0 || NamedTables.Count > 0;

    // The source keeps damage, defense and elusivity channels as named vectors.
    // Their keys are flattened as "damage_type.smashing" in the import DTO.
    [JsonIgnore]
    public bool HasNamedDamageStrengthCaps => StrengthMax.Any(item =>
        item.Key.StartsWith("damage_type.", StringComparison.OrdinalIgnoreCase) &&
        !item.Key.StartsWith("damage_type.index_", StringComparison.OrdinalIgnoreCase) &&
        item.Value.Length > 0);

    [JsonIgnore]
    public bool HasNamedDamageResistanceCaps => ResistanceMax.Any(item =>
        item.Key.StartsWith("damage_type.", StringComparison.OrdinalIgnoreCase) &&
        !item.Key.StartsWith("damage_type.index_", StringComparison.OrdinalIgnoreCase) &&
        item.Value.Length > 0);

    // Some server slots have no published name. Keep their index_N values and
    // expose them for import reports instead of silently treating them as named.
    [JsonIgnore]
    public IReadOnlyList<string> IndexedChannels =>
        Base.Keys.Concat(Min.Keys).Concat(Max.Keys).Concat(MaxMax.Keys)
            .Concat(StrengthMin.Keys).Concat(StrengthMax.Keys)
            .Concat(ResistanceMin.Keys).Concat(ResistanceMax.Keys)
            .Concat(DiminishingStrength.Keys).Concat(DiminishingStrengthOuter.Keys)
            .Concat(DiminishingCurrent.Keys).Concat(DiminishingCurrentOuter.Keys)
            .Concat(DiminishingResistance.Keys).Concat(DiminishingResistanceOuter.Keys)
            .Where(key => key.Contains(".index_", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public float? GetBase(string attribute)
    {
        return Base.TryGetValue(attribute, out var value) ? value : null;
    }

    public float? GetMax(string attribute, int level)
    {
        return GetLeveledValue(Max, attribute, level);
    }

    public float? GetMaxMax(string attribute, int level)
    {
        return GetLeveledValue(MaxMax, attribute, level);
    }

    public float? GetStrengthMax(string attribute, int level)
    {
        return GetLeveledValue(StrengthMax, attribute, level);
    }

    public float? GetResistanceMax(string attribute, int level)
    {
        return GetLeveledValue(ResistanceMax, attribute, level);
    }

    public float? GetNamedTableValue(string tableName, int level)
    {
        return GetLeveledValue(NamedTables, tableName, level);
    }

    public float? GetNamedTableValueZeroBased(string tableName, int zeroBasedLevel)
    {
        if (!NamedTables.TryGetValue(tableName, out var values) || values.Length == 0)
        {
            return null;
        }

        var index = Math.Clamp(zeroBasedLevel, 0, values.Length - 1);
        return values[index];
    }

    private static float? GetLeveledValue(IReadOnlyDictionary<string, float[]> table, string key, int level)
    {
        if (!table.TryGetValue(key, out var values) || values.Length == 0)
        {
            return null;
        }

        var index = Math.Clamp(level, 1, values.Length) - 1;
        return values[index];
    }
}
