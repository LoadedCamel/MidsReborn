using System.Text.RegularExpressions;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Compiles the provider's raw enhancement records into the stable Mids enhancement model.
/// Runtime code must consume this section and must not reinterpret Omni JSON.
/// </summary>
internal static partial class EnhancementCatalogCompiler
{
    private const string TaxonomyReference = "mids://enhancement-taxonomy/v1";

    private static readonly string[] SetTypeOrder =
    [
        "Untyped", "Melee Damage", "Ranged Damage", "Ranged AoE Damage", "Melee AoE Damage",
        "Sniper Attacks", "Pet Damage", "Defense Sets", "Resist Damage", "Healing", "Holds",
        "Stuns", "Immobilize", "Slow Movement", "Sleep", "Fear", "Confuse", "Flight", "Leaping",
        "Running", "Teleport", "Defense Debuff", "Endurance Modification", "Knockback",
        "Threat Duration", "To Hit Buff", "To Hit Debuff", "Recharge Intensive Pets",
        "Universal Travel", "Accurate Healing", "Accurate Defense Debuff", "Accurate To-Hit Debuff",
        "Soldiers of Arachnos Archetype Sets", "Blaster Archetype Sets", "Brute Archetype Sets",
        "Controller Archetype Sets", "Corruptor Archetype Sets", "Defender Archetype Sets",
        "Dominator Archetype Sets", "Kheldian Archetype Sets", "Mastermind Archetype Sets",
        "Scrapper Archetype Sets", "Stalker Archetype Sets", "Tanker Archetype Sets",
        "Universal Damage", "Sentinel Archetype Sets",
        "Guardian Archetype Sets", "Primalist Archetype Sets", "Universal Control Duration Sets",
        "Universal Debuff", "Rest Buff", "Rez Sets"
    ];

