using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Mids_Reborn.Core.DatabaseSessions;
using MidsReborn.Data;

namespace Mids_Reborn.Core.Compatibility
{
    internal sealed class LegacyHomecomingMap
    {
        private static readonly object CacheLock = new();
        private static DatabaseSession? _cachedSession;
        private static LegacyHomecomingMap? _cachedMap;

        private readonly Dictionary<int, IReadOnlyList<LegacyMapEntry>> _powerEntriesByStaticIndex;
        private readonly Dictionary<int, IReadOnlyList<LegacyMapEntry>> _enhancementEntriesByStaticIndex;
        private readonly Dictionary<string, IReadOnlyList<LegacyMapEntry>> _powerEntriesByFullName;
        private readonly Dictionary<string, IReadOnlyList<LegacyMapEntry>> _powerEntriesByName;
        private readonly Dictionary<string, IReadOnlyList<LegacyMapEntry>> _enhancementEntriesByFullName;
        private readonly Dictionary<string, IReadOnlyList<LegacyMapEntry>> _enhancementEntriesByName;
        private readonly Dictionary<string, IReadOnlyList<LegacyMapEntry>> _enhancementSetEntriesByFullName;
        private readonly Dictionary<string, IReadOnlyList<LegacyMapEntry>> _enhancementSetEntriesByName;
        private readonly Dictionary<int, LegacyEnhancementEncoding> _enhancementEncodingByStaticIndex;
        private readonly IReadOnlyList<HistoricalDatabaseEpoch> _historicalEpochs;
        private readonly IReadOnlyList<ScopedBuildTranslation> _scopedPowerTranslations;
        private readonly LegacyLineage _lineage;

