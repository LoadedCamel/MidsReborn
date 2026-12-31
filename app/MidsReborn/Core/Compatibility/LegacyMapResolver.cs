using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Mids_Reborn.Core.BuildFile.DataModels;
using Mids_Reborn.Core.DatabaseSessions;
using MidsReborn.Data;

namespace Mids_Reborn.Core.Compatibility
{
    internal static class LegacyMapResolver
    {
        private const string PortableWorkbenchRepairMessage =
            "Portable Workbench is a crafting utility with no character-build effect and is not a planner power. Remove this saved power entry and load the build again; it cannot be replaced by another power automatically.";

        private static readonly object CurrentIdentityLookupLock = new();
        private static object? _currentIdentityDatabase;
        private static CurrentIdentityLookup? _currentIdentityLookup;

        private static bool IsExcludedPortableWorkbench(string? uid) =>
            uid is not null &&
            (uid.Equals("Temporary_Powers.Accolades.Portable_Workbench", StringComparison.OrdinalIgnoreCase) ||
             uid.Equals("Prestige.Prestige_Utility.Portable_Workbench", StringComparison.OrdinalIgnoreCase));

        public static bool TryResolveLegacyPowerTarget(
            LegacyHomecomingMap map,
            int? staticIndex,
            string? legacyTag,
            string? legacyFullName,
            IReadOnlyCollection<string> rawPowerSets,
            IReadOnlyCollection<string> mappedCurrentPowerSets,
            string classUid,
            string? parentCurrentPowerUid,
            out string currentTarget,
            out LegacyMapEntry? matchedEntry,
            out string error)
        {
            currentTarget = string.Empty;
            matchedEntry = null;
            error = string.Empty;

            if (map.Lineage == LegacyLineage.Homecoming && IsExcludedPortableWorkbench(legacyFullName))
            {
                error = PortableWorkbenchRepairMessage;
                return false;
            }

            var candidates = new List<LegacyMapEntry>();
            if (staticIndex.HasValue)
            {
                var historical = map.ResolveHistoricalPower(staticIndex.Value, legacyTag);
                if (historical.Status is HistoricalIndexResolutionStatus.Resolved or HistoricalIndexResolutionStatus.Ambiguous)
                {
                    // An index can have different meanings in different historical
                    // layouts. Keep all of them until the saved UID/name and build
                    // context have had a chance to narrow the candidates.
                    var identities = historical.Candidates;
                    if (historical.Status == HistoricalIndexResolutionStatus.Ambiguous &&
                        !string.IsNullOrWhiteSpace(legacyFullName))
                    {
                        var matchingUids = identities.Where(identity =>
                            identity.LegacyUid.Equals(legacyFullName, StringComparison.OrdinalIgnoreCase)).ToArray();
                        if (matchingUids.Length > 0)
                        {
                            identities = matchingUids;
                        }
                        else if (!legacyFullName.Contains('.'))
                        {
                            var matchingNames = identities.Where(identity =>
                                identity.DisplayName.Equals(legacyFullName, StringComparison.OrdinalIgnoreCase)).ToArray();
                            if (matchingNames.Length > 0)
                                identities = matchingNames;
                            else
                            {
                                error = $"Saved power name '{legacyFullName}' conflicts with historical static index {staticIndex.Value}. {historical.Explanation}";
                                return false;
                            }
                        }
                        else
                        {
                            error = $"Saved power UID '{legacyFullName}' conflicts with historical static index {staticIndex.Value}. {historical.Explanation}";
                            return false;
                        }
                    }

                    foreach (var identity in identities)
                    {
                        if (map.Lineage == LegacyLineage.Homecoming && IsExcludedPortableWorkbench(identity.LegacyUid))
                        {
                            error = PortableWorkbenchRepairMessage;
                            return false;
                        }
                        var candidateCount = candidates.Count;
                        if (map.TryFindScopedPowerTranslation(identity.LegacyUid, legacyTag, historical, out var scoped))
                        {
                            if (scoped!.IntentionallyRetired)
                            {
                                error = $"Historical power '{identity.LegacyUid}' was retired: {scoped.Reason}";
                                return false;
                            }
                            if (!TryCanonicalizeCurrentPower(DataKey.Parse(scoped.TargetDataKey).Identity, out var scopedTarget))
                            {
                                error = $"The current {ProviderLabel(map)} database is missing reviewed target '{scoped.TargetDataKey}'.";
                                return false;
                            }
                            candidates.Add(new LegacyMapEntry(LegacyMapKind.Power, staticIndex.Value,
                                identity.DisplayName, identity.LegacyUid, scopedTarget, 0,
                                LegacyResolutionMethod.ProviderBuildTranslation));
                        }
                        else
                        {
                            candidates.AddRange(ResolveHistoricalPowerCandidates(map, staticIndex.Value, identity));
                        }
                        if (candidates.Count == candidateCount)
                        {
                            error = $"Historical static index {staticIndex.Value} may identify '{identity.LegacyUid}', but no reviewed translation or exact current {ProviderLabel(map)} power exists. {historical.Explanation}";
                            return false;
                        }
                    }
                }
                else
                {
                    // A reviewed raw-index override is safe only when none of the
                    // versioned historical layouts identifies that index. Known
                    // layouts must first establish the old UID; UID translations
                    // then handle provider renames without changing other epochs.
                    candidates.AddRange(map.GetPowerEntries(staticIndex.Value)
                        .Where(entry => entry.ResolutionMethod == LegacyResolutionMethod.ProviderBuildTranslation));
                    if (candidates.Count == 0)
                        candidates.AddRange(map.GetPowerEntries(staticIndex.Value));
                }
            }

            if (candidates.Count == 0 && !string.IsNullOrWhiteSpace(legacyFullName))
            {
                // Power renames are resolved by the exact historical full identity.
                // A shared leaf/display name is not a safe build-file translation key.
                candidates.AddRange(map.FindPowerEntries(legacyFullName, null));
                candidates = PrioritizeProviderUidTranslations(candidates);
            }

            if (candidates.Count == 0 && TryCanonicalizeCurrentPower(legacyFullName, out currentTarget))
            {
                return true;
            }

            if (candidates.Count == 0)
            {
                error = staticIndex.HasValue
                    ? $"No {ProviderLabel(map)} legacy power mapping exists for static index {staticIndex.Value}."
                    : $"No {ProviderLabel(map)} legacy power mapping exists for '{legacyFullName}'.";
                return false;
            }

            var filteredCandidates = CanonicalizePowerCandidates(candidates);
            if (filteredCandidates.Count == 0)
            {
                error = staticIndex.HasValue
                    ? $"No valid current {ProviderLabel(map)} power target exists for static index {staticIndex.Value}."
                    : $"No valid current {ProviderLabel(map)} power target exists for '{legacyFullName}'.";
                return false;
            }

            filteredCandidates = FilterPowerCandidates(
                filteredCandidates,
                rawPowerSets,
                mappedCurrentPowerSets,
                classUid,
                parentCurrentPowerUid);

            if (filteredCandidates.Count == 1)
            {
                matchedEntry = filteredCandidates[0];
                currentTarget = matchedEntry.CurrentTarget;
                return true;
            }

            error = $"Legacy power reference '{legacyFullName ?? $"static index {staticIndex}"}' is ambiguous. Candidates: {DescribeCandidates(filteredCandidates)}";
            return false;
        }