    private static readonly Dictionary<string, string> SetTypeAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Universal Damage Sets"] = "Universal Damage",
        ["Leaping & Sprints"] = "Leaping",
        ["Running & Sprints"] = "Running",
        ["Accurate To Hit Debuff"] = "Accurate To-Hit Debuff",
        ["Hold"] = "Holds",
        ["Stun"] = "Stuns",
        ["Defense"] = "Defense Sets",
        ["Resist"] = "Resist Damage",
        ["Slow"] = "Slow Movement",
        ["Threat"] = "Threat Duration",
        ["Melee"] = "Melee Damage",
        ["Ranged"] = "Ranged Damage",
        ["Melee AoE"] = "Melee AoE Damage",
        ["Ranged AoE"] = "Ranged AoE Damage",
        ["Targeted AoE Damage"] = "Ranged AoE Damage",
        ["PBAoE Damage"] = "Melee AoE Damage",
        ["Taunt"] = "Threat Duration",
        ["Sniper"] = "Sniper Attacks"
    };

    private static readonly (string Name, string DisplayName, string ShortName, EnhancementAttribute Attribute, string[] Aliases)[] ClassDefinitions =
    [
        ("Accuracy_Boost", "Accuracy", "Acc", EnhancementAttribute.Accuracy, ["Enhance Accuracy"]),
        ("Interrupt_Boost", "Activation Decrease", "ActRdx", EnhancementAttribute.Interrupt, ["Reduce Interrupt Time", "Enhance Interrupt Time"]),
        ("Confuse_Boost", "Confuse Duration", "Conf", EnhancementAttribute.Mez, ["Enhance Confuse"]),
        ("Damage_Boost", "Damage Increase", "Dmg", EnhancementAttribute.Damage, ["Enhance Damage"]),
        ("Buff_Defense_Boost", "Defense Buff", "DefBuff", EnhancementAttribute.Defense, ["Enhance Defense"]),
        ("Debuff_Defense_Boost", "Defense Debuff", "DefDeb", EnhancementAttribute.Defense, ["Enhance Defense Debuff", "Enhance Defense Debuffs"]),
        ("Recovery_Boost", "Endurance Modification", "EndMod", EnhancementAttribute.Endurance, ["Enhance Endurance Modification"]),
        ("EnduranceDiscount_Boost", "Endurance Reduction", "EndRdx", EnhancementAttribute.EnduranceDiscount, ["Reduce Endurance Cost", "Enhance Endurance Discount"]),
        ("Fear_Boost", "Fear Duration", "Fear", EnhancementAttribute.Mez, ["Enhance Fear"]),
        ("SpeedFlying_Boost", "Flight Speed", "Flight", EnhancementAttribute.SpeedFlying, ["Enhance Flying Speed", "Enhance Fly Speed"]),
        ("Heal_Boost", "Healing", "Heal", EnhancementAttribute.Heal, ["Enhance Heal"]),
        ("Hold_Boost", "Hold Duration", "Hold", EnhancementAttribute.Mez, ["Enhance Hold"]),
        ("Immobilized_Boost", "Immobilisation Duration", "Immob", EnhancementAttribute.Mez, ["Enhance Immobilization", "Enhance Immobilize"]),
        ("Intangible_Boost", "Intangibility Duration", "Intan", EnhancementAttribute.Mez, ["Enhance Intangible", "Enhance Intangibility"]),
        ("Jump_Boost", "Jumping", "Jump", EnhancementAttribute.SpeedJumping, ["Enhance Jump"]),
        ("Knockback_Boost", "Knockback Distance", "KBDist", EnhancementAttribute.Mez, ["Enhance Knockback"]),
        ("Range_Boost", "Range", "Range", EnhancementAttribute.Range, ["Enhance Range"]),
        ("Recharge_Boost", "Recharge Reduction", "RechRdx", EnhancementAttribute.RechargeTime, ["Enhance Recharge Speed"]),
        ("Res_Damage_Boost", "Resist Damage", "ResDam", EnhancementAttribute.Resistance, ["Enhance Damage Resistance"]),
        ("SpeedRunning_Boost", "Run Speed", "Run", EnhancementAttribute.SpeedRunning, ["Enhance Run Speed", "Enhance Running Speed"]),
        ("Sleep_Boost", "Sleep Duration", "Sleep", EnhancementAttribute.Mez, ["Enhance Sleep"]),
        ("Slow_Boost", "Slow", "Slow", EnhancementAttribute.Slow, ["Enhance Slow Movement", "Enhance Slow"]),
        ("Stunned_Boost", "Disorient Duration", "Dsrnt", EnhancementAttribute.Mez, ["Enhance Disorient", "Enhance Stun"]),
        ("Taunt_Boost", "Taunt Duration", "Taunt", EnhancementAttribute.Mez, ["Enhance Threat Duration", "Enhance Taunt"]),
        ("Buff_ToHit_Boost", "To Hit Buff", "ToHit", EnhancementAttribute.ToHit, ["Enhance ToHit Buffs"]),
        ("Debuff_ToHit_Boost", "To Hit Debuff", "ToHitDeb", EnhancementAttribute.ToHit, ["Enhance ToHit Debuffs"]),
        ("Incarnate_Alpha_Boost", "Alpha Incarnate", "AlphInc", EnhancementAttribute.None, ["Alpha Incarnate"]),
        ("Incarnate_Destiny_Boost", "Destiny Incarnate", "DstnyInc", EnhancementAttribute.None, ["Destiny Incarnate"]),
        ("Incarnate_Hybrid_Boost", "Hybrid Incarnate", "HybrdInc", EnhancementAttribute.None, ["Hybrid Incarnate"]),
        ("Incarnate_Interface_Boost", "Interface Incarnate", "IntrfInc", EnhancementAttribute.None, ["Interface Incarnate"]),
        ("Incarnate_Judgement_Boost", "Judgement Incarnate", "JgmntInc", EnhancementAttribute.None, ["Judgement Incarnate"]),
        ("Incarnate_Lore_Boost", "Lore Incarnate", "LoreInc", EnhancementAttribute.None, ["Lore Incarnate"]),
        ("Rest_Boost", "Rest Buff", "Rest", EnhancementAttribute.None, ["Enhance Rest"]),
        ("Rez_Boost", "Resurrection Buff", "Rez", EnhancementAttribute.None, ["Enhance Rez"])
    ];

    private static readonly Dictionary<string, (EnhancementAttribute Attribute, int SubAttribute)> TagMap =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["accuracy"] = (EnhancementAttribute.Accuracy, -1),
            ["damage"] = (EnhancementAttribute.Damage, -1),
            ["defense"] = (EnhancementAttribute.Defense, -1),
            ["endurancediscount"] = (EnhancementAttribute.EnduranceDiscount, -1),
            ["endurance"] = (EnhancementAttribute.Endurance, -1),
            ["recovery"] = (EnhancementAttribute.Recovery, -1),
            ["fly"] = (EnhancementAttribute.SpeedFlying, -1),
            ["heal"] = (EnhancementAttribute.Heal, -1),
            ["hitpoints"] = (EnhancementAttribute.HitPoints, -1),
            ["regeneration"] = (EnhancementAttribute.Regeneration, -1),
            ["absorb"] = (EnhancementAttribute.Absorb, -1),
            ["interrupt"] = (EnhancementAttribute.Interrupt, -1),
            ["jump"] = (EnhancementAttribute.SpeedJumping, -1),
            ["range"] = (EnhancementAttribute.Range, -1),
            ["rechargetime"] = (EnhancementAttribute.RechargeTime, -1),
            ["resistance"] = (EnhancementAttribute.Resistance, -1),
            ["running"] = (EnhancementAttribute.SpeedRunning, -1),
            ["tohit"] = (EnhancementAttribute.ToHit, -1),
            ["slow"] = (EnhancementAttribute.Slow, -1),
            ["confuse"] = (EnhancementAttribute.Mez, 1),
            ["fear"] = (EnhancementAttribute.Mez, 12),
            ["hold"] = (EnhancementAttribute.Mez, 2),
            ["immobilize"] = (EnhancementAttribute.Mez, 3),
            ["intangible"] = (EnhancementAttribute.Mez, 19),
            ["knockback"] = (EnhancementAttribute.Mez, 4),
            ["knockup"] = (EnhancementAttribute.Mez, 5),
            ["sleep"] = (EnhancementAttribute.Mez, 9),
            ["stun"] = (EnhancementAttribute.Mez, 10),
            ["taunt"] = (EnhancementAttribute.Mez, 11)
        };

    public static EnhancementCatalogSection Compile(
        StagedProviderGraph graph,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        ValidateTaxonomyIdentity();
        var records = graph.Records.ToDictionary(record => record.Key, DataKeyComparer.Instance);
        RemoveStructuredTestEnhancements(graph, records, provider, diagnostics);
        records = graph.Records.ToDictionary(record => record.Key, DataKeyComparer.Instance);

        var section = new EnhancementCatalogSection();
        var tagTemplateContradictions = new List<string>();
        section.Classes.AddRange(CreateClasses());
        section.SetTypes.AddRange(CreateSetTypes());

        var setRecords = records.Values.Where(record => record.Kind == RecordKind.EnhancementSet)
            .OrderBy(record => record.Key, DataKeyComparer.Instance).ToArray();
        var setByName = setRecords.ToDictionary(record => record.InternalName, StringComparer.OrdinalIgnoreCase);
        var setContracts = setRecords.Select(record => CompileSet(record, records, provider, diagnostics)).ToArray();
        section.Sets.AddRange(setContracts);

        var enhancementRecords = records.Values.Where(record => record.Kind == RecordKind.Enhancement)
            .OrderBy(record => record.Key, DataKeyComparer.Instance).ToArray();
        var classicGroups = enhancementRecords
            .Where(IsClassicEnhancement)
            .GroupBy(ClassicIdentity, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var classicSourceKeys = classicGroups.SelectMany(group => group.Select(record => record.Key)).ToHashSet(DataKeyComparer.Instance);
        foreach (var group in classicGroups)
        {
            var canonical = group.FirstOrDefault(record => EnhancementName(record).StartsWith("Magic_", StringComparison.OrdinalIgnoreCase))
                            ?? group.OrderBy(record => record.Key, DataKeyComparer.Instance).First();
            var compiledVariants = group
                .Select(record => CompileEnhancement(record, records, setByName, provider, diagnostics, tagTemplateContradictions))
                .ToArray();
            var compiled = compiledVariants.Single(item => DataKeyComparer.Instance.Equals(item.Key, canonical.Key));
            ValidateClassicVariantSemantics(group.Key, compiledVariants);
            compiled.Uid = $"Magic_{group.Key}";
            compiled.Aliases = group.Select(EnhancementName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            ApplyClassicLogicalDefinition(compiled, group.Key);
            section.Enhancements.Add(compiled);
            section.ClassicVariantGroups.Add(new ClassicEnhancementVariantGroup
            {
                CanonicalEnhancementKey = canonical.Key,
                SourceEnhancementKeys = group.Select(record => record.Key).ToList(),
                SourceNames = group.Select(EnhancementName).ToList(),
                Provenance = Provenance(canonical, "Classic Mids enhancement identity folded from provider origin variants.")
            });
        }

        foreach (var record in enhancementRecords.Where(record => !classicSourceKeys.Contains(record.Key)))
            section.Enhancements.Add(CompileEnhancement(record, records, setByName, provider, diagnostics, tagTemplateContradictions));

        if (tagTemplateContradictions.Count > 0)
        {
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Warning,
                Code = "MRBENH001",
                Title = "Boost tag/template attributes disagree",
                GroupKey = "MRBENH001",
                Provider = provider,
                Message = $"{tagTemplateContradictions.Count:N0} enhancement Boost effect(s) have a semantic tag that disagrees with the exported template attribute. " +
                          $"The builder used the semantic tag, as required by Mids enhancement behavior. Examples: {string.Join("; ", tagTemplateContradictions.Take(10))}",
                Impact = DiagnosticImpactKind.UnresolvedSourceAssociation,
                PlayableReachable = true
            });
        }

        var represented = section.Enhancements.Select(item => item.Key)
            .Concat(section.ClassicVariantGroups.SelectMany(group => group.SourceEnhancementKeys))
            .ToHashSet(DataKeyComparer.Instance);
        foreach (var set in section.Sets)
            set.MemberKeys.RemoveAll(key => !represented.Contains(key));

        section.Canonicalize();
        return section;
    }

    private static void ApplyClassicLogicalDefinition(EnhancementContract enhancement, string identity)
    {
        if (!MidsEnhancementTaxonomy.Current.ClassicLogicalEnhancements.TryGetValue(identity, out var presentation))
            throw new InvalidDataException($"Classic enhancement identity '{identity}' is not defined by mids-enhancement-taxonomy-v1.");

        enhancement.Name = presentation[0];
        enhancement.ShortName = presentation[1];
        enhancement.Description = presentation[0];
        enhancement.Icon = presentation[2];
        enhancement.Kind = EnhancementRuntimeKind.Normal;
        enhancement.Provenance = TaxonomyProvenance(
            "Logical TO/DO/SO presentation is defined by the versioned Mids taxonomy; provider identities and calculation effects remain source-backed.");
    }

    private static void ValidateClassicVariantSemantics(
        string identity,
        IReadOnlyList<EnhancementContract> variants)
    {
        if (variants.Count == 0)
            throw new InvalidDataException($"Classic enhancement identity '{identity}' has no retained provider variants.");

        // TO, DO, and SO deliberately carry different source strength multipliers.  The
        // fold is valid when every tier describes the same attribute/schedule semantics
        // and all origin variants inside a tier carry the same complete calculation.
        var expected = ClassicCalculationSignature(variants[0], includeMultiplier: false);
        foreach (var variant in variants.Skip(1))
        {
            if (!string.Equals(expected, ClassicCalculationSignature(variant, includeMultiplier: false), StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Classic enhancement identity '{identity}' cannot be folded because provider variant '{variant.Key}' has different calculation semantics.");
            }
        }

        foreach (var tier in variants.GroupBy(ClassicTier, StringComparer.OrdinalIgnoreCase))
        {
            var tierExpected = ClassicCalculationSignature(tier.First(), includeMultiplier: true);
            foreach (var variant in tier.Skip(1))
            {
                if (!string.Equals(tierExpected, ClassicCalculationSignature(variant, includeMultiplier: true), StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"Classic enhancement identity '{identity}' cannot be folded because provider variant '{variant.Key}' disagrees with its {tier.Key} tier.");
                }
            }
        }
    }

    private static string ClassicCalculationSignature(EnhancementContract enhancement, bool includeMultiplier)
    {
        var classes = string.Join(",", enhancement.ClassKeys.OrderBy(value => value, DataKeyComparer.Instance));
        var effects = string.Join(";", enhancement.Effects
            .OrderBy(effect => effect.Attribute)
            .ThenBy(effect => effect.SubAttribute)
            .ThenBy(effect => effect.Schedule)
            .ThenBy(effect => effect.Multiplier)
            .Select(effect => includeMultiplier
                ? $"{effect.Attribute}:{effect.SubAttribute}:{effect.Schedule}:{effect.Multiplier:R}:{effect.BuffMode}"
                : $"{effect.Attribute}:{effect.SubAttribute}:{effect.Schedule}:{effect.BuffMode}"));
        return $"{classes}|{enhancement.BuffMode}|{effects}";
    }

    private static string ClassicTier(EnhancementContract enhancement)
    {
        var key = enhancement.Key;
        if (key.Contains(":to:", StringComparison.OrdinalIgnoreCase)) return "TO";
        if (key.Contains(":do:", StringComparison.OrdinalIgnoreCase)) return "DO";
        if (key.Contains(":so:", StringComparison.OrdinalIgnoreCase)) return "SO";
        return "Unknown";
    }

    private static void ValidateTaxonomyIdentity()
    {
        var taxonomy = MidsEnhancementTaxonomy.Current;
        if (!taxonomy.CanonicalEnhancementClasses.SequenceEqual(ClassDefinitions.Select(item => item.Name), StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("The compiled enhancement-class definitions do not match mids-enhancement-taxonomy-v1.");
        if (!taxonomy.CanonicalSetTypes.SequenceEqual(SetTypeOrder, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException("The compiled enhancement-set taxonomy does not match mids-enhancement-taxonomy-v1.");
    }

    private static IEnumerable<EnhancementClassContract> CreateClasses() => ClassDefinitions.Select((definition, index) =>
        new EnhancementClassContract
        {
            Key = $"enhancement-class:{definition.Name}",
            InternalName = definition.Name,
            DisplayName = definition.DisplayName,
            ShortName = definition.ShortName,
            Description = definition.DisplayName,
            Order = index,
            Aliases = definition.Aliases.ToList(),
            Attributes = definition.Attribute == EnhancementAttribute.None ? [] : [definition.Attribute],
            Provenance = TaxonomyProvenance("Stable class order, labels, and aliases defined by mids-enhancement-taxonomy-v1.")
        });

    private static IEnumerable<EnhancementSetTypeContract> CreateSetTypes() => SetTypeOrder.Select((name, index) =>
        new EnhancementSetTypeContract
        {
            Key = $"enhancement-set-type:{Slug(name)}",
            Name = name,
            ShortName = new string(name.Where(char.IsLetterOrDigit).ToArray()),
            Description = name,
            Order = index,
            Aliases = SetTypeAliases.Where(pair => pair.Value.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(pair => pair.Key).ToList(),
            Provenance = TaxonomyProvenance("Stable set taxonomy defined by mids-enhancement-taxonomy-v1.")
        });

    private static EnhancementContract CompileEnhancement(
        PackageRecord record,
        IReadOnlyDictionary<string, PackageRecord> records,
        IReadOnlyDictionary<string, PackageRecord> sets,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics,
        ICollection<string> tagTemplateContradictions)
    {
        var type = Property(record, "enhancement_type");
        var setName = ObjectString(record, "enhancement_set", "name");
        sets.TryGetValue(setName, out var setRecord);
        var boostKey = record.References.FirstOrDefault(reference => reference.Relation.Equals("enhancement-power", StringComparison.OrdinalIgnoreCase))?.TargetKey
                       ?? PowerKey(Property(record, "power_full_name"));
        records.TryGetValue(boostKey, out var boostRecord);
        var compiledEffects = CompileEffects(record, boostRecord, provider, diagnostics, tagTemplateContradictions);
        var effects = compiledEffects.Select(item => item.Effect).ToList();
        var classKeys = CompileClassKeys(record, effects, provider, diagnostics);
        var slotRequires = Property(record, "slot_requires");
        var (levelMin, levelMax) = CompileLevels(record, setRecord, type, diagnostics, provider);
        var mutex = CompileMutex(record, provider, diagnostics);
        var unique = TryBoolProperty(record, "mids_unique_override", out var uniqueOverride)
            ? uniqueOverride
            : mutex != EnhancementMutexKind.None ||
              (boostRecord != null && Property(boostRecord, "display_help").Contains("UNIQUE --", StringComparison.OrdinalIgnoreCase)) ||
              MidsEnhancementTaxonomy.Current.UniqueEnhancements.Contains(EnhancementName(record)) ||
              IsTaxonomyUniqueFamilyMember(record, setRecord);
        var isAttuned = BoolProperty(record, "attuned");
        var isSuperior = BoolProperty(record, "superior_attuned") || EnhancementName(record).StartsWith("Superior_", StringComparison.OrdinalIgnoreCase);
        var kind = type.ToUpperInvariant() switch
        {
            "IO" => EnhancementRuntimeKind.Invention,
            "IOSET" => EnhancementRuntimeKind.Set,
            "TO" or "DO" or "SO" => EnhancementRuntimeKind.Normal,
            _ => EnhancementRuntimeKind.SpecialOrigin
        };
        var recipe = record.References.FirstOrDefault(reference => reference.Relation.Equals("enhancement-recipe", StringComparison.OrdinalIgnoreCase))?.TargetKey ?? string.Empty;
        var buffMode = classKeys.Any(key => key.Contains("Debuff_", StringComparison.OrdinalIgnoreCase))
            ? EnhancementBuffMode.DebuffOnly
            : classKeys.Any(key => key.Contains("Buff_", StringComparison.OrdinalIgnoreCase))
                ? EnhancementBuffMode.BuffOnly
                : EnhancementBuffMode.Any;
        foreach (var (effect, boostModAllowed) in compiledEffects)
            effect.BuffMode = ResolveEffectBuffMode(boostModAllowed, buffMode, effect.Attribute);

        return new EnhancementContract
        {
            Key = record.Key,
            Uid = EnhancementName(record),
            Name = record.DisplayName,
            ShortName = record.DisplayName,
            Description = record.DisplayName,
            Icon = Property(record, "icon"),
            Kind = kind,
            SpecialSubtypeCode = kind == EnhancementRuntimeKind.SpecialOrigin ? type : string.Empty,
            ClassKeys = classKeys,
            SetKey = setRecord?.Key ?? string.Empty,
            BoostPowerKey = boostKey,
            EffectPowerKeys = string.IsNullOrWhiteSpace(boostKey) ? [] : [boostKey],
            RecipeKey = recipe,
            RecipeName = ObjectString(record, "recipe", "name"),
            LevelMin = levelMin,
            LevelMax = levelMax,
            Unique = unique,
            Mutex = mutex,
            BuffMode = buffMode,
            IsProc = IsProc(boostRecord),
            Superior = isSuperior,
            Attuned = isAttuned,
            SlotRequires = slotRequires,
            SlotRequirement = CloneCondition(record.Requirements.FirstOrDefault(requirement =>
                requirement.Context.Equals("slot_requires", StringComparison.OrdinalIgnoreCase))),
            Effects = effects,
            Provenance = Provenance(record, "Compiled by the builder-owned enhancement compiler.")
        };
    }

    private static EnhancementSetContract CompileSet(
        PackageRecord record,
        IReadOnlyDictionary<string, PackageRecord> records,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var rawType = Property(record, "group_name");
        var canonicalType = CanonicalSetType(rawType);
        if (!SetTypeOrder.Contains(canonicalType, StringComparer.OrdinalIgnoreCase))
            AddDiagnostic(diagnostics, provider, record, DiagnosticSeverity.Error, "MRBENH004",
                $"Enhancement set '{record.InternalName}' uses unknown set type '{rawType}'.", "Unknown enhancement set type");

        var memberKeys = new List<string>();
        foreach (var propertyName in new[] { "enhancements", "attuned_enhancements", "superior_attuned_enhancements" })
        {
            if (!record.TryGetProperty(propertyName, out var members)) continue;
            memberKeys.AddRange(members.EnumerateObjects().Select(item => EnhancementKey(item.FindObjectProperty("canonical_id")?.StringOrEmpty() ?? string.Empty)));
        }
        memberKeys = memberKeys.Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(DataKeyComparer.Instance).ToList();

        var contract = new EnhancementSetContract
        {
            Key = record.Key,
            Uid = record.InternalName,
            DisplayName = record.DisplayName,
            ShortName = record.DisplayName,
            Description = record.DisplayName,
            Icon = Property(record, "icon"),
            SetTypeKey = $"enhancement-set-type:{Slug(canonicalType)}",
            LevelMin = Math.Max(0, IntProperty(record, "min_level", 1) - 1),
            LevelMax = Math.Max(0, IntProperty(record, "max_level", 50) - 1),
            MemberKeys = memberKeys,
            Provenance = Provenance(record, "Compiled enhancement set and exact member identities.")
        };
        if (record.TryGetProperty("bonuses", out var bonuses))
        {
            foreach (var bonus in bonuses.EnumerateObjects())
            {
                var powerKeys = new List<string>();
                powerKeys.AddRange((bonus.FindObjectProperty("auto_powers") ?? DataValue.Null()).EnumerateStrings().Select(PowerKey));
                var bonusPower = bonus.FindObjectProperty("bonus_power")?.StringOrEmpty() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(bonusPower)) powerKeys.Add(PowerKey(bonusPower));
                powerKeys = powerKeys.Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(DataKeyComparer.Instance).ToList();
                var requires = bonus.FindObjectProperty("requires")?.StringOrEmpty() ?? string.Empty;
                var pvMode = CompilePvMode(record, requires, provider, diagnostics);
                var targetNames = BoostSlottedRegex().Matches(requires)
                    .Where(IsPositiveMemberRequirement)
                    .Select(match => match.Groups[1].Value)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (targetNames.Length == 0)
                {
                    contract.Bonuses.Add(new EnhancementSetBonusContract
                    {
                        Slotted = bonus.FindObjectProperty("minimum_boosts")?.IntegerOrDefault() ?? 0,
                        Special = -1,
                        PvMode = pvMode,
                        DisplayText = bonus.FindObjectProperty("display_name")?.StringOrEmpty() ?? string.Empty,
                        PowerKeys = powerKeys,
                        RawRequirement = requires,
                        Provenance = Provenance(record, "Standard set bonus compiled from minimum_boosts.", "bonuses")
                    });
                }
                else
                {
                    foreach (var targetName in targetNames)
                    {
                        var targetKey = memberKeys.FirstOrDefault(key => records.TryGetValue(key, out var member) &&
                            EnhancementName(member).Equals(targetName, StringComparison.OrdinalIgnoreCase));
                        if (string.IsNullOrWhiteSpace(targetKey))
                            AddDiagnostic(diagnostics, provider, record, DiagnosticSeverity.Error, "MRBENH007",
                                $"Enhancement set '{record.InternalName}' special bonus targets missing member '{targetName}'.", "Broken member-specific set bonus");
                        else
                            contract.SpecialBonuses.Add(new EnhancementSetBonusContract
                            {
                                Slotted = 0,
                                Special = memberKeys.FindIndex(key => DataKeyComparer.Instance.Equals(key, targetKey)),
                                PvMode = pvMode,
                                DisplayText = bonus.FindObjectProperty("display_name")?.StringOrEmpty() ?? string.Empty,
                                PowerKeys = powerKeys,
                                TargetMemberKey = targetKey,
                                RawRequirement = requires,
                                Provenance = Provenance(record, "Member-specific set bonus preserves Mids' Slotted=0 marker.", "bonuses.requires")
                            });
                    }
                }
                foreach (var powerKey in powerKeys.Where(key => !records.ContainsKey(key)))
                    AddDiagnostic(diagnostics, provider, record, DiagnosticSeverity.Error, "MRBENH006",
                        $"Enhancement set '{record.InternalName}' references missing Set Bonus power '{powerKey}'.", "Missing Set Bonus power");
            }
        }
        return contract;
    }

    private static List<(EnhancementEffectContract Effect, string BoostModAllowed)> CompileEffects(
        PackageRecord enhancement,
        PackageRecord? boost,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics,
        ICollection<string> tagTemplateContradictions)
    {
        var output = new List<(EnhancementEffectContract Effect, string BoostModAllowed)>();
        if (boost == null || !boost.TryGetProperty("effects", out var effectGroups))
        {
            AddDiagnostic(diagnostics, provider, enhancement, DiagnosticSeverity.Error, "MRBENH005",
                $"Enhancement '{EnhancementName(enhancement)}' has no retained Boost power/effects.", "Missing Boost power");
            return output;
        }
        foreach (var group in effectGroups.EnumerateObjects())
        {
            var templates = (group.FindObjectProperty("templates") ?? DataValue.Null()).EnumerateObjects().ToArray();
            var templateAttributes = templates
                .SelectMany(template => (template.FindObjectProperty("attribs") ?? DataValue.Null()).EnumerateStrings())
                .ToArray();
            var hasTypedTemplateSemantics = templates.Any(HasTypedTemplateSemantics);
            var strengthTemplates = templates.Where(IsEnhancementStrengthTemplate).ToArray();

            if (strengthTemplates.Length > 0)
            {
                foreach (var template in strengthTemplates)
                {
                    var scale = template.FindObjectProperty("scale")?.NumberOrDefault(1d) ?? 1d;
                    var attributes = (template.FindObjectProperty("attribs") ?? DataValue.Null()).EnumerateStrings().ToArray();
                    foreach (var item in CompileTemplateMappings(template, enhancement, attributes).Distinct())
                    {
                        output.Add((new EnhancementEffectContract
                        {
                            Attribute = item.Attribute,
                            SubAttribute = item.SubAttribute,
                            Schedule = Schedule(item.Attribute, item.SubAttribute),
                            Multiplier = scale == 0d ? 1d : scale,
                            SourceTag = item.SourceAttribute,
                            Provenance = Provenance(
                                boost,
                                "Enhancement strength compiled from the provider attrib-mod template used by the game server.",
                                "effects.templates")
                        }, template.FindObjectProperty("boost_mod_allowed")?.StringOrEmpty() ?? string.Empty));
                    }
                }

                continue;
            }

            // Older/minimal provider fixtures do not carry aspect/Boost flag semantics. Retain
            // their tag translation as a compatibility fallback. A fully typed Current/Absolute
            // template is a proc or other payload and must not become a local slot-strength effect.
            if (hasTypedTemplateSemantics)
                continue;

            var known = (group.FindObjectProperty("tags") ?? DataValue.Null()).EnumerateStrings()
                .SelectMany(tag => ExpandTag(tag, enhancement, templateAttributes).Select(mapping => (Tag: tag, Mapping: mapping)))
                .ToArray();
            foreach (var item in known.GroupBy(item => item.Mapping).Select(grouping => grouping.First()))
            {
                var scale = templates.Select(template => template.FindObjectProperty("scale")?.NumberOrDefault(1d) ?? 1d)
                    .FirstOrDefault(1d);
                var templateAttribute = templateAttributes.FirstOrDefault() ?? string.Empty;
                var templateSemantic = TemplateAttribute(templateAttributes);
                if (templateSemantic != EnhancementAttribute.None && templateSemantic != item.Mapping.Attribute)
                    tagTemplateContradictions.Add($"{EnhancementName(enhancement)} ({item.Tag} vs {templateAttribute})");
                output.Add((new EnhancementEffectContract
                {
                    Attribute = item.Mapping.Attribute,
                    SubAttribute = item.Mapping.SubAttribute,
                    Schedule = Schedule(item.Mapping.Attribute, item.Mapping.SubAttribute),
                    Multiplier = scale == 0d ? 1d : scale,
                    SourceTag = item.Tag,
                    Provenance = Provenance(boost, "Enhancement attribute compiled from the legacy Omni effect tag fallback.", "effects.tags")
                }, string.Empty));
            }
        }
        var hasUnclassifiedSemanticTag = effectGroups.EnumerateObjects()
            .Where(group => !(group.FindObjectProperty("templates") ?? DataValue.Null()).EnumerateObjects()
                .Any(HasTypedTemplateSemantics))
            .SelectMany(group => (group.FindObjectProperty("tags") ?? DataValue.Null()).EnumerateStrings())
            .Any(tag => !IsKnownPayloadTag(tag));
        if (output.Count == 0 && hasUnclassifiedSemanticTag)
            AddDiagnostic(diagnostics, provider, enhancement, DiagnosticSeverity.Error, "MRBENH002",
                $"Enhancement '{EnhancementName(enhancement)}' has no recognized enhancement-strength tag.", "Unclassified enhancement effects");
        return output;
    }

    private static EnhancementBuffMode ResolveEffectBuffMode(
        string boostModAllowed,
        EnhancementBuffMode fallback,
        EnhancementAttribute attribute)
    {
        var label = NormalizeTag(boostModAllowed);
        // Generic older Boost labels do not identify the affected sign. Use the
        // enhancement class only for sign-sensitive attributes. Accuracy and
        // power timing/cost strengths apply to the host power itself even when
        // another row on the same enhancement strengthens a debuff.
        if (label is "" or "scienceboost")
            return attribute is EnhancementAttribute.Accuracy or EnhancementAttribute.EnduranceDiscount or
                EnhancementAttribute.RechargeTime or EnhancementAttribute.Range or EnhancementAttribute.Interrupt
                ? EnhancementBuffMode.Any
                : fallback;
        if (label.Contains("debuff", StringComparison.Ordinal)) return EnhancementBuffMode.DebuffOnly;
        if (label.Contains("buff", StringComparison.Ordinal) ||
            label is "enhancedefense" or "enhancedamageresistance")
            return EnhancementBuffMode.BuffOnly;
        return EnhancementBuffMode.Any;
    }

    private static bool HasTypedTemplateSemantics(DataValue template) =>
        template.FindObjectProperty("aspect") is { Kind: DataValueKind.String } ||
        template.FindObjectProperty("flags") is { Kind: DataValueKind.List };

    private static bool IsEnhancementStrengthTemplate(DataValue template)
    {
        if (!string.Equals(
                template.FindObjectProperty("aspect")?.StringOrEmpty(),
                "Strength",
                StringComparison.OrdinalIgnoreCase))
            return false;

        return (template.FindObjectProperty("flags") ?? DataValue.Null()).EnumerateStrings()
            .Any(flag => NormalizeTag(flag).StartsWith("boost11", StringComparison.OrdinalIgnoreCase) ||
                         NormalizeTag(flag).Equals("boost", StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<(EnhancementAttribute Attribute, int SubAttribute, string SourceAttribute)>
        CompileTemplateMappings(DataValue template, PackageRecord enhancement, IReadOnlyCollection<string> attributes)
    {
        var normalizedAttributes = attributes.Select(attribute => (Raw: attribute, Normalized: NormalizeTag(attribute))).ToArray();
        var table = NormalizeTag(template.FindObjectProperty("table")?.StringOrEmpty() ?? string.Empty);

        if (HasLeadingProviderClass(enhancement, "Slow_Boost") &&
            normalizedAttributes.Length > 0 &&
            normalizedAttributes.All(item => item.Normalized is
                "runningspeed" or "flyingspeed" or "jumpingspeed" or "slow"))
            return [(EnhancementAttribute.Slow, -1, attributes.FirstOrDefault() ?? "Slow")];

        var mappings = new List<(EnhancementAttribute Attribute, int SubAttribute, string SourceAttribute)>();
        foreach (var (raw, normalized) in normalizedAttributes)
        {
            var mapping = normalized switch
            {
                "accuracy" => (EnhancementAttribute.Accuracy, -1),
                "interrupttime" => (EnhancementAttribute.Interrupt, -1),
                "rechargetime" => (EnhancementAttribute.RechargeTime, -1),
                "endurancediscount" or "insightdiscount" => (EnhancementAttribute.EnduranceDiscount, -1),
                "endurance" => (EnhancementAttribute.Endurance, -1),
                "recovery" => (EnhancementAttribute.Recovery, -1),
                "healdmg" or "heal" => (EnhancementAttribute.Heal, -1),
                "absorb" => (EnhancementAttribute.Absorb, -1),
                "hitpoints" => (EnhancementAttribute.HitPoints, -1),
                "regeneration" => (EnhancementAttribute.Regeneration, -1),
                "range" => (EnhancementAttribute.Range, -1),
                "tohit" => (EnhancementAttribute.ToHit, -1),
                "basedefense" or "defense" => (EnhancementAttribute.Defense, -1),
                "flyingspeed" => (EnhancementAttribute.SpeedFlying, -1),
                "runningspeed" => (EnhancementAttribute.SpeedRunning, -1),
                "jumpingspeed" => (EnhancementAttribute.SpeedJumping, -1),
                "jumpheight" => (EnhancementAttribute.JumpHeight, -1),
                _ when MezSubAttribute(raw) >= 0 => (EnhancementAttribute.Mez, MezSubAttribute(raw)),
                _ when IsDamageVectorAttribute(normalized) =>
                    (IsResistanceStrength(enhancement, table)
                        ? EnhancementAttribute.Resistance
                        : EnhancementAttribute.Damage, -1),
                _ => (EnhancementAttribute.None, -1)
            };
            if (mapping.Item1 != EnhancementAttribute.None)
                mappings.Add((mapping.Item1, mapping.Item2, raw));
        }

        return mappings
            .GroupBy(mapping => (mapping.Attribute, mapping.SubAttribute))
            .Select(group => group.First());
    }

    private static bool IsDamageVectorAttribute(string normalizedAttribute) => normalizedAttribute is
        "smashingdmg" or "lethaldmg" or "firedmg" or "colddmg" or "energydmg" or
        "negativeenergydmg" or "psionicdmg" or "toxicdmg" or "specialdmg";

    private static bool IsResistanceStrength(PackageRecord enhancement, string normalizedTable)
    {
        if (HasLeadingProviderClass(enhancement, "Res_Damage_Boost"))
            return true;
        if (HasLeadingProviderClass(enhancement, "Damage_Boost"))
            return false;
        return normalizedTable.Equals("meleeboosts20", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasLeadingProviderClass(PackageRecord record, string className)
    {
        if (!record.TryGetProperty("boosts_allowed", out var allowed))
            return false;

        var sawProviderClass = false;
        foreach (var item in allowed.EnumerateObjects())
        {
            var id = item.FindObjectProperty("id")?.IntegerOrDefault(-1) ?? -1;
            var name = item.FindObjectProperty("name")?.StringOrEmpty() ?? string.Empty;
            var definition = ClassDefinitions.FirstOrDefault(candidate =>
                candidate.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ||
                candidate.Aliases.Contains(name, StringComparer.OrdinalIgnoreCase));

            // Ids 4..0 are Omni's malformed compatibility tail unless the very first
            // class is the real Damage class (id 4).
            if (id is >= 0 and <= 4 && sawProviderClass)
                break;
            if (!string.IsNullOrWhiteSpace(definition.Name))
            {
                sawProviderClass = true;
                if (definition.Name.Equals(className, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            if (id is >= 0 and <= 4)
                break;
        }

        return false;
    }

    private static List<string> CompileClassKeys(PackageRecord record, IReadOnlyCollection<EnhancementEffectContract> effects, ProviderId provider, ICollection<BuildDiagnostic> diagnostics)
    {
        var result = new List<string>();
        if (record.TryGetProperty("boosts_allowed", out var allowed))
        {
            foreach (var item in allowed.EnumerateObjects())
            {
                var id = item.FindObjectProperty("id")?.IntegerOrDefault(-1) ?? -1;
                // Omni's enhancement wrapper contains its real class entries first,
                // followed by a known bogus 4..0 compatibility tail.  Never allow
                // the tail to supply a class when the leading provider label is new
                // or misspelled; doing so turned Crafted_Run into an Accuracy IO.
                if (id is >= 0 and <= 4) break;
                var name = item.FindObjectProperty("name")?.StringOrEmpty() ?? string.Empty;
                var definition = ClassDefinitions.FirstOrDefault(candidate => candidate.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || candidate.Aliases.Contains(name, StringComparer.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(definition.Name)) result.Add($"enhancement-class:{definition.Name}");
            }
        }
        if (result.Count == 0)
        {
            foreach (var effect in effects)
            {
                var definition = ClassDefinitions.FirstOrDefault(candidate => candidate.Attribute == effect.Attribute);
                if (!string.IsNullOrWhiteSpace(definition.Name)) result.Add($"enhancement-class:{definition.Name}");
            }
        }
        result = result.Distinct(DataKeyComparer.Instance).ToList();
        if (result.Count == 0)
            AddDiagnostic(diagnostics, provider, record, DiagnosticSeverity.Error, "MRBENH003",
                $"Enhancement '{EnhancementName(record)}' could not be assigned a canonical Mids enhancement class.", "Missing enhancement class");
        return result;
    }

    private static (int Min, int Max) CompileLevels(PackageRecord record, PackageRecord? set, string type, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var attuned = BoolProperty(record, "attuned");
        var superior = BoolProperty(record, "superior_attuned") || EnhancementName(record).StartsWith("Superior_", StringComparison.OrdinalIgnoreCase);
        var isAto = set != null && Property(set, "group_name").Contains("Archetype Sets", StringComparison.OrdinalIgnoreCase);
        if ((attuned || superior) && isAto) return (0, 0);
        if (superior && set != null && IntProperty(set, "min_level", 0) == 50 && IntProperty(set, "max_level", 0) == 50) return (49, 49);
        if (attuned || superior)
        {
            if (set == null)
            {
                // ThunderSpy marks ordinary crafted IOs BoostUsePlayerLevel and
                // gives each its own allowed level band. That source band is the
                // policy when there is no enhancement set to supply one.
                var minLevel = IntProperty(record, "min_level", -1);
                var maxLevel = IntProperty(record, "max_level", -1);
                if (type.Equals("IO", StringComparison.OrdinalIgnoreCase) && !superior &&
                    minLevel >= 1 && maxLevel >= minLevel)
                    return (minLevel - 1, maxLevel - 1);
                AddDiagnostic(diagnostics, provider, record, DiagnosticSeverity.Error, "MRBENH008",
                    $"Attuned enhancement '{EnhancementName(record)}' has no owning set level policy.", "Invalid attuned levels");
                return (0, 0);
            }
            return (Math.Max(0, IntProperty(set, "min_level", 1) - 1), Math.Max(0, IntProperty(set, "max_level", 50) - 1));
        }
        if (type.Equals("IO", StringComparison.OrdinalIgnoreCase) || type.Equals("IOSet", StringComparison.OrdinalIgnoreCase))
            return (Math.Max(0, IntProperty(record, "min_level", IntProperty(record, "level", 1)) - 1),
                Math.Max(0, IntProperty(record, "max_level", IntProperty(record, "level", 50)) - 1));
        return (Math.Max(0, IntProperty(record, "level", 1) - 1), Math.Max(0, IntProperty(record, "level", 50) - 1));
    }

    private static EnhancementMutexKind CompileMutex(
        PackageRecord record,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        if (TryStringProperty(record, "mids_mutex_override", out var mutexOverride))
        {
            if (Enum.TryParse<EnhancementMutexKind>(mutexOverride, true, out var parsed)) return parsed;
            AddDiagnostic(diagnostics, provider, record, DiagnosticSeverity.Error, "MRBENH010",
                $"Enhancement '{EnhancementName(record)}' has invalid reviewed Mids mutex override '{mutexOverride}'.",
                "Invalid enhancement mutex override");
            return EnhancementMutexKind.None;
        }
        var name = EnhancementName(record);
        if (MidsEnhancementTaxonomy.Current.StealthMutexEnhancements.Contains(name))
            return EnhancementMutexKind.Stealth;

        var slotRequires = Property(record, "slot_requires");
        var isPairedAttunedPiece = !MidsEnhancementTaxonomy.Current.PairedMutexExclusions.Contains(name) &&
                                   !slotRequires.Contains("Crafted_", StringComparison.OrdinalIgnoreCase) &&
                                   slotRequires.Contains("Attuned_", StringComparison.OrdinalIgnoreCase) &&
                                   slotRequires.Contains("Superior_Attuned_", StringComparison.OrdinalIgnoreCase);
        if (isPairedAttunedPiece)
        {
            var match = PieceSuffixRegex().Match(name);
            if (match.Success) return (EnhancementMutexKind)((int)EnhancementMutexKind.ArchetypeA + (match.Groups[1].Value[0] - 'A'));
        }
        return EnhancementMutexKind.None;
    }

    private static bool IsTaxonomyUniqueFamilyMember(PackageRecord record, PackageRecord? set)
    {
        if (set == null) return false;
        var taxonomy = MidsEnhancementTaxonomy.Current;
        var name = EnhancementName(record);
        return taxonomy.UniqueSuperiorSetFamilies.Contains(set.InternalName) &&
               name.StartsWith("Superior_Attuned_", StringComparison.OrdinalIgnoreCase) ||
               taxonomy.UniqueAttunedSetFamilies.Contains(set.InternalName) &&
               name.StartsWith("Attuned_", StringComparison.OrdinalIgnoreCase);
    }

    private static EnhancementBonusPvMode CompilePvMode(
        PackageRecord record,
        string rawRequirement,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        if (!TryStringProperty(record, "mids_pv_mode_override", out var value))
            return rawRequirement.Contains("isPVPMap", StringComparison.OrdinalIgnoreCase)
                ? EnhancementBonusPvMode.PvP
                : EnhancementBonusPvMode.Any;
        if (Enum.TryParse<EnhancementBonusPvMode>(value, true, out var parsed)) return parsed;
        AddDiagnostic(diagnostics, provider, record, DiagnosticSeverity.Error, "MRBENH011",
            $"Enhancement set '{record.InternalName}' has invalid reviewed Pv mode override '{value}'.",
            "Invalid enhancement-set Pv mode override");
        return EnhancementBonusPvMode.Any;
    }

    private static bool IsProc(PackageRecord? boost)
    {
        if (boost == null || !boost.TryGetProperty("effects", out var groups)) return false;
        var explicitlyMarkedProc = boost.TryGetProperty("boost_info", out var boostInfo) &&
                                   boostInfo.FindObjectProperty("is_proc") is
                                       { Kind: DataValueKind.Boolean, BooleanValue: true };
        return explicitlyMarkedProc || groups.EnumerateObjects().Any(group =>
            (group.FindObjectProperty("ppm")?.NumberOrDefault() ?? 0d) > 0d ||
            (group.FindObjectProperty("chance")?.NumberOrDefault(1d) ?? 1d) < 1d);
    }

    private static void RemoveStructuredTestEnhancements(StagedProviderGraph graph, IReadOnlyDictionary<string, PackageRecord> records, ProviderId provider, ICollection<BuildDiagnostic> diagnostics)
    {
        foreach (var record in records.Values.Where(record => record.Kind == RecordKind.Enhancement).ToArray())
        {
            var slotRequires = Property(record, "slot_requires");
            if (!slotRequires.Contains("accesslevel", StringComparison.OrdinalIgnoreCase)) continue;
            graph.Remove(record.Key);
            AddDiagnostic(diagnostics, provider, record, DiagnosticSeverity.Information, "MRBENH009",
                $"Test/GM enhancement '{EnhancementName(record)}' was excluded by its structured access-level requirement.", "Test enhancement excluded");
        }
    }

    private static bool IsClassicEnhancement(PackageRecord record) =>
        new[] { "TO", "DO", "SO" }.Contains(Property(record, "enhancement_type"), StringComparer.OrdinalIgnoreCase) &&
        ClassicNameRegex().IsMatch(EnhancementName(record));

    private static string ClassicIdentity(PackageRecord record)
    {
        var identity = ClassicNameRegex().Match(EnhancementName(record)).Groups[1].Value;
        var separator = identity.IndexOf('_');
        if (separator > 0 && IsOriginToken(identity[..separator]))
            identity = identity[(separator + 1)..];
        return identity;
    }

    private static bool IsOriginToken(string value) => value.Equals("Magic", StringComparison.OrdinalIgnoreCase) ||
                                                        value.Equals("Mutation", StringComparison.OrdinalIgnoreCase) ||
                                                        value.Equals("Natural", StringComparison.OrdinalIgnoreCase) ||
                                                        value.Equals("Science", StringComparison.OrdinalIgnoreCase) ||
                                                        value.Equals("Technology", StringComparison.OrdinalIgnoreCase);
    private static string CanonicalSetType(string raw) => SetTypeAliases.TryGetValue(raw, out var mapped) ? mapped : raw;
    private static string EnhancementKey(string canonicalId)
    {
        if (string.IsNullOrWhiteSpace(canonicalId)) return string.Empty;
        return DataKey.TryParse(canonicalId, out var parsed)
            ? new DataKey("enhancement", parsed.Identity).Value
            : new DataKey("enhancement", canonicalId).Value;
    }
    private static string PowerKey(string fullName) => string.IsNullOrWhiteSpace(fullName) ? string.Empty : $"power:{fullName}";
    private static string Property(PackageRecord record, string name) => record.TryGetProperty(name, out var value) ? value.StringOrEmpty() : string.Empty;
    private static int IntProperty(PackageRecord record, string name, int fallback) => record.TryGetProperty(name, out var value) ? value.IntegerOrDefault(fallback) : fallback;
    private static bool BoolProperty(PackageRecord record, string name) => record.TryGetProperty(name, out var value) && value.BooleanOrDefault();
    private static bool TryBoolProperty(PackageRecord record, string name, out bool value)
    {
        if (record.TryGetProperty(name, out var property) && property.Kind == DataValueKind.Boolean)
        {
            value = property.BooleanValue;
            return true;
        }
        value = false;
        return false;
    }
    private static bool TryStringProperty(PackageRecord record, string name, out string value)
    {
        if (record.TryGetProperty(name, out var property) && property.Kind == DataValueKind.String && !string.IsNullOrWhiteSpace(property.StringValue))
        {
            value = property.StringValue;
            return true;
        }
        value = string.Empty;
        return false;
    }
    private static string ObjectString(PackageRecord record, string property, string child) => record.TryGetProperty(property, out var value) ? value.FindObjectProperty(child)?.StringOrEmpty() ?? string.Empty : string.Empty;
    private static string EnhancementName(PackageRecord record) => string.IsNullOrWhiteSpace(Property(record, "name")) ? record.InternalName : Property(record, "name");
    private static string NormalizeTag(string value) => new string(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    private static string Slug(string value) => new string(value.Select(character => char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : '-').ToArray()).Trim('-').Replace("--", "-");
    private static EnhancementSchedule Schedule(EnhancementAttribute attribute, int subAttribute) => attribute switch
    {
        EnhancementAttribute.Defense or EnhancementAttribute.Range or EnhancementAttribute.Resistance or EnhancementAttribute.ToHit => EnhancementSchedule.B,
        EnhancementAttribute.Interrupt => EnhancementSchedule.C,
        EnhancementAttribute.Mez when subAttribute is 4 or 5 => EnhancementSchedule.D,
        _ => EnhancementSchedule.A
    };
    private static IEnumerable<(EnhancementAttribute Attribute, int SubAttribute)> ExpandTag(string tag, PackageRecord enhancement, IReadOnlyCollection<string> templateAttributes)
    {
        var normalized = NormalizeTag(tag);
        if (normalized.Equals("mez", StringComparison.OrdinalIgnoreCase))
        {
            var sub = templateAttributes.Select(MezSubAttribute).FirstOrDefault(value => value >= 0);
            return [(EnhancementAttribute.Mez, sub)];
        }
        if (normalized.Equals("movement", StringComparison.OrdinalIgnoreCase))
        {
            var movement = templateAttributes.Select(MovementAttribute).Where(value => value != EnhancementAttribute.None).Distinct().ToArray();
            return movement.Select(value => (value, -1));
        }
        if (normalized.Equals("knock", StringComparison.OrdinalIgnoreCase))
        {
            return templateAttributes.Any(value => NormalizeTag(value) is "knockup" or "knockback")
                ? [(EnhancementAttribute.Mez, 4)]
                : [];
        }
        if (normalized.Equals("endurancetime", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("interrupttime", StringComparison.OrdinalIgnoreCase))
            return [(EnhancementAttribute.Interrupt, -1)];
        if (normalized.Equals("endurance", StringComparison.OrdinalIgnoreCase) &&
            EnhancementName(enhancement).Contains("Endurance_Discount", StringComparison.OrdinalIgnoreCase))
            return [(EnhancementAttribute.EnduranceDiscount, -1)];
        return TagMap.TryGetValue(normalized, out var mapping) ? [mapping] : [];
    }

    private static bool IsKnownPayloadTag(string tag) => NormalizeTag(tag) is
        "boost" or "global" or "chance" or "proc" or "stealth" or "special" or "power" or "knock" or "perception" or "res";

    private static EnhancementAttribute MovementAttribute(string value) => NormalizeTag(value) switch
    {
        "flyingspeed" => EnhancementAttribute.SpeedFlying,
        "runningspeed" => EnhancementAttribute.SpeedRunning,
        "jumpingspeed" => EnhancementAttribute.SpeedJumping,
        "jumpheight" => EnhancementAttribute.JumpHeight,
        _ => EnhancementAttribute.None
    };

    private static int MezSubAttribute(string value) => NormalizeTag(value) switch
    {
        "confuse" or "confused" => 1,
        "hold" or "held" => 2,
        "immobilize" or "immobilized" => 3,
        "knockback" => 4,
        "knockup" => 5,
        "placate" => 7,
        "sleep" or "asleep" => 9,
        "stun" or "stunned" => 10,
        "taunt" or "taunted" => 11,
        "fear" or "afraid" or "terrorized" => 12,
        "untouchable" => 13,
        "intangible" => 19,
        _ => -1
    };

    private static PackageProvenance Provenance(PackageRecord record, string reason, string field = "") => new()
    {
        SourcePath = record.SourcePath,
        SourceHash = record.SourceHash,
        SourceField = field,
        SemanticReference = TaxonomyReference,
        Reason = reason
    };
    private static PackageProvenance TaxonomyProvenance(string reason) => new() { SourcePath = "builder://inputs/mids-enhancement-taxonomy-v1", SemanticReference = TaxonomyReference, Reason = reason };
    private static void AddDiagnostic(ICollection<BuildDiagnostic> diagnostics, ProviderId provider, PackageRecord record, DiagnosticSeverity severity, string code, string message, string title) => diagnostics.Add(new BuildDiagnostic
    {
        Severity = severity,
        Code = code,
        Message = message,
        Title = title,
        GroupKey = code,
        Provider = provider,
        RecordKey = record.Key,
        SourcePath = record.SourcePath,
        PlayableReachable = true,
        Impact = severity == DiagnosticSeverity.Error ? DiagnosticImpactKind.PlayableCalculation : DiagnosticImpactKind.UnresolvedSourceAssociation
    });

    private static AdvancedConditionContract? CloneCondition(AdvancedConditionContract? source) => source == null
        ? null
        : new AdvancedConditionContract
        {
            Context = source.Context,
            EvaluationMode = source.EvaluationMode,
            RawExpression = source.RawExpression,
            ExpressionTree = source.ExpressionTree,
            Explanation = source.Explanation
        };

    private static bool IsPositiveMemberRequirement(Match match)
    {
        if (!int.TryParse(match.Groups[3].Value, out var threshold)) return false;
        return match.Groups[2].Value switch
        {
            ">=" or "==" => threshold >= 1,
            ">" => threshold >= 0,
            "!=" => threshold == 0,
            _ => false
        };
    }

    [GeneratedRegex("(?:Power)?BoostsSlotted>([A-Za-z0-9_]+)\\s*(>=|>|==|!=|<=|<)\\s*(-?\\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BoostSlottedRegex();
    [GeneratedRegex("_([A-F])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PieceSuffixRegex();
    [GeneratedRegex("^(?:Generic|Magic|Mutation|Natural|Science|Technology)_([A-Za-z0-9_]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ClassicNameRegex();
    private static EnhancementAttribute TemplateAttribute(IEnumerable<string> attributes)
    {
        var values = attributes.Select(NormalizeTag).ToArray();
        if (values.Any(value => value.Equals("interrupttime", StringComparison.OrdinalIgnoreCase))) return EnhancementAttribute.Interrupt;
        if (values.Any(value => value.Equals("rechargetime", StringComparison.OrdinalIgnoreCase))) return EnhancementAttribute.RechargeTime;
        if (values.Any(value => value.Equals("accuracy", StringComparison.OrdinalIgnoreCase))) return EnhancementAttribute.Accuracy;
        return EnhancementAttribute.None;
    }

}
