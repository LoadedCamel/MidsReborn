using System.Collections.Immutable;
using Mids_Reborn.Core.Base.Master_Classes;
using MidsReborn.Data;

namespace Mids_Reborn.Core.DatabaseSessions;

public sealed record RuntimePowerProjection(
    string ProjectionKey,
    string CatalogEntryId,
    string PowerKey,
    string ContainerKey,
    PlannerSurface Surface,
    ProjectionAudienceScope AudienceScope,
    string DisplayGroup,
    int Order,
    bool Selectable,
    IPower Power);

/// <summary>
/// Session-local presentation index. Canonical power mechanics remain singular while a power may
/// be presented on more than one planner surface.
/// </summary>
public sealed class RuntimeProjectionCatalog
{
    private static readonly PlannerSurface[] SpecialPickerSurfaces =
    [
        PlannerSurface.Accolade,
        PlannerSurface.Prestige,
        PlannerSurface.Temporary,
        PlannerSurface.DayJob
    ];

    private readonly ImmutableArray<RuntimePowerProjection> _all;

    private RuntimeProjectionCatalog(IReadOnlyList<RuntimePowerProjection> all)
    {
        _all = all.ToImmutableArray();
    }

    public static RuntimeProjectionCatalog Empty { get; } = new([]);

    public IReadOnlyList<RuntimePowerProjection> All => _all;

    public static RuntimeProjectionCatalog Create(ProviderPackage package, IDatabase database)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(database);

        var localPowerKeys = package.LocalEdits.Records
            .Where(record => record.Kind == RecordKind.Power)
            .Select(record => record.Key)
            .ToHashSet(DataKeyComparer.Instance);
        var effectiveProjections = package.LocalEdits.Projections.Count > 0
            ? package.LocalEdits.Projections
            : package.Projections;
        var groupedRuntimePowers = database.Power
            .Where(power => power != null)
            .Cast<IPower>()
            .GroupBy(power => power.FullName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var ambiguousRuntimePower = groupedRuntimePowers
            .FirstOrDefault(group => group.Skip(1).Any());
        if (ambiguousRuntimePower != null)
        {
            throw new InvalidDataException(
                $"Compiled runtime contains more than one power named '{ambiguousRuntimePower.Key}', so projections cannot be resolved unambiguously.");
        }

        var keyedRuntimePowers = database.Power
            .Where(power => power != null && !string.IsNullOrWhiteSpace(power.StableKey))
            .Cast<IPower>()
            .GroupBy(power => power.StableKey, DataKeyComparer.Instance)
            .ToArray();
        var duplicateStableKey = keyedRuntimePowers.FirstOrDefault(group => group.Skip(1).Any());
        if (duplicateStableKey != null)
        {
            throw new InvalidDataException(
                $"Compiled runtime contains more than one power with stable key '{duplicateStableKey.Key}'.");
        }

        var runtimePowersByKey = keyedRuntimePowers
            .ToDictionary(group => group.Key, group => group.Single(), DataKeyComparer.Instance);
        // The typed runtime snapshot owns the exact compiled catalog, including
        // actor/helper powers that are deliberately absent from canonical records.
        // At app startup its records are streamed straight into Database, so the
        // package object contains only the snapshot header. The verified runtime
        // fingerprint covers that streaming path. A full local editor overlay or
        // non-streamed snapshot provides exact keys here.
        var snapshotPowerKeys = package.Runtime.Snapshot.Records
            .Where(record => record.Kind == RecordKind.Power)
            .Select(record => record.Key)
            .ToHashSet(DataKeyComparer.Instance);
        var hasExactCatalog = localPowerKeys.Count > 0 || snapshotPowerKeys.Count > 0;
        var packagePowerKeys = localPowerKeys.Count > 0
            ? localPowerKeys
            : snapshotPowerKeys.Count > 0
                ? snapshotPowerKeys
                : package.Records
                    .Where(record => record.Kind == RecordKind.Power)
                    .Select(record => record.Key)
                    .ToHashSet(DataKeyComparer.Instance);
        var missingRuntimeKeys = packagePowerKeys
            .Where(key => !runtimePowersByKey.ContainsKey(key))
            .OrderBy(key => key, DataKeyComparer.Instance)
            .Take(10)
            .ToArray();
        var unexpectedRuntimeKeys = hasExactCatalog
            ? runtimePowersByKey.Keys
                .Where(key => !packagePowerKeys.Contains(key))
                .OrderBy(key => key, DataKeyComparer.Instance)
                .Take(10)
                .ToArray()
            : [];
        if (missingRuntimeKeys.Length > 0 || unexpectedRuntimeKeys.Length > 0)
        {
            throw new InvalidDataException(
                "Compiled runtime power identities do not match the package catalog. " +
                $"Missing=[{string.Join(", ", missingRuntimeKeys)}]; " +
                $"Unexpected=[{string.Join(", ", unexpectedRuntimeKeys)}].");
        }
        var result = new List<RuntimePowerProjection>(effectiveProjections.Count);

        foreach (var projection in effectiveProjections
                     .OrderBy(item => item.Surface)
                     .ThenBy(item => item.Order)
                     .ThenBy(item => item.ProjectionKey, DataKeyComparer.Instance))
        {
            if (hasExactCatalog && !packagePowerKeys.Contains(projection.PowerKey))
            {
                throw new InvalidDataException(
                    $"Projection '{projection.ProjectionKey}' references missing power '{projection.PowerKey}'.");
            }

            if (!runtimePowersByKey.TryGetValue(projection.PowerKey, out var power))
            {
                throw new InvalidDataException(
                    $"Projection '{projection.ProjectionKey}' could not resolve compiled power '{projection.PowerKey}'.");
            }

            result.Add(new RuntimePowerProjection(
                projection.ProjectionKey,
                projection.CatalogEntryId,
                projection.PowerKey,
                projection.ContainerKey,
                projection.Surface,
                projection.AudienceScope,
                projection.DisplayGroup,
                projection.Order,
                projection.Selectable,
                power));
        }

        return new RuntimeProjectionCatalog(result);
    }

