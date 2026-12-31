using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.BuildFile;
using Mids_Reborn.Core.BuildFile.DataModels;
using Mids_Reborn.Core.Omni;
using Newtonsoft.Json;

namespace Mids_Reborn.Core.Compatibility
{
    internal enum LegacyCompatibilityLoadStatus
    {
        NotApplicable = 0,
        Success = 1,
        Failure = 2
    }

    internal static class CompatibilityBuildLoader
    {
        private const string HomecomingFlyPower = "Pool.Flight.Fly";
        private const string LegacySelectableAfterburnerPower = "Pool.Flight.Afterburner";
        private const string GrantedAfterburnerPower = "Pool.Flight.Fly_Boost";
        private const string GrantedAfterburnerPowerKey = "power:Pool.Flight.Fly_Boost";

        public static bool TryPrepareBuildDataForLoad(
            CharacterBuildData sourceBuild,
            string? sourceName,
            out CharacterBuildData normalizedBuild,
            out CompatibilityLoadSummary? summary,
            out CompatibilityFailureReport? failure)
        {
            return TryPrepareBuildDataForLoad(
                sourceBuild,
                compatibilityMap: null,
                sourceName,
                out normalizedBuild,
                out summary,
                out failure);
        }

        internal static bool TryPrepareBuildDataForLoad(
            CharacterBuildData sourceBuild,
            LegacyHomecomingMap? compatibilityMap,
            string? sourceName,
            out CharacterBuildData normalizedBuild,
            out CompatibilityLoadSummary? summary,
            out CompatibilityFailureReport? failure)
        {
            normalizedBuild = sourceBuild;
            summary = null;
            failure = null;

            if (sourceBuild?.BuildFormatVersion is int formatVersion &&
                formatVersion > CharacterBuildData.CurrentBuildFormatVersion)
            {
                failure = new CompatibilityFailureReport
                {
                    Title = "Unsupported Build Format",
                    SourceName = sourceName ?? string.Empty,
                    Summary = $"This build uses format version {formatVersion}; this Mids release supports through version {CharacterBuildData.CurrentBuildFormatVersion}."
                };
                return false;
            }

            if (sourceBuild?.BuiltWith == null ||
                !string.Equals(sourceBuild.BuiltWith.Database, DatabaseAPI.DatabaseName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var sourceFingerprint = BuildConversionNoticeReceipt.ComputeSourceFingerprint(
                JsonConvert.SerializeObject(sourceBuild));

            if (compatibilityMap == null &&
                !LegacyCompatibilityRegistry.TryGetCurrent(out compatibilityMap, out var mapError))
            {
                failure = new CompatibilityFailureReport
                {
                    Title = "Build Conversion Failed",
                    SourceName = sourceName ?? string.Empty,
                    Lineage = DatabaseAPI.DatabaseName.Equals("Rebirth", StringComparison.OrdinalIgnoreCase)
                        ? LegacyLineage.Rebirth
                        : DatabaseAPI.DatabaseName.Equals("Thunderspy", StringComparison.OrdinalIgnoreCase)
                            ? LegacyLineage.Thunderspy
                            : LegacyLineage.Homecoming,
                    Summary = mapError
                };
                return false;
            }

            if (compatibilityMap == null)
            {
                return true;
            }

            var normalized = TryNormalizeNamedBuild(
                sourceBuild,
                compatibilityMap,
                sourceName,
                sourceBuild.BuiltWith.DatabaseVersion.ToString(),
                out normalizedBuild,
                out summary,
                out failure);
            if (normalized && normalizedBuild != null && summary != null)
            {
                if (DatabaseAPI.DatabaseName.Equals("Homecoming", StringComparison.OrdinalIgnoreCase))
                {
                    ApplyLegacyFitnessMigrationFromNamedSource(sourceBuild, normalizedBuild, summary);
                    ApplyHomecomingAfterburnerMigration(sourceBuild, normalizedBuild, summary);
                }

                summary.SourceFingerprint = sourceFingerprint;
            }

            return normalized;
        }

        public static LegacyCompatibilityLoadStatus TryLoadLegacyMxd(
            string text,
            string? sourceName,
            IBuildNotifier notifier)
        {
            if (!LegacyMxdParser.TryParseLegacyTag(text, out var legacyTag))
            {
                return LegacyMxdParser.IsHeaderlessLegacyPayload(text)
                    ? TryLoadHeaderlessLegacyMxd(text, sourceName, notifier)
                    : LegacyCompatibilityLoadStatus.NotApplicable;
            }

            var sourceFingerprint = BuildConversionNoticeReceipt.ComputeSourceFingerprint(text);

            var hasLegacyInternalPayload =
                text.Contains(AppDataPaths.Headers.Save.LegacyCompressed, StringComparison.OrdinalIgnoreCase) ||
                text.Contains(AppDataPaths.Headers.Save.LegacyUncompressed, StringComparison.OrdinalIgnoreCase);

            if (!LegacyCompatibilityRegistry.TryGetCurrent(out var compatibilityMap, out var mapError))
            {
                notifier.ShowCompatibilityFailure(new CompatibilityFailureReport
                {
                    Title = "Legacy Build Conversion Failed",
                    SourceName = sourceName ?? string.Empty,
                    Lineage = LegacyLineage.Homecoming,
                    LegacyTag = legacyTag,
                    Summary = mapError
                });
                return LegacyCompatibilityLoadStatus.Failure;
            }

            if (compatibilityMap == null)
            {
                return LegacyCompatibilityLoadStatus.NotApplicable;
            }

            if (!LegacyMxdParser.TryParse(text, compatibilityMap, out var parsedBuild, out var parseError) || parsedBuild == null)
            {
                if (hasLegacyInternalPayload)
                {
                    var fallbackStatus = TryLoadLegacyPlainTextBuild(
                        text,
                        sourceName,
                        legacyTag,
                        sourceFingerprint,
                        notifier);
                    if (fallbackStatus != LegacyCompatibilityLoadStatus.NotApplicable)
                    {
                        return fallbackStatus;
                    }
                }

                notifier.ShowCompatibilityFailure(
                    BuildParseFailureReport(
                        sourceName,
                        legacyTag,
                        parseError,
                        compatibilityMap));
                return LegacyCompatibilityLoadStatus.Failure;
            }

            if (!TryBuildCurrentCharacterDataFromLegacy(
                    parsedBuild,
                    compatibilityMap,
                    sourceName,
                    out var normalizedBuild,
                    out var summary,
                    out var failure))
            {
                notifier.ShowCompatibilityFailure(failure ?? new CompatibilityFailureReport
                {
                    Title = "Legacy Build Conversion Failed",
                    SourceName = sourceName ?? string.Empty,
                    Lineage = LegacyLineage.Homecoming,
                    LegacyTag = legacyTag,
                    Summary = "The legacy build could not be converted."
                });
                return LegacyCompatibilityLoadStatus.Failure;
            }

            return CompleteLegacyMxdLoad(text, normalizedBuild, summary, sourceFingerprint, notifier);
        }

        private static LegacyCompatibilityLoadStatus TryLoadHeaderlessLegacyMxd(
            string text,
            string? sourceName,
            IBuildNotifier notifier)
        {
            if (!LegacyCompatibilityRegistry.TryGetCurrent(out var map, out var mapError) || map == null)
            {
                notifier.ShowCompatibilityFailure(new CompatibilityFailureReport
                {
                    Title = "Legacy Build Conversion Failed",
                    SourceName = sourceName ?? string.Empty,
                    Summary = string.IsNullOrWhiteSpace(mapError)
                        ? "No historical database layouts are available for this provider."
                        : mapError
                });
                return LegacyCompatibilityLoadStatus.Failure;
            }

            // Old bare codes have no release tag. Homecoming uses its reviewed
            // 3.8 database layout; other providers require layout consensus.
            // Historical indexes are never current database array positions.
            const string defaultHomecomingTag = "3.8.0.0";
            var assumedHomecoming = map.Lineage == LegacyLineage.Homecoming;
            var candidateVersions = assumedHomecoming
                ? map.HistoricalBuildVersionTags.Where(version =>
                    version.Equals(defaultHomecomingTag, StringComparison.OrdinalIgnoreCase)).ToArray()
                : map.HistoricalBuildVersionTags;
            var outcomes = new Dictionary<string, (CharacterBuildData Build, CompatibilityLoadSummary? Summary, List<string> Versions)>();
            var firstFailure = string.Empty;
            var failedVersions = 0;
            foreach (var version in candidateVersions)
            {
                if (!LegacyMxdParser.TryParseForHistoricalTag(text, map, version, out var parsed, out var parseError) || parsed == null)
                {
                    failedVersions++;
                    if (firstFailure.Length == 0) firstFailure = parseError;
                    continue;
                }
                if (!TryBuildCurrentCharacterDataFromLegacy(parsed, map, sourceName,
                        out var converted, out var summary, out var failure))
                {
                    failedVersions++;
                    if (firstFailure.Length == 0) firstFailure = failure?.BuildDisplayMessage() ?? "Conversion failed.";
                    continue;
                }

                var signature = JsonConvert.SerializeObject(converted) + "|" +
                                summary?.HasUserVisibleChanges + "|" +
                                summary?.RemovedAfterburnerEnhancementCount + "|" +
                                summary?.RefundedAfterburnerPurchasedSlotCount;
                if (outcomes.TryGetValue(signature, out var existing))
                    existing.Versions.Add(version);
                else
                    outcomes.Add(signature, (converted, summary, [version]));
                if (outcomes.Count > 1)
                    break; // Two distinct builds already prove the missing version is required.
            }

            if (outcomes.Count == 1 && failedVersions == 0)
            {
                var chosen = outcomes.Values.Single();
                if (assumedHomecoming && chosen.Summary != null)
                    chosen.Summary.AssumedHistoricalLayout = true;
                return CompleteLegacyMxdLoad(text, chosen.Build, chosen.Summary,
                    BuildConversionNoticeReceipt.ComputeSourceFingerprint(text), notifier);
            }

            var report = new CompatibilityFailureReport
            {
                Title = "Legacy Build Version Needed",
                SourceName = sourceName ?? string.Empty,
                Lineage = map.Lineage,
                LegacyTag = assumedHomecoming ? defaultHomecomingTag : string.Empty,
                Summary = assumedHomecoming && candidateVersions.Count == 0
                    ? "This code has no Mids version, and the current database has no reviewed Homecoming 3.8 index layout. No current power indexes were substituted."
                    : assumedHomecoming && outcomes.Count == 0
                        ? $"This code could not be resolved using the Homecoming 3.8 index layout. {firstFailure}"
                    : outcomes.Count == 0
                    ? $"This old MxD code has no Mids version, and no reviewed historical layout could resolve it. {firstFailure}"
                    : failedVersions > 0 && outcomes.Count == 1
                        ? $"This old MxD code has no Mids version. Some historical layouts produced a build, but {failedVersions} other layout(s) could not be checked, so its identity is unproven. {firstFailure}"
                    : "This old MxD code has no Mids version, and its static indexes produce different builds in reviewed historical layouts. Open the original versioned plan or supply its Mids version; no power was substituted."
            };
            foreach (var outcome in outcomes.Values.Take(10))
            {
                var versions = outcome.Versions;
                report.Items.Add(new CompatibilityFailureItem
                {
                    Category = "Historical layout",
                    Message = $"{versions.First()}" + (versions.Count > 1 ? $" through {versions.Last()}" : string.Empty) +
                              $": {outcome.Build.PowerEntries.Count(entry => !string.IsNullOrWhiteSpace(entry?.PowerName))} powers, " +
                              $"{outcome.Build.PowerEntries.Sum(entry => entry?.SlotEntries.Count ?? 0)} slots."
                });
            }
            notifier.ShowCompatibilityFailure(report);
            return LegacyCompatibilityLoadStatus.Failure;
        }

        private static LegacyCompatibilityLoadStatus CompleteLegacyMxdLoad(
            string sourceText,
            CharacterBuildData normalizedBuild,
            CompatibilityLoadSummary? summary,
            string sourceFingerprint,
            IBuildNotifier notifier)
        {
            ApplyDeclaredPowerSetLayoutFromText(sourceText, normalizedBuild);
            if (summary != null)
                summary.SourceFingerprint = sourceFingerprint;
            if (!normalizedBuild.LoadBuild())
                return LegacyCompatibilityLoadStatus.Failure;

            if (summary?.HasChanges == true)
            {
                if (MidsContext.Character != null)
                    MidsContext.Character.GridNormalizationPendingSave = true;
                if (summary.HasUserVisibleChanges)
                    notifier.ShowCompatibilitySummary(summary);
            }

            return LegacyCompatibilityLoadStatus.Success;
        }

        private static bool TryBuildCurrentCharacterDataFromLegacy(
            LegacyMxdBuild parsedBuild,
            LegacyHomecomingMap compatibilityMap,
            string? sourceName,
            out CharacterBuildData normalizedBuild,
            out CompatibilityLoadSummary? summary,
            out CompatibilityFailureReport? failure)
        {
            summary = new CompatibilityLoadSummary
            {
                SourceName = sourceName ?? string.Empty,
                Lineage = compatibilityMap.Lineage,
                LegacyTag = parsedBuild.LegacyTag
            };
            failure = new CompatibilityFailureReport
            {
                Title = "Legacy Build Conversion Failed",
                SourceName = sourceName ?? string.Empty,
                Lineage = compatibilityMap.Lineage,
                LegacyTag = parsedBuild.LegacyTag
            };

            normalizedBuild = new CharacterBuildData
            {
                BuiltWith = new MetaData(
                    MidsContext.AppName,
                    MidsContext.AppFileVersion,
                    DatabaseAPI.DatabaseName,
                    DatabaseAPI.Database.Version,
                    DatabaseAPI.GetDataProviderId().ToString()),
                Class = parsedBuild.ClassUid,
                Origin = parsedBuild.OriginUid,
                Alignment = parsedBuild.Alignment.ToString(),
                Name = parsedBuild.CharacterName,
                Comment = string.Empty,
                LastPower = parsedBuild.LastPower,
                CombatContext = null
            };

            var resolvedPowerSetMappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var powerEntries = new List<PowerData?>(parsedBuild.PowerEntries.Count);

            foreach (var entry in parsedBuild.PowerEntries)
            {
                if (!TryConvertLegacyPowerEntry(
                        parsedBuild,
                        entry,
                        compatibilityMap,
                        resolvedPowerSetMappings,
                        summary,
                        failure,
                        out var convertedPowerEntry))
                {
                    normalizedBuild = new CharacterBuildData();
                    return false;
                }

                powerEntries.Add(convertedPowerEntry);
            }

            normalizedBuild.PowerEntries = powerEntries;
            normalizedBuild.PowerSets = NormalizePowerSets(
                parsedBuild.PowerSets,
                compatibilityMap,
                resolvedPowerSetMappings,
                failure);
            if (normalizedBuild.PowerSets.Count != parsedBuild.PowerSets.Count)
            {
                normalizedBuild = new CharacterBuildData();
                failure.Summary = "One or more legacy powersets could not be mapped to the current Homecoming database.";
                return false;
            }

            normalizedBuild.Level = ComputeBuildLevel(powerEntries).ToString();
            ApplyLegacyFitnessMigrationFromParsedBuild(parsedBuild, normalizedBuild, summary);
            ApplyHomecomingAfterburnerMigration(normalizedBuild, normalizedBuild, summary);
            failure = failure.HasItems ? failure : null;
            return true;
        }

        private static bool TryNormalizeNamedBuild(
            CharacterBuildData sourceBuild,
            LegacyHomecomingMap compatibilityMap,
            string? sourceName,
            string legacyTag,
            out CharacterBuildData normalizedBuild,
            out CompatibilityLoadSummary? summary,
            out CompatibilityFailureReport? failure)
        {
            summary = new CompatibilityLoadSummary
            {
                SourceName = sourceName ?? string.Empty,
                Lineage = compatibilityMap.Lineage,
                LegacyTag = legacyTag
            };
            failure = new CompatibilityFailureReport
            {
                Title = "Build Conversion Failed",
                SourceName = sourceName ?? string.Empty,
                Lineage = compatibilityMap.Lineage,
                LegacyTag = legacyTag
            };

            var resolvedPowerSetMappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var normalizedPowerEntries = new List<PowerData?>(sourceBuild.PowerEntries.Count);
            foreach (var powerEntry in sourceBuild.PowerEntries)
            {
                if (!TryNormalizeNamedPowerEntry(
                        sourceBuild,
                        powerEntry,
                        compatibilityMap,
                        resolvedPowerSetMappings,
                        summary,
                        failure,
                        out var normalizedPowerEntry))
                {
                    normalizedBuild = sourceBuild;
                    return false;
                }

                normalizedPowerEntries.Add(normalizedPowerEntry);
            }

            var normalizedPowerSets = NormalizePowerSets(
                sourceBuild.PowerSets,
                compatibilityMap,
                resolvedPowerSetMappings,
                failure);
            if (normalizedPowerSets.Count != sourceBuild.PowerSets.Count)
            {
                normalizedBuild = sourceBuild;
                failure.Summary = "One or more build powersets could not be mapped to the current Homecoming database.";
                return false;
            }

            normalizedBuild = new CharacterBuildData
            {
                BuildFormatVersion = sourceBuild.BuildFormatVersion,
                BuiltWith = sourceBuild.BuiltWith,
                Level = sourceBuild.Level,
                Class = sourceBuild.Class,
                ClassKey = sourceBuild.ClassKey,
                Origin = sourceBuild.Origin,
                Alignment = sourceBuild.Alignment,
                Name = sourceBuild.Name,
                Comment = sourceBuild.Comment,
                PowerSets = normalizedPowerSets,
                PowerSetKeys = sourceBuild.PowerSetKeys?.ToList() ?? [],
                ProviderAliasesUsed = sourceBuild.ProviderAliasesUsed?.ToList() ?? [],
                LastPower = sourceBuild.LastPower,
                PowerEntries = normalizedPowerEntries,
                // Named normalization also runs for current MBD files. Carry the
                // separately persisted controls through it, including saved zero.
                PlannerControls = (sourceBuild.PlannerControls ?? []).Select(control => new PlannerControlStateData
                {
                    PowerKey = control.PowerKey,
                    PowerName = control.PowerName,
                    StatInclude = control.StatInclude,
                    VariableValue = control.VariableValue
                }).ToList(),
                CombatContext = sourceBuild.CombatContext == null
                    ? null
                    : CombatContextState.Clone(sourceBuild.CombatContext)
            };

            failure = failure.HasItems ? failure : null;
            return true;
        }

        private static bool TryConvertLegacyPowerEntry(
            LegacyMxdBuild parsedBuild,
            LegacyMxdPowerEntry entry,
            LegacyHomecomingMap compatibilityMap,
            IDictionary<string, string> resolvedPowerSetMappings,
            CompatibilityLoadSummary summary,
            CompatibilityFailureReport failure,
            out PowerData normalizedPowerEntry)
        {
            normalizedPowerEntry = CreateEmptyPowerData();
            if (!entry.SavedStaticIndex.HasValue && string.IsNullOrWhiteSpace(entry.SavedUid))
            {
                return true;
            }

            if (IsLegacySpeedPhaseReference(
                    compatibilityMap,
                    entry.SavedStaticIndex,
                    entry.SavedUid,
                    parsedBuild.LegacyTag))
            {
                summary.RemovedLegacySpeedPhaseCount++;
                return true;
            }

            // Older Thugs builds saved a Mids-only Bruiser Fury control as an
            // inherent entry. Current Homecoming has no matching player power;
            // its Bruiser pet still has its own Fury mechanic. Discard only the
            // empty, inactive form; saved choices still need a repair error.
            if (IsInactiveLegacyBruisersFury(entry, parsedBuild.LegacyTag, compatibilityMap))
            {
                return true;
            }

            if (ShouldIgnoreLegacyPowerReference(compatibilityMap, entry.SavedStaticIndex, entry.SavedUid))
            {
                return true;
            }

            if (!LegacyMapResolver.TryResolveLegacyPowerTarget(
                    compatibilityMap,
                    entry.SavedStaticIndex,
                    parsedBuild.LegacyTag,
                    entry.SavedUid,
                    parsedBuild.PowerSets,
                    resolvedPowerSetMappings.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    parsedBuild.ClassUid,
                    null,
                    out var currentPowerUid,
                    out var matchedEntry,
                    out var error))
            {
                failure.Items.Add(new CompatibilityFailureItem
                {
                    Category = "Power",
                    PowerIndex = entry.PowerIndex,
                    StaticIndex = entry.SavedStaticIndex,
                    LegacyFullName = entry.SavedUid,
                    Message = $"Power entry {entry.PowerIndex + 1} could not be mapped. {error}"
                });
                failure.Summary = "One or more legacy powers could not be mapped to the current Homecoming database.";
                return false;
            }

            normalizedPowerEntry = new PowerData
            {
                PowerName = currentPowerUid,
                Level = entry.Level + 1,
                StatInclude = entry.StatInclude,
                ProcInclude = entry.ProcInclude,
                VariableValue = entry.VariableValue,
                InherentSlotsUsed = entry.InherentSlotsUsed
            };

            if (!string.IsNullOrWhiteSpace(entry.SavedUid) &&
                !string.Equals(entry.SavedUid, currentPowerUid, StringComparison.OrdinalIgnoreCase))
            {
                summary.RemappedPowerCount++;
            }

            RegisterPowerSetMapping(resolvedPowerSetMappings, matchedEntry?.LegacyFullName ?? entry.SavedUid, currentPowerUid);

            foreach (var subPower in entry.SubPowers)
            {
                if (!subPower.SavedStaticIndex.HasValue && string.IsNullOrWhiteSpace(subPower.SavedUid))
                {
                    normalizedPowerEntry.SubPowerEntries.Add(new SubPowerData
                    {
                        PowerName = string.Empty,
                        StatInclude = subPower.StatInclude
                    });
                    continue;
                }

                if (IsLegacySpeedPhaseReference(
                        compatibilityMap,
                        subPower.SavedStaticIndex,
                        subPower.SavedUid,
                        parsedBuild.LegacyTag))
                {
                    summary.RemovedLegacySpeedPhaseCount++;
                    normalizedPowerEntry.SubPowerEntries.Add(new SubPowerData
                    {
                        PowerName = string.Empty,
                        StatInclude = subPower.StatInclude
                    });
                    continue;
                }

                if (ShouldIgnoreLegacyPowerReference(compatibilityMap, subPower.SavedStaticIndex, subPower.SavedUid))
                {
                    normalizedPowerEntry.SubPowerEntries.Add(new SubPowerData
                    {
                        PowerName = string.Empty,
                        StatInclude = subPower.StatInclude
                    });
                    continue;
                }

                if (!LegacyMapResolver.TryResolveLegacyPowerTarget(
                        compatibilityMap,
                        subPower.SavedStaticIndex,
                        parsedBuild.LegacyTag,
                        subPower.SavedUid,
                        parsedBuild.PowerSets,
                        resolvedPowerSetMappings.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                        parsedBuild.ClassUid,
                        currentPowerUid,
                        out var currentSubPowerUid,
                        out _,
                        out var subError))
                {
                    failure.Items.Add(new CompatibilityFailureItem
                    {
                        Category = "SubPower",
                        PowerIndex = entry.PowerIndex,
                        StaticIndex = subPower.SavedStaticIndex,
                        LegacyFullName = subPower.SavedUid,
                        Message = $"Sub-power {subPower.SubPowerIndex + 1} on power entry {entry.PowerIndex + 1} could not be mapped. {subError}"
                    });
                    failure.Summary = "One or more legacy sub-powers could not be mapped.";
                    return false;
                }

                normalizedPowerEntry.SubPowerEntries.Add(new SubPowerData
                {
                    PowerName = currentSubPowerUid,
                    StatInclude = subPower.StatInclude
                });
            }

            var resolvedSetUids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var slot in entry.Slots)
            {
                if (!TryConvertLegacySlot(
                        slot,
                        compatibilityMap,
                        currentPowerUid,
                        resolvedSetUids,
                        summary,
                        failure,
                        out var normalizedSlot))
                {
                    return false;
                }

                normalizedPowerEntry.SlotEntries.Add(normalizedSlot);
            }

            // An index-based MxD entry has no source PowerData left by the time the
            // provider migration runs. Preserve the historical chosen identity only
            // long enough for that migration to refund it. The compiled translation
            // still resolves the old index to the current Fly_Boost record.
            if (IsTranslatedLegacySelectableAfterburner(entry, matchedEntry, currentPowerUid))
            {
                normalizedPowerEntry.PowerName = LegacySelectableAfterburnerPower;
            }

            return true;
        }

        private static bool TryNormalizeNamedPowerEntry(
            CharacterBuildData sourceBuild,
            PowerData? sourcePowerEntry,
            LegacyHomecomingMap compatibilityMap,
            IDictionary<string, string> resolvedPowerSetMappings,
            CompatibilityLoadSummary summary,
            CompatibilityFailureReport failure,
            out PowerData normalizedPowerEntry)
        {
            normalizedPowerEntry = CreateEmptyPowerData();
            if (sourcePowerEntry == null || string.IsNullOrWhiteSpace(sourcePowerEntry.PowerName))
            {
                return true;
            }

            if (IsLegacySpeedPhaseReference(
                    compatibilityMap,
                    legacyStaticIndex: null,
                    sourcePowerEntry.PowerName,
                    legacyTag: null))
            {
                summary.RemovedLegacySpeedPhaseCount++;
                return true;
            }

            if (ShouldIgnoreLegacyPowerReference(compatibilityMap, legacyStaticIndex: null, sourcePowerEntry.PowerName))
            {
                return true;
            }

            LegacyMapEntry? matchedEntry = null;
            var error = string.Empty;
            if (!TryResolveCurrentStablePowerKey(sourcePowerEntry.PowerKey, out var currentPowerUid) &&
                !LegacyMapResolver.TryResolveNamedPowerTarget(
                    compatibilityMap,
                    sourceBuild.BuiltWith.Version.Major < 4 ? summary.LegacyTag : null,
                    sourcePowerEntry.PowerName,
                    sourceBuild.PowerSets,
                    resolvedPowerSetMappings.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                    sourceBuild.Class,
                    null,
                    out currentPowerUid,
                    out matchedEntry,
                    out error))
            {
                failure.Items.Add(new CompatibilityFailureItem
                {
                    Category = "Power",
                    LegacyFullName = sourcePowerEntry.PowerName,
                    Message = $"Power '{sourcePowerEntry.PowerName}' could not be mapped. {error}"
                });
                failure.Summary = "One or more build powers could not be mapped to the current Homecoming database.";
                return false;
            }

            normalizedPowerEntry = new PowerData
            {
                PowerKey = sourcePowerEntry.PowerKey,
                PowerName = currentPowerUid,
                Level = sourcePowerEntry.Level,
                StatInclude = sourcePowerEntry.StatInclude,
                ProcInclude = sourcePowerEntry.ProcInclude,
                VariableValue = sourcePowerEntry.VariableValue,
                PlannerInputs = new Dictionary<string, int>(sourcePowerEntry.PlannerInputs ?? new(), StringComparer.Ordinal),
                InherentSlotsUsed = sourcePowerEntry.InherentSlotsUsed
            };

            if (!string.Equals(sourcePowerEntry.PowerName, currentPowerUid, StringComparison.OrdinalIgnoreCase))
            {
                summary.RemappedPowerCount++;
            }

            RegisterPowerSetMapping(resolvedPowerSetMappings, matchedEntry?.LegacyFullName ?? sourcePowerEntry.PowerName, currentPowerUid);

            foreach (var subPower in sourcePowerEntry.SubPowerEntries)
            {
                if (string.IsNullOrWhiteSpace(subPower.PowerName))
                {
                    normalizedPowerEntry.SubPowerEntries.Add(new SubPowerData
                    {
                        PowerName = string.Empty,
                        StatInclude = subPower.StatInclude
                    });
                    continue;
                }

                if (IsLegacySpeedPhaseReference(
                        compatibilityMap,
                        legacyStaticIndex: null,
                        subPower.PowerName,
                        legacyTag: null))
                {
                    summary.RemovedLegacySpeedPhaseCount++;
                    normalizedPowerEntry.SubPowerEntries.Add(new SubPowerData
                    {
                        PowerName = string.Empty,
                        StatInclude = subPower.StatInclude
                    });
                    continue;
                }

                if (ShouldIgnoreLegacyPowerReference(compatibilityMap, legacyStaticIndex: null, subPower.PowerName))
                {
                    normalizedPowerEntry.SubPowerEntries.Add(new SubPowerData
                    {
                        PowerName = string.Empty,
                        StatInclude = subPower.StatInclude
                    });
                    continue;
                }

                if (!LegacyMapResolver.TryResolveNamedPowerTarget(
                        compatibilityMap,
                        sourceBuild.BuiltWith.Version.Major < 4 ? summary.LegacyTag : null,
                        subPower.PowerName,
                        sourceBuild.PowerSets,
                        resolvedPowerSetMappings.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                        sourceBuild.Class,
                        currentPowerUid,
                        out var currentSubPowerUid,
                        out _,
                        out var subError))
                {
                    failure.Items.Add(new CompatibilityFailureItem
                    {
                        Category = "SubPower",
                        LegacyFullName = subPower.PowerName,
                        Message = $"Sub-power '{subPower.PowerName}' could not be mapped. {subError}"
                    });
                    failure.Summary = "One or more build sub-powers could not be mapped to the current Homecoming database.";
                    return false;
                }

                normalizedPowerEntry.SubPowerEntries.Add(new SubPowerData
                {
                    PowerName = currentSubPowerUid,
                    StatInclude = subPower.StatInclude
                });
            }

            var resolvedSetUids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var slot in sourcePowerEntry.SlotEntries)
            {
                if (!TryNormalizeNamedSlot(
                        slot,
                        compatibilityMap,
                        currentPowerUid,
                        resolvedSetUids,
                        summary,
                        failure,
                        out var normalizedSlot))
                {
                    return false;
                }

                normalizedPowerEntry.SlotEntries.Add(normalizedSlot);
            }

            return true;
        }

