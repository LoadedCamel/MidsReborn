using MidsReborn.Data;
using System.Text.Json;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Materializes only exact provider roots and the typed dependency closure they
/// reach. The source index may know about every power/entity without placing all
/// of those records in the staged graph or maintainer review universe.
/// </summary>
internal sealed class ProviderGraphMaterializer
{
    private readonly StagedProviderGraph _graph;
    private readonly OmniSourceIndex _index;
    private readonly ProviderCatalog _catalog;
    private readonly PlannerRuleSet _rules;
    private readonly ProviderId _provider;
    private readonly List<BuildDiagnostic> _diagnostics;
    private readonly Queue<WorkItem> _queue = new();
    private readonly Dictionary<string, MaterializationIntent> _processed = new(DataKeyComparer.Instance);

    public ProviderGraphMaterializer(
        StagedProviderGraph graph,
        OmniSourceIndex index,
        ProviderCatalog catalog,
        PlannerRuleSet rules,
        ProviderId provider,
        List<BuildDiagnostic> diagnostics)
    {
        _graph = graph;
        _index = index;
        _catalog = catalog;
        _rules = rules;
        _provider = provider;
        _diagnostics = diagnostics;
    }

    public async Task<MaterializationResult> MaterializeAsync(CancellationToken cancellationToken)
    {
        var loaded = 0;
        var rootKeys = new HashSet<string>(DataKeyComparer.Instance);

        // Playable archetypes are already eagerly loaded. Their exact typed
        // powerset/category references become the primary roots.
        var dependencyOnlyPowersets = _catalog.Families
            .Where(family => family.Disposition == CatalogDisposition.DependencyOnly)
            .Select(family => family.PowersetKey)
            .ToHashSet(DataKeyComparer.Instance);
        var resolver = new OmniReferenceResolver(
            _graph,
            _provider,
            _diagnostics,
            _index,
            dependencyOnlyPowersets);
        resolver.ResolveAll();
        foreach (var archetype in _graph.Records
                     .Where(record => record.Kind == RecordKind.Archetype && record.Playable)
                     .OrderBy(record => record.Key, DataKeyComparer.Instance))
        {
            Enqueue(archetype.Key, MaterializationReason.PlayableRoot, MaterializationIntent.SelectablePlacement);
            rootKeys.Add(archetype.Key);
        }

        foreach (var key in _catalog.AutomaticRoots.PoolPowersets
                     .Concat(_catalog.AutomaticRoots.InherentPowers)
                     .OrderBy(key => key, DataKeyComparer.Instance))
        {
            Enqueue(key, MaterializationReason.ProviderSystemRoot, MaterializationIntent.SelectablePlacement);
            rootKeys.Add(key);
        }

        // Redirects.* is a hidden server-mechanics namespace, not a picker
        // namespace. Import its complete inventory so state helpers and exact
        // effect targets (including records not reachable through a source
        // redirect[] array) are available to the runtime compiler.
        foreach (var location in _index.Locations
                     .Where(location => PowerContentClassifier.IsRedirectInfrastructure(location.Kind, location.Key))
                     .OrderBy(location => location.Key, DataKeyComparer.Instance))
            Enqueue(location.Key, MaterializationReason.RedirectInfrastructure, MaterializationIntent.HiddenMechanical);

        // Exact hidden catalog roots precede the broad auto-issued candidate
        // scan so the loaded record keeps its reviewed retention reason.
        foreach (var entry in _catalog.Entries
                     .Where(entry => entry.Disposition == CatalogDisposition.DependencyOnly)
                     .OrderBy(entry => entry.TargetKey, DataKeyComparer.Instance))
        {
            Enqueue(entry.TargetKey, MaterializationReason.ReviewedHiddenPower, MaterializationIntent.HiddenMechanical);
            rootKeys.Add(entry.TargetKey);
        }

        // Auto-issued Inherents are provider mechanics, not a directory-wide
        // presentation rule. Materialize only records carrying the exact Omni
        // auto_issue flag; scope evaluation below then checks their class/power
        // requirements against the playable provider archetypes.
        foreach (var location in _index.Locations
                     .Where(location => location.Kind == RecordKind.Power && location.AutoIssue)
                     .Where(location => DataKey.Parse(location.Key).Identity.StartsWith("Inherent.", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(location => location.Key, DataKeyComparer.Instance))
            Enqueue(location.Key, MaterializationReason.AutomaticInherentCandidate, MaterializationIntent.HiddenMechanical);

        foreach (var branch in _catalog.IncarnateBranches.Enabled.OrderBy(item => item.PowersetKey, DataKeyComparer.Instance))
        {
            Enqueue(branch.PowersetKey, MaterializationReason.ProviderSystemRoot, MaterializationIntent.SelectablePlacement);
            rootKeys.Add(branch.PowersetKey);
        }

        // Disabled/structural branches and reviewed family policies are loaded
        // only as auditable containers. Their placement children are never
        // traversed and they are not package roots.
        foreach (var branch in _catalog.IncarnateBranches.Disabled
                     .Concat(_catalog.IncarnateBranches.Structural)
                     .OrderBy(item => item.PowersetKey, DataKeyComparer.Instance))
            Enqueue(branch.PowersetKey, MaterializationReason.StructuralContainer, MaterializationIntent.StructuralOnly);
        foreach (var family in _catalog.Families.OrderBy(item => item.PowersetKey, DataKeyComparer.Instance))
        {
            Enqueue(
                family.PowersetKey,
                family.RetainHiddenMembers
                    ? MaterializationReason.ReviewedHiddenFamily
                    : MaterializationReason.StructuralContainer,
                family.RetainHiddenMembers
                    ? MaterializationIntent.HiddenMechanical
                    : MaterializationIntent.StructuralOnly);
        }

        foreach (var entry in _catalog.Entries
                     .Where(entry => entry.Disposition is CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly)
                     .OrderBy(entry => entry.TargetKey, DataKeyComparer.Instance))
        {
            Enqueue(entry.TargetKey, MaterializationReason.CatalogRoot, MaterializationIntent.ExactPowerRoot);
            rootKeys.Add(entry.TargetKey);
        }

        foreach (var fact in _rules.PendingFixedPowerSlotFacts.OrderBy(item => item.TargetPower, DataKeyComparer.Instance))
            Enqueue(fact.TargetPower, MaterializationReason.ProviderSystemRoot, MaterializationIntent.ExactPowerRoot);

        foreach (var operation in _rules.PlannerOverrides
                     .Where(item => !string.IsNullOrWhiteSpace(item.Key))
                     .OrderBy(item => item.Key, DataKeyComparer.Instance))
            Enqueue(operation.Key, MaterializationReason.ProviderSystemRoot, MaterializationIntent.ExactPowerRoot);

        foreach (var key in PlannerStateCompiler.RequiredOmniKeys(_rules, _index))
            Enqueue(key, MaterializationReason.PlannerStatePrerequisite, MaterializationIntent.HiddenMechanical);

        loaded += await DrainAsync(resolver, cancellationToken).ConfigureAwait(false);

        // Enhancements, sets, canonical set-bonus definitions and recipes are
        // eagerly indexed as typed inventory data, but their referenced Boosts.*
        // and Set_Bonus.* powers live in the on-demand power index. They must be
        // materialized before scope selection: the scope pass can then retain the
        // exact payloads for usable enhancements and prune payloads belonging only
        // to unusable inventory. Materializing the source record itself does not
        // make it a root or a picker entry.
        foreach (var record in _graph.Records
                     .Where(record => record.Kind is RecordKind.Enhancement or RecordKind.EnhancementSet or
                         RecordKind.SetBonus or RecordKind.Recipe)
                     .OrderBy(record => record.Key, DataKeyComparer.Instance))
            Enqueue(record.Key, MaterializationReason.MechanicalDependency, MaterializationIntent.HiddenMechanical);

        loaded += await DrainAsync(resolver, cancellationToken).ConfigureAwait(false);

        new OmniReferenceResolver(
            _graph,
            _provider,
            _diagnostics,
            _index,
            dependencyOnlyPowersets).ResolveAll();
        return new MaterializationResult(loaded, rootKeys, _processed.Keys.ToHashSet(DataKeyComparer.Instance));
    }

    private async Task<int> DrainAsync(OmniReferenceResolver resolver, CancellationToken cancellationToken)
    {
        var loaded = 0;
        while (_queue.TryDequeue(out var work))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_processed.TryGetValue(work.Key, out var previous) && previous >= work.Intent) continue;
            _processed[work.Key] = work.Intent;

            if (!_graph.TryGet(work.Key, out var source))
            {
                if (!_index.TryLocate(work.Key, out _))
                {
                    AddMissingRoot(work);
                    continue;
                }

                try
                {
                    source = await _index.LoadExactAsync(work.Key, work.Reason, cancellationToken).ConfigureAwait(false);
                    var outcome = _graph.AddRecord(source);
                    if (outcome == AddRecordOutcome.ConflictingDuplicate)
                    {
                        _diagnostics.Add(Error("MRBMAT002", "Indexed source identity conflicts with a materialized record",
                            $"Exact source record '{work.Key}' conflicts with an existing staged record.", work.Key, source.SourcePath));
                        continue;
                    }
                    if (outcome == AddRecordOutcome.Imported) loaded++;
                }
                catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException)
                {
                    _diagnostics.Add(Error("MRBMAT003", "Exact Omni source record could not be materialized",
                        $"'{work.Key}' could not be loaded for {work.Reason}: {ex.Message}", work.Key));
                    continue;
                }
            }

            resolver.Resolve(source);
            foreach (var reference in source.References
                         .OrderBy(item => item.Relation, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(item => item.TargetKey, DataKeyComparer.Instance))
            {
                if (!RelationPolicyRegistry.TryGet(reference.Relation, source.Kind, out var policy) || !policy.Traverse)
                    continue;

                var placement = policy.Role == RelationRole.Placement;
                if (placement && work.Intent is MaterializationIntent.StructuralOnly or MaterializationIntent.ExactPowerRoot)
                    continue;

                var targetIntent = reference.Relation.Equals("entity-archetype", StringComparison.OrdinalIgnoreCase)
                    ? MaterializationIntent.StructuralOnly
                    : placement && work.Intent == MaterializationIntent.SelectablePlacement
                        ? MaterializationIntent.SelectablePlacement
                        : MaterializationIntent.HiddenMechanical;
                var targetReason = placement && work.Reason == MaterializationReason.ReviewedHiddenFamily
                    ? MaterializationReason.ReviewedHiddenFamily
                    : targetIntent == MaterializationIntent.SelectablePlacement
                        ? MaterializationReason.PlayableRoot
                        : MaterializationReason.MechanicalDependency;
                Enqueue(reference.TargetKey, targetReason, targetIntent);
            }

            // A canonical power needs its exact owning powerset as a structural
            // container, but that container must never pull siblings.
            if (source.Kind == RecordKind.Power)
            {
                foreach (var container in source.References.Where(reference =>
                             reference.Relation.Equals("powerset", StringComparison.OrdinalIgnoreCase)))
                    Enqueue(container.TargetKey, MaterializationReason.StructuralContainer, MaterializationIntent.StructuralOnly);
            }
        }

        return loaded;
    }

