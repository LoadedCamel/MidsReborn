using System.Security.Cryptography;
using System.Runtime;
using System.Runtime.InteropServices;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Omni;
using MidsReborn.Data;

namespace Mids_Reborn.Core.DatabaseSessions;

public sealed class DatabaseSessionManager
{
    private static readonly Lazy<DatabaseSessionManager> LazyInstance = new(() => new DatabaseSessionManager());
    private readonly SemaphoreSlim _switchGate = new(1, 1);
    private readonly AsyncLocal<DatabaseSession?> _preparingSession = new();
    private DatabaseSession _current;

    private DatabaseSessionManager()
    {
        ProviderRuntimeSnapshotCache.CleanupObsoleteCache();
        var manifest = new ProviderManifest
        {
            Provider = ProviderId.Unknown,
            PackageVersion = "0.0",
            DevelopmentPackage = true
        };
        _current = new DatabaseSession
        {
            Manifest = manifest,
            RuntimeDatabase = new Database(),
            RuntimeServerData = new ServerData(),
            StaticPlannerProfile = StaticPlannerProfile.CreateMidsDefault(),
            RuntimeProjections = RuntimeProjectionCatalog.Empty,
            RuntimePlannerState = RuntimePlannerStateCatalog.Empty,
            RuntimeDiagnostics = [],
            RuntimeFingerprint = string.Empty,
            PackagePath = string.Empty,
            TrustKind = DatabaseTrustKind.Unknown,
            TrustEvaluation = DatabaseTrustEvaluation.Unknown,
            Records = new Dictionary<string, PackageRecord>(DataKeyComparer.Instance)
        };
    }

    public static DatabaseSessionManager Instance => LazyInstance.Value;

    /// <summary>
    /// The process-wide committed session, except on the switch-preparation async flow where
    /// existing legacy APIs must resolve against an isolated candidate before it is published.
    /// Other threads continue to observe the previously committed session until the commit point.
    /// </summary>
    public DatabaseSession Current => _preparingSession.Value ?? Volatile.Read(ref _current);

    public event EventHandler<DatabaseSession>? SessionChanged;

    public Task<DatabaseSession> LoadCandidateAsync(
        string packagePath,
        CancellationToken cancellationToken = default,
        Action? onRuntimePreparing = null)
        => LoadCandidateCoreAsync(
            packagePath, requireManagedCustomStorage: true, cancellationToken,
            onRuntimePreparing);

    internal Task<DatabaseSession> LoadStagedCustomCandidateAsync(
        string packagePath,
        CancellationToken cancellationToken = default)
        => LoadCandidateCoreAsync(
            packagePath, requireManagedCustomStorage: false, cancellationToken,
            onRuntimePreparing: null);