        public static bool TryResolveNamedPowerTarget(
            LegacyHomecomingMap map,
            string? historicalDatabaseVersion,
            string? legacyFullName,
            IReadOnlyCollection<string> rawPowerSets,
            IReadOnlyCollection<string> mappedCurrentPowerSets,
            string classUid,
            string? parentCurrentPowerUid,
            out string currentTarget,
            out LegacyMapEntry? matchedEntry,
            out string error)
        {
            currentTarget = string.Empty;
            matchedEntry = null;
            error = string.Empty;
            if (map.TryFindScopedPowerTranslation(legacyFullName, historicalDatabaseVersion, null, out var scoped))
            {
                if (scoped!.IntentionallyRetired)
                {
                    error = $"Historical power '{legacyFullName}' was retired: {scoped.Reason}";
                    return false;
                }
                if (TryCanonicalizeCurrentPower(DataKey.Parse(scoped.TargetDataKey).Identity, out currentTarget))
                    return true;

                error = $"The current {ProviderLabel(map)} database is missing the reviewed target '{scoped.TargetDataKey}' for '{legacyFullName}'.";
                return false;
            }

            return TryResolvePowerTarget(
                map,
                null,
                legacyFullName,
                rawPowerSets,
                mappedCurrentPowerSets,
                classUid,
                parentCurrentPowerUid,
                out currentTarget,
                out matchedEntry,
                out error);
        }

        public static bool TryResolvePowerSetTarget(
            LegacyHomecomingMap map,
            string? legacyPowerSet,
            out string currentPowerSet,
            out string error)
        {
            currentPowerSet = string.Empty;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(legacyPowerSet))
            {
                return false;
            }

            // Historical compatibility is stored at power granularity. Infer a
            // renamed set only when every usable power translation for that exact
            // old prefix converges on one current set. This covers set-only build
            // references without maintaining a second version-by-version alias
            // table, while deliberately refusing ambiguous families.
            var currentPowerSets = map.Entries
                .Where(entry => entry.Kind == LegacyMapKind.Power &&
                                string.Equals(
                                    ExtractPowerSetPrefix(entry.LegacyFullName),
                                    legacyPowerSet,
                                    StringComparison.OrdinalIgnoreCase))
                .Select(entry =>
                    TryCanonicalizeCurrentPower(entry.CurrentTarget, out var currentPower)
                        ? ExtractPowerSetPrefix(currentPower)
                        : string.Empty)
                .Where(powerSet => !string.IsNullOrWhiteSpace(powerSet) &&
                                   DatabaseAPI.GetPowersetByName(powerSet) != null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(powerSet => powerSet, StringComparer.OrdinalIgnoreCase)
                .Take(2)
                .ToArray();

            if (currentPowerSets.Length == 1)
            {
                currentPowerSet = currentPowerSets[0];
                return true;
            }

            if (currentPowerSets.Length > 1)
            {
                error = $"Legacy powerset '{legacyPowerSet}' is ambiguous. Candidates: {string.Join(", ", currentPowerSets)}";
            }

            return false;
        }

        public static bool TryResolvePowerTarget(
            LegacyHomecomingMap map,
            int? staticIndex,
            string? legacyFullName,
            IReadOnlyCollection<string> rawPowerSets,
            IReadOnlyCollection<string> mappedCurrentPowerSets,
            string classUid,
            string? parentCurrentPowerUid,
            out string currentTarget,
            out LegacyMapEntry? matchedEntry,
            out string error)
        {
            currentTarget = string.Empty;
            matchedEntry = null;
            error = string.Empty;
            if (map.Lineage == LegacyLineage.Homecoming && IsExcludedPortableWorkbench(legacyFullName))
            {
                error = PortableWorkbenchRepairMessage;
                return false;
            }

            var candidates = new List<LegacyMapEntry>();
            if (!string.IsNullOrWhiteSpace(legacyFullName))
            {
                candidates.AddRange(map.FindPowerEntries(legacyFullName, null));
                candidates = PrioritizeProviderUidTranslations(candidates);
            }

            if (candidates.Count == 0 && staticIndex.HasValue)
            {
                candidates.AddRange(map.GetPowerEntries(staticIndex.Value));
            }

            // Explicit provider translations take precedence over a current record
            // with the old UID. This is what makes reviewed renames/replacements
            // deterministic for newer name-based character builds.
            if (candidates.Count == 0 && TryCanonicalizeCurrentPower(legacyFullName, out currentTarget))
            {
                return true;
            }

            if (candidates.Count == 0)
            {
                error = staticIndex.HasValue
                    ? $"No {ProviderLabel(map)} legacy power mapping exists for static index {staticIndex.Value}."
                    : $"No {ProviderLabel(map)} legacy power mapping exists for '{legacyFullName}'.";
                return false;
            }

            var filteredCandidates = CanonicalizePowerCandidates(candidates);
            if (filteredCandidates.Count == 0)
            {
                error = staticIndex.HasValue
                    ? $"No valid current {ProviderLabel(map)} power target exists for static index {staticIndex.Value}."
                    : $"No valid current {ProviderLabel(map)} power target exists for '{legacyFullName}'.";
                return false;
            }

            filteredCandidates = FilterPowerCandidates(
                filteredCandidates,
                rawPowerSets,
                mappedCurrentPowerSets,
                classUid,
                parentCurrentPowerUid);

            if (filteredCandidates.Count == 1)
            {
                matchedEntry = filteredCandidates[0];
                currentTarget = matchedEntry.CurrentTarget;
                return true;
            }

            error = $"Legacy power reference '{legacyFullName ?? $"static index {staticIndex}"}' is ambiguous. Candidates: {DescribeCandidates(filteredCandidates)}";
            return false;
        }