    private void Enqueue(string key, MaterializationReason reason, MaterializationIntent intent)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        _queue.Enqueue(new WorkItem(key, reason, intent));
    }

    private void AddMissingRoot(WorkItem work)
    {
        var isRequiredRoot = work.Reason is MaterializationReason.PlayableRoot or MaterializationReason.CatalogRoot or
            MaterializationReason.ProviderSystemRoot or MaterializationReason.PlannerStatePrerequisite or
            MaterializationReason.ReviewedHiddenPower;
        if (!isRequiredRoot) return;
        _diagnostics.Add(Error("MRBMAT001", "Exact provider root is missing from Omni",
            $"'{work.Key}' is required as {work.Reason}, but the current provider source index does not contain it.", work.Key));
    }

    private BuildDiagnostic Error(string code, string title, string message, string key, string sourcePath = "") => new()
    {
        Severity = DiagnosticSeverity.Error,
        Code = code,
        Title = title,
        GroupKey = "materialization:exact-source",
        Message = message,
        Provider = _provider,
        RecordKey = key,
        SourcePath = sourcePath,
        Impact = DiagnosticImpactKind.PlayableCalculation,
        SuggestedResolution = "Verify the exact provider root or typed dependency against the current Omni export."
    };

    private readonly record struct WorkItem(string Key, MaterializationReason Reason, MaterializationIntent Intent);
}

internal enum MaterializationIntent
{
    StructuralOnly = 0,
    HiddenMechanical = 1,
    ExactPowerRoot = 2,
    SelectablePlacement = 3
}

internal sealed record MaterializationResult(
    int LoadedRecordCount,
    IReadOnlySet<string> RootKeys,
    IReadOnlySet<string> MaterializedKeys);
