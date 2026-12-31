using System.Security.Cryptography;
using System.Text;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Computes the exact source/catalog/rules/metadata digest stored in a provider
/// package. Promotion uses the same calculation as a build so a package cannot
/// be signed after any of its inputs have changed.
/// </summary>
public static class ProviderBuildInputDigest
{
    public static async Task<string> EvaluateAsync(
        BuildRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Directory.Exists(request.SourceDirectory))
            throw new DirectoryNotFoundException(request.SourceDirectory);

        var metadata = request.DatabaseMetadata ??
                       ProviderDatabaseMetadataStore.Load(request.MetadataDirectory, request.Provider);
        var rules = PlannerRuleSet.Load(request.RulesDirectory, request.Provider);
        var catalog = ProviderCatalog.Load(request.CatalogDirectory, request.Provider);
        var files = OmniSourceFileDiscovery.EnumerateRecords(request.SourceDirectory);
        var sourceIndex = await OmniSourceIndex.BuildAsync(
            request.Provider,
            request.SourceDirectory,
            files,
            cancellationToken).ConfigureAwait(false);
        if (sourceIndex.Duplicates.Any(duplicate => !duplicate.Equivalent))
            throw new InvalidDataException("The provider source contains conflicting stable-key records and cannot be promoted.");

        var inputs = sourceIndex.Locations
            .Select(location => (location.RelativePath, location.SourceHash))
            .ToList();
        var normalizer = new OmniRecordNormalizer(new OmniSchemaAudit());
        foreach (var path in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Path.GetFileName(path).Equals("diagnostics.json", StringComparison.OrdinalIgnoreCase) ||
                sourceIndex.IsIndexedPath(path))
            {
                continue;
            }

            var records = await normalizer.ReadAsync(request.SourceDirectory, path, cancellationToken)
                .ConfigureAwait(false);
            inputs.AddRange(records.Select(record => (record.Record.SourcePath, record.Record.SourceHash)));
        }

        inputs.AddRange(ProviderRuntimeParameterCompiler.GetCombatModifierInputIdentities(request.SourceDirectory));

        return Compute(
            inputs,
            OmniRecordNormalizer.ReadSourceRevision(request.SourceDirectory),
            catalog.Digest,
            rules.Digest,
            metadata.Digest);
    }

    public static string Compute(
        IEnumerable<(string Path, string Hash)> normalizedInputs,
        string sourceRevision,
        string catalogDigest,
        string rulesDigest,
        string metadataDigest)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Append(string value)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(value));
            hash.AppendData([0]);
        }

        Append(sourceRevision);
        Append(catalogDigest);
        Append(rulesDigest);
        Append(metadataDigest);
        foreach (var input in normalizedInputs
                     .OrderBy(input => input.Path, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(input => input.Hash, StringComparer.Ordinal))
        {
            Append(input.Path);
            Append(input.Hash);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
