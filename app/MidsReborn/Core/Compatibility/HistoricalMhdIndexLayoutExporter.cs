using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MidsReborn.Data;

namespace Mids_Reborn.Core.Compatibility;

/// <summary>
/// Extracts only the stable identity/static-index layout from historical MHD files.
/// This intentionally uses frozen binary readers instead of the active database
/// reader: an old MHD must be interpreted by the schema that wrote it.
/// </summary>
public static class HistoricalMhdIndexLayoutExporter
{
    public static void Export(
        string source,
        string outputPath,
        ProviderId provider,
        string release,
        string sourceRevision,
        bool coversEarlierReleases,
        bool overwrite)
    {
        if (provider == ProviderId.Unknown)
            throw new ArgumentException("A provider is required.", nameof(provider));
        if (!HistoricalRelease.TryParse(release, out var parsedRelease))
            throw new ArgumentException($"Release '{release}' is not a supported numeric Mids release.", nameof(release));
        if (string.IsNullOrWhiteSpace(sourceRevision))
            throw new ArgumentException("Source revision provenance is required.", nameof(sourceRevision));

        var sourceDirectory = ResolveSourceDirectory(source);
        var powerPath = Path.Combine(sourceDirectory, "I12.mhd");
        var enhancementPath = Path.Combine(sourceDirectory, "EnhDB.mhd");
        if (!File.Exists(powerPath))
            throw new FileNotFoundException("The historical I12.mhd file does not exist.", powerPath);
        if (!File.Exists(enhancementPath))
            throw new FileNotFoundException("The historical EnhDB.mhd file does not exist.", enhancementPath);

        var powers = ReadPowerPrefixes(powerPath);
        Console.Error.WriteLine($"Historical index extraction: {powers.Count:N0} powers scanned.");
        var enhancements = ReadEnhancements(enhancementPath, EnhancementSchemaExtensions.For(parsedRelease));
        Console.Error.WriteLine($"Historical index extraction: {enhancements.Count:N0} enhancements parsed.");
        if (powers.Count == 0 || enhancements.Count == 0)
            throw new InvalidDataException("The historical database produced no static-index entries.");

        var artifact = new IndexLayoutArtifact(
            1,
            provider.ToString().ToLowerInvariant(),
            parsedRelease.Normalized,
            sourceRevision.Trim(),
            coversEarlierReleases,
            Sha256(powerPath),
            Sha256(enhancementPath),
            LayoutDigest(powers),
            LayoutDigest(enhancements),
            powers,
            enhancements);
        WriteAtomic(outputPath, JsonSerializer.Serialize(artifact, JsonOptions), overwrite);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static IReadOnlyList<IndexEntry> ReadPowerPrefixes(string path)
    {
        var data = File.ReadAllBytes(path);
        var found = new Dictionary<string, IndexEntry>(StringComparer.OrdinalIgnoreCase);
        var searchOffset = 5;
        while (searchOffset < data.Length)
        {
            var relativeDot = data.AsSpan(searchOffset).IndexOf((byte)'.');
            if (relativeDot < 0) break;
            var dotOffset = searchOffset + relativeDot;
            searchOffset = dotOffset + 1;
            var minimumStart = Math.Max(5, dotOffset - 127);
            for (var identifierStart = minimumStart; identifierStart < dotOffset; identifierStart++)
            {
                var encodedLength = data[identifierStart - 1];
                if ((encodedLength & 0x80) != 0 || encodedLength is < 5 or > 127 ||
                    dotOffset >= identifierStart + encodedLength ||
                    identifierStart + encodedLength >= data.Length ||
                    !IsIdentifierStart(data[identifierStart])) continue;
                var identifier = data.AsSpan(identifierStart, encodedLength);
                if (!IsPlausiblePowerIdentifier(identifier)) continue;
                var offset = identifierStart - 5;
                var staticIndex = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4));
                if (staticIndex < 0 || staticIndex > 200_000) continue;
                var cursor = offset + 4;
                if (!TryReadString(data, ref cursor, out var fullName)) continue;
                var firstDot = fullName.IndexOf('.');
                var secondDot = firstDot < 0 ? -1 : fullName.IndexOf('.', firstDot + 1);
                if (firstDot < 1 || secondDot <= firstDot + 1 || secondDot >= fullName.Length - 1) continue;
                if (!TryReadString(data, ref cursor, out var group) ||
                    !TryReadString(data, ref cursor, out var set) ||
                    !TryReadString(data, ref cursor, out var power) ||
                    !TryReadString(data, ref cursor, out var display)) continue;
                if (!group.Equals(fullName[..firstDot], StringComparison.OrdinalIgnoreCase) ||
                    !set.Equals(fullName[(firstDot + 1)..secondDot], StringComparison.OrdinalIgnoreCase) ||
                    !power.Equals(fullName[(secondDot + 1)..], StringComparison.OrdinalIgnoreCase)) continue;
                if (display.Length > 500 || display.Any(character => char.IsControl(character) && character is not '\r' and not '\n' and not '\t')) continue;
                found[$"{staticIndex}|{fullName}"] = new IndexEntry(staticIndex, fullName, display);
            }
        }

