using System.Security.Cryptography;
using System.Text;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Creates the structural powerset records which the client export omits for
/// flat enhancement payload powers.  These containers are database structure,
/// not planner roots: scope may retain them only with an exact retained power.
/// </summary>
internal static class EnhancementPowerContainerCompiler
{
    private const string BoostGroup = "Boosts";

    public static int Compile(StagedProviderGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);

        var groups = graph.Records
            .Where(record => record.Kind == RecordKind.Power)
            .Select(record => (Record: record, Powerset: ReadOwningPowerset(record)))
            .Where(item => item.Powerset.StartsWith($"{BoostGroup}.", StringComparison.OrdinalIgnoreCase))
            .GroupBy(item => item.Powerset, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var created = 0;

        foreach (var group in groups)
        {
            var key = new DataKey("powerset", group.Key).Value;
            if (graph.Contains(key))
            {
                continue;
            }

            var members = group
                .Select(item => item.Record)
                .OrderBy(record => record.Key, DataKeyComparer.Instance)
                .ToArray();
            var setName = group.Key.Split('.', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? group.Key;
            var record = new PackageRecord
            {
                Key = key,
                Kind = RecordKind.Powerset,
                InternalName = group.Key,
                DisplayName = Humanize(setName),
                Visibility = RecordVisibility.HiddenDependency,
                Playable = false,
                Reachable = false,
                PlannerOnly = false,
                SourcePath = $"builder://structural-powersets/{group.Key}",
                SourceHash = ComputeSourceHash(group.Key, members),
                Properties =
                [
                    Property("name", DataValue.From(setName)),
                    Property("display_name", DataValue.From(Humanize(setName))),
                    Property("display_fullname", DataValue.From(group.Key)),
                    Property("display_help", DataValue.From("Enhancement mechanics supplied by the provider export.")),
                    Property("display_short_help", DataValue.From("Enhancement mechanics.")),
                    Property("available_level", DataValue.From(0L)),
                    Property("icon", DataValue.From(string.Empty)),
                    Property("requires", DataValue.From(string.Empty)),
                    Property("archetypes", DataValue.FromList([])),
                    Property("power_names", DataValue.FromList(members.Select(member =>
                        DataValue.From(DataKey.Parse(member.Key).Identity)))),
                    Property("power_category", DataValue.From(BoostGroup)),
                    Property("powers", DataValue.FromList([])),
                    Property("derived_structural_container", DataValue.From(true))
                ]
            };

            if (graph.AddRecord(record) == AddRecordOutcome.Imported)
            {
                created++;
            }
        }

        return created;
    }

    private static string ReadOwningPowerset(PackageRecord record)
    {
        if (record.TryGetProperty("powerset", out var powerset) &&
            !string.IsNullOrWhiteSpace(powerset.StringOrEmpty()))
        {
            return powerset.StringOrEmpty().Trim();
        }

        var identity = DataKey.Parse(record.Key).Identity;
        var parts = identity.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 ? string.Join('.', parts.Take(parts.Length - 1)) : string.Empty;
    }

    private static string ComputeSourceHash(string powerset, IEnumerable<PackageRecord> members)
    {
        var input = string.Join('\n', new[] { powerset }.Concat(members.Select(member =>
            $"{member.Key}|{member.SourceHash}")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();
    }

    private static string Humanize(string value) => value.Replace('_', ' ').Trim();

    private static DataProperty Property(string name, DataValue value) => new() { Name = name, Value = value };
}
