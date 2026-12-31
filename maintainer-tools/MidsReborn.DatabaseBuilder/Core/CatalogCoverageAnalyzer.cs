using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

internal static class CatalogCoverageAnalyzer
{
    private static readonly string[] InternalSignals =
    [
        "SilentPowers", "Silent_Powers", "Phasing", "Art_Test", "Developer", "Debug", "Test_Powers",
        "_Helper", "_Payload", "_Redirect", "_Silent", "_NoFX", "_FX_Only", "_Token", "Lore_Pet"
    ];

    private static readonly HashSet<string> ReviewedAutomaticCandidatePowersets = new(DataKeyComparer.Instance)
    {
        "powerset:Inherent.Inherent"
    };

    public static CatalogCoverageAnalysis Analyze(
        StagedProviderGraph graph,
        ProviderCatalog catalog,
        ProviderId provider,
        ScopeResult scope,
        List<BuildDiagnostic> diagnostics,
        OmniSourceIndex? sourceIndex = null)
    {
        var rows = new List<CatalogCoverageRow>();
        var mechanicallyReferencedPowers = FindMechanicallyReferencedPowers(graph);
        foreach (var record in graph.Records
                     .Where(record => record.Kind == RecordKind.Power)
                     .OrderBy(record => record.Key, DataKeyComparer.Instance))
        {
            var powersetKey = OwningPowerset(record);
            var family = string.IsNullOrWhiteSpace(powersetKey) ? null : catalog.FindFamily(powersetKey);
            var hasEntry = catalog.TryGetEntry(record.Key, out var entry);
            if (hasEntry && !string.IsNullOrWhiteSpace(entry.ExpectedSourceHash) &&
                !entry.ExpectedSourceHash.Equals(record.SourceHash, StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Warning,
                    Code = "MRBCATALOG004",
                    Title = "Catalog source hash changed",
                    Provider = provider,
                    RecordKey = record.Key,
                    SourcePath = record.SourcePath,
                    GroupKey = "catalog:stale-source",
                    Message = $"Reviewed catalog decision '{entry.Id}' expected source hash '{entry.ExpectedSourceHash}' but current Omni source has '{record.SourceHash}'.",
                    SuggestedResolution = "Update the catalog decision and expected_source_hash if this change affects planner content."
                });
            }
            var automaticInherentRequiresReview = scope.CatalogReviewCandidates.Contains(record.Key);
            // Legacy compatibility is appended after playable scope selection.
            // A record retained only so an old build can resolve must not become
            // "accounted for" current player content merely because it is now in
            // the package. Catalog coverage deliberately evaluates playable and
            // catalog scope, excluding the compatibility-only closure.
            var retainedForCurrentPlanner = scope.Retained.Contains(record.Key) &&
                                            !scope.CompatibilityOnly.Contains(record.Key);
            var automaticallyPlayable = graph.Projections.Any(projection =>
                projection.Selectable && DataKeyComparer.Instance.Equals(projection.PowerKey, record.Key));
            var incarnateDisposition = PowerContentClassifier.IncarnateDisposition(record, catalog);
            var mechanicallyReferenced = mechanicallyReferencedPowers.Contains(record.Key);
            var hardExcluded = PowerContentClassifier.TryClassifyHardExcluded(
                record, catalog, out var hardExclusionReason, out var hardExclusionExplanation);
            var reviewedCandidateFamily = ReviewedAutomaticCandidatePowersets.Contains(powersetKey);
            var temporaryNamespace = IsTemporaryNamespace(record, powersetKey);
            var compatibilityOnly = scope.CompatibilityOnly.Contains(record.Key);
            var baselineAccounted = catalog.CoverageBaseline.Contains(record.Key);
            var discoveredProviderCandidate = temporaryNamespace && !baselineAccounted &&
                                              !hasEntry && family is null && !hardExcluded &&
                                              !mechanicallyReferenced && !retainedForCurrentPlanner && !compatibilityOnly;
            var retainedHidden = retainedForCurrentPlanner && record.Visibility == RecordVisibility.HiddenDependency;
            // Coverage is evidence-based. It includes exact catalog decisions,
            // provider roots, retained dependencies, typed Incarnate policy, and
            // exact reviewed candidate families. Namespace text alone never adds
            // a row or creates a release blocker.
            if (!hasEntry && family is null && !automaticInherentRequiresReview && !automaticallyPlayable &&
                !retainedHidden && !hardExcluded &&
                incarnateDisposition == IncarnateBranchDisposition.Unspecified && !reviewedCandidateFamily &&
                !temporaryNamespace && !compatibilityOnly) continue;
            var discoverySignals = DiscoverSignals(record, retainedForCurrentPlanner, automaticInherentRequiresReview)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            IReadOnlyList<CatalogEvidence> effectiveEvidence = entry is not null
                ? entry.Evidence
                : family is not null
                    ? family.Evidence
                    : [];

            var (state, classificationReason) = DetermineState(
                entry,
                family,
                automaticallyPlayable,
                retainedForCurrentPlanner,
                record.Visibility,
                IsPlausibleTopLevel(record),
                mechanicallyReferenced,
                automaticInherentRequiresReview,
                reviewedCandidateFamily,
                baselineAccounted,
                temporaryNamespace,
                discoveredProviderCandidate,
                compatibilityOnly,
                incarnateDisposition,
                hardExcluded,
                hardExclusionReason);
            var groupKey = !string.IsNullOrWhiteSpace(powersetKey)
                ? new DataKey("catalog-group", DataKey.Parse(powersetKey).Identity).Value
                : new DataKey("catalog-group", DataKey.Parse(record.Key).Identity).Value;
            rows.Add(new CatalogCoverageRow
            {
                Provider = provider,
                Key = record.Key,
                RecordKind = record.Kind,
                Category = Category(record, entry?.Surface ?? PlannerSurface.Unspecified),
                DisplayName = record.DisplayName,
                Description = Description(record),
                ShortHelp = ReadText(record, "display_short_help"),
                MechanicsSummary = MechanicsSummary(record),
                State = state,
                ClassificationReason = classificationReason,
                Disposition = entry?.Disposition ?? family?.Disposition ?? CatalogDisposition.None,
                Surface = entry?.Surface ?? PlannerSurface.Unspecified,
                Audience = entry?.Audience ?? CatalogAudience.All,
                DisplayGroup = entry?.DisplayGroup ?? string.Empty,
                Order = entry?.Order ?? 0,
                CatalogEntryId = entry?.Id ?? string.Empty,
                CatalogFamilyId = family?.Id ?? string.Empty,
                Reason = entry?.Reason ?? family?.Reason ??
                         (hardExcluded ? hardExclusionExplanation : string.Empty),
                Evidence = effectiveEvidence,
                HeuristicSignals = discoverySignals,
                Contradictions = FindContradictions(record, state),
                DependencyPath = scope.RetentionReasons.GetValueOrDefault(record.Key, string.Empty),
                PlannerCapability = PlannerCapability(record),
                DependencyCount = record.References.Count,
                ProjectionCount = graph.Projections.Count(projection => DataKeyComparer.Instance.Equals(projection.PowerKey, record.Key)),
                Retained = retainedForCurrentPlanner,
                Visibility = record.Visibility,
                SourcePath = record.SourcePath,
                SourceHash = record.SourceHash,
                GroupKey = groupKey,
                ReleaseBlocking = state is CatalogCoverageState.CatalogOrphan or CatalogCoverageState.UnresolvedCandidate,
                ReleaseBlockingReason = state == CatalogCoverageState.UnresolvedCandidate
                    ? "This plausible player-facing record has no reviewed provider catalog decision."
                    : state == CatalogCoverageState.CatalogOrphan
                        ? "The exact catalog target is absent from the current Omni export."
                        : string.Empty
            });
        }