        public static bool TryResolveLegacyEnhancementTarget(
            LegacyHomecomingMap map,
            int? staticIndex,
            string? legacyTag,
            string? legacyFullName,
            string? legacyDisplayName,
            string currentPowerUid,
            IReadOnlyCollection<string> resolvedSetUids,
            out string currentTarget,
            out LegacyMapEntry? matchedEntry,
            out string error)
        {
            currentTarget = string.Empty;
            matchedEntry = null;
            error = string.Empty;

            var candidates = new List<LegacyMapEntry>();
            if (staticIndex.HasValue)
            {
                var historical = map.ResolveHistoricalEnhancement(staticIndex.Value, legacyTag);
                if (historical.Status is HistoricalIndexResolutionStatus.Resolved or HistoricalIndexResolutionStatus.Ambiguous)
                {
                    var identities = historical.Candidates;
                    if (historical.Status == HistoricalIndexResolutionStatus.Ambiguous)
                    {
                        var savedIdentity = !string.IsNullOrWhiteSpace(legacyFullName)
                            ? legacyFullName
                            : legacyDisplayName;
                        if (!string.IsNullOrWhiteSpace(savedIdentity))
                        {
                            var matchingUids = identities.Where(identity =>
                                identity.LegacyUid.Equals(savedIdentity, StringComparison.OrdinalIgnoreCase)).ToArray();
                            var matchingNames = identities.Where(identity =>
                                identity.DisplayName.Equals(savedIdentity, StringComparison.OrdinalIgnoreCase)).ToArray();
                            if (matchingUids.Length > 0)
                                identities = matchingUids;
                            else if (matchingNames.Length > 0)
                                identities = matchingNames;
                            else
                            {
                                error = $"Saved enhancement '{savedIdentity}' conflicts with historical static index {staticIndex.Value}. {historical.Explanation}";
                                return false;
                            }
                        }
                    }
                    foreach (var identity in identities)
                    {
                        var candidateCount = candidates.Count;
                        candidates.AddRange(ResolveHistoricalEnhancementCandidates(map, staticIndex.Value, identity));
                        if (candidates.Count == candidateCount)
                        {
                            error = $"Historical static index {staticIndex.Value} may identify '{identity.LegacyUid}', but no reviewed translation or exact current {ProviderLabel(map)} enhancement exists. {historical.Explanation}";
                            return false;
                        }
                    }
                }
                else
                {
                    candidates.AddRange(map.GetEnhancementEntries(staticIndex.Value)
                        .Where(entry => entry.ResolutionMethod == LegacyResolutionMethod.ProviderBuildTranslation));
                    if (candidates.Count == 0)
                        candidates.AddRange(map.GetEnhancementEntries(staticIndex.Value));
                }
            }

            if (candidates.Count == 0 && !string.IsNullOrWhiteSpace(legacyFullName))
            {
                candidates.AddRange(map.FindEnhancementEntries(legacyFullName, ExtractLeafName(legacyFullName)));
                candidates = PrioritizeProviderUidTranslations(candidates);
            }

            if (candidates.Count == 0 && !string.IsNullOrWhiteSpace(legacyDisplayName))
            {
                candidates.AddRange(map.FindEnhancementEntries(legacyDisplayName, legacyDisplayName));
            }

            if (candidates.Count == 0 &&
                !string.IsNullOrWhiteSpace(legacyDisplayName) &&
                TryResolveEnhancementDisplayName(map, legacyDisplayName, currentPowerUid, resolvedSetUids, out currentTarget))
            {
                return true;
            }

            if (candidates.Count == 0 && TryCanonicalizeCurrentEnhancement(legacyFullName, out currentTarget))
            {
                return true;
            }

            if (candidates.Count == 0)
            {
                error = staticIndex.HasValue
                    ? $"No {ProviderLabel(map)} legacy enhancement mapping exists for static index {staticIndex.Value}."
                    : $"No {ProviderLabel(map)} legacy enhancement mapping exists for '{DescribeLegacyEnhancementReference(legacyFullName, legacyDisplayName, staticIndex)}'.";
                return false;
            }

            var filteredCandidates = CanonicalizeEnhancementCandidates(candidates);
            if (filteredCandidates.Count == 0)
            {
                error = staticIndex.HasValue
                    ? $"No valid current {ProviderLabel(map)} enhancement target exists for static index {staticIndex.Value}."
                    : $"No valid current {ProviderLabel(map)} enhancement target exists for '{DescribeLegacyEnhancementReference(legacyFullName, legacyDisplayName, staticIndex)}'.";
                return false;
            }

            filteredCandidates = FilterEnhancementCandidates(filteredCandidates, currentPowerUid, resolvedSetUids);

            if (filteredCandidates.Count == 1)
            {
                matchedEntry = filteredCandidates[0];
                currentTarget = matchedEntry.CurrentTarget;
                return true;
            }

            error = $"Legacy enhancement reference '{DescribeLegacyEnhancementReference(legacyFullName, legacyDisplayName, staticIndex)}' is ambiguous. Candidates: {DescribeCandidates(filteredCandidates)}";
            return false;
        }

        public static bool TryResolveNamedEnhancementTarget(
            LegacyHomecomingMap map,
            string? legacyFullName,
            string? legacyDisplayName,
            string currentPowerUid,
            IReadOnlyCollection<string> resolvedSetUids,
            out string currentTarget,
            out LegacyMapEntry? matchedEntry,
            out string error)
        {
            return TryResolveEnhancementTarget(
                map,
                null,
                legacyFullName,
                legacyDisplayName,
                currentPowerUid,
                resolvedSetUids,
                out currentTarget,
                out matchedEntry,
                out error);
        }

