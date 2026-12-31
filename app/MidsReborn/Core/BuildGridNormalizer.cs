using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;

namespace Mids_Reborn.Core;

internal sealed class GridNormalizationResult
{
    private readonly List<string> _diagnostics = [];
    private readonly List<string> _warnings = [];
    private readonly List<PowerEntry> _unplacedEntries = [];

    public bool Changed { get; internal set; }
    public IReadOnlyList<string> Diagnostics => _diagnostics;
    public IReadOnlyList<string> Warnings => _warnings;
    public IReadOnlyList<PowerEntry> UnplacedEntries => _unplacedEntries;

    internal void AddDiagnostic(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            _diagnostics.Add(message);
        }
    }

    internal void AddUnplaced(PowerEntry entry, string message)
    {
        _unplacedEntries.Add(entry);
        AddDiagnostic(message);
        if (!string.IsNullOrWhiteSpace(message))
        {
            _warnings.Add(message);
        }
    }
}

/// <summary>
/// Repairs the chosen-power portion of a build without recreating PowerEntry
/// payloads. The normal grid is ordered by acquisition level; inherent powers
/// remain outside that chronology and use InherentPowerOrder for presentation.
/// </summary>
internal static class BuildGridNormalizer
{
    public static GridNormalizationResult Normalize(Character? character)
    {
        var result = new GridNormalizationResult();
        var build = character?.CurrentBuild;
        var schedule = DatabaseAPI.Database?.Levels_MainPowers;
        if (build?.Powers == null || schedule == null || schedule.Length == 0)
        {
            return result;
        }

        var normalCount = Math.Min(schedule.Length, build.Powers.Count);
        if (normalCount == 0)
        {
            return result;
        }

        var primaryId = character!.Powersets.ElementAtOrDefault(0)?.nID ?? -1;
        var secondaryId = character.Powersets.ElementAtOrDefault(1)?.nID ?? -1;
        var primaryStarters = GetStarterPowerIds(primaryId);
        var secondaryStarters = GetStarterPowerIds(secondaryId);

        NormalizeMainGrid(
            build.Powers,
            normalCount,
            schedule,
            primaryId,
            secondaryId,
            primaryStarters,
            secondaryStarters,
            result);

        if (result.Changed)
        {
            character.GridNormalizationPendingSave = true;
        }

        character.LastGridNormalizationResult = result;
        return result;
    }

    internal static GridNormalizationResult NormalizeMainGrid(
        IList<PowerEntry?> powers,
        int normalCount,
        IReadOnlyList<int> schedule,
        int primaryPowersetId,
        int secondaryPowersetId,
        IReadOnlySet<int> primaryStarterPowerIds,
        IReadOnlySet<int> secondaryStarterPowerIds,
        GridNormalizationResult? result = null)
    {
        result ??= new GridNormalizationResult();
        normalCount = Math.Min(normalCount, Math.Min(schedule.Count, powers.Count));
        if (normalCount <= 0)
        {
            return result;
        }

        var chosen = powers
            .Take(normalCount)
            .Select((entry, ordinal) => new GridEntry(entry, ordinal))
            .Where(item => item.Entry is { Chosen: true, NIDPower: >= 0 })
            .OrderBy(item => item.Entry!.Level)
            .ThenBy(item => item.Ordinal)
            .ToList();

        var normalized = new PowerEntry?[normalCount];
        var occupied = new bool[normalCount];

        PlaceStarter(
            chosen,
            normalized,
            occupied,
            slotIndex: 0,
            primaryPowersetId,
            primaryStarterPowerIds,
            result);
        PlaceStarter(
            chosen,
            normalized,
            occupied,
            slotIndex: 1,
            secondaryPowersetId,
            secondaryStarterPowerIds,
            result);

        foreach (var item in chosen.Where(item => !item.Placed))
        {
            var targetIndex = FindTargetIndex(item.Entry!.Level, schedule, occupied, normalCount);
            if (targetIndex < 0)
            {
                result.AddUnplaced(
                    item.Entry,
                    $"Power {item.Entry.NIDPower} could not be placed in the normal build grid.");
                continue;
            }

            normalized[targetIndex] = item.Entry;
            occupied[targetIndex] = true;
            item.Placed = true;

            if (schedule[targetIndex] != item.Entry.Level)
            {
                result.AddDiagnostic(
                    $"Power {item.Entry.NIDPower} at level {item.Entry.Level + 1} used the next available pick position.");
            }
        }

        for (var index = 0; index < normalCount; index++)
        {
            if (normalized[index] == null)
            {
                var existingEmpty = powers[index];
                normalized[index] = existingEmpty is { Chosen: true, NIDPower: < 0 } &&
                                    existingEmpty.Level == schedule[index]
                    ? existingEmpty
                    : CreateEmptyEntry(schedule[index]);
            }

            if (!ReferenceEquals(powers[index], normalized[index]))
            {
                result.Changed = true;
            }

            powers[index] = normalized[index];
        }

        return result;
    }

    private static HashSet<int> GetStarterPowerIds(int powersetId)
    {
        return powersetId < 0
            ? []
            : DatabaseAPI.NidPowersAtLevelBranch(0, powersetId).ToHashSet();
    }

    private static void PlaceStarter(
        IList<GridEntry> entries,
        IList<PowerEntry?> normalized,
        IList<bool> occupied,
        int slotIndex,
        int powersetId,
        IReadOnlySet<int> starterPowerIds,
        GridNormalizationResult result)
    {
        if (slotIndex < 0 || slotIndex >= normalized.Count || powersetId < 0 || starterPowerIds.Count == 0)
        {
            return;
        }

        var starter = entries.FirstOrDefault(item =>
            !item.Placed &&
            item.Entry is { NIDPowerset: var entryPowersetId, NIDPower: var powerId } &&
            entryPowersetId == powersetId &&
            starterPowerIds.Contains(powerId));
        if (starter == null)
        {
            return;
        }

        normalized[slotIndex] = starter.Entry;
        occupied[slotIndex] = true;
        starter.Placed = true;
        if (starter.Entry!.Level != 0)
        {
            starter.Entry.Level = 0;
            result.Changed = true;
            result.AddDiagnostic($"Starter power {starter.Entry.NIDPower} was restored to level 1.");
        }
    }

    private static int FindTargetIndex(
        int acquisitionLevel,
        IReadOnlyList<int> schedule,
        IReadOnlyList<bool> occupied,
        int normalCount)
    {
        for (var index = 0; index < normalCount; index++)
        {
            if (!occupied[index] && schedule[index] == acquisitionLevel)
            {
                return index;
            }
        }

        for (var index = 0; index < normalCount; index++)
        {
            if (!occupied[index] && schedule[index] >= acquisitionLevel)
            {
                return index;
            }
        }

        for (var index = 0; index < normalCount; index++)
        {
            if (!occupied[index])
            {
                return index;
            }
        }

        return -1;
    }

    private static PowerEntry CreateEmptyEntry(int level)
    {
        return new PowerEntry(level, null, chosen: true);
    }

    private sealed class GridEntry(PowerEntry? entry, int ordinal)
    {
        public PowerEntry? Entry { get; } = entry;
        public int Ordinal { get; } = ordinal;
        public bool Placed { get; set; }
    }
}