        if (sourceIndex is not null)
            AddIndexedCoverageRows(rows, graph, catalog, provider, sourceIndex);

        foreach (var entry in catalog.Entries.Where(entry => !graph.Contains(entry.TargetKey)))
        {
            if (!string.IsNullOrWhiteSpace(entry.HistoricalTargetKey) &&
                entry.Disposition is CatalogDisposition.IntentionallyExcluded or CatalogDisposition.Unsupported)
                rows.Add(CreateLegacyResolutionRow(provider, catalog, entry));
            else
                rows.Add(CreateOrphanRow(provider, catalog, entry));
        }
        foreach (var family in catalog.Families.Where(family => !graph.Contains(family.PowersetKey)))
        {
            rows.Add(CreateOrphanRow(provider, catalog, family));
        }
        foreach (var branch in catalog.IncarnateBranches.All.Where(branch => !graph.Contains(branch.PowersetKey)))
        {
            rows.Add(CreateOrphanRow(provider, catalog, branch));
        }
        rows = rows.OrderBy(row => row.GroupKey, DataKeyComparer.Instance).ThenBy(row => row.Key, DataKeyComparer.Instance).ToList();
        var groups = rows.GroupBy(row => row.GroupKey, DataKeyComparer.Instance)
            .Select(group => CreateGroup(provider, group))
            .OrderBy(group => group.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.GroupKey, DataKeyComparer.Instance)
            .ToArray();
        var summary = CreateSummary(catalog, rows);
        var audits = CreateAudits(provider, catalog, graph);
        AddDiagnostics(catalog, provider, summary, rows, diagnostics);
        return new CatalogCoverageAnalysis(summary, rows, groups, audits);
    }

    private static void AddIndexedCoverageRows(
        ICollection<CatalogCoverageRow> rows,
        StagedProviderGraph graph,
        ProviderCatalog catalog,
        ProviderId provider,
        OmniSourceIndex sourceIndex)
    {
        foreach (var location in sourceIndex.Locations
                     .Where(location => location.Kind == RecordKind.Power &&
                                        location.Key.StartsWith("power:Temporary_Powers.", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(location => location.Key, DataKeyComparer.Instance))
        {
            if (graph.Contains(location.Key) || rows.Any(row => DataKeyComparer.Instance.Equals(row.Key, location.Key)) ||
                catalog.CoverageBaseline.Contains(location.Key) ||
                catalog.TryGetEntry(location.Key, out _)) continue;
            var powersetKey = string.IsNullOrWhiteSpace(location.PowersetIdentity)
                ? string.Empty
                : new DataKey("powerset", location.PowersetIdentity).Value;
            if (!string.IsNullOrWhiteSpace(powersetKey) && catalog.FindFamily(powersetKey) is not null) continue;
            if (!IsPlausibleIndexedPower(location)) continue;

            rows.Add(new CatalogCoverageRow
            {
                Provider = provider,
                Key = location.Key,
                RecordKind = RecordKind.Power,
                Category = "Provider discovery",
                DisplayName = location.DisplayName,
                State = CatalogCoverageState.DiscoveredProviderCandidate,
                ClassificationReason = CatalogClassificationReason.NewSinceCoverageBaseline,
                Reason = "This player-looking Temporary power is new since the reviewed coverage baseline and is not historically surfaced.",
                HeuristicSignals = IndexedSignals(location),
                SourcePath = location.RelativePath,
                SourceHash = location.SourceHash,
                GroupKey = string.IsNullOrWhiteSpace(powersetKey)
                    ? new DataKey("catalog-group", DataKey.Parse(location.Key).Identity).Value
                    : new DataKey("catalog-group", DataKey.Parse(powersetKey).Identity).Value,
                ReleaseBlocking = false,
                ReleaseBlockingReason = string.Empty
            });
        }
    }

    private static bool IsPlausibleIndexedPower(OmniSourceLocation location) =>
        location.ShowInInventory.Equals("Show", StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(location.Icon) &&
        (location.ShowInInfo || location.ShowInManage);

    private static IReadOnlyList<string> IndexedSignals(OmniSourceLocation location)
    {
        var signals = new List<string>();
        if (!string.IsNullOrWhiteSpace(location.Icon)) signals.Add("has-icon");
        if (!string.IsNullOrWhiteSpace(location.ShowInInventory)) signals.Add($"inventory:{location.ShowInInventory}");
        if (location.ShowInInfo) signals.Add("shown-in-info");
        if (location.ShowInManage) signals.Add("shown-in-manage");
        signals.Add("new-since-coverage-baseline");
        return signals;
    }

    private static (CatalogCoverageState State, CatalogClassificationReason Reason) DetermineState(
        ProviderCatalogEntry? entry,
        ProviderCatalogFamily? family,
        bool automaticallyPlayable,
        bool retained,
        RecordVisibility visibility,
        bool plausibleTopLevel,
        bool mechanicallyReferenced,
        bool automaticInherentRequiresReview,
        bool reviewedCandidateFamily,
        bool baselineAccounted,
        bool temporaryNamespace,
        bool discoveredProviderCandidate,
        bool compatibilityOnly,
        IncarnateBranchDisposition incarnateDisposition,
        bool hardExcluded,
        CatalogClassificationReason hardExclusionReason)
    {
        // A catalog decision cannot turn reward bookkeeping, placeholders, or reviewed
        // development fixtures back into package data. Keep those records visible in the
        // audit as non-actionable planner exclusions even if an older draft catalog contains
        // an entry for them.
        if (hardExcluded) return (CatalogCoverageState.PlannerIrrelevant, hardExclusionReason);
        if (entry is not null)
        {
            return (entry.Disposition switch
            {
                CatalogDisposition.Selectable => CatalogCoverageState.CatalogedSelectable,
                CatalogDisposition.DisplayOnly => CatalogCoverageState.CatalogedDisplayOnly,
                CatalogDisposition.Unsupported => CatalogCoverageState.CatalogedUnsupported,
                CatalogDisposition.IntentionallyExcluded => CatalogCoverageState.ReviewedExcluded,
                CatalogDisposition.DependencyOnly => CatalogCoverageState.HiddenDependency,
                _ => CatalogCoverageState.UnresolvedCandidate
            }, CatalogClassificationReason.CatalogSelection);
        }
        if (family is not null)
        {
            if (retained && visibility == RecordVisibility.HiddenDependency)
                return (CatalogCoverageState.HiddenDependency, CatalogClassificationReason.MechanicalDependency);
            return (family.Disposition == CatalogDisposition.IntentionallyExcluded
                ? CatalogCoverageState.ReviewedExcluded
                : CatalogCoverageState.ClassifiedInternal, CatalogClassificationReason.CatalogFamilyPolicy);
        }
        if (incarnateDisposition == IncarnateBranchDisposition.Disabled)
            return (CatalogCoverageState.DisabledProviderContent, CatalogClassificationReason.DisabledIncarnateBranch);
        if (incarnateDisposition == IncarnateBranchDisposition.Structural)
            return (CatalogCoverageState.ClassifiedInternal, CatalogClassificationReason.IncarnateStructural);
        if (automaticallyPlayable)
            return (CatalogCoverageState.AutomaticallyPlayable, CatalogClassificationReason.PlayablePlacement);
        if (automaticInherentRequiresReview)
            return (CatalogCoverageState.UnresolvedCandidate, CatalogClassificationReason.UnresolvedPlayerCandidate);
        if (compatibilityOnly)
            return (CatalogCoverageState.LegacyCompatibilityOnly, CatalogClassificationReason.LegacyCompatibility);
        if (retained && visibility == RecordVisibility.HiddenDependency)
            return (CatalogCoverageState.HiddenDependency, CatalogClassificationReason.MechanicalDependency);
        // A mechanically referenced leaf is a payload/helper candidate, not a new
        // top-level picker choice. If its parent is later cataloged the ordinary
        // dependency walk will retain it hidden.
        if (mechanicallyReferenced)
            return (CatalogCoverageState.ClassifiedInternal, CatalogClassificationReason.MechanicalDependency);
        // Retention alone is not acquisition evidence, but it fully accounts for
        // records already reached by playable placement or mechanical closure.
        if (retained)
            return (CatalogCoverageState.OutsidePlayerScope, CatalogClassificationReason.OutsidePlayerScope);
        if (discoveredProviderCandidate)
            return (CatalogCoverageState.DiscoveredProviderCandidate, CatalogClassificationReason.NewSinceCoverageBaseline);
        if (reviewedCandidateFamily && plausibleTopLevel && !baselineAccounted)
            return (CatalogCoverageState.UnresolvedCandidate, CatalogClassificationReason.UnresolvedPlayerCandidate);
        if (temporaryNamespace)
            return (CatalogCoverageState.OutsidePlayerScope, CatalogClassificationReason.NotHistoricallySurfaced);
        return (CatalogCoverageState.OutsidePlayerScope, CatalogClassificationReason.OutsidePlayerScope);
    }

    private static IReadOnlySet<string> FindMechanicallyReferencedPowers(StagedProviderGraph graph)
    {
        var result = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var source in graph.Records)
        {
            foreach (var reference in source.References)
            {
                if (!RelationPolicyRegistry.TryGet(reference.Relation, source.Kind, out var policy) ||
                    policy.TargetKind != RecordKind.Power ||
                    policy.Role != RelationRole.Mechanical) continue;
                result.Add(reference.TargetKey);
            }
        }
        return result;
    }

    private static CatalogCoverageRow CreateOrphanRow(ProviderId provider, ProviderCatalog catalog, ProviderCatalogEntry entry) => new()
    {
        Provider = provider,
        Key = entry.TargetKey,
        RecordKind = RecordKind.Power,
        DisplayName = entry.TargetKey,
        Category = "Catalog orphan",
        State = CatalogCoverageState.CatalogOrphan,
        ClassificationReason = CatalogClassificationReason.CatalogOrphan,
        Disposition = entry.Disposition,
        Surface = entry.Surface,
        Audience = entry.Audience,
        DisplayGroup = entry.DisplayGroup,
        Order = entry.Order,
        CatalogEntryId = entry.Id,
        Reason = entry.Reason,
        Evidence = entry.Evidence,
        SourcePath = catalog.SourcePath,
        GroupKey = new DataKey("catalog-group", DataKey.Parse(entry.TargetKey).Identity).Value,
        ReleaseBlocking = true,
        ReleaseBlockingReason = "The exact catalog target is absent from the current Omni export."
    };

    private static CatalogCoverageRow CreateOrphanRow(ProviderId provider, ProviderCatalog catalog, ProviderCatalogFamily family) => new()
    {
        Provider = provider,
        Key = family.PowersetKey,
        RecordKind = RecordKind.Powerset,
        DisplayName = family.PowersetKey,
        Category = "Catalog orphan",
        State = CatalogCoverageState.CatalogOrphan,
        ClassificationReason = CatalogClassificationReason.CatalogOrphan,
        Disposition = family.Disposition,
        CatalogFamilyId = family.Id,
        Reason = family.Reason,
        Evidence = family.Evidence,
        SourcePath = catalog.SourcePath,
        GroupKey = new DataKey("catalog-group", DataKey.Parse(family.PowersetKey).Identity).Value,
        ReleaseBlocking = true,
        ReleaseBlockingReason = "The exact catalog family powerset is absent from the current Omni export."
    };

    private static CatalogCoverageRow CreateOrphanRow(
        ProviderId provider,
        ProviderCatalog catalog,
        ProviderIncarnateBranch branch) => new()
    {
        Provider = provider,
        Key = branch.PowersetKey,
        RecordKind = RecordKind.Powerset,
        DisplayName = branch.PowersetKey,
        Category = "Incarnate policy orphan",
        State = CatalogCoverageState.CatalogOrphan,
        ClassificationReason = CatalogClassificationReason.CatalogOrphan,
        Reason = branch.Reason,
        Evidence = branch.Evidence,
        SourcePath = catalog.SourcePath,
        GroupKey = new DataKey("catalog-group", DataKey.Parse(branch.PowersetKey).Identity).Value,
        ReleaseBlocking = true,
        ReleaseBlockingReason = "The exact Incarnate branch declared by the provider policy is absent from the current Omni export."
    };

    private static CatalogCoverageRow CreateLegacyResolutionRow(
        ProviderId provider,
        ProviderCatalog catalog,
        ProviderCatalogEntry entry) => new()
    {
        Provider = provider,
        Key = entry.HistoricalTargetKey,
        RecordKind = RecordKind.Power,
        DisplayName = entry.HistoricalTargetKey,
        Category = "Legacy compatibility decision",
        State = CatalogCoverageState.ReviewedExcluded,
        ClassificationReason = CatalogClassificationReason.LegacyCompatibility,
        Disposition = entry.Disposition,
        CatalogEntryId = entry.Id,
        Reason = entry.Reason,
        Evidence = entry.Evidence,
        SourcePath = catalog.SourcePath,
        GroupKey = new DataKey("catalog-group", "legacy-compatibility").Value,
        ReleaseBlocking = false,
        ReleaseBlockingReason = string.Empty
    };

    private static CatalogCoverageGroup CreateGroup(ProviderId provider, IGrouping<string, CatalogCoverageRow> group)
    {
        var rows = group.ToArray();
        return new CatalogCoverageGroup
        {
            Provider = provider,
            GroupKey = group.Key,
            Category = rows.GroupBy(row => row.Category).OrderByDescending(values => values.Count()).First().Key,
            DisplayName = rows.Length == 1 ? rows[0].DisplayName : DataKey.Parse(group.Key).Identity,
            ItemKeys = rows.Select(row => row.Key).Order(DataKeyComparer.Instance).ToArray(),
            CatalogedCount = rows.Count(row => row.State is CatalogCoverageState.CatalogedSelectable or
                CatalogCoverageState.CatalogedDisplayOnly or CatalogCoverageState.CatalogedUnsupported or CatalogCoverageState.ReviewedExcluded),
            HistoricalSelectableCount = rows.Count(row => row.State == CatalogCoverageState.HistoricalSelectable),
            AutomaticallyPlayableCount = rows.Count(row => row.State == CatalogCoverageState.AutomaticallyPlayable),
            HiddenDependencyCount = rows.Count(row => row.State == CatalogCoverageState.HiddenDependency),
            LegacyCompatibilityOnlyCount = rows.Count(row => row.State == CatalogCoverageState.LegacyCompatibilityOnly),
            DiscoveredProviderCandidateCount = rows.Count(row => row.State == CatalogCoverageState.DiscoveredProviderCandidate),
            DisabledProviderContentCount = rows.Count(row => row.State == CatalogCoverageState.DisabledProviderContent),
            InternalCount = rows.Count(row => row.State == CatalogCoverageState.ClassifiedInternal),
            PlannerIrrelevantCount = rows.Count(row => row.State == CatalogCoverageState.PlannerIrrelevant),
            OutsideScopeCount = rows.Count(row => row.State == CatalogCoverageState.OutsidePlayerScope),
            OrphanCount = rows.Count(row => row.State == CatalogCoverageState.CatalogOrphan),
            UnresolvedCount = rows.Count(row => row.State == CatalogCoverageState.UnresolvedCandidate),
            ReleaseBlocking = rows.Any(row => row.ReleaseBlocking)
        };
    }

    private static CatalogCoverageSummary CreateSummary(ProviderCatalog catalog, IReadOnlyCollection<CatalogCoverageRow> rows) => new()
    {
        ReviewStatus = catalog.Review.Status,
        Total = rows.Count,
        CatalogedSelectable = rows.Count(row => row.State == CatalogCoverageState.CatalogedSelectable),
        CatalogedDisplayOnly = rows.Count(row => row.State == CatalogCoverageState.CatalogedDisplayOnly),
        CatalogedUnsupported = rows.Count(row => row.State == CatalogCoverageState.CatalogedUnsupported),
        ReviewedExcluded = rows.Count(row => row.State == CatalogCoverageState.ReviewedExcluded),
        HistoricalSelectable = rows.Count(row => row.State == CatalogCoverageState.HistoricalSelectable),
        AutomaticallyPlayable = rows.Count(row => row.State == CatalogCoverageState.AutomaticallyPlayable),
        HiddenDependencies = rows.Count(row => row.State == CatalogCoverageState.HiddenDependency),
        LegacyCompatibilityOnly = rows.Count(row => row.State == CatalogCoverageState.LegacyCompatibilityOnly),
        DiscoveredProviderCandidates = rows.Count(row => row.State == CatalogCoverageState.DiscoveredProviderCandidate),
        DisabledProviderContent = rows.Count(row => row.State == CatalogCoverageState.DisabledProviderContent),
        ClassifiedInternal = rows.Count(row => row.State == CatalogCoverageState.ClassifiedInternal),
        PlannerIrrelevant = rows.Count(row => row.State == CatalogCoverageState.PlannerIrrelevant),
        OutsidePlayerScope = rows.Count(row => row.State == CatalogCoverageState.OutsidePlayerScope),
        CatalogOrphans = rows.Count(row => row.State == CatalogCoverageState.CatalogOrphan),
        UnresolvedCandidates = rows.Count(row => row.State == CatalogCoverageState.UnresolvedCandidate)
    };

    private static IReadOnlyList<CatalogAuditEntry> CreateAudits(ProviderId provider, ProviderCatalog catalog, StagedProviderGraph graph)
    {
        var entries = catalog.Entries.Select(entry => new CatalogAuditEntry
        {
            Provider = provider,
            CatalogId = entry.Id,
            TargetKey = entry.TargetKey,
            Disposition = entry.Disposition,
            Status = !graph.Contains(entry.TargetKey) &&
                     !(entry.Disposition is CatalogDisposition.IntentionallyExcluded or CatalogDisposition.Unsupported &&
                       !string.IsNullOrWhiteSpace(entry.HistoricalTargetKey)) ? CatalogAuditStatus.Orphan :
                entry.Evidence.Any(evidence => evidence.IsAcquisitionAuthoritative)
                    ? CatalogAuditStatus.Applied
                    : CatalogAuditStatus.IncompleteEvidence,
            Reason = entry.Reason,
            Evidence = entry.Evidence,
            CatalogPath = catalog.SourcePath
        });
        var families = catalog.Families.Select(family => new CatalogAuditEntry
        {
            Provider = provider,
            CatalogId = family.Id,
            TargetKey = family.PowersetKey,
            FamilyPolicy = true,
            Disposition = family.Disposition,
            Status = graph.Contains(family.PowersetKey) ? CatalogAuditStatus.Applied : CatalogAuditStatus.Orphan,
            Reason = family.Reason,
            Evidence = family.Evidence,
            CatalogPath = catalog.SourcePath
        });
        var incarnateBranches = catalog.IncarnateBranches.All.Select(branch => new CatalogAuditEntry
        {
            Provider = provider,
            CatalogId = $"incarnate-policy:{provider.ToString().ToLowerInvariant()}:{DataKey.Parse(branch.PowersetKey).Identity}",
            TargetKey = branch.PowersetKey,
            FamilyPolicy = true,
            Disposition = branch.Disposition == IncarnateBranchDisposition.Enabled
                ? CatalogDisposition.Selectable
                : CatalogDisposition.DependencyOnly,
            Status = graph.Contains(branch.PowersetKey) ? CatalogAuditStatus.Applied : CatalogAuditStatus.Orphan,
            Reason = branch.Reason,
            Evidence = branch.Evidence,
            CatalogPath = catalog.SourcePath
        });
        return entries.Concat(families).Concat(incarnateBranches)
            .OrderBy(entry => entry.CatalogId, DataKeyComparer.Instance).ToArray();
    }

    private static void AddDiagnostics(
        ProviderCatalog catalog,
        ProviderId provider,
        CatalogCoverageSummary summary,
        IReadOnlyCollection<CatalogCoverageRow> rows,
        ICollection<BuildDiagnostic> diagnostics)
    {
        const DiagnosticSeverity severity = DiagnosticSeverity.Warning;
        if (summary.CatalogOrphans > 0)
        {
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = severity,
                Code = "MRBCATALOG002",
                Title = "Provider catalog contains missing targets",
                GroupKey = "catalog:orphan",
                Message = $"{summary.CatalogOrphans:N0} exact catalog target(s) are absent from the current provider export: {string.Join(", ", rows.Where(row => row.State == CatalogCoverageState.CatalogOrphan).Take(5).Select(row => row.Key))}.",
                Provider = provider,
                SourcePath = catalog.SourcePath,
                SuggestedResolution = "Verify whether each target was renamed or removed; catalog targets are never matched fuzzily."
            });
        }
        if (summary.UnresolvedCandidates > 0)
        {
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = severity,
                Code = "MRBCATALOG003",
                Title = "Plausible player-facing powers are not cataloged",
                GroupKey = "catalog:unresolved-candidate",
                Message = $"{summary.UnresolvedCandidates:N0} candidate power(s) have no reviewed catalog entry or family policy.",
                Provider = provider,
                SourcePath = catalog.SourcePath,
                SuggestedResolution = "Update the catalog if these powers should appear in the planner."
            });
        }
    }

    private static List<string> DiscoverSignals(PackageRecord record, bool retained, bool automaticInherentRequiresReview)
    {
        var value = $"{record.Key} {record.SourcePath}";
        var signals = new List<string>();
        foreach (var marker in InternalSignals.Where(marker => value.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            signals.Add($"internal-marker:{marker}");
        if (record.TryGetProperty("access_level", out var access)) signals.Add($"access-level:{FormatValue(access)}");
        if (record.TryGetProperty("icon", out var icon) && !string.IsNullOrWhiteSpace(icon.StringOrEmpty())) signals.Add("has-icon");
        if (record.TryGetProperty("show_in_inventory", out var inventory)) signals.Add($"inventory:{inventory.StringOrEmpty()}");
        if (record.TryGetProperty("show_in_info", out var info) && info.BooleanValue) signals.Add("shown-in-info");
        if (record.TryGetProperty("auto_issue", out var autoIssue) && autoIssue.BooleanValue) signals.Add("auto-issued");
        if (retained) signals.Add("mechanically-retained");
        if (automaticInherentRequiresReview) signals.Add("automatic-inherent-requires-acquisition-review");
        return signals.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsPlausibleTopLevel(PackageRecord record)
    {
        var inventory = record.TryGetProperty("show_in_inventory", out var inventoryValue)
            ? inventoryValue.StringOrEmpty()
            : string.Empty;
        var icon = record.TryGetProperty("icon", out var iconValue) ? iconValue.StringOrEmpty() : string.Empty;
        var showInInfo = record.TryGetProperty("show_in_info", out var info) && info.Kind == DataValueKind.Boolean && info.BooleanValue;
        var showInManage = record.TryGetProperty("show_in_manage", out var manage) && manage.Kind == DataValueKind.Boolean && manage.BooleanValue;
        return inventory.Equals("Show", StringComparison.OrdinalIgnoreCase) &&
               !string.IsNullOrWhiteSpace(icon) &&
               (showInInfo || showInManage);
    }

    private static bool IsTemporaryNamespace(PackageRecord record, string powersetKey)
    {
        var identity = string.IsNullOrWhiteSpace(powersetKey)
            ? DataKey.Parse(record.Key).Identity
            : DataKey.Parse(powersetKey).Identity;
        return identity.StartsWith("Temporary_Powers.", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatValue(DataValue value) => value.Kind switch
    {
        DataValueKind.Integer => value.IntegerValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
        DataValueKind.Number => value.NumberValue.ToString("G", System.Globalization.CultureInfo.InvariantCulture),
        DataValueKind.Boolean => value.BooleanValue ? "true" : "false",
        _ => value.StringOrEmpty()
    };

    private static IReadOnlyList<string> FindContradictions(PackageRecord record, CatalogCoverageState state)
    {
        var contradictions = new List<string>();
        if (state == CatalogCoverageState.CatalogedSelectable && record.Visibility == RecordVisibility.HiddenDependency)
            contradictions.Add("Catalog says selectable but scope retained the source record as hidden.");
        if (state == CatalogCoverageState.ReviewedExcluded && record.Visibility == RecordVisibility.Selectable)
            contradictions.Add("Catalog says excluded but the source record remained selectable.");
        return contradictions;
    }

    private static string PlannerCapability(PackageRecord record)
    {
        var effectCount = record.TryGetProperty("effects", out var effects) && effects.Kind == DataValueKind.List ? effects.Items.Count : 0;
        if (record.Requirements.Concat(record.Conditions).Any(condition => condition.EvaluationMode == EvaluationMode.Unsupported))
            return "Contains unsupported advanced expressions.";
        return effectCount > 0 ? $"{effectCount:N0} effect group(s) available for static calculation." : "No calculable effect groups were exported.";
    }

    private static string Description(PackageRecord record)
    {
        var description = ReadText(record, "display_help");
        if (string.IsNullOrWhiteSpace(description))
            return "No plain-language description was exported for this power.";

        var trimmed = description.Trim();
        return System.Text.RegularExpressions.Regex.IsMatch(trimmed, "^P[0-9]{5,}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            ? "The client export contains only an unresolved message key for this description."
            : trimmed;
    }

    private static string MechanicsSummary(PackageRecord record)
    {
        var parts = new List<string>();
        var powerType = ReadText(record, "type");
        var targetType = ReadText(record, "target_type");
        var shortHelp = ReadText(record, "display_short_help");
        if (!string.IsNullOrWhiteSpace(shortHelp)) parts.Add(shortHelp.Trim());
        if (!string.IsNullOrWhiteSpace(powerType)) parts.Add($"{Humanize(powerType)} power");
        if (!string.IsNullOrWhiteSpace(targetType)) parts.Add($"targets {Humanize(targetType).ToLowerInvariant()}");

        var attributes = ReadStrings(record, "attrib_cache")
            .Where(attribute => !attribute.StartsWith("Reward_Source", StringComparison.OrdinalIgnoreCase))
            .Select(Humanize)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToArray();
        if (attributes.Length > 0) parts.Add($"effects: {string.Join(", ", attributes)}");

        return parts.Count > 0
            ? string.Join("; ", parts) + "."
            : "No concise mechanics summary could be derived from the exported power record.";
    }

    private static string ReadText(PackageRecord record, string propertyName) =>
        record.TryGetProperty(propertyName, out var value) && value.Kind == DataValueKind.String
            ? value.StringOrEmpty()
            : string.Empty;

    private static IEnumerable<string> ReadStrings(PackageRecord record, string propertyName)
    {
        if (!record.TryGetProperty(propertyName, out var value)) yield break;
        if (value.Kind == DataValueKind.String)
        {
            if (!string.IsNullOrWhiteSpace(value.StringValue)) yield return value.StringValue;
            yield break;
        }
        if (value.Kind != DataValueKind.List) yield break;
        foreach (var item in value.Items)
            if (item.Kind == DataValueKind.String && !string.IsNullOrWhiteSpace(item.StringValue))
                yield return item.StringValue;
    }

    private static string Humanize(string value)
    {
        var spaced = value.Replace('_', ' ');
        return System.Text.RegularExpressions.Regex.Replace(spaced, "(?<=[a-z0-9])(?=[A-Z])", " ").Trim();
    }

    private static string OwningPowerset(PackageRecord power) => PowerContentClassifier.OwningPowerset(power);

    private static string Category(PackageRecord record, PlannerSurface surface)
    {
        if (surface != PlannerSurface.Unspecified) return surface.ToString();
        var value = $"{record.Key} {record.SourcePath}";
        var identity = DataKey.Parse(record.Key).Identity;
        if (identity.StartsWith("Incarnate.", StringComparison.OrdinalIgnoreCase))
        {
            if (identity.StartsWith("Incarnate.Data.", StringComparison.OrdinalIgnoreCase)) return "Incarnate structural data";
            if (identity.StartsWith("Incarnate.Socket.", StringComparison.OrdinalIgnoreCase)) return "Incarnate socket payload";
            if (identity.Contains("_Silent.", StringComparison.OrdinalIgnoreCase)) return "Incarnate hidden payload";
            if (identity.Contains("Lore_Pet", StringComparison.OrdinalIgnoreCase)) return "Incarnate pet dependency";
            return "Incarnate";
        }
        if (identity.StartsWith("Incarnate_", StringComparison.OrdinalIgnoreCase)) return "Incarnate implementation data";
        if (value.Contains("Accolade", StringComparison.OrdinalIgnoreCase)) return "Accolade";
        if (value.Contains("Day_Job", StringComparison.OrdinalIgnoreCase) || value.Contains("DayJob", StringComparison.OrdinalIgnoreCase)) return "Day Job";
        if (value.Contains("Prestige", StringComparison.OrdinalIgnoreCase)) return "Prestige";
        if (value.Contains("Vanity", StringComparison.OrdinalIgnoreCase)) return "Vanity";
        if (value.Contains("Veteran", StringComparison.OrdinalIgnoreCase)) return "Veteran";
        if (value.Contains("Temporary", StringComparison.OrdinalIgnoreCase)) return "Temporary";
        if (value.Contains("Inherent", StringComparison.OrdinalIgnoreCase)) return "Inherent acquisition";
        return "Outside catalog scope";
    }
}

internal sealed record CatalogCoverageAnalysis(
    CatalogCoverageSummary Summary,
    IReadOnlyList<CatalogCoverageRow> Rows,
    IReadOnlyList<CatalogCoverageGroup> Groups,
    IReadOnlyList<CatalogAuditEntry> Audits);