        public static bool TryResolveEnhancementTarget(
            LegacyHomecomingMap map,
            int? staticIndex,
            string? legacyFullName,
            string? legacyDisplayName,
            string currentPowerUid,
            IReadOnlyCollection<string> resolvedSetUids,
            out string currentTarget,
            out LegacyMapEntry? matchedEntry,
            out string error)
        {
            currentTarget = string.Empty;
            matchedEntry = null;
            error = string.Empty;

            var candidates = new List<LegacyMapEntry>();
            if (!string.IsNullOrWhiteSpace(legacyFullName))
            {
                candidates.AddRange(map.FindEnhancementEntries(legacyFullName, ExtractLeafName(legacyFullName)));
                candidates = PrioritizeProviderUidTranslations(candidates);
            }

            if (candidates.Count == 0 && !string.IsNullOrWhiteSpace(legacyDisplayName))
            {
                candidates.AddRange(map.FindEnhancementEntries(legacyDisplayName, legacyDisplayName));
            }

            if (candidates.Count == 0 && staticIndex.HasValue)
            {
                candidates.AddRange(map.GetEnhancementEntries(staticIndex.Value));
            }

            if (candidates.Count == 0 && TryCanonicalizeCurrentEnhancement(legacyFullName, out currentTarget))
            {
                return true;
            }

            if (candidates.Count == 0 &&
                !string.IsNullOrWhiteSpace(legacyDisplayName) &&
                TryResolveEnhancementDisplayName(map, legacyDisplayName, currentPowerUid, resolvedSetUids, out currentTarget))
            {
                return true;
            }

            if (candidates.Count == 0)
            {
                error = staticIndex.HasValue
                    ? $"No {ProviderLabel(map)} legacy enhancement mapping exists for static index {staticIndex.Value}."
                    : $"No {ProviderLabel(map)} legacy enhancement mapping exists for '{DescribeLegacyEnhancementReference(legacyFullName, legacyDisplayName, staticIndex)}'.";
                return false;
            }

            var filteredCandidates = CanonicalizeEnhancementCandidates(candidates);
            if (filteredCandidates.Count == 0)
            {
                error = staticIndex.HasValue
                    ? $"No valid current {ProviderLabel(map)} enhancement target exists for static index {staticIndex.Value}."
                    : $"No valid current {ProviderLabel(map)} enhancement target exists for '{DescribeLegacyEnhancementReference(legacyFullName, legacyDisplayName, staticIndex)}'.";
                return false;
            }

            filteredCandidates = FilterEnhancementCandidates(filteredCandidates, currentPowerUid, resolvedSetUids);

            if (filteredCandidates.Count == 1)
            {
                matchedEntry = filteredCandidates[0];
                currentTarget = matchedEntry.CurrentTarget;
                return true;
            }

            error = $"Legacy enhancement reference '{DescribeLegacyEnhancementReference(legacyFullName, legacyDisplayName, staticIndex)}' is ambiguous. Candidates: {DescribeCandidates(filteredCandidates)}";
            return false;
        }

        public static bool TryResolveCurrentEnhancementSet(
            LegacyHomecomingMap map,
            string? legacySetValue,
            out string currentSetUid)
        {
            currentSetUid = string.Empty;
            if (string.IsNullOrWhiteSpace(legacySetValue))
            {
                return false;
            }

            var mappedEntries = DistinctCanonicalSetTargets(
                PrioritizeProviderUidTranslations(map.FindEnhancementSetEntries(legacySetValue, legacySetValue)));
            if (mappedEntries.Length == 1)
            {
                currentSetUid = mappedEntries[0];
                return true;
            }

            return TryCanonicalizeCurrentEnhancementSet(legacySetValue, out currentSetUid);
        }

        public static bool TryCanonicalizeCurrentPower(string? powerUid, out string canonicalPowerUid)
        {
            canonicalPowerUid = string.Empty;
            if (string.IsNullOrWhiteSpace(powerUid))
            {
                return false;
            }

            var normalizedUid = DatabaseSessionManager.Instance.Current.RuntimePlannerState.ResolveLegacyPowerName(powerUid);
            if (string.IsNullOrWhiteSpace(normalizedUid) ||
                !GetCurrentIdentityLookup().PowerByUid.TryGetValue(normalizedUid, out var currentUid))
            {
                return false;
            }

            canonicalPowerUid = currentUid;
            return true;
        }

        private static List<LegacyMapEntry> PrioritizeProviderUidTranslations(IEnumerable<LegacyMapEntry> candidates)
        {
            var materialized = candidates.ToList();
            var explicitUidTranslations = materialized
                .Where(entry => entry.ResolutionMethod == LegacyResolutionMethod.ProviderBuildTranslation &&
                                !entry.StaticIndex.HasValue)
                .ToList();
            return explicitUidTranslations.Count > 0 ? explicitUidTranslations : materialized;
        }

        private static IReadOnlyList<LegacyMapEntry> ResolveHistoricalPowerCandidates(
            LegacyHomecomingMap map,
            int staticIndex,
            HistoricalIndexIdentity identity)
        {
            // A resolved historical index has already established the old UID;
            // do not let a reused current UID change what that index meant.
            var exactUidMappings = map.FindPowerEntries(identity.LegacyUid, identity.LegacyUid);
            var reviewed = exactUidMappings
                .Where(entry => entry.ResolutionMethod == LegacyResolutionMethod.ProviderBuildTranslation)
                .ToArray();
            if (reviewed.Length > 0)
                return reviewed;

            // The epoch establishes which exact UID the old numeric index meant.
            // LegacyLoadMap then translates that UID to the current provider UID.
            // Do not require every exact snapshot translation to be duplicated as
            // a provider rule: doing so discarded valid mappings such as
            // Inherent.Inherent.Rage_Buff -> Inherent.Inherent.Rage.
            var compiledUidMappings = exactUidMappings
                .Where(entry => !string.IsNullOrWhiteSpace(entry.CurrentTarget))
                .ToArray();
            if (compiledUidMappings.Length > 0)
                return compiledUidMappings;

            return TryCanonicalizeCurrentPower(identity.LegacyUid, out var currentUid)
                ? [new LegacyMapEntry(
                    LegacyMapKind.Power,
                    staticIndex,
                    identity.DisplayName,
                    identity.LegacyUid,
                    currentUid,
                    0,
                    LegacyResolutionMethod.ExactLegacyFullName)]
                : [];
        }

        private static IReadOnlyList<LegacyMapEntry> ResolveHistoricalEnhancementCandidates(
            LegacyHomecomingMap map,
            int staticIndex,
            HistoricalIndexIdentity identity)
        {
            var exactUidMappings = map.FindEnhancementEntries(identity.LegacyUid, identity.LegacyUid);
            var reviewed = exactUidMappings
                .Where(entry => entry.ResolutionMethod == LegacyResolutionMethod.ProviderBuildTranslation)
                .ToArray();
            if (reviewed.Length > 0)
                return reviewed;

            // Enhancement indexes use the same two-stage lookup as powers: the
            // historical epoch supplies the old UID, then the compiled snapshot
            // translates that UID when its current storage identity changed.
            var compiledUidMappings = exactUidMappings
                .Where(entry => !string.IsNullOrWhiteSpace(entry.CurrentTarget))
                .ToArray();
            if (compiledUidMappings.Length > 0)
                return compiledUidMappings;

            return TryCanonicalizeCurrentEnhancement(identity.LegacyUid, out var currentUid)
                ? [new LegacyMapEntry(
                    LegacyMapKind.Enhancement,
                    staticIndex,
                    identity.DisplayName,
                    identity.LegacyUid,
                    currentUid,
                    0,
                    LegacyResolutionMethod.ExactLegacyFullName)]
                : [];
        }

