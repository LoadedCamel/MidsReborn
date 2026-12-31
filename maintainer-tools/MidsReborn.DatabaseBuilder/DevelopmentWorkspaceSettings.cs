using System.Text.Json;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class DevelopmentWorkspaceSettings
{
    public string RepositoryRoot { get; set; } = string.Empty;
    public string MidsProjectPath { get; set; } = string.Empty;
    public string MidsProjectDirectory { get; set; } = string.Empty;
    public string MidsExecutablePath { get; set; } = string.Empty;
    public string Configuration { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public string MidsConfiguration { get; set; } = string.Empty;
    public string MidsPlatform { get; set; } = string.Empty;
    public string TargetFramework { get; set; } = string.Empty;
    public string RulesDirectory { get; set; } = string.Empty;
    public string CatalogDirectory { get; set; } = string.Empty;
    public string MetadataDirectory { get; set; } = string.Empty;
    public string OutputDirectory { get; set; } = string.Empty;
    public string MidsApplicationDirectory { get; set; } = string.Empty;
    public string DefaultOmniRoot { get; set; } = string.Empty;
    public static DevelopmentWorkspaceSettings? TryLoad()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "builder.development.json");
        if (!File.Exists(path)) return null;
        try
        {
            var value = JsonSerializer.Deserialize<DevelopmentWorkspaceSettings>(
                File.ReadAllText(path), DashboardProtocol.JsonOptions);
            if (value is null) return null;
            value.Normalize(path);
            return value;
        }
        catch (Exception exception) when (exception is JsonException or IOException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public WorkspaceSettings ToWorkspaceSettings() => new()
    {
        WorkspaceMode = BuilderWorkspaceMode.Ide,
        SourceRoot = Directory.Exists(DefaultOmniRoot) ? DefaultOmniRoot : string.Empty,
        OutputDirectory = this.OutputDirectory,
        RulesDirectory = RulesDirectory,
        CatalogDirectory = CatalogDirectory,
        MetadataDirectory = MetadataDirectory,
        LocalMidsApplicationFolder = MidsApplicationDirectory,
        MidsExecutablePath = MidsExecutablePath,
        MidsProjectPath = MidsProjectPath,
        ConfigurationOrigin = "Auto-detected"
    };

    private void Normalize(string manifestPath)
    {
        var baseDirectory = Path.GetDirectoryName(manifestPath)!;
        RepositoryRoot = Resolve(baseDirectory, RepositoryRoot);
        MidsProjectPath = Resolve(baseDirectory, MidsProjectPath);
        MidsProjectDirectory = Resolve(baseDirectory, MidsProjectDirectory);
        MidsExecutablePath = Resolve(baseDirectory, MidsExecutablePath);
        RulesDirectory = Resolve(baseDirectory, RulesDirectory);
        CatalogDirectory = Resolve(baseDirectory, CatalogDirectory);
        MetadataDirectory = Resolve(baseDirectory, MetadataDirectory);
        OutputDirectory = Resolve(baseDirectory, OutputDirectory);
        MidsApplicationDirectory = Resolve(baseDirectory, MidsApplicationDirectory);
        DefaultOmniRoot = string.IsNullOrWhiteSpace(DefaultOmniRoot)
            ? string.Empty
            : Resolve(baseDirectory, DefaultOmniRoot);
        if (string.IsNullOrWhiteSpace(MidsExecutablePath) && !string.IsNullOrWhiteSpace(MidsApplicationDirectory))
            MidsExecutablePath = Path.Combine(MidsApplicationDirectory, "MidsReborn.exe");
        var resolution = BuilderWorkspaceResolver.ResolveIde(this);
        MidsProjectPath = resolution.Project!.ProjectPath;
        MidsProjectDirectory = resolution.Project.ProjectDirectory;
        MidsExecutablePath = resolution.MidsExecutablePath;
        MidsApplicationDirectory = Path.GetDirectoryName(resolution.MidsExecutablePath)!;
        OutputDirectory = resolution.OutputDirectory;
    }

    private static string Resolve(string baseDirectory, string value) => string.IsNullOrWhiteSpace(value)
        ? string.Empty
        : Path.GetFullPath(Path.IsPathRooted(value) ? value : Path.Combine(baseDirectory, value));

}