        private static bool TryConvertLegacySlot(
            LegacyMxdSlotEntry sourceSlot,
            LegacyHomecomingMap compatibilityMap,
            string currentPowerUid,
            ISet<string> resolvedSetUids,
            CompatibilityLoadSummary summary,
            CompatibilityFailureReport failure,
            out SlotData normalizedSlot)
        {
            normalizedSlot = new SlotData
            {
                Level = sourceSlot.Level + 1,
                IsInherent = sourceSlot.IsGranted,
                SlotSource = sourceSlot.IsGranted
                    ? SlotSourceKind.Granted.ToString()
                    : sourceSlot.SlotIndex == 0
                        ? SlotSourceKind.AutoBase.ToString()
                        : SlotSourceKind.Bought.ToString()
            };

            if (!TryConvertLegacyEnhancement(
                    sourceSlot.Enhancement,
                    compatibilityMap,
                    currentPowerUid,
                    resolvedSetUids,
                    summary,
                    failure,
                    sourceSlot.SlotIndex,
                    out var enhancement))
            {
                return false;
            }

            if (!TryConvertLegacyEnhancement(
                    sourceSlot.FlippedEnhancement,
                    compatibilityMap,
                    currentPowerUid,
                    resolvedSetUids,
                    summary,
                    failure,
                    sourceSlot.SlotIndex,
                    out var flippedEnhancement))
            {
                return false;
            }

            normalizedSlot.Enhancement = enhancement;
            normalizedSlot.FlippedEnhancement = flippedEnhancement;
            return true;
        }

