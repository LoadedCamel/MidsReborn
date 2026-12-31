using System.Buffers;
using System.IO.Compression;
using System.Text;
using System.Security.Cryptography;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Utils;
using MidsReborn.Data;
using Newtonsoft.Json;

namespace Mids_Reborn.Core.DatabaseSessions;

internal static class LocalDatabaseSnapshotCodec
{
    /// <summary>
    /// Creates the editor's isolated typed database by round-tripping one runtime record at a
    /// time. This uses the same binary contracts as package snapshots while avoiding both a
    /// generic source graph and a complete in-memory serialized snapshot.
    /// </summary>
    public static Database CloneForEditor(Database source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var clone = source.CreateLocalEditorShell();
        using var recordBuffer = new MemoryStream();
        var stringPool = new Dictionary<ulong, List<string>>();
        clone.Classes = source.Classes.Select(value =>
            Clone(value, WriteArchetype, reader => new Archetype(reader), recordBuffer, stringPool)).ToArray();
        clone.Powersets = source.Powersets
            .Where(value => value != null)
            .Select(value => (IPowerset?)Clone(value!, WritePowerset, reader => new Powerset(reader), recordBuffer, stringPool))
            .ToArray();
        var clonedPowerCount = 0;
        clone.Power = source.Power
            .Where(value => value != null)
            .Select(value =>
            {
                var power = Clone(value!, WritePower, reader => new Power(reader), recordBuffer, stringPool);
                power.StableKey = value!.StableKey;
                if (value is Power definition)
                {
                    power.AttachPlannerInputs(
                        definition.PlannerInputDefinitions,
                        definition.PlannerInputBindings);
                    power.AttachPackagePowerMetadata(
                        definition.CompiledChoiceGroup,
                        definition.PrimaryPayloadPowerKey);
                    power.AttachPlannerStateMetadata(definition.PlannerStateMetadata);
                }
                if (++clonedPowerCount % 1024 == 0)
                    GC.Collect(0, GCCollectionMode.Optimized, blocking: true, compacting: false);
                return (IPower?)power;
            })
            .ToArray();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
        GC.WaitForPendingFinalizers();
        clone.Entities = source.Entities
            .Select(value => Clone(value, WriteEntity, reader => new SummonedEntity(reader), recordBuffer, stringPool))
            .ToArray();
        clone.Enhancements = source.Enhancements
            .Select(value => (IEnhancement)Clone(value, WriteEnhancement, reader => new Enhancement(reader), recordBuffer, stringPool))
            .ToArray();
        clone.EnhancementSets = new EnhancementSetCollection();
        clone.EnhancementSets.AddRange(source.EnhancementSets
            .Select(value => Clone(value, WriteEnhancementSet, reader => new EnhancementSet(reader), recordBuffer, stringPool)));
        clone.Recipes = source.Recipes
            .Select(value => Clone(value, WriteRecipe, reader => new Recipe(reader), recordBuffer, stringPool))
            .ToArray();
        clone.Salvage = source.Salvage
            .Select(value => Clone(value, WriteSalvage, reader => new Salvage(reader), recordBuffer, stringPool))
            .ToArray();
        clone.EnhancementClasses = source.EnhancementClasses
            .Select(item => new Enums.sEnhClass
            {
                ID = item.ID,
                Name = item.Name,
                ShortName = item.ShortName,
                ClassID = item.ClassID,
                Desc = item.Desc
            })
            .ToArray();
        clone.SetTypes = source.SetTypes
            .Select(item => new TypeGrade
            {
                Index = item.Index,
                Name = item.Name,
                ShortName = item.ShortName,
                Description = item.Description
            })
            .ToList();
        clone.SetTypeStringLong = clone.SetTypes.Select(item => item.Name).ToArray();
        clone.SetTypeStringShort = clone.SetTypes.Select(item => item.ShortName).ToArray();
        var runtimeMetadata = CaptureRuntimeMetadata(source);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
        GC.WaitForPendingFinalizers();
        ApplyRuntimeMetadata(runtimeMetadata, clone);
        runtimeMetadata = [];
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
        GC.WaitForPendingFinalizers();
        clone.Loading = true;
        return clone;
    }

    public static ServerData CloneServerData(ServerData source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return JsonConvert.DeserializeObject<ServerData>(JsonConvert.SerializeObject(source, Formatting.None))
               ?? throw new InvalidDataException("The runtime server data could not be cloned for editing.");
    }

    /// <summary>
    /// Give the direct import and editor the same positional IDs that a canonical runtime
    /// snapshot will have after it is read back. Names and stable keys decide the order;
    /// legacy StaticIndex values remain untouched for old build-file resolution.
    /// </summary>
    internal static void CanonicalizeRuntimeLinkOrder(ProviderPackage package, Database database)
    {
        if (database.Powersets.Any(set => set is null) || database.Power.Any(power => power is null))
            throw new InvalidDataException(
                "The runtime catalog contains sparse power or powerset slots; canonical ordering would discard their historical positions.");
        var resolver = new StableRecordResolver(package.Records, database);
        T[] Ordered<T>(IEnumerable<T> values, RecordKind kind) where T : class => values
            .Select(value => (Value: value, Key: resolver.Resolve(kind, value).Key))
            .OrderBy(item => item.Key, DataKeyComparer.Instance)
            .Select(item => item.Value)
            .ToArray();

        database.Classes = Ordered(database.Classes, RecordKind.Archetype);
        database.Powersets = Ordered(database.Powersets.OfType<IPowerset>(), RecordKind.Powerset);
        database.Power = Ordered(database.Power.OfType<IPower>(), RecordKind.Power);
        database.Entities = Ordered(database.Entities, RecordKind.Entity);
        database.Enhancements = Ordered(database.Enhancements, RecordKind.Enhancement);
        var sets = Ordered(database.EnhancementSets, RecordKind.EnhancementSet);
        database.EnhancementSets.Clear();
        database.EnhancementSets.AddRange(sets);
    }

