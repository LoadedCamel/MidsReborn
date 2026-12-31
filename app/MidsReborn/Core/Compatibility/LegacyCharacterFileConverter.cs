using System.IO.Compression;
using System.Text;
using Mids_Reborn.Core.BuildFile;
using Mids_Reborn.Core.BuildFile.DataModels;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Base.Master_Classes;
using MidsReborn.Data;
using Newtonsoft.Json.Linq;

namespace Mids_Reborn.Core.Compatibility;

/// <summary>
/// Converts the short-lived 4.0 JSON character file and its 3.2 compressed
/// predecessor into the same build data used by current MBD loads.
/// Neither format records a provider, so identities are checked against the
/// active Homecoming package before the build is applied.
/// </summary>
internal static class LegacyCharacterFileConverter
{
    private const string BinaryMagic = "Mids Reborn Character File";
    private const int MaximumUncompressedBytes = 16 * 1024 * 1024;

    public static LegacyCompatibilityLoadStatus TryConvert(
        string path,
        out CharacterBuildData? build,
        out string error)
    {
        build = null;
        error = string.Empty;
        var bytes = File.ReadAllBytes(path);
        var first = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf
            ? 3
            : 0;
        while (first < bytes.Length && char.IsWhiteSpace((char)bytes[first])) first++;
        var isJson = first < bytes.Length && bytes[first] == '{';
        var isZlib = bytes.Length > 2 && bytes[0] == 0x78;
        if (!isJson && !isZlib)
            return LegacyCompatibilityLoadStatus.NotApplicable;

        try
        {
            if (isJson)
            {
                var root = JObject.Parse(Encoding.UTF8.GetString(bytes, first, bytes.Length - first));
                if (root["CharacterFileVersion"] == null)
                    return LegacyCompatibilityLoadStatus.NotApplicable;
                if (root.Value<string>("CharacterFileVersion") != "4.0")
                    throw new InvalidDataException("Only version 4.0 of this JSON character-file format is supported.");
                RequireHomecoming();
                build = ReadJson(root);
            }
            else
            {
                using var source = new MemoryStream(bytes, writable: false);
                using var zlib = new ZLibStream(source, CompressionMode.Decompress);
                using var expanded = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = zlib.Read(buffer)) > 0)
                {
                    if (expanded.Length + read > MaximumUncompressedBytes)
                        throw new InvalidDataException("The compressed character file is too large.");
                    expanded.Write(buffer, 0, read);
                }
                var payload = expanded.GetBuffer().AsSpan(0, checked((int)expanded.Length));
                if (payload.Length < BinaryMagic.Length + 1 ||
                    payload[0] != BinaryMagic.Length ||
                    !payload.Slice(1, BinaryMagic.Length).SequenceEqual(Encoding.ASCII.GetBytes(BinaryMagic)))
                    return LegacyCompatibilityLoadStatus.NotApplicable;
                expanded.Position = 0;
                using var reader = new BinaryReader(expanded, Encoding.UTF8, leaveOpen: true);
                _ = reader.ReadString();
                RequireHomecoming();
                build = ReadBinary(reader);
                if (expanded.Position != expanded.Length)
                    throw new InvalidDataException("The binary character file has trailing data.");
            }

