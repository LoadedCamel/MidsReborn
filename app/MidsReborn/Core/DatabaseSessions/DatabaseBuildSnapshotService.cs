using Mids_Reborn.Core.Base.Data_Classes;
using MidsReborn.Data;

namespace Mids_Reborn.Core.DatabaseSessions;

public static class DatabaseBuildSnapshotService
{
    public static DatabaseBuildSnapshot Capture(Character? character, DatabaseSession session)
    {
        if (character == null)
        {
            return new DatabaseBuildSnapshot(session.Provider, string.Empty, [], [], [], 0, []);
        }

        var archetypeKey = ResolveStableKey(session, RecordKind.Archetype, character.Archetype?.ClassName);
        var powersetKeys = character.Powersets
            .Where(powerset => powerset != null)
            .Select(powerset => ResolveStableKey(session, RecordKind.Powerset, powerset!.FullName))
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(DataKeyComparer.Instance)
            .ToArray();
        var powerKeys = (character.CurrentBuild?.Powers ?? [])
            .Where(entry => entry?.Power != null)
            .Select(entry => ResolveStablePowerKey(session, entry!.Power!))
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(DataKeyComparer.Instance)
            .ToArray();
        var subPowerKeys = (character.CurrentBuild?.Powers ?? [])
            .Where(entry => entry != null)
            .SelectMany(entry => entry!.SubPowers ?? [])
            .Where(entry => entry != null &&
                            entry.nIDPower >= 0 &&
                            entry.nIDPower < session.RuntimeDatabase.Power.Length)
            .Select(entry => session.RuntimeDatabase.Power[entry.nIDPower])
            .Where(power => power != null)
            .Select(power => ResolveStablePowerKey(session, power!))
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(DataKeyComparer.Instance)
            .ToArray();
        var enhancementUids = (character.CurrentBuild?.Powers ?? [])
            .Where(entry => entry != null)
            .SelectMany(entry => entry!.Slots)
            .SelectMany(slot => new[] { slot.Enhancement.Enh, slot.FlippedEnhancement.Enh })
            .Where(index => index >= 0 && index < session.RuntimeDatabase.Enhancements.Length)
            .Select(index => session.RuntimeDatabase.Enhancements[index].UID)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var enhancementKeys = enhancementUids
            .Select(uid => ResolveStableKey(session, RecordKind.Enhancement, uid, "canonical_id", "name"))
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(DataKeyComparer.Instance)
            .ToArray();
        var powerSlots = (character.CurrentBuild?.Powers ?? [])
            .Where(entry => entry?.Power != null)
            .Select(entry => new DatabasePowerSlotSnapshot(
                ResolveStablePowerKey(session, entry!.Power!),
                entry.Slots.Count(slot => slot.Source == SlotSourceKind.AutoBase),
                entry.Slots.Count(slot => slot.Source == SlotSourceKind.Bought),
                entry.Slots.Count(slot => slot.Source == SlotSourceKind.Granted)))
            .Where(snapshot => !string.IsNullOrWhiteSpace(snapshot.PowerKey))
            .ToArray();
        return new DatabaseBuildSnapshot(
            session.Provider,
            archetypeKey,
            powersetKeys,
            powerKeys,
            enhancementKeys,
            character.CurrentBuild?.BoughtSlotsPlaced ?? 0,
            powerSlots)
        {
            SubPowerKeys = subPowerKeys
        };
    }

