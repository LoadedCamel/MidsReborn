using System;
using System.Reflection;
using Mids_Reborn.Core.Base.Data_Classes;

namespace Mids_Reborn.Core.Base.Master_Classes
{
    public static class MidsContext
    {
        public const string AppName = "Mids Reborn";
        public const string Title = "Mids Reborn";

        private static readonly Assembly ThisAssembly = typeof(MidsContext).Assembly;

        public static string AssemblyVersion => GetInformationalVersion();

        public static string AssemblyFileVersion => AppFileVersion.ToString();

        public static Version AppFileVersion { get; } = GetFileVersion();

        public static string VersionPrefix => GetAssemblyMetadata("MidsVersionPrefix") ??
                                              $"{AppFileVersion.Major}.{AppFileVersion.Minor}.{AppFileVersion.Build}";

        public static string VersionSuffix => GetAssemblyMetadata("MidsVersionSuffix") ?? string.Empty;

        public static int ReleaseRevision => int.TryParse(
            GetAssemblyMetadata("MidsReleaseRevision"), out var revision)
            ? revision
            : AppFileVersion.Revision;

        public static string ReleaseLabel => GetAssemblyMetadata("MidsReleaseLabel") ?? string.Empty;

        public static string BuildConfiguration => GetAssemblyMetadata("MidsBuildConfiguration") ?? string.Empty;

        public static string DisplayVersion => GetDisplayVersion();

        public static string DisplayVersionWithConfiguration =>
            BuildConfiguration.Equals("Debug", StringComparison.OrdinalIgnoreCase)
                ? $"{DisplayVersion} (Debug)"
                : DisplayVersion;

        public static string AppVersionStatus => ReleaseLabel;

        public const int MathLevelBase = 49;
        public const int MathLevelExemp = -1;

        internal static bool EnhCheckMode = false;

        internal static Archetype? Archetype;
        internal static Character? Character;
        internal static Build? Build;

        public static ConfigData? Config => ConfigData.Current;

        private static string GetInformationalVersion()
        {
            var informationalVersion = ThisAssembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;

            if (!string.IsNullOrWhiteSpace(informationalVersion))
            {
                return informationalVersion.Split('+')[0];
            }

            return $"{AppFileVersion.Major}.{AppFileVersion.Minor}.{AppFileVersion.Build}";
        }

        private static Version GetFileVersion()
        {
            var fileVersion = ThisAssembly
                .GetCustomAttribute<AssemblyFileVersionAttribute>()
                ?.Version;

            if (Version.TryParse(fileVersion, out var parsedVersion))
            {
                return parsedVersion;
            }

            return ThisAssembly.GetName().Version ?? new Version(0, 0, 0, 0);
        }

        private static string GetDisplayVersion()
        {
            if (string.IsNullOrWhiteSpace(VersionSuffix))
            {
                return VersionPrefix;
            }

            var parts = VersionSuffix.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0)
            {
                return VersionPrefix;
            }

            var phase = parts[0].ToLowerInvariant() switch
            {
                "alpha" => "Alpha",
                "beta" => "Beta",
                "rc" => "RC",
                _ => parts[0]
            };
            return parts.Length == 1
                ? $"{VersionPrefix} {phase}"
                : $"{VersionPrefix} {phase} {string.Join(' ', parts[1..])}";
        }

        private static string? GetAssemblyMetadata(string key)
        {
            foreach (var metadata in ThisAssembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            {
                if (metadata.Key.Equals(key, StringComparison.Ordinal))
                {
                    return metadata.Value;
                }
            }

            return null;
        }
    }
}