    public static LocalDatabaseEditSection Capture(
        ProviderPackage package,
        Database database,
        ServerData serverData,
        IReadOnlySet<string>? projectionChangedKeys = null)
    {
        var resolver = new StableRecordResolver(package.Records, database);
        var section = new LocalDatabaseEditSection
        {
            Issue = database.Issue,
            PageVolume = database.PageVol,
            PageVolumeText = database.PageVolText,
            DatabaseVersion = database.Version.ToString(),
            DatabaseDate = database.Date == DateTime.MinValue
                ? string.Empty
                : DateOnly.FromDateTime(database.Date).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ServerDataJson = JsonConvert.SerializeObject(serverData, Formatting.None),
            EffectIds = database.EffectIds.ToList(),
            RuntimeMetadata = CaptureRuntimeMetadata(database)
        };
        section.EnhancementClasses.AddRange(CaptureEnhancementClasses(database));
        section.EnhancementSetTypes.AddRange(CaptureEnhancementSetTypes(database));
        Add(section, resolver, RecordKind.Archetype, database.Classes.Cast<object>(), WriteArchetype);
        Add(section, resolver, RecordKind.Powerset, database.Powersets.Where(value => value != null).Cast<object>(), WritePowerset);
        Add(section, resolver, RecordKind.Power, database.Power.Where(value => value != null).Cast<object>(), WritePower);
        Add(section, resolver, RecordKind.Entity, database.Entities.Cast<object>(), WriteEntity);
        Add(section, resolver, RecordKind.Enhancement, database.Enhancements.Cast<object>(), WriteEnhancement);
        Add(section, resolver, RecordKind.EnhancementSet, database.EnhancementSets.Cast<object>(), WriteEnhancementSet);
        Add(section, resolver, RecordKind.Recipe, database.Recipes.Cast<object>(), WriteRecipe);
        Add(section, resolver, RecordKind.Salvage, database.Salvage.Cast<object>(), WriteSalvage);
        section.Projections = BuildProjections(package, database, resolver, projectionChangedKeys);
        section.Canonicalize();
        return section;
    }

    public static void Apply(
        ProviderPackage package,
        Database database,
        ref ServerData serverData)
    {
        Apply(package.LocalEdits, database, ref serverData);
    }

    public static void Apply(
        LocalDatabaseEditSection section,
        Database database,
        ref ServerData serverData)
    {
        if (!section.HasContent) return;
        ApplyRecords(section, database);
        ApplyMetadata(section, database, ref serverData);
    }

    public static void ApplyRecords(
        LocalDatabaseEditSection section,
        Database database,
        IDictionary<ulong, List<string>>? stringPool = null)
    {
        if (section.Records.Count == 0) return;
        var grouped = section.Records.GroupBy(record => record.Kind).ToDictionary(group => group.Key, group => group.ToArray());
        if (grouped.TryGetValue(RecordKind.Archetype, out var archetypes))
            database.Classes = archetypes.Select(record => Read(record, reader => new Archetype(reader), stringPool)).ToArray();
        if (grouped.TryGetValue(RecordKind.Powerset, out var powersets))
            database.Powersets = powersets.Select(record => (IPowerset?)Read(record, reader => new Powerset(reader), stringPool)).ToArray();
        if (grouped.TryGetValue(RecordKind.Power, out var powers))
            database.Power = powers.Select(record =>
            {
                var power = Read(record, reader => new Power(reader), stringPool);
                if (!power.HasDirectRuntimeSemantics)
                    throw new InvalidDataException($"Runtime power '{record.Key}' has no direct catalog semantics.");
                power.StableKey = record.Key;
                return (IPower?)power;
            }).ToArray();
        if (grouped.TryGetValue(RecordKind.Entity, out var entities))
            database.Entities = entities.Select(record => Read(record, reader => new SummonedEntity(reader), stringPool)).ToArray();
        if (grouped.TryGetValue(RecordKind.Enhancement, out var enhancements))
            database.Enhancements = enhancements.Select(record => (IEnhancement)Read(record, reader => new Enhancement(reader), stringPool)).ToArray();
        if (grouped.TryGetValue(RecordKind.EnhancementSet, out var sets))
        {
            var collection = new EnhancementSetCollection();
            collection.AddRange(sets.Select(record => Read(record, reader => new EnhancementSet(reader), stringPool)));
            database.EnhancementSets = collection;
        }
        if (grouped.TryGetValue(RecordKind.Recipe, out var recipes))
            database.Recipes = recipes.Select(record => Read(record, reader => new Recipe(reader), stringPool)).ToArray();
        if (grouped.TryGetValue(RecordKind.Salvage, out var salvage))
            database.Salvage = salvage.Select(record => Read(record, reader => new Salvage(reader), stringPool)).ToArray();
        // Snapshot canonicalization can reorder records. Material names remain authoritative;
        // cached/editor positional indexes must be rebound to the restored collection.
        var materialIndexes = database.Salvage.Select((item, index) => (item.InternalName, index))
            .Where(item => !string.IsNullOrWhiteSpace(item.InternalName))
            .GroupBy(item => item.InternalName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().index, StringComparer.OrdinalIgnoreCase);
        foreach (var recipe in database.Recipes)
        foreach (var entry in recipe.Item)
            entry.SalvageIdx = entry.Salvage.Select(name =>
                !string.IsNullOrWhiteSpace(name) && materialIndexes.TryGetValue(name, out var index) ? index : -1).ToArray();
    }

