using MidsReborn.Data;
using System.Text.RegularExpressions;

namespace MidsReborn.DatabaseBuilder.Core;

internal sealed class ProviderScopeSelector
{
    private readonly StagedProviderGraph _graph;
    private readonly ProviderCatalog _catalog;
    private readonly ProviderId _provider;
    private readonly List<BuildDiagnostic> _diagnostics;
    private IReadOnlySet<string> _guaranteedOwnedPowerKeys = new HashSet<string>(DataKeyComparer.Instance);

    public ProviderScopeSelector(
        StagedProviderGraph graph,
        ProviderCatalog catalog,
        ProviderId provider,
        List<BuildDiagnostic> diagnostics)
    {
        _graph = graph;
        _catalog = catalog;
        _provider = provider;
        _diagnostics = diagnostics;
    }

    public ScopeResult Select()
    {
        var retained = new HashSet<string>(DataKeyComparer.Instance);
        var selectable = new HashSet<string>(DataKeyComparer.Instance);
        var reasons = new Dictionary<string, string>(DataKeyComparer.Instance);
        var queue = new Queue<ScopeWorkItem>();
        var processedIntents = new Dictionary<string, ScopeTraversalIntent>(DataKeyComparer.Instance);
        var catalogReviewCandidates = new HashSet<string>(DataKeyComparer.Instance);
        var hardExcluded = _graph.Records
            .Where(record => PowerContentClassifier.TryClassifyHardExcluded(record, _catalog, out _, out _))
            .Select(record => record.Key)
            .ToHashSet(DataKeyComparer.Instance);
        _guaranteedOwnedPowerKeys = FindGuaranteedAutoIssuedPowers();

        foreach (var record in _graph.Records.OrderBy(record => record.Key, DataKeyComparer.Instance))
        {
            if (!ShouldSeed(record)) continue;
            var selectableRoot = !IsHiddenMechanicalRoot(record) &&
                                 (record.Kind is RecordKind.Archetype or RecordKind.Power or RecordKind.Powerset or
                                      RecordKind.Enhancement or RecordKind.EnhancementSet ||
                                  record.PlannerOnly);
            AddSeed(record, selectableRoot, retained, selectable, reasons, queue);
        }

        // A cataloged special power needs its owning container for projection, but the
        // owning powerset is not queued: doing so would make every sibling selectable.
        foreach (var entry in _catalog.Entries.Where(entry =>
                     entry.Disposition is CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly))
        {
            if (!_graph.TryGet(entry.TargetKey, out var power)) continue;
            var container = OwningPowerset(power);
            if (!string.IsNullOrWhiteSpace(container) && _graph.Contains(container) && retained.Add(container))
            {
                reasons[container] = $"Catalog container for {entry.TargetKey}.";
            }
        }

        Traverse(retained, selectable, reasons, queue, processedIntents);

        // A mechanically reached power (for example a pet attack or hidden payload)
        // still needs its canonical owning powerset in the package. Retaining that
        // structural container must not traverse the powerset's placement list,
        // otherwise one pet/helper power would pull every sibling into scope.
        RetainPowerContainers(retained, reasons);

        SeedVerifiedAutomaticInherents(retained, selectable, reasons, queue);
        Traverse(retained, selectable, reasons, queue, processedIntents);
        RetainPowerContainers(retained, reasons);

        // Enhancement availability is derived from the retained player/pet powers,
        // not from a blanket enhancement root. Sets provide exact slotting-power
        // references; ordinary enhancements provide boost-category compatibility.
        SeedUsableEnhancements(retained, selectable, reasons, queue);
        Traverse(retained, selectable, reasons, queue, processedIntents);
        RetainPowerContainers(retained, reasons);

        // Recipes are reverse dependencies: a retained enhancement pulls the recipe that
        // produces it, after which the normal crafting edges retain required salvage.
        foreach (var recipe in _graph.Records.Where(record => record.Kind == RecordKind.Recipe).OrderBy(record => record.Key, DataKeyComparer.Instance))
        {
            var output = recipe.References.FirstOrDefault(reference =>
                reference.Relation.Equals("recipe-output", StringComparison.OrdinalIgnoreCase) && retained.Contains(reference.TargetKey));
            if (output is null || !retained.Add(recipe.Key)) continue;
            reasons[recipe.Key] = $"Recipe produces retained enhancement {output.TargetKey}.";
            QueueIntent(recipe.Key, ScopeTraversalIntent.HiddenMechanical, retained, selectable, reasons, queue,
                $"Recipe produces retained enhancement {output.TargetKey}.");
        }
        Traverse(retained, selectable, reasons, queue, processedIntents);
        RetainPowerContainers(retained, reasons);

        var playableRetained = new HashSet<string>(retained, DataKeyComparer.Instance);
        var compatibilityOnly = new HashSet<string>(DataKeyComparer.Instance);

        foreach (var key in retained.OrderBy(key => key, DataKeyComparer.Instance))
        {
            if (!_graph.TryGet(key, out var record)) continue;
            if (_catalog.TryGetEntry(key, out var catalogEntry))
                SetProperty(record, "catalog_disposition", DataValue.From(catalogEntry.Disposition.ToString()));
            record.Reachable = true;
            record.Visibility = compatibilityOnly.Contains(key)
                ? RecordVisibility.HiddenDependency
                : DetermineVisibility(record, selectable.Contains(key), IsCatalogExcluded(record));

            if (!compatibilityOnly.Contains(key) && IsBaseContent(record))
            {
                _diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Warning,
                    Code = "MRBSCOPE001",
                    Title = "Base-building content is retained by a playable dependency",
                    GroupKey = "scope:base-dependency",
                    Message = $"Base-named record '{record.Key}' was retained because a playable mechanical dependency reaches it.",
                    Provider = _provider,
                    RecordKey = record.Key,
                    SourcePath = record.SourcePath,
                    DependencyPath = reasons.GetValueOrDefault(record.Key, string.Empty),
                    PlayableReachable = true,
                    SuggestedResolution = "Verify the mechanical dependency against provider source; base content is never a root."
                });
            }
        }

        ReportRetainedExclusions(retained, compatibilityOnly, reasons);
        AddProjections(playableRetained);
        return new ScopeResult(retained, selectable, compatibilityOnly, reasons, catalogReviewCandidates, hardExcluded);
    }

    private void RetainPowerContainers(ISet<string> retained, IDictionary<string, string> reasons)
    {
        foreach (var power in _graph.Records
                     .Where(record => record.Kind == RecordKind.Power && retained.Contains(record.Key))
                     .OrderBy(record => record.Key, DataKeyComparer.Instance))
        {
            var container = OwningPowerset(power);
            if (string.IsNullOrWhiteSpace(container) || !_graph.Contains(container) || !retained.Add(container)) continue;
            reasons[container] = $"Structural container for retained power {power.Key}.";
        }
    }

    private bool ShouldSeed(PackageRecord record)
    {
        // A materialization reason explains why the source was inspected. It
        // cannot override a verified planner exclusion when choosing package
        // roots (for example, a hidden costume payload reached by a pet grant).
        if (PowerContentClassifier.TryClassifyHardExcluded(record, _catalog, out _, out _)) return false;
        if (record.TryGetProperty("planner_state_control", out var plannerControl) &&
            plannerControl.Kind == DataValueKind.Boolean && plannerControl.BooleanValue)
            return true;
        if (record.TryGetProperty("materialization_reason", out var materializationReason) &&
            materializationReason.StringOrEmpty() is nameof(MaterializationReason.ProviderSystemRoot) or
                nameof(MaterializationReason.ReviewedHiddenFamily) or
                nameof(MaterializationReason.ReviewedHiddenPower) or
                nameof(MaterializationReason.RedirectInfrastructure))
            return true;
        if (_catalog.AutomaticRoots.PoolPowersets.Contains(record.Key, DataKeyComparer.Instance) ||
            _catalog.AutomaticRoots.InherentPowers.Contains(record.Key, DataKeyComparer.Instance))
            return true;
        var incarnateDisposition = PowerContentClassifier.IncarnateDisposition(record, _catalog);
        if (record.Kind == RecordKind.Powerset && incarnateDisposition == IncarnateBranchDisposition.Enabled)
            return true;
        if (incarnateDisposition is IncarnateBranchDisposition.Disabled or IncarnateBranchDisposition.Structural)
            return false;
        if (IsCatalogExcluded(record)) return false;
        if (record.PlannerOnly) return true;
        if (_catalog.TryGetEntry(record.Key, out var entry))
        {
            return entry.Disposition is CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly;
        }
        if (record.Kind == RecordKind.Archetype) return record.Playable;
        if (record.Kind is RecordKind.Progression or RecordKind.CalculationRule or
            RecordKind.Origin or RecordKind.EnhancementClass)
        {
            return true;
        }
        if (record.Kind != RecordKind.Metadata) return false;
        // Metadata is not a blanket root. Only the reviewed provider-wide tables
        // consumed by runtime compilation are mandatory. Power-category metadata
        // is reached from a playable archetype, and newly exported/root-level
        // metadata must remain outside the package until its semantics are typed.
        return MandatoryMetadataRoots.Contains(record.SourcePath);
    }

    private static bool IsHiddenMechanicalRoot(PackageRecord record) =>
        record.TryGetProperty("materialization_reason", out var reason) &&
        reason.StringOrEmpty() is nameof(MaterializationReason.ReviewedHiddenFamily) or
            nameof(MaterializationReason.ReviewedHiddenPower) or
            nameof(MaterializationReason.RedirectInfrastructure);

    private static readonly HashSet<string> MandatoryMetadataRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "attribute_names.json",
        "enhancement_set_groups.json",
        "set_conversions.json"
    };

    private void SeedVerifiedAutomaticInherents(
        ISet<string> retained,
        ISet<string> selectable,
        IDictionary<string, string> reasons,
        Queue<ScopeWorkItem> queue)
    {
        var playableArchetypes = _graph.Records
            .Where(record => record.Kind == RecordKind.Archetype && record.Playable)
            .Select(record => record.InternalName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var power in _graph.Records
                     .Where(IsPlayerFacingAutomaticInherentSourceRecord)
                     .OrderBy(record => record.Key, DataKeyComparer.Instance))
        {
            if (PowerContentClassifier.TryClassifyHardExcluded(power, _catalog, out _, out _) ||
                IsCatalogExcluded(power)) continue;

            switch (EvaluateAutomaticInherent(power, retained, playableArchetypes))
            {
                case PlayableRequirementResult.Satisfiable:
                    AddSeed(power, true, retained, selectable, reasons, queue);
                    reasons[power.Key] = "Omni marks this Inherent as auto-issued and its availability requirements are satisfied by the provider's playable scope.";
                    break;
                // Client-side entitlement/acquisition predicates cannot prove
                // that an auto-issued record belongs in every player's planner.
                // Leave it outside scope unless the provider catalog names it.
                case PlayableRequirementResult.RequiresCatalogReview:
                    break;
            }
        }

        // Exact catalog roots remain the explicit escape hatch for provider
        // mechanics that Omni cannot prove from its client-side requirements.
        foreach (var key in _catalog.AutomaticRoots.InherentPowers.OrderBy(key => key, DataKeyComparer.Instance))
        {
            if (!_graph.TryGet(key, out var power))
            {
                _diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = "MRBSCOPE006",
                    Title = "Automatic Inherent root is missing",
                    GroupKey = "scope:missing-automatic-root",
                    Message = $"Provider catalog automatic root '{key}' does not exist in the Omni source.",
                    Provider = _provider,
                    RecordKey = key,
                    SourcePath = _catalog.SourcePath,
                    SuggestedResolution = "Correct the exact provider root or document the provider rename."
                });
                continue;
            }
            if (PowerContentClassifier.TryClassifyHardExcluded(power, _catalog, out _, out _)) continue;
            if (IsCatalogExcluded(power)) continue;
            AddSeed(power, true, retained, selectable, reasons, queue);
            reasons[power.Key] = "Exact provider catalog automatic Inherent root.";
        }
    }

    private PlayableRequirementResult EvaluateAutomaticInherent(
        PackageRecord power,
        ISet<string> retained,
        ISet<string> playableArchetypes)
    {
        if (_guaranteedOwnedPowerKeys.Contains(power.Key)) return PlayableRequirementResult.Satisfiable;
        var expression = power.TryGetProperty("requires", out var value) ? value.StringOrEmpty().Trim() : string.Empty;
        if (string.IsNullOrWhiteSpace(expression)) return PlayableRequirementResult.Satisfiable;
        var constant = Regex.Replace(expression, "[()\\s]", string.Empty);
        if (constant is "0" or "false") return PlayableRequirementResult.Unsatisfiable;
        if (constant is "1" or "true") return PlayableRequirementResult.Satisfiable;

        var powerReferences = power.References
            .Where(reference => reference.Relation.Equals("expression-power", StringComparison.OrdinalIgnoreCase))
            .Select(reference => reference.TargetKey)
            .Distinct(DataKeyComparer.Instance)
            .ToArray();
        if (IsAcquisitionPredicate(expression, powerReferences.Length > 0))
            return PlayableRequirementResult.RequiresCatalogReview;

        var classMatches = Regex.Matches(
            expression,
            "['\"]?\\$archetype['\"]?\\s*(?<operator>==|eq|!=|ne)\\s*@(?<class>Class_[A-Za-z0-9_-]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (classMatches.Count > 0)
        {
            var satisfiableClass = classMatches.Cast<Match>().Any(match =>
            {
                var candidate = match.Groups["class"].Value;
                var operatorText = match.Groups["operator"].Value;
                var equals = operatorText.Equals("==", StringComparison.Ordinal) ||
                             operatorText.Equals("eq", StringComparison.OrdinalIgnoreCase);
                return equals
                    ? playableArchetypes.Contains(candidate)
                    : playableArchetypes.Any(playable => !playable.Equals(candidate, StringComparison.OrdinalIgnoreCase));
            });
            if (!satisfiableClass) return PlayableRequirementResult.Unsatisfiable;
        }

        if (powerReferences.Length > 0)
        {
            var allReferencesHavePlayablePlacement = powerReferences.All(reference =>
            {
                if (retained.Contains(reference)) return true;
                if (!_graph.TryGet(reference, out var referencedPower)) return false;
                var owner = OwningPowerset(referencedPower);
                return !string.IsNullOrWhiteSpace(owner) && retained.Contains(owner);
            });
            return allReferencesHavePlayablePlacement
                ? PlayableRequirementResult.Satisfiable
                : PlayableRequirementResult.Unsatisfiable;
        }

        return classMatches.Count > 0
            ? PlayableRequirementResult.Satisfiable
            : PlayableRequirementResult.RequiresCatalogReview;
    }

    private static bool IsAcquisitionPredicate(string expression, bool hasResolvedPowerReferences)
    {
        if (expression.Contains("auth>", StringComparison.OrdinalIgnoreCase) ||
            expression.Contains("productOwned?", StringComparison.OrdinalIgnoreCase) ||
            expression.Contains("TokenOwned?", StringComparison.OrdinalIgnoreCase) ||
            expression.Contains("char>accesslevel", StringComparison.OrdinalIgnoreCase) ||
            expression.Contains("accesslevel char>", StringComparison.OrdinalIgnoreCase) ||
            expression.Contains("Preorder:", StringComparison.OrdinalIgnoreCase)) return true;
        return !hasResolvedPowerReferences && expression.Contains("Owned?", StringComparison.OrdinalIgnoreCase);
    }

    private void SeedUsableEnhancements(
        ISet<string> retained,
        ISet<string> selectable,
        IDictionary<string, string> reasons,
        Queue<ScopeWorkItem> queue)
    {
        var retainedPowerKeys = _graph.Records
            .Where(record => record.Kind == RecordKind.Power && retained.Contains(record.Key))
            .Select(record => record.Key)
            .ToHashSet(DataKeyComparer.Instance);
        var allowedBoosts = _graph.Records
            .Where(record => retainedPowerKeys.Contains(record.Key))
            .SelectMany(record => record.TryGetProperty("boosts_allowed", out var value)
                ? EnumerateBoostCategoryNames(value)
                : [])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var set in _graph.Records
                     .Where(record => record.Kind == RecordKind.EnhancementSet)
                     .OrderBy(record => record.Key, DataKeyComparer.Instance))
        {
            if (!set.References.Any(reference =>
                    reference.Relation.Equals("slotting-power", StringComparison.OrdinalIgnoreCase) &&
                    retainedPowerKeys.Contains(reference.TargetKey))) continue;
            AddSeed(set, true, retained, selectable, reasons, queue);
            reasons[set.Key] = "Enhancement set is usable by a retained player or pet power.";
        }

        foreach (var enhancement in _graph.Records
                     .Where(record => record.Kind == RecordKind.Enhancement)
                     .OrderBy(record => record.Key, DataKeyComparer.Instance))
        {
            if (!enhancement.TryGetProperty("boosts_allowed", out var value) ||
                !EnumerateBoostCategoryNames(value).Any(allowedBoosts.Contains)) continue;
            AddSeed(enhancement, true, retained, selectable, reasons, queue);
            reasons[enhancement.Key] = "Enhancement boost category is usable by a retained player or pet power.";
        }
    }

    private static IEnumerable<string> EnumerateBoostCategoryNames(DataValue value)
    {
        if (value.Kind == DataValueKind.String)
        {
            if (!string.IsNullOrWhiteSpace(value.StringValue)) yield return value.StringValue;
            yield break;
        }

        if (value.Kind != DataValueKind.List) yield break;
        foreach (var item in value.Items)
        {
            if (item.Kind == DataValueKind.String)
            {
                if (!string.IsNullOrWhiteSpace(item.StringValue)) yield return item.StringValue;
                continue;
            }

            if (item.Kind != DataValueKind.Object) continue;
            var name = item.FindObjectProperty("name")?.StringOrEmpty() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(name)) yield return name;
        }
    }

    private static void AddSeed(
        PackageRecord record,
        bool selectableRoot,
        ISet<string> retained,
        ISet<string> selectable,
        IDictionary<string, string> reasons,
        Queue<ScopeWorkItem> queue)
    {
        QueueIntent(
            record.Key,
            selectableRoot ? ScopeTraversalIntent.SelectablePlacement : ScopeTraversalIntent.HiddenMechanical,
            retained,
            selectable,
            reasons,
            queue,
            record.PlannerOnly ? "Reviewed planner-only root." : "Verified provider root.");
    }

    private void Traverse(
        ISet<string> retained,
        ISet<string> selectable,
        IDictionary<string, string> reasons,
        Queue<ScopeWorkItem> queue,
        IDictionary<string, ScopeTraversalIntent> processedIntents)
    {
        while (queue.TryDequeue(out var work))
        {
            var key = work.Key;
            if (processedIntents.TryGetValue(key, out var processed) && processed >= work.Intent) continue;
            processedIntents[key] = work.Intent;
            if (!_graph.TryGet(key, out var source)) continue;
            foreach (var reference in source.References
                         .OrderBy(reference => reference.Relation, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(reference => reference.TargetKey, DataKeyComparer.Instance))
            {
                if (!RelationPolicyRegistry.TryGet(reference.Relation, source.Kind, out var policy))
                {
                    _diagnostics.Add(new BuildDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = "MRBREF020",
                        Title = "Reference relation has no traversal policy",
                        GroupKey = "reference:missing-policy",
                        Message = $"'{source.Key}' uses unregistered relation '{reference.Relation}'.",
                        Provider = _provider,
                        RecordKey = source.Key,
                        SourcePath = source.SourcePath,
                        SuggestedResolution = "Add a typed relation policy before allowing this reference into a package."
                    });
                    continue;
                }
                if (!policy.Traverse) continue;
                if (!_graph.TryGet(reference.TargetKey, out var target)) continue;

                if (PowerContentClassifier.TryClassifyHardExcluded(target, _catalog, out _, out _))
                    continue;

                // Automatic Inherent Fitness uses a legacy postfix "none of
                // these old pool powers is owned" guard. Those negative identity
                // checks must not retain the obsolete Pool.Fitness choices as
                // mechanical dependencies.
                if (reference.Relation.Equals("expression-power", StringComparison.OrdinalIgnoreCase) &&
                    IsAutomaticNoneOwnedGuard(source)) continue;

                var placementEdge = policy.Role == RelationRole.Placement;
                if (placementEdge && work.Intent == ScopeTraversalIntent.StructuralOnly) continue;

                // Catalog exclusions govern optional presentation only. If an
                // entity/summon reaches a powerset mechanically, its placement
                // children are still required and remain hidden.
                if (placementEdge && work.Intent == ScopeTraversalIntent.SelectablePlacement)
                {
                    var incarnateDisposition = PowerContentClassifier.IncarnateDisposition(target, _catalog);
                    if (incarnateDisposition is IncarnateBranchDisposition.Disabled or IncarnateBranchDisposition.Structural)
                        continue;
                    if (IsCatalogExcluded(target)) continue;
                    if (EvaluatePlacementAvailability(target) == PlayableRequirementResult.Unsatisfiable) continue;
                }

                var targetIntent = reference.Relation.Equals("entity-archetype", StringComparison.OrdinalIgnoreCase)
                    ? ScopeTraversalIntent.StructuralOnly
                    : placementEdge
                        ? work.Intent
                        : ScopeTraversalIntent.HiddenMechanical;
                var parentPath = reasons.TryGetValue(source.Key, out var retainedPath)
                    ? retainedPath
                    : "Verified provider root.";
                QueueIntent(
                    target.Key,
                    targetIntent,
                    retained,
                    selectable,
                    reasons,
                    queue,
                    $"{parentPath} -> {source.Key} -[{policy.Name}]-> {target.Key}");
            }
        }
    }

    private static void QueueIntent(
        string key,
        ScopeTraversalIntent intent,
        ISet<string> retained,
        ISet<string> selectable,
        IDictionary<string, string> reasons,
        Queue<ScopeWorkItem> queue,
        string reason)
    {
        if (retained.Add(key)) reasons[key] = reason;
        if (intent == ScopeTraversalIntent.SelectablePlacement) selectable.Add(key);
        queue.Enqueue(new ScopeWorkItem(key, intent));
    }

    private void ReportRetainedExclusions(
        IReadOnlySet<string> retained,
        IReadOnlySet<string> compatibilityOnly,
        IReadOnlyDictionary<string, string> reasons)
    {
        foreach (var record in _graph.Records.Where(record =>
                     retained.Contains(record.Key) &&
                     !compatibilityOnly.Contains(record.Key) &&
                     IsCatalogExcluded(record)))
        {
            _diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Information,
                Code = "MRBSCOPE021",
                Title = "Catalog-excluded content retained as a hidden mechanic",
                GroupKey = "scope:hidden-excluded-dependency",
                Message = $"'{record.Key}' is excluded from planner presentation but remains hidden because a mechanical dependency reaches it.",
                Provider = _provider,
                RecordKey = record.Key,
                SourcePath = record.SourcePath,
                DependencyPath = reasons.GetValueOrDefault(record.Key, string.Empty),
                PlayableReachable = true,
                Impact = DiagnosticImpactKind.HiddenDependency,
                SuggestedResolution = "No picker action is required; review only if the mechanical dependency is no longer valid."
            });
        }
    }

    private void AddProjections(IReadOnlySet<string> retained)
    {
        foreach (var entry in _catalog.Entries.Where(entry =>
                     entry.Disposition is CatalogDisposition.Selectable or CatalogDisposition.DisplayOnly))
        {
            if (!_graph.TryGet(entry.TargetKey, out var power) || !retained.Contains(power.Key)) continue;
            var container = OwningPowerset(power);
            _graph.Projections.Add(new PowerProjection
            {
                ProjectionKey = new DataKey("projection", DataKey.Parse(entry.Id).Identity).Value,
                PowerKey = power.Key,
                ContainerKey = container,
                DisplayGroup = string.IsNullOrWhiteSpace(entry.DisplayGroup) ? entry.Surface.ToString() : entry.DisplayGroup,
                Order = entry.Order,
                Selectable = entry.Disposition == CatalogDisposition.Selectable,
                Surface = entry.Surface,
                CatalogEntryId = entry.Id,
                AudienceScope = entry.Audience switch
                {
                    CatalogAudience.HeroSide => ProjectionAudienceScope.HeroSide,
                    CatalogAudience.VillainSide => ProjectionAudienceScope.VillainSide,
                    _ => ProjectionAudienceScope.All
                }
            });
        }

        var retainedPowersets = _graph.Records
            .Where(record => record.Kind == RecordKind.Powerset && retained.Contains(record.Key))
            .OrderBy(record => record.Key, DataKeyComparer.Instance)
            .ToArray();
        foreach (var power in _graph.Records
                     .Where(record => record.Kind == RecordKind.Power && retained.Contains(record.Key))
                     .Where(record => record.Visibility != RecordVisibility.HiddenDependency)
                     .Where(record => !_catalog.TryGetEntry(record.Key, out _))
                     .OrderBy(record => record.Key, DataKeyComparer.Instance))
        {
            var owningContainer = OwningPowerset(power);
            var containers = retainedPowersets
                .Where(powerset => powerset.References.Any(reference =>
                    reference.Relation.Equals("powerset-power", StringComparison.OrdinalIgnoreCase) &&
                    DataKeyComparer.Instance.Equals(reference.TargetKey, power.Key)))
                .Select(powerset => powerset.Key)
                .Append(owningContainer)
                .Where(container => !string.IsNullOrWhiteSpace(container))
                .Distinct(DataKeyComparer.Instance)
                .OrderBy(container => container, DataKeyComparer.Instance)
                .ToArray();
            foreach (var container in containers)
            {
                if (_graph.Projections.Any(projection =>
                        DataKeyComparer.Instance.Equals(projection.PowerKey, power.Key) &&
                        DataKeyComparer.Instance.Equals(projection.ContainerKey, container))) continue;
                // Provider-granted powers can live in an ordinary powerset while being
                // auto-issued by another power in that same set.  They are not powerset
                // choices: Mids displays them in the Inherent area after the prerequisite
                // is owned.  Do not let their source container turn them back into normal
                // selectable/grid powers during runtime compilation.
                var surface = DataKeyComparer.Instance.Equals(container, owningContainer) &&
                              IsProviderGrantedDisplayPower(power, owningContainer)
                    ? PlannerSurface.Inherent
                    : StandardSurface(container);
                _graph.Projections.Add(new PowerProjection
                {
                    ProjectionKey = new DataKey("projection", $"{DataKey.Parse(power.Key).Identity}:{DataKey.Parse(container).Identity}").Value,
                    PowerKey = power.Key,
                    ContainerKey = container,
                    DisplayGroup = surface.ToString(),
                    Selectable = power.Visibility == RecordVisibility.Selectable &&
                                 DataKeyComparer.Instance.Equals(container, owningContainer),
                    Surface = surface,
                    AudienceScope = ProjectionAudienceScope.All
                });
            }

            AddFormStateProjection(power, owningContainer, retained);
        }
    }

    private bool IsProviderGrantedDisplayPower(PackageRecord power, string owningContainer)
    {
        if (power.Visibility != RecordVisibility.DisplayOnly ||
            string.IsNullOrWhiteSpace(owningContainer) ||
            StandardSurface(owningContainer) != PlannerSurface.NormalPowerset ||
            !IsTrueProperty(power, "auto_issue"))
        {
            return false;
        }

        var positivePowerKeys = new HashSet<string>(DataKeyComparer.Instance);
        var negativePowerKeys = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var requirement in power.Requirements.Where(requirement =>
                     requirement.Context.Equals("requires", StringComparison.OrdinalIgnoreCase)))
        {
            CollectBooleanPowerReferences(
                requirement.ExpressionTree,
                negated: false,
                positivePowerKeys,
                negativePowerKeys);
        }

        var isGrantedBySamePowerset = positivePowerKeys.Any(key =>
            _graph.TryGet(key, out var prerequisite) &&
            prerequisite.Kind == RecordKind.Power &&
            DataKeyComparer.Instance.Equals(OwningPowerset(prerequisite), owningContainer));
        if (!isGrantedBySamePowerset)
        {
            // Homecoming's Kheldian travel grants have an alternate Inherent
            // mirror with the same leaf name. Unlike form attacks they have no
            // required mode; the class powerset owns their visible, slottable
            // version, which belongs in the inherent area of the planner.
            var leaf = DataKey.Parse(power.Key).Identity.Split('.').Last();
            return _provider == ProviderId.Homecoming &&
                   !HasValues(power, "modes_required") &&
                   negativePowerKeys.Count == 1 &&
                   negativePowerKeys.Any(key =>
                       _graph.TryGet(key, out var mirror) &&
                       mirror.Kind == RecordKind.Power &&
                       StandardSurface(OwningPowerset(mirror)) == PlannerSurface.Inherent &&
                       DataKey.Parse(mirror.Key).Identity.Split('.').Last().Equals(
                           leaf, StringComparison.OrdinalIgnoreCase));
        }

        // A provider grant may itself be mode-gated (Homecoming Afterburner requires
        // FlyOn). Form-state attacks are distinguished by a negative requirement on an
        // Inherent mirror and remain under AddFormStateProjection instead.
        return !negativePowerKeys.Any(key =>
            _graph.TryGet(key, out var mirror) &&
            mirror.Kind == RecordKind.Power &&
            StandardSurface(OwningPowerset(mirror)) == PlannerSurface.Inherent);
    }

    private void AddFormStateProjection(
        PackageRecord power,
        string owningContainer,
        IReadOnlySet<string> retained)
    {
        // A provider-owned form attack is not identified by its display name. SCORE
        // exports an explicit shape: an auto-issued, mode-gated power in a playable
        // powerset, positively gated by its owning form and negatively gated by a
        // disabled Inherent mirror. The powerset record is the canonical playable
        // mechanics record; the separate Inherent record remains a hidden helper.
        if (string.IsNullOrWhiteSpace(owningContainer) ||
            StandardSurface(owningContainer) == PlannerSurface.Inherent ||
            !IsTrueProperty(power, "auto_issue") ||
            !HasValues(power, "modes_required")) return;

        var positivePowerKeys = new HashSet<string>(DataKeyComparer.Instance);
        var negativePowerKeys = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var requirement in power.Requirements.Where(requirement =>
                     requirement.Context.Equals("requires", StringComparison.OrdinalIgnoreCase)))
        {
            CollectBooleanPowerReferences(
                requirement.ExpressionTree,
                negated: false,
                positivePowerKeys,
                negativePowerKeys);
        }

        var hasOwningForm = positivePowerKeys.Any(key =>
            _graph.TryGet(key, out var referencedPower) &&
            referencedPower.Kind == RecordKind.Power &&
            DataKeyComparer.Instance.Equals(OwningPowerset(referencedPower), owningContainer));
        if (!hasOwningForm) return;

        var mirrorContainers = negativePowerKeys
            .Select(key => _graph.TryGet(key, out var mirror) && mirror.Kind == RecordKind.Power
                ? OwningPowerset(mirror)
                : string.Empty)
            .Where(container => !string.IsNullOrWhiteSpace(container) &&
                                retained.Contains(container) &&
                                StandardSurface(container) == PlannerSurface.Inherent)
            .Distinct(DataKeyComparer.Instance)
            .OrderBy(container => container, DataKeyComparer.Instance)
            .ToArray();
        if (mirrorContainers.Length != 1) return;

        var formContainer = mirrorContainers[0];
        if (_graph.Projections.Any(projection =>
                DataKeyComparer.Instance.Equals(projection.PowerKey, power.Key) &&
                DataKeyComparer.Instance.Equals(projection.ContainerKey, formContainer) &&
                projection.Surface == PlannerSurface.FormState)) return;

        _graph.Projections.Add(new PowerProjection
        {
            ProjectionKey = new DataKey(
                "projection",
                $"{DataKey.Parse(power.Key).Identity}:form-state:{DataKey.Parse(formContainer).Identity}").Value,
            PowerKey = power.Key,
            ContainerKey = formContainer,
            DisplayGroup = "Inherent form state",
            Order = ProjectionOrder(power),
            Selectable = false,
            Surface = PlannerSurface.FormState,
            AudienceScope = ProjectionAudienceScope.All
        });
        _diagnostics.Add(new BuildDiagnostic
        {
            Severity = DiagnosticSeverity.Information,
            Code = "MRBFORM001",
            Title = "Playable form power projected into the form-state view",
            GroupKey = "projection:form-state",
            Message = $"'{power.Key}' keeps one canonical mechanics record and is also displayed in the Inherent form-state view.",
            Provider = _provider,
            RecordKey = power.Key,
            SourcePath = power.SourcePath,
            PlayableReachable = true,
            Impact = DiagnosticImpactKind.PlayablePresentation,
            SuggestedResolution = "No action is required unless the provider changes the explicit form/helper requirement relationship."
        });
    }

    private static void CollectBooleanPowerReferences(
        DataValue node,
        bool negated,
        ISet<string> positivePowerKeys,
        ISet<string> negativePowerKeys)
    {
        if (node.Kind != DataValueKind.Object) return;
        var nodeKind = node.FindObjectProperty("node")?.StringOrEmpty() ?? string.Empty;
        var operation = node.FindObjectProperty("operator")?.StringOrEmpty() ?? string.Empty;
        var operands = node.FindObjectProperty("operands")?.Items ?? [];
        if (nodeKind.Equals("power", StringComparison.OrdinalIgnoreCase))
        {
            var identity = node.FindObjectProperty("value")?.StringOrEmpty() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(identity)) return;
            (negated ? negativePowerKeys : positivePowerKeys).Add(new DataKey("power", identity).Value);
            return;
        }

        if (nodeKind.Equals("unary", StringComparison.OrdinalIgnoreCase) &&
            operation.Equals("!", StringComparison.OrdinalIgnoreCase) &&
            operands.Count == 1)
        {
            CollectBooleanPowerReferences(operands[0], !negated, positivePowerKeys, negativePowerKeys);
            return;
        }

        var isBooleanComposition =
            nodeKind.Equals("binary", StringComparison.OrdinalIgnoreCase) && operation is "&&" or "||" ||
            nodeKind.Equals("nary", StringComparison.OrdinalIgnoreCase) && operation.Equals("implicit-and", StringComparison.OrdinalIgnoreCase) ||
            nodeKind.Equals("call", StringComparison.OrdinalIgnoreCase) &&
            (operation.Contains("ownPower", StringComparison.OrdinalIgnoreCase) ||
             operation.Equals("Owned?", StringComparison.OrdinalIgnoreCase));
        if (!isBooleanComposition) return;
        foreach (var operand in operands)
            CollectBooleanPowerReferences(operand, negated, positivePowerKeys, negativePowerKeys);
    }

    private static bool IsTrueProperty(PackageRecord record, string propertyName) =>
        record.TryGetProperty(propertyName, out var value) &&
        value.Kind == DataValueKind.Boolean &&
        value.BooleanValue;

    private static bool HasValues(PackageRecord record, string propertyName)
    {
        if (!record.TryGetProperty(propertyName, out var value)) return false;
        return value.Kind switch
        {
            DataValueKind.String => !string.IsNullOrWhiteSpace(value.StringValue),
            DataValueKind.List => value.Items.Count > 0,
            _ => false
        };
    }

    private static int ProjectionOrder(PackageRecord power)
    {
        foreach (var propertyName in new[] { "local_available_level", "available_level", "server_tray_slot" })
        {
            if (!power.TryGetProperty(propertyName, out var value)) continue;
            if (value.Kind == DataValueKind.Integer) return checked((int)value.IntegerValue);
            if (value.Kind == DataValueKind.Number) return checked((int)value.NumberValue);
        }
        return 0;
    }

    private bool IsCatalogExcluded(PackageRecord record)
    {
        var incarnateDisposition = PowerContentClassifier.IncarnateDisposition(record, _catalog);
        if (incarnateDisposition is IncarnateBranchDisposition.Disabled or IncarnateBranchDisposition.Structural)
            return true;
        if (_catalog.TryGetEntry(record.Key, out var entry))
        {
            return entry.Disposition is CatalogDisposition.Unsupported or CatalogDisposition.IntentionallyExcluded or
                CatalogDisposition.DependencyOnly;
        }
        var powerset = record.Kind == RecordKind.Power ? OwningPowerset(record) : record.Kind == RecordKind.Powerset ? record.Key : string.Empty;
        var family = string.IsNullOrWhiteSpace(powerset) ? null : _catalog.FindFamily(powerset);
        return family?.Disposition is CatalogDisposition.DependencyOnly or CatalogDisposition.IntentionallyExcluded;
    }

    private RecordVisibility DetermineVisibility(PackageRecord record, bool selectable, bool excluded)
    {
        if (excluded) return RecordVisibility.HiddenDependency;
        if (_catalog.TryGetEntry(record.Key, out var entry))
        {
            if (entry.Disposition == CatalogDisposition.DisplayOnly) return RecordVisibility.DisplayOnly;
            if (entry.Disposition == CatalogDisposition.Selectable) return RecordVisibility.Selectable;
        }
        if (record.Visibility == RecordVisibility.DisplayOnly || record.PlannerOnly && record.Visibility == RecordVisibility.Selectable)
            return record.Visibility;
        if (record.Kind == RecordKind.Archetype)
            return record.Playable && selectable ? RecordVisibility.Selectable : RecordVisibility.HiddenDependency;
        if (record.Kind is RecordKind.Enhancement or RecordKind.EnhancementSet)
            return RecordVisibility.Selectable;
        if (record.Kind is RecordKind.Power or RecordKind.Powerset)
        {
            if (!selectable) return RecordVisibility.HiddenDependency;
            if (record.TryGetProperty("auto_issue", out var autoIssue) && autoIssue.Kind == DataValueKind.Boolean && autoIssue.BooleanValue)
                return RecordVisibility.DisplayOnly;
            return RecordVisibility.Selectable;
        }
        return record.Kind is RecordKind.Recipe or RecordKind.Salvage or RecordKind.SetBonus
            ? RecordVisibility.DisplayOnly
            : RecordVisibility.HiddenDependency;
    }

    private static void SetProperty(PackageRecord record, string name, DataValue value)
    {
        record.Properties.RemoveAll(property => property.Name.Equals(name, StringComparison.Ordinal));
        record.Properties.Add(new DataProperty { Name = name, Value = value });
    }

    private static bool IsAutomaticInherentSourceRecord(PackageRecord record)
    {
        if (record.Kind != RecordKind.Power ||
            !record.TryGetProperty("auto_issue", out var autoIssue) ||
            autoIssue.Kind != DataValueKind.Boolean || !autoIssue.BooleanValue) return false;
        if (!DataKey.TryParse(record.Key, out var key)) return false;
        return key.Identity.StartsWith("Inherent.", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPlayerFacingAutomaticInherentSourceRecord(PackageRecord record)
    {
        if (!IsAutomaticInherentSourceRecord(record)) return false;

        // auto_issue describes server ownership, not Mids presentation. SCORE
        // also exports internal state records (for example Stance, Vision Phase,
        // and Fitness Fix) as auto-issued while explicitly hiding them from the
        // inventory, Manage, and Info UIs. Such records may still be retained if
        // a real power reaches them mechanically, but they are never roots.
        var hasInventoryFlag = record.TryGetProperty("show_in_inventory", out var inventory);
        var hasManageFlag = record.TryGetProperty("show_in_manage", out _);
        var hasInfoFlag = record.TryGetProperty("show_in_info", out _);
        if (!hasInventoryFlag && !hasManageFlag && !hasInfoFlag)
        {
            // Older/compact fixtures and provider exports may omit all three
            // presentation fields. Their requirement expression remains the
            // only available evidence, preserving the pre-schema behavior.
            return true;
        }

        var shownInInventory = hasInventoryFlag &&
                               !string.IsNullOrWhiteSpace(inventory.StringOrEmpty()) &&
                               !inventory.StringOrEmpty().Equals("Never", StringComparison.OrdinalIgnoreCase);
        return shownInInventory || IsTrueProperty(record, "show_in_manage") || IsTrueProperty(record, "show_in_info");
    }

    private IReadOnlySet<string> FindGuaranteedAutoIssuedPowers()
    {
        var result = new HashSet<string>(DataKeyComparer.Instance);
        var playableArchetypes = _graph.Records
            .Where(record => record.Kind == RecordKind.Archetype && record.Playable)
            .Select(record => record.InternalName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidates = _graph.Records
            .Where(IsAutomaticInherentSourceRecord)
            .OrderBy(record => record.Key, DataKeyComparer.Instance)
            .ToArray();

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var power in candidates.Where(power => !result.Contains(power.Key)))
            {
                var expression = power.TryGetProperty("requires", out var value)
                    ? value.StringOrEmpty().Trim()
                    : string.Empty;
                if (string.IsNullOrWhiteSpace(expression) ||
                    Regex.Replace(expression, "[()\\s]", string.Empty) is "1" or "true" ||
                    IsNoneOwnedGuard(expression, result) ||
                    IsPlayableClassGuard(expression, playableArchetypes))
                {
                    result.Add(power.Key);
                    changed = true;
                }
            }
        }

        return result;
    }

    private static bool IsNoneOwnedGuard(string expression, IReadOnlySet<string> guaranteedOwned)
    {
        var parsed = OmniExpressionParser.Parse(expression);
        if (parsed.UnsupportedTokens.Count > 0 || parsed.PowerReferences.Count == 0) return false;
        // Legacy requires renders a list followed by ! for "none of these powers
        // is owned". It is used by automatic Fitness to exclude the old selectable
        // Pool.Fitness powers. There are no boolean/comparison operators in that
        // representation other than the final negation.
        var tokens = expression.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length != parsed.PowerReferences.Count + 1 || tokens[^1] != "!") return false;
        return parsed.PowerReferences.All(reference =>
            !guaranteedOwned.Contains(new DataKey("power", reference).Value));
    }

    private static bool IsAutomaticNoneOwnedGuard(PackageRecord source) =>
        IsAutomaticInherentSourceRecord(source) &&
        source.Requirements.Any(requirement =>
            IsNoneOwnedGuard(requirement.RawExpression, new HashSet<string>(DataKeyComparer.Instance)));

    private static bool IsPlayableClassGuard(string expression, IReadOnlySet<string> playableArchetypes)
    {
        var matches = Regex.Matches(
            expression,
            "['\"]?\\$archetype['\"]?\\s*(?<operator>==|eq)\\s*@(?<class>Class_[A-Za-z0-9_-]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return matches.Cast<Match>().Any(match => playableArchetypes.Contains(match.Groups["class"].Value));
    }

    private PlayableRequirementResult EvaluatePlacementAvailability(PackageRecord record)
    {
        if (!record.TryGetProperty("requires", out var source) || string.IsNullOrWhiteSpace(source.StringOrEmpty()))
            return PlayableRequirementResult.Satisfiable;
        var parsed = OmniExpressionParser.Parse(source.StringOrEmpty());
        if (parsed.UnsupportedTokens.Count > 0) return PlayableRequirementResult.RequiresCatalogReview;
        return EvaluateBoolean(parsed.Tree, _guaranteedOwnedPowerKeys) switch
        {
            KnownBoolean.False => PlayableRequirementResult.Unsatisfiable,
            KnownBoolean.True => PlayableRequirementResult.Satisfiable,
            _ => PlayableRequirementResult.RequiresCatalogReview
        };
    }

    private static KnownBoolean EvaluateBoolean(DataValue node, IReadOnlySet<string> guaranteedOwned)
    {
        if (node.Kind != DataValueKind.Object) return KnownBoolean.Unknown;
        var nodeKind = node.FindObjectProperty("node")?.StringOrEmpty() ?? string.Empty;
        var value = node.FindObjectProperty("value");
        var operation = node.FindObjectProperty("operator")?.StringOrEmpty() ?? string.Empty;
        var operands = node.FindObjectProperty("operands")?.Items ?? [];
        return nodeKind switch
        {
            "boolean" when value?.Kind == DataValueKind.Boolean => value.BooleanValue ? KnownBoolean.True : KnownBoolean.False,
            "number" when value?.Kind == DataValueKind.Integer => value.IntegerValue == 0 ? KnownBoolean.False : KnownBoolean.True,
            "number" when value?.Kind == DataValueKind.Number => Math.Abs(value.NumberValue) < double.Epsilon ? KnownBoolean.False : KnownBoolean.True,
            "power" => guaranteedOwned.Contains(new DataKey("power", value?.StringOrEmpty() ?? string.Empty).Value)
                ? KnownBoolean.True
                : KnownBoolean.Unknown,
            "unary" when operation == "!" && operands.Count == 1 => Negate(EvaluateBoolean(operands[0], guaranteedOwned)),
            "binary" when operation == "&&" && operands.Count == 2 => And(
                EvaluateBoolean(operands[0], guaranteedOwned), EvaluateBoolean(operands[1], guaranteedOwned)),
            "binary" when operation == "||" && operands.Count == 2 => Or(
                EvaluateBoolean(operands[0], guaranteedOwned), EvaluateBoolean(operands[1], guaranteedOwned)),
            "nary" when operation == "implicit-and" => operands.Aggregate(KnownBoolean.True,
                (current, operand) => And(current, EvaluateBoolean(operand, guaranteedOwned))),
            "call" when operation.Contains("ownPower", StringComparison.OrdinalIgnoreCase) && operands.Count > 0 =>
                EvaluateBoolean(operands[0], guaranteedOwned),
            "call" when operation.Equals("Owned?", StringComparison.OrdinalIgnoreCase) && operands.Count > 0 =>
                EvaluateBoolean(operands[0], guaranteedOwned),
            _ => KnownBoolean.Unknown
        };
    }

    private static KnownBoolean Negate(KnownBoolean value) => value switch
    {
        KnownBoolean.True => KnownBoolean.False,
        KnownBoolean.False => KnownBoolean.True,
        _ => KnownBoolean.Unknown
    };

    private static KnownBoolean And(KnownBoolean left, KnownBoolean right) =>
        left == KnownBoolean.False || right == KnownBoolean.False
            ? KnownBoolean.False
            : left == KnownBoolean.True && right == KnownBoolean.True
                ? KnownBoolean.True
                : KnownBoolean.Unknown;

    private static KnownBoolean Or(KnownBoolean left, KnownBoolean right) =>
        left == KnownBoolean.True || right == KnownBoolean.True
            ? KnownBoolean.True
            : left == KnownBoolean.False && right == KnownBoolean.False
                ? KnownBoolean.False
                : KnownBoolean.Unknown;

    private static string OwningPowerset(PackageRecord power) => power.References.FirstOrDefault(reference =>
        reference.Relation.Equals("powerset", StringComparison.OrdinalIgnoreCase))?.TargetKey ?? string.Empty;

    private static PlannerSurface StandardSurface(string powersetKey)
    {
        var identity = DataKey.Parse(powersetKey).Identity;
        var category = identity.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        if (category.Equals("Inherent", StringComparison.OrdinalIgnoreCase)) return PlannerSurface.Inherent;
        if (category.StartsWith("Incarnate", StringComparison.OrdinalIgnoreCase)) return PlannerSurface.Incarnate;
        return PlannerSurface.NormalPowerset;
    }

    private static bool IsBaseContent(PackageRecord record)
    {
        var identity = DataKey.Parse(record.Key).Identity;
        var category = identity.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        return category.StartsWith("Base_", StringComparison.OrdinalIgnoreCase) ||
               category.Equals("Base", StringComparison.OrdinalIgnoreCase) ||
               record.SourcePath.Contains("base_build", StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed record ScopeResult(
    IReadOnlySet<string> Retained,
    IReadOnlySet<string> SelectableSeeds,
    IReadOnlySet<string> CompatibilityOnly,
    IReadOnlyDictionary<string, string> RetentionReasons,
    IReadOnlySet<string> CatalogReviewCandidates,
    IReadOnlySet<string> HardExcluded);

internal enum PlayableRequirementResult
{
    Unsatisfiable = 0,
    Satisfiable = 1,
    RequiresCatalogReview = 2
}

internal enum ScopeTraversalIntent
{
    StructuralOnly = 0,
    HiddenMechanical = 1,
    SelectablePlacement = 2
}

internal enum KnownBoolean
{
    Unknown = 0,
    False = 1,
    True = 2
}

internal readonly record struct ScopeWorkItem(string Key, ScopeTraversalIntent Intent);
