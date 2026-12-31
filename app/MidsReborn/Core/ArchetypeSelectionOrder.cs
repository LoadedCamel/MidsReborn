using Mids_Reborn.Core.Base.Data_Classes;

namespace Mids_Reborn.Core;

public static class ArchetypeSelectionOrder
{
    private const string ArachnosSoldierClassName = "Class_Arachnos_Soldier";
    private const string ArachnosWidowClassName = "Class_Arachnos_Widow";

    public static IReadOnlyList<Archetype> OrderForSelection(IEnumerable<Archetype?> archetypes)
    {
        ArgumentNullException.ThrowIfNull(archetypes);

        return archetypes
            .Where(archetype => archetype is { Playable: true })
            .Cast<Archetype>()
            .OrderBy(GetTrailingRank)
            .ThenBy(archetype => archetype.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(archetype => archetype.ClassName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static Archetype GetDefault(IEnumerable<Archetype?> archetypes)
    {
        ArgumentNullException.ThrowIfNull(archetypes);

        var candidates = archetypes.ToArray();
        return OrderForSelection(candidates).FirstOrDefault()
               ?? candidates.FirstOrDefault(archetype => archetype is not null)
               ?? throw new InvalidOperationException("The active database contains no archetypes.");
    }

    private static int GetTrailingRank(Archetype archetype)
    {
        if (string.Equals(archetype.ClassName, ArachnosSoldierClassName, StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return string.Equals(archetype.ClassName, ArachnosWidowClassName, StringComparison.OrdinalIgnoreCase)
            ? 2
            : 0;
    }
}
