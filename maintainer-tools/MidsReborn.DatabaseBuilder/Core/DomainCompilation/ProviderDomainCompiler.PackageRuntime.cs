using System.Collections.Immutable;
using System.Security.Cryptography;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.PlannerRulesets;
using Mids_Reborn.Core.Utils;
using MidsReborn.Data;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Mids_Reborn.Core;
using Mids_Reborn.Core.Omni;

namespace MidsReborn.DatabaseBuilder.Core.DomainCompilation;

/// <summary>
/// Builds Mids domain definitions from the reviewed records of one official provider.
/// The Builder serializes those definitions into the provider database; Mids loads them.
/// </summary>
internal sealed partial class ProviderDomainCompiler
{
    internal int PowerStaticIndexHighWater { get; private set; }
    internal int EnhancementStaticIndexHighWater { get; private set; }
    private static readonly string[] RealPetPowerPrefixes =
        ["Mastermind_Pets.", "Kheldian_Pets.", "Villain_Pets.", "Incarnate."];
    private static readonly string[] PseudoPetNameFragments =
        ["patch", "pseudopet", "pseudo_pet", "cloud", "rain", "storm", "mine", "trap", "bomb", "anchor", "field", "location", "one_shot", "oneshot", "ignore"];

    private static readonly ThreadLocal<JsonSerializer> PackageJsonSerializer = new(() => JsonSerializer.Create(new JsonSerializerSettings
    {
        MissingMemberHandling = MissingMemberHandling.Ignore,
        NullValueHandling = NullValueHandling.Ignore
    }));

    internal Database CompileValidatedPackage(
        ProviderPackage package,
        bool strictRelease,
        CancellationToken cancellationToken = default,
        Database? previousCatalog = null,
        int previousPowerHighWater = 0,
        int previousEnhancementHighWater = 0,
        bool seedHomecomingFrom38 = false)
    {
        ArgumentNullException.ThrowIfNull(package);
        var database = ProviderPackageRuntimeCompiler.CreateEmptyRuntimeDatabase(package.Manifest);
        ProviderEnhancementTaxonomyCompiler.Apply(
            database,
            package.RuntimeParameters,
            strictRelease);
        var records = package.Records
            .OrderBy(record => record.Key, DataKeyComparer.Instance)
            .ToArray();
        var seededToggleDefaults = new HashSet<int>();
        var homecomingSeed = previousCatalog is null && seedHomecomingFrom38 &&
                             package.Manifest.Provider == ProviderId.Homecoming
            ? LoadHomecomingCatalogSeed(seededToggleDefaults)
            : null;

        cancellationToken.ThrowIfCancellationRequested();
        CompileArchetypes(database, records.Where(record => record.Kind == RecordKind.Archetype));
        CompileClassTables(database, records.Where(record => record.Kind == RecordKind.ClassTable));
        CompileOrigins(database, records.Where(record => record.Kind == RecordKind.Origin));
        var powerPlacements = CompilePowersets(
            database,
            records.Where(record => record.Kind == RecordKind.Powerset));
        PowerStaticIndexHighWater = CompilePowers(
            database,
            records.Where(record => record.Kind == RecordKind.Power),
            powerPlacements,
            homecomingSeed,
            previousCatalog,
            previousPowerHighWater,
            seededToggleDefaults,
            package.LegacyCompatibility,
            cancellationToken);
        CompileEntities(database, records.Where(record => record.Kind == RecordKind.Entity));
        ApplyPackagePseudoPetAbsorptionFlags(database);
        ProviderPackageRuntimeCompiler.CompileProgression(database, package.Progression);
        CompileEnhancementMetadata(database, records, strictRelease);
        EnhancementStaticIndexHighWater = CompileTypedEnhancementCatalog(
            database, package.EnhancementCatalog, records, homecomingSeed,
            previousCatalog, previousEnhancementHighWater, cancellationToken);
        database.EffectIds = records
            .Where(record => record.Kind == RecordKind.CalculationRule && record.InternalName.Equals("gcm", StringComparison.OrdinalIgnoreCase))
            .SelectMany(record => RecordObject(record)["items"]?.Values<string>() ?? [])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToList()!;
        return database;
    }