    public static string ResolveStableKey(
        DatabaseSession session,
        RecordKind kind,
        string? identity,
        params string[] preferredProperties)
    {
        if (string.IsNullOrWhiteSpace(identity))
        {
            return string.Empty;
        }

        if (kind == RecordKind.Enhancement)
        {
            var catalogMatches = session.RuntimeEnhancementCatalog.Enhancements
                .Where(enhancement =>
                    DataKeyComparer.Instance.Equals(enhancement.Key, identity) ||
                    string.Equals(enhancement.Uid, identity, StringComparison.OrdinalIgnoreCase))
                .Select(enhancement => enhancement.Key)
                .Distinct(DataKeyComparer.Instance)
                .Take(2)
                .ToArray();
            if (catalogMatches.Length == 1) return catalogMatches[0];
        }

        var directPrefix = kind switch
        {
            RecordKind.Power => "power",
            RecordKind.Powerset => "powerset",
            RecordKind.Archetype => "archetype",
            _ => string.Empty
        };
        if (!string.IsNullOrWhiteSpace(directPrefix))
        {
            var direct = new DataKey(directPrefix, identity).Value;
            if (session.RuntimeNames(kind).ContainsKey(direct))
            {
                return direct;
            }
        }

        var matches = session.RuntimeNames(kind)
            .Where(item => string.Equals(item.Value, identity, StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Key)
            .Distinct(DataKeyComparer.Instance)
            .Take(2)
            .ToArray();
        return matches.Length == 1 ? matches[0] : string.Empty;
    }

    public static string ResolveStablePowerKey(DatabaseSession session, IPower power)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(power);
        if (!string.IsNullOrWhiteSpace(power.StableKey) &&
            DataKey.TryParse(power.StableKey, out var parsed) &&
            session.RuntimeNames(RecordKind.Power).ContainsKey(parsed.Value))
        {
            return parsed.Value;
        }

        return ResolveStableKey(session, RecordKind.Power, power.FullName);
    }

    public static string ResolveRuntimeIdentity(
        DatabaseSession session,
        RecordKind kind,
        string? stableKey,
        string legacyIdentity,
        params string[] preferredProperties)
    {
        if (string.IsNullOrWhiteSpace(stableKey))
        {
            return legacyIdentity;
        }

        if (kind == RecordKind.Enhancement)
        {
            var enhancement = session.RuntimeEnhancementCatalog.Enhancements.FirstOrDefault(item =>
                DataKeyComparer.Instance.Equals(item.Key, stableKey));
            if (!string.IsNullOrWhiteSpace(enhancement?.Uid)) return enhancement.Uid;
        }

        if (!DataKey.TryParse(stableKey, out var parsed))
        {
            throw new InvalidDataException($"Stable {kind} key '{stableKey}' is not present in the active provider package.");
        }

        var runtimeNames = session.RuntimeNames(kind);
        if (!runtimeNames.TryGetValue(parsed.Value, out var runtimeIdentity))
        {
            // Runtime sessions use the compact typed-name index. Editor and
            // compatibility tests may intentionally construct a package-shaped
            // session instead, so retain a bounded fallback for those sessions
            // without making normal activation retain the canonical graph.
            if (!session.RuntimeRecords.TryGetValue(parsed.Value, out var record) || record.Kind != kind)
            {
                throw new InvalidDataException($"Stable {kind} key '{stableKey}' is not present in the active provider package.");
            }

            runtimeIdentity = preferredProperties
                .Select(name => record.Properties.FirstOrDefault(property =>
                    property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value)
                .FirstOrDefault(value => value?.Kind == DataValueKind.String &&
                                         !string.IsNullOrWhiteSpace(value.StringValue))
                ?.StringValue;
            if (string.IsNullOrWhiteSpace(runtimeIdentity))
            {
                runtimeIdentity = record.InternalName;
            }
        }

        // Enhancement records retain the provider's source canonical_id for
        // provenance. It is not the UID used by the Mids runtime. The typed
        // enhancement catalog is the package contract that owns that identity.
        if (kind == RecordKind.Enhancement)
        {
            var enhancement = session.RuntimeEnhancementCatalog.Enhancements.FirstOrDefault(item =>
                DataKeyComparer.Instance.Equals(item.Key, parsed.Value));
            if (!string.IsNullOrWhiteSpace(enhancement?.Uid))
            {
                return enhancement.Uid;
            }
        }

        return string.IsNullOrWhiteSpace(runtimeIdentity) ? parsed.Identity : runtimeIdentity;
    }

    public static bool ContainsStableKey(DatabaseSession session, RecordKind kind, string? stableKey)
    {
        if (string.IsNullOrWhiteSpace(stableKey)) return false;
        if (session.RuntimeNames(kind).ContainsKey(stableKey)) return true;
        if (session.RuntimeRecords.TryGetValue(stableKey, out var record) && record.Kind == kind) return true;
        return kind == RecordKind.Enhancement && session.RuntimeEnhancementCatalog.Enhancements.Any(item =>
            DataKeyComparer.Instance.Equals(item.Key, stableKey));
    }
}
