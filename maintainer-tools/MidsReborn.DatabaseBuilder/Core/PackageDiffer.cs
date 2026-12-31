using MidsReborn.Data;
using ProtoBuf;

namespace MidsReborn.DatabaseBuilder.Core;

public static class PackageDiffer
{
    public static IReadOnlyList<RecordDifference> Compare(ProviderPackage? previous, ProviderPackage current)
    {
        var oldIndex = previous?.CreateRecordIndex() ?? new Dictionary<string, PackageRecord>(DataKeyComparer.Instance);
        var newIndex = current.CreateRecordIndex();
        var keys = oldIndex.Keys.Concat(newIndex.Keys).Distinct(DataKeyComparer.Instance).OrderBy(k => k, DataKeyComparer.Instance);
        var results = new List<RecordDifference>();

        foreach (var key in keys)
        {
            var hasOld = oldIndex.TryGetValue(key, out var oldRecord);
            var hasNew = newIndex.TryGetValue(key, out var newRecord);
            if (!hasOld)
            {
                results.Add(new RecordDifference(key, newRecord!.Kind, RecordDifferenceKind.Added, "New stable record."));
            }
            else if (!hasNew)
            {
                results.Add(new RecordDifference(key, oldRecord!.Kind, RecordDifferenceKind.Removed, "Record is absent from the new provider export/scope."));
            }
            else if (!SameCanonicalContent(oldRecord!, newRecord!, record =>
                     {
                         // Power-local input definitions are compared through their typed
                         // section below. Omit Builder-only properties when comparing a
                         // packaged predecessor with a new staged graph.
                         // Older schema-9 packages may still contain raw Omni fields
                         // that the planner intentionally omits from new packages.
                         OmniSourceFieldPolicy.ProjectRecord(record);
                         PlannerInputCatalogSection.RemoveAuthoredProperties(record);
                          // Provenance changes do not change the planner definition.
                          // The full source hash remains in the package and input digest.
                          record.SourcePath = string.Empty;
                          record.SourceHash = string.Empty;
                         record.Canonicalize();
                     }))
            {
                results.Add(new RecordDifference(key, newRecord.Kind, RecordDifferenceKind.Changed, "Source, reviewed correction, or compiled planner content changed."));
            }
            else
            {
                results.Add(new RecordDifference(key, newRecord!.Kind, RecordDifferenceKind.Unchanged, "No key-owned content changed."));
            }
        }

        const string progressionKey = "progression:provider";
        if (previous == null)
        {
            results.Add(new RecordDifference(progressionKey, RecordKind.Progression, RecordDifferenceKind.Added, "Typed provider progression was added."));
        }
        else if (!SameCanonicalContent(previous.Progression, current.Progression, section => section.Canonicalize()))
        {
            results.Add(new RecordDifference(progressionKey, RecordKind.Progression, RecordDifferenceKind.Changed, "Provider level progression or fixed power-slot grants changed."));
        }
        else
        {
            results.Add(new RecordDifference(progressionKey, RecordKind.Progression, RecordDifferenceKind.Unchanged, "Provider progression did not change."));
        }

        AddSectionDifference(results, previous, current, "enhancement-catalog:provider", RecordKind.Enhancement,
            package => package.EnhancementCatalog, section => section.Canonicalize(), "Typed enhancements or set bonuses");
        AddSectionDifference(results, previous, current, "runtime-parameters:provider", RecordKind.CalculationRule,
            package => package.RuntimeParameters, section => section.Canonicalize(), "Provider calculation tables");
        AddSectionDifference(results, previous, current, "planner-state:provider", RecordKind.CalculationRule,
            package => package.PlannerState, section => section.Canonicalize(), "Planner controls and grants");
        AddSectionDifference(results, previous, current, "planner-inputs:provider", RecordKind.CalculationRule,
            package => package.PlannerInputs, section => section.Canonicalize(), "Power-local planner inputs and source bindings");
        AddSectionDifference(results, previous, current, "static-profile:provider", RecordKind.CalculationRule,
            package => package.StaticPlannerProfile, section => section.Canonicalize(), "Static planner assumptions");
        AddSectionDifference(results, previous, current, "legacy-compatibility:provider", RecordKind.LegacyMap,
            package => package.LegacyCompatibility, section => section.Canonicalize(), "Historical identity mappings");

        var previousPresentation = previous is null ? null : Presentation(previous);
        var currentPresentation = Presentation(current);
        var presentationDifference = previousPresentation is null ? RecordDifferenceKind.Added :
            SameCanonicalContent(previousPresentation, currentPresentation, CanonicalizePresentation)
                ? RecordDifferenceKind.Unchanged : RecordDifferenceKind.Changed;
        results.Add(new RecordDifference("presentation:provider", RecordKind.Projection, presentationDifference,
            presentationDifference switch
            {
                RecordDifferenceKind.Added => "Power projections and aliases were added.",
                RecordDifferenceKind.Changed => "Power projections or aliases changed.",
                _ => "Power projections and aliases did not change."
            }));

        return results;
    }

    private static void AddSectionDifference<T>(List<RecordDifference> results, ProviderPackage? previous,
        ProviderPackage current, string key, RecordKind kind, Func<ProviderPackage, T> select,
        Action<T> canonicalize, string label) where T : class
    {
        var difference = previous is null ? RecordDifferenceKind.Added :
            SameCanonicalContent(select(previous), select(current), canonicalize)
                ? RecordDifferenceKind.Unchanged : RecordDifferenceKind.Changed;
        results.Add(new RecordDifference(key, kind, difference, difference switch
        {
            RecordDifferenceKind.Added => $"{label} were added.",
            RecordDifferenceKind.Changed => $"{label} changed.",
            _ => $"{label} did not change."
        }));
    }

    private static bool SameCanonicalContent<T>(T oldValue, T newValue, Action<T> canonicalize) where T : class
    {
        var oldCopy = Serializer.DeepClone(oldValue);
        var newCopy = Serializer.DeepClone(newValue);
        canonicalize(oldCopy);
        canonicalize(newCopy);
        using var oldBytes = new MemoryStream();
        using var newBytes = new MemoryStream();
        Serializer.Serialize(oldBytes, oldCopy);
        Serializer.Serialize(newBytes, newCopy);
        return oldBytes.GetBuffer().AsSpan(0, (int)oldBytes.Length)
            .SequenceEqual(newBytes.GetBuffer().AsSpan(0, (int)newBytes.Length));
    }

    private static PackagePresentationSection Presentation(ProviderPackage package) => new()
    {
        Projections = package.Projections,
        Aliases = package.Aliases
    };

    private static void CanonicalizePresentation(PackagePresentationSection presentation)
    {
        foreach (var projection in presentation.Projections)
            projection.Canonicalize();
        presentation.Projections = presentation.Projections
            .OrderBy(projection => projection.ProjectionKey, DataKeyComparer.Instance).ToList();
        foreach (var alias in presentation.Aliases)
        {
            alias.SourceKey = DataKey.Parse(alias.SourceKey).Value;
            alias.TargetKey = DataKey.Parse(alias.TargetKey).Value;
        }
        presentation.Aliases = presentation.Aliases
            .OrderBy(alias => alias.SourceProvider)
            .ThenBy(alias => alias.SourceKey, DataKeyComparer.Instance)
            .ThenBy(alias => alias.TargetProvider)
            .ThenBy(alias => alias.TargetKey, DataKeyComparer.Instance).ToList();
    }

}
