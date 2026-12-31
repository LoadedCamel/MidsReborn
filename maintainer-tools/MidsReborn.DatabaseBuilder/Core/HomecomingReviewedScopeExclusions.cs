using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Exact Homecoming infrastructure exceptions to the hidden-root policy. The
/// inspected event-marker and base-teleport records have no current player,
/// pet, or enhancement entry path. Changed Omni files or incoming links block
/// the build so the dependency can be reviewed before it is omitted.
/// </summary>
internal static class HomecomingReviewedScopeExclusions
{
    private static readonly IReadOnlyDictionary<string, string> EventMarkerRoots =
        new Dictionary<string, string>(DataKeyComparer.Instance)
        {
            ["power:Temporary_Powers.SilentPowers.Drain_Power_Cells"] =
                "19f9d105106c4aa46e75e6860646cbc027e11737aaafffe40aad00bd20ade8b1",
            ["power:Temporary_Powers.SilentPowers.Summer_Event_Administrator_Grant"] =
                "485a59c0adfb8ef075660168a2de38500f3044f5cc6c16105a6904d6fe9dfd0d",
            ["power:Temporary_Powers.SilentPowers.Summer_Event_Administrator_Revoke"] =
                "400599905f9b52bc6aadbd6f63b3dcc57dd9b07e3c4c64af586e24c03c9af766"
        };

    private static readonly IReadOnlyDictionary<string, string> BaseTeleportRoots =
        new Dictionary<string, string>(DataKeyComparer.Instance)
        {
            ["power:Redirects.Pool_Teleportation.prestige_Base_Teleport"] =
                "9d1dcd102553aed13a6f634ddf50a6d6c3391c7f9a24835a432b604dd3ffccb6",
            ["power:Redirects.Pool_Teleportation.prestige_Base_Teleport_PVP"] =
                "4a66b15b943327c2581b3526bc99e990cb0058916c0dc7bdc43241c695a6eb18",
            ["power:Temporary_Powers.SilentPowers.prestige_Base_Teleport"] =
                "1b4fdaa6d87dbf654eb55624cf4727135d31aa67ce7a27eef949f254e70077ce",
            ["power:Temporary_Powers.Temporary_Powers.prestige_Base_Teleport"] =
                "1a2404d1e08e4665e85706ae853ce06a042f058af5885514786d7a640cd8eb39"
        };

    private const string PrestigeBaseTravel = "power:Prestige.Prestige_Travel.prestige_Base_Teleport";
    private const string PrestigeBaseTravelHash =
        "88b5a77c686a0cdb36917c4ca11a894172a21e9ca178731a77d8eb7278be0ad0";

    internal static IReadOnlyDictionary<string, string> EventMarkerRootHashes => EventMarkerRoots;
    internal static IReadOnlyDictionary<string, string> BaseTeleportRootHashes => BaseTeleportRoots;

    internal static bool IsReviewedRoot(PackageRecord record, ProviderId provider) =>
        provider == ProviderId.Homecoming && record.Kind == RecordKind.Power &&
        (EventMarkerRoots.TryGetValue(record.Key, out var expected) ||
         BaseTeleportRoots.TryGetValue(record.Key, out expected)) &&
        expected.Equals(record.SourceHash, StringComparison.OrdinalIgnoreCase);

    internal static void Validate(StagedProviderGraph graph, ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        if (provider != ProviderId.Homecoming) return;

        foreach (var (key, expectedHash) in EventMarkerRoots)
        {
            // Reduced test exports may not contain the reviewed SilentPowers
            // family. When present, every included exact root must still match.
            if (!graph.TryGet(key, out var root)) continue;

            if (root.Kind != RecordKind.Power ||
                !expectedHash.Equals(root.SourceHash, StringComparison.OrdinalIgnoreCase))
            {
                AddError(diagnostics, root, provider, "MRBEVENT001",
                    $"Reviewed event-only root '{key}' changed from source hash '{expectedHash}' to '{root.SourceHash}'. Review its mechanics before excluding it.");
                continue;
            }

            var incoming = graph.Records
                .Where(source => source.Kind != RecordKind.Powerset &&
                                 !DataKeyComparer.Instance.Equals(source.Key, key))
                .SelectMany(source => source.References
                    .Where(reference => DataKeyComparer.Instance.Equals(reference.TargetKey, key))
                    .Select(reference => $"{source.Key} -[{reference.Relation}]-> {key}"))
                .Order(StringComparer.Ordinal)
                .ToArray();
            if (incoming.Length > 0)
                AddError(diagnostics, root, provider, "MRBEVENT002",
                    $"Reviewed event-only root '{key}' has a new mechanical incoming link: {string.Join("; ", incoming)}. Review this link before excluding the root.");
        }

        foreach (var (key, expectedHash) in BaseTeleportRoots)
        {
            // Reduced fixture exports can omit this exact source family. A
            // present record must match its source hash and inspected links.
            if (!graph.TryGet(key, out var root)) continue;
            if (root.Kind != RecordKind.Power ||
                !expectedHash.Equals(root.SourceHash, StringComparison.OrdinalIgnoreCase))
            {
                AddError(diagnostics, root, provider, "MRBBASE001",
                    $"Reviewed base-teleport payload '{key}' changed from source hash '{expectedHash}' to '{root.SourceHash}'. Review its mechanics before excluding it.");
                continue;
            }

            var unexpected = graph.Records
                .Where(source => source.Kind != RecordKind.Powerset)
                .SelectMany(source => source.References
                    .Where(reference => DataKeyComparer.Instance.Equals(reference.TargetKey, key) &&
                                        !IsReviewedBaseTeleportLink(source, reference.Relation, key))
                    .Select(reference => $"{source.Key} -[{reference.Relation}]-> {key}"))
                .Order(StringComparer.Ordinal)
                .ToArray();
            if (unexpected.Length > 0)
                AddError(diagnostics, root, provider, "MRBBASE002",
                    $"Reviewed base-teleport payload '{key}' has a new incoming link: {string.Join("; ", unexpected)}. Review this link before excluding the payload.");
        }
    }

