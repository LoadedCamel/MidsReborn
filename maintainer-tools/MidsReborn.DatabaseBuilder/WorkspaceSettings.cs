using System.Text.Json;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class WorkspaceSettings
{
    public BuilderWorkspaceMode WorkspaceMode { get; set; } = BuilderWorkspaceMode.Standalone;

    public string MidsProjectPath { get; set; } = string.Empty;

    public string MidsExecutablePath { get; set; } = string.Empty;

    public string SourceRoot { get; set; } = string.Empty;

    public string OutputDirectory { get; set; } = string.Empty;

    public string RulesDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "DatabaseBuilderRules");

    public string CatalogDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "DatabaseBuilderCatalogs");

    public string MetadataDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "DatabaseBuilderMetadata");

    public string LocalMidsApplicationFolder { get; set; } = string.Empty;

    public string ConfigurationOrigin { get; set; } = "Application default";

    public static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MidsReborn",
        "DatabaseBuilder",
        "workspace.json");

    public static WorkspaceSettings Load()
    {
        var development = DevelopmentWorkspaceSettings.TryLoad();
        try
        {
            if (!File.Exists(SettingsPath))
                return development?.ToWorkspaceSettings() ?? CreateApplicationDefaults();

            var raw = File.ReadAllText(SettingsPath);
            var saved = JsonSerializer.Deserialize<WorkspaceSettings>(raw, DashboardProtocol.JsonOptions)
                        ?? CreateApplicationDefaults();
            // The MSBuild-generated descriptor is definitive whenever it is present.
            // Preserve only user choices which are truly external to the repository;
            // project ownership, repository inputs, isolated bundle output, and the matching
            // Mids executable must follow the active IDE configuration.
            if (development is not null)
            {
                var ide = development.ToWorkspaceSettings();
                if (!string.IsNullOrWhiteSpace(saved.SourceRoot)) ide.SourceRoot = saved.SourceRoot;
                saved = ide;
            }
            else if (string.IsNullOrWhiteSpace(saved.ConfigurationOrigin) ||
                     saved.ConfigurationOrigin.Equals("Application default", StringComparison.OrdinalIgnoreCase))
            {
                saved.ConfigurationOrigin = "User selected";
            }
            saved = MigrateObsoleteDefaults(saved, development, out var workspaceMigrated);
            if (development is null)
            {
                ApplyStandaloneResolution(saved);
            }
            using var document = JsonDocument.Parse(raw);
            if (workspaceMigrated ||
                document.RootElement.TryGetProperty("packageVersion", out _) ||
                document.RootElement.TryGetProperty("buildTimestampUtc", out _))
            {
                try
                {
                    saved.Save();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    // A stale field cannot prevent the builder from starting. The next explicit save retries migration.
                }
            }
            return saved;
        }
        catch (JsonException)
        {
            return development?.ToWorkspaceSettings() ?? CreateApplicationDefaults();
        }
    }

    public static WorkspaceSettings ResetToIdeDefaults() =>
        DevelopmentWorkspaceSettings.TryLoad()?.ToWorkspaceSettings()
        ?? throw new InvalidOperationException("This builder was not started from an IDE build with builder.development.json.");

    public void Save()
    {
        var directory = Path.GetDirectoryName(SettingsPath)!;
        Directory.CreateDirectory(directory);
        var temporary = $"{SettingsPath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, DashboardProtocol.JsonOptions));
        File.Move(temporary, SettingsPath, true);
    }

    private static WorkspaceSettings CreateApplicationDefaults()
    {
        var settings = new WorkspaceSettings
        {
            SourceRoot = Directory.Exists(@"L:\Test-Omni") ? @"L:\Test-Omni" : string.Empty,
            ConfigurationOrigin = "Standalone"
        };
        ApplyStandaloneResolution(settings);
        return settings;
    }

    public void ApplyExecutable(string executablePath)
    {
        MidsExecutablePath = BuilderWorkspaceResolver.RequireExecutable(executablePath);
        ApplyStandaloneResolution(this);
    }

    private static void ApplyStandaloneResolution(WorkspaceSettings settings)
    {
        var remembered = !string.IsNullOrWhiteSpace(settings.MidsExecutablePath)
            ? settings.MidsExecutablePath
            : settings.LocalMidsApplicationFolder;
        var resolution = BuilderWorkspaceResolver.ResolveStandalone(remembered);
        settings.WorkspaceMode = BuilderWorkspaceMode.Standalone;
        settings.MidsProjectPath = string.Empty;
        settings.MidsExecutablePath = resolution.MidsExecutablePath;
        settings.LocalMidsApplicationFolder = string.IsNullOrWhiteSpace(resolution.MidsExecutablePath)
            ? string.Empty
            : Path.GetDirectoryName(resolution.MidsExecutablePath)!;
        settings.OutputDirectory = resolution.OutputDirectory;
    }

    private static WorkspaceSettings MigrateObsoleteDefaults(
        WorkspaceSettings saved,
        DevelopmentWorkspaceSettings? development,
        out bool migrated)
    {
        migrated = false;
        if (string.IsNullOrWhiteSpace(saved.MidsExecutablePath) &&
            !string.IsNullOrWhiteSpace(saved.LocalMidsApplicationFolder))
        {
            var candidate = Path.Combine(saved.LocalMidsApplicationFolder, "MidsReborn.exe");
            if (File.Exists(candidate))
            {
                saved.MidsExecutablePath = candidate;
                migrated = true;
            }
        }
        if (development is null) return saved;

        var appRoot = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
        if (IsObsoleteBinDefault(saved.RulesDirectory, appRoot, "DatabaseBuilderRules") ||
            IsDisposableIdeCopy(saved.RulesDirectory, development.RepositoryRoot, "DatabaseBuilderRules"))
        {
            saved.RulesDirectory = development.RulesDirectory;
            migrated = true;
        }
        if (IsObsoleteBinDefault(saved.CatalogDirectory, appRoot, "DatabaseBuilderCatalogs") ||
            IsDisposableIdeCopy(saved.CatalogDirectory, development.RepositoryRoot, "DatabaseBuilderCatalogs"))
        {
            saved.CatalogDirectory = development.CatalogDirectory;
            migrated = true;
        }
        if (IsObsoleteBinDefault(saved.MetadataDirectory, appRoot, "DatabaseBuilderMetadata") ||
            IsDisposableIdeCopy(saved.MetadataDirectory, development.RepositoryRoot, "DatabaseBuilderMetadata"))
        {
            saved.MetadataDirectory = development.MetadataDirectory;
            migrated = true;
        }
        if (IsObsoleteBinDefault(saved.OutputDirectory, appRoot, "DatabasePackages"))
        {
            saved.OutputDirectory = development.OutputDirectory;
            migrated = true;
        }
        if (string.IsNullOrWhiteSpace(saved.LocalMidsApplicationFolder))
        {
            saved.LocalMidsApplicationFolder = development.MidsApplicationDirectory;
            migrated = true;
        }
        if (string.IsNullOrWhiteSpace(saved.SourceRoot) && Directory.Exists(development.DefaultOmniRoot))
        {
            saved.SourceRoot = development.DefaultOmniRoot;
            migrated = true;
        }
        if (migrated) saved.ConfigurationOrigin = "Auto-detected";
        return saved;
    }

    public static void EnsureDurableCatalogDirectory(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException("Choose the provider catalog folder.");

        var fullPath = Path.GetFullPath(value);
        if (!ContainsPathSegment(fullPath, "bin") && !ContainsPathSegment(fullPath, "obj")) return;

        throw new InvalidDataException(
            "The provider catalog folder is inside a disposable bin/obj build-output directory. " +
            "Choose the repository DatabaseBuilderCatalogs folder so approved choices survive IDE rebuilds.");
    }

    private static bool IsObsoleteBinDefault(string value, string appRoot, string leaf)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        try
        {
            return Path.GetFullPath(value).Equals(
                Path.Combine(appRoot, leaf), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsDisposableIdeCopy(string value, string repositoryRoot, string leaf)
    {
        if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(repositoryRoot)) return false;
        try
        {
            var fullPath = Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var root = Path.GetFullPath(repositoryRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
                   Path.GetFileName(fullPath).Equals(leaf, StringComparison.OrdinalIgnoreCase) &&
                   (ContainsPathSegment(fullPath, "bin") || ContainsPathSegment(fullPath, "obj"));
        }
        catch
        {
            return false;
        }
    }

    private static bool ContainsPathSegment(string path, string segment) =>
        path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
            .Any(part => part.Equals(segment, StringComparison.OrdinalIgnoreCase));
}
