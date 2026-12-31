using System.Globalization;
using System.Diagnostics;
using Mids_Reborn.Core.Utils;
using MidsReborn.UpdateCore;

namespace Mids_Reborn
{
    internal static class Program
    {
        /// <summary>
        ///     The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            var root = InstallLayout.GetInstallRoot();
            var managedApp = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\')
                .Equals(Path.GetFullPath(InstallLayout.AppDirectory(root)).TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase);
            if (managedApp && Environment.GetEnvironmentVariable(InstallLayout.LauncherEnvironment) != "1")
            {
                var launcher = Path.Combine(root, "MidsLauncher.exe");
                if (!File.Exists(launcher)) throw new FileNotFoundException("The root launcher is missing.", launcher);
                var maintainerCommand = args.Length > 0 && new[]
                {
                    "verify-provider-package-runtime", "verify-release-candidate",
                    "verify-embedded-provider-runtime", "provider-package-runtime-info", "export-mhd-picker-inventory"
                }.Contains(args[0], StringComparer.OrdinalIgnoreCase);
                var start = new ProcessStartInfo(launcher)
                {
                    UseShellExecute = !maintainerCommand,
                    RedirectStandardOutput = maintainerCommand,
                    RedirectStandardError = maintainerCommand
                };
                foreach (var argument in args) start.ArgumentList.Add(argument);
                using var handoff = Process.Start(start) ?? throw new IOException("The root launcher did not start.");
                if (maintainerCommand)
                {
                    var output = handoff.StandardOutput.ReadToEndAsync();
                    var error = handoff.StandardError.ReadToEndAsync();
                    handoff.WaitForExit();
                    Console.Out.Write(output.GetAwaiter().GetResult());
                    Console.Error.Write(error.GetAwaiter().GetResult());
                    Environment.ExitCode = handoff.ExitCode;
                }
                return;
            }
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            Thread.CurrentThread.CurrentUICulture = CultureInfo.InvariantCulture;

            if (MidsCommandLine.TryRun(args, out var exitCode))
            {
                Environment.ExitCode = exitCode;
                return;
            }

            Fonts.BuildFontCollection();

            ApplicationConfiguration.Initialize();
            Application.Run(new MrbAppContext(args));
        }
    }
}
