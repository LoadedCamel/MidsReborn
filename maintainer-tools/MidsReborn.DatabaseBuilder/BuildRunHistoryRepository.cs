using System.IO.Compression;
using System.Text.Json;
using MidsReborn.DatabaseBuilder.Core;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class BuildRunHistoryRepository
{
    private const int SchemaVersion = 1;
    private readonly string _root;

    public BuildRunHistoryRepository(string? root = null)
    {
        _root = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MidsReborn",
            "DatabaseBuilder",
            "RunHistory",
            "v1");
    }

    public string Warning { get; private set; } = string.Empty;

    public async Task<IReadOnlyList<BuildSessionSnapshot>> LoadAsync(CancellationToken cancellationToken = default)
    {
        Warning = string.Empty;
        var indexPath = Path.Combine(_root, "index.json");
        if (!File.Exists(indexPath)) return [];

        RunHistoryIndex index;
        try
        {
            await using var stream = File.OpenRead(indexPath);
            index = await JsonSerializer.DeserializeAsync<RunHistoryIndex>(stream, DashboardProtocol.JsonOptions, cancellationToken).ConfigureAwait(false)
                    ?? new RunHistoryIndex();
            if (index.SchemaVersion != SchemaVersion) throw new InvalidDataException($"Run-history schema {index.SchemaVersion} is not supported.");
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
        {
            Warning = $"Saved run history could not be read: {ex.Message}";
            return [];
        }

        var sessions = new List<BuildSessionSnapshot>();
        var skipped = 0;
        foreach (var sessionId in index.SessionIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var path = GetSessionPath(sessionId);
                await using var file = File.OpenRead(path);
                await using var gzip = new GZipStream(file, CompressionMode.Decompress);
                var session = await JsonSerializer.DeserializeAsync<BuildSessionSnapshot>(gzip, DashboardProtocol.JsonOptions, cancellationToken).ConfigureAwait(false);
                if (session is null || session.SchemaVersion != SchemaVersion || !session.SessionId.Equals(sessionId, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The session file identity or schema is invalid.");
                sessions.Add(session);
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
            {
                skipped++;
            }
        }

        if (skipped > 0) Warning = $"Skipped {skipped} unreadable saved build session{(skipped == 1 ? string.Empty : "s")}. Current builds are unaffected.";
        return sessions;
    }

    public async Task SaveAsync(IReadOnlyList<BuildSessionSnapshot> sessions, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_root);
        var retained = sessions
            .Where(session => session.CompletedAtUtc is not null)
            .OrderByDescending(session => session.CompletedAtUtc)
            .Take(20)
            .ToArray();

        foreach (var session in retained)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = GetSessionPath(session.SessionId);
            var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            await using (var gzip = new GZipStream(file, CompressionLevel.Optimal))
            {
                await JsonSerializer.SerializeAsync(gzip, session, DashboardProtocol.JsonOptions, cancellationToken).ConfigureAwait(false);
            }
            File.Move(temporary, target, true);
        }

        var index = new RunHistoryIndex
        {
            SchemaVersion = SchemaVersion,
            SessionIds = retained.Select(session => session.SessionId).ToList()
        };
        var indexPath = Path.Combine(_root, "index.json");
        var indexTemporary = $"{indexPath}.{Guid.NewGuid():N}.tmp";
        await using (var stream = new FileStream(indexTemporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
        {
            await JsonSerializer.SerializeAsync(stream, index, DashboardProtocol.JsonOptions, cancellationToken).ConfigureAwait(false);
        }
        File.Move(indexTemporary, indexPath, true);

        var retainedFiles = retained.Select(session => Path.GetFullPath(GetSessionPath(session.SessionId))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(_root, "session-*.json.gz", SearchOption.TopDirectoryOnly))
        {
            var fullPath = Path.GetFullPath(path);
            if (!retainedFiles.Contains(fullPath)) File.Delete(fullPath);
        }
    }

    private string GetSessionPath(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || sessionId.Any(character => !char.IsLetterOrDigit(character) && character is not '-' and not '_'))
            throw new InvalidDataException("The run-history session ID is invalid.");
        return Path.Combine(_root, $"session-{sessionId}.json.gz");
    }

    private sealed class RunHistoryIndex
    {
        public int SchemaVersion { get; set; } = BuildRunHistoryRepository.SchemaVersion;
        public List<string> SessionIds { get; set; } = [];
    }
}