        private LegacyHomecomingMap(DatabaseSession session, bool strictValidation)
        {
            SourcePath = session.PackagePath;
            _lineage = session.Provider switch
            {
                ProviderId.Homecoming => LegacyLineage.Homecoming,
                ProviderId.Rebirth => LegacyLineage.Rebirth,
                ProviderId.Thunderspy => LegacyLineage.Thunderspy,
                _ => LegacyLineage.Unknown
            };
            var entries = LoadEntries(session.RuntimeLegacyCompatibility.Entries, session.PackagePath, strictValidation);
            Entries = entries;
            _historicalEpochs = session.RuntimeLegacyCompatibility.GetHistoricalEpochs();
            _scopedPowerTranslations = session.RuntimeLegacyCompatibility.ScopedTranslations.Rules
                .Where(rule => rule.Kind == LegacyRecordKind.Power &&
                               rule.ReferenceType.Equals("Uid", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            _powerEntriesByStaticIndex = BuildStaticIndexLookup(entries, LegacyMapKind.Power);
            _enhancementEntriesByStaticIndex = BuildStaticIndexLookup(entries, LegacyMapKind.Enhancement);
            _powerEntriesByFullName = BuildValueLookup(entries, LegacyMapKind.Power, entry => entry.LegacyFullName);
            _powerEntriesByName = BuildValueLookup(entries, LegacyMapKind.Power, entry => entry.LegacyName);
            _enhancementEntriesByFullName = BuildValueLookup(entries, LegacyMapKind.Enhancement, entry => entry.LegacyFullName);
            _enhancementEntriesByName = BuildValueLookup(entries, LegacyMapKind.Enhancement, entry => entry.LegacyName);
            _enhancementSetEntriesByFullName = BuildValueLookup(entries, LegacyMapKind.EnhancementSet, entry => entry.LegacyFullName);
            _enhancementSetEntriesByName = BuildValueLookup(entries, LegacyMapKind.EnhancementSet, entry => entry.LegacyName);
            _enhancementEncodingByStaticIndex = BuildEnhancementEncodingLookup(_enhancementEntriesByStaticIndex);
        }

        public static LegacyHomecomingMap Instance
        {
            get
            {
                var session = DatabaseSessionManager.Instance.Current;
                lock (CacheLock)
                {
                    if (!ReferenceEquals(_cachedSession, session))
                    {
                        _cachedMap = new LegacyHomecomingMap(session, strictValidation: false);
                        _cachedSession = session;
                    }
                    return _cachedMap!;
                }
            }
        }

        public LegacyLineage Lineage => _lineage;
        public string SourcePath { get; }
        public IReadOnlyList<LegacyMapEntry> Entries { get; }

        public IReadOnlyList<LegacyMapEntry> GetPowerEntries(int staticIndex)
        {
            return _powerEntriesByStaticIndex.TryGetValue(staticIndex, out var entries)
                ? entries
                : Array.Empty<LegacyMapEntry>();
        }

        public IReadOnlyList<LegacyMapEntry> GetEnhancementEntries(int staticIndex)
        {
            return _enhancementEntriesByStaticIndex.TryGetValue(staticIndex, out var entries)
                ? entries
                : Array.Empty<LegacyMapEntry>();
        }

        public HistoricalIndexResolution ResolveHistoricalPower(int staticIndex, string? legacyTag) =>
            HistoricalEpochSelector.Resolve(_historicalEpochs, LegacyRecordKind.Power, staticIndex, legacyTag);

        public HistoricalIndexResolution ResolveHistoricalEnhancement(int staticIndex, string? legacyTag) =>
            HistoricalEpochSelector.Resolve(_historicalEpochs, LegacyRecordKind.Enhancement, staticIndex, legacyTag);

        public IReadOnlyList<string> HistoricalBuildVersionTags => _historicalEpochs
            .SelectMany(epoch => epoch.BuildVersions.Count > 0 ? epoch.BuildVersions : [epoch.SortVersion])
            .Where(version => !string.IsNullOrWhiteSpace(version))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(version => version, HistoricalVersionStringComparer.Instance)
            .ToArray();

        // Scoped rules belong to a proven old database, not to the current UID.
        // This matters when Homecoming reuses a UID for a different power.
        public bool TryFindScopedPowerTranslation(
            string? legacyUid,
            string? legacyTag,
            HistoricalIndexResolution? historical,
            out ScopedBuildTranslation? translation)
        {
            translation = null;
            if (Lineage != LegacyLineage.Homecoming || string.IsNullOrWhiteSpace(legacyUid) ||
                string.IsNullOrWhiteSpace(legacyTag))
                return false;

            var candidates = _scopedPowerTranslations
                .Where(rule => rule.LegacyUid.Equals(legacyUid, StringComparison.OrdinalIgnoreCase))
                .Where(rule => RuleMatchesHistoricalSource(rule, legacyTag, historical))
                .ToArray();
            if (candidates.Length == 0)
                return false;
            if (candidates.Length != 1)
                throw new InvalidDataException($"More than one reviewed historical power translation applies to '{legacyUid}' for '{legacyTag}'.");
            translation = candidates[0];
            return true;
        }

        private bool RuleMatchesHistoricalSource(
            ScopedBuildTranslation rule,
            string legacyTag,
            HistoricalIndexResolution? historical)
        {
            var sources = new[] { new ScopedBuildTranslationSource
                {
                    SourceId = rule.SourceId,
                    SourceHash = rule.SourceHash,
                    DatabaseVersion = rule.DatabaseVersion
                } }
                .Concat(rule.CoveredSources);
            foreach (var source in sources)
            {
                var sourceIdParts = source.SourceId.Split(':');
                var versionMatches = HistoricalVersion.Normalize(legacyTag)
                    .Equals(HistoricalVersion.Normalize(source.DatabaseVersion), StringComparison.OrdinalIgnoreCase) ||
                    sourceIdParts.Length == 4 && HistoricalVersion.Normalize(legacyTag)
                        .Equals(HistoricalVersion.Normalize(sourceIdParts[1]), StringComparison.OrdinalIgnoreCase);
                if (!versionMatches)
                    continue;
                // A named MBD reference carries its database version rather than
                // a static index. Builder has already validated this rule's exact
                // source hash; older saved-build sources need not also be an epoch.
                if (historical is null)
                    return true;
                foreach (var epoch in _historicalEpochs)
                {
                    if (historical is not null && !historical.MatchingEpochIds.Contains(epoch.EpochId, StringComparer.OrdinalIgnoreCase))
                        continue;
                    foreach (var evidence in epoch.Evidence)
                    {
                        var evidenceHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                            $"{evidence.I12Sha256.ToLowerInvariant()}\n{evidence.EnhDbSha256.ToLowerInvariant()}"))).ToLowerInvariant();
                        if (evidenceHash.Equals(source.SourceHash, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
            return false;
        }

        public IReadOnlyList<LegacyMapEntry> FindPowerEntries(string? legacyFullName, string? legacyName)
        {
            return CombineMatches(
                FindMatches(_powerEntriesByFullName, legacyFullName),
                FindMatches(_powerEntriesByName, legacyName));
        }

        public IReadOnlyList<LegacyMapEntry> FindEnhancementEntries(string? legacyFullName, string? legacyName)
        {
            return CombineMatches(
                FindMatches(_enhancementEntriesByFullName, legacyFullName),
                FindMatches(_enhancementEntriesByName, legacyName));
        }

        public IReadOnlyList<LegacyMapEntry> FindEnhancementSetEntries(string? legacyFullName, string? legacyName)
        {
            return CombineMatches(
                FindMatches(_enhancementSetEntriesByFullName, legacyFullName),
                FindMatches(_enhancementSetEntriesByName, legacyName));
        }

        public bool TryGetEnhancementEncoding(
            int staticIndex,
            string? legacyTag,
            out LegacyEnhancementEncoding encoding,
            out string error)
        {
            error = string.Empty;
            var historical = ResolveHistoricalEnhancement(staticIndex, legacyTag);
            if (historical.Status == HistoricalIndexResolutionStatus.Ambiguous)
            {
                // Binary slot decoding needs the storage kind before the power
                // context is known. Continue only when every historical meaning
                // of this index uses the same binary shape.
                var historicalEncodings = new HashSet<LegacyEnhancementEncoding>();
                foreach (var identity in historical.Candidates)
                {
                    var mappedEntries = FindEnhancementEntries(identity.LegacyUid, identity.LegacyUid);
                    var reviewed = mappedEntries.Where(entry =>
                        entry.ResolutionMethod == LegacyResolutionMethod.ProviderBuildTranslation &&
                        !entry.StaticIndex.HasValue).ToArray();
                    var relevant = reviewed.Length > 0 ? reviewed : mappedEntries;
                    if (relevant.Count > 0 && TryBuildEnhancementEncoding(relevant, out var candidateEncoding))
                    {
                        historicalEncodings.Add(candidateEncoding);
                        continue;
                    }
                    if (LegacyMapResolver.TryCanonicalizeCurrentEnhancement(identity.LegacyUid, out var currentUid) &&
                        LegacyMapResolver.TryGetCurrentEnhancementIndex(currentUid, out var currentIndex))
                    {
                        historicalEncodings.Add(ToEncoding(DatabaseAPI.Database.Enhancements[currentIndex].TypeID));
                        continue;
                    }
                    encoding = LegacyEnhancementEncoding.None;
                    error = $"The storage kind of historical enhancement '{identity.LegacyUid}' is unknown. {historical.Explanation}";
                    return false;
                }
                if (historicalEncodings.Count == 1 && !historicalEncodings.Contains(LegacyEnhancementEncoding.None))
                {
                    encoding = historicalEncodings.Single();
                    return true;
                }
                encoding = LegacyEnhancementEncoding.None;
                error = $"Historical enhancement static index {staticIndex} uses different binary storage kinds across versions. {historical.Explanation}";
                return false;
            }
            if (historical.Status == HistoricalIndexResolutionStatus.Resolved)
            {
                var reviewedUidEntries = FindEnhancementEntries(
                        historical.Identity!.LegacyUid,
                        historical.Identity.LegacyUid)
                    .Where(entry => entry.ResolutionMethod == LegacyResolutionMethod.ProviderBuildTranslation &&
                                    !entry.StaticIndex.HasValue)
                    .ToArray();
                if (reviewedUidEntries.Length > 0)
                {
                    if (TryBuildEnhancementEncoding(reviewedUidEntries, out encoding))
                        return true;
                    error = $"The reviewed UID translation for historical enhancement '{historical.Identity.LegacyUid}' does not identify one current storage type.";
                    return false;
                }

                if (LegacyMapResolver.TryCanonicalizeCurrentEnhancement(historical.Identity.LegacyUid, out var historicalUid) &&
                    LegacyMapResolver.TryGetCurrentEnhancementIndex(historicalUid, out var historicalIndex))
                {
                    encoding = ToEncoding(DatabaseAPI.Database.Enhancements[historicalIndex].TypeID);
                    if (encoding != LegacyEnhancementEncoding.None)
                        return true;
                }
            }
            else
            {
                var reviewedEntries = GetEnhancementEntries(staticIndex)
                    .Where(entry => entry.ResolutionMethod == LegacyResolutionMethod.ProviderBuildTranslation)
                    .ToArray();
                if (reviewedEntries.Length > 0)
                {
                    if (TryBuildEnhancementEncoding(reviewedEntries, out encoding))
                        return true;
                    error = $"The reviewed translation for enhancement static index {staticIndex} does not identify one current storage type.";
                    return false;
                }
            }

            if (_enhancementEncodingByStaticIndex.TryGetValue(staticIndex, out encoding))
            {
                return true;
            }

            if (!_enhancementEntriesByStaticIndex.TryGetValue(staticIndex, out var entries) || entries.Count == 0)
            {
                encoding = LegacyEnhancementEncoding.None;
                error = historical.Status == HistoricalIndexResolutionStatus.Resolved
                    ? $"Historical enhancement '{historical.Identity!.LegacyUid}' is not present in the current provider database."
                    : historical.Explanation;
                return false;
            }

            if (!TryBuildEnhancementEncoding(entries, out encoding))
            {
                error = $"Legacy enhancement static index {staticIndex} does not identify one current storage type.";
                return false;
            }

            _enhancementEncodingByStaticIndex[staticIndex] = encoding;
            return true;
        }

        private static IReadOnlyList<LegacyMapEntry> LoadEntries(
            IEnumerable<LegacyCompatibilityEntry> sourceEntries,
            string path,
            bool strictValidation)
        {
            var entries = new List<LegacyMapEntry>();
            var dedupe = new Dictionary<string, LegacyMapEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in sourceEntries
                         .OrderBy(entry => entry.Kind)
                         .ThenBy(entry => entry.StaticIndex ?? int.MaxValue)
                         .ThenBy(entry => entry.LegacyFullName, StringComparer.OrdinalIgnoreCase))
            {
                if (!Enum.TryParse(source.Kind.ToString(), ignoreCase: true, out LegacyMapKind kind))
                {
                    throw new InvalidDataException(
                        $"Legacy mapping line {source.SourceLine} in '{path}' contains an unknown kind '{source.Kind}'.");
                }

                var staticIndex = source.StaticIndex;
                if (kind == LegacyMapKind.EnhancementSet)
                {
                    if (staticIndex.HasValue)
                    {
                        throw new InvalidDataException(
                            $"Legacy mapping '{source.LegacyFullName}' in '{path}' must leave StaticIndex blank for enhancement sets.");
                    }
                }
                else if (!staticIndex.HasValue && source.ResolutionMethod != LegacyResolutionMethod.ProviderBuildTranslation)
                {
                    throw new InvalidDataException(
                        $"Legacy mapping '{source.LegacyFullName}' in '{path}' must include a valid static index.");
                }

                var currentTarget = source.Status == LegacyResolutionStatus.Resolved && DataKey.TryParse(source.TargetDataKey, out var targetKey)
                    ? targetKey.Identity
                    : source.Status == LegacyResolutionStatus.NotApplicable
                      && !string.IsNullOrWhiteSpace(source.OriginalTarget)
                        // Schema-5 development packages briefly misclassified exact
                        // hidden power translations as NotApplicable. Retrying the
                        // snapshot's exact target is safe: kind-specific canonical
                        // validation below still rejects an absent current record.
                        ? source.OriginalTarget
                        : string.Empty;
                var rawEntry = new LegacyMapEntry(
                    kind,
                    staticIndex,
                    source.LegacyName,
                    source.LegacyFullName,
                    currentTarget,
                    source.SourceLine,
                    source.ResolutionMethod);

                var entry = CanonicalizeAndValidateCurrentTarget(rawEntry, path, strictValidation);

                var dedupeKey = string.Join("|",
                    entry.Kind,
                    entry.StaticIndex?.ToString() ?? string.Empty,
                    entry.LegacyName,
                    entry.LegacyFullName);
                if (dedupe.TryGetValue(dedupeKey, out var existingEntry))
                {
                    if (!string.Equals(existingEntry.CurrentTarget, entry.CurrentTarget, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException(
                            $"Legacy mapping line {source.SourceLine} in '{path}' conflicts with line {existingEntry.SourceLine} for the same legacy key.");
                    }

                    continue;
                }

                dedupe[dedupeKey] = entry;
                entries.Add(entry);
            }

            return entries;
        }

        private static LegacyMapEntry CanonicalizeAndValidateCurrentTarget(LegacyMapEntry entry, string path, bool strictValidation)
        {
            switch (entry.Kind)
            {
                case LegacyMapKind.Power:
                    if (!LegacyMapResolver.TryCanonicalizeCurrentPower(entry.CurrentTarget, out var currentPowerUid))
                    {
                        if (!strictValidation)
                        {
                            return entry;
                        }

                        throw new InvalidDataException(
                            $"Legacy load map line {entry.SourceLine} in '{path}' targets unknown current power '{entry.CurrentTarget}'.");
                    }

                    return entry with { CurrentTarget = currentPowerUid };
                case LegacyMapKind.Enhancement:
                    if (!LegacyMapResolver.TryCanonicalizeCurrentEnhancement(entry.CurrentTarget, out var currentEnhancementUid))
                    {
                        if (!strictValidation)
                        {
                            return entry;
                        }

                        throw new InvalidDataException(
                            $"Legacy load map line {entry.SourceLine} in '{path}' targets unknown current enhancement '{entry.CurrentTarget}'.");
                    }

                    return entry with { CurrentTarget = currentEnhancementUid };
                case LegacyMapKind.EnhancementSet:
                    if (!LegacyMapResolver.TryCanonicalizeCurrentEnhancementSet(entry.CurrentTarget, out var currentSetUid))
                    {
                        if (!strictValidation)
                        {
                            return entry;
                        }

                        throw new InvalidDataException(
                            $"Legacy load map line {entry.SourceLine} in '{path}' targets unknown current enhancement set '{entry.CurrentTarget}'.");
                    }

                    return entry with { CurrentTarget = currentSetUid };
                default:
                    return entry;
            }
        }

        private static Dictionary<int, IReadOnlyList<LegacyMapEntry>> BuildStaticIndexLookup(
            IEnumerable<LegacyMapEntry> entries,
            LegacyMapKind kind)
        {
            return entries
                .Where(entry => entry.Kind == kind && entry.StaticIndex.HasValue)
                .GroupBy(entry => entry.StaticIndex!.Value)
                .ToDictionary(
                    group => group.Key,
                    group => (IReadOnlyList<LegacyMapEntry>)group
                        .OrderBy(entry => entry.LegacyFullName, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(entry => entry.LegacyName, StringComparer.OrdinalIgnoreCase)
                        .ToArray());
        }

        private static Dictionary<string, IReadOnlyList<LegacyMapEntry>> BuildValueLookup(
            IEnumerable<LegacyMapEntry> entries,
            LegacyMapKind kind,
            Func<LegacyMapEntry, string> selector)
        {
            return entries
                .Where(entry => entry.Kind == kind && !string.IsNullOrWhiteSpace(selector(entry)))
                .GroupBy(selector, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => (IReadOnlyList<LegacyMapEntry>)group
                        .OrderBy(entry => entry.CurrentTarget, StringComparer.OrdinalIgnoreCase)
                        .ThenBy(entry => entry.SourceLine)
                        .ToArray(),
                    StringComparer.OrdinalIgnoreCase);
        }

        private static Dictionary<int, LegacyEnhancementEncoding> BuildEnhancementEncodingLookup(
            IReadOnlyDictionary<int, IReadOnlyList<LegacyMapEntry>> entriesByStaticIndex)
        {
            var lookup = new Dictionary<int, LegacyEnhancementEncoding>();
            foreach (var pair in entriesByStaticIndex)
            {
                if (!TryBuildEnhancementEncoding(pair.Value, out var encoding))
                {
                    continue;
                }

                lookup[pair.Key] = encoding;
            }

            return lookup;
        }

        private static bool TryBuildEnhancementEncoding(
            IReadOnlyList<LegacyMapEntry> entries,
            out LegacyEnhancementEncoding encoding)
        {
            var encodings = entries
                .Select(entry => LegacyMapResolver.TryCanonicalizeCurrentEnhancement(entry.CurrentTarget, out var canonicalEnhancementUid)
                    && LegacyMapResolver.TryGetCurrentEnhancementIndex(canonicalEnhancementUid, out var enhancementIndex)
                    ? enhancementIndex
                    : -1)
                .Where(index => index >= 0)
                .Select(index => DatabaseAPI.Database.Enhancements[index].TypeID)
                .Select(ToEncoding)
                .Distinct()
                .ToArray();

            if (encodings.Length == 0)
            {
                encoding = LegacyEnhancementEncoding.None;
                return false;
            }

            if (encodings.Length != 1)
            {
                throw new InvalidDataException(
                    $"Legacy enhancement static index {entries[0].StaticIndex} maps to multiple enhancement encodings. The flat map must not mix enhancement storage kinds for a single static index.");
            }

            encoding = encodings[0];
            return true;
        }

        private static LegacyEnhancementEncoding ToEncoding(Enums.eType typeId)
        {
            return typeId switch
            {
                Enums.eType.Normal => LegacyEnhancementEncoding.NormalLike,
                Enums.eType.SpecialO => LegacyEnhancementEncoding.NormalLike,
                Enums.eType.InventO => LegacyEnhancementEncoding.InventLike,
                Enums.eType.SetO => LegacyEnhancementEncoding.InventLike,
                _ => LegacyEnhancementEncoding.None
            };
        }

        private static IReadOnlyList<LegacyMapEntry> FindMatches(
            IReadOnlyDictionary<string, IReadOnlyList<LegacyMapEntry>> lookup,
            string? key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return Array.Empty<LegacyMapEntry>();
            }

            return lookup.TryGetValue(key.Trim(), out var entries)
                ? entries
                : Array.Empty<LegacyMapEntry>();
        }

        private static IReadOnlyList<LegacyMapEntry> CombineMatches(
            IReadOnlyList<LegacyMapEntry> first,
            IReadOnlyList<LegacyMapEntry> second)
        {
            return first
                .Concat(second)
                .GroupBy(entry => $"{entry.Kind}|{entry.StaticIndex}|{entry.LegacyName}|{entry.LegacyFullName}|{entry.CurrentTarget}",
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(entry => entry.CurrentTarget, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.SourceLine)
                .ToArray();
        }
    }
}