        return found.Values
            .OrderBy(entry => entry.StaticIndex)
            .ThenBy(entry => entry.Uid, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsIdentifierStart(byte value) =>
        IsAsciiLetter(value) || value == (byte)'_';

    private static bool IsPlausiblePowerIdentifier(ReadOnlySpan<byte> identifier)
    {
        var dots = 0;
        foreach (var value in identifier)
        {
            if (value == (byte)'.') dots++;
            else if (!(IsAsciiLetter(value) || value is >= (byte)'0' and <= (byte)'9' or (byte)'_' or (byte)'-' or (byte)':'))
                return false;
        }
        return dots == 2;
    }

    private static bool IsAsciiLetter(byte value) =>
        value is >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z';

    private static IReadOnlyList<IndexEntry> ReadEnhancements(string path, EnhancementSchema schema)
    {
        var failures = new List<string>();
        foreach (var candidate in Enum.GetValues<EnhancementSchema>()
                     .OrderBy(candidate => candidate == schema ? 0 : 1)
                     .ThenBy(candidate => Math.Abs((int)candidate - (int)schema)))
        {
            try
            {
                return ReadEnhancementsWithSchema(path, candidate);
            }
            catch (Exception exception) when (exception is InvalidDataException or EndOfStreamException)
            {
                failures.Add($"{candidate}: {exception.Message} {exception.InnerException?.Message}");
            }
        }
        throw new InvalidDataException($"No supported historical enhancement schema matched '{path}'. {string.Join("; ", failures)}");
    }

    private static IReadOnlyList<IndexEntry> ReadEnhancementsWithSchema(string path, EnhancementSchema schema)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var header = reader.ReadString();
        if (header is not "Mids' Hero Designer Enhancement Database" and not "Mids Reborn Enhancement Database")
            throw new InvalidDataException($"Unsupported enhancement database header '{header}'.");
        _ = reader.ReadSingle();
        var count = CheckedCount(reader.ReadInt32() + 1, "enhancement", 100_000);
        var entries = new List<IndexEntry>(count);
        for (var index = 0; index < count; index++)
        {
            var recordStart = stream.Position;
            try
            {
                entries.Add(ReadEnhancement(reader, schema));
            }
            catch (Exception exception) when (exception is InvalidDataException or EndOfStreamException)
            {
                throw new InvalidDataException($"Historical enhancement {index + 1:N0} of {count:N0} at byte {recordStart:N0} could not be read with schema '{schema}'.", exception);
            }
        }
        if (stream.Position > stream.Length - sizeof(int))
            throw new InvalidDataException("Enhancement-set inventory is missing.");
        var setCount = reader.ReadInt32() + 1;
        if (setCount is < 0 or > 10_000)
            throw new InvalidDataException($"Invalid enhancement-set count {setCount} after the enhancement inventory.");
        // Enhancement sets follow the enhancement array in historical EnhDB files.
        // Their identities were stored by UID rather than by a build-file static
        // enhancement index, so this extractor deliberately stops here.
        return entries
            .OrderBy(entry => entry.StaticIndex)
            .ThenBy(entry => entry.Uid, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IndexEntry ReadEnhancement(BinaryReader reader, EnhancementSchema schema)
    {
        var staticIndex = reader.ReadInt32();
        var displayName = reader.ReadString();
        _ = reader.ReadString(); // short name
        _ = reader.ReadString(); // description
        Skip(reader, sizeof(int) * 2); // type and subtype
        var classCount = CheckedCount(reader.ReadInt32() + 1, "enhancement class", 1_000);
        Skip(reader, sizeof(int) * classCount);
        _ = reader.ReadString(); // image
        Skip(reader, sizeof(int)); // set index
        _ = reader.ReadString(); // set UID
        Skip(reader, sizeof(float) + sizeof(int) * 2 + sizeof(byte) + sizeof(int) * 2);
        var effectCount = CheckedCount(reader.ReadInt32() + 1, "enhancement effect", 1_000);
        for (var effectIndex = 0; effectIndex < effectCount; effectIndex++)
        {
            Skip(reader, sizeof(int) * 5 + sizeof(float));
            if (reader.ReadBoolean()) SkipEffect(reader, schema);
        }
        var uid = reader.ReadString();
        _ = reader.ReadString(); // recipe
        _ = reader.ReadBoolean(); // superior
        if (HasProcFlag(schema)) _ = reader.ReadBoolean();
        if (HasScalableFlag(schema)) _ = reader.ReadBoolean();
        if (staticIndex < 0 || staticIndex > 200_000 || string.IsNullOrWhiteSpace(uid))
            throw new InvalidDataException($"Invalid enhancement identity at static index {staticIndex}.");
        return new IndexEntry(staticIndex, uid, displayName);
    }

    private static void SkipEffect(BinaryReader reader, EnhancementSchema schema)
    {
        _ = reader.ReadString(); // power full name
        Skip(reader, sizeof(int) * 6);
        _ = reader.ReadString(); // summon
        Skip(reader, sizeof(float) + sizeof(int) * 2 + sizeof(float) + sizeof(int) + sizeof(byte) * 2 + sizeof(int) + sizeof(byte));
        if (HasIgnoreScaling(schema)) _ = reader.ReadBoolean();
        Skip(reader, sizeof(int) * 3 + sizeof(float) * 3 + sizeof(int) * 2);
        _ = reader.ReadString(); // modifier table
        Skip(reader, sizeof(byte) * 3);
        _ = reader.ReadString(); // class UID
        Skip(reader, sizeof(int));
        if (HasExpressionTriple(schema))
        {
            _ = reader.ReadString(); // duration expression
            _ = reader.ReadString(); // magnitude expression
            _ = reader.ReadString(); // probability expression
        }
        else
        {
            _ = reader.ReadString(); // magnitude expression
        }
        _ = reader.ReadString(); // reward
        _ = reader.ReadString(); // effect ID
        _ = reader.ReadBoolean();
        _ = reader.ReadString(); // override
        Skip(reader, sizeof(float));
        if (!HasPowerAttributes(schema)) return;

        Skip(reader, sizeof(int)); // modified power attribute
        SkipPowerAttributes(reader);
        SkipPowerAttributes(reader);
        var conditionalCount = CheckedCount(reader.ReadInt32(), "effect conditional", 10_000);
        for (var index = 0; index < conditionalCount; index++)
        {
            _ = reader.ReadString();
            _ = reader.ReadString();
        }
    }

    private static void SkipPowerAttributes(BinaryReader reader)
    {
        Skip(reader, 48);
    }

    private static int CheckedCount(int count, string name, int maximum)
    {
        if (count < 0 || count > maximum)
            throw new InvalidDataException($"Invalid {name} count {count}.");
        return count;
    }

    private static void Skip(BinaryReader reader, int count)
    {
        if (count < 0 || reader.BaseStream.Position > reader.BaseStream.Length - count)
            throw new EndOfStreamException();
        reader.BaseStream.Position += count;
    }

    private static bool TryReadString(byte[] data, ref int offset, out string value)
    {
        value = string.Empty;
        var length = 0;
        var shift = 0;
        for (var count = 0; count < 5; count++)
        {
            if (offset >= data.Length) return false;
            var current = data[offset++];
            length |= (current & 0x7f) << shift;
            if ((current & 0x80) != 0)
            {
                shift += 7;
                continue;
            }
            if (length < 0 || length > 65_536 || offset > data.Length - length) return false;
            value = Encoding.UTF8.GetString(data, offset, length);
            offset += length;
            return true;
        }
        return false;
    }

    private static string ResolveSourceDirectory(string source)
    {
        if (string.IsNullOrWhiteSpace(source))
            throw new ArgumentException("A historical database directory is required.", nameof(source));
        var fullPath = Path.GetFullPath(source);
        return File.Exists(fullPath) ? Path.GetDirectoryName(fullPath)! : fullPath;
    }

    private static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string LayoutDigest(IEnumerable<IndexEntry> entries)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var entry in entries)
            hash.AppendData(Encoding.UTF8.GetBytes($"{entry.StaticIndex}|{entry.Uid}\n"));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static void WriteAtomic(string outputPath, string content, bool overwrite)
    {
        var fullPath = Path.GetFullPath(outputPath);
        if (File.Exists(fullPath) && !overwrite)
            throw new IOException($"'{fullPath}' already exists. Pass --overwrite to replace it.");
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temporaryPath = Path.Combine(Path.GetDirectoryName(fullPath)!, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporaryPath, content, new UTF8Encoding(false));
            File.Move(temporaryPath, fullPath, overwrite);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private sealed record IndexLayoutArtifact(
        int SchemaVersion,
        string Provider,
        string Release,
        string SourceRevision,
        bool CoversEarlierReleases,
        string I12Sha256,
        string EnhDbSha256,
        string PowerLayoutDigest,
        string EnhancementLayoutDigest,
        IReadOnlyList<IndexEntry> Powers,
        IReadOnlyList<IndexEntry> Enhancements);

    private sealed record IndexEntry(int StaticIndex, string Uid, string DisplayName);

    private enum EnhancementSchema
    {
        Legacy = 0,
        V30 = 1,
        V306 = 2,
        V32 = 3,
        V34 = 4,
        V30LegacyTail = 5
    }

    private static bool HasPowerAttributes(EnhancementSchema schema) => schema != EnhancementSchema.Legacy;
    private static bool HasIgnoreScaling(EnhancementSchema schema) => schema is EnhancementSchema.V306 or EnhancementSchema.V32 or EnhancementSchema.V34;
    private static bool HasExpressionTriple(EnhancementSchema schema) => schema == EnhancementSchema.V34;
    private static bool HasProcFlag(EnhancementSchema schema) => schema is EnhancementSchema.V30 or EnhancementSchema.V306 or EnhancementSchema.V32 or EnhancementSchema.V34;
    private static bool HasScalableFlag(EnhancementSchema schema) => schema is EnhancementSchema.V32 or EnhancementSchema.V34;

    private static class EnhancementSchemaExtensions
    {
        public static EnhancementSchema For(HistoricalRelease release)
        {
            if (release.CompareTo(3, 0, 0, 0) < 0) return EnhancementSchema.Legacy;
            if (release.CompareTo(3, 0, 6, 0) < 0) return EnhancementSchema.V30;
            if (release.CompareTo(3, 2, 0, 0) < 0) return EnhancementSchema.V306;
            if (release.CompareTo(3, 4, 0, 0) < 0) return EnhancementSchema.V32;
            return EnhancementSchema.V34;
        }
    }

    private readonly record struct HistoricalRelease(int Major, int Minor, int Build, int Revision)
    {
        public string Normalized => $"{Major}.{Minor}.{Build}.{Revision}";

        public int CompareTo(int major, int minor, int build, int revision)
        {
            var left = new Version(Major, Minor, Build, Revision);
            return left.CompareTo(new Version(major, minor, build, revision));
        }

        public static bool TryParse(string value, out HistoricalRelease release)
        {
            release = default;
            if (string.IsNullOrWhiteSpace(value)) return false;
            var parts = value.Trim().Split('.');
            if (parts.Length is < 2 or > 4 || parts.Any(part => !int.TryParse(part, out _))) return false;
            var numbers = parts.Select(int.Parse).Concat(Enumerable.Repeat(0, 4)).Take(4).ToArray();
            if (numbers.Any(number => number < 0)) return false;
            release = new HistoricalRelease(numbers[0], numbers[1], numbers[2], numbers[3]);
            return true;
        }
    }
}
