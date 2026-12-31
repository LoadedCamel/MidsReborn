using ProtoBuf;

namespace MidsReborn.Data;

public enum RuntimeParameterCategory
{
    Unknown = 0,
    ServerScalars = 1,
    MovementAndPerception = 2,
    CombatLevelBounds = 3,
    CombatModifierTables = 4,
    EnhancementDiversification = 5,
    EnhancementEffectiveness = 6,
    EnhancementExemplarScaling = 7,
    EnhancementGrades = 8,
    EnhancementSpecialTypes = 9,
    EnhancementSetTaxonomy = 10,
    Origins = 11,
    IncarnateBranches = 12
}

[ProtoContract]
public sealed class RuntimeNumberParameter
{
    [ProtoMember(1)] public string Name { get; set; } = string.Empty;
    [ProtoMember(2)] public double Value { get; set; }
}

[ProtoContract]
public sealed class RuntimeIntegerParameter
{
    [ProtoMember(1)] public string Name { get; set; } = string.Empty;
    [ProtoMember(2)] public long Value { get; set; }
}

[ProtoContract]
public sealed class RuntimeBooleanParameter
{
    [ProtoMember(1)] public string Name { get; set; } = string.Empty;
    [ProtoMember(2)] public bool Value { get; set; }
}

[ProtoContract]
public sealed class RuntimeTextParameter
{
    [ProtoMember(1)] public string Name { get; set; } = string.Empty;
    [ProtoMember(2)] public List<string> Values { get; set; } = [];
}

[ProtoContract]
public sealed class RuntimeNumericTable
{
    [ProtoMember(1)] public string Name { get; set; } = string.Empty;
    [ProtoMember(2)] public int Rows { get; set; }
    [ProtoMember(3)] public int Columns { get; set; }
    [ProtoMember(4)] public List<double> Values { get; set; } = [];
}

[ProtoContract]
public sealed class RuntimeParameterBlock
{
    [ProtoMember(1)] public string Id { get; set; } = string.Empty;
    [ProtoMember(2)] public RuntimeParameterCategory Category { get; set; }
    [ProtoMember(3)] public List<RuntimeNumberParameter> Numbers { get; set; } = [];
    [ProtoMember(4)] public List<RuntimeIntegerParameter> Integers { get; set; } = [];
    [ProtoMember(5)] public List<RuntimeBooleanParameter> Booleans { get; set; } = [];
    [ProtoMember(6)] public List<RuntimeTextParameter> Text { get; set; } = [];
    [ProtoMember(7)] public List<RuntimeNumericTable> Tables { get; set; } = [];
    [ProtoMember(8)] public PackageProvenance Provenance { get; set; } = new();
    [ProtoMember(9)] public bool Complete { get; set; }

    public void Canonicalize()
    {
        Numbers = Numbers.OrderBy(value => value.Name, StringComparer.Ordinal).ToList();
        Integers = Integers.OrderBy(value => value.Name, StringComparer.Ordinal).ToList();
        Booleans = Booleans.OrderBy(value => value.Name, StringComparer.Ordinal).ToList();
        Text = Text.OrderBy(value => value.Name, StringComparer.Ordinal).ToList();
        Tables = Tables.OrderBy(value => value.Name, StringComparer.Ordinal).ToList();
        // Text vectors may be ordered schemas (for example calculation table column
        // names). Producers canonicalize set-like values before creating the block;
        // reordering here would silently change their meaning.
    }
}

[ProtoContract]
public sealed class ProviderRuntimeParametersSection
{
    [ProtoMember(1)] public string ProfileId { get; set; } = string.Empty;
    [ProtoMember(2)] public List<RuntimeParameterBlock> Blocks { get; set; } = [];

    public void Canonicalize()
    {
        foreach (var block in Blocks)
        {
            block.Canonicalize();
        }
        Blocks = Blocks
            .OrderBy(block => block.Category)
            .ThenBy(block => block.Id, StringComparer.Ordinal)
            .ToList();
    }
}
