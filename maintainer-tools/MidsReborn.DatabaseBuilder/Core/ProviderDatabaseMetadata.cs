using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MidsReborn.Data;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MidsReborn.DatabaseBuilder.Core;

public sealed class ProviderDatabaseMetadata
{
    public const int CurrentSchemaVersion = 1;

    public ProviderId Provider { get; init; }
    public string DatabaseVersion { get; init; } = string.Empty;
    public ProviderDatabaseIdentity Identity { get; init; } = new();
    public string SourcePath { get; init; } = string.Empty;
    public string Digest { get; init; } = string.Empty;
}

public sealed class ProviderDatabaseMetadataDraft
{
    public ProviderId Provider { get; init; }
    public int Issue { get; init; }
    public ProviderContentUnit? ContentUnit { get; init; }
    public int ContentUnitNumber { get; init; }
    public string DatabaseVersion { get; init; } = string.Empty;
    public string DatabaseDate { get; init; } = string.Empty;
    public string SourcePath { get; init; } = string.Empty;

    public bool HasPreparedVersion =>
        Version.TryParse(DatabaseVersion, out _) &&
        DateOnly.TryParseExact(DatabaseDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _);
}

public static class ProviderDatabaseMetadataStore
{
    public static ProviderDatabaseMetadata Load(string? directory, ProviderId provider)
    {
        var draft = ReadForEditing(directory, provider);
        ValidateContent(draft.Issue, draft.ContentUnit, draft.ContentUnitNumber);
        if (!Version.TryParse(draft.DatabaseVersion, out var version) || version.ToString().Split('.').Length < 2)
            throw new InvalidDataException($"Provider database metadata '{draft.SourcePath}' requires a valid database version.");
        if (!DateOnly.TryParseExact(draft.DatabaseDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _))
            throw new InvalidDataException($"Provider database metadata '{draft.SourcePath}' requires database.date formatted as yyyy-MM-dd.");

        var bytes = File.ReadAllBytes(draft.SourcePath);
        return new ProviderDatabaseMetadata
        {
            Provider = provider,
            DatabaseVersion = version.ToString(),
            Identity = new ProviderDatabaseIdentity
            {
                Issue = draft.Issue,
                ContentUnit = draft.ContentUnit!.Value,
                ContentUnitNumber = draft.ContentUnitNumber,
                DatabaseDate = draft.DatabaseDate
            },
            SourcePath = draft.SourcePath,
            Digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()
        };
    }

    public static ProviderDatabaseMetadataDraft ReadForEditing(string? directory, ProviderId provider)
    {
        if (provider == ProviderId.Unknown)
            throw new ArgumentOutOfRangeException(nameof(provider), "Provider database metadata cannot be loaded for Unknown.");
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidDataException("A provider database metadata directory is required.");

        var path = Path.Combine(Path.GetFullPath(directory), FileName(provider));
        if (!File.Exists(path))
        {
            return new ProviderDatabaseMetadataDraft { Provider = provider, SourcePath = path };
        }

        try
        {
            var deserializer = new DeserializerBuilder()
                .WithNamingConvention(UnderscoredNamingConvention.Instance)
                .WithEnumNamingConvention(UnderscoredNamingConvention.Instance)
                .WithDuplicateKeyChecking()
                .Build();
            using var reader = new StreamReader(path, new UTF8Encoding(false, true));
            var file = deserializer.Deserialize<ProviderDatabaseMetadataFile>(reader)
                       ?? new ProviderDatabaseMetadataFile();
            if (file.SchemaVersion != ProviderDatabaseMetadata.CurrentSchemaVersion)
                throw new InvalidDataException($"Provider database metadata '{path}' uses schema {file.SchemaVersion}; expected {ProviderDatabaseMetadata.CurrentSchemaVersion}.");
            if (!Enum.TryParse<ProviderId>(file.Provider, true, out var declared) || declared != provider)
                throw new InvalidDataException($"Provider database metadata '{path}' declares '{file.Provider}', expected '{ProviderName(provider)}'.");

            return new ProviderDatabaseMetadataDraft
            {
                Provider = provider,
                Issue = file.Content.Issue,
                ContentUnit = file.Content.Unit,
                ContentUnitNumber = file.Content.Number,
                DatabaseVersion = file.Database.Version?.Trim() ?? string.Empty,
                DatabaseDate = file.Database.Date?.Trim() ?? string.Empty,
                SourcePath = path
            };
        }
        catch (Exception exception) when (exception is not InvalidDataException)
        {
            throw new InvalidDataException($"Provider database metadata '{path}' is invalid: {exception.Message}", exception);
        }
    }

