using Mids_Reborn.Core;

namespace Mids_Reborn.UI.Controls;

internal enum IncarnateTierRowKind
{
    TreeHeading,
    TierHeading,
    Power
}

internal sealed record IncarnateTierRow(IncarnateTierRowKind Kind, string Text, IPower? Power = null, int Tier = 0);

/// <summary>
/// Presents Incarnate choices in their crafting progression without changing power identities,
/// package projection order, or the other special-power pickers.
/// </summary>
internal static class IncarnateTierLayout
{
    private sealed record TierSuffix(string Text, int Tier, int Order);
    private sealed record TierMatch(string Tree, int Tier, int Order);
    private sealed record ClassifiedPower(IPower Power, string Tree, int Tier, int Order);

    private static readonly IReadOnlyDictionary<string, TierSuffix[]> SuffixesBySlot =
        new Dictionary<string, TierSuffix[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Alpha"] =
            [
                new("Boost", 1, 0),
                new("Core Boost", 2, 1), new("Radial Boost", 2, 2),
                new("Total Core Revamp", 3, 3), new("Partial Core Revamp", 3, 4),
                new("Partial Radial Revamp", 3, 5), new("Total Radial Revamp", 3, 6),
                new("Core Paragon", 4, 7), new("Radial Paragon", 4, 8)
            ],
            ["Judgement"] =
            [
                new("Judgement", 1, 0),
                new("Core Judgement", 2, 1), new("Radial Judgement", 2, 2),
                new("Total Core Judgement", 3, 3), new("Partial Core Judgement", 3, 4),
                new("Partial Radial Judgement", 3, 5), new("Total Radial Judgement", 3, 6),
                new("Core Final Judgement", 4, 7), new("Radial Final Judgement", 4, 8)
            ],
            ["Interface"] =
            [
                new("Interface", 1, 0),
                new("Core Interface", 2, 1), new("Radial Interface", 2, 2),
                new("Total Core Conversion", 3, 3), new("Partial Core Conversion", 3, 4),
                new("Partial Radial Conversion", 3, 5), new("Total Radial Conversion", 3, 6),
                new("Core Flawless Interface", 4, 7), new("Radial Flawless Interface", 4, 8)
            ],
            ["Lore"] =
            [
                new("Ally", 1, 0),
                new("Core Ally", 2, 1), new("Radial Ally", 2, 2),
                new("Total Core Improved Ally", 3, 3), new("Partial Core Improved Ally", 3, 4),
                new("Partial Radial Improved Ally", 3, 5), new("Total Radial Improved Ally", 3, 6),
                new("Core Superior Ally", 4, 7), new("Radial Superior Ally", 4, 8)
            ],
            ["Destiny"] =
            [
                new("Invocation", 1, 0),
                new("Core Invocation", 2, 1), new("Radial Invocation", 2, 2),
                new("Total Core Invocation", 3, 3), new("Partial Core Invocation", 3, 4),
                new("Partial Radial Invocation", 3, 5), new("Total Radial Invocation", 3, 6),
                new("Core Epiphany", 4, 7), new("Radial Epiphany", 4, 8)
            ],
            ["Hybrid"] =
            [
                new("Genome", 1, 0),
                new("Core Genome", 2, 1), new("Radial Genome", 2, 2),
                new("Total Core Graft", 3, 3), new("Partial Core Graft", 3, 4),
                new("Partial Radial Graft", 3, 5), new("Total Radial Graft", 3, 6),
                new("Core Embodiment", 4, 7), new("Radial Embodiment", 4, 8)
            ]
        };

    private static readonly string[] TierHeadings =
    [
        "", "Tier 1 · Common", "Tier 2 · Uncommon", "Tier 3 · Rare", "Tier 4 · Very Rare"
    ];

    internal static IReadOnlyList<IncarnateTierRow> Build(string? slotName, IReadOnlyList<IPower> powers)
    {
        if (powers.Count == 0)
        {
            return [];
        }

        if (!SuffixesBySlot.TryGetValue(slotName ?? string.Empty, out var suffixes))
        {
            return powers.Select(power => new IncarnateTierRow(IncarnateTierRowKind.Power, power.DisplayName, power)).ToArray();
        }

        var classified = new List<ClassifiedPower>(powers.Count);
        var unclassified = new List<IPower>();
        foreach (var power in powers)
        {
            var match = Match(power.DisplayName, suffixes);
            if (match == null)
            {
                unclassified.Add(power);
            }
            else
            {
                classified.Add(new ClassifiedPower(power, match.Tree, match.Tier, match.Order));
            }
        }

        var rows = new List<IncarnateTierRow>(powers.Count + classified.Count);
        foreach (var tree in classified.GroupBy(item => item.Tree, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            rows.Add(new IncarnateTierRow(IncarnateTierRowKind.TreeHeading, tree.Key));
            foreach (var tier in tree.GroupBy(item => item.Tier).OrderBy(group => group.Key))
            {
                rows.Add(new IncarnateTierRow(IncarnateTierRowKind.TierHeading, TierHeadings[tier.Key], Tier: tier.Key));
                rows.AddRange(tier.OrderBy(item => item.Order)
                    .ThenBy(item => item.Power.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .Select(item => new IncarnateTierRow(IncarnateTierRowKind.Power,
                        item.Power.DisplayName, item.Power, item.Tier)));
            }
        }

        if (unclassified.Count > 0)
        {
            if (classified.Count > 0)
            {
                rows.Add(new IncarnateTierRow(IncarnateTierRowKind.TreeHeading, "Other abilities"));
            }
            rows.AddRange(unclassified.Select(power =>
                new IncarnateTierRow(IncarnateTierRowKind.Power, power.DisplayName, power)));
        }

        return rows;
    }

    private static TierMatch? Match(string displayName, IReadOnlyList<TierSuffix> suffixes)
    {
        TierSuffix? best = null;
        foreach (var suffix in suffixes)
        {
            if (displayName.Length > suffix.Text.Length + 1 &&
                displayName.EndsWith(" " + suffix.Text, StringComparison.OrdinalIgnoreCase) &&
                (best == null || suffix.Text.Length > best.Text.Length))
            {
                best = suffix;
            }
        }

        if (best == null)
        {
            return null;
        }

        var tree = displayName[..^(best.Text.Length + 1)].Trim();
        return tree.Length == 0 ? null : new TierMatch(tree, best.Tier, best.Order);
    }
}
