using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Omni;
using Mids_Reborn.Core.Utils;
using MidsReborn.Data;

namespace Mids_Reborn.Core.DatabaseSessions;

public sealed record RuntimeCompilationOptions
{
    public bool StrictRelease { get; init; }

    public static RuntimeCompilationOptions Development { get; } = new();

    public static RuntimeCompilationOptions Release { get; } = new() { StrictRelease = true };

    public static RuntimeCompilationOptions RuntimeLoad => Release;
}

public sealed record RuntimeCompilationCoverage(
    int PackageRecords,
    int CompiledArchetypes,
    int CompiledPowersets,
    int CompiledPowers,
    int CompiledEntities,
    int CompiledEnhancements,
    int CompiledEnhancementSets,
    int CompiledRecipes,
    int CompiledSalvage,
    int RuntimeProjections)
{
    public IReadOnlyList<RuntimeRecordKindCoverage> RecordKinds { get; init; } = [];
}

public sealed record RuntimeRecordKindCoverage(
    RecordKind Kind,
    int Retained,
    int Compiled,
    string Representation);

public sealed record RuntimeCompilationResult(
    Database Database,
    ServerData ServerData,
    StaticPlannerProfile StaticPlannerProfile,
    RuntimeProjectionCatalog Projections,
    RuntimePlannerStateCatalog PlannerState,
    IReadOnlyList<PackageDiagnostic> Diagnostics,
    RuntimeCompilationCoverage Coverage,
    string RuntimeFingerprint)
{
    public bool IsValid => Diagnostics.All(diagnostic => diagnostic.Severity != DiagnosticSeverity.Error);
}

