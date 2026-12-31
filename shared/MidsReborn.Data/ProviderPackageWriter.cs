using System.Buffers;
using System.IO.Compression;
using System.Runtime;
using System.Security.Cryptography;

namespace MidsReborn.Data;

public sealed class ProviderPackageWriter
{
    public const string ManifestEntryPath = "manifest.pb";
    public const string PresentationEntryPath = "sections/presentation.pb";
    public const string ProgressionEntryPath = "sections/progression.pb";
    public const string StaticPlannerEntryPath = "sections/static_planner.pb";
    public const string PlannerStateEntryPath = "sections/planner_state.pb";
    public const string PlannerInputsEntryPath = "sections/planner_inputs.pb";
    public const string RuntimeParametersEntryPath = "sections/provider_runtime.pb";
    public const string EnhancementCatalogEntryPath = "sections/enhancement_catalog.pb";
    public const string LegacyCompatibilityEntryPath = "sections/legacy_compatibility.pb";
    public const string LocalDatabaseEditsEntryPath = "sections/local_database_edits.pb";
    public const string RuntimeSnapshotEntryPath = "runtime/mids_runtime.pb";
    internal const string RuntimeSnapshotSegmentPrefix = "runtime/records/";
    internal static readonly RecordKind[] RuntimeSnapshotRecordKinds =
    [
        RecordKind.Archetype,
        RecordKind.Powerset,
        RecordKind.Power,
        RecordKind.Entity,
        RecordKind.Enhancement,
        RecordKind.EnhancementSet,
        RecordKind.Recipe,
        RecordKind.Salvage
    ];
    private static readonly DateTimeOffset ZipEpoch = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public async Task<PackageWriteResult> WriteAtomicAsync(
        ProviderPackage package,
        string destinationPath,
        CancellationToken cancellationToken = default,
        IProviderPackageRuntimeVerifier? runtimeVerifier = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var workingPackage = ProviderPackageCloner.Clone(package);
        ClearSignature(workingPackage.Manifest);
        // A Builder graph may still use generic reviewed properties while rules are being
        // applied. Compile them only when no typed contract was supplied. A stale generic
        // copy must never replace an already-reviewed typed contract.
        if (workingPackage.PlannerInputs.Powers.Count == 0 &&
            workingPackage.Records.Any(PlannerInputCatalogSection.HasAuthoredProperties))
            workingPackage.PlannerInputs = PlannerInputCatalogSection.FromReviewedRecords(workingPackage.Records);
        if (!workingPackage.Manifest.DevelopmentPackage && runtimeVerifier is null)
        {
            throw new InvalidOperationException("Release packages require an explicit strict Mids runtime verifier.");
        }
        var validationOptions = workingPackage.Manifest.DevelopmentPackage
            ? PackageValidationOptions.Development
            : PackageValidationOptions.ReleaseCandidate;
        var validation = ProviderPackageValidator.Validate(workingPackage, validationOptions);
        if (!validation.IsValid)
        {
            throw new InvalidDataException($"Package validation failed: {string.Join("; ", validation.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Message))}");
        }

        // Validation above compared the authoring representation with the typed contract
        // and checked its exact source selectors. Persist only the typed contract so there
        // is one packaged authority for power-local planner inputs. A caller supplying a
        // precompiled snapshot must rebuild it if it still contains authoring copies;
        // changing its metadata here would invalidate its runtime fingerprint.
        if (workingPackage.Runtime.HasContent &&
            workingPackage.Runtime.MetadataRecords.Any(PlannerInputCatalogSection.HasAuthoredProperties))
            throw new InvalidDataException(
                "The precompiled Mids runtime snapshot contains Builder planner-input authoring properties; recompile the snapshot from the typed package.");
        foreach (var record in workingPackage.Records)
            PlannerInputCatalogSection.RemoveAuthoredProperties(record);

        Canonicalize(workingPackage);
        validation = ProviderPackageValidator.Validate(workingPackage, validationOptions);
        if (!validation.IsValid)
        {
            throw new InvalidDataException($"Canonical package validation failed: {string.Join("; ", validation.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Message))}");
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath))
            ?? throw new InvalidOperationException("The package destination has no parent directory.");
        Directory.CreateDirectory(directory);

        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(destinationPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            if (!workingPackage.Runtime.HasContent && runtimeVerifier is not null)
            {
                var sourceOnly = ProviderPackageCloner.Clone(workingPackage);
                sourceOnly.Manifest.DevelopmentPackage = true;
                ClearSignature(sourceOnly.Manifest);
                await WriteAsync(sourceOnly, temporaryPath, cancellationToken).ConfigureAwait(false);
                workingPackage.Runtime = await runtimeVerifier
                    .CompileSnapshotAsync(temporaryPath, cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new InvalidDataException(
                        $"The configured Mids runtime did not produce the required schema-{ProviderManifest.CurrentSchemaVersion} runtime snapshot.");
                workingPackage.Runtime.Canonicalize();
                File.Delete(temporaryPath);
            }
            if (!workingPackage.Manifest.DevelopmentPackage && !workingPackage.Runtime.HasContent)
            {
                throw new InvalidDataException(
                    $"Schema-{ProviderManifest.CurrentSchemaVersion} official packages require an embedded compiled Mids runtime snapshot.");
            }

            await WriteAsync(workingPackage, temporaryPath, cancellationToken).ConfigureAwait(false);

            await using (var verificationStream = File.OpenRead(temporaryPath))
            {
                _ = await new ProviderPackageReader().ReadAsync(verificationStream, cancellationToken).ConfigureAwait(false);
            }

            PackageRuntimeVerificationResult? runtimeVerification = null;
            if (!workingPackage.Manifest.DevelopmentPackage)
            {
                string archiveHashBeforeVerification;
                await using (var hashStream = File.OpenRead(temporaryPath))
                {
                    archiveHashBeforeVerification = await PackageSerialization
                        .Sha256Async(hashStream, cancellationToken)
                        .ConfigureAwait(false);
                }

                runtimeVerification = await runtimeVerifier!
                    .VerifyAsync(temporaryPath, cancellationToken)
                    .ConfigureAwait(false);
                if (runtimeVerification is null)
                {
                    throw new InvalidDataException("The strict Mids runtime verifier returned no result.");
                }
                if (!runtimeVerification.IsValid || runtimeVerification.Diagnostics.Any(diagnostic =>
                        diagnostic.Severity == DiagnosticSeverity.Error))
                {
                    var messages = runtimeVerification.Diagnostics.Count == 0
                        ? "No diagnostic details were returned."
                        : string.Join("; ", runtimeVerification.Diagnostics.Select(diagnostic =>
                            $"{diagnostic.Code}: {diagnostic.Message}"));
                    throw new InvalidDataException($"Strict Mids runtime verification failed: {messages}");
                }

                string archiveHashAfterVerification;
                await using (var hashStream = File.OpenRead(temporaryPath))
                {
                    archiveHashAfterVerification = await PackageSerialization
                        .Sha256Async(hashStream, cancellationToken)
                        .ConfigureAwait(false);
                }
                if (!archiveHashBeforeVerification.Equals(archiveHashAfterVerification, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        "The strict Mids runtime verifier modified the temporary package; publication was cancelled.");
                }
            }

            // A verified byte-identical rebuild must not replace the installed
            // database. Keep the previous file (and its modification time) intact.
            var identicalToExisting = false;
            if (File.Exists(destinationPath) &&
                new FileInfo(destinationPath).Length == new FileInfo(temporaryPath).Length)
            {
                await using var candidateStream = File.OpenRead(temporaryPath);
                await using var existingStream = File.OpenRead(destinationPath);
                var candidateHash = await PackageSerialization.Sha256Async(candidateStream, cancellationToken)
                    .ConfigureAwait(false);
                var existingHash = await PackageSerialization.Sha256Async(existingStream, cancellationToken)
                    .ConfigureAwait(false);
                identicalToExisting = candidateHash.Equals(existingHash, StringComparison.OrdinalIgnoreCase);
            }
            if (!identicalToExisting)
                File.Move(temporaryPath, destinationPath, true);
            await using var resultStream = File.OpenRead(destinationPath);
            var hash = await PackageSerialization.Sha256Async(resultStream, cancellationToken).ConfigureAwait(false);
            return new PackageWriteResult(destinationPath, hash, resultStream.Length, workingPackage.Manifest)
            {
                RuntimeVerification = runtimeVerification
            };
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    /// <summary>
    /// Writes a locally-authored current-schema derivative without materializing or reserializing the
    /// canonical provider record graph. Canonical record and embedded-asset entries are streamed
    /// from the validated source archive; only the small planner contracts, local typed snapshot,
    /// and compiled runtime snapshot are replaced.
    /// </summary>
    public async Task<PackageWriteResult> WriteDerivedAtomicAsync(
        string sourcePath,
        ProviderPackage package,
        string destinationPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentNullException.ThrowIfNull(package);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        var source = Path.GetFullPath(sourcePath);
        if (!File.Exists(source))
            throw new FileNotFoundException("The source provider package does not exist.", source);
        if (!package.Manifest.DevelopmentPackage ||
            (!package.Manifest.LocalDatabase.IsCustom && !package.Manifest.LocalDatabase.LocallyModified))
            throw new InvalidDataException("Derived package writing requires a locally edited database.");
        if (!package.LocalEdits.HasContent || !package.Runtime.HasContent)
            throw new InvalidDataException($"A custom schema-{ProviderManifest.CurrentSchemaVersion} database requires both editable and compiled runtime snapshots.");

        // The package is already an isolated editor derivative. Cloning it here duplicated the
        // complete typed snapshot immediately before writing it.
        var workingPackage = package;
        workingPackage.Manifest.SchemaVersion = ProviderManifest.CurrentSchemaVersion;
        ClearSignature(workingPackage.Manifest);
        CanonicalizeDerived(workingPackage);

        var directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath))
                        ?? throw new InvalidOperationException("The package destination has no parent directory.");
        Directory.CreateDirectory(directory);
        var replacementRoot = Path.Combine(directory, $".mrbdb-sections-{Guid.NewGuid():N}");
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(destinationPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(replacementRoot);
            var replacements = (await StageSupplementalEntriesAsync(
                    workingPackage, replacementRoot, cancellationToken).ConfigureAwait(false))
                .ToDictionary(entry => entry.Path, StringComparer.OrdinalIgnoreCase);

            // Protobuf staging creates short-lived buffers for every runtime segment. Custom
            // save is an explicit, infrequent lifecycle boundary; reclaim those buffers before
            // opening the source and destination ZIP streams so the two phases cannot overlap.
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();

            ProviderManifest sourceManifest;
            await using (var sourceFile = new FileStream(
                             source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            using (var sourceArchive = new ZipArchive(sourceFile, ZipArchiveMode.Read, leaveOpen: true))
            {
                var manifestEntry = sourceArchive.Entries.SingleOrDefault(entry =>
                    entry.FullName.Equals(ManifestEntryPath, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException("The source package has no manifest.pb entry.");
                await using var manifestStream = manifestEntry.Open();
                sourceManifest = PackageSerialization.Deserialize<ProviderManifest>(manifestStream);
                if (sourceManifest.SchemaVersion != ProviderManifest.CurrentSchemaVersion)
                    throw new UnsupportedPackageSchemaException(
                        sourceManifest.SchemaVersion, ProviderManifest.CurrentSchemaVersion);
                VerifySourceInventory(sourceArchive, sourceManifest);
            }

            var preserved = sourceManifest.Sections
                .Where(descriptor => !replacements.ContainsKey(descriptor.EntryPath))
                .Select(PackageSerialization.Clone)
                .ToList();
            var replacementDescriptors = replacements.Values.Select(entry => new PackageSectionDescriptor
                {
                    Name = entry.Name,
                    EntryPath = entry.Path,
                    Sha256 = entry.Sha256,
                    RecordCount = entry.RecordCount,
                    UncompressedLength = entry.Length
                })
                .ToList();
            workingPackage.Manifest.Sections = preserved.Concat(replacementDescriptors)
                .OrderBy(section => section.EntryPath, StringComparer.Ordinal)
                .ToList();

            await using (var sourceFile = new FileStream(
                             source, FileMode.Open, FileAccess.Read, FileShare.Read, 131072,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            using (var sourceArchive = new ZipArchive(sourceFile, ZipArchiveMode.Read, leaveOpen: true))
            await using (var destinationFile = new FileStream(
                             temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            using (var destinationArchive = new ZipArchive(destinationFile, ZipArchiveMode.Create, leaveOpen: true))
            {
                await WriteEntryAsync(
                    destinationArchive,
                    ManifestEntryPath,
                    PackageSerialization.Serialize(workingPackage.Manifest),
                    cancellationToken).ConfigureAwait(false);

                var entries = sourceArchive.Entries.ToDictionary(
                    entry => entry.FullName, StringComparer.OrdinalIgnoreCase);
                foreach (var descriptor in preserved.OrderBy(item => item.EntryPath, StringComparer.Ordinal))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!entries.TryGetValue(descriptor.EntryPath, out var sourceEntry))
                        throw new InvalidDataException($"Source section '{descriptor.EntryPath}' is missing.");
                    await CopyVerifiedEntryAsync(
                        sourceEntry, descriptor, destinationArchive, cancellationToken).ConfigureAwait(false);
                }
                foreach (var entry in replacements.Values.OrderBy(item => item.Path, StringComparer.Ordinal))
                    await WriteStagedEntryAsync(destinationArchive, entry, cancellationToken).ConfigureAwait(false);
            }

            // Canonical entries were hash-verified while copying and replacements while staging.
            // The caller now performs isolated segmented hydration and a complete fingerprint
            // check, so reloading the local edit snapshot here would only duplicate it in memory.
            File.Move(temporaryPath, destinationPath, overwrite: true);
            await using var resultStream = File.OpenRead(destinationPath);
            var hash = await PackageSerialization.Sha256Async(resultStream, cancellationToken).ConfigureAwait(false);
            return new PackageWriteResult(destinationPath, hash, resultStream.Length, workingPackage.Manifest);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            if (Directory.Exists(replacementRoot)) Directory.Delete(replacementRoot, recursive: true);
        }
    }

    private static async Task<List<StagedPackageEntry>> StageSupplementalEntriesAsync(
        ProviderPackage package,
        string stagingRoot,
        CancellationToken cancellationToken)
    {
        var entries = new List<StagedPackageEntry>();
        var ordinal = 0;

        async Task AddAsync<T>(string name, string path, T value, int recordCount)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stagedPath = Path.Combine(stagingRoot, $"{ordinal++:D3}.pb");
            await using (var output = new FileStream(
                             stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                PackageSerialization.Serialize(output, value);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            await using var input = new FileStream(
                stagedPath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var hash = await PackageSerialization.Sha256Async(input, cancellationToken).ConfigureAwait(false);
            entries.Add(new StagedPackageEntry(name, path, stagedPath, recordCount, input.Length, hash));
        }

        var presentation = new PackagePresentationSection
        {
            Projections = package.Projections,
            Aliases = package.Aliases
        };
        await AddAsync("Presentation", PresentationEntryPath, presentation,
            presentation.Projections.Count + presentation.Aliases.Count).ConfigureAwait(false);
        await AddAsync("Progression", ProgressionEntryPath, package.Progression,
            package.Progression.CharacterLevels.Count + package.Progression.PowerOwnedLevels.Count +
            package.Progression.FixedPowerSlotGrants.Count).ConfigureAwait(false);
        await AddAsync("StaticPlanner", StaticPlannerEntryPath, package.StaticPlannerProfile,
            package.StaticPlannerProfile.RelativeLevelToHitCurve.Count).ConfigureAwait(false);
        await AddAsync("PlannerState", PlannerStateEntryPath, package.PlannerState,
            package.PlannerState.Families.Count + package.PlannerState.Controls.Count +
            package.PlannerState.Powers.Count +
            package.PlannerState.Families.Sum(family => family.Resolutions.Count)).ConfigureAwait(false);
        await AddAsync("PlannerInputs", PlannerInputsEntryPath, package.PlannerInputs,
            package.PlannerInputs.Powers.Count).ConfigureAwait(false);
        await AddAsync("ProviderRuntime", RuntimeParametersEntryPath, package.RuntimeParameters,
            package.RuntimeParameters.Blocks.Count).ConfigureAwait(false);
        await AddAsync("EnhancementCatalog", EnhancementCatalogEntryPath, package.EnhancementCatalog,
            package.EnhancementCatalog.RecordCount).ConfigureAwait(false);
        await AddAsync("LegacyCompatibility", LegacyCompatibilityEntryPath, package.LegacyCompatibility,
            package.LegacyCompatibility.Entries.Count).ConfigureAwait(false);
        if (package.LocalEdits.HasContent)
            await AddAsync("LocalDatabaseEdits", LocalDatabaseEditsEntryPath, package.LocalEdits,
                package.LocalEdits.Records.Count).ConfigureAwait(false);

        if (package.Runtime.HasContent)
        {
            var runtimeHeader = package.Runtime.CreateHeader();
            await AddAsync("MidsRuntime", RuntimeSnapshotEntryPath, runtimeHeader,
                runtimeHeader.MetadataRecords.Count).ConfigureAwait(false);
            foreach (var kind in RuntimeSnapshotRecordKinds)
            {
                var segment = new LocalDatabaseEditSection
                {
                    Records = package.Runtime.Snapshot.Records
                        .Where(record => record.Kind == kind)
                        .OrderBy(record => record.Key, DataKeyComparer.Instance)
                        .ToList()
                };
                await AddAsync($"MidsRuntime:{kind}", RuntimeSnapshotSegmentPath(kind), segment,
                    segment.Records.Count).ConfigureAwait(false);
                segment.Records.Clear();
            }
        }

        return entries;
    }

    private static async Task WriteStagedEntryAsync(
        ZipArchive archive,
        StagedPackageEntry staged,
        CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(staged.Path, CompressionLevel.SmallestSize);
        entry.LastWriteTime = ZipEpoch;
        await using var input = new FileStream(
            staged.TemporaryPath, FileMode.Open, FileAccess.Read, FileShare.Read, 131072,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var output = entry.Open();
        await input.CopyToAsync(output, 131072, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Rewrites only the package manifest while preserving every existing
    /// provider-data section byte-for-byte. This is used to promote a current
    /// development package to official release identity without
    /// rebuilding or reserializing its content.
    /// </summary>
    public async Task<PackageWriteResult> PromoteIdentityAtomicAsync(
        string sourcePath,
        string destinationPath,
        ProviderManifest promotedManifest,
        IProviderPackageRuntimeVerifier runtimeVerifier,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(promotedManifest);
        ArgumentNullException.ThrowIfNull(runtimeVerifier);

        var source = Path.GetFullPath(sourcePath);
        if (!File.Exists(source)) throw new FileNotFoundException("The source provider package does not exist.", source);
        var sourcePackage = await new ProviderPackageReader().ReadAsync(source, cancellationToken).ConfigureAwait(false);
        if (!SectionDescriptorsEqual(sourcePackage.Manifest.Sections, promotedManifest.Sections))
            throw new InvalidDataException("The promoted manifest does not describe the exact source package sections.");
        if (promotedManifest.DevelopmentPackage)
            throw new InvalidDataException("An official package manifest cannot retain unsigned-development identity.");

        var manifest = PackageSerialization.Clone(promotedManifest);
        ClearSignature(manifest);

        var directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath))
                        ?? throw new InvalidOperationException("The package destination has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(destinationPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await CopyArchiveWithManifestAsync(source, temporaryPath, manifest, cancellationToken).ConfigureAwait(false);
            var verified = await new ProviderPackageReader().ReadAsync(temporaryPath, cancellationToken).ConfigureAwait(false);
            if (!SectionDescriptorsEqual(sourcePackage.Manifest.Sections, verified.Manifest.Sections))
                throw new InvalidDataException("Release promotion changed one or more provider-data section descriptors.");

            string hashBeforeRuntime;
            await using (var hashStream = File.OpenRead(temporaryPath))
                hashBeforeRuntime = await PackageSerialization.Sha256Async(hashStream, cancellationToken).ConfigureAwait(false);
            var runtime = await runtimeVerifier.VerifyAsync(temporaryPath, cancellationToken).ConfigureAwait(false)
                          ?? throw new InvalidDataException("The strict Mids runtime verifier returned no result.");
            if (!runtime.IsValid || runtime.Diagnostics.Any(item => item.Severity == DiagnosticSeverity.Error))
            {
                var messages = runtime.Diagnostics.Count == 0
                    ? "No diagnostic details were returned."
                    : string.Join("; ", runtime.Diagnostics.Select(item => $"{item.Code}: {item.Message}"));
                throw new InvalidDataException($"Strict Mids runtime verification failed: {messages}");
            }
            string hashAfterRuntime;
            await using (var hashStream = File.OpenRead(temporaryPath))
                hashAfterRuntime = await PackageSerialization.Sha256Async(hashStream, cancellationToken).ConfigureAwait(false);
            if (!hashBeforeRuntime.Equals(hashAfterRuntime, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The strict Mids runtime verifier modified the promoted package.");

            File.Move(temporaryPath, destinationPath, overwrite: true);
            return new PackageWriteResult(destinationPath, hashAfterRuntime, new FileInfo(destinationPath).Length, manifest)
            {
                RuntimeVerification = runtime
            };
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private static async Task WriteAsync(
        ProviderPackage package,
        string path,
        CancellationToken cancellationToken)
    {
        var entries = BuildEntries(package);
        package.Manifest.Sections = entries
            .Select(e => new PackageSectionDescriptor
            {
                Name = e.Name,
                EntryPath = e.Path,
                Sha256 = PackageSerialization.Sha256(e.Content),
                RecordCount = e.RecordCount,
                UncompressedLength = e.Content.LongLength
            })
            .OrderBy(s => s.EntryPath, StringComparer.Ordinal)
            .ToList();

        var manifestBytes = PackageSerialization.Serialize(package.Manifest);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true);

        await WriteEntryAsync(archive, ManifestEntryPath, manifestBytes, cancellationToken).ConfigureAwait(false);
        foreach (var entry in entries.OrderBy(e => e.Path, StringComparer.Ordinal))
        {
            await WriteEntryAsync(archive, entry.Path, entry.Content, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task CopyArchiveWithManifestAsync(
        string sourcePath,
        string destinationPath,
        ProviderManifest manifest,
        CancellationToken cancellationToken)
    {
        await using var sourceFile = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var sourceArchive = new ZipArchive(sourceFile, ZipArchiveMode.Read, leaveOpen: true);
        await using var destinationFile = new FileStream(
            destinationPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            131072,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var destinationArchive = new ZipArchive(destinationFile, ZipArchiveMode.Create, leaveOpen: true);

        await WriteEntryAsync(
            destinationArchive,
            ManifestEntryPath,
            PackageSerialization.Serialize(manifest),
            cancellationToken).ConfigureAwait(false);
        foreach (var entry in sourceArchive.Entries
                     .Where(item => !item.FullName.Equals(ManifestEntryPath, StringComparison.Ordinal))
                     .OrderBy(item => item.FullName, StringComparer.Ordinal))
        {
            await using var entryStream = entry.Open();
            using var buffer = new MemoryStream(checked((int)entry.Length));
            await entryStream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            await WriteEntryAsync(destinationArchive, entry.FullName, buffer.ToArray(), cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool SectionDescriptorsEqual(
        IReadOnlyList<PackageSectionDescriptor> left,
        IReadOnlyList<PackageSectionDescriptor> right) =>
        left.OrderBy(item => item.EntryPath, StringComparer.Ordinal).SequenceEqual(
            right.OrderBy(item => item.EntryPath, StringComparer.Ordinal),
            PackageSectionDescriptorComparer.Instance);

    private static List<PackageEntry> BuildEntries(ProviderPackage package)
    {
        var entries = new List<PackageEntry>();
        foreach (var group in package.Records.Where(r => r.Kind != RecordKind.Progression).GroupBy(r => r.Kind).OrderBy(g => g.Key))
        {
            var section = new PackageRecordSection
            {
                Kind = group.Key,
                Records = group.OrderBy(r => r.Key, DataKeyComparer.Instance).ToList()
            };
            var path = $"sections/{group.Key.ToString().ToLowerInvariant()}.pb";
            entries.Add(new PackageEntry(group.Key.ToString(), path, PackageSerialization.Serialize(section), section.Records.Count));
        }

        entries.AddRange(BuildSupplementalEntries(package));

        var assetPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in package.Assets.OrderBy(a => a.Path, StringComparer.Ordinal))
        {
            var normalizedPath = NormalizeAssetPath(asset.Path);
            if (!assetPaths.Add(normalizedPath))
            {
                throw new InvalidDataException($"Asset path '{asset.Path}' collides with another normalized package asset path.");
            }
            entries.Add(new PackageEntry($"Asset:{normalizedPath}", $"assets/{normalizedPath}", asset.Content, 1));
        }

        var duplicateEntry = entries
            .GroupBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateEntry is not null)
        {
            throw new InvalidDataException($"Package entry path '{duplicateEntry.Key}' is duplicated after normalization.");
        }

        return entries;
    }

    private static List<PackageEntry> BuildSupplementalEntries(ProviderPackage package)
    {
        var entries = new List<PackageEntry>();
        var presentation = new PackagePresentationSection
        {
            Projections = package.Projections,
            Aliases = package.Aliases
        };
        entries.Add(new PackageEntry("Presentation", PresentationEntryPath, PackageSerialization.Serialize(presentation), presentation.Projections.Count + presentation.Aliases.Count));
        entries.Add(new PackageEntry(
            "Progression",
            ProgressionEntryPath,
            PackageSerialization.Serialize(package.Progression),
            package.Progression.CharacterLevels.Count + package.Progression.PowerOwnedLevels.Count + package.Progression.FixedPowerSlotGrants.Count));
        entries.Add(new PackageEntry(
            "StaticPlanner",
            StaticPlannerEntryPath,
            PackageSerialization.Serialize(package.StaticPlannerProfile),
            package.StaticPlannerProfile.RelativeLevelToHitCurve.Count));
        entries.Add(new PackageEntry(
            "PlannerState",
            PlannerStateEntryPath,
            PackageSerialization.Serialize(package.PlannerState),
            package.PlannerState.Families.Count +
            package.PlannerState.Controls.Count +
            package.PlannerState.Powers.Count +
            package.PlannerState.Families.Sum(family => family.Resolutions.Count)));
        entries.Add(new PackageEntry(
            "PlannerInputs", PlannerInputsEntryPath,
            PackageSerialization.Serialize(package.PlannerInputs), package.PlannerInputs.Powers.Count));
        entries.Add(new PackageEntry(
            "ProviderRuntime",
            RuntimeParametersEntryPath,
            PackageSerialization.Serialize(package.RuntimeParameters),
            package.RuntimeParameters.Blocks.Count));
        entries.Add(new PackageEntry(
            "EnhancementCatalog",
            EnhancementCatalogEntryPath,
            PackageSerialization.Serialize(package.EnhancementCatalog),
            package.EnhancementCatalog.RecordCount));
        entries.Add(new PackageEntry(
            "LegacyCompatibility",
            LegacyCompatibilityEntryPath,
            PackageSerialization.Serialize(package.LegacyCompatibility),
            package.LegacyCompatibility.Entries.Count));
        if (package.LocalEdits.HasContent)
        {
            entries.Add(new PackageEntry(
                "LocalDatabaseEdits",
                LocalDatabaseEditsEntryPath,
                PackageSerialization.Serialize(package.LocalEdits),
                package.LocalEdits.Records.Count));
        }
        if (package.Runtime.HasContent)
        {
            // Do not clone the complete typed snapshot just to remove its records. A real
            // provider snapshot contains tens of thousands of payloads, so that transient
            // duplicate defeated the bounded-memory save path. The header deliberately
            // shares already-canonical immutable values while omitting record payloads.
            var runtimeHeader = package.Runtime.CreateHeader();
            entries.Add(new PackageEntry(
                "MidsRuntime",
                RuntimeSnapshotEntryPath,
                PackageSerialization.Serialize(runtimeHeader),
                runtimeHeader.MetadataRecords.Count));
            foreach (var kind in RuntimeSnapshotRecordKinds)
            {
                var segment = new LocalDatabaseEditSection
                {
                    Records = package.Runtime.Snapshot.Records
                        .Where(record => record.Kind == kind)
                        .OrderBy(record => record.Key, DataKeyComparer.Instance)
                        .ToList()
                };
                entries.Add(new PackageEntry(
                    $"MidsRuntime:{kind}",
                    RuntimeSnapshotSegmentPath(kind),
                    PackageSerialization.Serialize(segment),
                    segment.Records.Count));
            }
        }

        return entries;
    }

    internal static string RuntimeSnapshotSegmentPath(RecordKind kind) =>
        $"{RuntimeSnapshotSegmentPrefix}{kind.ToString().ToLowerInvariant()}.pb";

    internal static bool TryGetRuntimeSnapshotSegmentKind(string path, out RecordKind kind)
    {
        kind = RecordKind.Unknown;
        if (!path.StartsWith(RuntimeSnapshotSegmentPrefix, StringComparison.Ordinal) ||
            !path.EndsWith(".pb", StringComparison.Ordinal))
            return false;
        var name = path[RuntimeSnapshotSegmentPrefix.Length..^3];
        return Enum.TryParse(name, true, out kind) && RuntimeSnapshotRecordKinds.Contains(kind);
    }

    private static void VerifySourceInventory(ZipArchive archive, ProviderManifest manifest)
    {
        var actual = archive.Entries.Select(entry => entry.FullName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var expected = manifest.Sections.Select(section => section.EntryPath)
            .Append(ManifestEntryPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!actual.SetEquals(expected) || manifest.Sections
                .GroupBy(section => section.EntryPath, StringComparer.OrdinalIgnoreCase)
                .Any(group => group.Count() != 1))
            throw new InvalidDataException("The source package inventory does not match its manifest.");
    }

    private static async Task CopyVerifiedEntryAsync(
        ZipArchiveEntry source,
        PackageSectionDescriptor descriptor,
        ZipArchive destination,
        CancellationToken cancellationToken)
    {
        if (source.Length != descriptor.UncompressedLength)
            throw new InvalidDataException($"Source section '{descriptor.EntryPath}' does not match its declared length.");
        var target = destination.CreateEntry(descriptor.EntryPath, CompressionLevel.SmallestSize);
        target.LastWriteTime = ZipEpoch;
        await using var input = source.Open();
        await using var output = target.Open();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        const int bufferLength = 131072;
        var buffer = ArrayPool<byte>.Shared.Rent(bufferLength);
        try
        {
            long length = 0;
            while (true)
            {
                var read = await input.ReadAsync(buffer.AsMemory(0, bufferLength), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0) break;
                length += read;
                if (length > descriptor.UncompressedLength)
                    throw new InvalidDataException(
                        $"Source section '{descriptor.EntryPath}' expanded beyond its declared length.");
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }
            var actualHash = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (length != descriptor.UncompressedLength ||
                !actualHash.Equals(descriptor.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(
                    $"Source section '{descriptor.EntryPath}' failed its declared hash check.");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task WriteEntryAsync(ZipArchive archive, string path, byte[] bytes, CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.SmallestSize);
        entry.LastWriteTime = ZipEpoch;
        await using var stream = entry.Open();
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    internal static string NormalizeAssetPath(string path)
    {
        var value = path.Replace('\\', '/').TrimStart('/');
        if (string.IsNullOrWhiteSpace(value) || value.Split('/').Any(segment =>
                segment is ".." or "." or "" || segment.IndexOfAny([':', '\0']) >= 0))
        {
            throw new InvalidDataException($"Asset path '{path}' is invalid.");
        }

        return value;
    }

    private static void Canonicalize(ProviderPackage package)
    {
        foreach (var record in package.Records)
        {
            record.Canonicalize();
        }

        package.Records = package.Records.OrderBy(r => r.Kind).ThenBy(r => r.Key, DataKeyComparer.Instance).ToList();
        foreach (var projection in package.Projections)
        {
            projection.Canonicalize();
        }
        package.Projections = package.Projections.OrderBy(p => p.ProjectionKey, DataKeyComparer.Instance).ToList();
        foreach (var alias in package.Aliases)
        {
            alias.SourceKey = DataKey.Parse(alias.SourceKey).Value;
            alias.TargetKey = DataKey.Parse(alias.TargetKey).Value;
        }
        package.Aliases = package.Aliases
            .OrderBy(a => a.SourceProvider)
            .ThenBy(a => a.SourceKey, DataKeyComparer.Instance)
            .ThenBy(a => a.TargetProvider)
            .ToList();
        package.Progression.Canonicalize();
        package.StaticPlannerProfile.Canonicalize();
        package.PlannerState.Canonicalize();
        package.PlannerInputs.Canonicalize();
        package.EnhancementCatalog.Canonicalize();
        package.RuntimeParameters.Canonicalize();
        package.LegacyCompatibility.Canonicalize();
        package.LocalEdits.Canonicalize();
        package.Runtime.Canonicalize();
        CanonicalizeManifest(package.Manifest);
    }

    private static void CanonicalizeDerived(ProviderPackage package)
    {
        foreach (var record in package.Records)
            record.Canonicalize();
        package.Records = package.Records
            .OrderBy(record => record.Kind)
            .ThenBy(record => record.Key, DataKeyComparer.Instance)
            .ToList();
        foreach (var projection in package.Projections)
            projection.Canonicalize();
        package.Projections = package.Projections
            .OrderBy(projection => projection.ProjectionKey, DataKeyComparer.Instance)
            .ToList();
        package.LocalEdits.Canonicalize();
        package.PlannerInputs.Canonicalize();
        package.Runtime.Canonicalize();
        CanonicalizeManifest(package.Manifest);
    }

    private static void CanonicalizeManifest(ProviderManifest manifest)
    {
        // A build time is publication metadata, not provider data. Keeping it out of the
        // package makes identical source/catalog/rule inputs byte reproducible.
        manifest.BuildTimestampUtc = string.Empty;
        manifest.DatabaseIdentity.DatabaseDate = manifest.DatabaseIdentity.DatabaseDate.Trim();
        manifest.CatalogSha256 = manifest.CatalogSha256.ToLowerInvariant();
        manifest.RulesSha256 = manifest.RulesSha256.ToLowerInvariant();
        manifest.InputDigestSha256 = manifest.InputDigestSha256.ToLowerInvariant();
        manifest.LocalDatabase.BasePackageSha256 = manifest.LocalDatabase.BasePackageSha256.ToLowerInvariant();
        manifest.Statistics = manifest.Statistics.OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
    }

    private static void ClearSignature(ProviderManifest manifest)
    {
        manifest.PublicKeyId = string.Empty;
        manifest.SignatureAlgorithm = string.Empty;
        manifest.Signature = [];
    }

    private sealed record PackageEntry(string Name, string Path, byte[] Content, int RecordCount);

    private sealed record StagedPackageEntry(
        string Name,
        string Path,
        string TemporaryPath,
        int RecordCount,
        long Length,
        string Sha256);

    private sealed class PackageSectionDescriptorComparer : IEqualityComparer<PackageSectionDescriptor>
    {
        public static PackageSectionDescriptorComparer Instance { get; } = new();

        public bool Equals(PackageSectionDescriptor? x, PackageSectionDescriptor? y) =>
            ReferenceEquals(x, y) || x is not null && y is not null &&
            x.Name.Equals(y.Name, StringComparison.Ordinal) &&
            x.EntryPath.Equals(y.EntryPath, StringComparison.Ordinal) &&
            x.Sha256.Equals(y.Sha256, StringComparison.OrdinalIgnoreCase) &&
            x.RecordCount == y.RecordCount &&
            x.UncompressedLength == y.UncompressedLength;

        public int GetHashCode(PackageSectionDescriptor obj) =>
            HashCode.Combine(
                StringComparer.Ordinal.GetHashCode(obj.Name),
                StringComparer.Ordinal.GetHashCode(obj.EntryPath),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Sha256),
                obj.RecordCount,
                obj.UncompressedLength);
    }
}
