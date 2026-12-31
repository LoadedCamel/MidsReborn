using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace MidsReborn.DatabaseBuilder.Core;

public interface ILegacyMapSource
{
    string LogicalName { get; }

    string Sha256 { get; }

    Stream OpenRead();
}

public sealed class EmbeddedHomecomingLegacyMapSource : ILegacyMapSource
{
    private const string ResourceName = "MidsReborn.DatabaseBuilder.Core.Inputs.Homecoming.legacy-load-map-v1.json";
    private readonly Lazy<byte[]> _content = new(LoadContent, LazyThreadSafetyMode.ExecutionAndPublication);

    private EmbeddedHomecomingLegacyMapSource()
    {
    }

    public static EmbeddedHomecomingLegacyMapSource Instance { get; } = new();

    public string LogicalName => "builder://inputs/homecoming/legacy-load-map-v1.json";

    public string Sha256 => Convert.ToHexString(SHA256.HashData(_content.Value)).ToLowerInvariant();

    public Stream OpenRead() => new MemoryStream(_content.Value, writable: false);

    private static byte[] LoadContent()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
                           ?? throw new InvalidOperationException($"Embedded legacy translation resource '{ResourceName}' is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        // Git may check this text resource out with CRLF on Windows. Guard the
        // reviewed contents, not the checkout's line-ending convention.
        return System.Text.Encoding.UTF8.GetBytes(
            System.Text.Encoding.UTF8.GetString(buffer.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal));
    }
}

/// <summary>
/// File-backed source used by focused tests and maintenance tooling. Normal Database Builder
/// builds use <see cref="EmbeddedHomecomingLegacyMapSource"/>.
/// </summary>
public sealed class FileLegacyMapSource : ILegacyMapSource
{
    private readonly string _path;

    public FileLegacyMapSource(string path)
    {
        _path = Path.GetFullPath(path ?? throw new ArgumentNullException(nameof(path)));
    }

    public string LogicalName => _path;

    public string Sha256 => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(_path))).ToLowerInvariant();

    public Stream OpenRead()
    {
        var content = File.ReadAllBytes(_path);
        if (content.FirstOrDefault(value => !char.IsWhiteSpace((char)value)) == (byte)'{')
            return new MemoryStream(content, writable: false);

        // Explicit compatibility tooling and focused legacy-map tests may still
        // supply the old five-column snapshot. Convert it at this one-way edge;
        // normal Builder runs consume the embedded versioned JSON resource.
        var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schema_version", 1);
            writer.WriteString("identity", "mids-legacy-compatibility-v1");
            writer.WriteString("provider", "homecoming");
            writer.WriteStartArray("entries");
            using var reader = new StringReader(System.Text.Encoding.UTF8.GetString(content));
            while (reader.ReadLine() is { } rawLine)
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                var parts = line.Split('|');
                writer.WriteStartObject();
                writer.WriteString("kind", parts.ElementAtOrDefault(0)?.Trim() ?? string.Empty);
                var staticIndex = parts.ElementAtOrDefault(1)?.Trim() ?? string.Empty;
                if (int.TryParse(staticIndex, out var parsedIndex)) writer.WriteNumber("static_index", parsedIndex);
                else if (staticIndex.Length == 0) writer.WriteNull("static_index");
                else writer.WriteString("static_index", staticIndex);
                writer.WriteString("legacy_name", parts.ElementAtOrDefault(2)?.Trim() ?? string.Empty);
                writer.WriteString("legacy_full_name", parts.ElementAtOrDefault(3)?.Trim() ?? string.Empty);
                writer.WriteString("original_target", parts.ElementAtOrDefault(4)?.Trim() ?? string.Empty);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return new MemoryStream(output.ToArray(), writable: false);
    }
}
