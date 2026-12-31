using System.IO.Compression;

namespace MidsReborn.Data;

public sealed class ProviderPackageReader
{
    // Omni exports can include several thousand provider images in addition to
    // the data sections. Keep a finite archive cap while allowing future icons.
    internal const int MaximumArchiveEntries = 16384;
    internal const long MaximumEntryLength = 512L * 1024 * 1024;
    internal const long MaximumTotalUncompressedLength = 2L * 1024 * 1024 * 1024;
    private const long MaximumManifestLength = 16L * 1024 * 1024;

    public ProviderManifest ReadManifest(string path)
    {
        var manifest = ReadManifestCore(path);
        if (manifest.SchemaVersion != ProviderManifest.CurrentSchemaVersion)
        {
            throw new UnsupportedPackageSchemaException(manifest.SchemaVersion, ProviderManifest.CurrentSchemaVersion);
        }
        return manifest;
    }

    /// <summary>
    /// Reads manifest metadata for discovery without using an expected schema mismatch as control
    /// flow. Only packages compatible with this executable are returned.
    /// </summary>
    public bool TryReadManifest(string path, out ProviderManifest manifest, out string failureReason)
    {
        if (!TryReadManifestForInspection(path, out var candidate, out failureReason))
        {
            manifest = new ProviderManifest();
            return false;
        }

        if (candidate.SchemaVersion != ProviderManifest.CurrentSchemaVersion)
        {
            manifest = new ProviderManifest();
            failureReason =
                $"Package schema {candidate.SchemaVersion} is not supported by schema {ProviderManifest.CurrentSchemaVersion}. " +
                "Rebuild the provider database with the current Database Builder.";
            return false;
        }

        manifest = candidate;
        return true;
    }

