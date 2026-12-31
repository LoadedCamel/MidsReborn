using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Mids_Reborn.Core.Compatibility;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.Core.DatabaseSessions;
using MidsReborn.Data;
using Newtonsoft.Json;
using Mids_Reborn.UI.Forms;

namespace Mids_Reborn.Core.BuildFile
{
    public class BuildManager
    {
        private static readonly Lazy<BuildManager> LazyInstance = new(() => new BuildManager());
        public static BuildManager Instance => LazyInstance.Value;

        internal CharacterBuildData? BuildData;
        private readonly IBuildNotifier _notifier;

        private BuildManager() : this(new BuildNotifier())
        {
        }

        internal BuildManager(IBuildNotifier notifier)
        {
            BuildData = CharacterBuildData.Instance;
            _notifier = notifier;
        }

        internal LegacyCompatibilityLoadStatus TryLoadLegacyCharacterFile(string fileName)
        {
            var status = LegacyCharacterFileConverter.TryConvert(fileName, out var converted, out var error);
            if (status == LegacyCompatibilityLoadStatus.NotApplicable)
                return status;
            if (status == LegacyCompatibilityLoadStatus.Failure || converted == null)
            {
                _notifier.ShowError(error);
                return LegacyCompatibilityLoadStatus.Failure;
            }

            var previousBuild = BuildData;
            BuildData = converted;
            if (LoadPreparedBuildData(fileName))
                return LegacyCompatibilityLoadStatus.Success;
            BuildData = previousBuild;
            return LegacyCompatibilityLoadStatus.Failure;
        }
        
        public bool LoadFromFile(string? fileName, BuildCombatContextState? loadFallbackCombatContext = null)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            var returnedVal = false;
            var data = File.ReadAllText(fileName);
            CharacterBuildData parsedBuild;
            try
            {
                var settings = new JsonSerializerSettings
                {
                    Converters = new List<JsonConverter>{ new EnhancementDataConverter() }
                };
                parsedBuild = JsonConvert.DeserializeObject<CharacterBuildData>(data, settings)
                              ?? throw new InvalidDataException("The file has no build data.");
            }
            catch (Exception ex)
            {
                _notifier.ShowError(ex.Message);
                return false;
            }

            var metaData = parsedBuild.BuiltWith;
            if (metaData == null)
            {
                _notifier.ShowError($"Cannot load {fileName} - error reading build metadata.\r\n\r\n{nameof(metaData)}");
                return false;
            }

            var fileInfo = new FileInfo(fileName);
            if (!IsActiveDatabase(metaData))
            {
                if (!TryGetInstalledDatabasePath(metaData, out var selected))
                {
                    _notifier.ShowError(MissingDatabaseMessage(metaData));
                    return false;
                }
                var result = _notifier.ShowWarningDialog(
                    $"This build was created using the {metaData.Database} database.\r\n" +
                    DescribeSwitchTrustWarning(selected) +
                    "Do you want to reload and switch to this database, then attempt to load the build?",
                    fileInfo.Name);
                if (result != DialogResult.Yes) return returnedVal;
                if (!SwitchDatabaseForBuildLoad(selected, out var switchError))
                {
                    _notifier.ShowError($"The provider database could not be switched.\r\n\r\n{switchError}");
                    return false;
                }

                BuildData = parsedBuild;
                returnedVal = LoadPreparedBuildData(fileName, loadFallbackCombatContext, data);
            }
            else
            {
                BuildData = parsedBuild;
                returnedVal = LoadPreparedBuildData(fileName, loadFallbackCombatContext, data);
            }

            return returnedVal;
        }