    public static void ApplyMetadata(
        LocalDatabaseEditSection section,
        Database database,
        ref ServerData serverData)
    {
        if (section.EnhancementClasses.Count > 0)
        {
            database.EnhancementClasses = section.EnhancementClasses.Select(item => new Enums.sEnhClass
            {
                ID = item.Id,
                Name = item.Name,
                ShortName = item.ShortName,
                ClassID = item.ClassId,
                Desc = item.Description
            }).ToArray();
        }
        if (section.EnhancementSetTypes.Count > 0)
        {
            database.SetTypes = section.EnhancementSetTypes
                .OrderBy(item => item.Index)
                .Select(item => new TypeGrade
                {
                    Index = item.Index,
                    Name = item.Name,
                    ShortName = item.ShortName,
                    Description = item.Description
                })
                .ToList();
            database.SetTypeStringLong = database.SetTypes.Select(item => item.Name).ToArray();
            database.SetTypeStringShort = database.SetTypes.Select(item => item.ShortName).ToArray();
        }
        database.Issue = section.Issue;
        database.PageVol = section.PageVolume;
        database.PageVolText = section.PageVolumeText;
        if (Version.TryParse(section.DatabaseVersion, out var version)) database.Version = version;
        if (DateOnly.TryParseExact(section.DatabaseDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var date))
            database.Date = date.ToDateTime(TimeOnly.MinValue);
        database.EffectIds = section.EffectIds.ToList();
        if (section.RuntimeMetadata.Length > 0)
            ApplyRuntimeMetadata(section.RuntimeMetadata, database);
        if (!string.IsNullOrWhiteSpace(section.ServerDataJson))
            serverData = JsonConvert.DeserializeObject<ServerData>(section.ServerDataJson)
                         ?? throw new InvalidDataException("The local database server-data edit is invalid.");
    }

    public static IReadOnlyCollection<string> ChangedKeys(
        LocalDatabaseEditSection before,
        LocalDatabaseEditSection after)
    {
        var old = before.Records.ToDictionary(record => record.Key, DataKeyComparer.Instance);
        var currentKeys = after.Records.Select(record => record.Key).ToHashSet(DataKeyComparer.Instance);
        var changed = after.Records
            .Where(record => !old.TryGetValue(record.Key, out var previous) || !PayloadsEqual(previous, record))
            .Select(record => record.Key)
            .Concat(old.Keys.Where(key => !currentKeys.Contains(key)))
            .ToList();

        if (before.Issue != after.Issue ||
            before.PageVolume != after.PageVolume ||
            !string.Equals(before.PageVolumeText, after.PageVolumeText, StringComparison.Ordinal) ||
            !string.Equals(before.DatabaseVersion, after.DatabaseVersion, StringComparison.Ordinal) ||
            !string.Equals(before.DatabaseDate, after.DatabaseDate, StringComparison.Ordinal))
            changed.Add("local-edit:database-identity");

        if (!string.Equals(before.ServerDataJson, after.ServerDataJson, StringComparison.Ordinal))
            changed.Add("local-edit:server-data");
        if (!before.EffectIds.SequenceEqual(after.EffectIds, StringComparer.Ordinal))
            changed.Add("local-edit:effect-ids");
        if (!EnhancementClassesEqual(before.EnhancementClasses, after.EnhancementClasses))
            changed.Add("local-edit:enhancement-classes");
        if (!EnhancementSetTypesEqual(before.EnhancementSetTypes, after.EnhancementSetTypes))
            changed.Add("local-edit:enhancement-set-types");
        if (!ProjectionsEqual(before.Projections, after.Projections))
            changed.Add("local-edit:power-projections");
        if (!before.RuntimeMetadata.AsSpan().SequenceEqual(after.RuntimeMetadata))
            changed.Add("local-edit:runtime-metadata");

        return changed
            .Distinct(DataKeyComparer.Instance)
            .OrderBy(key => key, DataKeyComparer.Instance)
            .ToArray();
    }

    public static IReadOnlyDictionary<string, string> CaptureFingerprints(LocalDatabaseEditSection snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var result = new Dictionary<string, string>(DataKeyComparer.Instance);
        foreach (var record in snapshot.Records)
        {
            var payloadHash = PayloadHash(record);
            result[record.Key] = $"{record.Kind}|{record.LocalAddition}|{record.PlacementKey}|{payloadHash}";
        }
        result["local-edit:database-identity"] = Fingerprint(
            $"{snapshot.Issue}|{snapshot.PageVolume}|{snapshot.PageVolumeText}|{snapshot.DatabaseVersion}|{snapshot.DatabaseDate}");
        result["local-edit:server-data"] = Fingerprint(snapshot.ServerDataJson);
        result["local-edit:effect-ids"] = Fingerprint(string.Join('\n', snapshot.EffectIds));
        result["local-edit:enhancement-classes"] = Fingerprint(
            JsonConvert.SerializeObject(snapshot.EnhancementClasses, Formatting.None));
        result["local-edit:enhancement-set-types"] = Fingerprint(
            JsonConvert.SerializeObject(snapshot.EnhancementSetTypes, Formatting.None));
        result["local-edit:power-projections"] = Fingerprint(
            JsonConvert.SerializeObject(snapshot.Projections, Formatting.None));
        result["local-edit:runtime-metadata"] = Convert.ToHexString(
            SHA256.HashData(snapshot.RuntimeMetadata)).ToLowerInvariant();
        return result;
    }

