using System.Text.RegularExpressions;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

// The server uses these hidden powers to change pet costumes. Validate the
// source shape before excluding them, then remove only their Grant/Revoke
// edges from the planner copy of the owning power. The Omni file and its hash
// remain unchanged as provenance.
internal static class CosmeticDependencyPruner
{
    private static readonly Regex ThugsCostumeIdentity = new(
        @"^Mastermind_Pets\.Thug_(?:Minion|Arsonist|Lt|Boss)_[23]\.(?:Equip_\d+_[24]|Upgrade_Equipment_\d+_[34])$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly HashSet<string> OtherCostumeIdentities = new(StringComparer.OrdinalIgnoreCase)
    {
        "Mastermind_Pets.Genin_3.Costume1",
        "Mastermind_Pets.Jonin_3.Costume1",
        "Mastermind_Pets.Lich_2.Costume1",
        "Mastermind_Pets.Lich_3.Costume2",
        "Mastermind_Pets.Skeleton_2.Costume1",
        "Mastermind_Pets.Skeleton_3.Costume2",
        "Temporary_Powers.SilentPowers.Arachnos_Disguise",
        "Temporary_Powers.SilentPowers.I22_Arachnos_Disguise"
    };

    internal readonly record struct Result(int VerifiedPowers, int PrunedTemplates, int PrunedGroups);

    internal static Result Prune(
        StagedProviderGraph graph,
        ProviderId provider,
        List<BuildDiagnostic> diagnostics)
    {
        if (provider != ProviderId.Homecoming) return default;

        var verified = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var power in graph.Records.Where(IsCandidate).OrderBy(record => record.Key, DataKeyComparer.Instance))
        {
            if (IsVerifiedCosmeticPower(power))
                verified.Add(power.Key);
            else
                AddError(diagnostics, provider, power, power.Key,
                    "A reviewed cosmetic payload changed from an Auto, Set_Costume-only power. Review its new mechanics before rebuilding.");
        }

        var prunedTemplates = 0;
        var prunedGroups = 0;
        foreach (var power in graph.Records.Where(record => record.Kind == RecordKind.Power))
        {
            var changed = false;
            foreach (var propertyName in new[] { "effects", "activation_effects" })
            {
                if (!power.TryGetProperty(propertyName, out var effects) || effects.Kind != DataValueKind.List)
                    continue;
                changed |= PruneGroups(effects.Items, power, propertyName, graph, verified,
                    provider, diagnostics, ref prunedTemplates, ref prunedGroups);
            }

            if (changed) OmniRecordNormalizer.RebuildExpressionContracts(power);
        }

        diagnostics.Add(new BuildDiagnostic
        {
            Severity = DiagnosticSeverity.Information,
            Code = "MRBCOST002",
            Title = "Homecoming visual pet payloads excluded",
            GroupKey = "scope:cosmetic-dependencies",
            Message = $"Validated {verified.Count} source-proven costume-only powers and removed {prunedTemplates} visual Grant/Revoke templates in {prunedGroups} effect groups; gameplay grants and revokes remain.",
            Provider = provider
        });
        return new Result(verified.Count, prunedTemplates, prunedGroups);
    }

    internal static bool IsCandidate(PackageRecord record) =>
        record.Kind == RecordKind.Power && IsCandidateIdentity(DataKey.Parse(record.Key).Identity);

    internal static bool IsVerifiedCosmeticPower(PackageRecord record)
    {
        if (!IsCandidate(record) || !IsStringProperty(record, "type", "Auto") ||
            !IsEmptyListProperty(record, "activation_effects") ||
            !IsEmptyListProperty(record, "redirect") ||
            !IsEmptyListProperty(record, "planner_state_payloads") ||
            !IsBlankProperty(record, "chain_into_power_name"))
            return false;

        if (record.TryGetProperty("attrib_cache", out var cache) &&
            (cache.Kind != DataValueKind.List || cache.Items.Any(item =>
                !item.StringOrEmpty().Equals("Set_Costume", StringComparison.OrdinalIgnoreCase))))
            return false;

        if (!record.TryGetProperty("effects", out var effects) || effects.Kind != DataValueKind.List ||
            effects.Items.Count == 0)
            return false;

        var templates = 0;
        return effects.Items.All(group => IsCostumeGroup(group, ref templates)) && templates > 0;
    }

