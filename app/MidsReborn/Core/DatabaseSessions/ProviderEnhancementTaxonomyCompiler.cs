using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Utils;
using MidsReborn.Data;

namespace Mids_Reborn.Core.DatabaseSessions;

/// <summary>
/// Converts provider-owned enhancement taxonomy codes into the indexed labels required by the
/// legacy calculation and presentation engine. The labels are engine semantics; which codes are
/// present, and their order, come from the provider package.
/// </summary>
internal static class ProviderEnhancementTaxonomyCompiler
{
    private sealed record Definition(string Code, string Name, string ShortName, string Description);

    private static readonly Definition[] GradeDefinitions =
    [
        new("TO", "Training Origin", "TO", "These are the least potent of all Enhancements."),
        new("DO", "Dual Origin", "DO", "These are twice as potent as TO Enhancements and are limited to two Origins."),
        new("SO", "Single Origin", "SO", "These are twice as potent as DO Enhancements and are limited to one Origin.")
    ];

    private static readonly Definition[] SpecialDefinitions =
    [
        new("Hamidon", "Hamidon Origin", "HO", "Special enhancement from Hamidon-related rewards."),
        new("Hydra", "Hydra Origin", "HyO", "Special enhancement from Hydra-related rewards."),
        new("Titan", "Titan Origin", "TnO", "Special enhancement from Titan-related rewards."),
        new("DSync", "D-Sync Origin", "DSyncO", "Special D-Sync enhancement."),
        new("Synthetic", "Synthetic Hamidon Origin", "SynHO", "Synthetic Hamidon enhancement."),
        new("Yin", "Yin's Talisman", "Yin", "Yin's Talisman special enhancement.")
    ];

    public static void Apply(
        Database database,
        ProviderRuntimeParametersSection runtimeParameters,
        bool strictRelease)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(runtimeParameters);

        var gradeCodes = ReadCodes(
            runtimeParameters,
            RuntimeParameterCategory.EnhancementGrades,
            "grades",
            strictRelease);
        if (gradeCodes != null)
        {
            var definitions = ResolveCodes(gradeCodes, GradeDefinitions, "enhancement grade");
            if (strictRelease && !gradeCodes.SequenceEqual(
                    GradeDefinitions.Select(definition => definition.Code),
                    StringComparer.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    "Release enhancement grades must be exactly [TO, DO, SO] in that order.");
            }

            database.EnhancementGrades = CreateTypeGrades(
                definitions,
                "This is not an enhancement grade!");
            database.EnhGradeStringLong = database.EnhancementGrades.Select(item => item.Name).ToArray();
            database.EnhGradeStringShort = database.EnhancementGrades.Select(item => item.ShortName).ToArray();
        }

        var specialCodes = ReadCodes(
            runtimeParameters,
            RuntimeParameterCategory.EnhancementSpecialTypes,
            "special_types",
            strictRelease);
        if (specialCodes != null)
        {
            var definitions = ResolveCodes(specialCodes, SpecialDefinitions, "special enhancement type");
            if (strictRelease)
            {
                var expectedOrder = SpecialDefinitions
                    .Where(definition => specialCodes.Contains(definition.Code, StringComparer.OrdinalIgnoreCase))
                    .Select(definition => definition.Code);
                if (!specialCodes.SequenceEqual(expectedOrder, StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "Release special enhancement types are not in the engine's stable provider-code order.");
                }
            }

            database.SpecialEnhancements = CreateTypeGrades(
                definitions,
                "This is not a special enhancement type!");
            database.SpecialEnhStringLong = database.SpecialEnhancements.Select(item => item.Name).ToArray();
            database.SpecialEnhStringShort = database.SpecialEnhancements.Select(item => item.ShortName).ToArray();
        }

