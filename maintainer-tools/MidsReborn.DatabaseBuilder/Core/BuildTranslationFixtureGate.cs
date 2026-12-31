using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

internal static class BuildTranslationFixtureGate
{
    private const string ResourceName = "MidsReborn.DatabaseBuilder.Core.Inputs.Historical.serialized-build-identities-v1.json";
    private static readonly Lazy<IReadOnlyList<SerializedIdentityFixture>> Fixtures = new(Load);

    internal static IReadOnlyList<BuildDiagnostic> Evaluate(ProviderPackage package)
    {
        var results = new List<BuildDiagnostic>();
        foreach (var fixture in Fixtures.Value.Where(item => item.Provider == package.Manifest.Provider))
        {
            // Reduced unit-test packages do not claim the entire live provider
            // graph. A known build reference is a release gate only when its
            // owning powerset exists in this candidate.
            var set = fixture.LegacyUid[..fixture.LegacyUid.LastIndexOf('.')];
            if (!package.Records.Any(record => record.Key.Equals($"powerset:{set}", StringComparison.OrdinalIgnoreCase)))
                continue;
            var sources = HistoricalTranslationCatalog.GetSources(fixture.Provider)
                .Where(item => item.DatabaseVersion.Equals(fixture.DatabaseVersion, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (sources.Length == 0)
            {
                results.Add(Diagnostic(fixture, "MRBTRANSLATIONFIXTURE001",
                    $"The {fixture.Format} build saved '{fixture.LegacyUid}' with database {fixture.DatabaseVersion}, but no original MHD snapshot for that exact database is catalogued. Do not infer it from app {fixture.ApplicationVersion} or a neighboring database."));
                continue;
            }
            foreach (var source in sources)
            {
                var covered = package.LegacyCompatibility.ScopedTranslations.Rules.Any(rule =>
                    ((rule.SourceId.Equals(source.Id, StringComparison.OrdinalIgnoreCase) &&
                      rule.SourceHash.Equals(source.Hash, StringComparison.OrdinalIgnoreCase)) ||
                     rule.CoveredSources.Any(item => item.SourceId.Equals(source.Id, StringComparison.OrdinalIgnoreCase) &&
                                                     item.SourceHash.Equals(source.Hash, StringComparison.OrdinalIgnoreCase))) &&
                    rule.Kind.ToString().Equals(fixture.Kind, StringComparison.OrdinalIgnoreCase) &&
                    rule.ReferenceType.Equals(fixture.ReferenceType, StringComparison.OrdinalIgnoreCase) &&
                    rule.LegacyUid.Equals(fixture.LegacyUid, StringComparison.OrdinalIgnoreCase) &&
                    rule.TargetDataKey.Equals(fixture.ExpectedTargetKey, StringComparison.OrdinalIgnoreCase));
                if (!covered)
                    results.Add(Diagnostic(fixture, "MRBTRANSLATIONFIXTURE002",
                        $"No reviewed scoped rule maps the {fixture.Format} reference '{fixture.LegacyUid}' from database {fixture.DatabaseVersion} ({source.Id}) to '{fixture.ExpectedTargetKey}'."));
            }
        }
        return results;
    }

    private static BuildDiagnostic Diagnostic(SerializedIdentityFixture fixture, string code, string message) => new()
    {
        Severity = DiagnosticSeverity.Warning,
        Code = code,
        Title = "Serialized build reference lacks reviewed translation evidence",
        GroupKey = "build-translation:serialized-fixture",
        Provider = fixture.Provider,
        RecordKey = fixture.ExpectedTargetKey,
        SourcePath = "MidsReborn.DatabaseBuilder/Core/Inputs/Historical/serialized-build-identities-v1.json",
        SourceField = fixture.SourceFileSha256,
        ContentCategory = "Build translations",
        Message = $"{message} Evidence: {fixture.Evidence}",
        SuggestedResolution = "Open Build Translations. Add the exact historical source if missing, select the observed reference, review the current target, and approve a scoped rule."
    };

    private static IReadOnlyList<SerializedIdentityFixture> Load()
    {
        using var stream = typeof(BuildTranslationFixtureGate).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException("Serialized build-identity fixture resource is missing.");
        var document = JsonSerializer.Deserialize<SerializedIdentityFixtureFile>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        }) ?? throw new InvalidDataException("Serialized build-identity fixtures are empty.");
        if (document.ContractVersion != 1 || document.Fixtures.Count == 0)
            throw new InvalidDataException("Serialized build-identity fixture contract is unsupported or empty.");
        return document.Fixtures;
    }

    private sealed class SerializedIdentityFixtureFile
    {
        public int ContractVersion { get; set; }
        public List<SerializedIdentityFixture> Fixtures { get; set; } = [];
    }

    private sealed class SerializedIdentityFixture
    {
        public ProviderId Provider { get; set; }
        public string Format { get; set; } = string.Empty;
        public string ApplicationVersion { get; set; } = string.Empty;
        public string DatabaseVersion { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string ReferenceType { get; set; } = string.Empty;
        public string LegacyUid { get; set; } = string.Empty;
        public string ExpectedTargetKey { get; set; } = string.Empty;
        public string SourceFileSha256 { get; set; } = string.Empty;
        public string Evidence { get; set; } = string.Empty;
    }
}