    private async Task<DatabaseSession> LoadCandidateCoreAsync(
        string packagePath,
        bool requireManagedCustomStorage,
        CancellationToken cancellationToken,
        Action? onRuntimePreparing)
    {
        if (string.IsNullOrWhiteSpace(packagePath))
        {
            throw new ArgumentException("A provider package path is required.", nameof(packagePath));
        }

        var fullPath = Path.GetFullPath(packagePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The provider package was not found.", fullPath);
        }

        var packageHash = ComputePackageHash(fullPath);
        var reader = new ProviderPackageReader();
        ProviderPackage package;
        try
        {
            package = await reader.ReadRuntimeAsync(fullPath, cancellationToken).ConfigureAwait(false);
        }
        catch (UnsupportedPackageSchemaException exception)
        {
            if (reader.TryReadManifestForInspection(fullPath, out var oldManifest, out _) &&
                oldManifest.DevelopmentPackage && oldManifest.LocalDatabase.IsCustom)
                throw new InvalidDataException(
                    $"This schema-{oldManifest.SchemaVersion} custom database is preserved at '{fullPath}'. " +
                    $"Back it up and review its edits against a schema-{ProviderManifest.CurrentSchemaVersion} parent before importing it.",
                    exception);
            throw;
        }
        if (requireManagedCustomStorage) VerifyManagedCustomStorage(package, fullPath);
        var trustEvaluation = DatabaseTrustPolicy.Evaluate(package, fullPath);
        VerifyApplicationCompatibility(package, MidsContext.AppFileVersion);
        onRuntimePreparing?.Invoke();
        var options = package.Manifest.DevelopmentPackage
            ? RuntimeCompilationOptions.Development
            : RuntimeCompilationOptions.RuntimeLoad;
        var compiler = new ProviderPackageRuntimeCompiler();
        var runtimeNamesByKind = new Dictionary<RecordKind, IReadOnlyDictionary<string, string>>();
        var runtimeStringPool = new Dictionary<ulong, List<string>>();
        var hydration = compiler.CreateEmbeddedSnapshotSkeleton(
            package, package.Runtime, options, cancellationToken);
        await reader.ReadRuntimeSnapshotSegmentsAsync(
                fullPath,
                segment =>
                {
                    LocalDatabaseSnapshotCodec.ApplyRecords(segment, hydration.Database, runtimeStringPool);
                    CaptureRuntimeNames(segment, hydration.Database, runtimeNamesByKind);
                },
                cancellationToken)
            .ConfigureAwait(false);
        var runtimeServerData = hydration.ServerData;
        LocalDatabaseSnapshotCodec.ApplyMetadata(
            package.Runtime.Snapshot, hydration.Database, ref runtimeServerData);
        var compilation = compiler.FinalizeEmbeddedSnapshot(
            package, package.Runtime, hydration.Database, runtimeServerData, options);
        if (!compilation.IsValid)
        {
            throw new InvalidDataException(string.Join("; ", compilation.Diagnostics
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.Message)));
        }
        var runtime = compilation.Database;
        var records = package.CreateRecordIndex();
        return new DatabaseSession
        {
            Manifest = package.Manifest,
            Progression = package.Progression,
            RuntimeParameters = package.RuntimeParameters,
            PlannerStateContract = package.PlannerState,
            PlannerInputContracts = package.PlannerInputs,
            EnhancementCatalog = package.EnhancementCatalog,
            LegacyCompatibility = package.LegacyCompatibility,
            Aliases = package.Aliases,
            Projections = package.Projections,
            LocalEdits = package.LocalEdits,
            RuntimeDatabase = runtime,
            RuntimeServerData = compilation.ServerData,
            StaticPlannerProfile = compilation.StaticPlannerProfile,
            RuntimeProjections = compilation.Projections,
            RuntimePlannerState = compilation.PlannerState,
            RuntimeDiagnostics = compilation.Diagnostics,
            RuntimeFingerprint = compilation.RuntimeFingerprint,
            PackagePath = fullPath,
            PackageHash = packageHash,
            TrustKind = trustEvaluation.Kind,
            TrustEvaluation = trustEvaluation,
            ResolvedIdentity = DatabaseIdentity.Resolve(package.Manifest, trustEvaluation, packageHash),
            Records = records,
            RuntimeNamesByKind = runtimeNamesByKind
        };
    }

    internal static void VerifyApplicationCompatibility(
        ProviderPackage package,
        Version currentApplicationVersion)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(currentApplicationVersion);

        var requiredText = package.Manifest.MinimumApplicationVersion;
        if (string.IsNullOrWhiteSpace(requiredText))
        {
            // Early development packages did not carry this field. Release validation
            // already requires it, while keeping the development path usable is useful
            // during the provider-by-provider migration.
            if (package.Manifest.DevelopmentPackage)
            {
                return;
            }

            throw new InvalidDataException("The release database does not declare its minimum supported Mids version.");
        }

        if (!Version.TryParse(requiredText, out var requiredVersion))
        {
            throw new InvalidDataException(
                $"The database declares an invalid minimum Mids version '{requiredText}'.");
        }

        if (currentApplicationVersion < requiredVersion)
        {
            throw new InvalidDataException(
                $"Database {package.Manifest.PackageVersion} requires Mids {requiredVersion} or newer; this application is {currentApplicationVersion}.");
        }
    }

    private static void VerifyManagedCustomStorage(ProviderPackage package, string packagePath)
    {
        if (package.Manifest.LocalDatabase.IsCustom && !DatabaseTrustPolicy.IsManagedCustomPackage(packagePath))
        {
            throw new InvalidDataException(
                $"Custom databases must be imported into the managed bundle folder '{DatabaseTrustPolicy.CustomDatabaseRoot}' before loading so their stable identity and companion assets remain together.");
        }
    }

    public DatabaseSwitchPreview PreviewSwitch(DatabaseSession candidate, DatabaseBuildSnapshot sourceBuild)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(sourceBuild);
        var preview = new DatabaseSwitchPreview { Candidate = candidate, SourceBuild = sourceBuild };
        preview.Archetypes.Add(MapKey(candidate, sourceBuild.Provider, sourceBuild.ArchetypeKey));
        preview.Powersets.AddRange(sourceBuild.PowersetKeys.Select(key => MapKey(candidate, sourceBuild.Provider, key)));
        preview.Powers.AddRange(sourceBuild.PowerKeys.Select(key => MapKey(candidate, sourceBuild.Provider, key)));
        preview.SubPowers.AddRange(sourceBuild.SubPowerKeys.Select(key => MapKey(candidate, sourceBuild.Provider, key)));
        preview.Enhancements.AddRange(sourceBuild.EnhancementKeys.Select(key => MapKey(candidate, sourceBuild.Provider, key)));
        CalculateSlotTransition(preview);
        return preview;
    }

    public async Task<PreparedDatabaseSwitch> PrepareSwitchAsync(
        string packagePath,
        Character? character,
        CancellationToken cancellationToken = default,
        Action? onRuntimePreparing = null)
    {
        var previous = Current;
        var candidate = await LoadCandidateAsync(
            packagePath, cancellationToken, onRuntimePreparing).ConfigureAwait(false);
        var sourceBuild = DatabaseBuildSnapshotService.Capture(character, previous);
        var preview = PreviewSwitch(candidate, sourceBuild);
        return new PreparedDatabaseSwitch(previous, candidate, sourceBuild, preview);
    }

    internal async Task<T> RunWithCandidateAsync<T>(DatabaseSession candidate, Func<Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(action);
        var prior = _preparingSession.Value;
        _preparingSession.Value = candidate;
        try
        {
            return await action().ConfigureAwait(false);
        }
        finally
        {
            _preparingSession.Value = prior;
        }
    }

    internal void RunWithCandidate(DatabaseSession candidate, Action action)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(action);
        var prior = _preparingSession.Value;
        _preparingSession.Value = candidate;
        try
        {
            action();
        }
        finally
        {
            _preparingSession.Value = prior;
        }
    }

    public async Task CommitSwitchAsync(
        PreparedDatabaseSwitch prepared,
        CancellationToken cancellationToken = default)
    {
        await CommitSwitchAsync(prepared, null, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Commits the provider database and its dependent application state as one transaction.
    /// SessionChanged is raised only after the candidate database, build, assets and other
    /// caller-owned state have all been applied successfully.
    /// </summary>
    public async Task CommitSwitchAsync(
        PreparedDatabaseSwitch prepared,
        Func<DatabaseSession, CancellationToken, Task>? applyDependentState,
        Func<DatabaseSession, CancellationToken, Task>? restoreDependentState,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        await TransitionAsync(
                prepared.PreviousSession,
                prepared.CandidateSession,
                applyDependentState,
                restoreDependentState,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Low-level session activation seam used by isolated runtime tests. Application database
    /// changes must go through <see cref="DatabaseSwitchCoordinator"/> so assets, builds,
    /// configuration, caches, and open windows participate in the transaction.
    /// </summary>
    public async Task ActivateAsync(DatabaseSession candidate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        await TransitionAsync(null, candidate, null, null, cancellationToken).ConfigureAwait(false);
    }

    private async Task TransitionAsync(
        DatabaseSession? expectedPrevious,
        DatabaseSession candidate,
        Func<DatabaseSession, CancellationToken, Task>? applyDependentState,
        Func<DatabaseSession, CancellationToken, Task>? restoreDependentState,
        CancellationToken cancellationToken)
    {
        await _switchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var previous = Volatile.Read(ref _current);
        var committed = false;
        try
        {
            if (expectedPrevious != null && !ReferenceEquals(previous, expectedPrevious))
            {
                throw new InvalidOperationException("The active database changed after this switch was prepared.");
            }

            if (!candidate.RuntimeDatabase.IsPublishedRuntimeCatalog)
                throw new InvalidDataException(
                    "A provider database must be linked and published before it can be activated.");

            _preparingSession.Value = candidate;
            try
            {
                DatabaseAPI.ResetForDatabaseSession();
                candidate.RuntimeDatabase.Loading = false;
                if (applyDependentState != null)
                {
                    await applyDependentState(candidate, cancellationToken).ConfigureAwait(false);
                }
                cancellationToken.ThrowIfCancellationRequested();
                Volatile.Write(ref _current, candidate);
                _preparingSession.Value = null;
                committed = true;
            }
            catch (Exception transitionException)
            {
                _preparingSession.Value = previous;
                try
                {
                    DatabaseAPI.ResetForDatabaseSession();
                    if (restoreDependentState != null)
                    {
                        // A user cancellation still requires an unconditional rollback.
                        await restoreDependentState(previous, CancellationToken.None).ConfigureAwait(false);
                    }
                }
                catch (Exception rollbackException)
                {
                    throw new InvalidOperationException(
                        "The provider switch failed and its dependent application state could not be fully restored.",
                        new AggregateException(transitionException, rollbackException));
                }
                finally
                {
                    _preparingSession.Value = null;
                }
                throw;
            }
        }
        finally
        {
            _preparingSession.Value = null;
            _switchGate.Release();
        }

        if (committed)
        {
            NotifySessionChanged(candidate);
            // A provider transition temporarily overlaps the old and new typed runtimes and
            // uses decompression/serialization buffers. Neither is useful after commit. Release
            // them at this explicit, infrequent lifecycle boundary so repeated switches cannot
            // inflate the process working set while ordinary planner interactions remain free of
            // forced collections.
            previous = candidate;
            expectedPrevious = null;
            ReleaseTransientDatabaseMemory();
        }
    }

    internal static void ReleaseTransientDatabaseMemory()
    {
        try
        {
            // Provider transitions and editor disposal are explicit, infrequent boundaries that
            // release large serialized record buffers. Compact the LOH here so its committed
            // pages do not become the next operation's apparent baseline.
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            if (!OperatingSystem.IsWindows()) return;
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            _ = EmptyWorkingSet(process.Handle);
        }
        catch
        {
            // Database state is already committed/released. Memory-pressure cleanup is
            // best-effort and must never turn a successful switch into an application failure.
        }
    }

    [DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(nint processHandle);

    private void NotifySessionChanged(DatabaseSession candidate)
    {
        var handlers = SessionChanged;
        if (handlers == null)
        {
            return;
        }

        foreach (EventHandler<DatabaseSession> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, candidate);
            }
            catch (Exception exception)
            {
                System.Diagnostics.Debug.WriteLine($"Database session notification failed: {exception}");
            }
        }
    }

    public static string ComputePackageHash(string packagePath)
    {
        using var stream = File.OpenRead(packagePath);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static void CaptureRuntimeNames(
        LocalDatabaseEditSection snapshot,
        Database database,
        IDictionary<RecordKind, IReadOnlyDictionary<string, string>> destination)
    {
        foreach (var group in snapshot.Records.GroupBy(record => record.Kind))
        {
            var identities = group.Key switch
            {
                RecordKind.Archetype => database.Classes.Select(item => item.ClassName).ToArray(),
                RecordKind.Powerset => database.Powersets.Where(item => item != null)
                    .Select(item => item!.FullName).ToArray(),
                RecordKind.Power => database.Power.Where(item => item != null)
                    .Select(item => item!.FullName).ToArray(),
                RecordKind.Entity => database.Entities.Select(item => item.UID).ToArray(),
                RecordKind.Enhancement => database.Enhancements.Select(item => item.UID).ToArray(),
                RecordKind.EnhancementSet => database.EnhancementSets.Select(item => item.Uid).ToArray(),
                RecordKind.Recipe => database.Recipes.Select(item => item.InternalName).ToArray(),
                RecordKind.Salvage => database.Salvage.Select(item => item.InternalName).ToArray(),
                _ => []
            };
            var records = group.ToArray();
            if (records.Length != identities.Length)
                throw new InvalidDataException(
                    $"Runtime identity segment '{group.Key}' has {records.Length:N0} keys for {identities.Length:N0} typed rows.");
            destination[group.Key] = records
                .Select((record, index) => (record.Key, Identity: identities[index]))
                .ToDictionary(
                    item => item.Key,
                    item => string.IsNullOrWhiteSpace(item.Identity)
                        ? DataKey.Parse(item.Key).Identity
                        : item.Identity,
                    DataKeyComparer.Instance);
        }
    }

    private static DatabaseMappingItem MapKey(DatabaseSession target, ProviderId sourceProvider, string sourceKey)
    {
        if (string.IsNullOrWhiteSpace(sourceKey))
        {
            return new DatabaseMappingItem(sourceKey, null, DatabaseMappingDisposition.Missing, "The source build did not store a stable key.");
        }

        if (DatabaseBuildSnapshotService.ContainsStableKey(target, RecordKindFromKey(sourceKey), sourceKey))
        {
            return new DatabaseMappingItem(sourceKey, sourceKey, DatabaseMappingDisposition.Exact, "The same stable key exists in the target provider.");
        }

        var alias = target.RuntimeAliases.FirstOrDefault(candidate =>
            candidate.SourceProvider == sourceProvider &&
            candidate.TargetProvider == target.Provider &&
            DataKeyComparer.Instance.Equals(candidate.SourceKey, sourceKey));
        return alias == null
            ? new DatabaseMappingItem(sourceKey, null, DatabaseMappingDisposition.Missing, "The target provider has no exact record or reviewed alias.")
            : new DatabaseMappingItem(sourceKey, alias.TargetKey, DatabaseMappingDisposition.ExplicitAlias, alias.Reason);
    }

    private static RecordKind RecordKindFromKey(string stableKey)
    {
        if (!DataKey.TryParse(stableKey, out var parsed)) return RecordKind.Unknown;
        return parsed.Kind switch
        {
            "archetype" => RecordKind.Archetype,
            "powerset" => RecordKind.Powerset,
            "power" => RecordKind.Power,
            "entity" => RecordKind.Entity,
            "enhancement" => RecordKind.Enhancement,
            "enhancement-set" => RecordKind.EnhancementSet,
            "recipe" => RecordKind.Recipe,
            "salvage" => RecordKind.Salvage,
            _ => RecordKind.Unknown
        };
    }

    private static void CalculateSlotTransition(DatabaseSwitchPreview preview)
    {
        // The candidate build uses its compiled runtime progression. The package section
        // may differ after local database edits, so the preview must use the same policy.
        var progression = new BuildProgressionPolicy(
            preview.Candidate.RuntimeDatabase.BuildProgressionMetadata);
        preview.TargetPurchasedSlotBudget = progression.GetPurchasedSlotBudgetAtLevel(
            progression.MaxCharacterLevel);
        var lastCharacterLevel = progression.MaxCharacterLevel + 1;
        var candidateGrantsByPower = progression.GrantedSlotRules
            .GroupBy(grant => grant.TargetPowerKey, DataKeyComparer.Instance)
            .ToDictionary(
                group => group.Key,
                group => group.Sum(grant => grant.GrantLevels.Count(level => level <= lastCharacterLevel)),
                DataKeyComparer.Instance);

        foreach (var power in preview.SourceBuild.PowerSlots)
        {
            var mappedPower = preview.Powers.FirstOrDefault(mapping =>
                DataKeyComparer.Instance.Equals(mapping.SourceKey, power.PowerKey))?.TargetKey;
            var targetGrantCount = mappedPower != null && candidateGrantsByPower.TryGetValue(mappedPower, out var grants)
                ? grants
                : 0;
            var retainedFixed = Math.Min(power.FixedSlots, targetGrantCount);
            var removedFixed = power.FixedSlots - retainedFixed;
            var neededFixed = targetGrantCount - retainedFixed;
            var relabeledPurchased = Math.Min(power.PurchasedSlots, neededFixed);

            preview.FixedSlotsConvertedToPurchased += removedFixed;
            preview.PurchasedSlotsConvertedToFixed += relabeledPurchased;
            preview.FixedSlotsAdded += Math.Max(0, neededFixed - relabeledPurchased);
        }
    }
}
