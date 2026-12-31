using Mids_Reborn.Core.Base.Data_Classes;

namespace Mids_Reborn.Core.DatabaseSessions;

/// <summary>
/// Guards the index-based portion of the compiled enhancement model. Stable keys
/// are used in the package, but the existing Mids editor/runtime still addresses
/// enhancement classes and sets by their compiled array positions.
/// </summary>
internal static class EnhancementReferenceIntegrity
{
    public static void ValidateOrThrow(IDatabase database)
    {
        var classes = database.EnhancementClasses ?? [];
        var enhancements = database.Enhancements ?? [];
        var sets = database.EnhancementSets;
        var errors = new List<string>();

        for (var enhancementIndex = 0; enhancementIndex < enhancements.Length; enhancementIndex++)
        {
            var enhancement = enhancements[enhancementIndex];
            if (enhancement == null)
            {
                errors.Add($"enhancement index {enhancementIndex} is null");
                continue;
            }

            foreach (var classId in enhancement.ClassID ?? [])
            {
                if (classId < 0 || classId >= classes.Length)
                    errors.Add($"enhancement '{enhancement.Name}' references missing enhancement class index {classId}");
            }

            if (enhancement.nIDSet < -1 || enhancement.nIDSet >= sets.Count)
                errors.Add($"enhancement '{enhancement.Name}' references missing enhancement set index {enhancement.nIDSet}");
        }

        for (var setIndex = 0; setIndex < sets.Count; setIndex++)
        {
            var set = sets[setIndex];
            foreach (var enhancementIndex in set.Enhancements ?? [])
            {
                if (enhancementIndex < 0 || enhancementIndex >= enhancements.Length)
                    errors.Add($"enhancement set '{set.DisplayName}' references missing enhancement index {enhancementIndex}");
            }
        }

        if (errors.Count == 0) return;
        throw new InvalidDataException(
            "The compiled enhancement database contains invalid indexed relationships: " +
            string.Join("; ", errors.Take(20)) +
            (errors.Count > 20 ? $"; and {errors.Count - 20} more." : "."));
    }
}
