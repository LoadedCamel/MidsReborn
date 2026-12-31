using System.Text.Json;

namespace MidsReborn.UpdateCore;

public sealed class InstallState
{
    public int FormatVersion { get; set; } = 2;
    public long Generation { get; set; }
    public string AppVersion { get; set; } = "";
    public Dictionary<string, string> Providers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? PreviousAppVersion { get; set; }
    public Dictionary<string, string> PreviousProviders { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class InstallLayout
{
    public const string InstallRootEnvironment = "MIDS_INSTALL_ROOT";
    public const string LauncherEnvironment = "MIDS_LAUNCHED_BY_LAUNCHER";

    public static string GetInstallRoot(string? applicationDirectory = null)
    {
        var supplied = Environment.GetEnvironmentVariable(InstallRootEnvironment);
        if (!string.IsNullOrWhiteSpace(supplied)) return Path.GetFullPath(supplied);
        var directory = Path.GetFullPath(applicationDirectory ?? AppContext.BaseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.GetFileName(directory).Equals("current", StringComparison.OrdinalIgnoreCase)
            ? Directory.GetParent(directory)!.FullName : directory;
    }

    public static string StatePath(string root) => Path.Combine(root, "install-state.json");
    public static string PendingPath(string root) => Path.Combine(root, ".updates", "pending.json");
    public static string AppDirectory(string root) => Path.Combine(root, "current");
    public static string ProviderDirectory(string root, string provider) =>
        Path.Combine(root, "providers", ValidateProvider(provider), "current");
    public static string UpdaterPath(string root) => Path.Combine(root, "Updater.exe");
    public static string HistoryDirectory(string root, string component, string version, string transactionId) =>
        component.Equals("application", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(root, ".history", "app", ValidateSegment(version) + "-" + ValidateSegment(transactionId))
            : Path.Combine(root, ".history", "providers", ValidateProvider(component),
                ValidateSegment(version) + "-" + ValidateSegment(transactionId));

    public static string ValidateProvider(string value)
    {
        ValidateSegment(value);
        if (!new[] { "homecoming", "rebirth", "thunderspy" }.Contains(value, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException($"Unknown official provider '{value}'.");
        return value.ToLowerInvariant();
    }

    public static string ValidateSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value is "." or ".." ||
            value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            value.Contains('/') || value.Contains('\\') || value.EndsWith('.') || value.EndsWith(' '))
            throw new InvalidDataException($"Invalid installation path segment '{value}'.");
        return value;
    }
}

public static class InstallStateStore
{
    internal static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static async Task<FileStream> AcquireLockAsync(string root, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, ".update.lock");
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { await Task.Delay(250, cancellationToken); }
        }
    }

    public static InstallState Load(string root)
    {
        var state = JsonSerializer.Deserialize<InstallState>(File.ReadAllText(InstallLayout.StatePath(root)), Options)
            ?? throw new InvalidDataException("The installation record is empty.");
        ValidateRecord(state);
        ValidateFiles(root, state);
        return state;
    }

    public static void ValidateRecord(InstallState state)
    {
        if (state.FormatVersion != 2 || state.Generation < 1 || string.IsNullOrWhiteSpace(state.AppVersion) ||
            state.Providers is null || state.PreviousProviders is null)
            throw new InvalidDataException("Unsupported or incomplete installation record.");
        InstallLayout.ValidateSegment(state.AppVersion);
        if (state.PreviousAppVersion is not null) InstallLayout.ValidateSegment(state.PreviousAppVersion);
        state.Providers = new Dictionary<string, string>(state.Providers, StringComparer.OrdinalIgnoreCase);
        state.PreviousProviders = new Dictionary<string, string>(state.PreviousProviders, StringComparer.OrdinalIgnoreCase);
        foreach (var (provider, version) in state.Providers)
        {
            InstallLayout.ValidateProvider(provider);
            InstallLayout.ValidateSegment(version);
        }
        foreach (var (provider, version) in state.PreviousProviders)
        {
            InstallLayout.ValidateProvider(provider);
            if (version is null) throw new InvalidDataException("Invalid previous provider version.");
            if (version.Length != 0) InstallLayout.ValidateSegment(version);
        }
    }

    public static void ValidateFiles(string root, InstallState state)
    {
        if (!File.Exists(Path.Combine(InstallLayout.AppDirectory(root), "MidsReborn.exe")))
            throw new InvalidDataException("The active Mids executable is missing.");
        if ((File.GetAttributes(InstallLayout.AppDirectory(root)) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(Path.Combine(InstallLayout.AppDirectory(root), "MidsReborn.exe")) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The active application contains a link.");
        if (!File.Exists(InstallLayout.UpdaterPath(root)))
            throw new InvalidDataException("The root updater is missing.");
        if ((File.GetAttributes(InstallLayout.UpdaterPath(root)) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The root updater is a link.");
        foreach (var provider in state.Providers.Keys)
        {
            var directory = InstallLayout.ProviderDirectory(root, provider);
            if (!Directory.Exists(directory) || !File.Exists(Path.Combine(directory, provider.ToLowerInvariant() + ".mrbdb")))
                throw new InvalidDataException($"The active {provider} provider is incomplete.");
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"The active {provider} provider is a link.");
        }
    }

    public static void WriteAtomically(string root, InstallState state)
    {
        ValidateRecord(state);
        ValidateFiles(root, state);
        WriteJsonAtomically(InstallLayout.StatePath(root), state);
    }

    internal static void WriteJsonAtomically<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".new";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, value, Options);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
