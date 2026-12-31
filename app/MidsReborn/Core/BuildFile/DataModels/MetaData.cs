using System;
using Mids_Reborn.Core.DatabaseSessions;

namespace Mids_Reborn.Core.BuildFile.DataModels
{
    public class MetaData
    {
        public string App { get; set; }
        public Version Version { get; set; }
        public string Database { get; set; }
        public Version DatabaseVersion { get; set; }
        public string DatabaseProvider { get; set; }
        public string DatabasePackageVersion { get; set; }
        public int DatabasePackageSchemaVersion { get; set; }
        public string DatabaseInputDigest { get; set; }
        public string DatabaseId { get; set; }

        public MetaData()
        {
            App = string.Empty;
            Version = new Version(0, 0);
            Database = string.Empty;
            DatabaseVersion = new Version(0, 0);
            DatabaseProvider = string.Empty;
            DatabasePackageVersion = string.Empty;
            DatabasePackageSchemaVersion = 0;
            DatabaseInputDigest = string.Empty;
            DatabaseId = string.Empty;
        }

        public MetaData(
            string app,
            Version version,
            string database,
            Version databaseVersion,
            string? databaseProvider = null,
            string? databasePackageVersion = null)
        {
            App = app;
            Version = version;
            Database = database;
            DatabaseVersion = databaseVersion;
            DatabaseProvider = databaseProvider ?? string.Empty;
            DatabasePackageVersion = databasePackageVersion ??
                                     DatabaseSessionManager.Instance.Current?.Version ??
                                     databaseVersion.ToString();
            DatabasePackageSchemaVersion = DatabaseSessionManager.Instance.Current?.Manifest.SchemaVersion ?? 0;
            DatabaseInputDigest = DatabaseSessionManager.Instance.Current?.Manifest.InputDigestSha256 ?? string.Empty;
            DatabaseId = DatabaseSessionManager.Instance.Current?.DatabaseId ?? string.Empty;
        }
    }
}