        private static bool SwitchDatabaseForBuildLoad(string packagePath, out string error)
        {
            error = string.Empty;
            var capturedBuild = Instance.CaptureForDatabaseSwitch();
            try
            {
                var resolvedPath = ProviderPackageLocator.Resolve(packagePath);
                var prepared = DatabaseSwitchCoordinator.Instance
                    .PrepareAsync(resolvedPath, MidsContext.Character).GetAwaiter().GetResult();
                DatabaseSwitchCoordinator.Instance.CommitAsync(
                        prepared,
                        () =>
                        {
                            MidsContext.Character = new Toon
                            {
                                Archetype = ArchetypeSelectionOrder.GetDefault(DatabaseAPI.Database.Classes)
                            };
                            return true;
                        },
                        () => Instance.RestoreCapturedBuild(capturedBuild))
                    .GetAwaiter().GetResult();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public bool SaveToFile(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            if (MidsContext.Character?.CurrentBuild == null) return false;
            var powerEntries = MidsContext.Character.CurrentBuild.Powers.GetRange(0, 24);
            if (powerEntries.All(x => x?.Power == null))
            {
                _notifier.ShowError(@"Unable to save build, you haven't selected any powers.");
                return false;
            }

            BuildData?.Update(MidsContext.Character);
            var serialized = JsonConvert.SerializeObject(BuildData, Formatting.Indented);
            return BuildFilePersistenceCoordinator.SaveWithUserPrompts(fileName, serialized, BuildFileFormat.Mbd);
        }

        public byte[] SerializeToMemory()
        {
            if (MidsContext.Character == null) return [];
            BuildData ??= CharacterBuildData.Instance;
            BuildData.Update(MidsContext.Character);
            return new UTF8Encoding(false).GetBytes(JsonConvert.SerializeObject(BuildData, Formatting.Indented));
        }

        public string GetDataChunk()
        {
            return BuildData != null ? BuildData.GenerateChunkData() : string.Empty;
        }

        public string? CaptureForDatabaseSwitch()
        {
            if (MidsContext.Character == null)
            {
                return null;
            }

            BuildData ??= CharacterBuildData.Instance;
            BuildData.Update(MidsContext.Character);
            return JsonConvert.SerializeObject(BuildData);
        }

        public bool RestoreAfterDatabaseSwitch(string serializedBuild, DatabaseSwitchPreview preview)
        {
            var build = DeserializeBuild(serializedBuild);
            if (build == null) return false;
            MapBuildForDatabaseSwitch(build, preview, sourceSession: null);
            StampBuildForSession(build, preview.Candidate);
            BuildData = build;
            return LoadPreparedBuildData("provider switch");
        }

        /// <summary>
        /// Maps the serialized build while the original provider is still active.  The returned
        /// payload is immutable switch input and can be loaded after the candidate session has
        /// passed all preparation checks; no key-selection decisions occur after the commit starts.
        /// </summary>
        public string? PrepareForDatabaseSwitch(string serializedBuild, PreparedDatabaseSwitch prepared)
        {
            ArgumentNullException.ThrowIfNull(prepared);
            var build = DeserializeBuild(serializedBuild);
            if (build == null) return null;
            MapBuildForDatabaseSwitch(build, prepared.Preview, prepared.PreviousSession);
            StampBuildForSession(build, prepared.CandidateSession);
            return JsonConvert.SerializeObject(build);
        }

        public bool RestorePreparedDatabaseSwitchBuild(string serializedBuild)
        {
            var build = DeserializeBuild(serializedBuild);
            if (build == null) return false;
            BuildData = build;
            return LoadPreparedBuildData("provider switch");
        }

        public bool RestoreCapturedBuild(string serializedBuild)
        {
            var build = DeserializeBuild(serializedBuild);
            if (build == null) return false;
            BuildData = build;
            return LoadPreparedBuildData("provider switch rollback");
        }

        private static CharacterBuildData? DeserializeBuild(string serializedBuild)
        {
            if (string.IsNullOrWhiteSpace(serializedBuild)) return null;
            var settings = new JsonSerializerSettings
            {
                Converters = new List<JsonConverter> { new EnhancementDataConverter() }
            };
            return JsonConvert.DeserializeObject<CharacterBuildData>(serializedBuild, settings);
        }

        private static void MapBuildForDatabaseSwitch(
            CharacterBuildData build,
            DatabaseSwitchPreview preview,
            DatabaseSession? sourceSession)
        {

            var mapped = preview.AllItems
                .Where(item => item.TargetKey != null)
                .GroupBy(item => item.SourceKey, DataKeyComparer.Instance)
                .ToDictionary(
                    group => group.Key,
                    group => group.Select(item => item.TargetKey!)
                        .Distinct(DataKeyComparer.Instance)
                        .Single(),
                    DataKeyComparer.Instance);
            var classSourceKey = string.IsNullOrWhiteSpace(build.ClassKey)
                ? new DataKey("archetype", build.Class).Value
                : build.ClassKey;
            build.Class = MapIdentity(classSourceKey, build.Class, mapped, out var mappedClassKey);
            build.ClassKey = mappedClassKey;
            build.PowerSetKeys ??= [];
            while (build.PowerSetKeys.Count < build.PowerSets.Count)
            {
                build.PowerSetKeys.Add(string.Empty);
            }
            for (var index = 0; index < build.PowerSets.Count; index++)
            {
                var sourceKey = string.IsNullOrWhiteSpace(build.PowerSetKeys[index])
                    ? new DataKey("powerset", build.PowerSets[index]).Value
                    : build.PowerSetKeys[index];
                build.PowerSets[index] = MapIdentity(sourceKey, build.PowerSets[index], mapped, out var mappedKey);
                build.PowerSetKeys[index] = mappedKey;
            }

            foreach (var power in build.PowerEntries.Where(power => power != null))
            {
                var powerSourceKey = string.IsNullOrWhiteSpace(power!.PowerKey)
                    ? new DataKey("power", power.PowerName).Value
                    : power.PowerKey;
                power.PowerName = MapIdentity(powerSourceKey, power.PowerName, mapped, out var mappedPowerKey);
                power.PowerKey = mappedPowerKey;
                foreach (var subPower in power.SubPowerEntries)
                {
                    var sourceKey = string.IsNullOrWhiteSpace(subPower.PowerKey)
                        ? new DataKey("power", subPower.PowerName).Value
                        : subPower.PowerKey;
                    subPower.PowerName = MapIdentity(sourceKey, subPower.PowerName, mapped, out var mappedSubPowerKey);
                    subPower.PowerKey = mappedSubPowerKey;
                }

                foreach (var slot in power.SlotEntries)
                {
                    MapEnhancement(slot.Enhancement, mapped, sourceSession);
                    MapEnhancement(slot.FlippedEnhancement, mapped, sourceSession);
                }
            }

            var newlyUsedAliases = preview.AllItems
                .Where(item => item.Disposition == DatabaseMappingDisposition.ExplicitAlias && item.TargetKey != null)
                .GroupBy(
                    item => $"{item.SourceKey}\u001f{item.TargetKey}",
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .Select(item => new DataModels.ProviderAliasUsageData
                {
                    SourceKey = item.SourceKey,
                    TargetKey = item.TargetKey!,
                    Reason = item.Explanation
                })
                .ToArray();
            build.ProviderAliasesUsed = (build.ProviderAliasesUsed ?? [])
                .Concat(newlyUsedAliases)
                .Where(item => !string.IsNullOrWhiteSpace(item.SourceKey) &&
                               !string.IsNullOrWhiteSpace(item.TargetKey))
                .GroupBy(
                    item => $"{item.SourceKey}\u001f{item.TargetKey}",
                    StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(item => item.SourceKey, DataKeyComparer.Instance)
                .ThenBy(item => item.TargetKey, DataKeyComparer.Instance)
                .ToList();
        }

        private static void StampBuildForSession(CharacterBuildData build, DatabaseSession session)
        {
            build.StampCurrentBuildFormat();
            build.BuiltWith = new DataModels.MetaData
            {
                App = MidsContext.AppName,
                Version = MidsContext.AppFileVersion,
                Database = session.DisplayName,
                DatabaseVersion = session.RuntimeDatabase.Version,
                DatabaseProvider = session.Provider.ToString(),
                DatabasePackageVersion = session.Version,
                DatabasePackageSchemaVersion = session.Manifest.SchemaVersion,
                DatabaseInputDigest = session.Manifest.InputDigestSha256,
                DatabaseId = session.DatabaseId
            };
        }

        private static string MapIdentity(
            string sourceKey,
            string fallback,
            IReadOnlyDictionary<string, string> mappings,
            out string targetKey)
        {
            if (mappings.TryGetValue(sourceKey, out var mappedTarget))
            {
                targetKey = mappedTarget;
                return DataKey.Parse(targetKey).Identity;
            }

            targetKey = string.Empty;
            return string.IsNullOrWhiteSpace(sourceKey) ? fallback : string.Empty;
        }

        private static void MapEnhancement(
            DataModels.EnhancementData? enhancement,
            IReadOnlyDictionary<string, string> mappings,
            DatabaseSession? sourceSession)
        {
            if (enhancement == null)
            {
                return;
            }

            var sourceKey = string.IsNullOrWhiteSpace(enhancement.EnhancementKey)
                ? sourceSession == null
                    ? string.Empty
                    : DatabaseBuildSnapshotService.ResolveStableKey(
                    sourceSession,
                    RecordKind.Enhancement,
                    enhancement.Uid,
                    "canonical_id",
                    "name")
                : enhancement.EnhancementKey;
            if (string.IsNullOrWhiteSpace(sourceKey))
            {
                return;
            }

            if (!mappings.TryGetValue(sourceKey, out var targetKey))
            {
                enhancement.EnhancementKey = string.Empty;
                enhancement.Uid = string.Empty;
                return;
            }

            enhancement.EnhancementKey = targetKey;
            enhancement.Uid = DataKey.Parse(targetKey).Identity;
        }

        private bool LoadShareData(string? data, string? id = null)
        {
            if (string.IsNullOrWhiteSpace(data)) return false;
            CharacterBuildData parsedBuild;
            try
            {
                var settings = new JsonSerializerSettings
                {
                    Converters = new List<JsonConverter>{ new EnhancementDataConverter() }
                };
                parsedBuild = JsonConvert.DeserializeObject<CharacterBuildData>(data, settings)
                              ?? throw new InvalidDataException("The pasted code has no build data.");
            }
            catch (Exception ex)
            {
                _notifier.ShowError(ex.Message);
                return false;
            }

            var metaData = parsedBuild.BuiltWith;
            if (metaData == null)
            {
                _notifier.ShowError($"Cannot load share data - An error occurred during reading build metadata.\r\n\r\n{nameof(metaData)}");
                return false;
            }

            if (!IsActiveDatabase(metaData))
            {
                if (!TryGetInstalledDatabasePath(metaData, out _))
                {
                    _notifier.ShowError(MissingDatabaseMessage(metaData));
                    return false;
                }

                _notifier.ShowWarning($"This build requires the {metaData.Database}, however you are currently using the {DatabaseAPI.DatabaseName} database. Please load the correct database and try again.");
                return false;
            }

            if (id is not null) parsedBuild.Id = id;
            var previousBuild = BuildData;
            BuildData = parsedBuild;
            if (LoadPreparedBuildData(id, sourcePayload: data)) return true;
            BuildData = previousBuild;
            return false;
        }

        private static bool IsActiveDatabase(DataModels.MetaData metadata)
        {
            var current = DatabaseSessionManager.Instance.Current;
            return IsActiveDatabase(metadata, current);
        }

        internal static bool IsActiveDatabase(DataModels.MetaData metadata, DatabaseSession current)
        {
            if (string.IsNullOrWhiteSpace(metadata.DatabaseId))
            {
                return ReferencesBuiltInProvider(metadata, current.Provider) ||
                       current.Identity.DisplayName.Equals(metadata.Database, StringComparison.OrdinalIgnoreCase);
            }

            if (string.Equals(current.DatabaseId, metadata.DatabaseId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // Built-in package identities describe a particular archive, not a distinct
            // game database. Builds remain on the provider lineage across official,
            // development, unverified, and later package revisions; stable-key
            // compatibility handles record changes after this gate. Custom database IDs
            // are durable project identities and therefore still require an exact match.
            return !current.Identity.IsCustom &&
                   !ReferencesCustomDatabase(metadata) &&
                   ReferencesBuiltInProvider(metadata, current.Provider);
        }

        private static bool TryGetInstalledDatabasePath(DataModels.MetaData metadata, out string path)
        {
            path = string.Empty;
            if (string.IsNullOrWhiteSpace(metadata.Database) && string.IsNullOrWhiteSpace(metadata.DatabaseId))
            {
                return false;
            }

            var installedDatabases = ProviderPackageLocator.FindInstalledDescriptors(AppDataPaths.BaseDataPath);
            foreach (var installed in installedDatabases)
            {
                if (IsInstalledDatabaseMatch(metadata, installed))
                {
                    path = installed.PackagePath;
                    return true;
                }
            }

            return false;
        }

        internal static bool IsInstalledDatabaseMatch(
            DataModels.MetaData metadata,
            InstalledDatabaseDescriptor installed)
        {
            if (!string.IsNullOrWhiteSpace(metadata.DatabaseId) &&
                installed.DatabaseId.Equals(metadata.DatabaseId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return !installed.IsCustom &&
                   !ReferencesCustomDatabase(metadata) &&
                   ReferencesBuiltInProvider(metadata, installed.RuntimeProvider);
        }

        private static bool ReferencesCustomDatabase(DataModels.MetaData metadata) =>
            metadata.DatabaseId?.StartsWith("custom:", StringComparison.OrdinalIgnoreCase) == true;

        private static bool ReferencesBuiltInProvider(DataModels.MetaData metadata, ProviderId provider)
        {
            if (provider == ProviderId.Unknown || ReferencesCustomDatabase(metadata))
            {
                return false;
            }

            var providerName = provider.ToString();
            if (providerName.Equals(metadata.Database, StringComparison.OrdinalIgnoreCase) ||
                providerName.Equals(metadata.DatabaseProvider, StringComparison.OrdinalIgnoreCase) ||
                $"Omni{providerName}".Equals(metadata.DatabaseProvider, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.IsNullOrWhiteSpace(metadata.DatabaseId))
            {
                return false;
            }

            var identityParts = metadata.DatabaseId.Split(':', 3);
            return identityParts.Length >= 2 &&
                   identityParts[1].Equals(providerName, StringComparison.OrdinalIgnoreCase) &&
                   (identityParts[0].Equals("official", StringComparison.OrdinalIgnoreCase) ||
                    identityParts[0].Equals("development", StringComparison.OrdinalIgnoreCase) ||
                    identityParts[0].Equals("unverified", StringComparison.OrdinalIgnoreCase));
        }

        private static string MissingDatabaseMessage(DataModels.MetaData metadata) =>
            metadata.DatabaseId?.StartsWith("custom:", StringComparison.OrdinalIgnoreCase) == true
                ? $"This build requires the custom database '{metadata.Database}' ({metadata.DatabaseId}), but it is not installed.\r\nImport that custom database from Tools > Databases, then load the build again."
                : $"This build requires the {metadata.Database} database to be installed. Install the official database and try again.";

        private static string DescribeSwitchTrustWarning(string packagePath)
        {
            var installed = ProviderPackageLocator.FindInstalledDescriptors(AppDataPaths.BaseDataPath)
                .FirstOrDefault(database => Path.GetFullPath(database.PackagePath)
                    .Equals(Path.GetFullPath(packagePath), StringComparison.OrdinalIgnoreCase));
            return installed?.TrustKind == DatabaseTrustKind.LocallyModifiedProvider
                ? "\r\nThis provider has local edits that a later provider update may replace.\r\n\r\n"
                : string.Empty;
        }

        public bool ValidateAndLoadImportData(DataClassifier.ClassificationResult classificationResult)
        {
            if (!classificationResult.IsValid)
            {
                _notifier.ShowError("Invalid or unknown data format.");
                return false;
            }

            if (classificationResult.Type == DataClassifier.DataType.Mxd &&
                LegacyMxdParser.IsHeaderlessLegacyPayload(classificationResult.Content))
            {
                // A single-line old MxD code reaches this method before the
                // normal header/line splitter. Resolve its historical indexes
                // through the same path used when opening an .mxd file.
                return CompatibilityBuildLoader.TryLoadLegacyMxd(
                    classificationResult.Content, null, _notifier) == LegacyCompatibilityLoadStatus.Success;
            }

            if (classificationResult.Type == DataClassifier.DataType.Mxd &&
                !classificationResult.Content.TrimStart().StartsWith('|'))
            {
                // The whole pasted plan includes the historical Mids version. Resolve its
                // old indices before the bare-code decoder can mistake them for current ones.
                var legacyStatus = CompatibilityBuildLoader.TryLoadLegacyMxd(
                    classificationResult.Content, null, _notifier);
                if (legacyStatus != LegacyCompatibilityLoadStatus.NotApplicable)
                    return legacyStatus == LegacyCompatibilityLoadStatus.Success;

                _notifier.ShowError("The pasted build has no recognizable historical Mids version.");
                return false;
            }

            int uncompressedSize = -1, compressedSize = -1;
            var data = string.Empty;
            switch (classificationResult.Type)
            {
                case DataClassifier.DataType.Mbd or DataClassifier.DataType.Mxd:
                    // Split input to separate header and data
                    var lines = classificationResult.Content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    if (lines.Length < 2) // Ensure there is at least one header line and data line
                    {
                        _notifier.ShowError("Input format is incorrect. No data found after header.");
                        return false;
                    }

                    if (lines.Length <= 0) return false;
                    // Clean the header by removing surrounding pipes and trimming whitespace
                    var header = lines[0].Trim('|').Trim();
                    var headerItems = header.Split(';', StringSplitOptions.RemoveEmptyEntries);
                    if (headerItems.Length != 5)
                    {
                        _notifier.ShowError("Header format is incorrect.");
                        return false;
                    }

                    try
                    {
                        uncompressedSize = int.Parse(headerItems[1]);
                        compressedSize = int.Parse(headerItems[2]);
                    }
                    catch (FormatException)
                    {
                        _notifier.ShowError("Header contains invalid size information.");
                        return false;
                    }

                    data = string.Join("", lines.Skip(1)).Replace("|", "");
                    break;
                case DataClassifier.DataType.UnkBase64:
                    data = classificationResult.Content.Trim();
                    break;
                case DataClassifier.DataType.Unknown:
                default:
                    break;
            }

            
            // Process data based on the type determined by the classification
            switch (classificationResult.Type)
            {
                case DataClassifier.DataType.Mxd:
                    var compatibilityAttempt = CompatibilityBuildLoader.TryLoadLegacyMxd(classificationResult.Content, null, _notifier);
                    if (compatibilityAttempt == LegacyCompatibilityLoadStatus.Success)
                    {
                        return true;
                    }

                    if (compatibilityAttempt == LegacyCompatibilityLoadStatus.Failure)
                    {
                        return false;
                    }

                    // Process as HEX
                    if (!Regex.IsMatch(data, @"\A\b[0-9A-F]+\b\Z", RegexOptions.IgnoreCase))
                    {
                        _notifier.ShowError("Data does not contain valid HEX values.");
                        return false;
                    }

                    var decodedBytes = ModernZlib.HexDecodeBytes(Encoding.ASCII.GetBytes(data));
                    if (decodedBytes.Length != compressedSize)
                    {
                        _notifier.ShowError("Compressed size mismatch.");
                        return false;
                    }

                    decodedBytes = ModernZlib.DecompressChunk(decodedBytes, uncompressedSize);
                    // Now use the decompressed bytes with the MxDReadSaveData method
                    var loadSuccess = MidsCharacterFileFormat.MxDReadSaveData(ref decodedBytes, false);
                    return loadSuccess;

                case DataClassifier.DataType.Mbd:
                    // Process as Base64
                    if (!Regex.IsMatch(data, @"^[a-zA-Z0-9\+/]*={0,3}$", RegexOptions.None))
                    {
                        _notifier.ShowError("Data is not valid BASE64.");
                        return false;
                    }


                    var decoded = Compression.DecompressFromBase64(data);
                    if (decoded.CompressedSize == compressedSize) return LoadShareData(decoded.OutString);
                    _notifier.ShowError("Compressed size mismatch.");
                    return false;
                case DataClassifier.DataType.UnkBase64:
                    if (!Regex.IsMatch(data, @"^[a-zA-Z0-9\+/]*={0,3}$", RegexOptions.None))
                    {
                        _notifier.ShowError("Data is not valid BASE64.");
                        return false;
                    }

                    try
                    {
                        var unkDecoded = Compression.DecompressFromBase64(data);
                        return LoadShareData(unkDecoded.OutString);
                    }
                    catch (Exception)
                    {
                        _notifier.ShowError("An unknown error occurred.");
                        return false;
                    }
                case DataClassifier.DataType.Unknown:
                    break;
                default:
                    _notifier.ShowError("Unsupported data type detected.");
                    return false;
            }

            return false;
        }

        public bool ValidateAndLoadSchemaData(string data, string? id = null)
        {
            if (!Regex.IsMatch(data, @"^[a-zA-Z0-9\+/]*={0,3}$", RegexOptions.None))
            {
                _notifier.ShowError("Data is not valid BASE64.");
                return false;
            }
            var decoded = Compression.DecompressFromBase64(data);
            return LoadShareData(decoded.OutString, id);
        }

        private bool LoadPreparedBuildData(
            string? sourceName,
            BuildCombatContextState? loadFallbackCombatContext = null,
            string? sourcePayload = null)
        {
            if (BuildData == null)
            {
                return false;
            }

            var sourceFingerprint = BuildConversionNoticeReceipt.ComputeSourceFingerprint(
                sourcePayload ?? JsonConvert.SerializeObject(BuildData));
            BuildData.ApplyPersistedProviderAliases(DatabaseSessionManager.Instance.Current);

            if (!CompatibilityBuildLoader.TryPrepareBuildDataForLoad(
                    BuildData,
                    sourceName,
                    out var preparedBuild,
                    out var summary,
                    out var failure))
            {
                _notifier.ShowCompatibilityFailure(failure ?? new CompatibilityFailureReport
                {
                    Title = "Build Conversion Failed",
                    SourceName = sourceName ?? string.Empty,
                    Summary = "The build could not be converted to the current database."
                });
                return false;
            }

            if (summary != null)
            {
                summary.SourceFingerprint = sourceFingerprint;
            }
            BuildData = preparedBuild;
            var integrityAuditor = new BuildEnhancementIntegrityAuditor();
            var integrityReport = integrityAuditor.Audit(preparedBuild);
            var normalizedEnhancementMetadata = integrityAuditor.NormalizeInvalidMetadata(preparedBuild);
            var loaded = preparedBuild.LoadBuild(loadFallbackCombatContext);
            if (loaded)
            {
                integrityAuditor.AddRuntimeSlotIssues(integrityReport, MidsContext.Character?.CurrentBuild);
                if (integrityReport.HasIssues || normalizedEnhancementMetadata)
                {
                    if (MidsContext.Character != null)
                    {
                        MidsContext.Character.GridNormalizationPendingSave = true;
                    }

                    if (MidsContext.Config?.BuildStorage.WarnOnMissingOrInvalidEnhancementsOnLoad != false &&
                        integrityReport.HasIssues)
                    {
                        using var dialog = new BuildEnhancementIntegrityDialog(integrityReport);
                        dialog.ShowDialog();
                    }
                }
            }
            if (loaded && summary?.HasChanges == true)
            {
                // Compatibility conversion changes what will be written on the next save even
                // though the freshly loaded build is otherwise valid.  Keep that state visible
                // to the normal close/save workflow instead of treating the converted build as
                // an unchanged file.
                if (MidsContext.Character != null)
                {
                    MidsContext.Character.GridNormalizationPendingSave = true;
                }

                _notifier.ShowCompatibilitySummary(summary);
            }

            return loaded;
        }
    }
}