    private static bool IsCostumeGroup(DataValue group, ref int templateCount)
    {
        if (group.Kind != DataValueKind.Object) return false;
        var templates = group.FindObjectProperty("templates");
        if (templates is not null && templates.Kind != DataValueKind.List) return false;
        foreach (var template in templates?.Items ?? [])
        {
            if (template.Kind != DataValueKind.Object ||
                template.FindObjectProperty("attribs") is not { Kind: DataValueKind.List } attributes ||
                attributes.Items.Count != 1 ||
                !attributes.Items[0].StringOrEmpty().Equals("Set_Costume", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(template.FindObjectProperty("params")?.FindObjectProperty("type")?.StringOrEmpty(),
                    "Costume", StringComparison.OrdinalIgnoreCase))
                return false;
            templateCount++;
        }

        var children = group.FindObjectProperty("child_effects");
        if (children is not null && children.Kind != DataValueKind.List) return false;
        foreach (var child in children?.Items ?? [])
            if (!IsCostumeGroup(child, ref templateCount)) return false;
        return true;
    }

    private static bool PruneGroups(
        List<DataValue> groups,
        PackageRecord owner,
        string path,
        StagedProviderGraph graph,
        IReadOnlySet<string> verified,
        ProviderId provider,
        List<BuildDiagnostic> diagnostics,
        ref int prunedTemplates,
        ref int prunedGroups)
    {
        var changed = false;
        for (var groupIndex = groups.Count - 1; groupIndex >= 0; groupIndex--)
        {
            var group = groups[groupIndex];
            if (group.Kind != DataValueKind.Object) continue;
            var groupChanged = false;
            var groupPath = $"{path}[{groupIndex}]";
            var templates = group.FindObjectProperty("templates");
            if (templates?.Kind == DataValueKind.List)
            {
                for (var templateIndex = templates.Items.Count - 1; templateIndex >= 0; templateIndex--)
                {
                    var template = templates.Items[templateIndex];
                    var names = template.FindObjectProperty("params")?.FindObjectProperty("power_names");
                    if (names?.Kind != DataValueKind.List) continue;
                    var targets = names.Items.Select(item => item.StringOrEmpty()).ToArray();
                    if (!targets.Any(IsCandidateIdentity)) continue;

                    var attributes = template.FindObjectProperty("attribs");
                    var hasOnlyGrantOrRevoke = attributes?.Kind == DataValueKind.List &&
                        attributes.Items.Count == 1 &&
                        (attributes.Items[0].StringOrEmpty().Equals("Grant_Power", StringComparison.OrdinalIgnoreCase) ||
                         attributes.Items[0].StringOrEmpty().Equals("Revoke_Power", StringComparison.OrdinalIgnoreCase));
                    var allCosmetic = targets.Length > 0 && targets.All(IsCandidateIdentity);
                    var allVerified = allCosmetic && targets.All(target =>
                        graph.TryGet(ToPowerKey(target), out var power) && verified.Contains(power.Key));
                    if (!hasOnlyGrantOrRevoke || !allVerified)
                    {
                        AddError(diagnostics, provider, owner, groupPath,
                            "A cosmetic power link is unresolved, mixed with gameplay, or uses an unsupported effect. Review the exact source group before rebuilding.");
                        continue;
                    }

                    templates.Items.RemoveAt(templateIndex);
                    prunedTemplates++;
                    groupChanged = true;
                }
            }

            var children = group.FindObjectProperty("child_effects");
            if (children?.Kind == DataValueKind.List)
                groupChanged |= PruneGroups(children.Items, owner, $"{groupPath}.child_effects", graph,
                    verified, provider, diagnostics, ref prunedTemplates, ref prunedGroups);

            if (groupChanged && templates?.Kind == DataValueKind.List && templates.Items.Count == 0 &&
                (children is null || children.Kind == DataValueKind.List && children.Items.Count == 0))
            {
                groups.RemoveAt(groupIndex);
                prunedGroups++;
            }
            changed |= groupChanged;
        }

        return changed;
    }

    private static bool IsCandidateIdentity(string identity) =>
        ThugsCostumeIdentity.IsMatch(identity) || OtherCostumeIdentities.Contains(identity);

    private static string ToPowerKey(string name) =>
        DataKey.TryParse(name, out var parsed) && parsed.Kind.Equals("power", StringComparison.OrdinalIgnoreCase)
            ? parsed.Value
            : new DataKey("power", name).Value;

    private static bool IsStringProperty(PackageRecord record, string name, string expected) =>
        record.TryGetProperty(name, out var value) &&
        value.StringOrEmpty().Equals(expected, StringComparison.OrdinalIgnoreCase);

    private static bool IsEmptyListProperty(PackageRecord record, string name) =>
        !record.TryGetProperty(name, out var value) ||
        value.Kind == DataValueKind.Null ||
        value.Kind == DataValueKind.List && value.Items.Count == 0;

    private static bool IsBlankProperty(PackageRecord record, string name) =>
        !record.TryGetProperty(name, out var value) ||
        value.Kind == DataValueKind.Null ||
        string.IsNullOrWhiteSpace(value.StringOrEmpty());

    private static void AddError(
        List<BuildDiagnostic> diagnostics,
        ProviderId provider,
        PackageRecord record,
        string field,
        string message) => diagnostics.Add(new BuildDiagnostic
        {
            Severity = DiagnosticSeverity.Error,
            Code = "MRBCOST001",
            Title = "Reviewed cosmetic dependency changed",
            GroupKey = "scope:cosmetic-dependency-changed",
            Message = $"{record.Key}: {message}",
            Provider = provider,
            RecordKey = record.Key,
            SourcePath = record.SourcePath,
            SourceField = field,
            SuggestedResolution = "Inspect the current Omni source, then update the Builder's exact cosmetic identity rule if its planner meaning changed."
        });
}