        private static string ProviderLabel(LegacyHomecomingMap map) => map.Lineage switch
        {
            LegacyLineage.Homecoming => "Homecoming",
            LegacyLineage.Rebirth => "Rebirth",
            LegacyLineage.Thunderspy => "ThunderSpy",
            _ => "provider"
        };

        public static bool TryCanonicalizeCurrentEnhancement(string? enhancementUid, out string canonicalEnhancementUid)
        {
            canonicalEnhancementUid = string.Empty;
            if (string.IsNullOrWhiteSpace(enhancementUid))
            {
                return false;
            }

            var lookup = GetCurrentIdentityLookup();
            if ((lookup.EnhancementByUid.TryGetValue(enhancementUid, out canonicalEnhancementUid) &&
                 !string.IsNullOrWhiteSpace(canonicalEnhancementUid)) ||
                (lookup.EnhancementByName.TryGetValue(enhancementUid, out canonicalEnhancementUid) &&
                 !string.IsNullOrWhiteSpace(canonicalEnhancementUid)))
            {
                return true;
            }

            var normalized = NormalizeDisplayKey(enhancementUid);
            if (lookup.EnhancementByNormalizedIdentity.TryGetValue(normalized, out canonicalEnhancementUid) &&
                !string.IsNullOrWhiteSpace(canonicalEnhancementUid))
            {
                return true;
            }

            // Retain Mids' classic-origin/legacy alias translations as a final
            // fallback. Exact current identities and names above are O(1), which
            // avoids rescanning thousands of enhancements for every legacy-map row.
            var enhancementId = DatabaseAPI.GetEnhancementByUIDName(enhancementUid);
            if (enhancementId < 0)
            {
                return false;
            }

            canonicalEnhancementUid = DatabaseAPI.Database.Enhancements[enhancementId].UID;
            return !string.IsNullOrWhiteSpace(canonicalEnhancementUid);
        }

        public static bool TryCanonicalizeCurrentEnhancementSet(string? setUid, out string canonicalSetUid)
        {
            canonicalSetUid = string.Empty;
            if (string.IsNullOrWhiteSpace(setUid))
            {
                return false;
            }

            var lookup = GetCurrentIdentityLookup();
            if ((lookup.EnhancementSetByUid.TryGetValue(setUid, out canonicalSetUid) &&
                 !string.IsNullOrWhiteSpace(canonicalSetUid)) ||
                (lookup.EnhancementSetByName.TryGetValue(setUid, out canonicalSetUid) &&
                 !string.IsNullOrWhiteSpace(canonicalSetUid)))
            {
                return true;
            }

            var normalized = NormalizeEnhancementSetKey(setUid);
            return lookup.EnhancementSetByNormalizedIdentity.TryGetValue(normalized, out canonicalSetUid) &&
                   !string.IsNullOrWhiteSpace(canonicalSetUid);
        }

        internal static bool TryGetCurrentEnhancementIndex(string uid, out int index) =>
            GetCurrentIdentityLookup().EnhancementIndexByUid.TryGetValue(uid, out index);

        private static CurrentIdentityLookup GetCurrentIdentityLookup()
        {
            var database = DatabaseAPI.Database;
            lock (CurrentIdentityLookupLock)
            {
                if (!ReferenceEquals(_currentIdentityDatabase, database) || _currentIdentityLookup == null)
                {
                    _currentIdentityLookup = BuildCurrentIdentityLookup();
                    _currentIdentityDatabase = database;
                }

                return _currentIdentityLookup;
            }
        }

        private static CurrentIdentityLookup BuildCurrentIdentityLookup()
        {
            var result = new CurrentIdentityLookup();
            foreach (var power in DatabaseAPI.Database.Power)
            {
                if (power == null || string.IsNullOrWhiteSpace(power.FullName)) continue;
                result.PowerByUid.TryAdd(power.FullName, power.FullName);
            }

            var enhancements = DatabaseAPI.Database.Enhancements;
            for (var index = 0; index < enhancements.Length; index++)
            {
                var enhancement = enhancements[index];
                if (enhancement == null || string.IsNullOrWhiteSpace(enhancement.UID)) continue;
                AddUnique(result.EnhancementByUid, enhancement.UID, enhancement.UID);
                AddUnique(result.EnhancementByName, enhancement.LongName, enhancement.UID);
                AddUnique(result.EnhancementByName, enhancement.Name, enhancement.UID);
                AddUnique(result.EnhancementByName, enhancement.ShortName, enhancement.UID);
                AddUnique(result.EnhancementByNormalizedIdentity, NormalizeDisplayKey(enhancement.UID), enhancement.UID);
                AddUnique(result.EnhancementByNormalizedIdentity, NormalizeDisplayKey(enhancement.LongName), enhancement.UID);
                AddUnique(result.EnhancementByNormalizedIdentity, NormalizeDisplayKey(enhancement.Name), enhancement.UID);
                AddUnique(result.EnhancementByNormalizedIdentity, NormalizeDisplayKey(enhancement.ShortName), enhancement.UID);
                result.EnhancementIndexByUid[enhancement.UID] = index;
            }

            // Legacy compatibility entries in an .mrbdb deliberately target
            // stable DataKeys, while character-build enhancement slots still
            // consume the established Mids UID.  Register both the complete key
            // and its identity portion so the package compatibility section can
            // bridge those two identity domains without relying on names or
            // fuzzy matching.
            var enhancementCatalog = DatabaseSessionManager.Instance.Current.RuntimeEnhancementCatalog;
            var compiledEnhancements = enhancementCatalog.Enhancements
                .ToDictionary(item => item.Key, DataKeyComparer.Instance);
            foreach (var enhancement in enhancementCatalog.Enhancements)
            {
                AddPackageIdentity(result.EnhancementByName, enhancement.Key, enhancement.Uid);
                foreach (var alias in enhancement.Aliases)
                {
                    AddUnique(result.EnhancementByName, alias, enhancement.Uid);
                    AddUnique(result.EnhancementByNormalizedIdentity, NormalizeDisplayKey(alias), enhancement.Uid);
                }
            }

            foreach (var variantGroup in enhancementCatalog.ClassicVariantGroups)
            {
                if (!compiledEnhancements.TryGetValue(variantGroup.CanonicalEnhancementKey, out var canonical))
                {
                    continue;
                }

                AddPackageIdentity(result.EnhancementByName, variantGroup.CanonicalEnhancementKey, canonical.Uid);
                foreach (var sourceKey in variantGroup.SourceEnhancementKeys)
                {
                    AddPackageIdentity(result.EnhancementByName, sourceKey, canonical.Uid);
                }
            }

            foreach (var set in DatabaseAPI.Database.EnhancementSets.Where(set => set != null))
            {
                if (string.IsNullOrWhiteSpace(set.Uid)) continue;
                AddUnique(result.EnhancementSetByUid, set.Uid, set.Uid);
                AddUnique(result.EnhancementSetByName, set.DisplayName, set.Uid);
                AddUnique(result.EnhancementSetByName, set.ShortName, set.Uid);
                AddUnique(result.EnhancementSetByNormalizedIdentity, NormalizeEnhancementSetKey(set.Uid), set.Uid);
                AddUnique(result.EnhancementSetByNormalizedIdentity, NormalizeEnhancementSetKey(set.DisplayName), set.Uid);
                AddUnique(result.EnhancementSetByNormalizedIdentity, NormalizeEnhancementSetKey(set.ShortName), set.Uid);
            }

            foreach (var set in enhancementCatalog.Sets)
            {
                AddPackageIdentity(result.EnhancementSetByName, set.Key, set.Uid);
            }

            return result;
        }

