using System.Text.Json;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Compatibility;
using Mids_Reborn.Core.DatabaseSessions;
using MidsReborn.Data;

namespace Mids_Reborn
{
    internal static class MidsCommandLine
    {
        internal static bool TryRun(string[] args, out int exitCode)
        {
            exitCode = 0;
            if (args.Length == 0) return false;

            try
            {
                switch (args[0].ToLowerInvariant())
                {
                    case "verify-provider-package-runtime":
                        exitCode = VerifyProviderPackageRuntime(args);
                        return true;
                    case "verify-release-candidate":
                        exitCode = VerifyReleaseCandidate(args);
                        return true;
                    case "verify-embedded-provider-runtime":
                        exitCode = VerifyEmbeddedProviderRuntime(args);
                        return true;
                    case "provider-package-runtime-info":
                        Console.WriteLine(JsonSerializer.Serialize(new
                        {
                            supportedSchema = ProviderManifest.CurrentSchemaVersion,
                            applicationVersion = MidsContext.AppFileVersion.ToString(),
                            executable = Environment.ProcessPath ?? string.Empty
                        }));
                        return true;
                    case "export-mhd-picker-inventory":
                        ExportPickerInventory(args);
                        return true;
                    default:
                        return false;
                }
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Maintainer command failed: {exception}");
                exitCode = 2;
                return true;
            }
        }

        private static void ExportPickerInventory(string[] args)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var overwrite = false;
            for (var index = 1; index < args.Length; index++)
            {
                if (args[index].Equals("--overwrite", StringComparison.OrdinalIgnoreCase))
                {
                    overwrite = true;
                    continue;
                }
                if (!args[index].StartsWith("--", StringComparison.Ordinal) || index + 1 >= args.Length)
                    throw new ArgumentException($"Invalid argument '{args[index]}'.");
                values[args[index][2..]] = args[++index];
            }

            if (!Enum.TryParse<ProviderId>(Required("provider"), true, out var provider) || provider == ProviderId.Unknown)
                throw new ArgumentException("--provider must be homecoming, rebirth, or thunderspy.");
            HistoricalMhdPickerInventoryExporter.Export(
                Required("source"),
                Required("output"),
                provider,
                Required("branch"),
                Required("revision"),
                overwrite);
            Console.WriteLine(Path.GetFullPath(Required("output")));

            string Required(string name) => values.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
                ? value
                : throw new ArgumentException($"--{name} is required.");
        }

        private static int VerifyReleaseCandidate(string[] args)
        {
            if (args.Length != 2 || string.IsNullOrWhiteSpace(args[1]))
                throw new ArgumentException(
                    "Usage: MidsReborn.exe verify-release-candidate <development-provider.mrbdb>");

            var packagePath = Path.GetFullPath(args[1]);
            if (!File.Exists(packagePath))
                throw new FileNotFoundException("The provider package does not exist.", packagePath);

            Console.WriteLine("Release-candidate gate: archive bytes are unchanged; installation is not performed.");
            ProviderPackage source;
            try
            {
                source = new ProviderPackageReader().ReadAsync(packagePath).GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Package read/structure validation failed: {exception.Message}");
                return 2;
            }

            var candidate = ReleaseCandidateVerifier.Prepare(source);
            var structure = ReleaseCandidateVerifier.ValidateStructure(candidate);
            foreach (var diagnostic in structure.Diagnostics)
            {
                var writer = diagnostic.Severity == DiagnosticSeverity.Error ? Console.Error : Console.Out;
                writer.WriteLine($"{diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message}");
            }
            if (!structure.IsValid)
            {
                Console.Error.WriteLine("Release-candidate structure validation failed; saved runtime validation was not attempted.");
                return 2;
            }

            RuntimeCompilationResult runtime;
            try
            {
                runtime = ReleaseCandidateVerifier.ValidateEmbeddedRuntime(candidate);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Release-candidate saved runtime validation failed: {exception.Message}");
                return 2;
            }

            foreach (var diagnostic in runtime.Diagnostics)
            {
                var writer = diagnostic.Severity == DiagnosticSeverity.Error ? Console.Error : Console.Out;
                writer.WriteLine($"{diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message}");
            }
            if (!runtime.IsValid)
            {
                Console.Error.WriteLine("Release-candidate saved runtime validation returned blocking diagnostics.");
                return 2;
            }

            Console.WriteLine($"Release-candidate structure and saved Mids runtime passed for {candidate.Manifest.Provider} ({runtime.Coverage.PackageRecords:N0} retained records).");
            Console.WriteLine($"Runtime fingerprint: {runtime.RuntimeFingerprint}");
            Console.WriteLine("Release packaging and installation require the separate release gate.");
            return 0;
        }

