namespace MidsReborn.DatabaseBuilder.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--build-homecoming")
            return BuildHomecomingAsync(args[1]).GetAwaiter().GetResult();

        ApplicationConfiguration.Initialize();
        Application.Run(new BuilderDashboardForm());
        return 0;
    }

    private static async Task<int> BuildHomecomingAsync(string sourceRoot)
    {
        try
        {
            var settings = WorkspaceSettings.Load();
            var request = new WorkspaceRequest
            {
                WorkspaceMode = settings.WorkspaceMode,
                MidsProjectPath = settings.MidsProjectPath,
                MidsExecutablePath = settings.MidsExecutablePath,
                SourceRoot = Path.GetFullPath(sourceRoot),
                OutputDirectory = settings.OutputDirectory,
                RulesDirectory = settings.RulesDirectory,
                CatalogDirectory = settings.CatalogDirectory,
                MetadataDirectory = settings.MetadataDirectory,
                Providers = [MidsReborn.Data.ProviderId.Homecoming]
            };
            var results = await new ProviderBuildCoordinator(new Core.DatabaseBuildEngine(),
                new Core.BuildRunStore()).BuildAsync(request, new Progress<Core.BuilderEvent>(),
                CancellationToken.None);
            foreach (var result in results)
                foreach (var diagnostic in result.Diagnostics.Where(item => item.Severity == MidsReborn.Data.DiagnosticSeverity.Error))
                    Console.Error.WriteLine(diagnostic.Message);
            return results.Count == 1 && results[0].Succeeded ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
