using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Omni;

namespace Mids_Reborn.Core;

/// <summary>
/// Defines the build-local display order for inherent powers. This deliberately
/// avoids IPower.DisplayLocation because database powers are shared by every build.
/// </summary>
internal static class InherentPowerOrder
{
    private static readonly IReadOnlyDictionary<string, int> NamedRanks =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Brawl"] = 0,
            ["Sprint"] = 1,
            ["Rest"] = 2,
            ["Swift"] = 3,
            ["Hurdle"] = 4,
            ["Health"] = 5,
            ["Stamina"] = 6
        };

    public static int GetNamedRank(IPower? power)
    {
        if (power == null)
        {
            return int.MaxValue;
        }

        if (IsArchetypeInherent(power))
        {
            return -1;
        }

        return NamedRanks.TryGetValue(power.PowerName ?? string.Empty, out var rank)
            ? rank
            : int.MaxValue;
    }

    public static bool IsArchetypeInherent(IPower? power)
    {
        if (power == null)
        {
            return false;
        }

        if (power.InherentType == Enums.eGridType.Class ||
            ArchetypeInherentCatalog.IsKnownPower(power.FullName))
        {
            return true;
        }

        return power is Power { InherentPresentation: not null };
    }

    public static bool IsAutomatic(IPower? power)
    {
        if (power == null)
        {
            return false;
        }

        // Older local snapshots can retain an informational binding for these
        // reviewed manual controls. The provider correction takes precedence.
        if (ArchetypeInherentCatalog.IsManualTogglePower(
                DatabaseAPI.GetDataProviderId(),
                power.FullName))
        {
            return false;
        }

        if (power is not Power { InherentPresentation: { } presentation })
        {
            return false;
        }

        return presentation is
            ArchetypeInherentPresentationType.InfoOnly or
            ArchetypeInherentPresentationType.ComputedFromTargetContext or
            ArchetypeInherentPresentationType.ComputedFromTeamContext or
            ArchetypeInherentPresentationType.ComputedFromPetContext;
    }

    public static IEnumerable<PowerEntry> OrderEntries(IEnumerable<PowerEntry> entries)
    {
        return entries
            .Select((entry, ordinal) => new { Entry = entry, Ordinal = ordinal })
            .OrderBy(item => GetNamedRank(item.Entry.Power))
            .ThenBy(item => item.Entry.Power?.GetPowerSet()?.nID ?? int.MaxValue)
            .ThenBy(item => item.Entry.IDXPower)
            .ThenBy(item => item.Ordinal)
            .Select(item => item.Entry);
    }
}