        private static bool TryNormalizeNamedSlot(
            SlotData sourceSlot,
            LegacyHomecomingMap compatibilityMap,
            string currentPowerUid,
            ISet<string> resolvedSetUids,
            CompatibilityLoadSummary summary,
            CompatibilityFailureReport failure,
            out SlotData normalizedSlot)
        {
            normalizedSlot = new SlotData
            {
                Level = sourceSlot.Level,
                IsInherent = sourceSlot.IsInherent,
                SlotSource = sourceSlot.SlotSource,
                GrantedRuleId = sourceSlot.GrantedRuleId
            };

            if (!TryNormalizeNamedEnhancement(
                    sourceSlot.Enhancement,
                    compatibilityMap,
                    currentPowerUid,
                    resolvedSetUids,
                    summary,
                    failure,
                    out var enhancement))
            {
                return false;
            }

            if (!TryNormalizeNamedEnhancement(
                    sourceSlot.FlippedEnhancement,
                    compatibilityMap,
                    currentPowerUid,
                    resolvedSetUids,
                    summary,
                    failure,
                    out var flippedEnhancement))
            {
                return false;
            }

            normalizedSlot.Enhancement = enhancement;
            normalizedSlot.FlippedEnhancement = flippedEnhancement;
            return true;
        }

        private static bool TryConvertLegacyEnhancement(
            LegacyMxdEnhancementRef? sourceEnhancement,
            LegacyHomecomingMap compatibilityMap,
            string currentPowerUid,
            ISet<string> resolvedSetUids,
            CompatibilityLoadSummary summary,
            CompatibilityFailureReport failure,
            int slotIndex,
            out EnhancementData? enhancementData)
        {
            enhancementData = null;
            if (sourceEnhancement == null)
            {
                return true;
            }

            if (!LegacyMapResolver.TryResolveLegacyEnhancementTarget(
                    compatibilityMap,
                    sourceEnhancement.SavedStaticIndex,
                    failure.LegacyTag,
                    sourceEnhancement.SavedUid,
                    null,
                    currentPowerUid,
                    resolvedSetUids.ToArray(),
                    out var currentEnhancementUid,
                    out var matchedEntry,
                    out var error))
            {
                failure.Items.Add(new CompatibilityFailureItem
                {
                    Category = "Enhancement",
                    SlotIndex = slotIndex,
                    StaticIndex = sourceEnhancement.SavedStaticIndex,
                    LegacyFullName = sourceEnhancement.SavedUid,
                    Message = $"Enhancement at slot {slotIndex + 1} could not be mapped. {error}"
                });
                failure.Summary = "One or more legacy enhancements could not be mapped to the current Homecoming database.";
                return false;
            }

            enhancementData = new EnhancementData
            {
                Uid = currentEnhancementUid,
                IoLevel = sourceEnhancement.IoLevel ?? 1,
                RelativeLevel = sourceEnhancement.RelativeLevelRaw.HasValue
                    ? ((Enums.eEnhRelative)sourceEnhancement.RelativeLevelRaw.Value).ToString()
                    : Enums.eEnhRelative.Even.ToString(),
                Grade = sourceEnhancement.GradeRaw.HasValue
                    ? ((Enums.eEnhGrade)sourceEnhancement.GradeRaw.Value).ToString()
                    : Enums.eEnhGrade.None.ToString()
            };

            var sourceIdentity = !string.IsNullOrWhiteSpace(sourceEnhancement.SavedUid)
                ? sourceEnhancement.SavedUid
                : matchedEntry?.LegacyFullName ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(sourceIdentity) &&
                !string.Equals(sourceIdentity, currentEnhancementUid, StringComparison.OrdinalIgnoreCase))
            {
                summary.RemappedEnhancementCount++;
            }