    public IReadOnlyList<RuntimePowerProjection> Query(
        PlannerSurface surface,
        Enums.Alignment? alignment = null,
        bool selectableOnly = true)
    {
        return _all
            .Where(item => item.Surface == surface &&
                           (!selectableOnly || item.Selectable) &&
                           MatchesAudience(item.AudienceScope, alignment))
            .OrderBy(item => item.Order)
            .ThenBy(item => item.Power.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ProjectionKey, DataKeyComparer.Instance)
            .ToArray();
    }

    public RuntimePowerProjection? FindSelectable(IPower power)
    {
        return QueryForPower(power, selectableOnly: true).FirstOrDefault();
    }

    public bool HasProjection(IPower power)
    {
        ArgumentNullException.ThrowIfNull(power);
        return _all.Any(item => MatchesPowerIdentity(item.Power, power));
    }

    public RuntimePowerProjection? FindSelectable(
        IPower power,
        PlannerSurface surface,
        Enums.Alignment? alignment = null)
    {
        return QueryForPower(power, surface, alignment, selectableOnly: true).FirstOrDefault();
    }

    public RuntimePowerProjection? FindSelectableSpecialPicker(
        IPower power,
        Enums.Alignment? alignment = null)
    {
        return QueryForPower(power, alignment: alignment, selectableOnly: true)
            .FirstOrDefault(item => SpecialPickerSurfaces.Contains(item.Surface));
    }

    public IReadOnlyList<RuntimePowerProjection> QueryForPower(
        IPower power,
        PlannerSurface? surface = null,
        Enums.Alignment? alignment = null,
        bool selectableOnly = true)
    {
        ArgumentNullException.ThrowIfNull(power);
        return _all
            .Where(item => MatchesPowerIdentity(item.Power, power) &&
                           (surface == null || item.Surface == surface) &&
                           (!selectableOnly || item.Selectable) &&
                           MatchesAudience(item.AudienceScope, alignment))
            .OrderBy(item => item.Surface)
            .ThenBy(item => item.Order)
            .ThenBy(item => item.ProjectionKey, DataKeyComparer.Instance)
            .ToArray();
    }

    private static bool MatchesPowerIdentity(IPower catalogPower, IPower candidate)
    {
        // Current packages use stable keys. Imported legacy powers can lack one;
        // in that case their full name is the only available identity.
        return !string.IsNullOrWhiteSpace(catalogPower.StableKey) &&
               !string.IsNullOrWhiteSpace(candidate.StableKey)
            ? DataKeyComparer.Instance.Equals(catalogPower.StableKey, candidate.StableKey)
            : string.Equals(catalogPower.FullName, candidate.FullName,
                StringComparison.OrdinalIgnoreCase);
    }

    public static bool MatchesAudience(ProjectionAudienceScope audience, Enums.Alignment? alignment)
    {
        if (audience is ProjectionAudienceScope.Unspecified or ProjectionAudienceScope.All || alignment == null)
        {
            return true;
        }

        return audience switch
        {
            ProjectionAudienceScope.HeroSide => alignment is Enums.Alignment.Hero or Enums.Alignment.Vigilante,
            ProjectionAudienceScope.VillainSide => alignment is Enums.Alignment.Villain or Enums.Alignment.Rogue,
            _ => true
        };
    }
}