        private static int VerifyProviderPackageRuntime(string[] args)
        {
            if (args.Length != 2 || string.IsNullOrWhiteSpace(args[1]))
            {
                throw new ArgumentException(
                    "Usage: MidsReborn.exe verify-provider-package-runtime <provider.mrbdb>");
            }

            var packagePath = Path.GetFullPath(args[1]);
            if (!File.Exists(packagePath))
                throw new FileNotFoundException("The provider package does not exist.", packagePath);

            ProviderPackage package;
            try
            {
                package = new ProviderPackageReader()
                    .ReadAsync(packagePath)
                    .GetAwaiter()
                    .GetResult();
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Package read/structure validation failed: {exception.Message}");
                return 2;
            }

            RuntimeCompilationResult compilation;
            try
            {
                var validation = ProviderPackageValidator.Validate(package,
                    package.Manifest.DevelopmentPackage
                        ? PackageValidationOptions.Development
                        : PackageValidationOptions.Release);
                if (!validation.IsValid)
                    throw new InvalidDataException(string.Join("; ", validation.Diagnostics
                        .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                        .Select(diagnostic => diagnostic.Message)));
                var compilationOptions = package.Manifest.DevelopmentPackage
                    ? RuntimeCompilationOptions.Development
                    : RuntimeCompilationOptions.Release;
                compilation = new ProviderPackageRuntimeCompiler().CompileEmbeddedSnapshot(
                    package, package.Runtime, compilationOptions);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Saved Mids runtime validation failed: {exception}");
                return 2;
            }

            foreach (var diagnostic in compilation.Diagnostics)
            {
                var writer = diagnostic.Severity == DiagnosticSeverity.Error
                    ? Console.Error
                    : Console.Out;
                writer.WriteLine($"{diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message}");
            }

            if (!compilation.IsValid)
            {
                Console.Error.WriteLine("Saved Mids runtime validation returned blocking diagnostics.");
                return 2;
            }

            Console.WriteLine(
                $"{(package.Manifest.DevelopmentPackage ? "Development" : "Release")} runtime verification passed for {package.Manifest.Provider} " +
                $"{package.Manifest.PackageVersion} ({compilation.Coverage.PackageRecords:N0} retained records).");
            Console.WriteLine($"Runtime fingerprint: {compilation.RuntimeFingerprint}");
            return 0;
        }

        private static int VerifyEmbeddedProviderRuntime(string[] args)
        {
            if (args.Length != 2 || string.IsNullOrWhiteSpace(args[1]))
                throw new ArgumentException(
                    "Usage: MidsReborn.exe verify-embedded-provider-runtime <provider.mrbdb>");
            var packagePath = Path.GetFullPath(args[1]);
            if (!File.Exists(packagePath))
                throw new FileNotFoundException("The provider package does not exist.", packagePath);
            var session = DatabaseSessionManager.Instance
                .LoadStagedCustomCandidateAsync(packagePath)
                .GetAwaiter().GetResult();
            Console.WriteLine($"Runtime fingerprint: {session.RuntimeFingerprint}");
            return 0;
        }
    }
}
