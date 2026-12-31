using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.BuildFile;
using MidsReborn.Data;
using MidsReborn.UpdateCore;

namespace Mids_Reborn.Core.DatabaseSessions;

public enum LocalDatabaseSaveMode { EditCurrent, CreateCustom }

public enum CustomAssetCopyMode
{
    ChangedAssetsOnly = 0,
    EffectiveSourceOverlay = 1
}

public sealed record CustomDatabaseCreationRequest(
    string DisplayName,
    string SafeFolderName,
    CustomDatabaseKind Kind,
    CustomAssetCopyMode AssetCopyMode,
    string DatabaseVersion = "",
    string DatabaseDate = "",
    int Issue = 0,
    int PageVolume = 0,
    ProviderContentUnit ContentUnit = ProviderContentUnit.Page);

public sealed record LocalDatabaseSaveRequest(
    LocalDatabaseSaveMode Mode,
    string DisplayName = "",
    CustomDatabaseCreationRequest? Creation = null,
    bool LoadAfterSaving = false);

public sealed record LocalDatabaseSaveResult(
    string PackagePath,
    string BackupPath,
    string DatabaseId,
    string DisplayName,
    IReadOnlyCollection<string> ChangedRecords,
    bool Activated);

public interface ILocalDatabaseEditSession : IDisposable
{
    ProviderPackage SourcePackage { get; }
    IDatabase EditableDatabase { get; }
    IReadOnlyCollection<string> ChangedRecords { get; }
    IReadOnlyCollection<string> ChangedAssets { get; }
    bool IsDirty { get; }
    bool SourceIsCustom { get; }
    Task<LocalDatabaseSaveResult> SaveAsync(LocalDatabaseSaveRequest request, CancellationToken cancellationToken);
    Task RestorePreviousAsync(CancellationToken cancellationToken);
}

public sealed class LocalDatabaseEditSession : ILocalDatabaseEditSession
{
    private readonly DatabaseSession _sourceSession;
    private readonly Database _editableDatabase;
    private ServerData _editableServerData;
    private readonly LocalDatabaseAssetWorkspace _assetWorkspace;
    private IReadOnlyDictionary<string, string>? _baselineFingerprints;
    private bool _packageMetadataDirty;
    private bool _disposed;
    private bool _activatedSavedBundle;

    private LocalDatabaseEditSession(
        DatabaseSession sourceSession,
        ProviderPackage package,
        RuntimeCompilationResult compilation,
        LocalDatabaseAssetWorkspace assetWorkspace)
    {
        _sourceSession = sourceSession;
        SourcePackage = package;
        _editableDatabase = compilation.Database;
        _editableServerData = compilation.ServerData;
        _assetWorkspace = assetWorkspace;
    }

    public ProviderPackage SourcePackage { get; }
    public IDatabase EditableDatabase => _editableDatabase;
    internal ServerData EditableServerData => _editableServerData;
    public bool SourceIsCustom => _sourceSession.TrustKind == DatabaseTrustKind.CustomUnsigned ||
                                  _sourceSession.DatabaseId.StartsWith("custom:", StringComparison.OrdinalIgnoreCase);
    public IReadOnlyCollection<string> ChangedAssets => _assetWorkspace.ChangedAssets;
    public bool IsDirty => ChangedRecords.Count > 0 || ChangedAssets.Count > 0 || _packageMetadataDirty;

