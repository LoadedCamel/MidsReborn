namespace MidsReborn.Data;

public static class ProviderPackageCloner
{
    public static ProviderManifest CloneManifest(ProviderManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return PackageSerialization.Clone(manifest);
    }

    public static ProviderPackage Clone(ProviderPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        var records = PackageSerialization.Clone(new PackageRecordSection
        {
            Kind = RecordKind.Unknown,
            Records = package.Records
        }).Records;
        var presentation = PackageSerialization.Clone(new PackagePresentationSection
        {
            Projections = package.Projections,
            Aliases = package.Aliases
        });
        return new ProviderPackage
        {
            Manifest = CloneManifest(package.Manifest),
            Progression = PackageSerialization.Clone(package.Progression),
            StaticPlannerProfile = PackageSerialization.Clone(package.StaticPlannerProfile),
            PlannerState = PackageSerialization.Clone(package.PlannerState),
            PlannerInputs = PackageSerialization.Clone(package.PlannerInputs),
            EnhancementCatalog = PackageSerialization.Clone(package.EnhancementCatalog),
            RuntimeParameters = PackageSerialization.Clone(package.RuntimeParameters),
            Records = records,
            Projections = presentation.Projections,
            Aliases = presentation.Aliases,
            LegacyCompatibility = PackageSerialization.Clone(package.LegacyCompatibility),
            LocalEdits = PackageSerialization.Clone(package.LocalEdits),
            Runtime = PackageSerialization.Clone(package.Runtime),
            Assets = package.Assets.Select(asset => new PackageAsset
            {
                Path = asset.Path,
                Content = asset.Content.ToArray()
            }).ToList(),
            Diagnostics = package.Diagnostics.Select(diagnostic => new PackageDiagnostic
            {
                Severity = diagnostic.Severity,
                Code = diagnostic.Code,
                Message = diagnostic.Message,
                RecordKey = diagnostic.RecordKey,
                SourcePath = diagnostic.SourcePath,
                SourceField = diagnostic.SourceField
            }).ToList()
        };
    }
}