public sealed class ProviderPackageRuntimeCompiler
{
    internal static ProviderRuntimeSection CreateRuntimeSection(
        ProviderPackage package,
        RuntimeCompilationResult compilation,
        LocalDatabaseEditSection snapshot)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(snapshot);
        var runtime = new ProviderRuntimeSection
        {
            RuntimeFingerprint = compilation.RuntimeFingerprint,
            Snapshot = snapshot,
            MetadataRecords = CreateRuntimeMetadataRecords(
                package.Records, snapshot, package.EnhancementCatalog, package.PlannerInputs,
                package.PlannerState),
            Coverage =
            [
                new PackageStatistic { Name = "package-records", Value = compilation.Coverage.PackageRecords },
                new PackageStatistic { Name = "archetypes", Value = compilation.Coverage.CompiledArchetypes },
                new PackageStatistic { Name = "powersets", Value = compilation.Coverage.CompiledPowersets },
                new PackageStatistic { Name = "powers", Value = compilation.Coverage.CompiledPowers },
                new PackageStatistic { Name = "entities", Value = compilation.Coverage.CompiledEntities },
                new PackageStatistic { Name = "enhancements", Value = compilation.Coverage.CompiledEnhancements },
                new PackageStatistic { Name = "enhancement-sets", Value = compilation.Coverage.CompiledEnhancementSets },
                new PackageStatistic { Name = "recipes", Value = compilation.Coverage.CompiledRecipes },
                new PackageStatistic { Name = "salvage", Value = compilation.Coverage.CompiledSalvage },
                new PackageStatistic { Name = "projections", Value = compilation.Coverage.RuntimeProjections }
            ]
        };
        runtime.Canonicalize();
        return runtime;
    }

    internal static List<PackageRecord> CreateRuntimeMetadataRecords(
        IEnumerable<PackageRecord> records,
        LocalDatabaseEditSection? snapshot = null,
        EnhancementCatalogSection? enhancementCatalog = null,
        PlannerInputCatalogSection? plannerInputs = null,
        PlannerStateSection? plannerState = null)
    {
        // Runtime loading keeps no generic planner properties. It still needs
        // owning power identities and source hashes to validate typed contracts.
        var typedInputOwners = (plannerInputs?.Powers ?? [])
            .Select(power => power.PowerKey)
            .Concat((plannerState?.Powers ?? []).Select(power => power.PowerKey))
            .ToHashSet(DataKeyComparer.Instance);
        var result = records
            .Where(record => record.Kind == RecordKind.Power && typedInputOwners.Contains(record.Key))
            .Select(record => new PackageRecord
            {
                Key = record.Key,
                Kind = record.Kind,
                InternalName = record.InternalName,
                DisplayName = record.DisplayName,
                Visibility = record.Visibility,
                Playable = record.Playable,
                Reachable = record.Reachable,
                PlannerOnly = record.PlannerOnly,
                SourcePath = record.SourcePath,
                SourceHash = record.SourceHash,
                Properties = []
            })
            .ToDictionary(record => record.Key, DataKeyComparer.Instance);

        return result.Values
            .OrderBy(record => record.Kind)
            .ThenBy(record => record.Key, DataKeyComparer.Instance)
            .ToList();
    }

    /// <summary>
    /// Produces the package receipt for the editor's already isolated typed database. The editor
    /// began from a fully finalized schema-8 runtime and applies edits directly to that copy, so
    /// rebuilding a second complete database here would add memory without adding authority.
    /// </summary>
    internal RuntimeCompilationResult CaptureEditableRuntime(
        ProviderPackage package,
        Database database,
        ServerData serverData,
        RuntimeCompilationOptions options)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(serverData);
        ArgumentNullException.ThrowIfNull(options);

        var diagnostics = new List<PackageDiagnostic>();
        AuditRuntimeActorClassAttributes(database, diagnostics, options.StrictRelease);
        AuditPlayablePowersetRouting(database, diagnostics);
        RequireNamedPowers(database);
        AuditPetUpgradeBindings(database, diagnostics);
        var plannerState = RuntimePlannerStateCatalog.Create(package, database);
        // The editor save path linked this exact database before capturing its typed records.
        // Relinking here could change saved numeric IDs after the snapshot was captured.
        EnhancementReferenceIntegrity.ValidateOrThrow(database);
        var projections = RuntimeProjectionCatalog.Create(package, database);
        var coverage = CreateCoverage(package, database, projections);
        var fingerprint = CreateFingerprint(package, database, package.StaticPlannerProfile, projections);
        database.PublishClassAttributeProfiles();
        return new RuntimeCompilationResult(
            database,
            serverData,
            package.StaticPlannerProfile,
            projections,
            plannerState,
            diagnostics,
            coverage,
            fingerprint);
    }

    internal RuntimeCompilationResult CompileEmbeddedSnapshot(
        ProviderPackage runtimePackage,
        ProviderRuntimeSection runtime,
        RuntimeCompilationOptions options,
        CancellationToken cancellationToken = default,
        bool verifyFingerprint = true)
    {
        ArgumentNullException.ThrowIfNull(runtimePackage);
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(options);
        if (!runtime.HasContent)
            throw new InvalidDataException("The provider package has no usable embedded runtime snapshot.");

        cancellationToken.ThrowIfCancellationRequested();
        var database = CreateSnapshotSkeleton(runtimePackage, options.StrictRelease,
            cancellationToken);
        var serverData = ProviderServerDataCompiler.Compile(runtimePackage, options.StrictRelease);
        LocalDatabaseSnapshotCodec.Apply(runtime.Snapshot, database, ref serverData);
        AttachPowerContracts(runtimePackage, database);
        return FinalizeCatalog(
            runtimePackage,
            database,
            serverData,
            [],
            options,
            verifyFingerprint ? runtime.RuntimeFingerprint : string.Empty,
            auditCoverage: false);
    }

    internal (Database Database, ServerData ServerData) CreateEmbeddedSnapshotSkeleton(
        ProviderPackage runtimePackage,
        ProviderRuntimeSection runtime,
        RuntimeCompilationOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(runtimePackage);
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(options);
        if (!runtime.HasContent)
            throw new InvalidDataException("The provider package has no usable embedded runtime snapshot.");
        cancellationToken.ThrowIfCancellationRequested();
        return (
            CreateSnapshotSkeleton(runtimePackage, options.StrictRelease,
                cancellationToken),
            ProviderServerDataCompiler.Compile(runtimePackage, options.StrictRelease));
    }

    private static Database CreateSnapshotSkeleton(
        ProviderPackage package, bool strictRelease, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var database = CreateEmptyRuntimeDatabase(package.Manifest);
        ProviderEnhancementTaxonomyCompiler.Apply(database, package.RuntimeParameters, strictRelease);
        CompileProgression(database, package.Progression);
        return database;
    }

    internal RuntimeCompilationResult FinalizeEmbeddedSnapshot(
        ProviderPackage runtimePackage,
        ProviderRuntimeSection runtime,
        Database database,
        ServerData serverData,
        RuntimeCompilationOptions options)
    {
        ArgumentNullException.ThrowIfNull(runtimePackage);
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(serverData);
        ArgumentNullException.ThrowIfNull(options);
        AttachPowerContracts(runtimePackage, database);
        return FinalizeCatalog(
            runtimePackage,
            database,
            serverData,
            [],
            options,
            runtime.RuntimeFingerprint,
            auditCoverage: false);
    }

    internal static void AttachPowerContracts(ProviderPackage package, Database database)
    {
        AttachPowerPlannerInputs(package.PlannerInputs, database);
        AttachPowerPackageMetadata(package.Records, database);
    }

    internal static RuntimeCompilationResult FinalizeCatalog(
        ProviderPackage package,
        Database database,
        ServerData serverData,
        List<PackageDiagnostic> diagnostics,
        RuntimeCompilationOptions options,
        string expectedFingerprint,
        bool auditCoverage)
    {
        ApplyTypedRuntimeParameters(database, package, options.StrictRelease);
        if (!HasProviderEnhancementScheduleTables(database))
        {
            diagnostics.Add(new PackageDiagnostic
            {
                Severity = DiagnosticSeverity.Warning,
                Code = "MRBRUNTIME003",
                Message = "The development package does not contain all four provider enhancement schedule tables; placeholder values remain active. Release compilation rejects this package."
            });
        }
        AuditRuntimeActorClassAttributes(database, diagnostics, options.StrictRelease);
        AuditPlayablePowersetRouting(database, diagnostics);
        RequireNamedPowers(database);
        AuditPetUpgradeBindings(database, diagnostics);
        var plannerState = RuntimePlannerStateCatalog.Create(package, database);
        LinkRuntimeCatalog(database, plannerState);
        EnhancementReferenceIntegrity.ValidateOrThrow(database);
        var projections = RuntimeProjectionCatalog.Create(package, database);
        var coverage = CreateCoverage(package, database, projections);
        if (auditCoverage)
            AuditCoverage(package, coverage, diagnostics, options.StrictRelease);
        var fingerprint = CreateFingerprint(package, database, package.StaticPlannerProfile, projections);
        if (!string.IsNullOrWhiteSpace(expectedFingerprint) &&
            !fingerprint.Equals(expectedFingerprint, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The cached runtime snapshot does not match this provider package.");
        }
        if (options.StrictRelease && diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            throw new InvalidDataException(string.Join("; ", diagnostics
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.Message)));
        }

        database.PublishClassAttributeProfiles();
        database.PublishRuntimePowerDefinitions();
        foreach (var enhancement in database.Enhancements.OfType<Enhancement>())
            enhancement.PublishAsRuntimeDefinition();
        return new RuntimeCompilationResult(
            database,
            serverData,
            package.StaticPlannerProfile,
            projections,
            plannerState,
            diagnostics,
            coverage,
            fingerprint);
    }

    /// <summary>
    /// Resolve legacy name-to-index references while this candidate is still private. The
    /// linker must use the candidate's own compatibility map: the active session can belong
    /// to another provider until the switch commits.
    /// </summary>
    internal static void LinkRuntimeCatalog(Database database, RuntimePlannerStateCatalog plannerState)
    {
        new CatalogGraphLinker(database, plannerState.ResolveLegacyPowerName).Link();
        BindRuntimeEnhancements(database, plannerState);
        BindRuntimeRecipeIndexes(database);
    }

    private static void RequireNamedPowers(Database database)
    {
        var unnamed = database.Power
            .Where(power => power != null)
            .FirstOrDefault(power => string.IsNullOrWhiteSpace(power!.FullName));
        if (unnamed != null)
            throw new InvalidDataException(
                $"Runtime power '{unnamed.StableKey}' has no full name and cannot be linked by identity.");
    }

    private static void AuditPetUpgradeBindings(Database database, ICollection<PackageDiagnostic> diagnostics)
    {
        foreach (var unsupported in PetActorPowerResolver.FindUnsupportedUpgradeBindings(database))
        {
            diagnostics.Add(new PackageDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "MRBRUNTIME006",
                Message = unsupported
            });
        }
    }

    private static void BindRuntimeEnhancements(Database database, RuntimePlannerStateCatalog plannerState)
    {
        var boostsByName = database.Power
            .Where(power => power != null && power.FullName.StartsWith("Boosts.", StringComparison.OrdinalIgnoreCase))
            .GroupBy(power => power!.FullName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var enhancement in database.Enhancements.OfType<Enhancement>())
        {
            var boostName = plannerState.ResolveLegacyPowerName($"Boosts.{enhancement.UID}.{enhancement.UID}");
            boostsByName.TryGetValue(boostName, out var boost);
            var set = enhancement.nIDSet >= 0 && enhancement.nIDSet < database.EnhancementSets.Count
                ? database.EnhancementSets[enhancement.nIDSet]
                : null;
            enhancement.BindRuntimeReferences(boost, set);
        }
    }

    private static void BindRuntimeRecipeIndexes(Database database)
    {
        // The snapshot stores enhancement recipe names, but neither numeric link.
        // Rebuild both indexes while the candidate catalog is still private.
        foreach (var recipe in database.Recipes)
            recipe.EnhIdx = -1;
        for (var enhancementIndex = 0; enhancementIndex < database.Enhancements.Length; enhancementIndex++)
        {
            var enhancement = database.Enhancements[enhancementIndex];
            enhancement.RecipeIDX = -1;
            if (string.IsNullOrEmpty(enhancement.RecipeName))
                continue;
            for (var recipeIndex = 0; recipeIndex < database.Recipes.Length; recipeIndex++)
            {
                if (!enhancement.RecipeName.Equals(database.Recipes[recipeIndex].InternalName,
                        StringComparison.OrdinalIgnoreCase) &&
                    !enhancement.RecipeName.Equals(database.Recipes[recipeIndex].Enhancement,
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                enhancement.RecipeIDX = recipeIndex;
                database.Recipes[recipeIndex].EnhIdx = enhancementIndex;
                break;
            }
        }
    }

    private static void AttachPowerPlannerInputs(PlannerInputCatalogSection section, Database database)
    {
        var powers = database.Power.OfType<Power>()
            .Where(power => !string.IsNullOrWhiteSpace(power.StableKey))
            .GroupBy(power => power.StableKey, DataKeyComparer.Instance)
            .ToDictionary(group => group.Key, group => group.Single(), DataKeyComparer.Instance);

        foreach (var contract in section.Powers)
        {
            if (!powers.TryGetValue(contract.PowerKey, out var power))
                throw new InvalidDataException(
                    $"Planner input contract '{contract.PowerKey}' has no compiled runtime power.");
            if (contract.Bindings.Any(binding => !double.IsFinite(binding.SecondsPerFoe) ||
                    Math.Abs(binding.SecondsPerFoe) > float.MaxValue))
                throw new InvalidDataException(
                    $"Planner input for '{contract.PowerKey}' has an invalid scale.");

            power.AttachPlannerInputs(
                contract.Definitions.Select(input => new PlannerInputDefinition(
                    input.Key, input.Label, input.Kind, input.Minimum, input.Maximum,
                    input.DefaultValue, input.Increment, input.Unit, input.SharedLimitGroup,
                    input.SharedLimitMaximum, input.DurationSeconds)),
                contract.Bindings.Select(binding => new PlannerInputBinding(
                    binding.InputKey, binding.Kind, binding.PowerKey, binding.SourceSelector,
                    binding.Variable, binding.GrantCount, binding.Minimum,
                    binding.HasMaximumExclusive ? binding.MaximumExclusive : null,
                    binding.GrantedPowerKey, checked((float)binding.SecondsPerFoe),
                    binding.PriorInputKey, binding.CopyLimit, binding.TargetQualification)));
        }
    }

    private static void AttachPowerPackageMetadata(IEnumerable<PackageRecord> records, Database database)
    {
        var powers = database.Power.OfType<Power>()
            .Where(power => !string.IsNullOrWhiteSpace(power.StableKey))
            .ToDictionary(power => power.StableKey, DataKeyComparer.Instance);

        foreach (var record in records.Where(record => record.Kind == RecordKind.Power))
        {
            var choice = record.Properties.FirstOrDefault(property =>
                property.Name.Equals("power_choice_group", StringComparison.OrdinalIgnoreCase))?.Value;
            var payload = record.Properties.FirstOrDefault(property =>
                property.Name.Equals("planner_primary_payload", StringComparison.OrdinalIgnoreCase))?.Value;
            if (choice == null && payload == null)
                continue;
            if (!powers.TryGetValue(record.Key, out var power))
                continue;

            if (choice != null && choice.Kind != DataValueKind.String)
                throw new InvalidDataException($"Power '{record.Key}' has an invalid choice group.");
            var payloadKey = payload?.Properties.FirstOrDefault(property =>
                property.Name.Equals("payload_power_key", StringComparison.OrdinalIgnoreCase))?.Value;
            if (payload != null &&
                (payload.Kind != DataValueKind.Object || payloadKey?.Kind != DataValueKind.String ||
                 !DataKey.TryParse(payloadKey.StringValue, out _)))
                throw new InvalidDataException($"Power '{record.Key}' has an invalid primary payload.");

            power.AttachPackagePowerMetadata(choice?.StringValue ?? string.Empty,
                payloadKey?.StringValue ?? string.Empty);
        }
    }

    private static void AuditPlayablePowersetRouting(
        Database database,
        ICollection<PackageDiagnostic> diagnostics)
    {
        foreach (var archetype in database.Classes.Where(item => item.Playable))
        {
            Audit(archetype.PrimaryGroup, Enums.ePowerSetType.Primary, "primary");
            Audit(archetype.SecondaryGroup, Enums.ePowerSetType.Secondary, "secondary");
            continue;

            void Audit(string groupName, Enums.ePowerSetType expectedType, string label)
            {
                var matching = database.Powersets
                    .Where(set => string.Equals(set.GroupName, groupName, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (matching.Length > 0 && matching.Any(set => set.SetType == expectedType))
                    return;

                diagnostics.Add(new PackageDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = "MRBRUNTIME005",
                    Message = matching.Length == 0
                        ? $"Playable class '{archetype.ClassName}' has no compiled {label} powersets for category '{groupName}'."
                        : $"Playable class '{archetype.ClassName}' has {matching.Length} powerset(s) in category '{groupName}', but none are classified as {expectedType}."
                });
            }
        }
    }

    private static void ApplyTypedRuntimeParameters(Database database, ProviderPackage package, bool strict)
    {
        var blocks = package.RuntimeParameters.Blocks
            .GroupBy(block => block.Category)
            .ToDictionary(group => group.Key, group => group.First());

        ApplyMatrix(blocks, RuntimeParameterCategory.EnhancementDiversification, "thresholds", database.MultED, strict);
        ApplyMatrix(blocks, RuntimeParameterCategory.EnhancementEffectiveness, "mult_to", database.MultTO, strict);
        ApplyMatrix(blocks, RuntimeParameterCategory.EnhancementEffectiveness, "mult_do", database.MultDO, strict);
        ApplyMatrix(blocks, RuntimeParameterCategory.EnhancementEffectiveness, "mult_so", database.MultSO, strict);
        ApplyMatrix(blocks, RuntimeParameterCategory.EnhancementEffectiveness, "mult_ho", database.MultHO, strict);
        ApplyMatrix(blocks, RuntimeParameterCategory.EnhancementEffectiveness, "mult_io", database.MultIO, strict);

        if (!strict)
        {
            return;
        }

        RequireText(blocks, RuntimeParameterCategory.EnhancementGrades, "grades");
        RequireText(blocks, RuntimeParameterCategory.EnhancementSpecialTypes, "special_types");
        RequireText(blocks, RuntimeParameterCategory.EnhancementSetTaxonomy, "set_types");
        RequireText(blocks, RuntimeParameterCategory.Origins, "origins");
        RequireText(blocks, RuntimeParameterCategory.IncarnateBranches, "enabled");
        if (database.Origins.Count == 0)
        {
            throw new InvalidDataException("Strict runtime compilation produced no provider origins.");
        }
    }

    private static void AuditRuntimeActorClassAttributes(
        Database database,
        ICollection<PackageDiagnostic> diagnostics,
        bool strict)
    {
        // Build and pet previews can request any level from 1 through 50. A shorter
        // vector would silently clamp to its last value in ClassAttributeProfile.
        var requiredLevelCount = Build.MaxLevel + 1;
        var baseAttributes = new[]
        {
            "to_hit", "speed_flying", "speed_running", "speed_jumping", "jump_height",
            "perception_radius", "recovery", "regeneration", "threat_level"
        };
        var maxAttributes = new[]
        {
            "hit_points", "speed_flying", "speed_running", "speed_jumping", "jump_height",
            "perception_radius", "recharge_time", "regeneration", "recovery"
        };
        var maxMaxAttributes = new[]
        {
            "hit_points", "speed_flying", "speed_running", "speed_jumping", "perception_radius"
        };
        var damageChannels = Enum.GetValues<Enums.eDamage>()
            .Select(DatabaseAPI.DamageTypeAttribute)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var retainedClassNames = database.Classes.Select(archetype => archetype.ClassName)
            .Concat(database.Entities.Select(entity => entity.ClassName))
            .Concat(database.ClassAttributes.Keys)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var className in retainedClassNames)
        {
            if (!database.ClassAttributes.TryGetValue(className, out var table))
            {
                Add($"Retained actor class '{className}' has no compiled class-attribute table.");
                continue;
            }

            var missing = baseAttributes
                .Where(attribute => !table.Base.TryGetValue(attribute, out var value) || !float.IsFinite(value))
                .Select(attribute => $"base.{attribute}")
                .Concat(maxAttributes.Where(attribute => !HasCompleteLevels(table.Max, attribute))
                    .Select(attribute => $"max.{attribute}[1..{requiredLevelCount}]"))
                .Concat(maxMaxAttributes.Where(attribute => !HasCompleteLevels(table.MaxMax, attribute))
                    .Select(attribute => $"max_max.{attribute}[1..{requiredLevelCount}]"))
                .Concat(damageChannels.Where(attribute =>
                        !table.StrengthMin.TryGetValue(attribute, out var value) || !float.IsFinite(value))
                    .Select(attribute => $"strength_min.{attribute}"))
                .Concat(damageChannels.Where(attribute => !HasCompleteLevels(table.StrengthMax, attribute))
                    .Select(attribute => $"strength_max.{attribute}[1..{requiredLevelCount}]"))
                .Concat(damageChannels.Where(attribute =>
                        !table.ResistanceMin.TryGetValue(attribute, out var value) || !float.IsFinite(value))
                    .Select(attribute => $"resistance_min.{attribute}"))
                .Concat(damageChannels.Where(attribute => !HasCompleteLevels(table.ResistanceMax, attribute))
                    .Select(attribute => $"resistance_max.{attribute}[1..{requiredLevelCount}]"))
                .ToArray();
            if (missing.Length > 0)
            {
                Add($"Retained actor class '{className}' has incomplete named runtime attributes: {string.Join(", ", missing)}.");
            }
        }
        return;

        bool HasCompleteLevels(IReadOnlyDictionary<string, float[]> vectors, string attribute) =>
            vectors.TryGetValue(attribute, out var values) &&
            values.Length >= requiredLevelCount &&
            values.All(float.IsFinite);

        void Add(string message) => diagnostics.Add(new PackageDiagnostic
        {
            Severity = strict ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning,
            Code = "MRBRUNTIME004",
            Message = message
        });
    }

    private static void ApplyMatrix(
        IReadOnlyDictionary<RuntimeParameterCategory, RuntimeParameterBlock> blocks,
        RuntimeParameterCategory category,
        string name,
        float[][] target,
        bool required)
    {
        var block = blocks.GetValueOrDefault(category);
        var table = block?.Tables.FirstOrDefault(value => value.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (table == null)
        {
            if (required)
            {
                throw new InvalidDataException($"Provider runtime table '{category}.{name}' is required.");
            }
            return;
        }
        if (table.Rows != target.Length || target.Any(row => row.Length != table.Columns))
        {
            throw new InvalidDataException(
                $"Provider runtime table '{category}.{name}' is {table.Rows}x{table.Columns}; expected {target.Length}x{target.FirstOrDefault()?.Length ?? 0}.");
        }
        if (table.Values.Count != table.Rows * table.Columns || table.Values.Any(value => !double.IsFinite(value)))
        {
            throw new InvalidDataException(
                $"Provider runtime table '{category}.{name}' is incomplete or contains a non-finite value.");
        }

        for (var row = 0; row < table.Rows; row++)
        {
            for (var column = 0; column < table.Columns; column++)
            {
                target[row][column] = checked((float)table.Values[row * table.Columns + column]);
            }
        }
    }

    private static void RequireText(
        IReadOnlyDictionary<RuntimeParameterCategory, RuntimeParameterBlock> blocks,
        RuntimeParameterCategory category,
        string name)
    {
        var values = blocks.GetValueOrDefault(category)?.Text
            .FirstOrDefault(value => value.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Values;
        if (values is not { Count: > 0 })
        {
            throw new InvalidDataException($"Provider runtime text '{category}.{name}' is required.");
        }
    }

    private static RuntimeCompilationCoverage CreateCoverage(
        ProviderPackage package,
        Database database,
        RuntimeProjectionCatalog projections)
    {
        var localKinds = package.LocalEdits.Records
            .GroupBy(record => record.Kind)
            .ToDictionary(group => group.Key, group => group.Count());
        int Retained(RecordKind kind) => localKinds.TryGetValue(kind, out var count)
            ? count
            : package.Records.Count(record => record.Kind == kind);
        var directCounts = new Dictionary<RecordKind, int>
        {
            [RecordKind.Archetype] = CountArchetypes(package, database),
            [RecordKind.ClassTable] = CountClassTables(package, database),
            [RecordKind.Powerset] = database.Powersets.Length,
            [RecordKind.Power] = database.Power.Count(power => power != null),
            [RecordKind.Entity] = database.Entities.Length,
            // These source records are normalized and validated individually. Several classic
            // enhancement source variants intentionally fold into one canonical runtime object;
            // coverage therefore counts accounted source records, while the summary fields above
            // continue to report the smaller number of physical runtime objects.
            [RecordKind.Enhancement] = localKinds.ContainsKey(RecordKind.Enhancement)
                ? database.Enhancements.Length
                : package.Records.Count(record => record.Kind == RecordKind.Enhancement),
            [RecordKind.EnhancementSet] = localKinds.ContainsKey(RecordKind.EnhancementSet)
                ? database.EnhancementSets.Count
                : package.Records.Count(record => record.Kind == RecordKind.EnhancementSet),
            [RecordKind.Recipe] = database.Recipes.Length,
            [RecordKind.Salvage] = database.Salvage.Length,
            [RecordKind.Origin] = database.Origins.Count,
            [RecordKind.EnhancementClass] = CountEnhancementClasses(package, database),
            [RecordKind.GroupMembership] = CountMembershipRecords(package, database, recharge: false),
            [RecordKind.RechargeGroup] = CountMembershipRecords(package, database, recharge: true),
            [RecordKind.CalculationRule] = CountCompiledMetadata(package, RecordKind.CalculationRule),
            [RecordKind.Metadata] = CountCompiledMetadata(package, RecordKind.Metadata),
            [RecordKind.SetBonus] = CountCompiledSetBonuses(package, database)
        };
        var kindCoverage = Enum.GetValues<RecordKind>()
            .Select(kind => new RuntimeRecordKindCoverage(
                kind,
                Retained(kind),
                directCounts.GetValueOrDefault(kind),
                RuntimeRepresentation(kind)))
            .ToArray();

        return new RuntimeCompilationCoverage(
            Enum.GetValues<RecordKind>().Sum(Retained),
            directCounts[RecordKind.Archetype],
            database.Powersets.Length,
            database.Power.Count(power => power != null),
            database.Entities.Length,
            database.Enhancements.Length,
            database.EnhancementSets.Count,
            database.Recipes.Length,
            database.Salvage.Length,
            projections.All.Count)
        {
            RecordKinds = kindCoverage
        };
    }

    private static void AuditCoverage(
        ProviderPackage package,
        RuntimeCompilationCoverage coverage,
        ICollection<PackageDiagnostic> diagnostics,
        bool strict)
    {
        foreach (var item in coverage.RecordKinds.Where(item => item.Retained != item.Compiled))
        {
            diagnostics.Add(new PackageDiagnostic
            {
                Severity = strict ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning,
                Code = "MRBRUNTIME001",
                Message = $"Compiled {item.Compiled} of {item.Retained} retained {item.Kind} records ({item.Representation})."
            });
        }
        var retainedProjectionCount = package.LocalEdits.Projections.Count > 0
            ? package.LocalEdits.Projections.Count
            : package.Projections.Count;
        if (coverage.RuntimeProjections != retainedProjectionCount)
        {
            diagnostics.Add(new PackageDiagnostic
            {
                Severity = strict ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning,
                Code = "MRBRUNTIME002",
                Message = $"Compiled {coverage.RuntimeProjections} of {retainedProjectionCount} package projections."
            });
        }
    }

    private static int CountArchetypes(ProviderPackage package, Database database)
    {
        bool Resolves(IEnumerable<string> names) => names
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .SelectMany(value => new[] { value, value.Split('.').Last() })
            .Any(candidate => database.Classes.Any(archetype =>
                archetype.ClassName.Equals(candidate, StringComparison.OrdinalIgnoreCase)));

        var localRecords = package.LocalEdits.Records
            .Where(record => record.Kind == RecordKind.Archetype)
            .ToArray();
        if (localRecords.Length > 0)
        {
            return localRecords.Count(record => Resolves([DataKey.Parse(record.Key).Identity]));
        }

        return package.Records.Count(record => record.Kind == RecordKind.Archetype &&
            Resolves([record.InternalName, DataKey.Parse(record.Key).Identity]));
    }

    private static int CountClassTables(ProviderPackage package, Database database)
    {
        return package.Records.Count(record =>
        {
            if (record.Kind != RecordKind.ClassTable) return false;
            var candidates = new[] { record.InternalName, DataKey.Parse(record.Key).Identity }
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .SelectMany(value => new[] { value, value.Split('.').Last() });
            return candidates.Any(candidate => database.ClassAttributes.ContainsKey(candidate));
        });
    }

    private static int CountEnhancementClasses(ProviderPackage package, Database database)
    {
        return package.Records.Count(record => record.Kind == RecordKind.EnhancementClass &&
            database.EnhancementClasses.Any(item =>
                item.Name.Equals(record.InternalName, StringComparison.OrdinalIgnoreCase) ||
                item.ClassID.Equals(record.InternalName, StringComparison.OrdinalIgnoreCase) ||
                item.Name.Equals(DataKey.Parse(record.Key).Identity, StringComparison.OrdinalIgnoreCase)));
    }

    private static int CountMembershipRecords(ProviderPackage package, Database database, bool recharge)
    {
        var values = database.Power
            .Where(power => power != null)
            .SelectMany(power => recharge ? power!.RechargeGroups : power!.GroupMembership)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kind = recharge ? RecordKind.RechargeGroup : RecordKind.GroupMembership;
        return package.Records.Count(record => record.Kind == kind &&
            (values.Contains(record.InternalName) || values.Contains(DataKey.Parse(record.Key).Identity)));
    }

    private static int CountCompiledMetadata(ProviderPackage package, RecordKind kind)
    {
        if (kind == RecordKind.Metadata)
        {
            return package.Records.Count(record => record.Kind == kind && IsAccountedMetadata(record));
        }

        var supportedCalculationRules = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // attribmods is materialized into each compiled power/effect contract by the builder;
            // the other entries feed the typed calculation and enhancement runtime sections.
            "attribmods",
            "gcm",
            "enhancement_diversification",
            "enhancement_effectiveness",
            "enhancement_exemplar_scaling"
        };
        return package.Records.Count(record => record.Kind == kind &&
            supportedCalculationRules.Contains(DataKey.Parse(record.Key).Identity));
    }

    private static bool IsAccountedMetadata(PackageRecord record)
    {
        var identity = DataKey.Parse(record.Key).Identity;
        if (identity is "attribute_names" or "enhancement_set_groups" or "set_conversions")
        {
            return true;
        }

        // These records are typed graph/container metadata. Their relationships have already
        // been compiled into archetypes, powersets, powers and enhancement catalogs; retaining
        // the records preserves provider provenance without creating a second runtime object.
        return identity.StartsWith("power-category.", StringComparison.OrdinalIgnoreCase) ||
               identity.StartsWith("enhancement-catalog.", StringComparison.OrdinalIgnoreCase) ||
               record.Key.StartsWith("tag:", StringComparison.OrdinalIgnoreCase) ||
               record.Key.StartsWith("entity-tag:", StringComparison.OrdinalIgnoreCase);
    }

    private static int CountCompiledSetBonuses(ProviderPackage package, Database database)
    {
        var compiledSets = database.EnhancementSets
            .SelectMany(set => new[] { set.Uid, set.ShortName })
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return package.Records.Count(record => record.Kind == RecordKind.SetBonus &&
            compiledSets.Contains(record.InternalName));
    }

    private static string RuntimeRepresentation(RecordKind kind) => kind switch
    {
        RecordKind.Archetype or RecordKind.Powerset or RecordKind.Power or RecordKind.Entity or
            RecordKind.Enhancement or RecordKind.EnhancementSet or RecordKind.Recipe or
            RecordKind.Salvage or RecordKind.Origin => "direct runtime object",
        RecordKind.ClassTable or RecordKind.EnhancementClass or RecordKind.GroupMembership or
            RecordKind.RechargeGroup or RecordKind.CalculationRule or RecordKind.Metadata => "compiled runtime metadata",
        RecordKind.Projection or RecordKind.Alias or RecordKind.LegacyMap or RecordKind.Progression => "dedicated package section; not valid as a gameplay record",
        RecordKind.Effect or RecordKind.SetBonus => "validated and represented through its canonical parent record",
        _ => "unsupported retained record kind"
    };

    private static string CreateFingerprint(
        ProviderPackage package,
        Database database,
        StaticPlannerProfile plannerProfile,
        RuntimeProjectionCatalog projections)
    {
        var receipt = CreateFingerprintReceipt(package, database, plannerProfile, projections);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(receipt))).ToLowerInvariant();
    }

    internal static string CreateFingerprintReceipt(
        ProviderPackage package,
        Database database,
        StaticPlannerProfile plannerProfile,
        RuntimeProjectionCatalog projections)
    {
        var builder = new StringBuilder();
        // Reuse one buffer for the binary contracts that also back compiled runtime snapshots.
        // Each record is hashed separately, so this is bounded by the largest single record.
        using var recordBuffer = new MemoryStream();
        builder.Append(package.Manifest.Provider).Append('|')
            .Append(package.Manifest.PackageVersion).Append('|')
            .Append(package.Manifest.DatabaseIdentity.DatabaseDate).Append('|')
            .Append(package.Manifest.DatabaseIdentity.Issue).Append('|')
            .Append(package.Manifest.DatabaseIdentity.ContentUnit).Append('|')
            .Append(package.Manifest.DatabaseIdentity.ContentUnitNumber).Append('|')
            .Append(package.Manifest.InputDigestSha256).Append('|')
            .Append(package.Manifest.CatalogSha256).Append('|')
            .Append(package.Manifest.RulesSha256).AppendLine();
        foreach (var value in database.Classes.Select(item => item.ClassName).OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            builder.Append("A|").AppendLine(value);
        foreach (var value in database.Powersets.Select(item => item.FullName).OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            builder.Append("S|").AppendLine(value);
        foreach (var power in database.Power.Where(item => item != null).Cast<IPower>()
                     .OrderBy(item => item.StableKey, DataKeyComparer.Instance))
        {
            builder.Append("P|").Append(power.StableKey).Append('|').Append(power.FullName).Append('|')
                .Append(power.PowerType).Append('|').Append(power.IncludeFlag).Append('|')
                .Append(power.HiddenPower).Append('|').Append(power.InherentType).Append('|')
                .Append(power.ShowStatToggle).Append('|').Append(power.ShowInSpecialPowerPicker).Append('|')
                .Append(power.MutexAuto).Append('|').Append(power.ModesRequired).Append('|')
                .Append(power.ModesDisallowed).Append('|')
                .Append(AdvancedConditionCompiler.Compile(power.AdvancedRequirements)).Append('|')
                .AppendJoin(',', power.GroupMembership.OrderBy(value => value, StringComparer.OrdinalIgnoreCase));
            if (power is Power concrete)
            {
                builder.Append('|').Append(concrete.Acquisition.ServerAutoIssue == true).Append('|')
                    .Append(concrete.Acquisition.ServerAutoIssueKeepsLevel == true).Append('|')
                    .Append(concrete.Acquisition.PlannerAutoGrantPolicy).Append('|');
                if (!concrete.Acquisition.PlannerAutoGrantRequirementKeys.IsEmpty)
                    builder.AppendJoin(',', concrete.Acquisition.PlannerAutoGrantRequirementKeys.OrderBy(value => value, StringComparer.OrdinalIgnoreCase)).Append('|');
                builder.Append(concrete.OmniTargetRequiresRaw).Append('|')
                    .Append(concrete.PlannerPrimaryOutcomeFamily).Append('|')
                    .AppendJoin(',', concrete.OmniRequiredModesRaw.OrderBy(value => value, StringComparer.OrdinalIgnoreCase))
                    .Append('|')
                    .AppendJoin(',', concrete.OmniDisallowedModesRaw.OrderBy(value => value, StringComparer.OrdinalIgnoreCase))
                    .Append('|')
                    .AppendJoin(',', concrete.OmniSuspendedModesRaw.OrderBy(value => value, StringComparer.OrdinalIgnoreCase));
            }
            // Power's snapshot contract includes effects and activation metadata. Its definition
            // variant normalizes the legacy Active/Taken/Stacks fields without copying or
            // mutating the catalog power.
            var definition = power as Power ?? new Power(power);
            builder.Append('|').Append(RuntimeRecordHash(writer => definition.StoreDefinitionTo(ref writer)));
            builder.AppendLine();
        }
        foreach (var entity in database.Entities.OrderBy(item => item.UID, StringComparer.OrdinalIgnoreCase))
            builder.Append("PET|").Append(entity.UID).Append('|')
                .Append(RuntimeRecordHash(entity.StoreTo)).AppendLine();
        foreach (var enhancement in database.Enhancements.OrderBy(item => item.UID, StringComparer.OrdinalIgnoreCase))
        {
            var definition = enhancement as Enhancement ?? new Enhancement(enhancement);
            builder.Append("ENH|").Append(enhancement.UID).Append('|')
                .Append(RuntimeRecordHash(definition.StoreTo)).AppendLine();
        }
        foreach (var set in database.EnhancementSets.OrderBy(item => item.Uid, StringComparer.OrdinalIgnoreCase))
            builder.Append("ENHSET|").Append(set.Uid).Append('|')
                .Append(RuntimeRecordHash(set.StoreTo)).AppendLine();
        foreach (var classTable in database.ClassAttributes.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append("CLASS|").Append(classTable.Key).Append('|')
                .Append(classTable.Value.DisplayName).Append('|')
                .Append(classTable.Value.PrimaryCategory).Append('|')
                .Append(classTable.Value.SecondaryCategory).Append('|')
                .Append(classTable.Value.Playable).AppendLine();
            AppendClassValues("BASE", classTable.Key, classTable.Value.Base.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, [item.Value])));
            AppendClassValues("MIN", classTable.Key, classTable.Value.Min.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, [item.Value])));
            AppendClassValues("MAX", classTable.Key, classTable.Value.Max.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, item.Value)));
            AppendClassValues("MAXMAX", classTable.Key, classTable.Value.MaxMax.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, item.Value)));
            AppendClassValues("STRENGTHMIN", classTable.Key, classTable.Value.StrengthMin.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, [item.Value])));
            AppendClassValues("STRENGTHMAX", classTable.Key, classTable.Value.StrengthMax.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, item.Value)));
            AppendClassValues("RESISTANCEMIN", classTable.Key, classTable.Value.ResistanceMin.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, [item.Value])));
            AppendClassValues("RESISTANCEMAX", classTable.Key, classTable.Value.ResistanceMax.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, item.Value)));
            AppendClassValues("DIMINISHINGSTRENGTHINNER", classTable.Key, classTable.Value.DiminishingStrength.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, [item.Value])));
            AppendClassValues("DIMINISHINGSTRENGTHOUTER", classTable.Key, classTable.Value.DiminishingStrengthOuter.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, [item.Value])));
            AppendClassValues("DIMINISHINGCURRENTINNER", classTable.Key, classTable.Value.DiminishingCurrent.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, [item.Value])));
            AppendClassValues("DIMINISHINGCURRENTOUTER", classTable.Key, classTable.Value.DiminishingCurrentOuter.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, [item.Value])));
            AppendClassValues("DIMINISHINGRESISTANCEINNER", classTable.Key, classTable.Value.DiminishingResistance.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, [item.Value])));
            AppendClassValues("DIMINISHINGRESISTANCEOUTER", classTable.Key, classTable.Value.DiminishingResistanceOuter.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, [item.Value])));
            AppendClassValues("NAMED", classTable.Key, classTable.Value.NamedTables.Select(item =>
                new KeyValuePair<string, IEnumerable<float>>(item.Key, item.Value)));
        }
        foreach (var projection in projections.All)
            builder.Append("R|").Append(projection.ProjectionKey).Append('|').Append(projection.PowerKey).Append('|')
                .Append(projection.ContainerKey).Append('|').Append(projection.Surface).Append('|')
                .Append(projection.Selectable).Append('|').Append(projection.Order).Append('|')
                .Append(projection.AudienceScope).AppendLine();
        foreach (var family in package.PlannerState.Families.OrderBy(item => item.FamilyKey, DataKeyComparer.Instance))
        {
            builder.Append("PF|").Append(family.FamilyKey).Append('|')
                .AppendJoin(',', family.ControlRuleKeys.OrderBy(value => value, DataKeyComparer.Instance)).Append('|')
                .AppendJoin(',', family.RequiredImportedControlPowerKeys.OrderBy(value => value, DataKeyComparer.Instance))
                .AppendLine();
        }
        foreach (var control in package.PlannerState.Controls.OrderBy(item => item.RuleKey, DataKeyComparer.Instance))
        {
            builder.Append("PC|").Append(control.RuleKey).Append('|').Append(control.PowerKey).Append('|')
                .Append(control.SourceKind).Append('|').Append(control.Presentation).Append('|')
                .Append(control.Visibility).Append('|').Append(control.Mode).Append('|')
                .Append(control.MutexGroupKey).Append('|')
                .AppendJoin(',', control.RequiredPowersetKeys.OrderBy(value => value, DataKeyComparer.Instance)).Append('|')
                .AppendJoin(',', control.RequiredPowerKeys.OrderBy(value => value, DataKeyComparer.Instance)).Append('|')
                .AppendJoin(',', control.PayloadPowerKeys.OrderBy(value => value, DataKeyComparer.Instance)).AppendLine();
        }
        // Planner input definitions affect calculations but do not live in the legacy
        // Power snapshot. Include the typed package section in the runtime receipt.
        builder.Append("PI|").Append(RuntimeRecordHash(writer =>
            ProtoBuf.Serializer.Serialize(writer.BaseStream, package.PlannerInputs))).AppendLine();
        foreach (var grade in database.EnhancementGrades.OrderBy(item => item.Index))
            builder.Append("G|").Append(grade.Index).Append('|').Append(grade.ShortName).Append('|').Append(grade.Name).AppendLine();
        foreach (var specialType in database.SpecialEnhancements.OrderBy(item => item.Index))
            builder.Append("X|").Append(specialType.Index).Append('|').Append(specialType.ShortName).Append('|').Append(specialType.Name).AppendLine();
        foreach (var enhancementClass in database.EnhancementClasses.Select((item, index) => (item, index)))
            builder.Append("EC|").Append(enhancementClass.index).Append('|')
                .Append(enhancementClass.item.ID).Append('|')
                .Append(enhancementClass.item.ClassID).Append('|')
                .Append(enhancementClass.item.ShortName).Append('|')
                .Append(enhancementClass.item.Name).AppendLine();
        foreach (var setType in database.SetTypes.OrderBy(item => item.Index))
            builder.Append("T|").Append(setType.Index).Append('|').Append(setType.ShortName).Append('|').Append(setType.Name).AppendLine();
        builder.Append("PLANNER|").Append(plannerProfile.ProfileId).Append('|')
            .Append(plannerProfile.MinimumEnemyRelativeLevel).Append('|')
            .Append(plannerProfile.MaximumEnemyRelativeLevel).Append('|')
            .Append(plannerProfile.AppliesTargetAccuracyScaling).Append('|')
            .Append(plannerProfile.AppliesTargetMagnitudeScaling).Append('|')
            .Append(plannerProfile.AppliesTargetDurationScaling).Append('|')
            .Append(plannerProfile.AppliesTeamSizeCombatBands).AppendLine();
        foreach (var point in plannerProfile.RelativeLevelToHitCurve.OrderBy(point => point.RelativeLevel))
        {
            builder.Append("HIT|").Append(point.RelativeLevel).Append('|')
                .Append(point.BaseToHit.ToString("R", CultureInfo.InvariantCulture)).AppendLine();
        }
        return builder.ToString();

        string RuntimeRecordHash(Action<BinaryWriter> write)
        {
            recordBuffer.SetLength(0);
            recordBuffer.Position = 0;
            using (var writer = new BinaryWriter(recordBuffer, Encoding.UTF8, leaveOpen: true))
                write(writer);
            return Convert.ToHexString(SHA256.HashData(
                recordBuffer.GetBuffer().AsSpan(0, checked((int)recordBuffer.Length)))).ToLowerInvariant();
        }

        void AppendClassValues(
            string table,
            string className,
            IEnumerable<KeyValuePair<string, IEnumerable<float>>> attributes)
        {
            foreach (var attribute in attributes.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
            {
                builder.Append("C|").Append(className).Append('|').Append(table).Append('|').Append(attribute.Key);
                foreach (var value in attribute.Value)
                {
                    builder.Append('|').Append(value.ToString("R", CultureInfo.InvariantCulture));
                }
                builder.AppendLine();
            }
        }
    }

    internal static Database CreateEmptyRuntimeDatabase(ProviderManifest manifest)
    {
        var providerId = manifest.Provider switch
        {
            ProviderId.Homecoming => OmniDataProviderId.OmniHomecoming,
            ProviderId.Rebirth => OmniDataProviderId.OmniRebirth,
            ProviderId.Thunderspy => OmniDataProviderId.OmniThunderspy,
            _ => OmniDataProviderId.Unknown
        };
        var rulesetId = manifest.Provider == ProviderId.Homecoming
            ? PlannerRulesetId.Homecoming
            : PlannerRulesetId.Ourodev;
        var version = Version.TryParse(manifest.PackageVersion, out var parsedVersion)
            ? parsedVersion
            : new Version(0, 0);
        var databaseDate = DateOnly.TryParseExact(
            manifest.DatabaseIdentity.DatabaseDate,
            "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,
            out var parsedDatabaseDate)
            ? parsedDatabaseDate.ToDateTime(TimeOnly.MinValue)
            : DateTime.MinValue;

        var database = new Database
        {
            UpdateManifest = string.Empty,
            Version = version,
            Issue = manifest.DatabaseIdentity.Issue,
            PageVol = manifest.DatabaseIdentity.ContentUnitNumber,
            PageVolText = manifest.DatabaseIdentity.ContentUnit.ToString(),
            Date = databaseDate,
            Power = [],
            Powersets = [],
            Classes = [],
            Enhancements = [],
            EnhancementSets = new EnhancementSetCollection(),
            EnhancementClasses = [],
            Recipes = [],
            RecipeRevisionDate = DateTime.MinValue,
            RecipeSource1 = manifest.Provider.ToString(),
            RecipeSource2 = manifest.SourceRevision,
            Salvage = [],
            ReplTable = null!,
            CrypticReplTable = null,
            Origins = [],
            PowersetGroups = new Dictionary<string, PowersetGroup>(StringComparer.OrdinalIgnoreCase),
            Loading = true,
            I9 = new object(),
            Entities = [],
            OmniImportSource = OmniDatabaseImportSource.Omni,
            DataProviderId = providerId,
            PlannerRulesetId = rulesetId,
            PlannerRulesetVersion = ProviderManifest.CurrentSchemaVersion,
            HasCanonicalOmniPlannerMath = true,
            ClassAttributes = new Dictionary<string, OmniClassAttributeTable>(StringComparer.OrdinalIgnoreCase),
            BuildProgressionMetadata = new BuildProgressionMetadata(),
            EnhancementImportMetadata = new EnhancementImportMetadata
            {
                SourceRoot = $"mrbdb:{manifest.Provider}",
                SourceVersionStamp = manifest.SourceRevision
            },
            Levels = [],
            Levels_MainPowers = [],
            EffectIds = [],
            MultED = CreateMatrix(4, 3, 1f),
            MultTO = CreateMatrix(1, 4, 1f),
            MultDO = CreateMatrix(1, 4, 1f),
            MultSO = CreateMatrix(1, 4, 1f),
            MultHO = CreateMatrix(1, 4, 1f),
            MultIO = CreateMatrix(53, 4, 1f),
            SetTypes = CreateDefaultSetTypes(),
            EnhancementGrades = CreateDefaultEnhancementGrades(),
            SpecialEnhancements = CreateDefaultSpecialEnhancements(),
            SetTypeStringLong = [],
            SetTypeStringShort = [],
            EnhGradeStringLong = ["None", "Training Origin", "Dual Origin", "Single Origin"],
            EnhGradeStringShort = ["None", "TO", "DO", "SO"],
            SpecialEnhStringLong = ["None", "Hamidon Origin", "Hydra Origin", "Titan Origin", "D-Sync Origin", "Synthetic Hamidon Origin", "Yin's Talisman"],
            SpecialEnhStringShort = ["None", "HO", "HyO", "TnO", "DSyncO", "SynHO", "Yin"],
            MutexList = []
        };
        database.SetTypeStringLong = database.SetTypes.Select(type => type.Name).ToArray();
        database.SetTypeStringShort = database.SetTypes.Select(type => type.ShortName).ToArray();
        return database;
    }

    internal static void CompileProgression(Database database, ProviderProgressionSection source)
    {
        if (source.CharacterLevels.Count == 0 || source.PowerOwnedLevels.Count == 0)
        {
            throw new InvalidDataException("The provider progression schedule is incomplete.");
        }

        database.BuildProgressionMetadata = new BuildProgressionMetadata
        {
            MaxCharacterLevel = Math.Max(0, source.CharacterLevels.Max(row => row.Level) - 1),
            CharacterLevels = source.CharacterLevels
                .Where(row => row.Level > 0)
                .OrderBy(row => row.Level)
                .Select(row => new CharacterLevelProgressionEntry
                {
                    Level = row.Level,
                    PowerPickDelta = row.PowerPicks,
                    BoughtSlotDelta = row.EnhancementSlotPicks,
                    PoolUnlockDelta = row.PoolPowerSetUnlocks,
                    EpicUnlockDelta = row.EpicPowerSetUnlocks
                })
                .ToList(),
            PowerOwnedLevels = source.PowerOwnedLevels
                .Where(row => row.Level > 0 && row.FreeEnhancementSlotsOnPower > 0)
                .OrderBy(row => row.Level)
                .Select(row => new PowerOwnedLevelProgressionEntry
                {
                    Level = row.Level,
                    FreeEnhancementSlotCount = row.FreeEnhancementSlotsOnPower
                })
                .ToList(),
            GrantedSlotRules = source.FixedPowerSlotGrants
                .Select(grant => new GrantedSlotRule
                {
                    RuleId = grant.RuleKey,
                    TargetPowerKey = grant.TargetPowerKey,
                    TargetPowerFullName = DataKey.Parse(grant.TargetPowerKey).Identity,
                    LevelBasis = grant.LevelBasis,
                    GrantLevels = grant.GrantLevels.ToList(),
                    ConsumesBoughtSlotBudget = false,
                    AssignmentScope = GrantedSlotAssignmentScope.RestrictedToTargetPower,
                    CanRemoveInLevelUp = false,
                    CanRemoveInRespec = false
                })
                .ToList()
        };
        var policy = new BuildProgressionPolicy(database.BuildProgressionMetadata);
        database.Levels = policy.CreateChronologyLevels();
        database.Levels_MainPowers = policy.CreateMainPowerLevels(database.Levels);
    }

    private static float[][] CreateMatrix(int rows, int columns, float value)
    {
        return Enumerable.Range(0, rows)
            .Select(_ => Enumerable.Repeat(value, columns).ToArray())
            .ToArray();
    }

    private static List<TypeGrade> CreateDefaultSetTypes()
    {
        return [new TypeGrade { Index = 0, Name = "Untyped", ShortName = "Untyped", Description = "Untyped" }];
    }

    private static List<TypeGrade> CreateDefaultEnhancementGrades()
    {
        return
        [
            new TypeGrade { Index = 0, Name = "None", ShortName = "None", Description = "None" },
            new TypeGrade { Index = 1, Name = "Training Origin", ShortName = "TO", Description = "Training Origin" },
            new TypeGrade { Index = 2, Name = "Dual Origin", ShortName = "DO", Description = "Dual Origin" },
            new TypeGrade { Index = 3, Name = "Single Origin", ShortName = "SO", Description = "Single Origin" }
        ];
    }

    private static List<TypeGrade> CreateDefaultSpecialEnhancements()
    {
        var values = new[] { ("None", "None"), ("Hamidon Origin", "HO"), ("Hydra Origin", "HyO"), ("Titan Origin", "TnO"), ("D-Sync Origin", "DSyncO"), ("Synthetic Hamidon Origin", "SynHO"), ("Yin's Talisman", "Yin") };
        return values.Select((value, index) => new TypeGrade
        {
            Index = index,
            Name = value.Item1,
            ShortName = value.Item2,
            Description = value.Item1
        }).ToList();
    }


    private static bool HasProviderEnhancementScheduleTables(Database database)
    {
        var namedTables = database.ClassAttributes.Values
            .SelectMany(table => table.NamedTables)
            .GroupBy(table => table.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();
        var scheduleSuffixes = new[] { "33", "20", "40", "60" };
        return scheduleSuffixes.All(suffix => namedTables
            .Where(table => table.Key.EndsWith($"Boosts_{suffix}", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(table => table.Key.StartsWith("Melee_", StringComparison.OrdinalIgnoreCase))
            .ThenBy(table => table.Key, StringComparer.OrdinalIgnoreCase)
            .Select(table => table.Value)
            .FirstOrDefault() is { Length: > 9 });
    }

}