    private static void CompileArchetypes(Database database, IEnumerable<PackageRecord> sourceRecords)
    {
        var classes = new List<Archetype>();
        foreach (var record in sourceRecords)
        {
            var source = DeserializeRecord<OmniArchetypeDefinition>(record);
            if (source == null || string.IsNullOrWhiteSpace(source.InternalName))
            {
                continue;
            }

            var classTable = BuildClassAttributeTable(source, database.DataProviderId,
                record.SourcePath, record.SourceHash);
            var archetype = new Archetype
            {
                ClassName = NormalizeClassName(source.InternalName),
                DisplayName = SafeProviderText(source.DisplayName, source.InternalName),
                DescLong = SafeProviderDescription(source.DisplayHelp),
                DescShort = SafeProviderDescription(source.DisplayShortHelp),
                PrimaryGroup = source.PrimaryCategory,
                SecondaryGroup = source.SecondaryCategory,
                Playable = source.Playable,
                ClassType = Enums.eClassType.None
            };
            ApplyLegacyArchetypeSummary(archetype, classTable);
            // Scalar planner caps remain a compatibility aid for older packages.
            // A complete named class vector is the authority in new exports.
            if (!classTable.HasNamedDamageResistanceCaps && source.PlannerDamageResistanceCap is { } cap)
            {
                if (!float.IsFinite(cap) || cap <= 0f || cap > 1f)
                    throw new InvalidDataException($"Archetype '{record.Key}' has an invalid fractional damage-resistance cap.");
                archetype.ResCap = cap;
            }
            if (!classTable.HasNamedDamageStrengthCaps && source.PlannerDamageStrengthCap is { } damageCap)
            {
                if (!float.IsFinite(damageCap) || damageCap <= 0f || damageCap > 10f)
                    throw new InvalidDataException($"Archetype '{record.Key}' has an invalid damage-strength cap.");
                archetype.DamageCap = damageCap;
            }
            database.ClassAttributes[archetype.ClassName] = classTable;
            classes.Add(archetype);
        }

        database.Classes = classes
            .OrderBy(archetype => archetype.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(archetype => archetype.ClassName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static void CompileClassTables(Database database, IEnumerable<PackageRecord> sourceRecords)
    {
        foreach (var record in sourceRecords)
        {
            var source = RecordObject(record);
            var className = NormalizeClassName(FirstNonEmpty(
                source.Value<string>("name"),
                source.Value<string>("internal_name"),
                record.InternalName,
                DataKey.Parse(record.Key).Identity));
            if (string.IsNullOrWhiteSpace(className))
            {
                continue;
            }

            if (!database.ClassAttributes.TryGetValue(className, out var table))
            {
                table = new OmniClassAttributeTable { ClassName = className };
                database.ClassAttributes[className] = table;
            }

            table.PrimaryCategory = FirstNonEmpty(table.PrimaryCategory, source.Value<string>("primary_category"));
            table.SecondaryCategory = FirstNonEmpty(table.SecondaryCategory, source.Value<string>("secondary_category"));
            foreach (var namedTable in ReadNamedTables(source, "named_tables"))
            {
                table.NamedTables[namedTable.Key] = namedTable.Value;
            }
        }

        EnsurePackageClassTableShells(database);
    }

    internal static void EnsurePackageClassTableShells(Database database)
    {
        var classes = database.Classes.ToList();
        var existingClassNames = classes
            .Select(archetype => NormalizeClassName(archetype.ClassName))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var table in database.ClassAttributes.Values
                     .OrderBy(table => table.ClassName, StringComparer.OrdinalIgnoreCase))
        {
            var className = NormalizeClassName(table.ClassName);
            if (string.IsNullOrWhiteSpace(className) || !existingClassNames.Add(className))
                continue;

            var displayName = string.IsNullOrWhiteSpace(table.DisplayName)
                ? className.Replace("Class_", string.Empty, StringComparison.OrdinalIgnoreCase)
                    .Replace("_", " ", StringComparison.Ordinal)
                : table.DisplayName;
            classes.Add(new Archetype
            {
                ClassName = className,
                DisplayName = displayName,
                DescShort = displayName,
                DescLong = displayName,
                PrimaryGroup = table.PrimaryCategory,
                SecondaryGroup = table.SecondaryCategory,
                Playable = false,
                ClassType = Enums.eClassType.None
            });
        }

        database.Classes = classes.ToArray();
        foreach (var archetype in database.Classes)
        {
            if (database.ClassAttributes.TryGetValue(archetype.ClassName, out var table))
            {
                ApplyLegacyArchetypeSummary(archetype, table);
            }
        }
    }

    private static void CompileOrigins(Database database, IEnumerable<PackageRecord> sourceRecords)
    {
        database.Origins = sourceRecords
            .Select(record =>
            {
                var source = RecordObject(record);
                var name = FirstNonEmpty(source.Value<string>("name"), record.DisplayName, record.InternalName);
                var dualGrade = source.Value<string>("dual_grade") ?? string.Empty;
                var singleGrade = source.Value<string>("single_grade") ?? name;
                return string.IsNullOrWhiteSpace(name) ? null : new Origin(name, dualGrade, singleGrade);
            })
            .Where(origin => origin != null)
            .Cast<Origin>()
            .OrderBy(origin => origin.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (database.Origins.Count == 0)
        {
            throw new InvalidDataException("The provider package has no reviewed origin records.");
        }
    }

    private static IReadOnlyDictionary<string, PackagePowerPlacement> CompilePowersets(
        Database database,
        IEnumerable<PackageRecord> sourceRecords)
    {
        var powersets = new List<IPowerset>();
        var placements = new Dictionary<string, PackagePowerPlacement>(StringComparer.OrdinalIgnoreCase);
        var nextPlacementOrder = 0;
        foreach (var record in sourceRecords)
        {
            var source = DeserializeRecord<OmniPowersetDefinition>(record);
            if (source == null)
            {
                continue;
            }

            // The package key is the authoritative provider identity. The transitional MHD
            // importer still has historical name aliases, but applying those aliases here would
            // make the compiled runtime disagree with the stable keys stored by the package and
            // character builds (for example Time_Manipulation becoming Temporal_Manipulation).
            source.FullName = DataKey.Parse(record.Key).Identity;
            source.DisplayName = SafeProviderText(source.DisplayName, source.Name, source.FullName);
            source.DisplayHelp = SafeProviderDescription(source.DisplayHelp);
            source.DisplayShortHelp = SafeProviderDescription(source.DisplayShortHelp);
            var powerset = CreatePowerset(source);
            ApplyCanonicalPowersetName(powerset, source.FullName);
            powerset.SetType = MapPowersetType(source.PowerCategory, source.FullName);
            if (powerset.SetType == Enums.ePowerSetType.None)
            {
                // Omni's power_category is the actual game category name (for example
                // Blaster_Ranged), not a Mids presentation type such as "Primary".  The
                // playable archetype records are the authoritative mapping from those exact
                // category names to Mids' Primary/Secondary classification.
                powerset.SetType = InferPowersetType(database, source.FullName);
            }
            powerset.ATClass = source.Archetypes.Count == 1
                ? NormalizeClassName(source.Archetypes[0])
                : string.Empty;
            powerset.IsModified = false;
            powerset.IsNew = false;
            powersets.Add(powerset);

            var entries = source.Powers
                .Where(entry => !string.IsNullOrWhiteSpace(entry.Name))
                .GroupBy(entry => CanonicalizeOmniFullName(entry.Name), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            foreach (var powerName in source.PowerNames
                         .Concat(source.Powers.Select(entry => entry.Name))
                         .Where(name => !string.IsNullOrWhiteSpace(name))
                         .Select(CanonicalizeOmniFullName)
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                entries.TryGetValue(powerName, out var entry);
                var hasLevel = entry is { HasAvailableLevel: true } or { HasLocalAvailableLevel: true };
                placements.TryAdd(powerName, new PackagePowerPlacement(
                    nextPlacementOrder++,
                    hasLevel ? entry!.PlannerAvailableLevel : 0,
                    hasLevel));
            }
        }

        database.Powersets = powersets
            .OrderBy(powerset => powerset.FullName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return placements;
    }

    private static int CompilePowers(
        Database database,
        IEnumerable<PackageRecord> sourceRecords,
        IReadOnlyDictionary<string, PackagePowerPlacement> placements,
        HistoricalDatabaseEpoch? homecomingSeed,
        Database? previousCatalog,
        int previousHighWater,
        IReadOnlySet<int> seededToggleDefaults,
        LegacyCompatibilitySection compatibility,
        CancellationToken cancellationToken)
    {
        var records = sourceRecords.ToArray();
        var powers = new List<IPower>();
        var applyResult = new ProviderCompilationDiagnostics();
        foreach (var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = DeserializeRecord<OmniPowerDefinition>(record);
            if (source == null)
            {
                continue;
            }

            // Stable package identity, rather than a historical MHD spelling, owns the runtime
            // identity for provider packages.
            source.FullName = DataKey.Parse(record.Key).Identity;
            source.Name = FirstNonEmpty(source.Name, source.FullName.Split('.').LastOrDefault(), record.InternalName);
            source.Powerset = FirstNonEmpty(source.Powerset, PowerPowersetFullName(source));
            source.DisplayName = SafeProviderText(source.DisplayName, source.Name);
            source.DisplayHelp = SafeProviderDescription(source.DisplayHelp);
            source.DisplayShortHelp = SafeProviderDescription(source.DisplayShortHelp);
            var power = CreatePower(database, source, 0);
            power.StableKey = record.Key;
            ApplyPowerMetadata(power, source);
            power.ClickBuff = ReadPlannerClickBuff(record);
            var canonicalPowerName = CanonicalizeOmniFullName(source.FullName);
            placements.TryGetValue(canonicalPowerName, out var placement);
            var plannerAvailableLevel = placement is { HasPlannerAvailableLevel: true }
                ? placement.AvailableLevel
                : source.PlannerAvailableLevel;
            power.Available = plannerAvailableLevel;
            power.Level = plannerAvailableLevel;
            ApplyCanonicalPowerName(power, source.FullName);
            ApplyPlannerRuntimeMetadata(power, source);
            ApplyInherentPresentation(database, power, power.FullName);
            if (power is Power concretePower)
            {
                ApplyPackageAutoGrantPolicy(concretePower, record);
                concretePower.PlannerPrimaryOutcomeFamily = record.Properties.FirstOrDefault(property =>
                    property.Name.Equals("planner_primary_outcome_family", StringComparison.OrdinalIgnoreCase))
                    ?.Value.StringValue ?? string.Empty;
            }

            var effects = ProviderEffectMapper.FlattenEffects(source, applyResult, database).Cast<IEffect>().ToList();
            var nextUniqueId = effects.Count == 0 ? 1 : effects.Max(effect => effect.UniqueID) + 1;
            // Storm Blast keeps the attack's Lightning grant in activation_effects.
            // Import that authored proc event onto the attack so the ordinary
            // tagged chance evaluator can see it. Storm Brewing accumulation and
            // the nested High Winds roll remain separate combat events; the
            // planner exposes their resulting states explicitly instead.
            if (source.FullName.Contains(".Storm_Blast.", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var lightningGrant in ProviderEffectMapper.FlattenEffectGroups(
                             source, source.ActivationEffects, "activation", database: database)
                         .Where(effect => effect.EffectType == Enums.eEffectType.GrantPower &&
                                          effect.EffectTags.Contains("IncreaseStormStrength", StringComparer.OrdinalIgnoreCase) &&
                                          effect.Summon.StartsWith(
                                              "Redirects.Storm_Blast.StormCell_LightningAura",
                                              StringComparison.OrdinalIgnoreCase)))
                {
                    lightningGrant.UniqueID = nextUniqueId++;
                    effects.Add(lightningGrant);
                }
            }
            foreach (var redirect in source.Redirects.Where(redirect => !string.IsNullOrWhiteSpace(redirect.Name)))
            {
                var redirectEffect = ProviderEffectMapper.CreatePowerRedirectEffect(source.FullName, redirect);
                redirectEffect.UniqueID = nextUniqueId++;
                redirectEffect.NormalizeConditionState();
                effects.Add(redirectEffect);
            }

            foreach (var effect in effects)
            {
                effect.PowerFullName = power.FullName;
                effect.NormalizeConditionState();
                effect.SetPower(power);
            }

            ApplyStrengthsDisallowedToEffects(effects, power.IgnoreEnh, power.TypedEnhancementRestrictions);
            power.Effects = effects.ToArray();
            power.HasGrantPowerEffect = effects.Any(effect => effect.EffectType == Enums.eEffectType.GrantPower);
            power.HasPowerOverrideEffect = effects.Any(effect => effect.EffectType == Enums.eEffectType.PowerRedirect);
            power.AdvancedRequirements = string.IsNullOrWhiteSpace(source.Requires)
                ? new AdvancedConditionSet()
                : OmniExpressionConverter.ConvertPowerRequirement(source.Requires).Requirements;
            power.HiddenPower = record.Visibility is RecordVisibility.HiddenDependency or RecordVisibility.DisplayOnly;
            power.IncludeFlag = record.Visibility == RecordVisibility.DisplayOnly;
            power.IsModified = false;
            power.IsNew = false;
            powers.Add(power);
        }

        var orderedPowers = powers
            .OrderBy(power => power.FullSetName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(power => power.Level)
            .ThenBy(power => placements.TryGetValue(CanonicalizeOmniFullName(power.FullName), out var placement)
                ? placement.SourceOrder
                : int.MaxValue)
            .ThenBy(power => power.FullName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var highWater = 0;
        if (previousCatalog is not null)
        {
            var previous = previousCatalog.Power
                .Where(power => power is not null && !string.IsNullOrWhiteSpace(power.FullName))
                .ToDictionary(power => power!.FullName, power => power!, StringComparer.OrdinalIgnoreCase);
            highWater = Math.Max(previousHighWater,
                previous.Values.Select(power => power.StaticIndex).DefaultIfEmpty(0).Max());
            var assigned = new HashSet<int>();
            foreach (var power in orderedPowers)
            {
                // The Omni definition replaces the old definition. Only its established
                // identity/index and a proven planner toggle default are inherited.
                if (previous.TryGetValue(power.FullName, out var old))
                {
                    power.StaticIndex = old.StaticIndex;
                    if (power.PowerType == Enums.ePowerType.Toggle && old.AlwaysToggle)
                        power.AlwaysToggle = true;
                }
                else
                {
                    power.StaticIndex = ++highWater;
                }
                if (power.StaticIndex < 0 || !assigned.Add(power.StaticIndex))
                    throw new InvalidDataException($"Current power '{power.FullName}' has a duplicate or invalid static index.");
            }
        }
        else if (homecomingSeed is null)
        {
            for (var index = 0; index < orderedPowers.Length; index++)
                orderedPowers[index].StaticIndex = index;
            highWater = Math.Max(0, orderedPowers.Length - 1);
        }
        else
        {
            var historical = UnambiguousHistoricalIndexes(homecomingSeed.Powers);
            var reviewed = ReviewedHomecomingSeedMoves(homecomingSeed, compatibility, records);
            foreach (var legacyUid in reviewed.LegacyUids)
                historical.Remove(legacyUid);
            var newContent = LoadHomecomingNewContentIndexes(homecomingSeed, "powers");
            highWater = Math.Max(homecomingSeed.Powers.Max(power => power.StaticIndex),
                newContent.Values.DefaultIfEmpty(0).Max());
            var assigned = new HashSet<int>();
            foreach (var power in orderedPowers)
            {
                var index = reviewed.TargetIndexes.TryGetValue(power.FullName, out var movedIndex)
                    ? movedIndex
                    : historical.TryGetValue(power.FullName, out var oldIndex)
                        ? oldIndex
                        : newContent.TryGetValue(power.FullName, out var registeredIndex)
                            ? registeredIndex
                            : throw new InvalidDataException(
                                $"Homecoming power '{power.FullName}' has no reviewed new-content static index. Add it to the pinned index registry before building an official database.");
                if (!assigned.Add(index))
                    throw new InvalidDataException($"Homecoming power static index {index} is assigned more than once.");
                power.StaticIndex = index;
            }

            // The 3.8 default-on choice is planner metadata, not a game effect.
            // Carry it only for a proven old identity that remains a selectable
            // Toggle. Auto powers already default on through build rules, while
            // current planner controls and hidden payloads own their own state.
            var selectable = records
                .Where(record => record.Visibility == RecordVisibility.Selectable)
                .Select(record => DataKey.Parse(record.Key).Identity)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var power in orderedPowers)
                if (power.PowerType == Enums.ePowerType.Toggle &&
                    selectable.Contains(power.FullName) &&
                    seededToggleDefaults.Contains(power.StaticIndex))
                    power.AlwaysToggle = true;
        }
        database.Power = orderedPowers.Cast<IPower?>().ToArray();
        return highWater;
    }

    private static HistoricalDatabaseEpoch LoadHomecomingCatalogSeed(
        ISet<int> seededToggleDefaults)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "DatabaseBuilderInputs", "Seed", "Homecoming");
        var manifestPath = Path.Combine(directory, "seed.json");
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException("The pinned Homecoming 3.8 seed manifest is missing.", manifestPath);
        var manifest = JObject.Parse(File.ReadAllText(manifestPath));
        if (manifest.Value<string>("provider") != "homecoming" || manifest.Value<string>("release") != "3.8.0.0")
            throw new InvalidDataException("The Homecoming seed manifest does not identify the reviewed 3.8 release.");
        var powerHash = VerifySeedFile(directory, manifest, "powerFile", "powerSha256");
        var enhancementHash = VerifySeedFile(directory, manifest, "enhancementFile", "enhancementSha256");
        var epoch = EmbeddedHistoricalIndexLayoutSource.Load(ProviderId.Homecoming)
            .Single(epoch => epoch.BuildVersions.Contains("3.8.0.0", StringComparer.OrdinalIgnoreCase) &&
                             epoch.Evidence.Any(evidence =>
                                 evidence.I12Sha256.Equals(powerHash, StringComparison.OrdinalIgnoreCase) &&
                                 evidence.EnhDbSha256.Equals(enhancementHash, StringComparison.OrdinalIgnoreCase)));
        // The historical epoch was extracted by a conservative byte scanner for
        // old build loading. The pinned catalog seed was read by the exact 3.8
        // binary model and retains every original row, including a duplicate UID.
        VerifySeedFile(directory, manifest, "catalogSeedFile", "catalogSeedSha256");
        var seedPath = Path.Combine(directory, manifest.Value<string>("catalogSeedFile")!);
        using var stream = File.OpenRead(seedPath);
        using var gzip = new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionMode.Decompress);
        using var text = new StreamReader(gzip);
        var catalog = JObject.Parse(text.ReadToEnd());
        if (catalog.Value<int>("SchemaVersion") != 1 ||
            catalog.Value<string>("Provider") != "homecoming" ||
            catalog.Value<string>("Release") != "3.8.0.0")
            throw new InvalidDataException("The pinned Homecoming catalog seed has an unknown schema or provenance.");
        var powers = ReadCatalogSeedEntries(catalog, "Powers", "FullName");
        var enhancements = ReadCatalogSeedEntries(catalog, "Enhancements", "UID");
        if (powers.Count != 10_986 || enhancements.Count != 1_345)
            throw new InvalidDataException("The pinned Homecoming catalog seed has an unexpected 3.8 record count.");
        VerifySeedIdentityCoverage(epoch.Powers, powers, "power");
        VerifySeedIdentityCoverage(epoch.Enhancements, enhancements, "enhancement");
        foreach (var row in (JArray)catalog["Powers"]!)
        {
            if (row["AlwaysToggle"]?.Type != JTokenType.Boolean)
                throw new InvalidDataException("The pinned Homecoming power seed has an invalid AlwaysToggle value.");
            if (row.Value<bool>("AlwaysToggle"))
                seededToggleDefaults.Add(row.Value<int>("StaticIndex"));
        }
        epoch.Powers = powers;
        epoch.Enhancements = enhancements;
        return epoch;
    }

    private static List<HistoricalIndexIdentity> ReadCatalogSeedEntries(JObject catalog, string section, string uidField)
    {
        var rows = catalog[section] as JArray ?? throw new InvalidDataException($"Homecoming catalog seed lacks {section}.");
        var entries = rows.Select(row => new HistoricalIndexIdentity
        {
            StaticIndex = row.Value<int>("StaticIndex"),
            LegacyUid = row.Value<string>(uidField) ?? string.Empty,
            DisplayName = row.Value<string>(section == "Powers" ? "DisplayName" : "Name") ?? string.Empty
        }).ToList();
        if (entries.Any(entry => entry.StaticIndex < 0 || string.IsNullOrWhiteSpace(entry.LegacyUid)) ||
            entries.Select(entry => entry.StaticIndex).Distinct().Count() != entries.Count)
            throw new InvalidDataException($"Homecoming catalog seed has invalid or duplicate {section} static indexes.");
        return entries;
    }

    private static void VerifySeedIdentityCoverage(IEnumerable<HistoricalIndexIdentity> scanned,
        IEnumerable<HistoricalIndexIdentity> catalog, string kind)
    {
        var complete = catalog.Select(entry => $"{entry.StaticIndex}|{entry.LegacyUid}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (scanned.Any(entry => !complete.Contains($"{entry.StaticIndex}|{entry.LegacyUid}")))
            throw new InvalidDataException($"The parsed Homecoming {kind} seed disagrees with reviewed historical MHD identity evidence.");
    }

    private static Dictionary<string, int> LoadHomecomingNewContentIndexes(HistoricalDatabaseEpoch seed, string section)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "DatabaseBuilderInputs", "Seed", "Homecoming");
        var manifest = JObject.Parse(File.ReadAllText(Path.Combine(directory, "seed.json")));
        VerifySeedFile(directory, manifest, "newContentIndexFile", "newContentIndexSha256");
        var path = Path.Combine(directory, manifest.Value<string>("newContentIndexFile")!);
        var root = JObject.Parse(File.ReadAllText(path));
        if (root.Value<int>("schemaVersion") != 1 || root.Value<string>("provider") != "homecoming")
            throw new InvalidDataException("The Homecoming new-content index registry has an unknown schema or provider.");
        var rows = root[section] as JArray ?? throw new InvalidDataException($"Homecoming index registry lacks {section}.");
        var historicalMaximum = section == "powers"
            ? seed.Powers.Max(entry => entry.StaticIndex)
            : seed.Enhancements.Max(entry => entry.StaticIndex);
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<int>();
        foreach (var row in rows)
        {
            var uid = row.Value<string>("uid") ?? string.Empty;
            var index = row.Value<int>("index");
            if (string.IsNullOrWhiteSpace(uid) || index <= historicalMaximum ||
                !result.TryAdd(uid, index) || !used.Add(index))
                throw new InvalidDataException($"Homecoming {section} index registry has a blank identity, duplicate assignment, or index inside the 3.8 range.");
        }
        return result;
    }

    private static string VerifySeedFile(string directory, JObject manifest, string fileField, string hashField)
    {
        var fileName = manifest.Value<string>(fileField) ?? string.Empty;
        if (fileName != Path.GetFileName(fileName) || string.IsNullOrWhiteSpace(fileName))
            throw new InvalidDataException($"The Homecoming seed has an invalid {fileField}.");
        var path = Path.Combine(directory, fileName);
        if (!File.Exists(path))
            throw new FileNotFoundException("The pinned Homecoming 3.8 seed file is missing.", path);
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        if (!hash.Equals(manifest.Value<string>(hashField), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The Homecoming 3.8 seed file '{fileName}' changed without review.");
        return hash;
    }

    private static Dictionary<string, int> UnambiguousHistoricalIndexes(IEnumerable<HistoricalIndexIdentity> entries) =>
        entries.GroupBy(entry => entry.LegacyUid, StringComparer.OrdinalIgnoreCase)
            .Where(group => !string.IsNullOrWhiteSpace(group.Key) && group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single().StaticIndex, StringComparer.OrdinalIgnoreCase);

    private static (Dictionary<string, int> TargetIndexes, HashSet<string> LegacyUids) ReviewedHomecomingSeedMoves(
        HistoricalDatabaseEpoch seed, LegacyCompatibilitySection compatibility,
        IReadOnlyCollection<PackageRecord> records)
    {
        var evidence = seed.Evidence.Single(item => item.BuildVersion == "3.8.0.0");
        var sourceHash = HistoricalTranslationCatalog.HashEvidence(evidence.I12Sha256, evidence.EnhDbSha256);
        var source = HistoricalTranslationCatalog.GetSources(ProviderId.Homecoming)
            .Single(item => item.Hash.Equals(sourceHash, StringComparison.OrdinalIgnoreCase) &&
                            item.ApplicationVersion == "3.8.0.0");
        var oldByUid = seed.Powers.GroupBy(item => item.LegacyUid, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.OrdinalIgnoreCase);
        var currentByKey = records.ToDictionary(item => item.Key, DataKeyComparer.Instance);
        var targetIndexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var legacyUids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in compatibility.ScopedTranslations.Rules.Where(rule =>
                     rule.Kind == LegacyRecordKind.Power &&
                     rule.ReferenceType.Equals("Uid", StringComparison.OrdinalIgnoreCase) &&
                     rule.SourceId.Equals(source.Id, StringComparison.OrdinalIgnoreCase) &&
                     rule.SourceHash.Equals(source.Hash, StringComparison.OrdinalIgnoreCase)))
        {
            if (!oldByUid.TryGetValue(rule.LegacyUid, out var old) ||
                !old.DisplayName.Equals(rule.LegacyDisplayName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Reviewed Homecoming 3.8 seed mapping '{rule.RuleId}' no longer matches its old identity.");
            if (rule.IntentionallyRetired)
            {
                // A removed power's UID may now name a different current power.
                // Reserve its old index and require the new power in the registry.
                if (!legacyUids.Add(rule.LegacyUid))
                    throw new InvalidDataException($"Homecoming 3.8 seed mapping '{rule.RuleId}' duplicates an old identity.");
                continue;
            }
            if (!currentByKey.TryGetValue(rule.TargetDataKey, out var target) ||
                !ScopedBuildTranslation.ComputeTargetIdentityHash(target)
                    .Equals(rule.TargetIdentityHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Reviewed Homecoming 3.8 seed mapping '{rule.RuleId}' no longer matches its old or current identity.");
            var currentUid = DataKey.Parse(rule.TargetDataKey).Identity;
            if (!legacyUids.Add(rule.LegacyUid) || !targetIndexes.TryAdd(currentUid, old.StaticIndex))
                throw new InvalidDataException($"Homecoming 3.8 seed mapping '{rule.RuleId}' duplicates an old or current power identity.");
        }
        // The existing reviewed legacy map also records old Mids names that no
        // longer exist in Omni (for example Dark_Mastery_Controller). Reuse
        // those exact old UID/index -> current ID decisions for the seed. A
        // version-scoped rule above takes precedence whenever a UID was reused.
        var currentUids = currentByKey.Keys.Select(key => DataKey.Parse(key).Identity)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var group in compatibility.Entries.Where(entry =>
                     entry.Kind == LegacyRecordKind.Power && entry.StaticIndex is >= 0 &&
                     entry.Status == LegacyResolutionStatus.Resolved &&
                     entry.Applicability == LegacyCompatibilityApplicability.BuildReferenceTranslation &&
                     !currentUids.Contains(entry.LegacyFullName) &&
                     !legacyUids.Contains(entry.LegacyFullName))
                     .GroupBy(entry => $"{entry.StaticIndex}|{entry.LegacyFullName}", StringComparer.OrdinalIgnoreCase))
        {
            if (group.Count() != 1) continue;
            var entry = group.Single();
            if (!oldByUid.TryGetValue(entry.LegacyFullName, out var old) ||
                old.StaticIndex != entry.StaticIndex ||
                !currentByKey.ContainsKey(entry.TargetDataKey) ||
                !DataKey.Parse(entry.TargetDataKey).Identity.Equals(entry.OriginalTarget, StringComparison.OrdinalIgnoreCase))
                continue;
            var targetUid = DataKey.Parse(entry.TargetDataKey).Identity;
            if (!targetIndexes.TryAdd(targetUid, old.StaticIndex))
                throw new InvalidDataException($"Homecoming 3.8 seed identity '{entry.LegacyFullName}' conflicts with another reviewed target '{targetUid}'.");
            legacyUids.Add(entry.LegacyFullName);
        }
        return (targetIndexes, legacyUids);
    }

    private sealed record PackagePowerPlacement(
        int SourceOrder,
        int AvailableLevel,
        bool HasPlannerAvailableLevel);

    internal static void ApplyPackagePowerProjections(Database database, ProviderPackage package)
    {
        var records = package.CreateRecordIndex();
        var importedPlannerControlKeys = package.PlannerState.Families
            .SelectMany(family => family.RequiredImportedControlPowerKeys)
            .ToHashSet(DataKeyComparer.Instance);
        var plannerControlKeys = package.PlannerState.Controls
            .Select(control => control.PowerKey)
            .ToHashSet(DataKeyComparer.Instance);
        // The Builder's reviewed planner_click_buff decision is the catalog
        // authority. This projection pass must not silently reclassify it from
        // only the shell's direct effects: a selected click can own a reviewed
        // ally emitter or other separately resolved self-buff payload.
        var powerByKey = database.Power
            .Where(power => power != null && !string.IsNullOrWhiteSpace(power.StableKey))
            .ToDictionary(power => power!.StableKey, power => power!, DataKeyComparer.Instance);
        foreach (var group in package.Projections.GroupBy(projection => projection.PowerKey, DataKeyComparer.Instance))
        {
            if (!powerByKey.TryGetValue(group.Key, out var power))
            {
                throw new InvalidDataException(
                    $"Projection group could not resolve compiled package power '{group.Key}' by stable key.");
            }

            // Planner-only/local-overlay powers can legitimately arrive without the legacy
            // FullSetName field even though their package projections contain the authoritative
            // container.  Do not construct a DataKey from an empty legacy field.
            var canonicalContainer = string.IsNullOrWhiteSpace(power.FullSetName)
                ? group
                    .Where(projection => projection.Surface == PlannerSurface.NormalPowerset &&
                                         !string.IsNullOrWhiteSpace(projection.ContainerKey))
                    .OrderBy(projection => projection.Order)
                    .ThenBy(projection => projection.ProjectionKey, DataKeyComparer.Instance)
                    .Select(projection => projection.ContainerKey)
                    .FirstOrDefault() ?? string.Empty
                : new DataKey("powerset", power.FullSetName).Value;
            var projections = group
                .OrderBy(projection => ProjectionPriority(projection, canonicalContainer))
                .ThenBy(projection => projection.Order)
                .ThenBy(projection => projection.ProjectionKey, DataKeyComparer.Instance)
                .ToArray();
            if (projections.Length == 0)
            {
                continue;
            }

            // A runtime power is the one canonical mechanics object.  Presentation is held by
            // RuntimeProjectionCatalog and may legitimately contain several surfaces for this
            // same object.  These legacy flags are therefore only a deterministic compatibility
            // projection; they must not be assigned once per entry (where the last entry won).
            var primary = projections[0];
            // CompilePackagePlannerState has already assigned the grid and visibility
            // of declared controls. A source projection may describe their hidden
            // provider record, but must not erase their reviewed planner placement.
            if (plannerControlKeys.Contains(group.Key))
                continue;
            // Record visibility is authoritative. Projections describe where a retained
            // record may be presented; they must never turn a hidden dependency into a
            // pickable runtime power. Imported planner controls are the one explicit
            // package-owned exception: their family contract intentionally promotes an
            // auto-issued provider power into the form-state UI.
            if (records.TryGetValue(group.Key, out var record) && record.Kind == RecordKind.Power)
            {
                power.HiddenPower = record.Visibility is RecordVisibility.HiddenDependency or RecordVisibility.DisplayOnly &&
                                    !importedPlannerControlKeys.Contains(record.Key);
            }
            power.IncludeFlag = primary.Surface != PlannerSurface.NormalPowerset;
            power.InherentType = ProjectionGridType(primary.Surface);
            power.ShowInSpecialPowerPicker = projections.Any(projection =>
                projection.Selectable && IsSpecialPickerSurface(projection.Surface));
        }
    }

    private static ImportedAutoGrantPolicy ReadAutoGrantPolicy(PackageRecord record)
    {
        var value = record.Properties.FirstOrDefault(property =>
            property.Name.Equals("planner_auto_grant_policy", StringComparison.OrdinalIgnoreCase))?.Value;
        if (value == null)
            return ImportedAutoGrantPolicy.Default;
        if (value.Kind != DataValueKind.String)
            throw new InvalidDataException(
                $"Power '{record.Key}' property 'planner_auto_grant_policy' must be a string.");
        return value.StringValue.Trim().ToLowerInvariant() switch
        {
            "after_any_primary_choice" => ImportedAutoGrantPolicy.AfterAnyPrimaryChoice,
            "always" => ImportedAutoGrantPolicy.Always,
            "after_required_powerset_choice" => ImportedAutoGrantPolicy.AfterRequiredPowersetChoice,
            "after_required_power" => ImportedAutoGrantPolicy.AfterRequiredPower,
            _ => throw new InvalidDataException(
                $"Power '{record.Key}' has unsupported planner auto-grant policy '{value.StringValue}'.")
        };
    }

    private static string[] ReadAutoGrantRequirements(PackageRecord record, ImportedAutoGrantPolicy policy)
    {
        var value = record.Properties.FirstOrDefault(property =>
            property.Name.Equals("planner_auto_grant_requirements", StringComparison.OrdinalIgnoreCase))?.Value;
        if (policy is not (ImportedAutoGrantPolicy.AfterRequiredPowersetChoice or ImportedAutoGrantPolicy.AfterRequiredPower))
        {
            if (value != null)
                throw new InvalidDataException($"Power '{record.Key}' has planner auto-grant requirements without a prerequisite policy.");
            return [];
        }

        var requiredKind = policy == ImportedAutoGrantPolicy.AfterRequiredPower ? "power" : "powerset";
        if (value?.Kind != DataValueKind.List || value.Items.Count == 0 ||
            value.Items.Any(item => item.Kind != DataValueKind.String ||
                                    !DataKey.TryParse(item.StringValue, out var key) ||
                                    !key.Kind.Equals(requiredKind, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"Power '{record.Key}' requires one or more stable {requiredKind} auto-grant prerequisites.");

        var keys = value.Items.Select(item => DataKey.Parse(item.StringValue).Value).ToArray();
        if (keys.Distinct(DataKeyComparer.Instance).Count() != keys.Length ||
            policy == ImportedAutoGrantPolicy.AfterRequiredPower && keys.Length != 1)
            throw new InvalidDataException($"Power '{record.Key}' has duplicate or ambiguous auto-grant prerequisites.");
        return keys;
    }

    private static bool ReadPlannerClickBuff(PackageRecord record)
    {
        var value = record.Properties.FirstOrDefault(property =>
            property.Name.Equals("planner_click_buff", StringComparison.OrdinalIgnoreCase))?.Value;
        if (value == null)
            return false;
        if (value.Kind != DataValueKind.Boolean)
            throw new InvalidDataException(
                $"Power '{record.Key}' property 'planner_click_buff' must be a boolean.");
        return value.BooleanValue;
    }

    private static void ApplyPackageAutoGrantPolicy(Power power, PackageRecord record)
    {
        var policy = ReadAutoGrantPolicy(record);
        power.Acquisition = power.Acquisition with
        {
            PlannerAutoGrantPolicy = policy,
            PlannerAutoGrantRequirementKeys = ReadAutoGrantRequirements(record, policy).ToImmutableArray()
        };
    }

    private static int ProjectionPriority(PowerProjection projection, string canonicalContainer)
    {
        var canonical = DataKeyComparer.Instance.Equals(projection.ContainerKey, canonicalContainer);
        if (canonical && projection.Surface == PlannerSurface.NormalPowerset && projection.Selectable)
        {
            return 0;
        }
        if (projection.Surface == PlannerSurface.FormState)
        {
            return 1;
        }
        if (canonical && projection.Surface == PlannerSurface.NormalPowerset)
        {
            return 2;
        }
        if (canonical)
        {
            return 3;
        }
        if (projection.Surface == PlannerSurface.NormalPowerset)
        {
            return 4;
        }
        return 5 + (int)projection.Surface;
    }

    private static bool IsSpecialPickerSurface(PlannerSurface surface) => surface is
        PlannerSurface.Accolade or PlannerSurface.Prestige or PlannerSurface.Temporary or PlannerSurface.DayJob;

    private static Enums.eGridType ProjectionGridType(PlannerSurface surface) => surface switch
    {
        PlannerSurface.Accolade => Enums.eGridType.Accolade,
        PlannerSurface.Incarnate => Enums.eGridType.Incarnate,
        PlannerSurface.Prestige => Enums.eGridType.Prestige,
        PlannerSurface.Temporary or PlannerSurface.DayJob => Enums.eGridType.Temp,
        PlannerSurface.Pet => Enums.eGridType.Pet,
        PlannerSurface.Class => Enums.eGridType.Class,
        PlannerSurface.Power => Enums.eGridType.Power,
        // None is the legacy runtime marker for an ordinary selectable power that occupies
        // its owning powerset.  Powerset is an inherent-grid presentation marker used by
        // explicit form/state mirrors.  Treating NormalPowerset as Powerset causes saved
        // selectable powers (for example Flight.Afterburner) to be reloaded as grants.
        PlannerSurface.NormalPowerset => Enums.eGridType.None,
        PlannerSurface.FormState => Enums.eGridType.Powerset,
        _ => Enums.eGridType.Inherent
    };

    private static string SafeProviderText(string? value, params string?[] fallbacks) =>
        IsUnresolvedMessageToken(value) ? FirstNonEmpty(fallbacks) : FirstNonEmpty(value, fallbacks.FirstOrDefault());

    private static string SafeProviderDescription(string? value) =>
        IsUnresolvedMessageToken(value) ? "Description unavailable from the provider message store." : value ?? string.Empty;

    private static bool IsUnresolvedMessageToken(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length > 1 && value[0] == 'P' && value[1..].All(char.IsDigit);

    private static void CompileEntities(Database database, IEnumerable<PackageRecord> sourceRecords)
    {
        var entities = new List<SummonedEntity>();
        foreach (var record in sourceRecords)
        {
            var source = DeserializeRecord<OmniEntityDefinition>(record);
            if (source == null)
            {
                continue;
            }

            var uid = FirstNonEmpty(source.InternalName, source.Name, record.InternalName, DataKey.Parse(record.Key).Identity);
            if (string.IsNullOrWhiteSpace(uid))
            {
                continue;
            }

            // Package compilation must be isolated from the active provider session.
            // The legacy AddEntity helper scans DatabaseAPI.Database to invent a UID;
            // the package already supplies a stable entity identity, so construct it directly.
            var entity = SummonedEntity.CreateDetached();
            entity.UID = uid;
            entity.DisplayName = FirstNonEmpty(source.DisplayName, source.Name, uid);
            entity.ClassName = source.ClassId;
            entity.PowersetFullName = (source.PowerReferences ?? [])
                .Where(reference => !string.IsNullOrWhiteSpace(reference.PowerCategory) && !string.IsNullOrWhiteSpace(reference.PowerSet))
                .Select(reference => CanonicalizeOmniFullName($"{reference.PowerCategory}.{reference.PowerSet}"))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            entity.UpgradePowerFullName = [];
            entity.EntityType = IsRealPet(source)
                ? source.PetCommandability > 0 ? Enums.eSummonEntity.Henchman : Enums.eSummonEntity.Pet
                : Enums.eSummonEntity.PseudoPet;
            entities.Add(entity);
        }

        database.Entities = entities.OrderBy(entity => entity.UID, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static bool IsRealPet(OmniEntityDefinition entity)
    {
        var loweredName = entity.InternalName.ToLowerInvariant();
        var loweredAi = entity.AiConfig.ToLowerInvariant();
        var hasPseudoName = PseudoPetNameFragments.Any(fragment => loweredName.Contains(fragment) || loweredAi.Contains(fragment));
        var hasPowers = entity.PowerIds.Count > 0 || entity.PowerReferences.Count > 0;
        var hasRealPetClass = entity.ClassId.Contains("Pet", StringComparison.OrdinalIgnoreCase) ||
                              entity.ClassId.Contains("Henchman", StringComparison.OrdinalIgnoreCase);
        var hasPetAi = loweredAi.StartsWith("pets_", StringComparison.OrdinalIgnoreCase);
        var hasIgnoredAi = loweredAi.Contains("ignore", StringComparison.OrdinalIgnoreCase);
        var hasScopedRealPetPowers = entity.PowerIds
            .Select(power => power.Trim().StartsWith("power:", StringComparison.OrdinalIgnoreCase) ? power.Trim()["power:".Length..] : power.Trim())
            .Any(power => RealPetPowerPrefixes.Any(prefix => power.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));

        // Fly Trap is a persistent combat pet despite the otherwise pseudopet-like name.
        if (entity.InternalName.Equals("Pets_Fly_Trap", StringComparison.OrdinalIgnoreCase) &&
            entity.CanZone && hasPowers && hasRealPetClass && hasPetAi && !hasIgnoredAi)
            return true;
        if (hasPseudoName && entity.PetCommandability <= 0)
            return false;
        if (entity.PetCommandability > 0)
            return true;
        return hasPowers && hasRealPetClass && hasPetAi && !hasIgnoredAi;
    }

    private static void ApplyPackagePseudoPetAbsorptionFlags(Database database)
    {
        var pseudoPetEntityKeys = database.Entities
            .Where(entity => entity.IsPseudoPet && !string.IsNullOrWhiteSpace(entity.UID))
            .Select(entity => entity.UID)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (pseudoPetEntityKeys.Count == 0)
            return;

        foreach (var power in database.Power.Where(power => power != null).Cast<IPower>())
        {
            var createsPseudoPet = power.Effects.Any(effect =>
                effect.EffectType == Enums.eEffectType.EntCreate &&
                !string.IsNullOrWhiteSpace(effect.Summon) &&
                pseudoPetEntityKeys.Contains(effect.Summon));
            if (!createsPseudoPet)
                continue;

            power.AbsorbSummonEffects = true;
            power.AbsorbSummonAttributes = true;
        }
    }

    private static void CompileEnhancementMetadata(
        Database database,
        IEnumerable<PackageRecord> records,
        bool strictRelease)
    {
        var metadata = database.EnhancementImportMetadata;
        foreach (var record in records.Where(record => record.Kind is RecordKind.CalculationRule or RecordKind.Metadata))
        {
            var value = RecordObject(record);
            switch (record.InternalName.ToLowerInvariant())
            {
                case "enhancement_diversification":
                    metadata.EnhancementDiversification = value;
                    ApplyDiversificationThresholds(database, value);
                    break;
                case "enhancement_effectiveness":
                    metadata.EnhancementEffectiveness = value;
                    break;
                case "enhancement_exemplar_scaling":
                    metadata.EnhancementExemplarScaling = value;
                    break;
                case "enhancement_set_groups":
                    metadata.EnhancementSetGroups = value;
                    break;
                case "set_conversions":
                    metadata.SetConversions = value;
                    break;
            }
        }

        ApplyProviderEnhancementScales(database, strictRelease);
    }

    private static void ApplyDiversificationThresholds(Database database, JObject source)
    {
        var schedules = new Dictionary<Enums.eSchedule, float[]>();
        float[]? defaultThresholds = null;
        foreach (var rule in (source["rules"] as JArray)?.OfType<JObject>() ?? [])
        {
            var thresholds = (rule["attribute_rules"] as JArray)?
                .OfType<JObject>()
                .SelectMany(attributeRule => (attributeRule["returns"] as JArray)?.OfType<JObject>() ?? [])
                .Take(3)
                .Select(entry => entry.Value<float?>("start") ?? -1f)
                .ToArray();
            if (thresholds is not { Length: 3 } || thresholds.Any(value => value < 0f))
            {
                continue;
            }

            if (rule.Value<bool?>("is_default") == true)
            {
                defaultThresholds = thresholds;
            }

            foreach (var boostKey in (rule["boosts"] as JArray)?.Values<string>() ?? [])
            {
                if (!string.IsNullOrWhiteSpace(boostKey) &&
                    EnhancementBoostClassResolver.TryResolveScheduleForBoostKey(boostKey, out var schedule))
                {
                    schedules[schedule] = thresholds;
                }
            }
        }

        for (var scheduleIndex = 0; scheduleIndex < 4; scheduleIndex++)
        {
            var schedule = (Enums.eSchedule)scheduleIndex;
            var thresholds = schedules.GetValueOrDefault(schedule) ?? defaultThresholds;
            if (thresholds is { Length: 3 })
            {
                database.MultED[scheduleIndex] = thresholds.ToArray();
            }
        }
    }

    private static void ApplyProviderEnhancementScales(Database database, bool required)
    {
        var namedTables = database.ClassAttributes.Values
            .SelectMany(table => table.NamedTables)
            .GroupBy(table => table.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();
        var scheduleSuffixes = new[] { "33", "20", "40", "60" };
        var scheduleTables = scheduleSuffixes
            .Select(suffix => namedTables
                .Where(table => table.Key.EndsWith($"Boosts_{suffix}", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(table => table.Key.StartsWith("Melee_", StringComparison.OrdinalIgnoreCase))
                .ThenBy(table => table.Key, StringComparer.OrdinalIgnoreCase)
                .Select(table => table.Value)
                .FirstOrDefault())
            .ToArray();

        if (scheduleTables.Any(table => table is not { Length: > 9 }))
        {
            if (required)
            {
                throw new InvalidDataException("The provider class tables do not contain all four enhancement schedule tables.");
            }
            return;
        }

        for (var schedule = 0; schedule < 4; schedule++)
        {
            var source = scheduleTables[schedule]!;
            var trainingScale = source[0];
            database.MultTO[0][schedule] = trainingScale;
            database.MultDO[0][schedule] = trainingScale * 2f;
            database.MultSO[0][schedule] = trainingScale * 4f;
            database.MultHO[0][schedule] = trainingScale * 4f;
            for (var level = 0; level < database.MultIO.Length; level++)
            {
                database.MultIO[level][schedule] = level < 9
                    ? 0f
                    : source[Math.Min(level, source.Length - 1)];
            }
        }
    }

    private static T? DeserializeRecord<T>(PackageRecord record) where T : class
    {
        var value = RecordObject(record);
        if (typeof(T) == typeof(OmniEnhancementSetDefinition) && value["boost_lists"] is JArray boostLists)
        {
            value["boost_lists"] = new JArray(boostLists
                .DescendantsAndSelf()
                .OfType<JValue>()
                .Where(item => item.Type == JTokenType.String)
                .Select(item => item.Value<string>())
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Distinct(StringComparer.OrdinalIgnoreCase));
        }
        return value.ToObject<T>(PackageJsonSerializer.Value!);
    }

    private static JObject RecordObject(PackageRecord record)
    {
        return new JObject(record.Properties.Select(property => new JProperty(property.Name, ToJToken(property.Value))));
    }

    private static JToken ToJToken(DataValue value)
    {
        return value.Kind switch
        {
            DataValueKind.Null => JValue.CreateNull(),
            DataValueKind.Boolean => new JValue(value.BooleanValue),
            DataValueKind.Integer => new JValue(value.IntegerValue),
            DataValueKind.Number => new JValue(value.NumberValue),
            DataValueKind.String => new JValue(value.StringValue),
            DataValueKind.List => new JArray(value.Items.Select(ToJToken)),
            DataValueKind.Object => new JObject(value.Properties.Select(property => new JProperty(property.Name, ToJToken(property.Value)))),
            _ => JValue.CreateNull()
        };
    }
}