    public static ProviderDatabaseMetadataDraft SaveContentIdentity(
        string directory,
        ProviderId provider,
        int issue,
        ProviderContentUnit unit,
        int number)
    {
        ValidateContent(issue, unit, number);
        var current = ReadForEditing(directory, provider);
        Write(directory, provider, issue, unit, number, current.DatabaseVersion, current.DatabaseDate);
        return ReadForEditing(directory, provider);
    }

    public static ProviderDatabaseMetadataDraft PrepareNextVersion(
        string directory,
        ProviderId provider,
        DateOnly date,
        string? expectedVersion = null,
        string? expectedDate = null)
    {
        var current = ReadForEditing(directory, provider);
        ValidateContent(current.Issue, current.ContentUnit, current.ContentUnitNumber);
        Version? currentVersion = null;
        if (!string.IsNullOrWhiteSpace(current.DatabaseVersion) &&
            !Version.TryParse(current.DatabaseVersion, out currentVersion))
        {
            throw new InvalidDataException($"Provider database metadata '{current.SourcePath}' contains invalid database.version '{current.DatabaseVersion}'.");
        }

        var next = ProviderDatabaseVersioner.GetNextVersion(currentVersion, date);
        var nextDate = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if ((!string.IsNullOrWhiteSpace(expectedVersion) &&
             !next.ToString().Equals(expectedVersion, StringComparison.Ordinal)) ||
            (!string.IsNullOrWhiteSpace(expectedDate) &&
             !nextDate.Equals(expectedDate, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException(
                "The provider database version preview is stale. Refresh Database Output and review the new proposal before preparing it.");
        }
        Write(directory, provider, current.Issue, current.ContentUnit!.Value, current.ContentUnitNumber,
            next.ToString(), nextDate);
        return ReadForEditing(directory, provider);
    }

    private static void ValidateContent(int issue, ProviderContentUnit? unit, int number)
    {
        if (issue < 1) throw new InvalidDataException("Provider database Issue must be at least 1.");
        if (unit is null || !Enum.IsDefined(unit.Value))
            throw new InvalidDataException("Provider database content unit must be Page or Volume.");
        if (number < 1) throw new InvalidDataException("Provider database Page or Volume number must be at least 1.");
    }

    private static void Write(
        string directory,
        ProviderId provider,
        int issue,
        ProviderContentUnit unit,
        int number,
        string version,
        string date)
    {
        var root = Path.GetFullPath(directory);
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, FileName(provider));
        var file = new ProviderDatabaseMetadataFile
        {
            SchemaVersion = ProviderDatabaseMetadata.CurrentSchemaVersion,
            Provider = ProviderName(provider),
            Content = new ProviderContentMetadataFile { Issue = issue, Unit = unit, Number = number },
            Database = new ProviderReleaseMetadataFile { Version = version, Date = date }
        };
        var serializer = new SerializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .WithEnumNamingConvention(UnderscoredNamingConvention.Instance)
            .ConfigureDefaultValuesHandling(DefaultValuesHandling.Preserve)
            .Build();
        var yaml = serializer.Serialize(file).ReplaceLineEndings("\n");
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, yaml, new UTF8Encoding(false));
        File.Move(temporary, path, true);
    }

    private static string FileName(ProviderId provider) => $"{ProviderName(provider)}.yaml";

    private static string ProviderName(ProviderId provider) => provider switch
    {
        ProviderId.Homecoming => "homecoming",
        ProviderId.Rebirth => "rebirth",
        ProviderId.Thunderspy => "thunderspy",
        _ => throw new ArgumentOutOfRangeException(nameof(provider))
    };

    private sealed class ProviderDatabaseMetadataFile
    {
        public int SchemaVersion { get; set; }
        public string Provider { get; set; } = string.Empty;
        public ProviderContentMetadataFile Content { get; set; } = new();
        public ProviderReleaseMetadataFile Database { get; set; } = new();
    }

    private sealed class ProviderContentMetadataFile
    {
        public int Issue { get; set; }
        public ProviderContentUnit? Unit { get; set; }
        public int Number { get; set; }
    }

    private sealed class ProviderReleaseMetadataFile
    {
        public string Version { get; set; } = string.Empty;
        public string Date { get; set; } = string.Empty;
    }
}