    /// <summary>
    /// Reads only the manifest for backup and conflict reporting. A successful inspection does
    /// not mean the package can be loaded or migrated into the current runtime.
    /// </summary>
    public bool TryReadManifestForInspection(string path, out ProviderManifest manifest, out string failureReason)
    {
        manifest = new ProviderManifest();
        failureReason = string.Empty;
        try
        {
            manifest = ReadManifestCore(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or
                                          InvalidDataException or
                                          UnauthorizedAccessException or
                                          ArgumentException or
                                          NotSupportedException)
        {
            failureReason = exception.Message;
            return false;
        }
    }

    private static ProviderManifest ReadManifestCore(string path)
    {
        using var stream = File.OpenRead(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
        ValidateArchiveEntries(archive);
        var entries = archive.Entries
            .Where(entry => entry.FullName.Equals(ProviderPackageWriter.ManifestEntryPath, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (entries.Length != 1 || entries[0].Length > MaximumManifestLength)
        {
            throw new InvalidDataException("The package must contain exactly one valid manifest.pb entry.");
        }

        using var manifestStream = entries[0].Open();
        return PackageSerialization.Deserialize<ProviderManifest>(manifestStream);
    }

    public async Task<ProviderPackage> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await ReadAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies the complete package inventory and every section digest without
    /// constructing the runtime catalog. The updater calls this before replacing any files;
    /// download authorization is supplied by the signed update manifest.
    /// </summary>
    public async Task<ProviderManifest> VerifyArchiveIntegrityAsync(
        string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        ValidateArchiveEntries(archive);
        var manifestEntry = archive.Entries.SingleOrDefault(entry =>
            entry.FullName.Equals(ProviderPackageWriter.ManifestEntryPath, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("The package must contain exactly one manifest.pb entry.");
        var manifestBytes = await ReadEntryAsync(manifestEntry, MaximumManifestLength, cancellationToken)
            .ConfigureAwait(false);
        ProviderManifest manifest;
        using (var manifestStream = new MemoryStream(manifestBytes, writable: false))
            manifest = PackageSerialization.Deserialize<ProviderManifest>(manifestStream);
        if (manifest.SchemaVersion != ProviderManifest.CurrentSchemaVersion)
            throw new UnsupportedPackageSchemaException(manifest.SchemaVersion, ProviderManifest.CurrentSchemaVersion);
        ValidateManifestInventory(archive, manifest);

        foreach (var descriptor in manifest.Sections)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = archive.Entries.Single(candidate =>
                candidate.FullName.Equals(descriptor.EntryPath, StringComparison.OrdinalIgnoreCase));
            _ = await ReadVerifiedEntryAsync(entry, descriptor, cancellationToken).ConfigureAwait(false);
        }

        return manifest;
    }

    /// <summary>
    /// Inspects prior and current stable identities for a manual custom-database review.
    /// Every archive section is hash-checked. This does not validate or load an old package
    /// into the current planner, and deliberately does not relax ReadAsync.
    /// </summary>
    public async Task<ProviderPackageReviewSnapshot> ReadReviewSnapshotAsync(
        string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            131072, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        ValidateArchiveEntries(archive);
        var manifestEntry = archive.Entries.SingleOrDefault(entry =>
            entry.FullName.Equals(ProviderPackageWriter.ManifestEntryPath, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("The review package must contain one manifest.pb entry.");
        var manifestBytes = await ReadEntryAsync(manifestEntry, MaximumManifestLength, cancellationToken)
            .ConfigureAwait(false);
        ProviderManifest manifest;
        using (var manifestStream = new MemoryStream(manifestBytes, writable: false))
            manifest = PackageSerialization.Deserialize<ProviderManifest>(manifestStream);
        if (manifest.SchemaVersion is not (8 or 9 or ProviderManifest.CurrentSchemaVersion))
            throw new InvalidDataException($"Schema {manifest.SchemaVersion} cannot be inspected for custom edit review.");
        ValidateManifestInventory(archive, manifest,
            requireTypedPlannerInputs: manifest.SchemaVersion >= 9);
        if (!manifest.Sections.Any(section => section.EntryPath.Equals(
                ProviderPackageWriter.RuntimeSnapshotEntryPath, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("The review package has no typed runtime snapshot.");
        ValidateRuntimeSegmentInventory(manifest);

        var records = new Dictionary<string, ProviderPackageReviewRecord>(DataKeyComparer.Instance);
        var runtimeKeys = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var descriptor in manifest.Sections)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = archive.Entries.Single(candidate =>
                candidate.FullName.Equals(descriptor.EntryPath, StringComparison.OrdinalIgnoreCase));
            var bytes = await ReadVerifiedEntryAsync(entry, descriptor, cancellationToken).ConfigureAwait(false);
            using var sectionStream = new MemoryStream(bytes, writable: false);
            if (IsCanonicalRecordSection(descriptor.EntryPath))
            {
                var section = PackageSerialization.Deserialize<PackageRecordSection>(sectionStream);
                var expected = $"sections/{section.Kind.ToString().ToLowerInvariant()}.pb";
                if (section.Kind is RecordKind.Unknown or RecordKind.Progression ||
                    !descriptor.EntryPath.Equals(expected, StringComparison.Ordinal) ||
                    !descriptor.Name.Equals(section.Kind.ToString(), StringComparison.Ordinal) ||
                    descriptor.RecordCount != section.Records.Count)
                    throw new InvalidDataException($"Review record section '{descriptor.EntryPath}' has an invalid identity.");
                foreach (var record in section.Records)
                {
                    var references = new List<string>(record.References.Count);
                    foreach (var reference in record.References)
                    {
                        if (!DataKey.TryParse(reference.TargetKey, out var target))
                            throw new InvalidDataException($"Review record '{record.Key}' has an invalid source reference.");
                        references.Add(target.Value);
                    }
                    if (record.Kind != section.Kind || !DataKey.TryParse(record.Key, out var key) ||
                        !records.TryAdd(key.Value, new ProviderPackageReviewRecord(
                            record.Kind, key.Value, record.SourceHash, string.Empty, false)
                            { SourceReferences = references }))
                        throw new InvalidDataException($"Review record '{record.Key}' has a missing, wrong, or duplicate identity.");
                }
            }
            else if (ProviderPackageWriter.TryGetRuntimeSnapshotSegmentKind(descriptor.EntryPath, out var kind))
            {
                var segment = PackageSerialization.Deserialize<LocalDatabaseEditSection>(sectionStream);
                if (segment.Records.Count != descriptor.RecordCount)
                    throw new InvalidDataException($"Review runtime section '{descriptor.EntryPath}' has the wrong record count.");
                foreach (var record in segment.Records)
                {
                    if (record.Kind != kind || !DataKey.TryParse(record.Key, out var key) ||
                        !runtimeKeys.Add(key.Value))
                        throw new InvalidDataException($"Review runtime record '{record.Key}' has a missing, wrong, or duplicate identity.");
                    records.TryGetValue(key.Value, out var source);
                    if (source is not null && source.Kind != kind)
                        throw new InvalidDataException($"Review runtime record '{record.Key}' conflicts with its source kind.");
                    records[key.Value] = new ProviderPackageReviewRecord(kind, key.Value,
                        source?.SourceHash ?? string.Empty,
                        ReviewRuntimeFingerprint(record),
                        record.LocalAddition)
                        { SourceReferences = source?.SourceReferences ?? [] };
                }
            }
        }
        if (runtimeKeys.Count == 0)
            throw new InvalidDataException("The review package has no typed runtime records to compare.");
        return new ProviderPackageReviewSnapshot(manifest, records);
    }

    private static string ReviewRuntimeFingerprint(LocalDatabaseRecordEdit record)
    {
        byte[] payload;
        if (record.PayloadCompressed)
        {
            if (record.PayloadUncompressedLength is <= 0 or > 64 * 1024 * 1024)
                throw new InvalidDataException($"Review runtime record '{record.Key}' has an invalid expanded length.");
            payload = new byte[record.PayloadUncompressedLength];
            if (!BrotliDecoder.TryDecompress(record.Payload, payload, out var written) ||
                written != payload.Length)
                throw new InvalidDataException($"Review runtime record '{record.Key}' has invalid compressed data.");
        }
        else payload = record.Payload;
        var payloadHash = PackageSerialization.Sha256(payload);
        var identity = System.Text.Encoding.UTF8.GetBytes(
            $"{record.Kind}|{record.LocalAddition}|{record.PlacementKey}|{payloadHash}");
        return PackageSerialization.Sha256(identity);
    }

    /// <summary>
    /// Reads only the bounded contracts required by the running planner. Canonical provider
    /// records and package asset bytes deliberately remain in the archive for Builder/editor
    /// workflows and on-demand asset extraction.
    /// </summary>
    public async Task<ProviderPackage> ReadRuntimeAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        ValidateArchiveEntries(archive);

        var manifestEntries = archive.Entries
            .Where(entry => entry.FullName.Equals(ProviderPackageWriter.ManifestEntryPath, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (manifestEntries.Length != 1)
            throw new InvalidDataException("The package must contain exactly one manifest.pb entry.");
        var manifestBytes = await ReadEntryAsync(manifestEntries[0], MaximumManifestLength, cancellationToken)
            .ConfigureAwait(false);
        ProviderManifest manifest;
        using (var manifestStream = new MemoryStream(manifestBytes, writable: false))
            manifest = PackageSerialization.Deserialize<ProviderManifest>(manifestStream);
        if (manifest.SchemaVersion != ProviderManifest.CurrentSchemaVersion)
            throw new UnsupportedPackageSchemaException(manifest.SchemaVersion, ProviderManifest.CurrentSchemaVersion);
        ValidateManifestInventory(archive, manifest);

        var package = new ProviderPackage
        {
            Manifest = manifest,
            EnhancementCatalog = new EnhancementCatalogSection { ContractVersion = 0 }
        };
        foreach (var descriptor in manifest.Sections.OrderBy(section => section.EntryPath, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (descriptor.EntryPath.StartsWith("assets/", StringComparison.Ordinal) ||
                IsCanonicalRecordSection(descriptor.EntryPath) ||
                ProviderPackageWriter.TryGetRuntimeSnapshotSegmentKind(descriptor.EntryPath, out _))
                continue;

            var entry = archive.Entries.Single(candidate =>
                candidate.FullName.Equals(descriptor.EntryPath, StringComparison.OrdinalIgnoreCase));
            var bytes = await ReadVerifiedEntryAsync(entry, descriptor, cancellationToken).ConfigureAwait(false);
            using var sectionStream = new MemoryStream(bytes, writable: false);
            switch (descriptor.EntryPath)
            {
                case ProviderPackageWriter.PresentationEntryPath:
                {
                    RequireDescriptor(descriptor, "Presentation");
                    var presentation = PackageSerialization.Deserialize<PackagePresentationSection>(sectionStream);
                    VerifyRecordCount(descriptor, presentation.Projections.Count + presentation.Aliases.Count);
                    package.Projections = presentation.Projections;
                    package.Aliases = presentation.Aliases;
                    break;
                }
                case ProviderPackageWriter.ProgressionEntryPath:
                    RequireDescriptor(descriptor, "Progression");
                    package.Progression = PackageSerialization.Deserialize<ProviderProgressionSection>(sectionStream);
                    break;
                case ProviderPackageWriter.StaticPlannerEntryPath:
                    RequireDescriptor(descriptor, "StaticPlanner");
                    package.StaticPlannerProfile = PackageSerialization.Deserialize<StaticPlannerProfile>(sectionStream);
                    break;
                case ProviderPackageWriter.PlannerStateEntryPath:
                    RequireDescriptor(descriptor, "PlannerState");
                    package.PlannerState = PackageSerialization.Deserialize<PlannerStateSection>(sectionStream);
                    VerifyRecordCount(descriptor, package.PlannerState.Families.Count +
                        package.PlannerState.Controls.Count + package.PlannerState.Powers.Count +
                        package.PlannerState.Families.Sum(family => family.Resolutions.Count));
                    break;
                case ProviderPackageWriter.PlannerInputsEntryPath:
                    RequireDescriptor(descriptor, "PlannerInputs");
                    package.PlannerInputs = PackageSerialization.Deserialize<PlannerInputCatalogSection>(sectionStream);
                    VerifyRecordCount(descriptor, package.PlannerInputs.Powers.Count);
                    break;
                case ProviderPackageWriter.RuntimeParametersEntryPath:
                    RequireDescriptor(descriptor, "ProviderRuntime");
                    package.RuntimeParameters = PackageSerialization.Deserialize<ProviderRuntimeParametersSection>(sectionStream);
                    break;
                case ProviderPackageWriter.EnhancementCatalogEntryPath:
                    RequireDescriptor(descriptor, "EnhancementCatalog");
                    package.EnhancementCatalog = PackageSerialization.Deserialize<EnhancementCatalogSection>(sectionStream);
                    break;
                case ProviderPackageWriter.LegacyCompatibilityEntryPath:
                    RequireDescriptor(descriptor, "LegacyCompatibility");
                    package.LegacyCompatibility = PackageSerialization.Deserialize<LegacyCompatibilitySection>(sectionStream);
                    break;
                case ProviderPackageWriter.LocalDatabaseEditsEntryPath:
                    RequireDescriptor(descriptor, "LocalDatabaseEdits");
                    package.LocalEdits = PackageSerialization.Deserialize<LocalDatabaseEditSection>(sectionStream);
                    break;
                case ProviderPackageWriter.RuntimeSnapshotEntryPath:
                    RequireDescriptor(descriptor, "MidsRuntime");
                    package.Runtime = PackageSerialization.Deserialize<ProviderRuntimeSection>(sectionStream);
                    VerifyRecordCount(descriptor, package.Runtime.MetadataRecords.Count);
                    break;
            }
        }

        if (!package.Runtime.HasContent)
            throw new InvalidDataException(
                $"This database does not contain the schema-{ProviderManifest.CurrentSchemaVersion} compiled runtime required by this version of Mids. Rebuild or update the database.");
        ValidateRuntimeSegmentInventory(manifest);
        package.Records = package.Runtime.MetadataRecords;
        if (package.Records.GroupBy(record => record.Key, DataKeyComparer.Instance).Any(group => group.Count() > 1))
            throw new InvalidDataException("The compiled runtime metadata contains duplicate stable keys.");
        if (package.PlannerState.Controls.Count > 0 && package.PlannerState.Powers.Count == 0)
            throw new InvalidDataException("The typed planner-state power metadata is missing; rebuild this provider package.");
        var plannerStateKeys = package.PlannerState.Powers.Select(power => power.PowerKey).ToArray();
        if (plannerStateKeys.Distinct(DataKeyComparer.Instance).Count() != plannerStateKeys.Length ||
            plannerStateKeys.Any(key => !package.Records.Any(record =>
                record.Kind == RecordKind.Power && DataKeyComparer.Instance.Equals(record.Key, key))))
            throw new InvalidDataException("The typed planner-state power metadata does not match its runtime power identities.");
        var plannerValidation = new PackageValidationResult();
        ProviderPackageValidator.ValidatePlannerInputs(package, package.CreateRecordIndex(), plannerValidation);
        if (!plannerValidation.IsValid)
            throw new InvalidDataException("Typed planner input catalog is invalid: " +
                string.Join("; ", plannerValidation.Diagnostics.Select(diagnostic => diagnostic.Message)));
        return package;
    }

    public async Task ReadRuntimeSnapshotSegmentsAsync(
        string path,
        Action<LocalDatabaseEditSection> consume,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(consume);
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.Read, 131072,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        ValidateArchiveEntries(archive);
        var manifestEntry = archive.Entries.SingleOrDefault(entry =>
            entry.FullName.Equals(ProviderPackageWriter.ManifestEntryPath, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("The package must contain exactly one manifest.pb entry.");
        var manifestBytes = await ReadEntryAsync(manifestEntry, MaximumManifestLength, cancellationToken)
            .ConfigureAwait(false);
        ProviderManifest manifest;
        using (var manifestStream = new MemoryStream(manifestBytes, writable: false))
            manifest = PackageSerialization.Deserialize<ProviderManifest>(manifestStream);
        if (manifest.SchemaVersion != ProviderManifest.CurrentSchemaVersion)
            throw new UnsupportedPackageSchemaException(manifest.SchemaVersion, ProviderManifest.CurrentSchemaVersion);
        ValidateManifestInventory(archive, manifest);
        ValidateRuntimeSegmentInventory(manifest);

        foreach (var kind in ProviderPackageWriter.RuntimeSnapshotRecordKinds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pathForKind = ProviderPackageWriter.RuntimeSnapshotSegmentPath(kind);
            var descriptor = manifest.Sections.Single(section =>
                section.EntryPath.Equals(pathForKind, StringComparison.OrdinalIgnoreCase));
            RequireDescriptor(descriptor, $"MidsRuntime:{kind}");
            var entry = archive.Entries.Single(candidate =>
                candidate.FullName.Equals(pathForKind, StringComparison.OrdinalIgnoreCase));
            var segment = await DeserializeVerifiedEntryAsync<LocalDatabaseEditSection>(
                    entry, descriptor, cancellationToken)
                .ConfigureAwait(false);
            if (!LocalDatabaseEditSection.IsSupportedRuntimeFormat(segment.FormatVersion) ||
                segment.Records.Any(record => record.Kind != kind))
                throw new InvalidDataException($"Runtime segment '{pathForKind}' has an invalid record contract.");
            VerifyRecordCount(descriptor, segment.Records.Count);
            consume(segment);
            segment.Records.Clear();
        }
    }

    public async Task<ProviderPackage> ReadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        ValidateArchiveEntries(archive);

        var manifestEntries = archive.Entries
            .Where(entry => entry.FullName.Equals(ProviderPackageWriter.ManifestEntryPath, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (manifestEntries.Length != 1)
        {
            throw new InvalidDataException("The package must contain exactly one manifest.pb entry.");
        }

        ProviderManifest manifest;
        var manifestBytes = await ReadEntryAsync(manifestEntries[0], MaximumManifestLength, cancellationToken).ConfigureAwait(false);
        using (var manifestStream = new MemoryStream(manifestBytes, writable: false))
        {
            manifest = PackageSerialization.Deserialize<ProviderManifest>(manifestStream);
        }

        if (manifest.SchemaVersion != ProviderManifest.CurrentSchemaVersion)
        {
            throw new UnsupportedPackageSchemaException(manifest.SchemaVersion, ProviderManifest.CurrentSchemaVersion);
        }

        ValidateManifestInventory(archive, manifest);
        var package = new ProviderPackage
        {
            Manifest = manifest,
            EnhancementCatalog = new EnhancementCatalogSection { ContractVersion = 0 }
        };
        var recordKinds = new HashSet<RecordKind>();
        var runtimeSegments = new List<LocalDatabaseEditSection>();
        foreach (var descriptor in manifest.Sections.OrderBy(section => section.EntryPath, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = archive.Entries.Single(candidate =>
                candidate.FullName.Equals(descriptor.EntryPath, StringComparison.OrdinalIgnoreCase));
            if (entry.Length != descriptor.UncompressedLength)
            {
                throw new InvalidDataException($"Package section '{descriptor.EntryPath}' does not match its declared length.");
            }

            var bytes = await ReadEntryAsync(entry, MaximumEntryLength, cancellationToken).ConfigureAwait(false);
            var actualHash = PackageSerialization.Sha256(bytes);
            if (!StringComparer.OrdinalIgnoreCase.Equals(actualHash, descriptor.Sha256))
            {
                throw new InvalidDataException($"Package section '{descriptor.EntryPath}' failed its SHA-256 check.");
            }

            if (descriptor.EntryPath.StartsWith("assets/", StringComparison.Ordinal))
            {
                var assetPath = descriptor.EntryPath[7..];
                if (!ProviderPackageWriter.NormalizeAssetPath(assetPath).Equals(assetPath, StringComparison.Ordinal) ||
                    !descriptor.Name.Equals($"Asset:{assetPath}", StringComparison.Ordinal) || descriptor.RecordCount != 1)
                {
                    throw new InvalidDataException($"Package asset descriptor '{descriptor.EntryPath}' is inconsistent.");
                }
                package.Assets.Add(new PackageAsset { Path = assetPath, Content = bytes });
                continue;
            }

            using var sectionStream = new MemoryStream(bytes, writable: false);
            if (descriptor.EntryPath == ProviderPackageWriter.PresentationEntryPath)
            {
                RequireDescriptor(descriptor, "Presentation");
                var presentation = PackageSerialization.Deserialize<PackagePresentationSection>(sectionStream);
                VerifyRecordCount(descriptor, presentation.Projections.Count + presentation.Aliases.Count);
                package.Projections.AddRange(presentation.Projections);
                package.Aliases.AddRange(presentation.Aliases);
                continue;
            }

            if (descriptor.EntryPath == ProviderPackageWriter.ProgressionEntryPath)
            {
                RequireDescriptor(descriptor, "Progression");
                package.Progression = PackageSerialization.Deserialize<ProviderProgressionSection>(sectionStream);
                VerifyRecordCount(descriptor, package.Progression.CharacterLevels.Count +
                    package.Progression.PowerOwnedLevels.Count + package.Progression.FixedPowerSlotGrants.Count);
                continue;
            }

            if (descriptor.EntryPath == ProviderPackageWriter.StaticPlannerEntryPath)
            {
                RequireDescriptor(descriptor, "StaticPlanner");
                package.StaticPlannerProfile = PackageSerialization.Deserialize<StaticPlannerProfile>(sectionStream);
                VerifyRecordCount(descriptor, package.StaticPlannerProfile.RelativeLevelToHitCurve.Count);
                continue;
            }

            if (descriptor.EntryPath == ProviderPackageWriter.PlannerStateEntryPath)
            {
                RequireDescriptor(descriptor, "PlannerState");
                package.PlannerState = PackageSerialization.Deserialize<PlannerStateSection>(sectionStream);
                VerifyRecordCount(descriptor,
                    package.PlannerState.Families.Count +
                    package.PlannerState.Controls.Count +
                    package.PlannerState.Powers.Count +
                    package.PlannerState.Families.Sum(family => family.Resolutions.Count));
                continue;
            }

            if (descriptor.EntryPath == ProviderPackageWriter.PlannerInputsEntryPath)
            {
                RequireDescriptor(descriptor, "PlannerInputs");
                package.PlannerInputs = PackageSerialization.Deserialize<PlannerInputCatalogSection>(sectionStream);
                VerifyRecordCount(descriptor, package.PlannerInputs.Powers.Count);
                continue;
            }


            if (descriptor.EntryPath == ProviderPackageWriter.RuntimeParametersEntryPath)
            {
                RequireDescriptor(descriptor, "ProviderRuntime");
                package.RuntimeParameters = PackageSerialization.Deserialize<ProviderRuntimeParametersSection>(sectionStream);
                VerifyRecordCount(descriptor, package.RuntimeParameters.Blocks.Count);
                continue;
            }

            if (descriptor.EntryPath == ProviderPackageWriter.EnhancementCatalogEntryPath)
            {
                RequireDescriptor(descriptor, "EnhancementCatalog");
                package.EnhancementCatalog = PackageSerialization.Deserialize<EnhancementCatalogSection>(sectionStream);
                VerifyRecordCount(descriptor, package.EnhancementCatalog.RecordCount);
                continue;
            }

            if (descriptor.EntryPath == ProviderPackageWriter.LegacyCompatibilityEntryPath)
            {
                RequireDescriptor(descriptor, "LegacyCompatibility");
                package.LegacyCompatibility = PackageSerialization.Deserialize<LegacyCompatibilitySection>(sectionStream);
                VerifyRecordCount(descriptor, package.LegacyCompatibility.Entries.Count);
                continue;
            }

            if (descriptor.EntryPath == ProviderPackageWriter.LocalDatabaseEditsEntryPath)
            {
                RequireDescriptor(descriptor, "LocalDatabaseEdits");
                package.LocalEdits = PackageSerialization.Deserialize<LocalDatabaseEditSection>(sectionStream);
                VerifyRecordCount(descriptor, package.LocalEdits.Records.Count);
                continue;
            }

            if (descriptor.EntryPath == ProviderPackageWriter.RuntimeSnapshotEntryPath)
            {
                RequireDescriptor(descriptor, "MidsRuntime");
                package.Runtime = PackageSerialization.Deserialize<ProviderRuntimeSection>(sectionStream);
                VerifyRecordCount(descriptor, package.Runtime.MetadataRecords.Count);
                continue;
            }

            if (ProviderPackageWriter.TryGetRuntimeSnapshotSegmentKind(descriptor.EntryPath, out var runtimeKind))
            {
                RequireDescriptor(descriptor, $"MidsRuntime:{runtimeKind}");
                var segment = PackageSerialization.Deserialize<LocalDatabaseEditSection>(sectionStream);
                if (!LocalDatabaseEditSection.IsSupportedRuntimeFormat(segment.FormatVersion) ||
                    segment.Records.Any(record => record.Kind != runtimeKind))
                    throw new InvalidDataException(
                        $"Runtime segment '{descriptor.EntryPath}' has an invalid record contract.");
                VerifyRecordCount(descriptor, segment.Records.Count);
                runtimeSegments.Add(segment);
                continue;
            }

            var section = PackageSerialization.Deserialize<PackageRecordSection>(sectionStream);
            if (section.Kind is RecordKind.Unknown or RecordKind.Progression || !recordKinds.Add(section.Kind))
            {
                throw new InvalidDataException($"Package record section '{descriptor.EntryPath}' has an invalid or duplicated record kind '{section.Kind}'.");
            }
            var expectedPath = $"sections/{section.Kind.ToString().ToLowerInvariant()}.pb";
            if (!descriptor.EntryPath.Equals(expectedPath, StringComparison.Ordinal) ||
                !descriptor.Name.Equals(section.Kind.ToString(), StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Package record descriptor '{descriptor.EntryPath}' does not match its serialized kind '{section.Kind}'.");
            }
            VerifyRecordCount(descriptor, section.Records.Count);
            if (section.Records.Any(record => record.Kind != section.Kind))
            {
                throw new InvalidDataException($"Package section '{descriptor.EntryPath}' contains a record of another kind.");
            }
            package.Records.AddRange(section.Records);
        }

        ValidateRuntimeSegmentInventory(manifest);
        foreach (var segment in runtimeSegments.OrderBy(segment => segment.Records.FirstOrDefault()?.Kind))
            package.Runtime.Snapshot.Records.AddRange(segment.Records);

        var validationOptions = (manifest.DevelopmentPackage
                ? PackageValidationOptions.Development
                : PackageValidationOptions.RuntimeLoad) with
            {
                RequireManifestInventory = true
            };
        var validation = ProviderPackageValidator.Validate(package, validationOptions);
        package.Diagnostics.AddRange(validation.Diagnostics);
        if (!validation.IsValid)
        {
            throw new InvalidDataException($"Package contents are invalid: {string.Join("; ", validation.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Message))}");
        }

        return package;
    }

    private static void ValidateArchiveEntries(ZipArchive archive)
    {
        if (archive.Entries.Count == 0 || archive.Entries.Count > MaximumArchiveEntries)
        {
            throw new InvalidDataException($"Package archive entry count {archive.Entries.Count} is outside the supported range.");
        }

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalLength = 0;
        foreach (var entry in archive.Entries)
        {
            if (!IsSafeEntryPath(entry.FullName) || !paths.Add(entry.FullName))
            {
                throw new InvalidDataException($"Package archive entry '{entry.FullName}' is unsafe or duplicated.");
            }
            if (entry.Length < 0 || entry.Length > MaximumEntryLength ||
                totalLength > MaximumTotalUncompressedLength - entry.Length)
            {
                throw new InvalidDataException($"Package archive entry '{entry.FullName}' exceeds package size limits.");
            }
            totalLength += entry.Length;
        }
    }

    private static void ValidateManifestInventory(
        ZipArchive archive, ProviderManifest manifest, bool requireTypedPlannerInputs = true)
    {
        if (manifest.Sections.Count == 0 || manifest.Sections.Count > MaximumArchiveEntries - 1)
        {
            throw new InvalidDataException("The package manifest has an invalid section count.");
        }

        var descriptorPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var descriptorNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long declaredLength = 0;
        foreach (var descriptor in manifest.Sections)
        {
            if (!IsSafeEntryPath(descriptor.EntryPath) ||
                descriptor.EntryPath.Equals(ProviderPackageWriter.ManifestEntryPath, StringComparison.OrdinalIgnoreCase) ||
                !descriptorPaths.Add(descriptor.EntryPath) || string.IsNullOrWhiteSpace(descriptor.Name) ||
                !descriptorNames.Add(descriptor.Name) || descriptor.RecordCount < 0 ||
                descriptor.UncompressedLength < 0 || descriptor.UncompressedLength > MaximumEntryLength ||
                declaredLength > MaximumTotalUncompressedLength - descriptor.UncompressedLength ||
                !IsSha256(descriptor.Sha256))
            {
                throw new InvalidDataException($"Package manifest descriptor '{descriptor.EntryPath}' is invalid or duplicated.");
            }
            declaredLength += descriptor.UncompressedLength;
        }
        if (requireTypedPlannerInputs && !descriptorPaths.Contains(ProviderPackageWriter.PlannerInputsEntryPath))
            throw new InvalidDataException("Schema-nine package is missing the typed planner input catalog.");

        var expectedPaths = descriptorPaths.Append(ProviderPackageWriter.ManifestEntryPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var actualPaths = archive.Entries.Select(entry => entry.FullName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!expectedPaths.SetEquals(actualPaths))
        {
            var undeclared = actualPaths.Except(expectedPaths, StringComparer.OrdinalIgnoreCase).Order().ToArray();
            var missing = expectedPaths.Except(actualPaths, StringComparer.OrdinalIgnoreCase).Order().ToArray();
            throw new InvalidDataException($"Package archive inventory differs from its manifest (undeclared: {string.Join(", ", undeclared)}; missing: {string.Join(", ", missing)})." );
        }
    }

    private static void ValidateRuntimeSegmentInventory(ProviderManifest manifest)
    {
        if (!manifest.Sections.Any(section =>
                section.EntryPath.Equals(ProviderPackageWriter.RuntimeSnapshotEntryPath, StringComparison.OrdinalIgnoreCase)))
            return;
        foreach (var kind in ProviderPackageWriter.RuntimeSnapshotRecordKinds)
        {
            var path = ProviderPackageWriter.RuntimeSnapshotSegmentPath(kind);
            if (manifest.Sections.Count(section =>
                    section.EntryPath.Equals(path, StringComparison.OrdinalIgnoreCase)) != 1)
                throw new InvalidDataException($"The compiled runtime is missing segment '{path}'.");
        }
    }

    private static async Task<byte[]> ReadEntryAsync(ZipArchiveEntry entry, long maximumLength, CancellationToken cancellationToken)
    {
        if (entry.Length < 0 || entry.Length > maximumLength || entry.Length > int.MaxValue)
        {
            throw new InvalidDataException($"Package entry '{entry.FullName}' is too large.");
        }

        await using var stream = entry.Open();
        using var memory = entry.Length > 0 ? new MemoryStream((int)entry.Length) : new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            if (memory.Length > maximumLength - read)
            {
                throw new InvalidDataException($"Package entry '{entry.FullName}' expanded beyond its supported size.");
            }
            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
        if (memory.Length != entry.Length)
        {
            throw new InvalidDataException($"Package entry '{entry.FullName}' length changed while it was read.");
        }
        return memory.ToArray();
    }

    private static async Task<byte[]> ReadVerifiedEntryAsync(
        ZipArchiveEntry entry,
        PackageSectionDescriptor descriptor,
        CancellationToken cancellationToken)
    {
        if (entry.Length != descriptor.UncompressedLength)
            throw new InvalidDataException($"Package section '{descriptor.EntryPath}' does not match its declared length.");
        var bytes = await ReadEntryAsync(entry, MaximumEntryLength, cancellationToken).ConfigureAwait(false);
        if (!StringComparer.OrdinalIgnoreCase.Equals(PackageSerialization.Sha256(bytes), descriptor.Sha256))
            throw new InvalidDataException($"Package section '{descriptor.EntryPath}' failed its SHA-256 check.");
        return bytes;
    }

    private static async Task<T> DeserializeVerifiedEntryAsync<T>(
        ZipArchiveEntry entry,
        PackageSectionDescriptor descriptor,
        CancellationToken cancellationToken)
    {
        if (entry.Length != descriptor.UncompressedLength || entry.Length > MaximumEntryLength)
            throw new InvalidDataException($"Package section '{descriptor.EntryPath}' does not match its declared length.");

        T value;
        byte[] actualHash;
        using (var sha256 = System.Security.Cryptography.SHA256.Create())
        {
            await using var source = entry.Open();
            await using (var hashing = new System.Security.Cryptography.CryptoStream(
                             source, sha256, System.Security.Cryptography.CryptoStreamMode.Read,
                             leaveOpen: false))
            {
                value = PackageSerialization.Deserialize<T>(hashing);
                // Protobuf stops at the end of its message. Drain defensively so the hash always
                // covers the complete declared archive entry, including malformed trailing data.
                await hashing.CopyToAsync(Stream.Null, cancellationToken).ConfigureAwait(false);
            }
            actualHash = sha256.Hash ?? [];
        }

        var actualHashText = Convert.ToHexString(actualHash).ToLowerInvariant();
        if (!StringComparer.OrdinalIgnoreCase.Equals(actualHashText, descriptor.Sha256))
            throw new InvalidDataException($"Package section '{descriptor.EntryPath}' failed its SHA-256 check.");
        return value;
    }

    private static bool IsCanonicalRecordSection(string entryPath)
    {
        if (!entryPath.StartsWith("sections/", StringComparison.Ordinal) ||
            !entryPath.EndsWith(".pb", StringComparison.Ordinal))
            return false;
        return entryPath is not ProviderPackageWriter.PresentationEntryPath and
            not ProviderPackageWriter.ProgressionEntryPath and
            not ProviderPackageWriter.StaticPlannerEntryPath and
            not ProviderPackageWriter.PlannerStateEntryPath and
            not ProviderPackageWriter.PlannerInputsEntryPath and
            not ProviderPackageWriter.RuntimeParametersEntryPath and
            not ProviderPackageWriter.EnhancementCatalogEntryPath and
            not ProviderPackageWriter.LegacyCompatibilityEntryPath and
            not ProviderPackageWriter.LocalDatabaseEditsEntryPath;
    }

    private static void RequireDescriptor(PackageSectionDescriptor descriptor, string expectedName)
    {
        if (!descriptor.Name.Equals(expectedName, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Package section '{descriptor.EntryPath}' must be named '{expectedName}'.");
        }
    }

    private static void VerifyRecordCount(PackageSectionDescriptor descriptor, int actualCount)
    {
        if (descriptor.RecordCount != actualCount)
        {
            throw new InvalidDataException($"Package section '{descriptor.EntryPath}' declares {descriptor.RecordCount} records but contains {actualCount}.");
        }
    }

    private static bool IsSafeEntryPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\') || path.StartsWith('/') || path.EndsWith('/'))
            return false;
        return path.Split('/').All(segment => segment.Length > 0 && segment is not "." and not "..");
    }

    private static bool IsSha256(string value) =>
        value.Length == 64 && value.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');

}