        var setTypeNames = ReadCodes(
            runtimeParameters,
            RuntimeParameterCategory.EnhancementSetTaxonomy,
            "set_types",
            strictRelease);
        if (setTypeNames != null)
        {
            var canonicalNames = setTypeNames
                .Select(DatabaseAPI.CanonicalizeSetTypeName)
                .ToArray();
            if (canonicalNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() != canonicalNames.Length)
            {
                throw new InvalidDataException(
                    "Runtime enhancement set taxonomy contains names that collide after canonicalization.");
            }

            canonicalNames = canonicalNames
                .Where(name => !name.Equals("Untyped", StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (strictRelease && canonicalNames.Length == 0)
            {
                throw new InvalidDataException(
                    "Release enhancement set taxonomy contains no provider set categories.");
            }

            database.SetTypes =
            [
                new TypeGrade
                {
                    Index = 0,
                    Name = "Untyped",
                    ShortName = "Untyped",
                    Description = "No provider enhancement-set category."
                },
                .. canonicalNames.Select((name, index) => new TypeGrade
                {
                    Index = index + 1,
                    Name = name,
                    ShortName = CreateSetTypeShortName(name),
                    Description = name
                })
            ];
            database.SetTypeStringLong = database.SetTypes.Select(item => item.Name).ToArray();
            database.SetTypeStringShort = database.SetTypes.Select(item => item.ShortName).ToArray();
        }
    }

    internal static int ResolveSpecialTypeIndex(Database database, string providerCode)
    {
        ArgumentNullException.ThrowIfNull(database);
        if (string.IsNullOrWhiteSpace(providerCode))
        {
            throw new InvalidDataException(
                "A Special Origin enhancement is missing its provider subtype code.");
        }

        var definition = SpecialDefinitions.FirstOrDefault(item =>
            item.Code.Equals(providerCode.Trim(), StringComparison.OrdinalIgnoreCase));
        if (definition == null)
        {
            throw new InvalidDataException(
                $"Special Origin enhancement subtype code '{providerCode}' is not supported by the Mids taxonomy.");
        }

        var runtimeType = database.SpecialEnhancements.FirstOrDefault(item =>
            item.Index > 0 &&
            item.Name.Equals(definition.Name, StringComparison.OrdinalIgnoreCase) &&
            item.ShortName.Equals(definition.ShortName, StringComparison.OrdinalIgnoreCase));
        if (runtimeType.Index <= 0)
        {
            throw new InvalidDataException(
                $"Special Origin enhancement subtype code '{providerCode}' is absent from the active package runtime taxonomy.");
        }

        return runtimeType.Index;
    }

    private static IReadOnlyList<string>? ReadCodes(
        ProviderRuntimeParametersSection runtimeParameters,
        RuntimeParameterCategory category,
        string fieldName,
        bool strictRelease)
    {
        var blocks = runtimeParameters.Blocks.Where(block => block.Category == category).ToArray();
        if (blocks.Length > 1)
        {
            throw new InvalidDataException($"Runtime parameters contain more than one '{category}' block.");
        }

        var fields = blocks.SingleOrDefault()?.Text
            .Where(field => string.Equals(field.Name, fieldName, StringComparison.Ordinal))
            .ToArray() ?? [];
        if (fields.Length > 1)
        {
            throw new InvalidDataException(
                $"Runtime parameter category '{category}' contains more than one '{fieldName}' field.");
        }

        if (fields.Length == 0 || fields[0].Values.Count == 0)
        {
            if (strictRelease)
            {
                throw new InvalidDataException(
                    $"Release runtime parameters are missing '{category}.{fieldName}'.");
            }

            return null;
        }

        var codes = fields[0].Values.Select(value => value?.Trim() ?? string.Empty).ToArray();
        if (codes.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidDataException($"Runtime parameter '{category}.{fieldName}' contains a blank code.");
        }

        if (codes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != codes.Length)
        {
            throw new InvalidDataException($"Runtime parameter '{category}.{fieldName}' contains duplicate codes.");
        }

        return codes;
    }

    private static IReadOnlyList<Definition> ResolveCodes(
        IReadOnlyList<string> codes,
        IReadOnlyList<Definition> knownDefinitions,
        string description)
    {
        var known = knownDefinitions.ToDictionary(
            definition => definition.Code,
            StringComparer.OrdinalIgnoreCase);
        var unknown = codes.Where(code => !known.ContainsKey(code)).ToArray();
        if (unknown.Length > 0)
        {
            throw new InvalidDataException(
                $"Runtime parameters contain unknown {description} code(s): {string.Join(", ", unknown)}.");
        }

        return codes.Select(code => known[code]).ToArray();
    }

    private static List<TypeGrade> CreateTypeGrades(
        IReadOnlyList<Definition> definitions,
        string noneDescription)
    {
        var result = new List<TypeGrade>(definitions.Count + 1)
        {
            new()
            {
                Index = 0,
                Name = "None",
                ShortName = "None",
                Description = noneDescription
            }
        };
        result.AddRange(definitions.Select((definition, index) => new TypeGrade
        {
            Index = index + 1,
            Name = definition.Name,
            ShortName = definition.ShortName,
            Description = definition.Description
        }));
        return result;
    }

    private static string CreateSetTypeShortName(string name)
    {
        var value = new string(name.Where(char.IsLetterOrDigit).ToArray());
        return string.IsNullOrWhiteSpace(value) ? name : value;
    }
}