    internal static void ValidateScope(StagedProviderGraph graph, ScopeResult scope,
        ProviderId provider, ICollection<BuildDiagnostic> diagnostics)
    {
        if (provider != ProviderId.Homecoming || !graph.TryGet(PrestigeBaseTravel, out var source)) return;
        if (scope.Retained.Contains(source.Key) || scope.SelectableSeeds.Contains(source.Key))
            AddError(diagnostics, source, provider, "MRBBASE003",
                $"Reviewed base-travel source '{source.Key}' became a retained or selectable planner power. Review its purpose before excluding its implementation payloads.");
    }

    private static bool IsReviewedBaseTeleportLink(PackageRecord source, string relation, string targetKey)
    {
        const string redirect = "power:Redirects.Pool_Teleportation.prestige_Base_Teleport";
        const string pvpRedirect = "power:Redirects.Pool_Teleportation.prestige_Base_Teleport_PVP";
        const string zoneCheck = "power:Temporary_Powers.SilentPowers.prestige_Base_Teleport";
        const string recharge = "power:Temporary_Powers.Temporary_Powers.prestige_Base_Teleport";

        if (DataKeyComparer.Instance.Equals(source.Key, PrestigeBaseTravel) &&
            source.SourceHash.Equals(PrestigeBaseTravelHash, StringComparison.OrdinalIgnoreCase))
            return ((DataKeyComparer.Instance.Equals(targetKey, redirect) ||
                     DataKeyComparer.Instance.Equals(targetKey, pvpRedirect)) &&
                    relation.Equals("redirect", StringComparison.OrdinalIgnoreCase)) ||
                   (DataKeyComparer.Instance.Equals(targetKey, zoneCheck) &&
                    relation.Equals("expression-power", StringComparison.OrdinalIgnoreCase));
        if (DataKeyComparer.Instance.Equals(targetKey, zoneCheck))
            return ((DataKeyComparer.Instance.Equals(source.Key, redirect) ||
                     DataKeyComparer.Instance.Equals(source.Key, pvpRedirect)) &&
                    relation.Equals("granted-power", StringComparison.OrdinalIgnoreCase)) ||
                   (DataKeyComparer.Instance.Equals(source.Key, recharge) &&
                    relation.Equals("expression-power", StringComparison.OrdinalIgnoreCase));
        if (DataKeyComparer.Instance.Equals(targetKey, recharge))
            return ((DataKeyComparer.Instance.Equals(source.Key, redirect) ||
                     DataKeyComparer.Instance.Equals(source.Key, pvpRedirect)) &&
                    relation.Equals("granted-power", StringComparison.OrdinalIgnoreCase)) ||
                   (DataKeyComparer.Instance.Equals(source.Key, recharge) &&
                    relation.Equals("revoked-power", StringComparison.OrdinalIgnoreCase));
        return false;
    }

    private static void AddError(ICollection<BuildDiagnostic> diagnostics, PackageRecord root,
        ProviderId provider, string code, string message) => diagnostics.Add(new BuildDiagnostic
    {
        Severity = DiagnosticSeverity.Error,
        Code = code,
        Message = message,
        Provider = provider,
        RecordKey = root.Key,
        SourcePath = root.SourcePath,
        PlayableReachable = true,
        Impact = DiagnosticImpactKind.PlayableCalculation
    });
}