    /// <summary>
    /// Captures the editor's clean-state hashes without materializing a second serialized copy of
    /// the complete database. Records are serialized and hashed one at a time, bounding transient
    /// memory to the largest individual record instead of the sum of every power and effect.
    /// </summary>
    public static IReadOnlyDictionary<string, string> CaptureFingerprints(
        ProviderPackage package,
        Database database,
        ServerData serverData,
        IReadOnlySet<string>? projectionChangedKeys = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(serverData);

        var resolver = new StableRecordResolver(package.Records, database);
        var result = new Dictionary<string, string>(DataKeyComparer.Instance);
        AddFingerprints(result, resolver, RecordKind.Archetype, database.Classes.Cast<object>(), WriteArchetype);
        AddFingerprints(result, resolver, RecordKind.Powerset,
            database.Powersets.Where(value => value != null).Cast<object>(), WritePowerset);
        AddFingerprints(result, resolver, RecordKind.Power,
            database.Power.Where(value => value != null).Cast<object>(), WritePower);
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
        GC.WaitForPendingFinalizers();
        AddFingerprints(result, resolver, RecordKind.Entity, database.Entities.Cast<object>(), WriteEntity);
        AddFingerprints(result, resolver, RecordKind.Enhancement, database.Enhancements.Cast<object>(), WriteEnhancement);
        AddFingerprints(result, resolver, RecordKind.EnhancementSet,
            database.EnhancementSets.Cast<object>(), WriteEnhancementSet);
        AddFingerprints(result, resolver, RecordKind.Recipe, database.Recipes.Cast<object>(), WriteRecipe);
        AddFingerprints(result, resolver, RecordKind.Salvage, database.Salvage.Cast<object>(), WriteSalvage);

        result["local-edit:database-identity"] = Fingerprint(
            $"{database.Issue}|{database.PageVol}|{database.PageVolText}|{database.Version}|" +
            (database.Date == DateTime.MinValue
                ? string.Empty
                : DateOnly.FromDateTime(database.Date).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
        result["local-edit:server-data"] = Fingerprint(JsonConvert.SerializeObject(serverData, Formatting.None));
        result["local-edit:effect-ids"] = Fingerprint(string.Join('\n', database.EffectIds));
        result["local-edit:enhancement-classes"] = Fingerprint(
            JsonConvert.SerializeObject(CaptureEnhancementClasses(database), Formatting.None));
        result["local-edit:enhancement-set-types"] = Fingerprint(
            JsonConvert.SerializeObject(CaptureEnhancementSetTypes(database), Formatting.None));
        result["local-edit:power-projections"] = Fingerprint(
            JsonConvert.SerializeObject(
                BuildProjections(package, database, resolver, projectionChangedKeys), Formatting.None));
        var runtimeMetadata = CaptureRuntimeMetadata(database);
        result["local-edit:runtime-metadata"] = Convert.ToHexString(
            SHA256.HashData(runtimeMetadata)).ToLowerInvariant();
        runtimeMetadata = [];
        resolver.ReleaseTemporaryIndexes();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
        GC.WaitForPendingFinalizers();
        return result;
    }

    public static IReadOnlyCollection<string> ChangedKeys(
        IReadOnlyDictionary<string, string> before,
        LocalDatabaseEditSection after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var current = CaptureFingerprints(after);
        return before.Keys.Union(current.Keys, DataKeyComparer.Instance)
            .Where(key => !before.TryGetValue(key, out var left) ||
                          !current.TryGetValue(key, out var right) ||
                          !string.Equals(left, right, StringComparison.Ordinal))
            .OrderBy(key => key, DataKeyComparer.Instance)
            .ToArray();
    }

    public static IReadOnlyCollection<string> ChangedKeys(
        IReadOnlyDictionary<string, string> before,
        ProviderPackage package,
        Database database,
        ServerData serverData)
    {
        ArgumentNullException.ThrowIfNull(before);
        var current = CaptureFingerprints(package, database, serverData);
        return ChangedFingerprintKeys(before, current);
    }

    private static IReadOnlyCollection<string> ChangedFingerprintKeys(
        IReadOnlyDictionary<string, string> before,
        IReadOnlyDictionary<string, string> current) =>
        before.Keys.Union(current.Keys, DataKeyComparer.Instance)
            .Where(key => !before.TryGetValue(key, out var left) ||
                          !current.TryGetValue(key, out var right) ||
                          !string.Equals(left, right, StringComparison.Ordinal))
            .OrderBy(key => key, DataKeyComparer.Instance)
            .ToArray();

    private static string Fingerprint(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value ?? string.Empty))).ToLowerInvariant();

    private static List<LocalEnhancementClassEdit> CaptureEnhancementClasses(Database database) =>
        (database.EnhancementClasses ?? [])
        .Select(item => new LocalEnhancementClassEdit
        {
            Id = item.ID,
            Name = item.Name ?? string.Empty,
            ShortName = item.ShortName ?? string.Empty,
            ClassId = item.ClassID ?? string.Empty,
            Description = item.Desc ?? string.Empty
        })
        .ToList();

    private static List<LocalEnhancementSetTypeEdit> CaptureEnhancementSetTypes(Database database) =>
        (database.SetTypes ?? [])
        .Select(item => new LocalEnhancementSetTypeEdit
        {
            Index = item.Index,
            Name = item.Name ?? string.Empty,
            ShortName = item.ShortName ?? string.Empty,
            Description = item.Description ?? string.Empty
        })
        .ToList();

