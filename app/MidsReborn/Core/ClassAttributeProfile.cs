using System.Collections.Immutable;
using Mids_Reborn.Core.Omni;

namespace Mids_Reborn.Core;

/// <summary>
/// An immutable snapshot of a server class's named attribute tables. Combat levels
/// passed to the lookup methods are zero-based, as they are in planner math.
/// OmniClassAttributeTable remains the mutable import and editor record.
/// </summary>
public sealed class ClassAttributeProfile
{
    private ClassAttributeProfile(OmniClassAttributeTable source)
    {
        ClassName = source.ClassName;
        DisplayName = source.DisplayName;
        PrimaryCategory = source.PrimaryCategory;
        SecondaryCategory = source.SecondaryCategory;
        Playable = source.Playable;
        Base = CopyScalars(source.Base);
        Min = CopyScalars(source.Min);
        Max = CopyVectors(source.Max);
        MaxMax = CopyVectors(source.MaxMax);
        StrengthMin = CopyScalars(source.StrengthMin);
        StrengthMax = CopyVectors(source.StrengthMax);
        ResistanceMin = CopyScalars(source.ResistanceMin);
        ResistanceMax = CopyVectors(source.ResistanceMax);
        DiminishingStrength = CopyScalars(source.DiminishingStrength);
        DiminishingStrengthOuter = CopyScalars(source.DiminishingStrengthOuter);
        DiminishingCurrent = CopyScalars(source.DiminishingCurrent);
        DiminishingCurrentOuter = CopyScalars(source.DiminishingCurrentOuter);
        DiminishingResistance = CopyScalars(source.DiminishingResistance);
        DiminishingResistanceOuter = CopyScalars(source.DiminishingResistanceOuter);
        NamedTables = CopyVectors(source.NamedTables);
    }

    public string ClassName { get; }
    public string DisplayName { get; }
    public string PrimaryCategory { get; }
    public string SecondaryCategory { get; }
    public bool Playable { get; }
    public ImmutableDictionary<string, float> Base { get; }
    public ImmutableDictionary<string, float> Min { get; }
    public ImmutableDictionary<string, ImmutableArray<float>> Max { get; }
    public ImmutableDictionary<string, ImmutableArray<float>> MaxMax { get; }
    public ImmutableDictionary<string, float> StrengthMin { get; }
    public ImmutableDictionary<string, ImmutableArray<float>> StrengthMax { get; }
    public ImmutableDictionary<string, float> ResistanceMin { get; }
    public ImmutableDictionary<string, ImmutableArray<float>> ResistanceMax { get; }
    public ImmutableDictionary<string, float> DiminishingStrength { get; }
    public ImmutableDictionary<string, float> DiminishingStrengthOuter { get; }
    public ImmutableDictionary<string, float> DiminishingCurrent { get; }
    public ImmutableDictionary<string, float> DiminishingCurrentOuter { get; }
    public ImmutableDictionary<string, float> DiminishingResistance { get; }
    public ImmutableDictionary<string, float> DiminishingResistanceOuter { get; }
    public ImmutableDictionary<string, ImmutableArray<float>> NamedTables { get; }

    public bool HasNamedDamageStrengthCaps => HasNamedDamageCaps(StrengthMax);
    public bool HasNamedDamageResistanceCaps => HasNamedDamageCaps(ResistanceMax);

    /// <summary>Copy the mutable import/editor record at the runtime boundary.</summary>
    public static ClassAttributeProfile FromOmniTable(OmniClassAttributeTable source) => new(source);

    public bool TryGetMax(string attribute, int zeroBasedLevel, out float value) =>
        TryGetLeveled(Max, attribute, zeroBasedLevel, out value);

    public bool TryGetMaxMax(string attribute, int zeroBasedLevel, out float value) =>
        TryGetLeveled(MaxMax, attribute, zeroBasedLevel, out value);

    public bool TryGetStrengthMax(string attribute, int zeroBasedLevel, out float value) =>
        TryGetLeveled(StrengthMax, attribute, zeroBasedLevel, out value);

    public bool TryGetResistanceMax(string attribute, int zeroBasedLevel, out float value) =>
        TryGetLeveled(ResistanceMax, attribute, zeroBasedLevel, out value);

    public bool TryGetNamedTableValue(string name, int zeroBasedLevel, out float value) =>
        TryGetLeveled(NamedTables, name, zeroBasedLevel, out value);

    private static ImmutableDictionary<string, float> CopyScalars(Dictionary<string, float> source) =>
        source.ToImmutableDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);

    private static ImmutableDictionary<string, ImmutableArray<float>> CopyVectors(Dictionary<string, float[]> source) =>
        source.ToImmutableDictionary(item => item.Key, item => item.Value.ToImmutableArray(), StringComparer.OrdinalIgnoreCase);

    private static bool TryGetLeveled(
        ImmutableDictionary<string, ImmutableArray<float>> table,
        string key,
        int zeroBasedLevel,
        out float value)
    {
        value = 0;
        if (!table.TryGetValue(key, out var levels) || levels.IsDefaultOrEmpty)
            return false;

        value = levels[Math.Clamp(zeroBasedLevel, 0, levels.Length - 1)];
        return true;
    }

    private static bool HasNamedDamageCaps(ImmutableDictionary<string, ImmutableArray<float>> table) =>
        table.Any(item =>
            item.Key.StartsWith("damage_type.", StringComparison.OrdinalIgnoreCase) &&
            !item.Key.StartsWith("damage_type.index_", StringComparison.OrdinalIgnoreCase) &&
            !item.Value.IsDefaultOrEmpty);
}