            RegisterResolvedSetUid(resolvedSetUids, currentEnhancementUid);
            return true;
        }

        private static bool TryNormalizeNamedEnhancement(
            EnhancementData? sourceEnhancement,
            LegacyHomecomingMap compatibilityMap,
            string currentPowerUid,
            ISet<string> resolvedSetUids,
            CompatibilityLoadSummary summary,
            CompatibilityFailureReport failure,
            out EnhancementData? normalizedEnhancement)
        {
            normalizedEnhancement = null;
            if (sourceEnhancement == null)
            {
                return true;
            }

            var savedIdentity = !string.IsNullOrWhiteSpace(sourceEnhancement.Uid)
                ? sourceEnhancement.Uid
                : sourceEnhancement.LegacyDisplayName;
            if (!LegacyMapResolver.TryResolveNamedEnhancementTarget(
                    compatibilityMap,
                    savedIdentity,
                    sourceEnhancement.LegacyDisplayName,
                    currentPowerUid,
                    resolvedSetUids.ToArray(),
                    out var currentEnhancementUid,
                    out var matchedEntry,
                    out var error))
            {
                var legacyIdentity = !string.IsNullOrWhiteSpace(sourceEnhancement.Uid)
                    ? sourceEnhancement.Uid
                    : sourceEnhancement.LegacyDisplayName;
                failure.Items.Add(new CompatibilityFailureItem
                {
                    Category = "Enhancement",
                    LegacyFullName = legacyIdentity,
                    Message = $"Enhancement '{legacyIdentity}' could not be mapped. {error}"
                });
                failure.Summary = "One or more build enhancements could not be mapped to the current Homecoming database.";
                return false;
            }

            normalizedEnhancement = new EnhancementData
            {
                EnhancementKey = sourceEnhancement.EnhancementKey,
                Uid = currentEnhancementUid,
                Grade = sourceEnhancement.Grade,
                IoLevel = sourceEnhancement.IoLevel,
                RelativeLevel = sourceEnhancement.RelativeLevel,
                Obtained = sourceEnhancement.Obtained,
                LegacyDisplayName = sourceEnhancement.LegacyDisplayName
            };

            var sourceIdentity = !string.IsNullOrWhiteSpace(sourceEnhancement.Uid)
                ? sourceEnhancement.Uid
                : sourceEnhancement.LegacyDisplayName;
            if (!string.IsNullOrWhiteSpace(sourceIdentity) &&
                !string.Equals(sourceIdentity, currentEnhancementUid, StringComparison.OrdinalIgnoreCase))
            {
                summary.RemappedEnhancementCount++;
            }

            if (matchedEntry != null && string.IsNullOrWhiteSpace(normalizedEnhancement.LegacyDisplayName))
            {
                normalizedEnhancement.LegacyDisplayName = matchedEntry.LegacyName;
            }

            RegisterResolvedSetUid(resolvedSetUids, currentEnhancementUid);
            return true;
        }