            return LegacyCompatibilityLoadStatus.Success;
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or IOException or
                                   Newtonsoft.Json.JsonException or ArgumentException or FormatException)
        {
            error = $"Could not convert '{Path.GetFileName(path)}': {ex.Message}";
            return LegacyCompatibilityLoadStatus.Failure;
        }
    }

    private static CharacterBuildData ReadJson(JObject root)
    {
        var character = root["CharacterInfo"] as JObject
                        ?? throw new InvalidDataException("The 4.0 character record is missing.");
        var build = CreateBuild(
            RequiredString(character, "Archetype"),
            RequiredString(character, "Origin"),
            RequiredString(character, "Alignment"),
            character.Value<string>("Name") ?? string.Empty,
            ReadPowerSets(character),
            character.Value<int>("LastPower") + 1);
        var rows = character["PowerEntries"] as JArray
                   ?? throw new InvalidDataException("The 4.0 power entries are missing.");
        var main = new List<PowerData?>();
        var inherent = new List<PowerData?>();
        foreach (var token in rows)
        {
            if (token is not JObject row)
                throw new InvalidDataException("A 4.0 power entry is invalid.");
            var power = ReadJsonPower(row, build.PowerSets, build.Class);
            AddPowerByGridKind(power, main, inherent);
        }
        CompletePowerRows(build, main, inherent);
        return build;
    }

    private static PowerData ReadJsonPower(JObject row, IReadOnlyCollection<string> sets, string classUid)
    {
        var uid = ResolvePower(RequiredString(row, "PowerName"), sets, classUid);
        var power = new PowerData
        {
            PowerName = uid,
            Level = row.Value<int>("Level") + 1,
            StatInclude = row.Value<bool>("StatInclude"),
            ProcInclude = row.Value<bool>("ProcInclude"),
            VariableValue = row.Value<int>("VariableValue"),
            InherentSlotsUsed = row.Value<int>("InherentSlotsUsed")
        };
        if (row["SubPowers"] is JArray subPowers)
        {
            foreach (var token in subPowers)
            {
                if (token is not JObject subPower)
                    throw new InvalidDataException($"A subpower in '{uid}' is invalid.");
                power.SubPowerEntries.Add(new SubPowerData
                {
                    PowerName = ResolvePower(RequiredString(subPower, "PowerName"), sets, classUid),
                    StatInclude = subPower.Value<bool>("StatInclude")
                });
            }
        }
        if (row["Slots"] is not JArray slots)
            throw new InvalidDataException($"The slots for '{uid}' are missing.");
        foreach (var token in slots)
        {
            if (token is not JObject slot)
                throw new InvalidDataException($"A slot for '{uid}' is invalid.");
            power.SlotEntries.Add(new SlotData
            {
                Level = slot.Value<int>("Level") + 1,
                IsInherent = slot.Value<bool>("IsInherent"),
                Enhancement = ReadJsonEnhancement(slot["Enhancement"], uid),
                FlippedEnhancement = ReadJsonEnhancement(slot["FlippedEnhancement"], uid)
            });
        }
        return power;
    }

    private static EnhancementData? ReadJsonEnhancement(JToken? token, string powerUid)
    {
        if (token == null || token.Type == JTokenType.Null) return null;
        if (token is not JObject value)
            throw new InvalidDataException($"An enhancement in '{powerUid}' is invalid.");
        var name = RequiredString(value, "EnhancementName");
        var type = RequiredString(value, "EnhancementType");
        var extra = value["ExtendedEnhInfo"] as JObject;
        return ResolveEnhancement(null, name, type, powerUid,
            extra?.Value<string>("Grade") ?? "None",
            extra?.Value<string>("RelativeLevel") ?? "Even",
            extra?.Value<int>("IoLevel") ?? 1);
    }

    private static CharacterBuildData ReadBinary(BinaryReader reader)
    {
        var version = reader.ReadString();
        if (version != "3.2")
            throw new InvalidDataException($"Binary character-file version '{version}' is not supported.");
        var classUid = reader.ReadString();
        var origin = reader.ReadString();
        var alignment = reader.ReadString();
        var name = reader.ReadString();
        var setCount = ReadCount(reader, 32) + 1;
        var sets = new List<string>(setCount);
        for (var index = 0; index < setCount; index++) sets.Add(reader.ReadString());
        var rowCount = ReadCount(reader, 256) + 1;
        var build = CreateBuild(classUid, origin, alignment, name, sets,
            DatabaseAPI.Database.Levels_MainPowers.Length);
        var main = new List<PowerData?>();
        var inherent = new List<PowerData?>();
        for (var index = 0; index < rowCount; index++)
        {
            var level = reader.ReadInt32();
            if (level == -1)
            {
                if (index < DatabaseAPI.Database.Levels_MainPowers.Length)
                    main.Add(null);
                continue;
            }
            if (level is < 0 or > 49)
                throw new InvalidDataException($"Power row {index + 1} has an invalid level.");
            var rawUid = reader.ReadString();
            _ = reader.ReadBoolean(); // Chosen is reconstructed from its grid position.
            _ = reader.ReadInt32(); // Old numeric power index; the saved UID is authoritative.
            _ = reader.ReadInt32(); // Old powerset index.
            _ = reader.ReadInt32(); // Old power index within the set.
            var statInclude = reader.ReadBoolean();
            var procInclude = reader.ReadBoolean();
            var uid = ResolvePower(rawUid, sets, classUid);
            var power = new PowerData
            {
                PowerName = uid,
                Level = level + 1,
                StatInclude = statInclude,
                ProcInclude = procInclude
            };
            var slotCount = ReadCount(reader, 12) + 1;
            for (var slotIndex = 0; slotIndex < slotCount; slotIndex++)
            {
                var slotLevel = reader.ReadInt32();
                var isInherent = reader.ReadBoolean();
                power.SlotEntries.Add(new SlotData
                {
                    Level = slotLevel + 1,
                    IsInherent = isInherent,
                    Enhancement = ReadBinaryEnhancement(reader, uid),
                    FlippedEnhancement = ReadBinaryEnhancement(reader, uid)
                });
            }
            if (index < DatabaseAPI.Database.Levels_MainPowers.Length)
                main.Add(power);
            else
                inherent.Add(power);
        }
        CompletePowerRows(build, main, inherent);
        return build;
    }

    private static EnhancementData? ReadBinaryEnhancement(BinaryReader reader, string powerUid)
    {
        var oldIndex = reader.ReadInt32();
        if (oldIndex < 0) return null;
        var name = reader.ReadString();
        var type = reader.ReadString();
        if (type is "Normal" or "SpecialO")
            return ResolveEnhancement(oldIndex, name, type, powerUid,
                reader.ReadString(), reader.ReadString(), 1);
        if (type is "InventO" or "SetO")
        {
            var ioLevel = reader.ReadInt32();
            return ResolveEnhancement(oldIndex, name, type, powerUid,
                "None", reader.ReadString(), ioLevel);
        }
        throw new InvalidDataException($"Enhancement '{name}' has unsupported storage type '{type}'.");
    }

    private static EnhancementData ResolveEnhancement(
        int? oldIndex, string name, string type, string powerUid,
        string grade, string relativeLevel, int ioLevel)
    {
        var map = LegacyHomecomingMap.Instance;
        string uid;
        string error;
        bool resolved;
        if (oldIndex.HasValue)
            resolved = LegacyMapResolver.TryResolveLegacyEnhancementTarget(
                map, oldIndex, "3.2", null, name, powerUid, Array.Empty<string>(),
                out uid, out _, out error);
        else
            resolved = LegacyMapResolver.TryResolveNamedEnhancementTarget(
                map, null, name, powerUid, Array.Empty<string>(),
                out uid, out _, out error);
        if (!resolved)
            throw new InvalidDataException($"Enhancement '{name}' in '{powerUid}' cannot be mapped. {error}");
        var index = DatabaseAPI.GetEnhancementByUIDName(uid);
        if (index < 0 || !DatabaseAPI.Database.Enhancements[index].TypeID.ToString().Equals(type, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Enhancement '{name}' in '{powerUid}' changed storage type.");
        return new EnhancementData
        {
            Uid = uid,
            Grade = grade,
            RelativeLevel = relativeLevel,
            IoLevel = ioLevel
        };
    }

    private static CharacterBuildData CreateBuild(
        string classUid, string origin, string alignment, string name,
        List<string> sets, int lastPower)
    {
        if (DatabaseAPI.NidFromUidClass(classUid) < 0)
            throw new InvalidDataException($"Archetype '{classUid}' is not in the selected Homecoming database.");
        foreach (var set in sets.Where(set => !string.IsNullOrWhiteSpace(set)))
            if (DatabaseAPI.GetPowersetByName(set) == null)
                throw new InvalidDataException($"Powerset '{set}' is not in the selected Homecoming database.");
        return new CharacterBuildData
        {
            BuiltWith = new MetaData(MidsContext.AppName, MidsContext.AppFileVersion,
                DatabaseAPI.DatabaseName, DatabaseAPI.Database.Version, ProviderId.Homecoming.ToString()),
            Class = classUid,
            Origin = origin,
            Alignment = alignment,
            Name = name,
            PowerSets = sets,
            LastPower = lastPower
        };
    }

    private static string ResolvePower(string rawUid, IReadOnlyCollection<string> sets, string classUid)
    {
        if (!LegacyMapResolver.TryResolveLegacyPowerTarget(
                LegacyHomecomingMap.Instance, null, null, rawUid, sets, sets,
                classUid, null, out var uid, out _, out var error))
            throw new InvalidDataException($"Power '{rawUid}' cannot be mapped. {error}");
        return uid;
    }

    private static void AddPowerByGridKind(
        PowerData power, List<PowerData?> main, List<PowerData?> inherent)
    {
        var index = DatabaseAPI.PiDFromUidPower(power.PowerName);
        if (index < 0)
            throw new InvalidDataException($"Power '{power.PowerName}' is missing from Homecoming.");
        if (DatabaseAPI.Database.Power[index].InherentType == Enums.eGridType.None)
            main.Add(power);
        else
            inherent.Add(power);
    }

    private static void CompletePowerRows(
        CharacterBuildData build, List<PowerData?> main, List<PowerData?> inherent)
    {
        var gridCount = DatabaseAPI.Database.Levels_MainPowers.Length;
        if (main.Count > gridCount)
            throw new InvalidDataException("The saved build has more main power rows than the current grid.");
        while (main.Count < gridCount) main.Add(null);
        build.PowerEntries.AddRange(main);
        build.PowerEntries.AddRange(inherent);
    }

    private static List<string> ReadPowerSets(JObject character) =>
        character["PowerSets"] is JArray sets
            ? sets.Values<string>().Where(value => value != null).Select(value => value!).ToList()
            : throw new InvalidDataException("The 4.0 powersets are missing.");

    private static string RequiredString(JObject value, string property) =>
        !string.IsNullOrWhiteSpace(value.Value<string>(property))
            ? value.Value<string>(property)!
            : throw new InvalidDataException($"The '{property}' field is missing.");

    private static int ReadCount(BinaryReader reader, int maximum)
    {
        var count = reader.ReadInt32();
        if (count < -1 || count >= maximum)
            throw new InvalidDataException("The binary character file has an invalid list length.");
        return count;
    }

    private static void RequireHomecoming()
    {
        if (DatabaseSessionManager.Instance.Current.Provider != ProviderId.Homecoming)
            throw new InvalidDataException(
                "This providerless character file must be opened with the Homecoming database selected.");
    }
}