        private static void AddPackageIdentity(
            IDictionary<string, string> lookup,
            string? dataKeyValue,
            string runtimeUid)
        {
            if (string.IsNullOrWhiteSpace(dataKeyValue) || string.IsNullOrWhiteSpace(runtimeUid))
            {
                return;
            }

            AddUnique(lookup, dataKeyValue, runtimeUid);
            if (DataKey.TryParse(dataKeyValue, out var dataKey))
            {
                AddUnique(lookup, dataKey.Identity, runtimeUid);
            }
        }

        private static void AddUnique(IDictionary<string, string> lookup, string? key, string value)
        {
            if (string.IsNullOrWhiteSpace(key)) return;
            if (!lookup.TryGetValue(key, out var existing))
            {
                lookup[key] = value;
                return;
            }

            if (!string.Equals(existing, value, StringComparison.OrdinalIgnoreCase))
            {
                // Empty marks an ambiguous name. It is deliberately not resolved.
                lookup[key] = string.Empty;
            }
        }

        private sealed class CurrentIdentityLookup
        {
            public Dictionary<string, string> PowerByUid { get; } = new(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> EnhancementByUid { get; } = new(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> EnhancementByName { get; } = new(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> EnhancementByNormalizedIdentity { get; } = new(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, int> EnhancementIndexByUid { get; } = new(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> EnhancementSetByUid { get; } = new(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> EnhancementSetByName { get; } = new(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> EnhancementSetByNormalizedIdentity { get; } = new(StringComparer.OrdinalIgnoreCase);
        }

        private static List<LegacyMapEntry> FilterPowerCandidates(
            List<LegacyMapEntry> candidates,
            IReadOnlyCollection<string> rawPowerSets,
            IReadOnlyCollection<string> mappedCurrentPowerSets,
            string classUid,
            string? parentCurrentPowerUid)
        {
            if (candidates.Count <= 1)
            {
                return candidates;
            }

            if (!string.IsNullOrWhiteSpace(parentCurrentPowerUid))
            {
                var subPowerMatches = candidates
                    .Where(candidate => SamePowerFamily(candidate.CurrentTarget, parentCurrentPowerUid))
                    .ToList();
                if (subPowerMatches.Count == 1)
                {
                    return subPowerMatches;
                }

                if (subPowerMatches.Count > 0)
                {
                    candidates = subPowerMatches;
                }
            }

            var exactPowersetMatches = candidates
                .Where(candidate => CandidateMatchesExactPowersetContext(candidate.CurrentTarget, rawPowerSets, mappedCurrentPowerSets))
                .ToList();
            if (exactPowersetMatches.Count == 1)
            {
                return exactPowersetMatches;
            }

            if (exactPowersetMatches.Count > 0)
            {
                candidates = exactPowersetMatches;
            }

            var contextMatches = candidates
                .Where(candidate => CandidateMatchesBuildContext(candidate.CurrentTarget, rawPowerSets, mappedCurrentPowerSets, classUid))
                .ToList();
            if (contextMatches.Count == 1)
            {
                return contextMatches;
            }

            return contextMatches.Count > 0
                ? contextMatches
                : candidates;
        }

        private static bool CandidateMatchesBuildContext(
            string currentTarget,
            IReadOnlyCollection<string> rawPowerSets,
            IReadOnlyCollection<string> mappedCurrentPowerSets,
            string classUid)
        {
            var powerId = DatabaseAPI.PiDFromUidPower(currentTarget);
            if (powerId < 0)
            {
                return false;
            }

            var power = DatabaseAPI.Database.Power[powerId];
            var powerset = power.GetPowerSet();
            if (powerset == null)
            {
                return false;
            }

            if (power.GroupName is "Inherent" or "Temporary_Powers" or "Incarnate" or "Pets" or "Redirects" or "Set_Bonus")
            {
                return true;
            }

            if (powerset.SetType is Enums.ePowerSetType.Pool or Enums.ePowerSetType.Ancillary)
            {
                return MatchesPowerset(powerset.FullName, rawPowerSets, mappedCurrentPowerSets);
            }

            if (powerset.nArchetype > -1)
            {
                var classIndex = DatabaseAPI.NidFromUidClass(classUid);
                if (classIndex > -1 && powerset.nArchetype == classIndex)
                {
                    return MatchesPowerset(powerset.FullName, rawPowerSets, mappedCurrentPowerSets) || powerset.SetType is Enums.ePowerSetType.Primary or Enums.ePowerSetType.Secondary;
                }
            }

            return MatchesPowerset(powerset.FullName, rawPowerSets, mappedCurrentPowerSets);
        }

        private static bool CandidateMatchesExactPowersetContext(
            string currentTarget,
            IReadOnlyCollection<string> rawPowerSets,
            IReadOnlyCollection<string> mappedCurrentPowerSets)
        {
            var powerId = DatabaseAPI.PiDFromUidPower(currentTarget);
            if (powerId < 0)
            {
                return false;
            }

            var powersetFullName = DatabaseAPI.Database.Power[powerId].GetPowerSet()?.FullName;
            if (string.IsNullOrWhiteSpace(powersetFullName))
            {
                return false;
            }

            return rawPowerSets.Any(raw => string.Equals(raw, powersetFullName, StringComparison.OrdinalIgnoreCase)) ||
                   mappedCurrentPowerSets.Any(mapped => string.Equals(mapped, powersetFullName, StringComparison.OrdinalIgnoreCase));
        }

        private static bool MatchesPowerset(
            string currentPowerset,
            IReadOnlyCollection<string> rawPowerSets,
            IReadOnlyCollection<string> mappedCurrentPowerSets)
        {
            if (rawPowerSets.Any(raw => PowerSetKeysMatch(currentPowerset, raw)))
            {
                return true;
            }

            return mappedCurrentPowerSets.Any(mapped => PowerSetKeysMatch(currentPowerset, mapped));
        }

        private static List<LegacyMapEntry> FilterEnhancementCandidates(
            List<LegacyMapEntry> candidates,
            string currentPowerUid,
            IReadOnlyCollection<string> resolvedSetUids)
        {
            if (candidates.Count <= 1)
            {
                return candidates;
            }

            var powerId = DatabaseAPI.PiDFromUidPower(currentPowerUid);
            if (powerId > -1)
            {
                var currentPower = DatabaseAPI.Database.Power[powerId];
                var validCandidates = candidates
                    .Where(candidate =>
                    {
                        var enhancementId = DatabaseAPI.NidFromUidEnh(candidate.CurrentTarget);
                        return enhancementId >= 0 &&
                               DatabaseAPI.ValidateEnhancementForPower(currentPower, enhancementId).IsValid;
                    })
                    .ToList();

                if (validCandidates.Count == 1)
                {
                    return validCandidates;
                }

                if (validCandidates.Count > 0)
                {
                    candidates = validCandidates;
                }
            }

            if (resolvedSetUids.Count > 0)
            {
                var setMatches = candidates
                    .Where(candidate =>
                    {
                        var enhancementId = DatabaseAPI.NidFromUidEnh(candidate.CurrentTarget);
                        if (enhancementId < 0)
                        {
                            return false;
                        }

                        var setUid = DatabaseAPI.Database.Enhancements[enhancementId].UIDSet;
                        return !string.IsNullOrWhiteSpace(setUid) &&
                               resolvedSetUids.Contains(setUid, StringComparer.OrdinalIgnoreCase);
                    })
                    .ToList();

                if (setMatches.Count == 1)
                {
                    return setMatches;
                }

                if (setMatches.Count > 0)
                {
                    candidates = setMatches;
                }
            }

            return candidates;
        }

        private static bool TryResolveEnhancementDisplayName(
            LegacyHomecomingMap map,
            string legacyDisplayName,
            string currentPowerUid,
            IReadOnlyCollection<string> resolvedSetUids,
            out string currentTarget)
        {
            currentTarget = string.Empty;

            var currentUid = DatabaseAPI.GetEnhancementUid(legacyDisplayName);
            if (TryCanonicalizeCurrentEnhancement(currentUid, out currentTarget))
            {
                return true;
            }

            var normalizedDisplayName = NormalizeDisplayKey(legacyDisplayName);
            var directMatches = DatabaseAPI.Database.Enhancements
                .Where(enhancement => enhancement != null &&
                                      (NormalizeDisplayKey(enhancement.LongName) == normalizedDisplayName ||
                                       NormalizeDisplayKey(enhancement.Name) == normalizedDisplayName ||
                                       NormalizeDisplayKey(enhancement.ShortName) == normalizedDisplayName ||
                                       NormalizeDisplayKey(enhancement.UID) == normalizedDisplayName))
                .Select(enhancement => enhancement!.UID)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(2)
                .ToArray();
            if (directMatches.Length == 1)
            {
                currentTarget = directMatches[0];
                return true;
            }

            var mappedRows = DistinctCanonicalEnhancementTargets(map.FindEnhancementEntries(legacyDisplayName, legacyDisplayName));
            if (mappedRows.Length == 1)
            {
                currentTarget = mappedRows[0];
                return true;
            }

            if (!TrySplitEnhancementDisplayName(legacyDisplayName, out var legacySetName, out var legacyPieceName))
            {
                return false;
            }

            var candidateSetUids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (TryResolveCurrentEnhancementSet(map, legacySetName, out var mappedSetUid))
            {
                candidateSetUids.Add(mappedSetUid);
            }

            foreach (var enhancementSet in DatabaseAPI.Database.EnhancementSets.Where(set => set != null))
            {
                if (NormalizeDisplayKey(enhancementSet!.DisplayName) == NormalizeDisplayKey(legacySetName) ||
                    NormalizeDisplayKey(enhancementSet.ShortName) == NormalizeDisplayKey(legacySetName) ||
                    NormalizeDisplayKey(enhancementSet.Uid) == NormalizeDisplayKey(legacySetName))
                {
                    candidateSetUids.Add(enhancementSet.Uid);
                }
            }

            var mappedPieceCandidates = CanonicalizeEnhancementCandidates(
                map.FindEnhancementEntries(legacyPieceName, legacyPieceName));
            if (mappedPieceCandidates.Count > 0)
            {
                mappedPieceCandidates = FilterEnhancementCandidatesBySetUids(mappedPieceCandidates, candidateSetUids);
                mappedPieceCandidates = FilterEnhancementCandidates(mappedPieceCandidates, currentPowerUid, resolvedSetUids);
                if (mappedPieceCandidates.Count == 1)
                {
                    currentTarget = mappedPieceCandidates[0].CurrentTarget;
                    return true;
                }
            }

            var pieceMatches = DatabaseAPI.Database.Enhancements
                .Where(enhancement =>
                    enhancement != null &&
                    !string.IsNullOrWhiteSpace(enhancement.UIDSet) &&
                    candidateSetUids.Contains(enhancement.UIDSet) &&
                    (NormalizeEnhancementPieceName(enhancement.LongName) == NormalizeDisplayKey(legacyPieceName) ||
                     NormalizeEnhancementPieceName(enhancement.Name) == NormalizeDisplayKey(legacyPieceName) ||
                     NormalizeDisplayKey(enhancement.ShortName) == NormalizeDisplayKey(legacyPieceName)))
                .Select(enhancement => enhancement!.UID)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(2)
                .ToArray();

            if (pieceMatches.Length == 1)
            {
                currentTarget = pieceMatches[0];
                return true;
            }

            return false;
        }

        private static List<LegacyMapEntry> FilterEnhancementCandidatesBySetUids(
            List<LegacyMapEntry> candidates,
            IReadOnlyCollection<string> candidateSetUids)
        {
            if (candidates.Count <= 1 || candidateSetUids.Count == 0)
            {
                return candidates;
            }

            var filtered = candidates
                .Where(candidate =>
                {
                    var enhancementId = DatabaseAPI.NidFromUidEnh(candidate.CurrentTarget);
                    if (enhancementId < 0)
                    {
                        return false;
                    }

                    var setUid = DatabaseAPI.Database.Enhancements[enhancementId].UIDSet;
                    return !string.IsNullOrWhiteSpace(setUid) &&
                           candidateSetUids.Contains(setUid, StringComparer.OrdinalIgnoreCase);
                })
                .ToList();

            return filtered.Count > 0 ? filtered : candidates;
        }

        private static string DescribeCandidates(IEnumerable<LegacyMapEntry> candidates)
        {
            return string.Join("; ",
                candidates.Select(candidate =>
                    $"[{candidate.Kind} line {candidate.SourceLine}] {candidate.LegacyFullName} -> {candidate.CurrentTarget}"));
        }

        private static string DescribeLegacyEnhancementReference(
            string? legacyFullName,
            string? legacyDisplayName,
            int? staticIndex)
        {
            if (!string.IsNullOrWhiteSpace(legacyFullName))
            {
                return legacyFullName;
            }

            if (!string.IsNullOrWhiteSpace(legacyDisplayName))
            {
                return legacyDisplayName;
            }

            return staticIndex.HasValue ? $"static index {staticIndex.Value}" : string.Empty;
        }

        private static List<LegacyMapEntry> CanonicalizePowerCandidates(IEnumerable<LegacyMapEntry> candidates)
        {
            return candidates
                .Select(candidate =>
                    TryCanonicalizeCurrentPower(candidate.CurrentTarget, out var currentPowerUid)
                        ? candidate with { CurrentTarget = currentPowerUid }
                        : null)
                .Where(candidate => candidate != null)
                .GroupBy(candidate => candidate!.CurrentTarget, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(candidate => candidate!.CurrentTarget, StringComparer.OrdinalIgnoreCase)
                .Cast<LegacyMapEntry>()
                .ToList();
        }

        private static List<LegacyMapEntry> CanonicalizeEnhancementCandidates(IEnumerable<LegacyMapEntry> candidates)
        {
            return candidates
                .Select(candidate =>
                    TryCanonicalizeCurrentEnhancement(candidate.CurrentTarget, out var currentEnhancementUid)
                        ? candidate with { CurrentTarget = currentEnhancementUid }
                        : null)
                .Where(candidate => candidate != null)
                .GroupBy(candidate => candidate!.CurrentTarget, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(candidate => candidate!.CurrentTarget, StringComparer.OrdinalIgnoreCase)
                .Cast<LegacyMapEntry>()
                .ToList();
        }

        private static string[] DistinctCanonicalEnhancementTargets(IEnumerable<LegacyMapEntry> candidates)
        {
            return candidates
                .Select(candidate => TryCanonicalizeCurrentEnhancement(candidate.CurrentTarget, out var currentEnhancementUid)
                    ? currentEnhancementUid
                    : string.Empty)
                .Where(target => !string.IsNullOrWhiteSpace(target))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string[] DistinctCanonicalSetTargets(IEnumerable<LegacyMapEntry> candidates)
        {
            return candidates
                .Select(candidate => TryCanonicalizeCurrentEnhancementSet(candidate.CurrentTarget, out var currentSetUid)
                    ? currentSetUid
                    : string.Empty)
                .Where(target => !string.IsNullOrWhiteSpace(target))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static bool SamePowerFamily(string currentTarget, string parentCurrentPowerUid)
        {
            var currentPrefix = ExtractPowerSetPrefix(currentTarget);
            var parentPrefix = ExtractPowerSetPrefix(parentCurrentPowerUid);
            return !string.IsNullOrWhiteSpace(currentPrefix) &&
                   string.Equals(currentPrefix, parentPrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractPowerSetPrefix(string? powerFullName)
        {
            if (string.IsNullOrWhiteSpace(powerFullName))
            {
                return string.Empty;
            }

            var lastDot = powerFullName.LastIndexOf('.');
            return lastDot > 0 ? powerFullName[..lastDot] : string.Empty;
        }

        private static bool PowerSetKeysMatch(string left, string right)
        {
            if (string.Equals(left, right, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return string.Equals(ExtractLeafName(left), ExtractLeafName(right), StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractLeafName(string? fullName)
        {
            if (string.IsNullOrWhiteSpace(fullName))
            {
                return string.Empty;
            }

            var trimmed = fullName.Trim();
            var lastDot = trimmed.LastIndexOf('.');
            return lastDot >= 0 && lastDot < trimmed.Length - 1
                ? trimmed[(lastDot + 1)..]
                : trimmed;
        }

        private static bool TrySplitEnhancementDisplayName(string displayName, out string setName, out string pieceName)
        {
            setName = string.Empty;
            pieceName = string.Empty;
            var separatorIndex = displayName.IndexOf(':');
            if (separatorIndex < 0)
            {
                return false;
            }

            setName = displayName[..separatorIndex].Trim();
            pieceName = displayName[(separatorIndex + 1)..].Trim();
            return !string.IsNullOrWhiteSpace(setName) && !string.IsNullOrWhiteSpace(pieceName);
        }

        private static string NormalizeDisplayKey(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            return Regex.Replace(value.Trim().ToUpperInvariant(), @"[^A-Z0-9]+", string.Empty);
        }

        private static string NormalizeEnhancementPieceName(string? value)
        {
            if (!TrySplitEnhancementDisplayName(value ?? string.Empty, out _, out var pieceName))
            {
                return NormalizeDisplayKey(value);
            }

            return NormalizeDisplayKey(pieceName);
        }

        private static string NormalizeEnhancementSetKey(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            var normalized = value.Trim();
            normalized = Regex.Replace(normalized, @"^(SUPERIOR_ATTUNED_|ATTUNED_|CRAFTED_|SUPERIOR_)", string.Empty, RegexOptions.IgnoreCase);
            return NormalizeDisplayKey(normalized);
        }
    }
}