        private static List<string> NormalizePowerSets(
            IEnumerable<string> sourcePowerSets,
            LegacyHomecomingMap compatibilityMap,
            IReadOnlyDictionary<string, string> resolvedPowerSetMappings,
            CompatibilityFailureReport failure)
        {
            var normalized = new List<string>();
            foreach (var sourcePowerSet in sourcePowerSets)
            {
                if (string.IsNullOrWhiteSpace(sourcePowerSet))
                {
                    normalized.Add(string.Empty);
                    continue;
                }

                if (string.Equals(sourcePowerSet, "Pool.Fitness", StringComparison.OrdinalIgnoreCase))
                {
                    normalized.Add(string.Empty);
                    continue;
                }

                var candidate = ApplyLegacyPowerSetAlias(sourcePowerSet);
                var currentPowerset = DatabaseAPI.GetPowersetByName(candidate);
                if (currentPowerset != null)
                {
                    normalized.Add(currentPowerset.FullName);
                    continue;
                }

                if (resolvedPowerSetMappings.TryGetValue(sourcePowerSet, out var mappedPowerSet) ||
                    resolvedPowerSetMappings.TryGetValue(candidate, out mappedPowerSet))
                {
                    normalized.Add(mappedPowerSet);
                    continue;
                }

                if (LegacyMapResolver.TryResolvePowerSetTarget(
                        compatibilityMap,
                        sourcePowerSet,
                        out mappedPowerSet,
                        out var powerSetMapError))
                {
                    normalized.Add(mappedPowerSet);
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(powerSetMapError))
                {
                    failure.Items.Add(new CompatibilityFailureItem
                    {
                        Category = "Powerset",
                        LegacyFullName = sourcePowerSet,
                        Message = powerSetMapError
                    });
                    continue;
                }

                var currentMatches = DatabaseAPI.Database.Powersets
                    .Where(powerSet => powerSet != null &&
                                       string.Equals(ExtractLeafName(powerSet.FullName), ExtractLeafName(candidate), StringComparison.OrdinalIgnoreCase))
                    .Select(powerSet => powerSet!.FullName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(2)
                    .ToArray();
                if (currentMatches.Length == 1)
                {
                    normalized.Add(currentMatches[0]);
                    continue;
                }

                failure.Items.Add(new CompatibilityFailureItem
                {
                    Category = "Powerset",
                    LegacyFullName = sourcePowerSet,
                    Message = $"Powerset '{sourcePowerSet}' could not be mapped to the current Homecoming database."
                });
            }

            return normalized;
        }

        private static void ApplyDeclaredPowerSetLayoutFromText(string text, CharacterBuildData normalizedBuild)
        {
            if (normalizedBuild == null)
            {
                return;
            }

            if (!Regex.IsMatch(text, @"(Primary|Secondary)\s+Power\s+Set\:|Power\s+Pool\:|Ancillary\s+Pool\:", RegexOptions.IgnoreCase))
            {
                return;
            }

            var slottedPowerSets = BuildLegacyPlannerPowerSetLayout(text, normalizedBuild);
            if (slottedPowerSets.Count == 8)
            {
                normalizedBuild.PowerSets = slottedPowerSets;
            }
        }

        private static List<string> BuildLegacyPlannerPowerSetLayout(string text, CharacterBuildData normalizedBuild)
        {
            var slotted = Enumerable.Repeat(string.Empty, 8).ToList();
            slotted[0] = ResolveDeclaredPowerSetFullName(
                TryExtractDeclaredPowerSet(text, "Primary"),
                normalizedBuild,
                Enums.ePowerSetType.Primary,
                fallbackIndex: 0);
            slotted[1] = ResolveDeclaredPowerSetFullName(
                TryExtractDeclaredPowerSet(text, "Secondary"),
                normalizedBuild,
                Enums.ePowerSetType.Secondary,
                fallbackIndex: 1);
            slotted[2] = ResolveInherentPowerSetFullName(normalizedBuild);

            var poolSlot = 3;
            foreach (Match match in Regex.Matches(text, @"Power\s+Pool\:\s*([^\r\n]+)", RegexOptions.IgnoreCase))
            {
                if (poolSlot > 6)
                {
                    break;
                }

                var declaredPool = match.Groups[1].Value.Trim();
                if (string.IsNullOrWhiteSpace(declaredPool) ||
                    string.Equals(declaredPool, "Fitness", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var resolvedPool = ResolveDeclaredPowerSetFullName(
                    declaredPool,
                    normalizedBuild,
                    Enums.ePowerSetType.Pool);
                if (string.IsNullOrWhiteSpace(resolvedPool) ||
                    slotted.Skip(3).Take(poolSlot - 3).Contains(resolvedPool, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                slotted[poolSlot++] = resolvedPool;
            }

            slotted[7] = ResolveDeclaredPowerSetFullName(
                TryExtractDeclaredPowerSet(text, "Ancillary"),
                normalizedBuild,
                Enums.ePowerSetType.Ancillary,
                fallbackIndex: 7);
            return slotted;
        }

        private static string TryExtractDeclaredPowerSet(string text, string label)
        {
            var match = Regex.Match(text, $@"{label}\s+Power\s+Set\:\s*([^\r\n]+)", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                return match.Groups[1].Value.Trim();
            }

            match = Regex.Match(text, $@"{label}\s+Pool\:\s*([^\r\n]+)", RegexOptions.IgnoreCase);
            return match.Success
                ? match.Groups[1].Value.Trim()
                : string.Empty;
        }

        private static string ResolveInherentPowerSetFullName(CharacterBuildData normalizedBuild)
        {
            var existing = normalizedBuild.PowerSets
                .FirstOrDefault(powerSet => !string.IsNullOrWhiteSpace(powerSet) &&
                                            powerSet.StartsWith("Inherent.", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(existing))
            {
                return existing;
            }

            return DatabaseAPI.GetInherentPowerset()?.FullName ?? string.Empty;
        }

        private static string ResolveDeclaredPowerSetFullName(
            string declaredPowerSetName,
            CharacterBuildData normalizedBuild,
            Enums.ePowerSetType setType,
            int fallbackIndex = -1)
        {
            if (string.IsNullOrWhiteSpace(declaredPowerSetName))
            {
                return fallbackIndex >= 0 &&
                       fallbackIndex < normalizedBuild.PowerSets.Count
                    ? normalizedBuild.PowerSets[fallbackIndex]
                    : string.Empty;
            }

            var archetypeName = ResolveArchetypeDisplayName(normalizedBuild.Class);
            var powerset = DatabaseAPI.GetPowersetByName(declaredPowerSetName, archetypeName, true);
            if (powerset?.SetType == setType)
            {
                return powerset.FullName;
            }

            var normalizedKey = NormalizePowerSetLookupKey(declaredPowerSetName);
            foreach (var candidate in EnumerateCandidatePowerSets(normalizedBuild, setType))
            {
                if (string.Equals(NormalizePowerSetLookupKey(candidate.DisplayName), normalizedKey, StringComparison.Ordinal) ||
                    string.Equals(NormalizePowerSetLookupKey(candidate.SetName), normalizedKey, StringComparison.Ordinal) ||
                    string.Equals(NormalizePowerSetLookupKey(ExtractLeafName(candidate.FullName)), normalizedKey, StringComparison.Ordinal))
                {
                    return candidate.FullName;
                }
            }

            return fallbackIndex >= 0 &&
                   fallbackIndex < normalizedBuild.PowerSets.Count
                ? normalizedBuild.PowerSets[fallbackIndex]
                : string.Empty;
        }

        private static IEnumerable<IPowerset> EnumerateCandidatePowerSets(CharacterBuildData normalizedBuild, Enums.ePowerSetType setType)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var powerSetName in normalizedBuild.PowerSets)
            {
                var powerSet = DatabaseAPI.GetPowersetByFullname(powerSetName);
                if (powerSet == null || powerSet.SetType != setType || !seen.Add(powerSet.FullName))
                {
                    continue;
                }

                yield return powerSet;
            }

            foreach (var powerEntry in normalizedBuild.PowerEntries)
            {
                if (string.IsNullOrWhiteSpace(powerEntry?.PowerName))
                {
                    continue;
                }

                var powerId = DatabaseAPI.PiDFromUidPower(powerEntry.PowerName);
                if (powerId < 0)
                {
                    continue;
                }

                var powerSet = DatabaseAPI.Database.Power[powerId].GetPowerSet();
                if (powerSet == null || powerSet.SetType != setType || !seen.Add(powerSet.FullName))
                {
                    continue;
                }

                yield return powerSet;
            }
        }

        private static string NormalizePowerSetLookupKey(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            return Regex.Replace(value, @"[^A-Za-z0-9]+", string.Empty)
                .Trim()
                .ToUpperInvariant();
        }

        private static string ResolveArchetypeDisplayName(string classUid)
        {
            var classIndex = DatabaseAPI.NidFromUidClass(classUid);
            return classIndex >= 0 && classIndex < DatabaseAPI.Database.Classes.Length
                ? DatabaseAPI.Database.Classes[classIndex]?.DisplayName ?? string.Empty
                : string.Empty;
        }

        private static string ApplyLegacyPowerSetAlias(string sourcePowerSet)
        {
            const string aquaBlastSuffix = ".Aqua_Blast";
            if (sourcePowerSet.EndsWith(aquaBlastSuffix, StringComparison.OrdinalIgnoreCase))
            {
                return $"{sourcePowerSet[..^aquaBlastSuffix.Length]}.Water_Blast";
            }

            return sourcePowerSet switch
            {
                "Pool.Leadership_beta" => "Pool.Leadership",
                "Blaster_Support.Atomic_Manipulation" => "Blaster_Support.Radiation_Manipulation",
                _ => sourcePowerSet
            };
        }

        private static void RegisterPowerSetMapping(
            IDictionary<string, string> resolvedPowerSetMappings,
            string? legacyPowerUid,
            string currentPowerUid)
        {
            var currentPowerIndex = DatabaseAPI.PiDFromUidPower(currentPowerUid);
            if (currentPowerIndex < 0)
            {
                return;
            }

            var currentPowerSet = DatabaseAPI.Database.Power[currentPowerIndex].GetPowerSet()?.FullName;
            if (string.IsNullOrWhiteSpace(currentPowerSet))
            {
                return;
            }

            resolvedPowerSetMappings[currentPowerSet] = currentPowerSet;

            if (string.IsNullOrWhiteSpace(legacyPowerUid))
            {
                return;
            }

            var legacyPowerSet = GetPowerSetFullName(legacyPowerUid);
            if (!string.IsNullOrWhiteSpace(legacyPowerSet))
            {
                resolvedPowerSetMappings[legacyPowerSet] = currentPowerSet;
            }
        }

        private static void RegisterResolvedSetUid(ISet<string> resolvedSetUids, string currentEnhancementUid)
        {
            var enhancementId = DatabaseAPI.NidFromUidEnh(currentEnhancementUid);
            if (enhancementId < 0)
            {
                return;
            }

            var setUid = DatabaseAPI.Database.Enhancements[enhancementId].UIDSet;
            if (!string.IsNullOrWhiteSpace(setUid))
            {
                resolvedSetUids.Add(setUid);
            }
        }

        private static string GetPowerSetFullName(string? powerUid)
        {
            if (string.IsNullOrWhiteSpace(powerUid))
            {
                return string.Empty;
            }

            var lastDot = powerUid.LastIndexOf('.');
            return lastDot <= 0 ? string.Empty : powerUid[..lastDot];
        }

        private static string ExtractLeafName(string? fullName)
        {
            if (string.IsNullOrWhiteSpace(fullName))
            {
                return string.Empty;
            }

            var lastDot = fullName.LastIndexOf('.');
            return lastDot >= 0 && lastDot < fullName.Length - 1
                ? fullName[(lastDot + 1)..]
                : fullName;
        }

        private static LegacyCompatibilityLoadStatus TryLoadLegacyPlainTextBuild(
            string text,
            string? sourceName,
            string legacyTag,
            string sourceFingerprint,
            IBuildNotifier notifier)
        {
            var parserInput = !string.IsNullOrWhiteSpace(sourceName) && global::System.IO.File.Exists(sourceName)
                ? sourceName
                : text;
            var parser = new global::Mids_Reborn.PlainTextParser(parserInput);
            var recoveredPowers = parser.Parse();
            if (recoveredPowers == null)
            {
                notifier.ShowCompatibilityFailure(new CompatibilityFailureReport
                {
                    Title = "Legacy Build Conversion Failed",
                    SourceName = sourceName ?? string.Empty,
                    Lineage = LegacyLineage.Homecoming,
                    LegacyTag = legacyTag,
                    Summary = "The original Mids build could not be recovered from its plain-text section."
                });
                return LegacyCompatibilityLoadStatus.Failure;
            }

            if (!TryBuildRecoveredPlainTextBuild(
                    parser.GetCharacterInfo(),
                    parser.GetPowersets(),
                    recoveredPowers,
                    legacyTag,
                    out var recoveredBuild,
                    out var buildError))
            {
                notifier.ShowCompatibilityFailure(new CompatibilityFailureReport
                {
                    Title = "Legacy Build Conversion Failed",
                    SourceName = sourceName ?? string.Empty,
                    Lineage = LegacyLineage.Homecoming,
                    LegacyTag = legacyTag,
                    Summary = buildError
                });
                return LegacyCompatibilityLoadStatus.Failure;
            }

            if (!LegacyCompatibilityRegistry.TryGetCurrent(out var compatibilityMap, out var mapError))
            {
                notifier.ShowCompatibilityFailure(new CompatibilityFailureReport
                {
                    Title = "Legacy Build Conversion Failed",
                    SourceName = sourceName ?? string.Empty,
                    Lineage = LegacyLineage.Homecoming,
                    LegacyTag = legacyTag,
                    Summary = mapError
                });
                return LegacyCompatibilityLoadStatus.Failure;
            }

            if (compatibilityMap == null)
            {
                return LegacyCompatibilityLoadStatus.NotApplicable;
            }

            if (!TryNormalizeNamedBuild(
                    recoveredBuild,
                    compatibilityMap,
                    sourceName,
                    legacyTag,
                    out var normalizedBuild,
                    out var summary,
                    out var failure))
            {
                notifier.ShowCompatibilityFailure(failure ?? new CompatibilityFailureReport
                {
                    Title = "Legacy Build Conversion Failed",
                    SourceName = sourceName ?? string.Empty,
                    Lineage = LegacyLineage.Homecoming,
                    LegacyTag = legacyTag,
                    Summary = "The recovered original Mids build could not be converted."
                });
                return LegacyCompatibilityLoadStatus.Failure;
            }

            if (summary != null)
            {
                ApplyLegacyFitnessMigrationFromFlag(
                    HasLegacyFitnessPoolText(text),
                    normalizedBuild,
                    summary);
                ApplyHomecomingAfterburnerMigration(recoveredBuild, normalizedBuild, summary);
                summary.SourceFingerprint = sourceFingerprint;
            }

            normalizedBuild.BuiltWith = new MetaData(
                MidsContext.AppName,
                MidsContext.AppFileVersion,
                DatabaseAPI.DatabaseName,
                DatabaseAPI.Database.Version,
                DatabaseAPI.GetDataProviderId().ToString());

            ApplyDeclaredPowerSetLayoutFromText(text, normalizedBuild);
            if (!normalizedBuild.LoadBuild())
            {
                return LegacyCompatibilityLoadStatus.Failure;
            }

            if (summary?.HasChanges == true)
            {
                if (MidsContext.Character != null)
                {
                    MidsContext.Character.GridNormalizationPendingSave = true;
                }

                if (summary.HasUserVisibleChanges)
                {
                    notifier.ShowCompatibilitySummary(summary);
                }
            }

            return LegacyCompatibilityLoadStatus.Success;
        }

        private static bool TryBuildRecoveredPlainTextBuild(
            RawCharacterInfo characterInfo,
            UniqueList<string> recoveredPowerSets,
            IReadOnlyList<PowerEntry> recoveredPowers,
            string legacyTag,
            out CharacterBuildData recoveredBuild,
            out string error)
        {
            recoveredBuild = new CharacterBuildData();
            error = string.Empty;

            var archetype = DatabaseAPI.GetArchetypeByName(characterInfo.Archetype);
            if (archetype == null)
            {
                error = $"The archetype '{characterInfo.Archetype}' from the recovered original Mids build could not be resolved.";
                return false;
            }

            var resolvedOriginIndex = DatabaseAPI.GetOriginByName(archetype, characterInfo.Origin);
            if (resolvedOriginIndex < 0 || resolvedOriginIndex >= archetype.Origin.Length)
            {
                resolvedOriginIndex = 0;
            }

            var resolvedPowerSets = ResolveRecoveredPowerSets(recoveredPowerSets, characterInfo.Archetype, recoveredPowers);
            var importedLevel = Math.Clamp(characterInfo.Level - 1, 0, Character.MaxLevel);
            var progressionPolicy = DatabaseAPI.GetBuildProgressionPolicy(MidsContext.Config?.DataPath);
            var lastPower = Math.Max(0, progressionPolicy.GetNormalPowerPickCountAtLevel(importedLevel) - 1);

            recoveredBuild = new CharacterBuildData
            {
                BuiltWith = new MetaData(
                    "Mids' Hero Designer",
                    ParseLegacyVersionSafe(legacyTag),
                    DatabaseAPI.DatabaseName,
                    DatabaseAPI.Database.Version,
                    DatabaseAPI.GetDataProviderId().ToString()),
                Level = characterInfo.Level.ToString(),
                Class = archetype.ClassName,
                Origin = archetype.Origin[resolvedOriginIndex],
                Alignment = characterInfo.Alignment,
                Name = characterInfo.Name ?? string.Empty,
                Comment = string.Empty,
                PowerSets = resolvedPowerSets,
                LastPower = lastPower
            };

            var mainPowers = recoveredPowers
                .Where(IsRecoveredMainPower)
                .Select(CreatePowerDataFromRecoveredPower)
                .ToList();
            var inherentPowers = recoveredPowers
                .Where(IsRecoveredInherentPower)
                .Select(CreatePowerDataFromRecoveredPower)
                .ToList();

            for (var index = 0; index <= lastPower; index++)
            {
                recoveredBuild.PowerEntries.Add(index < mainPowers.Count
                    ? mainPowers[index]
                    : CreateEmptyPowerData());
            }

            foreach (var inherentPower in inherentPowers)
            {
                recoveredBuild.PowerEntries.Add(inherentPower);
            }

            return true;
        }

        private static List<string> ResolveRecoveredPowerSets(
            IEnumerable<string> recoveredPowerSets,
            string archetypeName,
            IReadOnlyList<PowerEntry> recoveredPowers)
        {
            var psFullNames = recoveredPowerSets
                .Where(entry => !string.IsNullOrWhiteSpace(entry) && !entry.StartsWith("Incarnate.Lore_Pet_", StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.Contains('.')
                    ? entry
                    : DatabaseAPI.GetPowersetByName(entry, archetypeName)?.FullName)
                .Where(entry => !string.IsNullOrWhiteSpace(entry))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var listPowersetsFull = new UniqueList<string>();
            foreach (var powerset in psFullNames)
            {
                listPowersetsFull.Add(powerset);
            }

            var trunkPowersets = listPowersetsFull
                .Select(entry => DatabaseAPI.GetPowersetByFullname(entry) ?? null)
                .Where(entry => entry is { SetType: Enums.ePowerSetType.Primary or Enums.ePowerSetType.Secondary, nIDTrunkSet: > -1 })
                .Select(entry => DatabaseAPI.Database.Powersets[entry!.nIDTrunkSet].FullName)
                .ToList();

            var listPowersets = new UniqueList<string>();
            foreach (var powerset in listPowersetsFull)
            {
                if (!trunkPowersets.Contains(powerset, StringComparer.OrdinalIgnoreCase))
                {
                    listPowersets.Add(powerset);
                }
            }

            global::Mids_Reborn.ImportBase.FilterVEATPools(ref listPowersets);
            global::Mids_Reborn.ImportBase.FixUndetectedPowersets(ref listPowersets);
            global::Mids_Reborn.ImportBase.FinalizePowersetsList(ref listPowersets, recoveredPowers.ToList(), trunkPowersets);
            global::Mids_Reborn.ImportBase.PadPowerPools(ref listPowersets);
            global::Mids_Reborn.ImportBase.FilterTempPowersets(ref listPowersets);
            global::Mids_Reborn.ImportBase.SortPowersets(ref listPowersets);
            return listPowersets.ToList();
        }

        private static bool IsRecoveredMainPower(PowerEntry powerEntry)
        {
            var power = powerEntry.Power;
            if (power == null)
            {
                return false;
            }

            if (power.FullName.StartsWith("Incarnate.", StringComparison.OrdinalIgnoreCase) ||
                power.FullName.StartsWith("Temporary_Powers.", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return power.InherentType == Enums.eGridType.None;
        }

        private static bool IsRecoveredInherentPower(PowerEntry powerEntry)
        {
            return powerEntry.Power is { InherentType: not Enums.eGridType.None };
        }

        private static PowerData CreatePowerDataFromRecoveredPower(PowerEntry powerEntry)
        {
            var powerData = new PowerData
            {
                PowerName = powerEntry.Power?.FullName ?? string.Empty,
                Level = powerEntry.Level,
                StatInclude = powerEntry.StatInclude,
                ProcInclude = powerEntry.ProcInclude,
                VariableValue = powerEntry.VariableValue,
                PlannerInputs = new Dictionary<string, int>(powerEntry.PlannerInputs, StringComparer.Ordinal),
                InherentSlotsUsed = powerEntry.InherentSlotsUsed
            };

            foreach (var subPowerEntry in powerEntry.SubPowers)
            {
                var subPowerName = subPowerEntry.nIDPower > -1 &&
                                   subPowerEntry.nIDPower < DatabaseAPI.Database.Power.Length
                    ? DatabaseAPI.Database.Power[subPowerEntry.nIDPower].FullName
                    : string.Empty;
                powerData.SubPowerEntries.Add(new SubPowerData
                {
                    PowerName = subPowerName,
                    StatInclude = subPowerEntry.StatInclude
                });
            }

            foreach (var slot in powerEntry.Slots)
            {
                powerData.SlotEntries.Add(new SlotData
                {
                    Level = slot.Level,
                    IsInherent = slot.IsInherent,
                    SlotSource = slot.Source.ToString(),
                    GrantedRuleId = slot.GrantedRuleId,
                    Enhancement = CreateEnhancementDataFromRecoveredSlot(slot.Enhancement),
                    FlippedEnhancement = CreateEnhancementDataFromRecoveredSlot(slot.FlippedEnhancement)
                });
            }

            return powerData;
        }

        private static EnhancementData? CreateEnhancementDataFromRecoveredSlot(I9Slot slot)
        {
            if (slot == null || slot.Enh < 0 || slot.Enh >= DatabaseAPI.Database.Enhancements.Length)
            {
                return null;
            }

            var enhancement = DatabaseAPI.Database.Enhancements[slot.Enh];
            return new EnhancementData
            {
                Uid = enhancement.UID,
                Obtained = slot.Obtained,
                RelativeLevel = slot.RelativeLevel.ToString(),
                Grade = slot.Grade.ToString(),
                IoLevel = slot.IOLevel
            };
        }

        private static void ApplyLegacyFitnessMigrationFromParsedBuild(
            LegacyMxdBuild parsedBuild,
            CharacterBuildData normalizedBuild,
            CompatibilityLoadSummary summary)
        {
            ApplyLegacyFitnessMigrationFromFlag(
                parsedBuild.PowerSets.Any(powerSet => string.Equals(powerSet, "Pool.Fitness", StringComparison.OrdinalIgnoreCase)),
                normalizedBuild,
                summary);
        }

        private static void ApplyLegacyFitnessMigrationFromNamedSource(
            CharacterBuildData sourceBuild,
            CharacterBuildData normalizedBuild,
            CompatibilityLoadSummary summary)
        {
            ApplyLegacyFitnessMigrationFromFlag(
                sourceBuild.PowerSets.Any(powerSet => string.Equals(powerSet, "Pool.Fitness", StringComparison.OrdinalIgnoreCase)),
                normalizedBuild,
                summary);
        }

        private static void ApplyHomecomingAfterburnerMigration(
            CharacterBuildData sourceBuild,
            CharacterBuildData normalizedBuild,
            CompatibilityLoadSummary summary)
        {
            // Homecoming kept the internal Pool.Flight.Afterburner identity when the old
            // selectable Afterburner was changed into Evasive Maneuvers. New stable-key
            // builds can distinguish Evasive Maneuvers, but historical name-only builds
            // cannot. In those files, the chosen entry is the retired Afterburner and must
            // become the auto-issued Fly_Boost record rather than a new Evasive Maneuvers
            // choice.
            var normalEntryCount = Math.Min(
                sourceBuild.PowerEntries.Count,
                DatabaseAPI.Database?.Levels_MainPowers?.Length ?? 0);
            if (normalEntryCount <= 0)
            {
                return;
            }

            var migrated = 0;
            var refundedPurchasedSlots = 0;
            var removedEnhancements = 0;
            for (var index = 0; index < normalEntryCount && index < normalizedBuild.PowerEntries.Count; index++)
            {
                var sourceEntry = sourceBuild.PowerEntries[index];
                if (!IsLegacyNameOnlyAfterburner(sourceEntry))
                {
                    continue;
                }

                refundedPurchasedSlots += CountPurchasedSlots(sourceEntry!);
                removedEnhancements += CountEnhancementSelections(sourceEntry!);
                normalizedBuild.PowerEntries[index] = CreateEmptyPowerData();
                migrated++;
            }

            if (migrated == 0)
            {
                return;
            }

            summary.MigratedAfterburnerPowerCount += migrated;
            summary.RefundedAfterburnerPurchasedSlotCount += refundedPurchasedSlots;
            summary.RemovedAfterburnerEnhancementCount += removedEnhancements;

            var fly = sourceBuild.PowerEntries
                .Take(normalEntryCount)
                .FirstOrDefault(entry => EntryMatches(entry, HomecomingFlyPower));
            if (fly == null || !BuildHasReachedPowerLevel(sourceBuild, fly.Level))
            {
                // The obsolete selectable power is never allowed to turn into Evasive
                // Maneuvers merely because its old UID was reused. Without Fly there is
                // simply no current auto-granted Afterburner entry to add.
                return;
            }

            var grantedEntry = normalizedBuild.PowerEntries.FirstOrDefault(entry =>
                EntryMatches(entry, GrantedAfterburnerPower));
            if (grantedEntry == null)
            {
                normalizedBuild.PowerEntries.Add(new PowerData
                {
                    PowerKey = GrantedAfterburnerPowerKey,
                    PowerName = GrantedAfterburnerPower,
                    Level = Math.Max(1, fly.Level),
                    StatInclude = false
                });
                summary.AddedGrantedAfterburner = true;
            }
            else
            {
                grantedEntry.PowerKey = GrantedAfterburnerPowerKey;
                grantedEntry.Level = Math.Max(1, fly.Level);
                // The provider-granted version is not slottable. Never carry the retired
                // chosen power's slots or enhancements onto it.
                grantedEntry.SlotEntries.Clear();
            }

        }

        private static bool TryResolveCurrentStablePowerKey(string? powerKey, out string currentPowerUid)
        {
            currentPowerUid = string.Empty;
            if (string.IsNullOrWhiteSpace(powerKey) || DatabaseAPI.Database?.Power == null)
            {
                return false;
            }

            var matches = DatabaseAPI.Database.Power
                .Where(power => power != null &&
                                string.Equals(power.StableKey, powerKey, StringComparison.OrdinalIgnoreCase))
                .Take(2)
                .ToArray();
            if (matches.Length != 1)
            {
                return false;
            }

            currentPowerUid = matches[0].FullName;
            return !string.IsNullOrWhiteSpace(currentPowerUid);
        }

        private static bool IsTranslatedLegacySelectableAfterburner(
            LegacyMxdPowerEntry sourceEntry,
            LegacyMapEntry? matchedEntry,
            string currentPowerUid) =>
            string.Equals(currentPowerUid, GrantedAfterburnerPower, StringComparison.OrdinalIgnoreCase) &&
            matchedEntry?.ResolutionMethod == MidsReborn.Data.LegacyResolutionMethod.ProviderBuildTranslation &&
            string.Equals(matchedEntry.LegacyFullName, LegacySelectableAfterburnerPower, StringComparison.OrdinalIgnoreCase) &&
            (sourceEntry.SavedStaticIndex.HasValue ||
             string.Equals(sourceEntry.SavedUid, LegacySelectableAfterburnerPower, StringComparison.OrdinalIgnoreCase));

        private static bool EntryMatches(PowerData? entry, string fullName) =>
            entry != null && string.Equals(entry.PowerName, fullName, StringComparison.OrdinalIgnoreCase);

        private static bool IsLegacyNameOnlyAfterburner(PowerData? entry) =>
            EntryMatches(entry, LegacySelectableAfterburnerPower) &&
            string.IsNullOrWhiteSpace(entry!.PowerKey);

        private static bool BuildHasReachedPowerLevel(CharacterBuildData build, int oneBasedAcquisitionLevel)
        {
            return !int.TryParse(build.Level, out var buildLevel) ||
                   buildLevel >= Math.Max(1, oneBasedAcquisitionLevel);
        }

        private static int CountPurchasedSlots(PowerData entry)
        {
            var count = 0;
            for (var index = 0; index < entry.SlotEntries.Count; index++)
            {
                var slot = entry.SlotEntries[index];
                if (string.Equals(slot.SlotSource, SlotSourceKind.Bought.ToString(), StringComparison.OrdinalIgnoreCase) ||
                    (string.IsNullOrWhiteSpace(slot.SlotSource) && index > 0 && !slot.IsInherent))
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountEnhancementSelections(PowerData entry) => entry.SlotEntries.Sum(slot =>
            (HasEnhancementIdentity(slot.Enhancement) ? 1 : 0) +
            (HasEnhancementIdentity(slot.FlippedEnhancement) ? 1 : 0));

        private static bool HasEnhancementIdentity(EnhancementData? enhancement) =>
            enhancement != null &&
            (!string.IsNullOrWhiteSpace(enhancement.EnhancementKey) ||
             !string.IsNullOrWhiteSpace(enhancement.Uid));

        private static void ApplyLegacyFitnessMigrationFromFlag(
            bool hadLegacyFitnessPool,
            CharacterBuildData normalizedBuild,
            CompatibilityLoadSummary summary)
        {
            if (!hadLegacyFitnessPool)
            {
                return;
            }

            summary.RemovedLegacyFitnessPool = true;
            for (var powersetIndex = 0; powersetIndex < normalizedBuild.PowerSets.Count; powersetIndex++)
            {
                if (string.Equals(normalizedBuild.PowerSets[powersetIndex], "Pool.Fitness", StringComparison.OrdinalIgnoreCase))
                {
                    normalizedBuild.PowerSets[powersetIndex] = string.Empty;
                }
            }

            var mainEntryCount = Math.Min(
                normalizedBuild.PowerEntries.Count,
                Math.Max(0, normalizedBuild.LastPower + 1));
            var migratedCount = 0;
            for (var index = 0; index < mainEntryCount; index++)
            {
                var powerEntry = normalizedBuild.PowerEntries[index];
                if (powerEntry == null || !IsFitnessPowerUid(powerEntry.PowerName))
                {
                    continue;
                }

                var migratedPower = ClonePowerData(powerEntry);
                migratedPower.Level = ResolveInherentPowerLevel(migratedPower.PowerName, migratedPower.Level);
                normalizedBuild.PowerEntries[index] = CreateEmptyPowerData();
                AppendOrMergeMigratedInherentPower(normalizedBuild, migratedPower);
                migratedCount++;
            }

            if (migratedCount == 0)
            {
                return;
            }

            summary.MigratedFitnessPowerCount += migratedCount;
        }

        private static void AppendOrMergeMigratedInherentPower(CharacterBuildData normalizedBuild, PowerData migratedPower)
        {
            var existingIndex = normalizedBuild.PowerEntries.FindIndex(entry =>
                entry != null &&
                string.Equals(entry.PowerName, migratedPower.PowerName, StringComparison.OrdinalIgnoreCase));
            if (existingIndex < 0)
            {
                normalizedBuild.PowerEntries.Add(migratedPower);
                return;
            }

            var existing = normalizedBuild.PowerEntries[existingIndex];
            if (existing == null || string.IsNullOrWhiteSpace(existing.PowerName))
            {
                normalizedBuild.PowerEntries[existingIndex] = migratedPower;
                return;
            }

            if (existing.SlotEntries.Count < migratedPower.SlotEntries.Count)
            {
                existing.SlotEntries = migratedPower.SlotEntries
                    .Select(CloneSlotData)
                    .ToList();
            }

            existing.Level = ResolveInherentPowerLevel(existing.PowerName, existing.Level > 0 ? existing.Level : migratedPower.Level);
            existing.StatInclude |= migratedPower.StatInclude;
            existing.ProcInclude |= migratedPower.ProcInclude;
            existing.InherentSlotsUsed = Math.Max(existing.InherentSlotsUsed, migratedPower.InherentSlotsUsed);
        }

        private static bool HasLegacyFitnessPoolText(string text)
        {
            return Regex.IsMatch(
                text,
                @"Power\s+Pool\:\s*Fitness",
                RegexOptions.IgnoreCase);
        }

        private static bool IsFitnessPowerUid(string? powerUid)
        {
            return !string.IsNullOrWhiteSpace(powerUid) &&
                   powerUid.StartsWith("Inherent.Fitness.", StringComparison.OrdinalIgnoreCase);
        }

        private static int ResolveInherentPowerLevel(string powerUid, int fallbackLevel)
        {
            var powerId = DatabaseAPI.PiDFromUidPower(powerUid);
            if (powerId < 0)
            {
                return Math.Max(1, fallbackLevel);
            }

            return Math.Max(1, DatabaseAPI.Database.Power[powerId].Level);
        }

        private static PowerData ClonePowerData(PowerData source)
        {
            return new PowerData
            {
                PowerKey = source.PowerKey,
                PowerName = source.PowerName,
                Level = source.Level,
                StatInclude = source.StatInclude,
                ProcInclude = source.ProcInclude,
                VariableValue = source.VariableValue,
                PlannerInputs = new Dictionary<string, int>(source.PlannerInputs ?? new(), StringComparer.Ordinal),
                InherentSlotsUsed = source.InherentSlotsUsed,
                SubPowerEntries = source.SubPowerEntries
                    .Select(subPower => new SubPowerData
                    {
                        PowerKey = subPower.PowerKey,
                        PowerName = subPower.PowerName,
                        StatInclude = subPower.StatInclude
                    })
                    .ToList(),
                SlotEntries = source.SlotEntries
                    .Select(CloneSlotData)
                    .ToList()
            };
        }

        private static SlotData CloneSlotData(SlotData source)
        {
            return new SlotData
            {
                Level = source.Level,
                IsInherent = source.IsInherent,
                SlotSource = source.SlotSource,
                GrantedRuleId = source.GrantedRuleId,
                Enhancement = CloneEnhancementData(source.Enhancement),
                FlippedEnhancement = CloneEnhancementData(source.FlippedEnhancement)
            };
        }

        private static EnhancementData? CloneEnhancementData(EnhancementData? source)
        {
            if (source == null)
            {
                return null;
            }

            return new EnhancementData
            {
                EnhancementKey = source.EnhancementKey,
                Uid = source.Uid,
                Grade = source.Grade,
                IoLevel = source.IoLevel,
                RelativeLevel = source.RelativeLevel,
                Obtained = source.Obtained,
                LegacyDisplayName = source.LegacyDisplayName
            };
        }

        private static Version ParseLegacyVersionSafe(string? versionText)
        {
            return Version.TryParse(versionText, out var version)
                ? version
                : new Version(1, 0);
        }

        private static PowerData CreateEmptyPowerData()
        {
            return new PowerData
            {
                PowerName = string.Empty,
                Level = -1,
                StatInclude = false,
                ProcInclude = false,
                VariableValue = 0,
                InherentSlotsUsed = 0
            };
        }

        private static bool IsInactiveLegacyBruisersFury(
            LegacyMxdPowerEntry entry,
            string legacyTag,
            LegacyHomecomingMap compatibilityMap)
        {
            if (compatibilityMap.Lineage != LegacyLineage.Homecoming ||
                !entry.SavedStaticIndex.HasValue ||
                entry.StatInclude || entry.ProcInclude || entry.VariableValue != 0 ||
                entry.InherentSlotsUsed != 0 || entry.Slots.Count != 0 || entry.SubPowers.Count != 0)
            {
                return false;
            }

            var historical = compatibilityMap.ResolveHistoricalPower(entry.SavedStaticIndex.Value, legacyTag);
            return historical.Status == MidsReborn.Data.HistoricalIndexResolutionStatus.Resolved &&
                   string.Equals(historical.Identity?.LegacyUid,
                       "Inherent.Inherent.Bruisers_Fury", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ShouldIgnoreLegacyPowerReference(
            LegacyHomecomingMap compatibilityMap,
            int? legacyStaticIndex,
            string? legacyFullName)
        {
            if (ShouldIgnoreLegacyPowerIdentifier(legacyFullName))
            {
                return true;
            }

            if (!legacyStaticIndex.HasValue)
            {
                return false;
            }

            if (ShouldIgnoreLegacyPowerStaticIndex(legacyStaticIndex.Value))
            {
                return true;
            }

            var entries = compatibilityMap.GetPowerEntries(legacyStaticIndex.Value);
            return entries.Count > 0 &&
                   entries.All(entry =>
                       ShouldIgnoreLegacyPowerIdentifier(entry.LegacyFullName) ||
                       ShouldIgnoreLegacyPowerIdentifier(entry.LegacyName));
        }

        private static bool IsLegacySpeedPhaseReference(
            LegacyHomecomingMap compatibilityMap,
            int? legacyStaticIndex,
            string? legacyFullName,
            string? legacyTag)
        {
            if (compatibilityMap.Lineage != LegacyLineage.Homecoming)
            {
                return false;
            }

            if (IsLegacySpeedPhaseIdentifier(legacyFullName))
            {
                return true;
            }

            if (!legacyStaticIndex.HasValue)
            {
                return false;
            }

            var historical = compatibilityMap.ResolveHistoricalPower(legacyStaticIndex.Value, legacyTag);
            if (historical.Status == MidsReborn.Data.HistoricalIndexResolutionStatus.Ambiguous)
            {
                return false;
            }

            if (historical.Status == MidsReborn.Data.HistoricalIndexResolutionStatus.Resolved)
            {
                return IsLegacySpeedPhaseIdentifier(historical.Identity?.LegacyUid);
            }

            var entries = compatibilityMap.GetPowerEntries(legacyStaticIndex.Value);
            return entries.Count > 0 && entries.All(entry =>
                IsLegacySpeedPhaseIdentifier(entry.LegacyFullName) ||
                IsLegacySpeedPhaseIdentifier(entry.LegacyName) ||
                IsLegacySpeedPhaseIdentifier(entry.CurrentTarget));
        }

        internal static bool IsLegacySpeedPhaseIdentifier(string? powerFullName)
        {
            return powerFullName?.Equals(
                       "Pool.Speed.SpeedPhase",
                       StringComparison.OrdinalIgnoreCase) == true ||
                   powerFullName?.Equals(
                       "Inherent.Inherent.Speed_Phase",
                       StringComparison.OrdinalIgnoreCase) == true ||
                   powerFullName?.Equals("Speed_Phase", StringComparison.OrdinalIgnoreCase) == true ||
                   powerFullName?.Equals("SpeedPhase", StringComparison.OrdinalIgnoreCase) == true;
        }

        private static bool ShouldIgnoreLegacyPowerStaticIndex(int legacyStaticIndex)
        {
            return legacyStaticIndex is 11536 or 3257 or 3258 or 3259;
        }

        private static bool ShouldIgnoreLegacyPowerIdentifier(string? legacyFullName)
        {
            if (string.IsNullOrWhiteSpace(legacyFullName))
            {
                return false;
            }

            if (legacyFullName.StartsWith("Mastermind_Summon.", StringComparison.OrdinalIgnoreCase) &&
                ExtractLeafName(legacyFullName).EndsWith("_H", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var normalized = Regex.Replace(legacyFullName.Trim().ToUpperInvariant(), @"[^A-Z0-9]+", string.Empty);
            if (string.Equals(normalized, "INHERENTINHERENTSPECIALSETBONUSES", StringComparison.Ordinal))
            {
                return true;
            }

            if (normalized is
                "INHERENTINHERENTMXDACCOLADESHERO" or
                "INHERENTINHERENTMXDACCOLADESVILLAIN" or
                "INHERENTINHERENTMXDTEMPS")
            {
                return true;
            }

            if (!legacyFullName.StartsWith("Temporary_Powers.", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return normalized.StartsWith("TEMPORARYPOWERSTEMPORARYPOWERSHC", StringComparison.Ordinal) ||
                   normalized.Contains("DISGUISE", StringComparison.Ordinal) ||
                   normalized.Contains("COSTUME", StringComparison.Ordinal) ||
                   normalized.Contains("UNIFORM", StringComparison.Ordinal);
        }

        private static CompatibilityFailureReport BuildParseFailureReport(
            string? sourceName,
            string legacyTag,
            string parseError,
            LegacyHomecomingMap compatibilityMap)
        {
            var report = new CompatibilityFailureReport
            {
                Title = "Legacy Build Conversion Failed",
                SourceName = sourceName ?? string.Empty,
                Lineage = LegacyLineage.Homecoming,
                LegacyTag = legacyTag,
                Summary = parseError
            };

            AddStaticIndexFailureDetails(
                parseError,
                report,
                @"legacy enhancement static index (?<index>\d+)",
                LegacyMapKind.Enhancement,
                staticIndex => compatibilityMap.GetEnhancementEntries(staticIndex));

            AddStaticIndexFailureDetails(
                parseError,
                report,
                @"legacy power static index (?<index>\d+)",
                LegacyMapKind.Power,
                staticIndex => compatibilityMap.GetPowerEntries(staticIndex));

            return report;
        }

        private static void AddStaticIndexFailureDetails(
            string parseError,
            CompatibilityFailureReport report,
            string pattern,
            LegacyMapKind kind,
            Func<int, IReadOnlyList<LegacyMapEntry>> entryLookup)
        {
            var match = Regex.Match(parseError ?? string.Empty, pattern, RegexOptions.IgnoreCase);
            if (!match.Success || !int.TryParse(match.Groups["index"].Value, out var staticIndex))
            {
                return;
            }

            var entries = entryLookup(staticIndex);
            if (entries.Count == 0)
            {
                report.Items.Add(new CompatibilityFailureItem
                {
                    Category = kind.ToString(),
                    Message = $"{kind} static index {staticIndex} could not be resolved from the legacy load map.",
                    StaticIndex = staticIndex
                });
                return;
            }

            foreach (var entry in entries)
            {
                var targetText = string.IsNullOrWhiteSpace(entry.CurrentTarget)
                    ? "no current target assigned"
                    : $"current target '{entry.CurrentTarget}'";

                report.Items.Add(new CompatibilityFailureItem
                {
                    Category = kind.ToString(),
                    Message =
                        $"{kind} static index {staticIndex}: legacy '{entry.LegacyFullName}' ({entry.LegacyName}) -> {targetText}.",
                    StaticIndex = staticIndex,
                    LegacyName = entry.LegacyName,
                    LegacyFullName = entry.LegacyFullName,
                    CurrentTarget = entry.CurrentTarget
                });
            }
        }

        private static int ComputeBuildLevel(IEnumerable<PowerData?> powerEntries)
        {
            var maxPowerLevel = powerEntries
                .Where(powerEntry => powerEntry != null && !string.IsNullOrWhiteSpace(powerEntry.PowerName))
                .Select(powerEntry => powerEntry!.Level)
                .DefaultIfEmpty(1)
                .Max();
            return Math.Max(1, maxPowerLevel);
        }
    }
}
