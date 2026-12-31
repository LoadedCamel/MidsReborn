using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal static class BuilderReportPaths
{
    public static string GetBuildReportPath(ProviderId provider) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MidsReborn", "DatabaseBuilder", "Reports",
        $"{Path.GetFileNameWithoutExtension(ProviderStorageLayout.GetPackageFileName(provider))}.report.md");
}
