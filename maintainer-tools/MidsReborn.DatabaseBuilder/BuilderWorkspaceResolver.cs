using MidsReborn.Data;
using System.Xml.Linq;

namespace MidsReborn.DatabaseBuilder.Desktop;

public enum BuilderWorkspaceMode
{
    Standalone = 0,
    Ide = 1
}

public sealed record MidsProjectDescriptor(
    string ProjectPath,
    string ProjectDirectory,
    string OutputDirectory,
    string ExecutablePath);

public sealed record BuilderWorkspaceResolution(
    BuilderWorkspaceMode Mode,
    string OutputDirectory,
    string MidsExecutablePath,
    MidsProjectDescriptor? Project);

public static class BuilderWorkspaceResolver
{
    internal static BuilderWorkspaceResolution ResolveIde(DevelopmentWorkspaceSettings development)
    {
        ArgumentNullException.ThrowIfNull(development);
        var projectPath = RequireFile(development.MidsProjectPath, "The recorded MidsReborn project");
        if (!Path.GetFileName(projectPath).Equals("MidsReborn.csproj", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The IDE workspace project '{projectPath}' is not MidsReborn.csproj.");
        ValidateMidsApplicationProject(projectPath);

        var projectDirectory = Path.GetDirectoryName(projectPath)!;
        var recordedProjectDirectory = Path.GetFullPath(development.MidsProjectDirectory);
        if (!projectDirectory.Equals(recordedProjectDirectory, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The generated IDE workspace contains inconsistent Mids project paths.");

        var outputDirectory = Path.GetFullPath(development.OutputDirectory);
        var expectedOutput = Path.GetFullPath(Path.Combine(development.RepositoryRoot, "ProviderDatabases"));
        if (!outputDirectory.Equals(expectedOutput, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The IDE provider output must be ProviderDatabases.");

        var executablePath = RequireFile(development.MidsExecutablePath, "The configuration-matched Mids executable");
        var buildOutputRoot = Path.GetFullPath(Path.Combine(projectDirectory, "bin"))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!executablePath.StartsWith(buildOutputRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "The generated IDE workspace executable does not belong to the recorded MidsReborn project build output.");
        }
        if (!string.IsNullOrWhiteSpace(development.MidsApplicationDirectory) &&
            !Path.GetDirectoryName(executablePath)!.Equals(
                Path.GetFullPath(development.MidsApplicationDirectory),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "The generated IDE workspace executable does not match its recorded configuration output directory.");
        }
        return new BuilderWorkspaceResolution(
            BuilderWorkspaceMode.Ide,
            outputDirectory,
            executablePath,
            new MidsProjectDescriptor(projectPath, projectDirectory, outputDirectory, executablePath));
    }

    public static BuilderWorkspaceResolution ResolveStandalone(string? rememberedExecutablePath)
    {
        var candidates = new[]
        {
            rememberedExecutablePath,
            Path.Combine(AppContext.BaseDirectory, "MidsReborn.exe")
        };
        var executable = candidates
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => TryNormalizeExecutable(path!))
            .FirstOrDefault(path => path is not null);

        var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MidsReborn", "DatabaseBuilder", "provider-bundles");
        return new BuilderWorkspaceResolution(
            BuilderWorkspaceMode.Standalone,
            Path.GetFullPath(output),
            executable ?? string.Empty,
            null);
    }

    public static string ResolveProviderPackagePath(BuilderWorkspaceResolution workspace, ProviderId provider) =>
        ProviderStorageLayout.GetPackagePath(workspace.OutputDirectory, provider);

    public static string RequireExecutable(string value)
    {
        var executable = TryNormalizeExecutable(value);
        return executable ?? throw new FileNotFoundException(
            "Select the exact MidsReborn.exe used for database validation and testing.", value);
    }

    private static string? TryNormalizeExecutable(string value)
    {
        try
        {
            var fullPath = Path.GetFullPath(value);
            if (Directory.Exists(fullPath)) fullPath = Path.Combine(fullPath, "MidsReborn.exe");
            return File.Exists(fullPath) &&
                   Path.GetFileName(fullPath).Equals("MidsReborn.exe", StringComparison.OrdinalIgnoreCase)
                ? fullPath
                : null;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or
                                           PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string RequireFile(string path, string description)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidDataException($"{description} was not recorded by the IDE build.");
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath)) throw new FileNotFoundException($"{description} no longer exists.", fullPath);
        return fullPath;
    }

    private static void ValidateMidsApplicationProject(string projectPath)
    {
        try
        {
            var document = XDocument.Load(projectPath, LoadOptions.None);
            var properties = document.Descendants()
                .Where(element => element.Parent?.Name.LocalName == "PropertyGroup")
                .GroupBy(element => element.Name.LocalName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Last().Value.Trim(), StringComparer.OrdinalIgnoreCase);
            var outputType = properties.GetValueOrDefault("OutputType");
            var useWindowsForms = properties.GetValueOrDefault("UseWindowsForms");
            var assemblyName = properties.GetValueOrDefault("AssemblyName");
            if (!string.Equals(outputType, "WinExe", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(useWindowsForms, "true", StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(assemblyName) &&
                 !string.Equals(assemblyName, "MidsReborn", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException(
                    "The recorded MidsReborn.csproj is not the Mids Reborn Windows Forms application project.");
            }
        }
        catch (System.Xml.XmlException exception)
        {
            throw new InvalidDataException("The recorded MidsReborn.csproj is not valid MSBuild XML.", exception);
        }
    }
}