    internal void MarkPackageMetadataChanged()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _packageMetadataDirty = true;
    }

    public async Task<string> ImportImageAsync(
        string sourcePath,
        string category,
        string? preferredFileName = null,
        CancellationToken cancellationToken = default)
    {
        var fileName = await _assetWorkspace.ImportImageAsync(
            sourcePath, category, preferredFileName, cancellationToken).ConfigureAwait(false);
        var importedPath = Path.Combine(
            _assetWorkspace.AssetsRoot,
            category.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar),
            fileName);
        if (File.Exists(importedPath)) AssetManager.IndexOverlayImage(_assetWorkspace.AssetsRoot, importedPath);
        return fileName;
    }

    public IReadOnlyCollection<string> ChangedRecords
    {
        get
        {
            var baseline = _baselineFingerprints ?? throw new InvalidOperationException("The local database edit session is not initialized.");
            return LocalDatabaseSnapshotCodec.ChangedKeys(
                baseline,
                SourcePackage,
                _editableDatabase,
                _editableServerData);
        }
    }

    /// <summary>
    /// Confirms that the editor has finished binding. The clean baseline comes directly from
    /// the exact saved runtime record hashes; editor controls must not mutate domain records
    /// merely by displaying them.
    /// </summary>
    internal void CompleteEditorInitialization()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = _baselineFingerprints ?? throw new InvalidOperationException("The local database edit session is not initialized.");
    }

    internal void RestoreEditorBaseline()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _ = _baselineFingerprints ?? throw new InvalidOperationException("The local database edit session is not initialized.");
        var baseline = LocalDatabaseSnapshotCodec.Capture(
            SourcePackage,
            _sourceSession.RuntimeDatabase,
            _sourceSession.RuntimeServerDataForEvaluation);
        LocalDatabaseSnapshotCodec.Apply(baseline, _editableDatabase, ref _editableServerData);
        RebindEnhancementImageIndexes(_sourceSession.RuntimeDatabase.Enhancements, _editableDatabase.Enhancements);
        DatabaseAPI.ResetForDatabaseSession();
        DatabaseAPI.MatchAllIDs();
        _editableDatabase.Loading = false;
    }

    public static async Task<LocalDatabaseEditSession> BeginAsync(CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        var source = DatabaseSessionManager.Instance.Current;
        if (source.Provider == ProviderId.Unknown || string.IsNullOrWhiteSpace(source.PackagePath))
            throw new InvalidOperationException("The Database Editor requires an active .mrbdb provider or custom database.");

        // Clone the active typed runtime one record at a time. This keeps the planner immutable
        // without loading a second package, constructing a generic PackageRecord graph, or
        // retaining a complete serialized snapshot alongside both typed databases.
        progress?.Report("Preparing isolated database records…");
        var sourcePackage = source.CreateRuntimePackageView();
        var baselineFingerprints = LocalDatabaseSnapshotCodec.CaptureFingerprints(
            sourcePackage, source.RuntimeDatabase, source.RuntimeServerDataForEvaluation);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
        GC.WaitForPendingFinalizers();
        var editableDatabase = LocalDatabaseSnapshotCodec.CloneForEditor(source.RuntimeDatabase);
        var editableServerData = LocalDatabaseSnapshotCodec.CloneServerData(source.RuntimeServerDataForEvaluation);
        // The typed round-trip intentionally creates many short-lived reader and validation
        // objects. Reclaim them at this explicit workspace boundary before hashing/indexing the
        // editor, otherwise those dead allocations overlap the complete editable database.
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
        GC.WaitForPendingFinalizers();
        RebindEnhancementImageIndexes(source.RuntimeDatabase.Enhancements, editableDatabase.Enhancements);
        EnhancementReferenceIntegrity.ValidateOrThrow(editableDatabase);
        progress?.Report("Preparing and validating editor image assets…");
        var sourceAssetRoots = await ProviderAssetCache.PrepareRootsAsync(source, cancellationToken).ConfigureAwait(false);
        var assetWorkspace = await LocalDatabaseAssetWorkspace.CreateAsync(sourceAssetRoots, cancellationToken)
            .ConfigureAwait(false);
        var session = new LocalDatabaseEditSession(
            source,
            sourcePackage,
            new RuntimeCompilationResult(
                editableDatabase,
                editableServerData,
                source.RuntimeStaticPlannerProfile,
                source.RuntimeProjections,
                source.RuntimePlannerState,
                source.RuntimeDiagnostics,
                new RuntimeCompilationCoverage(
                    source.RuntimeRecords.Count,
                    editableDatabase.Classes.Length,
                    editableDatabase.Powersets.Length,
                    editableDatabase.Power.Count(power => power != null),
                    editableDatabase.Entities.Length,
                    editableDatabase.Enhancements.Length,
                    editableDatabase.EnhancementSets.Count,
                    editableDatabase.Recipes.Length,
                    editableDatabase.Salvage.Length,
                    source.RuntimeProjections.All.Count),
                source.RuntimeFingerprint),
            assetWorkspace);
        try
        {
            progress?.Report("Linking isolated database records…");
            using (LocalDatabaseEditorContext.Initialize(session))
            {
                // Legacy editors need session-local IDs and links, without publishing edits
                // to the active provider. Derived links must exist before the dirty baseline.
                DatabaseAPI.ResetForDatabaseSession();
                DatabaseAPI.MatchAllIDs();
                session._editableDatabase.Loading = false;
                session._baselineFingerprints = baselineFingerprints;
            }
            progress?.Report("Indexing editor asset overlay…");
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private static async Task<string> VerifyEmbeddedRuntimeOutOfProcessAsync(
        string packagePath,
        CancellationToken cancellationToken)
    {
        var processPath = Environment.ProcessPath
                          ?? throw new InvalidOperationException("The current Mids executable path is unavailable.");
        // Unit-test hosts reference the production assembly but are not themselves capable of
        // running Mids maintainer commands. Prefer the adjacent application host in that case;
        // normal installed/runtime saves continue to launch their current Mids executable.
        if (Path.GetFileNameWithoutExtension(processPath).StartsWith("testhost", StringComparison.OrdinalIgnoreCase))
        {
            var applicationHost = Path.Combine(AppContext.BaseDirectory, "MidsReborn.exe");
            if (!File.Exists(applicationHost))
                throw new FileNotFoundException(
                    "The Mids embedded-runtime verifier is unavailable beside the test host.",
                    applicationHost);
            processPath = applicationHost;
        }
        using var process = new System.Diagnostics.Process
        {
            StartInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = processPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = AppContext.BaseDirectory
            }
        };
        if (Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            process.StartInfo.ArgumentList.Add(typeof(LocalDatabaseEditSession).Assembly.Location);
        process.StartInfo.ArgumentList.Add("verify-embedded-provider-runtime");
        process.StartInfo.ArgumentList.Add(Path.GetFullPath(packagePath));
        if (!process.Start()) throw new IOException("Could not start the Mids embedded-runtime verifier.");
        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            throw;
        }
        var output = await outputTask.ConfigureAwait(false);
        var error = await errorTask.ConfigureAwait(false);
        if (process.ExitCode != 0)
            throw new InvalidDataException(
                $"The staged custom database failed embedded-runtime verification: {error.Trim()} {output.Trim()}".Trim());
        const string prefix = "Runtime fingerprint:";
        var fingerprint = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))?[prefix.Length..].Trim();
        return !string.IsNullOrWhiteSpace(fingerprint)
            ? fingerprint
            : throw new InvalidDataException("The embedded-runtime verifier returned no runtime fingerprint.");
    }

    /// <summary>
    /// Image indexes are owned by the active AssetManager session and therefore are not
    /// persisted in the package-native editor snapshot. Rebind them by stable enhancement
    /// identity after rehydrating the isolated editor database; otherwise every enhancement
    /// defaults to image zero and the editor displays one icon for the entire catalog.
    /// </summary>
    internal static void RebindEnhancementImageIndexes(
        IEnumerable<IEnhancement> sourceEnhancements,
        IEnumerable<IEnhancement> editableEnhancements)
    {
        var sourceIndexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var enhancement in sourceEnhancements)
        {
            if (!string.IsNullOrWhiteSpace(enhancement.UID))
                sourceIndexes.TryAdd(enhancement.UID, enhancement.ImageIdx);
        }

        foreach (var enhancement in editableEnhancements)
        {
            enhancement.ImageIdx = !string.IsNullOrWhiteSpace(enhancement.UID) &&
                                   sourceIndexes.TryGetValue(enhancement.UID, out var imageIndex)
                ? imageIndex
                : -1;
        }
    }

    public async Task<LocalDatabaseSaveResult> SaveAsync(
        LocalDatabaseSaveRequest request,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(request);
        // The editor allows changing names and links between incremental UI refreshes.
        // Capture the same linked graph that the runtime receipt will fingerprint.
        LocalDatabaseSnapshotCodec.CanonicalizeRuntimeLinkOrder(SourcePackage, _editableDatabase);
        var plannerState = RuntimePlannerStateCatalog.Create(SourcePackage, _editableDatabase);
        ProviderPackageRuntimeCompiler.LinkRuntimeCatalog(_editableDatabase, plannerState);
        var provisionalEdits = LocalDatabaseSnapshotCodec.Capture(SourcePackage, _editableDatabase, _editableServerData);
        var baseline = _baselineFingerprints ?? throw new InvalidOperationException("The local database edit session is not initialized.");
        var changed = LocalDatabaseSnapshotCodec.ChangedKeys(baseline, provisionalEdits);
        if (request.Mode == LocalDatabaseSaveMode.EditCurrent && changed.Count == 0 &&
            ChangedAssets.Count == 0 && !_packageMetadataDirty)
        {
            var unchangedLocal = SourcePackage.Manifest.LocalDatabase;
            return new LocalDatabaseSaveResult(
                Path.GetFullPath(_sourceSession.PackagePath),
                string.Empty,
                string.IsNullOrWhiteSpace(unchangedLocal.DatabaseId)
                    ? _sourceSession.DatabaseId
                    : unchangedLocal.DatabaseId,
                string.IsNullOrWhiteSpace(unchangedLocal.DisplayName)
                    ? _sourceSession.DisplayName
                    : unchangedLocal.DisplayName,
                changed,
                false);
        }

        var creation = request.Mode == LocalDatabaseSaveMode.CreateCustom
            ? request.Creation ?? new CustomDatabaseCreationRequest(
                RequireDisplayName(request.DisplayName),
                CreateSafeName(request.DisplayName),
                CustomDatabaseKind.PersonalVariant,
                CustomAssetCopyMode.EffectiveSourceOverlay)
            : null;
        if (creation is not null && ProviderPackageLocator.FindInstalledDescriptors(AppDataPaths.BaseDataPath)
                .Any(database => database.DisplayName.Equals(
                    creation.DisplayName.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException(
                $"A database named '{creation.DisplayName.Trim()}' is already installed. Choose a unique display name.");
        var localEdits = provisionalEdits;
        DatabaseSessionManager.ReleaseTransientDatabaseMemory();
        if (creation is not null)
        {
            if (!string.IsNullOrWhiteSpace(creation.DatabaseVersion))
                localEdits.DatabaseVersion = creation.DatabaseVersion.Trim();
            if (!string.IsNullOrWhiteSpace(creation.DatabaseDate))
                localEdits.DatabaseDate = creation.DatabaseDate.Trim();
            if (creation.Issue > 0) localEdits.Issue = creation.Issue;
            if (creation.PageVolume > 0) localEdits.PageVolume = creation.PageVolume;
            localEdits.PageVolumeText = creation.ContentUnit.ToString();
        }
        // Saving needs the small planner contracts and the slim runtime metadata, not a cloned
        // copy of every stable-identity stub used by the editor resolver. The typed snapshot
        // below remains the authority for all editable records.
        var runtimeMetadataRecords = ProviderPackageRuntimeCompiler.CreateRuntimeMetadataRecords(
            SourcePackage.Records,
            localEdits,
            SourcePackage.EnhancementCatalog,
            SourcePackage.PlannerInputs,
            SourcePackage.PlannerState);
        var package = new ProviderPackage
        {
            Manifest = ProviderPackageCloner.CloneManifest(SourcePackage.Manifest),
            Progression = SourcePackage.Progression,
            RuntimeParameters = SourcePackage.RuntimeParameters,
            StaticPlannerProfile = SourcePackage.StaticPlannerProfile,
            PlannerState = SourcePackage.PlannerState,
            PlannerInputs = SourcePackage.PlannerInputs.Clone(),
            EnhancementCatalog = SourcePackage.EnhancementCatalog,
            Records = runtimeMetadataRecords,
            Projections = SourcePackage.Projections.ToList(),
            Aliases = SourcePackage.Aliases.ToList(),
            LegacyCompatibility = SourcePackage.LegacyCompatibility
        };
        // Schema 8 stores the complete typed records once, in the segmented runtime. The local
        // authoring section retains only identity, taxonomy, projections, and edit metadata.
        package.LocalEdits = localEdits.CreateMetadataOnly();
        package.Manifest.SchemaVersion = ProviderManifest.CurrentSchemaVersion;
        if (!Version.TryParse(localEdits.DatabaseVersion, out _))
            throw new InvalidDataException("The locally edited database version is invalid.");
        if (!DateOnly.TryParseExact(localEdits.DatabaseDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out _))
            throw new InvalidDataException("The locally edited database date must use yyyy-MM-dd.");
        if (localEdits.Issue < 1 || localEdits.PageVolume < 1 ||
            !Enum.TryParse<ProviderContentUnit>(localEdits.PageVolumeText, true, out var localContentUnit))
            throw new InvalidDataException("The locally edited database requires a positive Issue and numbered Page or Volume.");
        package.Manifest.PackageVersion = localEdits.DatabaseVersion;
        package.Manifest.DatabaseIdentity = new ProviderDatabaseIdentity
        {
            Issue = localEdits.Issue,
            ContentUnit = localContentUnit,
            ContentUnitNumber = localEdits.PageVolume,
            DatabaseDate = localEdits.DatabaseDate
        };
        package.Manifest.DevelopmentPackage = true;
        package.Manifest.PublicKeyId = string.Empty;
        package.Manifest.SignatureAlgorithm = string.Empty;
        package.Manifest.Signature = [];
        package.Assets.Clear();
        package.Manifest.Sections.RemoveAll(section =>
            section.EntryPath.StartsWith("assets/", StringComparison.OrdinalIgnoreCase));

        var sourceHash = File.Exists(_sourceSession.PackagePath)
            ? DatabaseSessionManager.ComputePackageHash(_sourceSession.PackagePath)
            : string.Empty;
        var currentLocal = SourcePackage.Manifest.LocalDatabase;
        var custom = request.Mode == LocalDatabaseSaveMode.CreateCustom;
        var databaseId = custom
            ? $"custom:{Guid.NewGuid():D}"
            : SourceIsCustom
                ? currentLocal.DatabaseId
                : $"official:{_sourceSession.Provider.ToString().ToLowerInvariant()}";
        var displayName = custom
            ? RequireDisplayName(creation!.DisplayName)
            : string.IsNullOrWhiteSpace(currentLocal.DisplayName) ? _sourceSession.DisplayName : currentLocal.DisplayName;
        if (custom && !databaseId.StartsWith("custom:", StringComparison.OrdinalIgnoreCase) ||
            !custom && !(databaseId.StartsWith("custom:", StringComparison.OrdinalIgnoreCase) ||
                         databaseId.Equals($"official:{_sourceSession.Provider.ToString().ToLowerInvariant()}",
                             StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("The edited database has an invalid stable ID.");
        var now = DateTimeOffset.UtcNow.ToString("O");
        package.Manifest.LocalDatabase = new LocalDatabaseMetadata
        {
            LocallyModified = true,
            DatabaseId = databaseId,
            DisplayName = displayName,
            BaseProvider = currentLocal.BaseProvider == ProviderId.Unknown ? _sourceSession.Provider : currentLocal.BaseProvider,
            BasePackageVersion = string.IsNullOrWhiteSpace(currentLocal.BasePackageVersion)
                ? SourcePackage.Manifest.PackageVersion
                : currentLocal.BasePackageVersion,
            BasePackageSha256 = string.IsNullOrWhiteSpace(currentLocal.BasePackageSha256)
                ? sourceHash
                : currentLocal.BasePackageSha256,
            EditorVersion = MidsContext.AppFileVersion.ToString(),
            ModifiedAtUtc = now,
            Kind = custom ? creation!.Kind : currentLocal.Kind,
            ParentDatabaseId = custom ? _sourceSession.DatabaseId : currentLocal.ParentDatabaseId,
            ParentDisplayName = custom ? _sourceSession.DisplayName : currentLocal.ParentDisplayName,
            ParentPackageVersion = custom ? SourcePackage.Manifest.PackageVersion : currentLocal.ParentPackageVersion,
            ParentContentSha256 = custom ? sourceHash : currentLocal.ParentContentSha256,
            CreatedAtUtc = custom || string.IsNullOrWhiteSpace(currentLocal.CreatedAtUtc)
                ? now
                : currentLocal.CreatedAtUtc
        };

        var destinationBundle = custom
            ? CreateCustomBundlePath(creation!.SafeFolderName)
            : Path.GetDirectoryName(Path.GetFullPath(_sourceSession.PackagePath))!;
        var packageFileName = custom
            ? Path.GetFileName(destinationBundle) + ".mrbdb"
            : Path.GetFileName(_sourceSession.PackagePath);
        var destination = Path.Combine(destinationBundle, packageFileName);
        if (custom || SourceIsCustom)
        {
            if (!DatabaseTrustPolicy.IsManagedCustomPackage(destination))
                throw new InvalidDataException("Custom databases can only be saved under userdata\\Databases\\Custom\\<name>.");
        }
        else
        {
            var expected = Path.Combine(
                InstallLayout.ProviderDirectory(AppDataPaths.ExecutableRoot,
                    ProviderStorageLayout.GetProviderFolderName(_sourceSession.Provider)),
                ProviderStorageLayout.GetPackageFileName(_sourceSession.Provider));
            if (!Path.GetFullPath(destination).Equals(Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The selected provider is not in its managed current folder.");
        }
        var stagingBundle = destinationBundle + ".staging-" + Guid.NewGuid().ToString("N");
        var rollbackBundle = destinationBundle + ".rollback-" + Guid.NewGuid().ToString("N");
        var previousRoot = Path.Combine(stagingBundle, ".previous");
        var backup = Path.Combine(destinationBundle, ".previous", packageFileName);
        var existed = Directory.Exists(destinationBundle);

        var editorRuntimeReleased = false;
        var suspension = LocalDatabaseEditorContext.Suspend();
        try
        {
            Directory.CreateDirectory(stagingBundle);
            if (existed)
            {
                var existingPackage = Path.Combine(destinationBundle, packageFileName);
                Directory.CreateDirectory(previousRoot);
                if (File.Exists(existingPackage)) File.Copy(existingPackage, Path.Combine(previousRoot, packageFileName), true);
                var existingAssets = Path.Combine(destinationBundle, "Assets");
                if (Directory.Exists(existingAssets))
                    await LocalDatabaseAssetWorkspace.CopyTreeAsync(
                        existingAssets, Path.Combine(previousRoot, "Assets"), true, cancellationToken).ConfigureAwait(false);
            }

            await _assetWorkspace.CopyToAsync(
                Path.Combine(stagingBundle, "Assets"),
                !custom || creation!.Kind == CustomDatabaseKind.NewServer ||
                creation.AssetCopyMode == CustomAssetCopyMode.EffectiveSourceOverlay,
                cancellationToken).ConfigureAwait(false);
            var compiler = new ProviderPackageRuntimeCompiler();
            package.Projections = localEdits.Projections.ToList();
            var compiled = compiler.CaptureEditableRuntime(
                package, _editableDatabase, _editableServerData, RuntimeCompilationOptions.Development);
            RequireValid(compiled);
            package.Runtime = ProviderPackageRuntimeCompiler.CreateRuntimeSection(package, compiled, localEdits);
            package.Records = package.Runtime.MetadataRecords;
            // The editor closes after a successful save. Once its exact typed state has been
            // captured and fingerprinted, keeping both object graphs alive while serializing the
            // package only raises the transaction peak. A failed save rehydrates this graph from
            // the same snapshot so the user can correct the problem without losing edits.
            ReleaseEditableDatabaseRecords();
            editorRuntimeReleased = true;
            DatabaseSessionManager.ReleaseTransientDatabaseMemory();
            var stagedPackagePath = Path.Combine(stagingBundle, packageFileName);
            var write = await new ProviderPackageWriter().WriteDerivedAtomicAsync(
                _sourceSession.PackagePath,
                package,
                stagedPackagePath,
                cancellationToken).ConfigureAwait(false);
            // Verification runs in an isolated Mids process so the active planner and editor do
            // not overlap a third complete typed runtime during save.
            var installedFingerprint = await VerifyEmbeddedRuntimeOutOfProcessAsync(
                write.Path, cancellationToken).ConfigureAwait(false);
            if (!installedFingerprint.Equals(compiled.RuntimeFingerprint, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The staged database changed its runtime fingerprint.");
            if (existed) Directory.Move(destinationBundle, rollbackBundle);
            Directory.Move(stagingBundle, destinationBundle);

            var activated = false;
            if (request.LoadAfterSaving)
            {
                await LocalDatabaseActivationService.ActivateAsync(destination, cancellationToken).ConfigureAwait(false);
                activated = true;
                _activatedSavedBundle = true;
            }
            if (Directory.Exists(rollbackBundle)) Directory.Delete(rollbackBundle, recursive: true);
            var reportedChanges = _packageMetadataDirty
                ? changed.Append("package:metadata")
                : changed;
            return new LocalDatabaseSaveResult(destination, File.Exists(backup) ? backup : string.Empty,
                databaseId, displayName,
                reportedChanges.Concat(ChangedAssets.Select(path => "asset:" + path)).ToArray(), activated);
        }
        catch (Exception saveException)
        {
            if (Directory.Exists(destinationBundle) && Directory.Exists(rollbackBundle))
                Directory.Delete(destinationBundle, recursive: true);
            if (Directory.Exists(rollbackBundle)) Directory.Move(rollbackBundle, destinationBundle);
            if (Directory.Exists(stagingBundle)) Directory.Delete(stagingBundle, recursive: true);
            if (editorRuntimeReleased)
            {
                suspension.Dispose();
                try
                {
                    RestoreEditableRuntime(localEdits);
                }
                catch (Exception restoreException)
                {
                    throw new InvalidOperationException(
                        "The database save failed and the isolated editor state could not be restored.",
                        new AggregateException(saveException, restoreException));
                }
            }
            throw;
        }
        finally
        {
            suspension.Dispose();
        }
    }

    public async Task RestorePreviousAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var destination = Path.GetFullPath(_sourceSession.PackagePath);
        var bundle = Path.GetDirectoryName(destination)!;
        var backupRoot = Path.Combine(bundle, ".previous");
        var backup = Path.Combine(backupRoot, Path.GetFileName(destination));
        if (!File.Exists(backup))
            throw new FileNotFoundException("No previous local database version is available.", backup);

        var restoreBundle = bundle + ".restore-" + Guid.NewGuid().ToString("N");
        var failedBundle = bundle + ".restore-current-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(restoreBundle);
        var restoreCandidate = Path.Combine(restoreBundle, Path.GetFileName(destination));
        File.Copy(backup, restoreCandidate, overwrite: true);
        var previousAssets = Path.Combine(backupRoot, "Assets");
        if (Directory.Exists(previousAssets))
            await LocalDatabaseAssetWorkspace.CopyTreeAsync(
                previousAssets, Path.Combine(restoreBundle, "Assets"), true, cancellationToken).ConfigureAwait(false);
        var restoredPackage = await new ProviderPackageReader()
            .ReadAsync(restoreCandidate, cancellationToken).ConfigureAwait(false);
        RequireValid(new ProviderPackageRuntimeCompiler().CompileEmbeddedSnapshot(
            restoredPackage, restoredPackage.Runtime, RuntimeCompilationOptions.Development,
            cancellationToken));

        using var suspension = LocalDatabaseEditorContext.Suspend();
        try
        {
            Directory.Move(bundle, failedBundle);
            var nextPrevious = Path.Combine(restoreBundle, ".previous");
            Directory.CreateDirectory(nextPrevious);
            var currentPackage = Path.Combine(failedBundle, Path.GetFileName(destination));
            if (File.Exists(currentPackage)) File.Copy(currentPackage, Path.Combine(nextPrevious, Path.GetFileName(destination)), true);
            var currentAssets = Path.Combine(failedBundle, "Assets");
            if (Directory.Exists(currentAssets))
                await LocalDatabaseAssetWorkspace.CopyTreeAsync(
                    currentAssets, Path.Combine(nextPrevious, "Assets"), true, cancellationToken).ConfigureAwait(false);
            Directory.Move(restoreBundle, bundle);
            await LocalDatabaseActivationService.ActivateAsync(destination, cancellationToken).ConfigureAwait(false);
            if (Directory.Exists(failedBundle)) Directory.Delete(failedBundle, recursive: true);
        }
        catch
        {
            if (Directory.Exists(bundle) && Directory.Exists(failedBundle)) Directory.Delete(bundle, recursive: true);
            if (Directory.Exists(failedBundle)) Directory.Move(failedBundle, bundle);
            if (Directory.Exists(restoreBundle)) Directory.Delete(restoreBundle, recursive: true);
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LocalDatabaseEditorContext.End(this);
        if (!_activatedSavedBundle) AssetManager.RemoveOverlayRoot(_assetWorkspace.AssetsRoot);
        _assetWorkspace.Dispose();
        // Editor forms use process-wide legacy lookup caches while the modal editor is open.
        // Clear them so lookups resolve against the active package after Discard or Save.
        // The active catalog was linked before its session was published; linking it again
        // here would mutate a published runtime definition.
        DatabaseAPI.ResetForDatabaseSession();
        ReleaseEditableRuntime();
        // The editor owns a complete temporary typed runtime. Its lifetime is explicit and
        // infrequent, and waiting for allocation pressure to reclaim several such graphs is what
        // allowed repeated open/close cycles to climb into gigabytes. Reclaim only after the
        // temporary graph has been detached; the active planner database remains untouched.
        DatabaseSessionManager.ReleaseTransientDatabaseMemory();
    }

    private void ReleaseEditableRuntime()
    {
        ReleaseEditableDatabaseRecords();
        SourcePackage.Records.Clear();
        SourcePackage.Projections.Clear();
        SourcePackage.Aliases.Clear();
        _baselineFingerprints = null;
    }

    private void ReleaseEditableDatabaseRecords()
    {
        _editableDatabase.Power = [];
        _editableDatabase.Powersets = [];
        _editableDatabase.Classes = [];
        _editableDatabase.Enhancements = [];
        _editableDatabase.EnhancementSets.Clear();
        _editableDatabase.Recipes = [];
        _editableDatabase.Salvage = [];
        _editableDatabase.Entities = [];
        _editableDatabase.PowersetGroups.Clear();
        _editableDatabase.ClassAttributes.Clear();
        _editableDatabase.InvalidateClassAttributeProfiles();
        _editableDatabase.EffectIds.Clear();
        _editableServerData = new ServerData();
    }

    private void RestoreEditableRuntime(LocalDatabaseEditSection snapshot)
    {
        LocalDatabaseSnapshotCodec.Apply(snapshot, _editableDatabase, ref _editableServerData);
        RebindEnhancementImageIndexes(_sourceSession.RuntimeDatabase.Enhancements, _editableDatabase.Enhancements);
        DatabaseAPI.ResetForDatabaseSession();
        DatabaseAPI.MatchAllIDs();
        _editableDatabase.Loading = false;
        DatabaseSessionManager.ReleaseTransientDatabaseMemory();
    }

    private static string RequireDisplayName(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0) throw new ArgumentException("A custom database name is required.");
        return trimmed;
    }

    private static void RequireValid(RuntimeCompilationResult compilation)
    {
        if (compilation.IsValid) return;
        throw new InvalidDataException(string.Join("; ", compilation.Diagnostics
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.Message)));
    }

    public static string CreateSafeName(string displayName)
    {
        var name = Regex.Replace(displayName.Trim(), "[^A-Za-z0-9._-]+", "-").Trim('-', '.');
        if (string.IsNullOrWhiteSpace(name)) name = "custom-database";
        return name;
    }

    private static string CreateCustomBundlePath(string safeFolderName)
    {
        var root = DatabaseTrustPolicy.CustomDatabaseRoot;
        Directory.CreateDirectory(root);
        var name = CreateSafeName(safeFolderName);
        var candidate = Path.Combine(root, name);
        if (Directory.Exists(candidate) || File.Exists(candidate))
            throw new InvalidDataException(
                $"The custom database folder '{name}' already exists. Choose a unique folder name.");
        return candidate;
    }
}

public static class LocalDatabaseEditorContext
{
    private static readonly object Gate = new();
    private static LocalDatabaseEditSession? _current;
    private static int _suspended;

    public static LocalDatabaseEditSession? Current
    {
        get { lock (Gate) return _suspended == 0 ? _current : null; }
    }

    public static IDisposable Begin(LocalDatabaseEditSession session)
    {
        lock (Gate)
        {
            if (_current != null) throw new InvalidOperationException("A local database edit session is already active.");
            _current = session;
        }
        return session;
    }

    public static void RegisterFormMutation()
    {
        if (Current is null)
            throw new InvalidOperationException("Database Editor changes must be made inside a package edit session.");
        // The edit session snapshots the isolated runtime database on Save, so individual forms
        // do not write MHD fragments or need to maintain a second dirty-record registry.
    }

    internal static void End(LocalDatabaseEditSession session)
    {
        lock (Gate) if (ReferenceEquals(_current, session)) _current = null;
    }

    internal static IDisposable Initialize(LocalDatabaseEditSession session)
    {
        lock (Gate)
        {
            if (_current != null)
                throw new InvalidOperationException("A local database edit session is already active.");
            _current = session;
        }
        return new Scope(() =>
        {
            lock (Gate)
            {
                if (ReferenceEquals(_current, session)) _current = null;
            }
        });
    }

    internal static IDisposable Suspend()
    {
        lock (Gate) _suspended++;
        return new Scope(() => { lock (Gate) _suspended--; });
    }

    private sealed class Scope(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;
        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}

internal static class LocalDatabaseActivationService
{
    public static async Task ActivateAsync(string packagePath, CancellationToken cancellationToken)
    {
        var capturedBuild = BuildManager.Instance.CaptureForDatabaseSwitch();
        var prepared = await DatabaseSwitchCoordinator.Instance
            .PrepareAsync(packagePath, MidsContext.Character, cancellationToken).ConfigureAwait(false);
        var preview = prepared.Preview;
        if (!preview.CanTransferCoreBuild || !preview.CanPreserveSlotLayout)
        {
            prepared.Dispose();
            throw new InvalidDataException("The edited database cannot safely rebind the open character build.");
        }
        var preparedBuild = BuildManager.Instance.PrepareForDatabaseSwitch(capturedBuild, prepared)
                            ?? string.Empty;
        if (preparedBuild.Length == 0)
        {
            prepared.Dispose();
            throw new InvalidDataException("The open build could not be prepared for the edited database.");
        }
        await DatabaseSwitchCoordinator.Instance.CommitAsync(
            prepared,
            () => BuildManager.Instance.RestorePreparedDatabaseSwitchBuild(preparedBuild),
            () => BuildManager.Instance.RestoreCapturedBuild(capturedBuild),
            cancellationToken).ConfigureAwait(false);
    }
}
