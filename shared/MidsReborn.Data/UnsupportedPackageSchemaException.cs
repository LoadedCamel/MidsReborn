namespace MidsReborn.Data;

public sealed class UnsupportedPackageSchemaException : IOException
{
    public UnsupportedPackageSchemaException(int actualSchemaVersion, int supportedSchemaVersion)
        : base($"Package schema {actualSchemaVersion} is not supported by schema {supportedSchemaVersion}. Rebuild the provider database with the current Database Builder.")
    {
        ActualSchemaVersion = actualSchemaVersion;
        SupportedSchemaVersion = supportedSchemaVersion;
    }

    public int ActualSchemaVersion { get; }
    public int SupportedSchemaVersion { get; }
}