    private static byte[] CaptureRuntimeMetadata(Database database)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write("MRB_RUNTIME_METADATA");
        writer.Write(1);
        writer.Write(database.Origins.Count);
        foreach (var origin in database.Origins)
        {
            writer.Write(origin.Name ?? string.Empty);
            writer.Write(origin.Grades.ElementAtOrDefault(1) ?? string.Empty);
            writer.Write(origin.Grades.ElementAtOrDefault(2) ?? string.Empty);
        }
        database.StoreOmniMetadata(writer, compactRuntime: true);
        return stream.ToArray();
    }

    private static void ApplyRuntimeMetadata(byte[] payload, Database database)
    {
        using var stream = new MemoryStream(payload, writable: false);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: false);
        if (!reader.ReadString().Equals("MRB_RUNTIME_METADATA", StringComparison.Ordinal) || reader.ReadInt32() != 1)
            throw new InvalidDataException("The runtime database metadata has an unsupported format.");
        var originCount = reader.ReadInt32();
        if (originCount is < 0 or > 64)
            throw new InvalidDataException("The runtime database metadata contains an invalid origin count.");
        database.Origins = Enumerable.Range(0, originCount)
            .Select(_ => new Origin(reader.ReadString(), reader.ReadString(), reader.ReadString()))
            .ToList();
        database.LoadOmniMetadata(reader);
        if (stream.Position != stream.Length)
            throw new InvalidDataException("The runtime database metadata contains trailing data.");
    }

    private static bool EnhancementClassesEqual(
        IReadOnlyList<LocalEnhancementClassEdit> before,
        IReadOnlyList<LocalEnhancementClassEdit> after) =>
        before.Count == after.Count && before.Zip(after).All(pair =>
            pair.First.Id == pair.Second.Id &&
            string.Equals(pair.First.Name, pair.Second.Name, StringComparison.Ordinal) &&
            string.Equals(pair.First.ShortName, pair.Second.ShortName, StringComparison.Ordinal) &&
            string.Equals(pair.First.ClassId, pair.Second.ClassId, StringComparison.Ordinal) &&
            string.Equals(pair.First.Description, pair.Second.Description, StringComparison.Ordinal));

    private static bool ProjectionsEqual(
        IReadOnlyList<PowerProjection> before,
        IReadOnlyList<PowerProjection> after) =>
        before.Count == after.Count && before.Zip(after).All(pair =>
            string.Equals(pair.First.ProjectionKey, pair.Second.ProjectionKey, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(pair.First.PowerKey, pair.Second.PowerKey, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(pair.First.ContainerKey, pair.Second.ContainerKey, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(pair.First.DisplayGroup, pair.Second.DisplayGroup, StringComparison.Ordinal) &&
            pair.First.Order == pair.Second.Order &&
            pair.First.Selectable == pair.Second.Selectable &&
            pair.First.Surface == pair.Second.Surface &&
            string.Equals(pair.First.CatalogEntryId, pair.Second.CatalogEntryId, StringComparison.OrdinalIgnoreCase) &&
            pair.First.AudienceScope == pair.Second.AudienceScope);

    private static bool EnhancementSetTypesEqual(
        IReadOnlyList<LocalEnhancementSetTypeEdit> before,
        IReadOnlyList<LocalEnhancementSetTypeEdit> after) =>
        before.Count == after.Count && before.Zip(after).All(pair =>
            pair.First.Index == pair.Second.Index &&
            string.Equals(pair.First.Name, pair.Second.Name, StringComparison.Ordinal) &&
            string.Equals(pair.First.ShortName, pair.Second.ShortName, StringComparison.Ordinal) &&
            string.Equals(pair.First.Description, pair.Second.Description, StringComparison.Ordinal));

    private static void Add(
        LocalDatabaseEditSection section,
        StableRecordResolver resolver,
        RecordKind kind,
        IEnumerable<object> values,
        Action<object, BinaryWriter> writer)
    {
        using var stream = new MemoryStream();
        foreach (var value in values)
        {
            var resolution = resolver.Resolve(kind, value);
            stream.Position = 0;
            stream.SetLength(0);
            using (var binary = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true)) writer(value, binary);
            var payload = EncodePayload(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
            section.Records.Add(new LocalDatabaseRecordEdit
            {
                Key = resolution.Key,
                Kind = kind,
                Payload = payload.Bytes,
                PayloadCompressed = payload.Compressed,
                PayloadUncompressedLength = payload.UncompressedLength,
                LocalAddition = resolution.LocalAddition,
                PlacementKey = resolution.PlacementKey
            });
        }
    }

    private static void AddFingerprints(
        IDictionary<string, string> result,
        StableRecordResolver resolver,
        RecordKind kind,
        IEnumerable<object> values,
        Action<object, BinaryWriter> writer)
    {
        using var stream = new MemoryStream();
        var count = 0;
        foreach (var value in values)
        {
            var resolution = resolver.Resolve(kind, value);
            stream.Position = 0;
            stream.SetLength(0);
            using (var binary = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true)) writer(value, binary);
            var payloadHash = Convert.ToHexString(
                SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)))).ToLowerInvariant();
            result[resolution.Key] =
                $"{kind}|{resolution.LocalAddition}|{resolution.PlacementKey}|{payloadHash}";
            if (kind == RecordKind.Power && ++count % 1024 == 0)
                GC.Collect(0, GCCollectionMode.Optimized, blocking: true, compacting: false);
        }
    }

    private static List<PowerProjection> BuildProjections(
        ProviderPackage package,
        Database database,
        StableRecordResolver resolver,
        IReadOnlySet<string>? changedKeys)
    {
        var runtimePowerKeys = database.Power
            .Where(power => power != null)
            .Cast<IPower>()
            .ToDictionary(power => resolver.KeyFor(power), power => power, DataKeyComparer.Instance);
        var projections = package.Projections
            .Where(item => runtimePowerKeys.ContainsKey(item.PowerKey))
            .Select(CloneProjection)
            .ToList();

        foreach (var pair in runtimePowerKeys.OrderBy(item => item.Key, DataKeyComparer.Instance))
        {
            var power = pair.Value;
            var localAddition = resolver.IsLocalAddition(power);
            var wasEdited = localAddition || changedKeys?.Contains(pair.Key) == true;
            if (!wasEdited) continue;
            var placementKey = resolver.PlacementFor(power);

            foreach (var projection in projections.Where(item => DataKeyComparer.Instance.Equals(item.PowerKey, pair.Key)))
                projection.Selectable = power.IncludeFlag && !power.HiddenPower;

            if (string.IsNullOrWhiteSpace(placementKey)) continue;
            var normal = projections
                .Where(item => DataKeyComparer.Instance.Equals(item.PowerKey, pair.Key) &&
                               item.Surface == PlannerSurface.NormalPowerset)
                .ToArray();
            foreach (var projection in normal)
            {
                projection.ContainerKey = placementKey;
                projection.Selectable = power.IncludeFlag && !power.HiddenPower;
            }

            if (normal.Length == 0)
            {
                var container = database.Powersets.First(set =>
                    set != null && DataKeyComparer.Instance.Equals(resolver.KeyFor(set), placementKey));
                projections.Add(new PowerProjection
                {
                    ProjectionKey = new DataKey("projection", $"local.{DataKey.Parse(pair.Key).Identity}").Value,
                    PowerKey = pair.Key,
                    ContainerKey = placementKey,
                    DisplayGroup = container.DisplayName,
                    Order = Math.Max(0, power.PowerSetIndex),
                    Selectable = power.IncludeFlag && !power.HiddenPower,
                    Surface = PlannerSurface.NormalPowerset,
                    AudienceScope = ProjectionAudienceScope.All
                });
            }
        }

        return projections;
    }

    private static PowerProjection CloneProjection(PowerProjection source) => new()
    {
        ProjectionKey = source.ProjectionKey,
        PowerKey = source.PowerKey,
        ContainerKey = source.ContainerKey,
        DisplayGroup = source.DisplayGroup,
        Order = source.Order,
        Selectable = source.Selectable,
        Surface = source.Surface,
        CatalogEntryId = source.CatalogEntryId,
        AudienceScope = source.AudienceScope
    };

    private static T Read<T>(
        LocalDatabaseRecordEdit record,
        Func<BinaryReader, T> reader,
        IDictionary<ulong, List<string>>? stringPool = null)
    {
        try
        {
            using var stream = OpenPayloadStream(record);
            using BinaryReader binary = stringPool == null
                ? new BinaryReader(stream, Encoding.UTF8, leaveOpen: true)
                : new PooledStringBinaryReader(stream, stringPool, leaveOpen: true);
            var value = reader(binary);
            if (stream.ReadByte() != -1)
                throw new InvalidDataException($"Local database edit '{record.Key}' has trailing payload data.");
            return value;
        }
        catch (Exception exception) when (exception is EndOfStreamException or IOException or InvalidDataException)
        {
            throw new InvalidDataException(
                $"Local database edit '{record.Key}' has an invalid " +
                $"{(record.PayloadCompressed ? "compressed" : "uncompressed")} payload " +
                $"({record.Payload.Length:N0} stored bytes; {record.PayloadUncompressedLength:N0} expected bytes).",
                exception);
        }
    }

    private static (byte[] Bytes, bool Compressed, int UncompressedLength) EncodePayload(
        ReadOnlySpan<byte> payload)
    {
        const int compressionThreshold = 256;
        if (payload.Length < compressionThreshold)
            return (payload.ToArray(), false, payload.Length);

        var compressed = new byte[BrotliEncoder.GetMaxCompressedLength(payload.Length)];
        // Quality 5 is the Brotli sweet spot for these small, highly repetitive typed records:
        // it materially lowers custom-save working memory without the extreme build time of the
        // archival quality levels.
        if (!BrotliEncoder.TryCompress(payload, compressed, out var compressedLength, quality: 5, window: 22) ||
            compressedLength >= payload.Length)
            return (payload.ToArray(), false, payload.Length);

        var verification = new byte[payload.Length];
        if (!BrotliDecoder.TryDecompress(
                compressed.AsSpan(0, compressedLength), verification, out var decompressedLength) ||
            decompressedLength != payload.Length ||
            !payload.SequenceEqual(verification))
        {
            throw new InvalidDataException("A typed runtime record could not be compressed losslessly.");
        }

        return (compressed.AsSpan(0, compressedLength).ToArray(), true, payload.Length);
    }

    private static Stream OpenPayloadStream(LocalDatabaseRecordEdit record)
    {
        if (!record.PayloadCompressed)
            return new MemoryStream(record.Payload, writable: false);
        if (record.PayloadUncompressedLength <= 0 || record.PayloadUncompressedLength > 64 * 1024 * 1024)
            throw new InvalidDataException(
                $"Local database edit '{record.Key}' declares an invalid decompressed payload length.");

        // Runtime record readers probe optional metadata envelopes by seeking and rewinding.
        // BrotliStream is forward-only, so each independently bounded record is expanded into
        // one seekable buffer before its typed constructor reads it.
        var payload = new byte[record.PayloadUncompressedLength];
        if (!BrotliDecoder.TryDecompress(record.Payload, payload, out var decompressedLength) ||
            decompressedLength != payload.Length)
        {
            throw new InvalidDataException(
                $"Local database edit '{record.Key}' has an invalid compressed payload.");
        }

        return new MemoryStream(payload, writable: false);
    }

    private static string PayloadHash(LocalDatabaseRecordEdit record)
    {
        using var stream = OpenPayloadStream(record);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static bool PayloadsEqual(LocalDatabaseRecordEdit left, LocalDatabaseRecordEdit right)
    {
        if (left.PayloadCompressed == right.PayloadCompressed &&
            left.Payload.AsSpan().SequenceEqual(right.Payload))
            return true;
        return PayloadHash(left).Equals(PayloadHash(right), StringComparison.Ordinal);
    }

    private static T Clone<T>(
        object value,
        Action<object, BinaryWriter> writer,
        Func<BinaryReader, T> reader,
        MemoryStream stream,
        IDictionary<ulong, List<string>> stringPool)
    {
        stream.Position = 0;
        stream.SetLength(0);
        // Seed the clone reader with the exact immutable strings written by the source
        // record. The editable objects remain fully isolated, while their string values can
        // safely be shared with the active runtime instead of allocating a second complete
        // copy of names, descriptions, tags, and expression text.
        using (var binary = new PooledStringBinaryWriter(stream, stringPool, leaveOpen: true)) writer(value, binary);
        stream.Position = 0;
        using var input = new PooledStringBinaryReader(stream, stringPool, leaveOpen: true);
        var clone = reader(input);
        if (stream.Position != stream.Length)
            throw new InvalidDataException($"The local editor clone for '{value.GetType().Name}' contains trailing data.");
        return clone;
    }

    private sealed class PooledStringBinaryReader(
        Stream input,
        IDictionary<ulong, List<string>> pool,
        bool leaveOpen) : BinaryReader(input, Encoding.UTF8, leaveOpen)
    {
        public override string ReadString()
        {
            var byteCount = Read7BitEncodedInt();
            if (byteCount == 0) return string.Empty;
            if (byteCount < 0) throw new IOException("The runtime string length is invalid.");

            var bytes = ArrayPool<byte>.Shared.Rent(byteCount);
            try
            {
                BaseStream.ReadExactly(bytes.AsSpan(0, byteCount));
                var hash = HashUtf8(bytes.AsSpan(0, byteCount));
                if (pool.TryGetValue(hash, out var candidates))
                {
                    foreach (var candidate in candidates)
                    {
                        if (Encoding.UTF8.GetByteCount(candidate) != byteCount) continue;
                        var comparison = ArrayPool<byte>.Shared.Rent(byteCount);
                        try
                        {
                            var written = Encoding.UTF8.GetBytes(candidate.AsSpan(), comparison.AsSpan(0, byteCount));
                            if (written == byteCount &&
                                comparison.AsSpan(0, byteCount).SequenceEqual(bytes.AsSpan(0, byteCount)))
                                return candidate;
                        }
                        finally
                        {
                            ArrayPool<byte>.Shared.Return(comparison);
                        }
                    }
                }
                else
                {
                    candidates = [];
                    pool[hash] = candidates;
                }

                var value = Encoding.UTF8.GetString(bytes, 0, byteCount);
                candidates.Add(value);
                return value;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(bytes);
            }
        }

    }

    private sealed class PooledStringBinaryWriter(
        Stream output,
        IDictionary<ulong, List<string>> pool,
        bool leaveOpen) : BinaryWriter(output, Encoding.UTF8, leaveOpen)
    {
        public override void Write(string value)
        {
            base.Write(value);
            if (value.Length == 0) return;

            var byteCount = Encoding.UTF8.GetByteCount(value);
            var bytes = ArrayPool<byte>.Shared.Rent(byteCount);
            try
            {
                var written = Encoding.UTF8.GetBytes(value.AsSpan(), bytes.AsSpan(0, byteCount));
                var hash = HashUtf8(bytes.AsSpan(0, written));
                if (!pool.TryGetValue(hash, out var candidates))
                {
                    candidates = [];
                    pool[hash] = candidates;
                }

                // Usually there is only one candidate. Retaining every colliding source
                // value keeps the reader exact rather than treating a hash as identity.
                if (!candidates.Contains(value, StringComparer.Ordinal)) candidates.Add(value);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(bytes);
            }
        }
    }

    private static ulong HashUtf8(ReadOnlySpan<byte> bytes)
    {
        const ulong offset = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        var hash = offset;
        foreach (var value in bytes)
        {
            hash ^= value;
            hash *= prime;
        }
        return hash;
    }

    private static void WriteArchetype(object value, BinaryWriter writer) { var typed = (Archetype)value; typed.StoreTo(ref writer); }
    private static void WritePowerset(object value, BinaryWriter writer) { var typed = (Powerset)value; typed.StoreTo(ref writer); }
    private static void WritePower(object value, BinaryWriter writer) { var typed = (Power)value; typed.StoreTo(ref writer); }
    private static void WriteEntity(object value, BinaryWriter writer) => ((SummonedEntity)value).StoreTo(writer);
    private static void WriteEnhancement(object value, BinaryWriter writer) => ((Enhancement)value).StoreTo(writer);
    private static void WriteEnhancementSet(object value, BinaryWriter writer) => ((EnhancementSet)value).StoreTo(writer);
    private static void WriteRecipe(object value, BinaryWriter writer) => ((Recipe)value).StoreTo(writer);
    private static void WriteSalvage(object value, BinaryWriter writer) => ((Salvage)value).StoreTo(writer);

    private sealed class StableRecordResolver
    {
        private readonly Dictionary<RecordKind, PackageRecord[]> _records;
        private readonly Dictionary<RecordKind, HashSet<string>> _recordKeys;
        private readonly Dictionary<RecordKind, IReadOnlyDictionary<string, string[]>> _recordsByInternalName;
        private readonly Database _database;
        private readonly HashSet<string> _used = new(DataKeyComparer.Instance);
        private readonly Dictionary<object, Resolution> _resolved = new(ReferenceEqualityComparer.Instance);

        public StableRecordResolver(IEnumerable<PackageRecord> records, Database database)
        {
            _database = database;
            _records = records
                .GroupBy(record => record.Kind)
                .ToDictionary(group => group.Key, group => group.OrderBy(item => item.Key, DataKeyComparer.Instance).ToArray());
            _recordKeys = _records.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Select(item => item.Key).ToHashSet(DataKeyComparer.Instance));
            _recordsByInternalName = BuildIndex(item => item.InternalName);
        }

        public Resolution Resolve(RecordKind kind, object value)
        {
            if (value is Power power && !string.IsNullOrWhiteSpace(power.StableKey))
            {
                if (_recordKeys.GetValueOrDefault(kind)?.Contains(power.StableKey) == true)
                    return Use(power.StableKey, kind, value);
                if (power.IsNew)
                    return AddLocal(kind, value, [DataKey.Parse(power.StableKey).Identity]);
                throw new InvalidDataException($"Local editor power key '{power.StableKey}' is not present in the provider database.");
            }
            var identities = RuntimeIdentities(value).Where(item => !string.IsNullOrWhiteSpace(item)).ToArray();
            var candidates = FindCandidates(_recordsByInternalName, kind, identities);
            if (candidates.Length == 0) candidates = FindFallbackCandidates(kind, identities);
            if (candidates.Length == 0)
                return AddLocal(kind, value, identities);
            // Some provider source records deliberately fold into equivalent runtime rows
            // (notably classic/attuned enhancement variants). Their keys are still stable and
            // the compiler order is deterministic, so bind equivalent rows by stable-key order.
            return Use(candidates.OrderBy(candidate => candidate, DataKeyComparer.Instance).First(), kind, value);
        }

        public string KeyFor(object value) => _resolved.TryGetValue(value, out var result)
            ? result.Key
            : throw new InvalidDataException("The local editor encountered a runtime record before assigning its stable key.");

        public string PlacementFor(object value)
        {
            if (!_resolved.TryGetValue(value, out var result)) return string.Empty;
            if (!string.IsNullOrWhiteSpace(result.PlacementKey)) return result.PlacementKey;
            if (value is not IPower) return string.Empty;
            result = result with { PlacementKey = ResolvePowerPlacement((IPower)value) };
            _resolved[value] = result;
            return result.PlacementKey;
        }

        public bool IsLocalAddition(object value) => _resolved.TryGetValue(value, out var result) && result.LocalAddition;

        public void ReleaseTemporaryIndexes()
        {
            foreach (var index in _recordsByInternalName.Values)
                if (index is Dictionary<string, string[]> dictionary) dictionary.Clear();
            _recordsByInternalName.Clear();
            foreach (var keys in _recordKeys.Values) keys.Clear();
            _recordKeys.Clear();
            _used.Clear();
            _resolved.Clear();
        }

        private static string IdentityLeaf(string value)
        {
            var colon = value.LastIndexOf(':');
            var dot = value.LastIndexOf('.');
            var slash = Math.Max(value.LastIndexOf('/'), value.LastIndexOf('\\'));
            return value[(Math.Max(colon, Math.Max(dot, slash)) + 1)..];
        }

        private Resolution Use(string key, RecordKind kind, object value)
        {
            if (_recordKeys.GetValueOrDefault(kind)?.Contains(key) != true || !_used.Add(key))
                throw new InvalidDataException($"Local editor record '{key}' is missing or duplicated.");
            var result = new Resolution(key, false, string.Empty);
            _resolved[value] = result;
            return result;
        }

        private Dictionary<RecordKind, IReadOnlyDictionary<string, string[]>> BuildIndex(
            Func<PackageRecord, string> keySelector)
        {
            return _records.ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyDictionary<string, string[]>)pair.Value
                    .Select(record => (Key: keySelector(record), Record: record))
                    .Where(item => !string.IsNullOrWhiteSpace(item.Key))
                    .GroupBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => group.Select(item => item.Record.Key).OrderBy(item => item, DataKeyComparer.Instance).ToArray(),
                        StringComparer.OrdinalIgnoreCase));
        }

        private string[] FindFallbackCandidates(RecordKind kind, IReadOnlyCollection<string> identities)
        {
            var values = identities
                .SelectMany(identity => new[] { identity, IdentityLeaf(identity) })
                .Where(identity => !string.IsNullOrWhiteSpace(identity))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return _records.GetValueOrDefault(kind, [])
                .Where(record => !_used.Contains(record.Key) &&
                                 (values.Contains(DataKey.Parse(record.Key).Identity) ||
                                  values.Contains(record.InternalName) ||
                                  values.Contains(record.DisplayName) ||
                                  values.Contains(IdentityLeaf(DataKey.Parse(record.Key).Identity)) ||
                                  values.Contains(IdentityLeaf(record.InternalName))))
                .Select(record => record.Key)
                .OrderBy(key => key, DataKeyComparer.Instance)
                .ToArray();
        }

        private string[] FindCandidates(
            IReadOnlyDictionary<RecordKind, IReadOnlyDictionary<string, string[]>> index,
            RecordKind kind,
            IEnumerable<string> identities)
        {
            var values = index.GetValueOrDefault(kind);
            if (values == null) return [];
            return identities
                .Where(identity => !string.IsNullOrWhiteSpace(identity))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .SelectMany(identity => values.GetValueOrDefault(identity, []))
                .Where(key => !_used.Contains(key))
                .Distinct(DataKeyComparer.Instance)
                .OrderBy(key => key, DataKeyComparer.Instance)
                .ToArray();
        }

        private Resolution AddLocal(RecordKind kind, object value, IReadOnlyList<string> identities)
        {
            var identity = identities.FirstOrDefault()
                           ?? throw new InvalidDataException($"A new local {kind} requires an internal stable identity.");
            var keyKind = kind switch
            {
                RecordKind.Archetype => "archetype",
                RecordKind.Powerset => "powerset",
                RecordKind.Power => "power",
                RecordKind.Entity => "entity",
                RecordKind.Enhancement => "enhancement",
                RecordKind.EnhancementSet => "enhancement-set",
                RecordKind.Recipe => "recipe",
                RecordKind.Salvage => "salvage",
                _ => throw new InvalidDataException($"The local editor cannot add {kind} records.")
            };
            var key = new DataKey(keyKind, identity).Value;
            if (!_used.Add(key) || _recordKeys.GetValueOrDefault(kind)?.Contains(key) == true)
                throw new InvalidDataException($"The new local record key '{key}' is duplicated.");
            if (value is Power power) power.StableKey = key;
            var result = new Resolution(key, true, kind == RecordKind.Power ? ResolvePowerPlacement((IPower)value) : string.Empty);
            _resolved[value] = result;
            return result;
        }

        private string ResolvePowerPlacement(IPower power)
        {
            var owners = _database.Powersets
                .Where(set => set != null && set.Powers.Any(item => item != null &&
                    string.Equals(item.FullName, power.FullName, StringComparison.OrdinalIgnoreCase)))
                .ToArray();
            if (owners.Length != 1)
                throw new InvalidDataException(
                    $"Power '{power.FullName}' must have exactly one explicit powerset placement before the local database can be saved.");
            return KeyFor(owners[0]!);
        }

        private static IEnumerable<string> RuntimeIdentities(object value)
        {
            switch (value)
            {
                case Archetype item: yield return item.ClassName; yield return item.DisplayName; break;
                case Powerset item: yield return item.FullName; yield return item.DisplayName; break;
                case Power item: yield return item.FullName; yield return item.DisplayName; break;
                case SummonedEntity item: yield return item.UID; yield return item.DisplayName; break;
                case Enhancement item: yield return item.UID; yield return item.Name; break;
                case EnhancementSet item: yield return item.Uid; yield return item.DisplayName; break;
                case Recipe item: yield return item.InternalName; break;
                case Salvage item: yield return item.InternalName; break;
            }
        }

        public readonly record struct Resolution(string Key, bool LocalAddition, string PlacementKey);
    }
}
