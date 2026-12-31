using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

/// <summary>
/// Provider-aware classification shared by scope selection, discovery, and legacy
/// compatibility. Directory/namespace text is never sufficient to make content a
/// player-facing root.
/// </summary>
internal static class PowerContentClassifier
{
    private static readonly HashSet<string> ReviewedPhalanxPowerKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "power:Brute_Defense.Shield_Defense.Phalanx_Fighting",
        "power:Scrapper_Defense.Shield_Defense.Phalanx_Fighting",
        "power:Tanker_Defense.Shield_Defense.Phalanx_Fighting"
    };

    private static readonly string[] AdaptiveControlPowerSuffixes =
    [
        ".Fire_Control.Cinders",
        ".Ice_Control.Glacier",
        ".Illusion_Control.Flash",
        ".Mind_Control.Mass_Confusion",
        ".Mind_Control.Total_Domination",
        ".Plant_Control.Seeds_of_Confusion",
        ".Pyrotechnic_Control.Explosive_Bouquet",
        ".Symphony_Control.Chords_of_Despair"
    ];

    private static readonly string[] ReviewedHomecomingAnonymousBuffSuffixes =
    [
        ".Shock_Therapy.Faraday_Cage",
        ".Force_Field.Force_Bubble",
        ".Marine_Affinity.Tide_Pool",
        ".Plant_Control.Spirit_Tree"
    ];

    private static readonly string[] OffensiveFragments =
    [
        "damage", "smashing", "lethal", "fire", "cold", "energy", "negative", "psionic", "toxic",
        "taunt", "knock", "hold", "sleep", "stun", "immobil", "terror", "confuse", "placate"
    ];

    private static readonly HashSet<string> PlannerIrrelevantAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ExperienceGain", "InfluenceGain", "DebtProtection", "PatrolExperience",
        "ArchitectTickets", "Reward", "RewardSource", "Inspiration", "Inspirations"
    };

    private static readonly HashSet<string> CombatAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Absorb", "HitPoints", "Endurance", "ToHit", "Defense", "Damage", "Resistance",
        "RechargeTime", "Recovery", "Regeneration", "SpeedRunning", "SpeedFlying",
        "PerceptionRadius", "StealthRadius", "MezResist", "StatusResistance"
    };

    public static string OwningPowerset(PackageRecord power)
    {
        var referenced = power.References.FirstOrDefault(reference =>
            reference.Relation.Equals("powerset", StringComparison.OrdinalIgnoreCase))?.TargetKey;
        if (!string.IsNullOrWhiteSpace(referenced)) return referenced;
        if (!power.TryGetProperty("powerset", out var source) || string.IsNullOrWhiteSpace(source.StringOrEmpty()))
            return string.Empty;
        var value = source.StringOrEmpty();
        return DataKey.TryParse(value, out var parsed) && parsed.Kind.Equals("powerset", StringComparison.OrdinalIgnoreCase)
            ? parsed.Value
            : new DataKey("powerset", value).Value;
    }

    public static bool IsRedirectInfrastructure(PackageRecord record) =>
        IsRedirectInfrastructure(record.Kind, record.Key);

    public static bool IsRedirectInfrastructure(RecordKind kind, string key)
    {
        if (kind is not (RecordKind.Power or RecordKind.Powerset) ||
            !DataKey.TryParse(key, out var parsed)) return false;
        return parsed.Identity.StartsWith("Redirects.", StringComparison.OrdinalIgnoreCase);
    }

    public static IncarnateBranchDisposition IncarnateDisposition(
        PackageRecord record,
        ProviderCatalog catalog)
    {
        var powerset = record.Kind == RecordKind.Powerset ? record.Key : OwningPowerset(record);
        return string.IsNullOrWhiteSpace(powerset)
            ? IncarnateBranchDisposition.Unspecified
            : catalog.GetIncarnateBranchDisposition(powerset);
    }

    public static void CompilePlannerClickBuffMetadata(StagedProviderGraph graph,
        ICollection<BuildDiagnostic>? diagnostics = null, ProviderId provider = default)
    {
        var records = graph.Records.ToDictionary(record => record.Key, DataKeyComparer.Instance);
        foreach (var power in records.Values.Where(record => record.Kind == RecordKind.Power))
        {
            SetProperty(power, "planner_click_buff", DataValue.From(IsPlannerClickBuff(power, records, diagnostics, provider)));
        }
    }

    // Assassin's Focus changes the chance of the tagged damage branch. Emit the
    // planner expression with that branch so package compilation only copies it
    // into the effect definition; Mids must not identify and rewrite it later.
    public static void CompileAssassinsFocusProbability(
        StagedProviderGraph graph, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        const string expression =
            "minmax(Temporary_Powers.Temporary_Powers.Assassins_Focus>variableVal * 0.333, 0, 1)";
        foreach (var power in graph.Records.Where(record => record.Kind == RecordKind.Power))
        {
            if (!power.TryGetProperty("effects", out var effects) || effects.Kind != DataValueKind.List)
                continue;
            for (var index = 0; index < effects.Items.Count; index++)
                Apply(power, effects.Items[index], $"effects[{index}]", inheritedFocusTag: false);
        }

        void Apply(PackageRecord power, DataValue group, string path, bool inheritedFocusTag)
        {
            if (group.Kind != DataValueKind.Object) return;
            var tagged = inheritedFocusTag ||
                         group.FindObjectProperty("tags")?.Items.Any(tag =>
                             tag.StringOrEmpty().Equals("ASCrit", StringComparison.OrdinalIgnoreCase)) == true;
            if (tagged && group.FindObjectProperty("templates") is { Kind: DataValueKind.List } templates)
            {
                var matched = 0;
                foreach (var template in templates.Items.Where(item => item.Kind == DataValueKind.Object &&
                             item.FindObjectProperty("attribs")?.Items.Any(attrib =>
                                 attrib.StringOrEmpty().EndsWith("_Dmg", StringComparison.OrdinalIgnoreCase)) == true))
                {
                    matched++;
                    template.Properties.RemoveAll(property =>
                        property.Name.Equals("planner_probability_expression", StringComparison.OrdinalIgnoreCase));
                    template.Properties.Add(new DataProperty
                    {
                        Name = "planner_probability_expression",
                        Value = DataValue.From(expression)
                    });
                }
                if (templates.Items.Count > 0 && matched == 0)
                    diagnostics.Add(new BuildDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = "MRBSCHEMA004",
                        Message = $"Assassin's Focus tag at '{path}' has no damage template for its planner probability.",
                        Provider = provider,
                        RecordKey = power.Key,
                        SourcePath = power.SourcePath,
                        Impact = DiagnosticImpactKind.PlayableCalculation,
                        PlayableReachable = true
                    });
            }
            if (group.FindObjectProperty("child_effects") is { Kind: DataValueKind.List } children)
                for (var index = 0; index < children.Items.Count; index++)
                    Apply(power, children.Items[index], $"{path}.child_effects[{index}]", tagged);
        }
    }

    internal static bool EvaluatePlannerClickBuff(PackageRecord power,
        IReadOnlyDictionary<string, PackageRecord> records, ProviderId provider) =>
        IsPlannerClickBuff(power, records, null, provider);

    // This is a source-backed static scenario, not an extra game rule. Each
    // retained Fiery Aura Consume variant carries a self-targeted AdjustTimer
    // Recharge_Power template. Bind the declared foe count to that exact source
    // template; its base recharge remains untouched (including for PPM).
    public static void CompileFieryAuraConsumeScenarioMetadata(
        StagedProviderGraph graph, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        if (provider != ProviderId.Homecoming) return;
        foreach (var power in graph.Records.Where(record => record.Kind == RecordKind.Power &&
                     record.Key.EndsWith(".Fiery_Aura.Consume", StringComparison.OrdinalIgnoreCase)))
        {
            var matches = power.TryGetProperty("effects", out var effects)
                ? EnumerateSourceTemplates(effects, "effects")
                    .Where(item => item.Template.FindObjectProperty("attribs")?.Items.Any(attrib =>
                        attrib.StringOrEmpty().Equals("Recharge_Power", StringComparison.OrdinalIgnoreCase)) == true &&
                        item.Template.FindObjectProperty("flags")?.Items.Any(flag =>
                            flag.StringOrEmpty().StartsWith("AdjustTimer", StringComparison.OrdinalIgnoreCase)) == true)
                    .ToArray()
                : [];
            var template = matches.Length == 1 ? matches[0].Template : null;
            var powerNames = template?.FindObjectProperty("params")?.FindObjectProperty("power_names");
            var cap = power.TryGetProperty("max_targets_hit", out var maximum) ? maximum.IntegerOrDefault() : 0;
            var scale = template?.FindObjectProperty("scale")?.NumberOrDefault() ?? 0d;
            var baseRecharge = power.TryGetProperty("recharge_time", out var recharge)
                ? recharge.NumberOrDefault() : 0d;
            if (matches.Length != 1 || cap is < 1 or > 32 || scale <= 0 || baseRecharge <= 0 ||
                !string.Equals(template?.FindObjectProperty("target")?.StringOrEmpty(), "Self", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(template?.FindObjectProperty("table")?.StringOrEmpty(), "Melee_Ones", StringComparison.OrdinalIgnoreCase) ||
                template?.FindObjectProperty("magnitude")?.NumberOrDefault(double.NaN) != 0d ||
                !string.Equals(template?.FindObjectProperty("params")?.FindObjectProperty("type")?.StringOrEmpty(), "Power", StringComparison.OrdinalIgnoreCase) ||
                powerNames?.Items.Any(name => string.Equals("power:" + name.StringOrEmpty(), power.Key,
                    StringComparison.OrdinalIgnoreCase)) != true)
            {
                diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = "HC-CONSUME-SCENARIO-001",
                    Message = "Consume's source-backed adaptive recharge template is missing or has changed shape.",
                    Provider = provider,
                    RecordKey = power.Key,
                    Impact = DiagnosticImpactKind.PlayableCalculation,
                    PlayableReachable = true
                });
                continue;
            }

            const string inputKey = "affected-foes";
            SetProperty(power, "planner_inputs", DataValue.FromList([
                DataValue.FromObject([
                    new DataProperty { Name = "key", Value = DataValue.From(inputKey) },
                    new DataProperty { Name = "label", Value = DataValue.From("Affected foes") },
                    new DataProperty { Name = "kind", Value = DataValue.From("targets-affected") },
                    new DataProperty { Name = "owner", Value = DataValue.From(power.Key) },
                    new DataProperty { Name = "minimum", Value = DataValue.From(0L) },
                    new DataProperty { Name = "maximum", Value = DataValue.From((long)cap) },
                    new DataProperty { Name = "default", Value = DataValue.From(1L) },
                    new DataProperty { Name = "increment", Value = DataValue.From(1L) }
                ])
            ]));
            SetProperty(power, "planner_input_bindings", DataValue.FromList([
                DataValue.FromObject([
                    new DataProperty { Name = "input_key", Value = DataValue.From(inputKey) },
                    new DataProperty { Name = "kind", Value = DataValue.From("adjust-recharge-timer") },
                    new DataProperty { Name = "source_selector", Value = DataValue.From(matches[0].Path) },
                    new DataProperty { Name = "power_key", Value = DataValue.From(power.Key) },
                    new DataProperty { Name = "seconds_per_foe", Value = DataValue.From(scale) }
                ])
            ]));
            SetProperty(power, "planner_primary_outcome_family", DataValue.From("Damage"));
        }
    }

    // Some selectable powers are only shells around one exact ExecutePower payload.
    // Keep the shell's player-facing identity and timing, but identify the source
    // payload that owns its target geometry and principal outcomes. This metadata
    // is deliberately source-selector based: display names are not identities.
    public static void CompileExecutedPayloadScenarioMetadata(
        StagedProviderGraph graph, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        if (provider != ProviderId.Homecoming) return;

        foreach (var shell in graph.Records.Where(record => record.Kind == RecordKind.Power))
        {
            if (!shell.TryGetProperty("effects", out var shellEffects)) continue;
            if (!EnumerateSourceTemplates(shellEffects, "effects")
                    .Any(item => IsTemplateAttribute(item.Template, "Teleport")))
                continue;
            var executeTemplates = EnumerateSourceTemplates(shellEffects, "effects")
                .Where(item => IsTemplateAttribute(item.Template, "Execute_Power"))
                .Select(item =>
                {
                    var names = item.Template.FindObjectProperty("params")?
                        .FindObjectProperty("power_names")?.EnumerateStrings().ToArray() ?? [];
                    var name = names.Length == 1 ? names[0] : string.Empty;
                    return (item.Template, item.Path, Name: name,
                        Key: string.IsNullOrWhiteSpace(name) ? string.Empty : new DataKey("power", name).Value);
                })
                .Where(item => !string.IsNullOrWhiteSpace(item.Key))
                .ToArray();
            if (executeTemplates.Length != 1 || HasTargetDamage(shellEffects)) continue;

            var execute = executeTemplates[0];
            if (!graph.TryGet(execute.Key, out var payload) || payload.Kind != RecordKind.Power ||
                !payload.TryGetProperty("effects", out var payloadEffects) ||
                !EnumerateSourceTemplates(payloadEffects, "effects").Any(item =>
                    IsTargetDamage(item.Template) &&
                    ReadString(item.Template, "magnitude_expression")
                        .Contains("distance", StringComparison.OrdinalIgnoreCase)))
                continue;

            var payloadRadius = ReadNumber(payload, "radius");
            var payloadMaximum = ReadInteger(payload, "max_targets_hit");
            var payloadArea = ReadString(payload, "effect_area");
            if (payloadRadius <= 0d && payloadMaximum <= 1 &&
                Normalize(payloadArea) is "singletarget" or "character")
                continue;

            SetProperty(shell, "planner_primary_payload", DataValue.FromObject([
                new DataProperty { Name = "kind", Value = DataValue.From("execute-power") },
                new DataProperty { Name = "source_selector", Value = DataValue.From(execute.Path) },
                new DataProperty { Name = "payload_power_key", Value = DataValue.From(payload.Key) }
            ]));

            if (!shell.Key.EndsWith(".Savage_Melee.Savage_Leap", StringComparison.OrdinalIgnoreCase) &&
                !shell.Key.EndsWith(".Savage_Assault.Feral_Charge", StringComparison.OrdinalIgnoreCase))
                continue;

            CompileDistanceChargeInputs(shell, payload, shellEffects, payloadEffects, diagnostics, provider);
        }
    }

    // A planner input is warranted only when a source-authored variable changes the
    // power's actual numeric result. Merely multiplying unchanged per-target damage
    // into an aggregate total is not a variable power effect and does not warrant a
    // control. Keep the source selector on every binding so runtime math can scale
    // only the changing contribution without multiplying fixed bonuses, debuffs,
    // procs, or unrelated executed payloads.
    public static void CompileMeaningfulVariableEffectScenarioMetadata(
        StagedProviderGraph graph, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        if (provider != ProviderId.Homecoming) return;
        var records = graph.Records.ToDictionary(record => record.Key, DataKeyComparer.Instance);
        var selectable = records.Values.Where(record =>
            record.Kind == RecordKind.Power && record.Visibility == RecordVisibility.Selectable).ToArray();

        var adaptiveControlPowers = selectable.Where(power => IsAdaptiveControlPower(power.Key)).ToArray();
        if (adaptiveControlPowers.Length != 16)
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "HC-CONTROL-RECHARGE-001",
                Message = $"Expected 16 selectable adaptive-recharge control powers; found {adaptiveControlPowers.Length}.",
                Provider = provider,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });
        var obscureSustenancePowers = selectable.Where(power =>
            power.Key.EndsWith(".Dark_Armor.Obscure_Sustenance", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (obscureSustenancePowers.Length != 5)
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "HC-OBSCURE-TIME-001",
                Message = $"Expected five selectable Obscure Sustenance powers; found {obscureSustenancePowers.Length}.",
                Provider = provider,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });
        var timedDestinyPowers = selectable.Where(power => IsTimedDestinyPower(power.Key)).ToArray();
        if (timedDestinyPowers.Length != 34)
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "HC-DESTINY-TIME-001",
                Message = $"Expected 34 selectable Ageless, Barrier, Clarion and Rebirth Destiny powers; found {timedDestinyPowers.Length}.",
                Provider = provider,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });
        var powerSiphons = selectable.Where(power => IsKineticPowerSiphon(power.Key)).ToArray();
        if (powerSiphons.Length != 3)
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "HC-POWER-SIPHON-001",
                Message = $"Expected three selectable Kinetic Attack Power Siphons; found {powerSiphons.Length}.",
                Provider = provider,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });
        var meleeHybrids = selectable.Where(power => IsMeleeHybridPower(power.Key)).ToArray();
        if (meleeHybrids.Length != 9)
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "HC-MELEE-HYBRID-001",
                Message = $"Expected nine selectable Melee Hybrid powers; found {meleeHybrids.Length}.",
                Provider = provider,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });
        var assaultHybridStacks = selectable.Where(power => IsAssaultHybridStackPower(power.Key)).ToArray();
        if (assaultHybridStacks.Length != 6)
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "HC-ASSAULT-HYBRID-001",
                Message = $"Expected six reviewed Assault Hybrid stack powers; found {assaultHybridStacks.Length}.",
                Provider = provider,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });
        var bioAdaptationToggles = selectable.Where(power => IsCountedBioAdaptation(power.Key)).ToArray();
        if (bioAdaptationToggles.Length != 3)
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "HC-BIO-ADAPTATION-001",
                Message = $"Expected three Brute, Scrapper and Tanker Bio Armor Adaptation toggles; found {bioAdaptationToggles.Length}.",
                Provider = provider,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });
        var stygianPowers = selectable.Where(power => IsStygianRestoration(power.Key)).ToArray();
        if (stygianPowers.Length != 2)
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "HC-STYGIAN-001",
                Message = $"Expected two selectable Warshade Stygian restorations; found {stygianPowers.Length}.",
                Provider = provider,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });
        var mementoPowers = selectable.Where(power => IsMementoMori(power.Key)).ToArray();
        if (mementoPowers.Length != 5)
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "HC-MEMENTO-001",
                Message = $"Expected five selectable Psionic Armor Memento Mori powers; found {mementoPowers.Length}.",
                Provider = provider,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });
        var shiftingTides = selectable.Where(power => IsMarineAffinityPower(power.Key, "Shifting_Tides")).ToArray();
        var marineBrines = selectable.Where(power => IsMarineAffinityPower(power.Key, "Brine")).ToArray();
        if (shiftingTides.Length != 4 || marineBrines.Length != 4)
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "HC-RISING-TIDE-001",
                Message = $"Expected four selectable Shifting Tides and four Brine powers; found {shiftingTides.Length} and {marineBrines.Length}.",
                Provider = provider,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });

        foreach (var power in selectable)
        {
            if (IsAdaptiveControlPower(power.Key))
                CompileAdaptiveControlRechargeInput(power, diagnostics, provider);
            else if (power.Key.Equals("power:Sentinel_Defense.Energy_Aura.Power_Drain",
                         StringComparison.OrdinalIgnoreCase))
                CompileSentinelPowerDrainInput(power, diagnostics, provider);
            else if (power.Key.EndsWith(".Dark_Armor.Obscure_Sustenance", StringComparison.OrdinalIgnoreCase))
                CompileObscureSustenanceInput(power, diagnostics, provider);
            else if (IsTimedDestinyPower(power.Key))
                CompileDestinyTimeInput(power, diagnostics, provider);
            else if (IsKineticPowerSiphon(power.Key))
                CompileKineticPowerSiphonInput(power, records, diagnostics, provider);
            else if (IsMeleeHybridPower(power.Key))
                CompileMeleeHybridInput(power, diagnostics, provider);
            else if (IsAssaultHybridStackPower(power.Key))
                CompileAssaultHybridStackInput(power, records, diagnostics, provider);
            else if (IsCountedBioAdaptation(power.Key))
                CompileBioAdaptationFoeInput(power, diagnostics, provider);
            else if (power.Key.Equals("power:Warshade_Defensive.Umbral_Aura.Stygian_Circle", StringComparison.OrdinalIgnoreCase))
                CompileStygianCircleInputs(power, diagnostics, provider);
            else if (power.Key.Equals("power:Warshade_Defensive.Umbral_Aura.Stygian_Return", StringComparison.OrdinalIgnoreCase))
                CompileStygianReturnInput(power, diagnostics, provider);
            else if (IsMementoMori(power.Key))
                CompileMementoMoriInput(power, records, diagnostics, provider);
            else if (IsMarineAffinityPower(power.Key, "Shifting_Tides"))
                CompileShiftingTidesInput(power, records, diagnostics, provider);
            else if (IsMarineAffinityPower(power.Key, "Brine"))
                CompileMarineBrineStackEffect(power, records, diagnostics, provider);
            else if (power.Key.EndsWith(".Fiery_Aura.Consume", StringComparison.OrdinalIgnoreCase))
                CompileDirectCountedPower(power, "affected-foes", "Affected foes", diagnostics, provider,
                    includeSingleSelfContributions: false);
            else if (power.Key.EndsWith(".Soul_Drain", StringComparison.OrdinalIgnoreCase))
                CompileDirectCountedPower(power, "targets-hit", "Targets hit", diagnostics, provider,
                    includeSingleSelfContributions: true);
            else if (power.Key.EndsWith(".Against_all_Odds", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Rise_to_the_Challenge", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Beta_Decay", StringComparison.OrdinalIgnoreCase))
                CompileDirectCountedPower(power, "nearby-foes", "Nearby foes", diagnostics, provider,
                    includeSingleSelfContributions: true);
            // These armor variants have per-foe self contributions. The Stalker/Sentinel
            // variants with the same source suffix are fixed-strength and stay input-free.
            else if ((power.Key.EndsWith(".Invulnerability.Invincibility", StringComparison.OrdinalIgnoreCase) ||
                      power.Key.EndsWith(".Energy_Aura.Entropy_Shield", StringComparison.OrdinalIgnoreCase)) &&
                     (power.Key.StartsWith("power:Brute_Defense.", StringComparison.OrdinalIgnoreCase) ||
                      power.Key.StartsWith("power:Scrapper_Defense.", StringComparison.OrdinalIgnoreCase) ||
                      power.Key.StartsWith("power:Tanker_Defense.", StringComparison.OrdinalIgnoreCase)))
                CompileDirectCountedPower(power, "nearby-foes", "Nearby foes", diagnostics, provider,
                    includeSingleSelfContributions: true);
            else if (power.Key.EndsWith(".Psionic_Armor.Impose_Presence", StringComparison.OrdinalIgnoreCase))
                CompileDirectCountedPower(power, "nearby-foes", "Nearby foes", diagnostics, provider,
                    includeSingleSelfContributions: false);
            else if (power.Key.EndsWith(".Dark_Armor.Dark_Regeneration", StringComparison.OrdinalIgnoreCase))
                CompileDirectCountedPower(power, "targets-hit", "Targets hit", diagnostics, provider,
                    includeSingleSelfContributions: false);
            else if (power.Key.EndsWith(".Electric_Armor.Power_Sink", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Ice_Armor.Energy_Absorption", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Energy_Aura.Energy_Drain", StringComparison.OrdinalIgnoreCase))
                CompileDirectCountedPower(power, "foes-drained", "Foes drained", diagnostics, provider,
                    includeSingleSelfContributions: true);
            else if (power.Key.EndsWith(".Mental_Manipulation.Drain_Psyche", StringComparison.OrdinalIgnoreCase))
                CompileDirectCountedPower(power, "targets-hit", "Targets hit", diagnostics, provider,
                    includeSingleSelfContributions: false);
            else if (power.Key.EndsWith(".Psionic_Assault.Drain_Psyche", StringComparison.OrdinalIgnoreCase))
                CompileDirectCountedPower(power, "targets-hit", "Targets hit", diagnostics, provider,
                    includeSingleSelfContributions: true);
            // Other Power Sink variants have only the per-foe Endurance return; do not
            // attach the Blaster's fixed self resistance or special grant to that count.
            else if (power.Key.Equals("power:Blaster_Support.Electricity_Manipulation.Power_Sink", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Corruptor_Mu_Mastery.Power_Sink", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Dominator_Mu_Mastery.Power_Sink", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Electricity_Mastery.Power_Sink", StringComparison.OrdinalIgnoreCase))
                CompileDirectCountedPower(power, "foes-drained", "Foes drained", diagnostics, provider,
                    includeSingleSelfContributions: false);
            else if (power.Key.Equals("power:Blaster_Support.Darkness_Manipulation.Dark_Consumption", StringComparison.OrdinalIgnoreCase))
                CompileDirectCountedPower(power, "targets-hit", "Targets hit", diagnostics, provider,
                    includeSingleSelfContributions: false, repeatedAttribute: "Endurance");
            else if (power.Key.EndsWith(".Dark_Melee.Dark_Consumption", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Dark_Mastery.Dark_Consumption", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Dominator_Soul_Mastery.Dark_Consumption", StringComparison.OrdinalIgnoreCase) ||
                     (power.Key.StartsWith("power:Epic.", StringComparison.OrdinalIgnoreCase) &&
                      power.Key.EndsWith(".Soul_Consumption", StringComparison.OrdinalIgnoreCase)))
                CompileDirectCountedPower(power, "targets-hit", "Targets hit", diagnostics, provider,
                    includeSingleSelfContributions: false);
            else if (ReviewedPhalanxPowerKeys.Contains(power.Key))
                CompileNearbyAlliesPower(power, diagnostics, provider);
            else if (power.Key.EndsWith(".Kinetics.Repel", StringComparison.OrdinalIgnoreCase))
                CompilePerRecipientEnduranceCost(power, diagnostics, provider);
            else if (power.Key.EndsWith(".Sonic_Debuff.Sonic__Repulsion", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Sonic_Debuff.Sonic_Repulsion", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Sonic_Resonance.Sonic_Repulsion", StringComparison.OrdinalIgnoreCase))
                ValidateFixedCostSonicRepulsion(power, diagnostics, provider);
            else if (power.Key.EndsWith(".Psionic_Armor.Consume_Psyche", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Psionic_Armor.Devour_Psyche", StringComparison.OrdinalIgnoreCase))
                CompilePsycheInputs(power, records, diagnostics, provider);
            else if (IsArmorSoulTransfer(power.Key) ||
                     power.Key.Equals("power:Epic.Dark_Mastery.Soul_Transfer", StringComparison.OrdinalIgnoreCase))
                CompileSoulTransferInput(power, records, diagnostics, provider);
            else if (power.Key.EndsWith(".Radiation_Armor.Radiation_Therapy", StringComparison.OrdinalIgnoreCase))
                CompileRadiationTherapyInput(power, records, diagnostics, provider);
            else if (power.Key.EndsWith(".Bio_Organic_Armor.Parasitic_Aura", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Bio_Organic_Armor.Parasitic_Leech", StringComparison.OrdinalIgnoreCase))
                CompileBioParasiticInput(power, diagnostics, provider);
            else if (power.Key.EndsWith(".Bio_Organic_Armor.DNA_Siphon", StringComparison.OrdinalIgnoreCase))
                CompileBioDnaSiphonInputs(power, diagnostics, provider);
            else if (power.Key.Equals("power:Controller_Buff.Darkness_Affinity.Soul_Absorption", StringComparison.OrdinalIgnoreCase))
                CompileSoulAbsorptionInput(power, records, diagnostics, provider);
            else if (power.Key is "power:Brute_Melee.Super_Strength.Rage" or
                     "power:Tanker_Melee.Super_Strength.Rage")
                CompileRageOverlapInput(power, diagnostics, provider);
            else if (IsBlindingFeint(power.Key))
                CompileBlindingFeintInput(power, diagnostics, provider);
            else if (IsKineticsSiphonPower(power.Key))
                CompileKineticsSiphonPowerInput(power, records, diagnostics, provider);
            else if (IsTitanDefensiveSweep(power.Key))
                CompileTitanDefensiveSweepInput(power, records, diagnostics, provider);
            else if (IsReviewedRecastPower(power.Key))
                CompileReviewedRecastInput(power, diagnostics, provider);
            else if (power.Key.EndsWith(".Kinetics.Fulcrum_Shift", StringComparison.OrdinalIgnoreCase) ||
                     power.Key.EndsWith(".Kinetics.Kinetic_Transfer", StringComparison.OrdinalIgnoreCase))
                CompileExecutedTransferInput(power, records,
                    "power:Redirects.Kinetics.KineticTransferBuff", "DamageBuff",
                    diagnostics, provider);
            else if (power.Key.EndsWith(".Cold_Domination.Heat_Loss", StringComparison.OrdinalIgnoreCase))
                CompileExecutedTransferInput(power, records,
                    "power:Pets.HeatLoss.Heat_Loss_Buff_Target", "Recovery",
                    diagnostics, provider);

            // Recognize the reviewed per-target Endurance/Recovery source shape
            // without adding a power-name exception for each new archetype variant.
            if (!power.TryGetProperty("planner_inputs", out _))
                CompileSimplePerTargetSelfReturn(power, diagnostics, provider);
        }
    }

    // This is an audit candidate, not an automatic slider. Ordinary Stack's
    // stack_limit is not an overlap ceiling, and the source does not tell a
    // static planner which repeated casts the player intends to maintain.
    // Only selectable clicks with a timed Self stat effect and a plausible
    // recharge window are reported. A reviewed rule or exact diagnostic
    // waiver can then document the chosen planner behavior.
    public static void ReportUnreviewedTimedSelfStackCandidates(
        StagedProviderGraph graph, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        if (provider != ProviderId.Homecoming) return;
        foreach (var power in graph.Records.Where(record =>
                     record.Kind == RecordKind.Power &&
                     record.Visibility == RecordVisibility.Selectable &&
                     ReadString(record, "type") == "Click" &&
                     record.TryGetProperty("effects", out _)))
        {
            var effects = power.Properties.Single(property => property.Name == "effects").Value;
            var bindings = power.TryGetProperty("planner_input_bindings", out var authoredBindings) &&
                           authoredBindings.Kind == DataValueKind.List
                ? authoredBindings.Items
                    .Where(item => ReadString(item, "kind") == "repeat-source-count" &&
                                   DataKeyComparer.Instance.Equals(ReadString(item, "power_key"), power.Key))
                    .Select(item => ReadString(item, "source_selector"))
                    .ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            var recharge = ReadNumber(power, "recharge_time");
            var cast = ReadNumber(power, "activation_time");
            if (recharge <= 0 || cast <= 0) continue;

            var candidates = EnumerateSourceTemplates(effects, "effects")
                .Where(item => IsUnreviewedTimedSelfStack(item.Template, recharge, cast) &&
                               !bindings.Contains(item.Path))
                .Select(item => item.Path)
                .ToArray();
            if (candidates.Length == 0) continue;

            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Information,
                Code = "MRB-POWER-SCENARIO-017",
                Title = "Possible timed Self stack without a planner input",
                Message = $"Review overlapping Self effects at {string.Join(", ", candidates)}. " +
                          "This is a source-shape candidate, not a server stack-cap assertion; " +
                          "add a guarded local input or document an exact approximation/exclusion.",
                Provider = provider,
                RecordKey = power.Key,
                SourcePath = power.SourcePath,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });
        }
    }

    private static bool IsUnreviewedTimedSelfStack(DataValue template, double recharge, double cast)
    {
        if (ReadString(template, "target") != "Self" ||
            ReadString(template, "stack") != "Stack" ||
            ReadString(template, "caster_stack") != "Individual" ||
            ReadString(template, "type") != "Magnitude" ||
            ReadString(template, "aspect") is not ("Current" or "Strength" or "Resistance" or "Maximum"))
            return false;

        var attributes = template.FindObjectProperty("attribs")?.EnumerateStrings().ToArray() ?? [];
        if (attributes.Length == 0 || attributes.Any(attribute =>
                attribute is "Null" or "Grant_Power" or "Execute_Power" or
                    "Create_Entity" or "Translucency" or "Cancel_Effects"))
            return false;

        var duration = ReadString(template, "duration").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();
        return double.TryParse(duration, System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out var seconds) &&
               seconds > 1 &&
               // Use an optimistic recharge bound to avoid reporting ordinary
               // long-recharge clicks, such as Aim, as plausible overlaps.
               recharge / 6d + cast < seconds;
    }

    private static void CompileSimplePerTargetSelfReturn(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        if (!ReadString(power, "type").Equals("Click", StringComparison.OrdinalIgnoreCase) ||
            ReadInteger(power, "max_targets_hit") is < 2 or > 32 ||
            !power.TryGetProperty("effects", out var effects) ||
            effects.Kind != DataValueKind.List || effects.Items.Count != 1)
            return;

        var group = effects.Items[0];
        if (group.Kind != DataValueKind.Object ||
            !string.IsNullOrWhiteSpace(ReadString(group, "requires_expression")) ||
            group.FindObjectProperty("eval_flags")?.IntegerOrDefault() != 0 ||
            group.FindObjectProperty("tags") is { Kind: DataValueKind.List } tags && tags.Items.Count != 0 ||
            group.FindObjectProperty("templates") is not { Kind: DataValueKind.List } templates ||
            templates.Items.Count is < 1 or > 4)
            return;

        // Infer only direct Endurance/Recovery returns with target-only damage
        // children or fixed self children. Other branches and effects need a
        // separate mechanic rule rather than a guessed count slider.
        var childTemplates = group.FindObjectProperty("child_effects") is { Kind: DataValueKind.List } childEffects
            ? EnumerateSourceTemplates(childEffects, "effects[0].child_effects").ToArray()
            : [];
        var fixedChild = childTemplates.Where(item => IsSelfTemplate(item.Template) &&
            IsNumericPlannerTemplate(item.Template) && IsSingleContributionStack(item.Template)).ToArray();
        if (childTemplates.Any(item => !IsTargetDamage(item.Template) &&
            !fixedChild.Any(fixedItem => fixedItem.Path == item.Path))) return;

        var source = EnumerateSourceTemplates(templates, "effects[0].templates").ToArray();
        if (source.Length != templates.Items.Count ||
            source.Count(item => IsTemplateAttribute(item.Template, "Endurance")) != 1 ||
            source.Any(item => !IsSelfTemplate(item.Template) || !IsRepeatableStack(item.Template) ||
                item.Template.FindObjectProperty("attribs")?.EnumerateStrings().Count() != 1 ||
                !(IsTemplateAttribute(item.Template, "Endurance") ||
                  IsTemplateAttribute(item.Template, "Recovery"))))
            return;

        CompileDirectCountedPower(power, "targets-hit", "Targets hit", diagnostics, provider,
            includeSingleSelfContributions: false);
        foreach (var item in fixedChild)
            EnsurePlannerBinding(power, PlannerBinding("targets-hit", "source-presence-count", power.Key, item.Path));
    }

    private static void CompileBioDnaSiphonInputs(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var cap = ReadInteger(power, "max_targets_hit");
        if (cap is < 1 or > 32 ||
            !power.TryGetProperty("effects", out var effects) ||
            effects.Kind != DataValueKind.List || effects.Items.Count != 8)
        {
            ChangedSource();
            return;
        }

        // The first four source branches distinguish living/dead targets; the
        // remaining four are PvE/PvP foe debuffs and must never be counted as
        // owner benefits. Require the reviewed branch and recipient shape so a
        // changed export fails visibly instead of producing a plausible lie.
        string[] requirements =
        [
            "target>Cur.kHitPoints > 0",
            "(target>Cur.kHitPoints > 0) && (Source.Mode?(kDefensiveAdaptation))",
            "target>Cur.kHitPoints == 0",
            "(target>Cur.kHitPoints == 0) && (Source.Mode?(kRestedAdaptation))"
        ];
        string[][] attributes =
        [
            ["Heal_Dmg", "Endurance"],
            ["Heal_Dmg"],
            ["Regeneration", "Recovery"],
            ["Regeneration", "Recovery"]
        ];
        var selected = new List<(string InputKey, string Path)>();
        for (var index = 0; index < effects.Items.Count; index++)
        {
            var group = effects.Items[index];
            var templates = group.FindObjectProperty("templates");
            if (group.Kind != DataValueKind.Object || templates?.Kind != DataValueKind.List ||
                index < 4 && ReadString(group, "requires_expression") != requirements[index])
            {
                ChangedSource();
                return;
            }

            var self = templates.Items.Select((template, templateIndex) => (Template: template, Index: templateIndex))
                .Where(item => IsSelfTemplate(item.Template)).ToArray();
            if (index >= 4)
            {
                if (self.Length != 0)
                {
                    ChangedSource();
                    return;
                }
                continue;
            }

            if (self.Length != attributes[index].Length ||
                self.Any(item => !IsRepeatableStack(item.Template) ||
                    !IsNumericPlannerTemplate(item.Template) ||
                    item.Template.FindObjectProperty("attribs")?.EnumerateStrings().Count() != 1) ||
                attributes[index].Any(attribute =>
                    self.Count(item => IsTemplateAttribute(item.Template, attribute)) != 1))
            {
                ChangedSource();
                return;
            }

            foreach (var item in self)
                selected.Add((index < 2 ? "living-foes" : "defeated-foes",
                    $"effects[{index}].templates[{item.Index}]"));
        }

        const string groupKey = "dna-siphon-targets";
        EnsurePlannerInput(power, PlannerInput("living-foes", "Living foes", "targets-affected", power.Key,
            0, cap, 1, 1, string.Empty, groupKey, cap));
        EnsurePlannerInput(power, PlannerInput("defeated-foes", "Defeated", "targets-affected", power.Key,
            0, cap, 0, 1, string.Empty, groupKey, cap));
        foreach (var item in selected)
            EnsurePlannerBinding(power, PlannerBinding(item.InputKey, "repeat-source-count", power.Key, item.Path));
        // The fixed foe damage remains DNA Siphon's headline; the count-bound
        // living/dead self benefits are secondary Info results.
        SetProperty(power, "planner_primary_outcome_family", DataValue.From("Damage"));

        void ChangedSource() => AddScenarioDiagnostic(power, provider, diagnostics,
            "MRB-POWER-SCENARIO-009", "DNA Siphon's living/dead target branches changed; review the linked counts.");
    }

    private static void CompileSoulAbsorptionInput(
        PackageRecord power, IReadOnlyDictionary<string, PackageRecord> records,
        ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        const string entityKey = "entity:Pets_SoulAbsorptionBuff";
        const string payloadKey = "power:Pets.SoulAbsorptionBuff.Soul_Absorption";
        var cap = ReadInteger(power, "max_targets_hit");
        var affected = power.TryGetProperty("targets_affected", out var targets)
            ? targets.EnumerateStrings().ToArray() : [];
        var autohit = power.TryGetProperty("targets_autohit", out var automatic)
            ? automatic.EnumerateStrings().ToArray() : [];
        if (cap is < 1 or > 32 ||
            affected.Length != 2 || !affected.Contains("Foe (Alive)") || !affected.Contains("Foe (Dead)") ||
            autohit.Length != 1 || autohit[0] != "Foe (Dead)" ||
            !power.References.Any(reference => reference.Relation == "summon-entity" &&
                DataKeyComparer.Instance.Equals(reference.TargetKey, entityKey)) ||
            !records.TryGetValue(entityKey, out var entity) || entity.Kind != RecordKind.Entity ||
            ReadInteger(entity, "pet_commandability") is not (0 or -1) ||
            !ReadString(entity, "ai_config").Equals("Pets_Ignore", StringComparison.OrdinalIgnoreCase) ||
            !entity.References.Any(reference => reference.Relation == "entity-power" &&
                DataKeyComparer.Instance.Equals(reference.TargetKey, payloadKey)) ||
            !records.TryGetValue(payloadKey, out var payload) || payload.Kind != RecordKind.Power ||
            !ReadString(payload, "type").Equals("Auto", StringComparison.OrdinalIgnoreCase) ||
            !payload.TryGetProperty("targets_affected", out var allies) ||
            !allies.EnumerateStrings().SequenceEqual(["Ally (Alive)"]) ||
            !power.TryGetProperty("effects", out var rootEffects) || rootEffects.Kind != DataValueKind.List ||
            rootEffects.Items.Count != 2 ||
            !IsSoulAbsorptionSpawn(rootEffects.Items[0], entityKey) ||
            ReadString(rootEffects.Items[1], "requires_expression") != "target>Cur.kHitPoints > 0" ||
            rootEffects.Items[1].FindObjectProperty("templates") is not { Kind: DataValueKind.List, Items.Count: 1 } foeTemplates ||
            !IsTemplateAttribute(foeTemplates.Items[0], "ToHit") ||
            ReadString(foeTemplates.Items[0], "target") != "AnyAffected" ||
            !payload.TryGetProperty("effects", out var effects) || effects.Kind != DataValueKind.List ||
            effects.Items.Count != 1)
        {
            ChangedSource();
            return;
        }

        var group = effects.Items[0];
        var templates = group.FindObjectProperty("templates");
        if (ReadString(group, "requires_expression") != string.Empty ||
            ReadString(group, "is_pvp") != "EITHER" ||
            templates?.Kind != DataValueKind.List || templates.Items.Count != 4)
        {
            ChangedSource();
            return;
        }

        string[] attributes = ["Regeneration", "Recovery", "Regeneration", "Recovery"];
        string[] stacks = ["Ignore", "Ignore", "Stack", "Stack"];
        for (var index = 0; index < templates.Items.Count; index++)
        {
            var template = templates.Items[index];
            if (!IsTemplateAttribute(template, attributes[index]) ||
                template.FindObjectProperty("attribs")?.EnumerateStrings().Count() != 1 ||
                ReadString(template, "target") != "AnyAffected" ||
                !ReadString(template, "stack").Equals(stacks[index], StringComparison.OrdinalIgnoreCase) ||
                ReadString(template, "duration") != "45 seconds")
            {
                ChangedSource();
                return;
            }
        }

        const string inputKey = "foes-absorbed";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Foes absorbed", "targets-affected", power.Key,
            0, cap, 1, 1, string.Empty));
        for (var index = 0; index < templates.Items.Count; index++)
            EnsurePlannerBinding(power, PlannerBinding(inputKey,
                index < 2 ? "source-presence-count" : "repeat-source-count",
                payload.Key, $"effects[0].templates[{index}]"));

        void ChangedSource() => AddScenarioDiagnostic(power, provider, diagnostics,
            "MRB-POWER-SCENARIO-010", "Soul Absorption's foe-to-pseudo-pet team buff changed; review the affected-foe count.");
    }

    private static bool IsSoulAbsorptionSpawn(DataValue group, string entityKey)
    {
        var templates = group.FindObjectProperty("templates");
        if (ReadString(group, "requires_expression") != string.Empty ||
            ReadString(group, "is_pvp") != "EITHER" ||
            group.FindObjectProperty("child_effects") is { Kind: DataValueKind.List, Items.Count: > 0 } ||
            templates?.Kind != DataValueKind.List || templates.Items.Count != 1)
            return false;
        var spawn = templates.Items[0];
        return IsTemplateAttribute(spawn, "Create_Entity") &&
               ReadString(spawn, "target") == "AnyAffected" &&
               ReadString(spawn.FindObjectProperty("params") ?? DataValue.Null(), "entity_def") ==
                   entityKey["entity:".Length..];
    }

    private static void CompileRageOverlapInput(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        const string inputKey = "overlapping-casts";
        var effects = power.TryGetProperty("effects", out var value) ? value : null;
        var group = effects is { Kind: DataValueKind.List, Items.Count: 1 } ? effects.Items[0] : null;
        var templates = group?.FindObjectProperty("templates");
        var damageTypes = new[]
        {
            "Smashing_Dmg", "Lethal_Dmg", "Fire_Dmg", "Cold_Dmg", "Energy_Dmg",
            "Negative_Energy_Dmg", "Psionic_Dmg", "Toxic_Dmg"
        };
        var valid = ReadString(power, "type") == "Click" &&
                    ReadNumber(power, "recharge_time") == 240d &&
                    ReadNumber(power, "activation_time") == 1.17d &&
                    ReadString(group ?? DataValue.Null(), "requires_expression") == string.Empty &&
                    ReadString(group ?? DataValue.Null(), "is_pvp") == "EITHER" &&
                    group?.FindObjectProperty("child_effects") is not { Kind: DataValueKind.List, Items.Count: > 0 } &&
                    group?.FindObjectProperty("tags") is not { Kind: DataValueKind.List, Items.Count: > 0 } &&
                    templates is { Kind: DataValueKind.List, Items.Count: 5 };
        if (valid)
        {
            var items = templates!.Items;
            valid = Matches(items[0], ["ToHit"], "Current", "Stack") &&
                    Matches(items[1], damageTypes, "Strength", "Stack") &&
                    Matches(items[2], ["Set_Mode"], "Current", "Replace") &&
                    Matches(items[3], damageTypes, "Resistance", "Replace") &&
                    Matches(items[4], ["Recovery"], "Current", "Replace");
        }

        if (!valid)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "MRB-POWER-SCENARIO-011",
                "Rage's 120-second stackable and replacement effects changed; review recast overlap.");
            return;
        }

        var input = PlannerInput(inputKey, "Rage casts", "recast-overlap", power.Key,
            1, 3, 1, 1, string.Empty);
        EnsurePlannerInput(power, DataValue.FromObject(input.Properties.Append(new DataProperty
        {
            Name = "duration_seconds", Value = DataValue.From(120L)
        })));
        EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", power.Key,
            "effects[0].templates[0]"));
        EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", power.Key,
            "effects[0].templates[1]"));

        static bool Matches(DataValue template, string[] attributes, string aspect, string stack) =>
            ReadString(template, "target") == "Self" &&
            ReadString(template, "aspect") == aspect &&
            ReadString(template, "stack") == stack &&
            ReadString(template, "duration") == "120 seconds" &&
            ReadString(template, "caster_stack") == "Individual" &&
            template.FindObjectProperty("attribs")?.EnumerateStrings().SequenceEqual(attributes) == true;
    }

    private static bool IsBlindingFeint(string key) =>
        key.EndsWith(".Dual_Blades.Follow_Up", StringComparison.OrdinalIgnoreCase) &&
        (key.StartsWith("power:Brute_Melee.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Scrapper_Melee.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Tanker_Melee.", StringComparison.OrdinalIgnoreCase));

    private static bool IsArmorSoulTransfer(string key) =>
        key.EndsWith(".Dark_Armor.Soul_Transfer", StringComparison.OrdinalIgnoreCase) &&
        (key.StartsWith("power:Brute_Defense.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Scrapper_Defense.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Sentinel_Defense.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Stalker_Defense.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Tanker_Defense.", StringComparison.OrdinalIgnoreCase));

    private static bool IsTitanDefensiveSweep(string key) =>
        key.EndsWith(".Titan_Weapons.Defensive_Sweep", StringComparison.OrdinalIgnoreCase) &&
        (key.StartsWith("power:Brute_Melee.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Scrapper_Melee.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Tanker_Melee.", StringComparison.OrdinalIgnoreCase));

    private static void CompileTitanDefensiveSweepInput(
        PackageRecord power, IReadOnlyDictionary<string, PackageRecord> records,
        ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var family = power.Key.StartsWith("power:Brute_Melee.", StringComparison.OrdinalIgnoreCase)
            ? "Villain_Pets.Titan_Weapons_Brute"
            : power.Key.StartsWith("power:Tanker_Melee.", StringComparison.OrdinalIgnoreCase)
                ? "Pets.Titan_Weapons_Tanker" : "Pets.Titan_Weapons";
        var fastKey = $"power:{family}.Defensive_Sweep_Fast";
        var slowKey = $"power:{family}.Defensive_Sweep_Slow";
        var refs = power.References.Where(reference =>
            reference.Relation.Equals("redirect", StringComparison.OrdinalIgnoreCase)).ToArray();
        var branches = power.TryGetProperty("redirect", out var redirects) ? redirects : null;
        var valid = ReadString(power, "type") == "Click" &&
                    ReadInteger(power, "max_targets_hit") == 5 &&
                    refs.Length == 2 &&
                    refs.Any(reference => DataKeyComparer.Instance.Equals(reference.TargetKey, fastKey)) &&
                    refs.Any(reference => DataKeyComparer.Instance.Equals(reference.TargetKey, slowKey)) &&
                    branches is { Kind: DataValueKind.List, Items.Count: 2 } &&
                    ReadString(branches.Items[0], "name") == fastKey["power:".Length..] &&
                    ReadString(branches.Items[0], "requires") == "Source.Mode?(kFastMode)" &&
                    ReadString(branches.Items[1], "name") == slowKey["power:".Length..] &&
                    ReadString(branches.Items[1], "requires") == "1";
        var bound = new List<(string PowerKey, string Selector)>();
        foreach (var (key, path, duration, recharge, activation) in new[]
                 {
                     (fastKey, "effects[1].templates[0]", "7.5 seconds", 3d, 1d),
                     (slowKey, "effects[0].templates[0]", "10 seconds", 4d, 2.2d)
                 })
        {
            if (!records.TryGetValue(key, out var payload) ||
                !payload.TryGetProperty("effects", out var effects) || effects.Kind != DataValueKind.List)
            {
                valid = false;
                continue;
            }
            var self = EnumerateSourceTemplates(effects, "effects").Where(item =>
                ReadString(item.Template, "target") == "Self" &&
                ReadString(item.Template, "stack") == "Stack" &&
                ReadString(item.Template, "caster_stack") == "Individual" &&
                ReadString(item.Template, "duration") != "0 seconds").ToArray();
            valid &= ReadString(payload, "type") == "Click" &&
                     ReadInteger(payload, "max_targets_hit") == 5 &&
                     ReadNumber(payload, "recharge_time") == recharge &&
                     ReadNumber(payload, "activation_time") == activation &&
                     self.Length == 1 && self[0].Path == path &&
                     ReadString(self[0].Template, "duration") == duration &&
                     ReadString(self[0].Template, "aspect") == "Current" &&
                     self[0].Template.FindObjectProperty("attribs")?
                         .EnumerateStrings().SequenceEqual(["Melee", "Smashing"]) == true;
            if (self.Length == 1) bound.Add((key, self[0].Path));
        }
        if (!valid || bound.Count != 2)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "MRB-POWER-SCENARIO-016",
                "Titan Defensive Sweep's fast/slow defense source changed; review its application control.");
            return;
        }

        // The released 3.8 Homecoming planner offered 1–5 applications. This
        // is a selected planning scenario, not a server cap or one timing
        // estimate: fast and slow payloads have different buff durations.
        const string inputKey = "defense-applications";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Defense applications", "application-count",
            power.Key, 1, 5, 1, 1, string.Empty));
        foreach (var (key, selector) in bound)
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", key, selector));
    }

    private static void CompileSoulTransferInput(
        PackageRecord power, IReadOnlyDictionary<string, PackageRecord> records,
        ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        const string aliveKey = "power:Redirects.Dark_Armor.Soul_Transfer";
        const string defeatedKey = "power:Redirects.Dark_Armor.Soul_Transfer_Dead";
        var armor = IsArmorSoulTransfer(power.Key);
        var sources = armor
            ? new[] { records.GetValueOrDefault(aliveKey), records.GetValueOrDefault(defeatedKey) }
            : new[] { power };
        var references = power.References.Where(reference =>
            reference.Relation.Equals("redirect", StringComparison.OrdinalIgnoreCase)).ToArray();
        var redirects = power.TryGetProperty("redirect", out var branches) ? branches : null;
        var valid = ReadString(power, "type") == "Click" &&
                    ReadInteger(power, "max_targets_hit") == 10 &&
                    (!armor || references.Length == 2 &&
                        references.Any(reference => DataKeyComparer.Instance.Equals(reference.TargetKey, aliveKey)) &&
                        references.Any(reference => DataKeyComparer.Instance.Equals(reference.TargetKey, defeatedKey)) &&
                        redirects is { Kind: DataValueKind.List, Items.Count: 2 } &&
                        ReadString(redirects.Items[0], "name") == "Redirects.Dark_Armor.Soul_Transfer" &&
                        ReadString(redirects.Items[0], "requires") == "source>Cur.kHitPoints > 0" &&
                        ReadString(redirects.Items[1], "name") == "Redirects.Dark_Armor.Soul_Transfer_Dead" &&
                        ReadString(redirects.Items[1], "requires") == "1");
        var bound = new List<(string PowerKey, string Selector)>();
        foreach (var source in sources)
        {
            if (source?.TryGetProperty("effects", out var effects) != true ||
                effects.Kind != DataValueKind.List || ReadInteger(source, "max_targets_hit") != 10)
            {
                valid = false;
                continue;
            }
            var templates = EnumerateSourceTemplates(effects, "effects").ToArray();
            var heal = templates.Where(item => item.Template.FindObjectProperty("attribs")?
                .EnumerateStrings().SequenceEqual(["Heal_Dmg"]) == true && IsVariable(item.Template)).ToArray();
            var endurance = templates.Where(item => item.Template.FindObjectProperty("attribs")?
                .EnumerateStrings().SequenceEqual(["Endurance"]) == true && IsVariable(item.Template)).ToArray();
            var expectedHeal = armor
                ? "effects[0].child_effects[1].child_effects[1].child_effects[2].templates[2]"
                : "effects[0].templates[1]";
            var expectedEndurance = armor
                ? "effects[0].child_effects[1].child_effects[1].child_effects[2].templates[1]"
                : "effects[0].templates[2]";
            valid &= heal.Length == 1 && heal[0].Path == expectedHeal &&
                     endurance.Length == 1 && endurance[0].Path == expectedEndurance;
            if (heal.Length == 1 && endurance.Length == 1)
            {
                bound.Add((source.Key, heal[0].Path));
                bound.Add((source.Key, endurance[0].Path));
            }
        }
        if (!valid || bound.Count != (armor ? 4 : 2))
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "MRB-POWER-SCENARIO-015",
                "Soul Transfer's alive/defeated heal or Endurance source changed; review its foe-count control.");
            return;
        }

        const string inputKey = "targets-hit";
        EnsurePlannerInput(power, PlannerInput(inputKey,
            armor ? "Foes hit while defeated" : "Foes hit",
            "targets-affected", power.Key, armor ? 0 : 1, 10, 1, 1, string.Empty));
        foreach (var (powerKey, selector) in bound)
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", powerKey, selector));

        static bool IsVariable(DataValue template) =>
            ReadString(template, "target") == "Self" &&
            ReadString(template, "aspect") == "Absolute" &&
            ReadString(template, "stack") == "Stack" &&
            ReadString(template, "caster_stack") == "Individual";
    }

    private static bool IsKineticsSiphonPower(string key) =>
        key.EndsWith(".Kinetics.Siphon_Power", StringComparison.OrdinalIgnoreCase) &&
        (key.StartsWith("power:Controller_Buff.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Corruptor_Buff.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Defender_Buff.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Mastermind_Buff.", StringComparison.OrdinalIgnoreCase));

    private static void CompileKineticsSiphonPowerInput(
        PackageRecord power, IReadOnlyDictionary<string, PackageRecord> records,
        ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        const string payloadKey = "power:Redirects.Kinetics.SiphonPower";
        records.TryGetValue(payloadKey, out var payload);
        var shellEffects = power.TryGetProperty("effects", out var direct) ? direct : null;
        var payloadEffects = payload?.TryGetProperty("effects", out var executed) == true ? executed : null;
        var directTemplates = shellEffects?.Kind == DataValueKind.List
            ? EnumerateSourceTemplates(shellEffects, "effects").ToArray() : [];
        var executedTemplates = payloadEffects?.Kind == DataValueKind.List
            ? EnumerateSourceTemplates(payloadEffects, "effects").ToArray() : [];
        var damageTypes = new[] { "Smashing_Dmg", "Lethal_Dmg", "Fire_Dmg", "Cold_Dmg",
            "Energy_Dmg", "Negative_Energy_Dmg", "Psionic_Dmg", "Toxic_Dmg" };
        var valid = ReadString(power, "type") == "Click" &&
                    ReadNumber(power, "recharge_time") == 20d &&
                    ReadNumber(power, "activation_time") == 1.93d &&
                    shellEffects is { Kind: DataValueKind.List, Items.Count: 1 } &&
                    payloadEffects is { Kind: DataValueKind.List, Items.Count: 1 } &&
                    directTemplates.Select(item => item.Path).SequenceEqual(
                        ["effects[0].templates[0]", "effects[0].templates[1]"]) &&
                    executedTemplates.Select(item => item.Path).SequenceEqual(["effects[0].templates[0]"]) &&
                    ReadString(shellEffects.Items[0], "requires_expression") == string.Empty &&
                    ReadString(payloadEffects.Items[0], "requires_expression") == string.Empty &&
                    ReadString(shellEffects.Items[0], "is_pvp") == "EITHER" &&
                    ReadString(payloadEffects.Items[0], "is_pvp") == "EITHER" &&
                    IsBuff(directTemplates.ElementAtOrDefault(0).Template, "AnyAffected", "Ranged_Debuff_Dam") &&
                    IsBuff(executedTemplates.ElementAtOrDefault(0).Template, "AnyAffected", "Ranged_Buff_Dmg") &&
                    directTemplates.ElementAtOrDefault(0).Template.FindObjectProperty("attribs")?
                        .EnumerateStrings().SequenceEqual(damageTypes) == true &&
                    executedTemplates.ElementAtOrDefault(0).Template.FindObjectProperty("attribs")?
                        .EnumerateStrings().SequenceEqual(damageTypes) == true &&
                    IsExecute(directTemplates.ElementAtOrDefault(1).Template);
        if (!valid)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "MRB-POWER-SCENARIO-014",
                "Siphon Power's foe debuff or redirected team buff changed; review its overlap control.");
            return;
        }

        const string inputKey = "overlapping-casts";
        var input = PlannerInput(inputKey, "Siphon Power applications", "recast-overlap", power.Key,
            1, 4, 1, 1, string.Empty);
        EnsurePlannerInput(power, DataValue.FromObject(input.Properties.Append(new DataProperty
        {
            Name = "duration_seconds", Value = DataValue.From(30L)
        })));
        EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", power.Key,
            "effects[0].templates[0]"));
        EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", payloadKey,
            "effects[0].templates[0]"));

        static bool IsBuff(DataValue? template, string target, string table) =>
            template is not null && ReadString(template, "target") == target &&
            ReadString(template, "table") == table &&
            ReadString(template, "aspect") == "Strength" &&
            ReadString(template, "stack") == "Stack" &&
            ReadString(template, "caster_stack") == "Individual" &&
            ReadString(template, "duration") == "30 seconds";

        static bool IsExecute(DataValue? template) =>
            template is not null && ReadString(template, "target") == "Self" &&
            ReadString(template, "duration") == "0 seconds" &&
            template.FindObjectProperty("attribs")?.EnumerateStrings().SequenceEqual(["Execute_Power"]) == true &&
            template.FindObjectProperty("params")?.FindObjectProperty("power_names")?
                .EnumerateStrings().SequenceEqual(["Redirects.Kinetics.SiphonPower"]) == true;
    }

    private static void CompileBlindingFeintInput(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var effects = power.TryGetProperty("effects", out var source) ? source : null;
        var templates = effects?.Kind == DataValueKind.List
            ? EnumerateSourceTemplates(effects, "effects").ToArray()
            : [];
        var candidates = templates.Where(item =>
            ReadString(item.Template, "target") == "Self" &&
            ReadString(item.Template, "stack") == "Stack" &&
            ReadString(item.Template, "duration") == "10 seconds").ToArray();
        var expectedBaseGroup = power.Key.StartsWith("power:Scrapper_Melee.", StringComparison.OrdinalIgnoreCase)
            ? 5 : 2;
        var expectedPaths = new[]
        {
            $"effects[{expectedBaseGroup}].templates[0]",
            $"effects[{expectedBaseGroup}].templates[1]",
            $"effects[{expectedBaseGroup}].templates[2]",
            $"effects[{expectedBaseGroup + 1}].templates[0]",
            $"effects[{expectedBaseGroup + 1}].templates[1]"
        };
        var valid = ReadString(power, "type") == "Click" &&
                    ReadNumber(power, "recharge_time") == 12d &&
                    ReadNumber(power, "activation_time") == 1.2d &&
                    effects is { Kind: DataValueKind.List } &&
                    candidates.Select(item => item.Path).SequenceEqual(expectedPaths) &&
                    templates.Count(item => ReadString(item.Template, "target") == "Self" &&
                        ReadString(item.Template, "stack") == "Stack" &&
                        ReadString(item.Template, "duration") != "0 seconds") == 5 &&
                    candidates.All(item => ReadString(item.Template, "caster_stack") == "Individual") &&
                    ValidGroup(expectedBaseGroup, string.Empty) &&
                    ValidGroup(expectedBaseGroup + 1, "Source.Mode?(kDD_StatusMode_2)") &&
                    IsAttributes(candidates.ElementAtOrDefault(0).Template, "Current", "ToHit") &&
                    IsAttributes(candidates.ElementAtOrDefault(1).Template, "Strength",
                        "Smashing_Dmg", "Fire_Dmg", "Cold_Dmg", "Energy_Dmg",
                        "Negative_Energy_Dmg", "Psionic_Dmg", "Toxic_Dmg") &&
                    IsAttributes(candidates.ElementAtOrDefault(2).Template, "Strength", "Lethal_Dmg") &&
                    IsAttributes(candidates.ElementAtOrDefault(3).Template, "Current", "ToHit") &&
                    IsAttributes(candidates.ElementAtOrDefault(4).Template, "Strength",
                        "Smashing_Dmg", "Lethal_Dmg", "Fire_Dmg", "Cold_Dmg", "Energy_Dmg",
                        "Negative_Energy_Dmg", "Psionic_Dmg", "Toxic_Dmg");
        if (!valid)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "MRB-POWER-SCENARIO-013",
                "Blinding Feint's conditional timed buffs changed; review its recast control.");
            return;
        }

        const string inputKey = "overlapping-casts";
        var input = PlannerInput(inputKey, "Blinding Feint casts", "recast-overlap", power.Key,
            1, 2, 1, 1, string.Empty);
        EnsurePlannerInput(power, DataValue.FromObject(input.Properties.Append(new DataProperty
        {
            Name = "duration_seconds", Value = DataValue.From(10L)
        })));
        foreach (var item in candidates)
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", power.Key, item.Path));

        bool ValidGroup(int index, string requirement)
        {
            var group = effects!.Items[index];
            return ReadString(group, "is_pvp") == "EITHER" &&
                   ReadString(group, "requires_expression") == requirement &&
                   group.FindObjectProperty("tags") is not { Kind: DataValueKind.List, Items.Count: > 0 } &&
                   group.FindObjectProperty("child_effects") is not { Kind: DataValueKind.List, Items.Count: > 0 };
        }

        static bool IsAttributes(DataValue? template, string aspect, params string[] attributes) =>
            template is not null && ReadString(template, "aspect") == aspect &&
            template.FindObjectProperty("attribs")?.EnumerateStrings().SequenceEqual(attributes) == true;
    }

    private static bool IsReviewedRecastPower(string key) =>
        key.EndsWith(".Shield_Defense.Battle_Agility", StringComparison.OrdinalIgnoreCase) &&
        (key.StartsWith("power:Brute_Defense.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Scrapper_Defense.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Tanker_Defense.", StringComparison.OrdinalIgnoreCase)) ||
        (key.EndsWith(".Broad_Sword.Parry", StringComparison.OrdinalIgnoreCase) ||
         key.EndsWith(".Katana.Parry", StringComparison.OrdinalIgnoreCase) ||
         key.EndsWith(".Ninja_Sword.Parry", StringComparison.OrdinalIgnoreCase)) &&
        (key.StartsWith("power:Brute_Melee.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Scrapper_Melee.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Stalker_Melee.", StringComparison.OrdinalIgnoreCase)) ||
        key.EndsWith(".Claws.Follow_Up", StringComparison.OrdinalIgnoreCase) &&
        (key.StartsWith("power:Brute_Melee.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Scrapper_Melee.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Tanker_Melee.", StringComparison.OrdinalIgnoreCase)) ||
        key.EndsWith(".Kinetics.Siphon_Speed", StringComparison.OrdinalIgnoreCase) &&
        (key.StartsWith("power:Controller_Buff.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Corruptor_Buff.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Defender_Buff.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Mastermind_Buff.", StringComparison.OrdinalIgnoreCase));

    // These ceilings are documented planner ranges from the released 3.8.0.0
    // Homecoming I12.mhd, not assertions about a server-side StackLimit field.
    // Bind only the timed self Stack templates: damage, foe debuffs, critical
    // children, and Replace templates must remain one application per use.
    private static void CompileReviewedRecastInput(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var key = power.Key;
        var activeDefense = key.EndsWith(".Shield_Defense.Battle_Agility", StringComparison.OrdinalIgnoreCase);
        var parry = key.EndsWith(".Parry", StringComparison.OrdinalIgnoreCase);
        var followUp = key.EndsWith(".Claws.Follow_Up", StringComparison.OrdinalIgnoreCase);
        var speed = key.EndsWith(".Kinetics.Siphon_Speed", StringComparison.OrdinalIgnoreCase);
        var duration = activeDefense ? 120 : speed ? 60 : 10;
        var maximum = followUp && !key.StartsWith("power:Tanker_Melee.", StringComparison.OrdinalIgnoreCase)
            ? 2 : 3;
        var recharge = activeDefense ? 200d : parry ? 3d : followUp ? 12d : 60d;
        var activation = activeDefense ? 1.5d : parry ? 1.33d : followUp ? 0.83d : 1.93d;
        var expected = activeDefense
            ? key.StartsWith("power:Scrapper_Defense.", StringComparison.OrdinalIgnoreCase) ? 7 : 8
            : followUp ? 2 : speed ? 3 : 1;
        var groupCount = activeDefense ? 3 : speed ? 3 : -1;
        var effects = power.TryGetProperty("effects", out var source) ? source : null;
        var allTemplates = effects?.Kind == DataValueKind.List
            ? EnumerateSourceTemplates(effects, "effects").ToArray()
            : [];
        var candidates = allTemplates
            .Where(item =>
                ReadString(item.Template, "target") == "Self" &&
                ReadString(item.Template, "stack") == "Stack" &&
                ReadString(item.Template, "duration") == $"{duration} seconds" &&
                ReadString(item.Template, "caster_stack") == "Individual").ToArray();
        var valid = ReadString(power, "type") == "Click" &&
                    ReadNumber(power, "recharge_time") == recharge &&
                    ReadNumber(power, "activation_time") == activation &&
                    (groupCount < 0 || effects!.Items.Count == groupCount) &&
                    candidates.Length == expected &&
                    allTemplates.Count(item => ReadString(item.Template, "target") == "Self" &&
                        ReadString(item.Template, "stack") == "Stack" &&
                        ReadString(item.Template, "duration") != "0 seconds") == expected &&
                    candidates.All(item => IsReviewedRecastTemplate(item.Template) && ValidGroup(item.Path)) &&
                    (!activeDefense ||
                     effects!.Items[0].FindObjectProperty("templates")?.Items.Count == expected - 4 &&
                     effects.Items[1].FindObjectProperty("templates")?.Items.Count == 5 &&
                     effects.Items[2].FindObjectProperty("templates")?.Items.Count == 1) &&
                    (!speed || candidates.All(item => item.Path.StartsWith("effects[0].templates[", StringComparison.Ordinal)));
        if (!valid)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "MRB-POWER-SCENARIO-012",
                "A reviewed recast power changed its timed self-stack source shape; review its overlap control.");
            return;
        }

        const string inputKey = "overlapping-casts";
        var label = activeDefense ? "Active Defense casts" : parry ? "Parry casts" :
            followUp ? "Follow Up casts" : "Siphon Speed casts";
        var input = PlannerInput(inputKey, label, "recast-overlap", key, 1, maximum, 1, 1, string.Empty);
        EnsurePlannerInput(power, DataValue.FromObject(input.Properties.Append(new DataProperty
        {
            Name = "duration_seconds", Value = DataValue.From((long)duration)
        })));
        foreach (var item in candidates)
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", key, item.Path));

        bool IsReviewedRecastTemplate(DataValue template)
        {
            var attribs = template.FindObjectProperty("attribs")?.EnumerateStrings().ToArray() ?? [];
            var aspect = ReadString(template, "aspect");
            if (attribs.Length == 0) return false;
            if (activeDefense)
                return attribs.SequenceEqual(["Base_Defense"]) && aspect == "Resistance" ||
                       attribs.All(attribute => new[] { "Confused", "Terrorized", "Held", "Stunned", "Sleep", "Immobilized" }.Contains(attribute)) && aspect is "Current" or "Resistance" ||
                       attribs.SequenceEqual(["Knockup", "Knockback", "Repel"]) && aspect is "Current" or "Resistance";
            if (parry)
                return attribs.SequenceEqual(["Melee", "Lethal"]) && aspect == "Current";
            if (followUp)
                return attribs.SequenceEqual(["ToHit"]) && aspect == "Current" ||
                       attribs.SequenceEqual(["Smashing_Dmg", "Lethal_Dmg", "Fire_Dmg", "Cold_Dmg",
                           "Energy_Dmg", "Negative_Energy_Dmg", "Psionic_Dmg", "Toxic_Dmg"]) && aspect == "Strength";
            return attribs.Length == 1 && new[] { "RunningSpeed", "FlyingSpeed", "RechargeTime" }.Contains(attribs[0]) &&
                   aspect == (attribs[0] == "RechargeTime" ? "Strength" : "Current");
        }

        bool ValidGroup(string selector)
        {
            var close = selector.IndexOf(']');
            if (!selector.StartsWith("effects[", StringComparison.Ordinal) || close < 8 ||
                !int.TryParse(selector.AsSpan(8, close - 8), out var index) ||
                index < 0 || index >= effects!.Items.Count) return false;
            var group = effects.Items[index];
            var expectedPvp = activeDefense
                ? index switch { 0 => "PVE_ONLY", 1 => "PVP_ONLY", 2 => "EITHER", _ => string.Empty }
                : "EITHER";
            return ReadString(group, "is_pvp") == expectedPvp &&
                   ReadString(group, "requires_expression") == string.Empty &&
                   group.FindObjectProperty("tags") is not { Kind: DataValueKind.List, Items.Count: > 0 } &&
                   group.FindObjectProperty("child_effects") is not { Kind: DataValueKind.List, Items.Count: > 0 };
        }
    }

    private static bool IsAdaptiveControlPower(string key) =>
        (key.StartsWith("power:Controller_Control.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Dominator_Control.", StringComparison.OrdinalIgnoreCase)) &&
        AdaptiveControlPowerSuffixes.Any(suffix => key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

    private static bool IsTimedDestinyPower(string key)
    {
        const string prefix = "power:Incarnate.Destiny.";
        if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        var name = key[prefix.Length..];
        // These two Rebirth roots contain only an immediate heal.
        if (name.Equals("Rebirth_Core_Invocation", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Rebirth_Invocation", StringComparison.OrdinalIgnoreCase)) return false;
        return name.StartsWith("Ageless_", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("Barrier_", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("Clarion_", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("Rebirth_", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsKineticPowerSiphon(string key) =>
        key.EndsWith(".Kinetic_Attack.Power_Siphon", StringComparison.OrdinalIgnoreCase) &&
        (key.StartsWith("power:Brute_Melee.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Scrapper_Melee.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Tanker_Melee.", StringComparison.OrdinalIgnoreCase));

    private static bool IsMeleeHybridPower(string key) =>
        key.StartsWith("power:Incarnate.Hybrid.Melee_Genome_", StringComparison.OrdinalIgnoreCase);

    private static bool IsAssaultHybridStackPower(string key) => key is
        "power:Incarnate.Hybrid.Assault_Genome" or
        "power:Incarnate.Hybrid.Assault_Core_Genome" or
        "power:Incarnate.Hybrid.Assault_Core_Embodiment" or
        "power:Incarnate.Hybrid.Assault_Partial_Core_Graft" or
        "power:Incarnate.Hybrid.Assault_Partial_Radial_Graft" or
        "power:Incarnate.Hybrid.Assault_Total_Core_Graft";

    private static bool IsCountedBioAdaptation(string key) =>
        key.EndsWith(".Bio_Organic_Armor.Adaptation", StringComparison.OrdinalIgnoreCase) &&
        (key.StartsWith("power:Brute_Defense.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Scrapper_Defense.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Tanker_Defense.", StringComparison.OrdinalIgnoreCase));

    private static bool IsStygianRestoration(string key) => key is
        "power:Warshade_Defensive.Umbral_Aura.Stygian_Circle" or
        "power:Warshade_Defensive.Umbral_Aura.Stygian_Return";

    private static bool IsMementoMori(string key) =>
        key.EndsWith(".Psionic_Armor.Memento_Mori", StringComparison.OrdinalIgnoreCase) &&
        (key.StartsWith("power:Brute_Defense.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Scrapper_Defense.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Tanker_Defense.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Stalker_Defense.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Sentinel_Defense.", StringComparison.OrdinalIgnoreCase));

    private static bool IsMarineAffinityPower(string key, string name) =>
        key.EndsWith($".Marine_Affinity.{name}", StringComparison.OrdinalIgnoreCase) &&
        (key.StartsWith("power:Controller_Buff.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Corruptor_Buff.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Defender_Buff.", StringComparison.OrdinalIgnoreCase) ||
         key.StartsWith("power:Mastermind_Buff.", StringComparison.OrdinalIgnoreCase));

    private static void CompileShiftingTidesInput(
        PackageRecord power, IReadOnlyDictionary<string, PackageRecord> records,
        ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        const string buffKey = "power:Temporary_Powers.Temporary_Powers.Rising_Tide";
        const string trigger = "entref target> entref source> eq ! target.isFriend? ! && kShiftingTides target.mode? &&";
        var groups = power.TryGetProperty("effects", out var sourceEffects) &&
                     sourceEffects.Kind == DataValueKind.List
            ? EnumerateTemplateGroups(sourceEffects).ToArray() : [];
        records.TryGetValue(buffKey, out var buff);
        var buffEffects = buff != null && buff.TryGetProperty("effects", out var sourceBuffEffects)
            ? sourceBuffEffects : null;
        var grants = groups.Where(item => IsTemplateAttribute(item.Template, "Grant_Power") &&
                                         ReadString(item.Template, "target") == "Self").ToArray();
        var valid = ReadString(power, "type") == "Toggle" &&
                    grants.Length == 1 && grants[0].Requires == trigger &&
                    ReadString(grants[0].Template, "stack") == "StackThenIgnore" &&
                    grants[0].Template.FindObjectProperty("stack_limit")?.IntegerOrDefault() == 10 &&
                    grants[0].Template.FindObjectProperty("params")?.FindObjectProperty("power_names")?
                        .EnumerateStrings().SequenceEqual(["Temporary_Powers.Temporary_Powers.Rising_Tide"]) == true &&
                    buff != null &&
                    ReferencesTransitively(power, buffKey, records) &&
                    buffEffects is { Kind: DataValueKind.List, Items.Count: 1 };
        var templates = valid ? EnumerateSourceTemplates(buffEffects!, "effects").ToArray() : [];
        valid &= templates.Length == 4 &&
                 templates[0].Path == "effects[0].templates[0]" &&
                 templates[1].Path == "effects[0].templates[1]" &&
                 templates[2].Path == "effects[0].templates[2]" &&
                 templates[3].Path == "effects[0].templates[3]" &&
                 templates.All(item => ReadString(item.Template, "stack") == "StackThenIgnore" &&
                     item.Template.FindObjectProperty("stack_limit")?.IntegerOrDefault() == 10) &&
                 templates[0].Template.FindObjectProperty("attribs")?.EnumerateStrings().Count() == 8 &&
                 templates[0].Template.FindObjectProperty("scale")?.NumberOrDefault() == 0.24d &&
                 IsTemplateAttribute(templates[1].Template, "ToHit") &&
                 templates[1].Template.FindObjectProperty("scale")?.NumberOrDefault() == 0.08d &&
                 IsTemplateAttribute(templates[2].Template, "RechargeTime") &&
                 templates[2].Template.FindObjectProperty("scale")?.NumberOrDefault() == 0.02d &&
                 IsSelfTemplate(templates[3].Template) &&
                 IsTemplateAttribute(templates[3].Template, "Global_Chance_Mod") &&
                 templates[3].Template.FindObjectProperty("scale")?.NumberOrDefault() == 0.025d;
        if (!valid)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "HC-RISING-TIDE-002",
                "Shifting Tides' self grant or ten-stack Rising Tide payload changed source shape.");
            return;
        }

        const string inputKey = "rising-tide-stacks";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Your Rising Tide stacks", "existing-stacks",
            power.Key, 0, 10, 0, 1, string.Empty));
        EnsurePlannerBinding(power, PlannerBinding(inputKey, "assumed-self-grant", power.Key,
            grants[0].Path, grantedPowerKey: buffKey));
        foreach (var item in templates)
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", buffKey,
                item.Path, copyLimit: 10));
    }

    private static void CompileMarineBrineStackEffect(
        PackageRecord power, IReadOnlyDictionary<string, PackageRecord> records,
        ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        const string buffKey = "power:Temporary_Powers.Temporary_Powers.Rising_Tide";
        const string timerKey = "power:Redirects.Marine_Affinity.Rising_Tide";
        var activation = power.TryGetProperty("activation_effects", out var activations) ? activations : null;
        records.TryGetValue(timerKey, out var timer);
        var timerEffects = timer != null && timer.TryGetProperty("activation_effects", out var sourceTimerEffects)
            ? sourceTimerEffects : null;
        var valid = ReadString(power, "type") == "Click" &&
                    ReadNumber(power, "recharge_time") == 60d &&
                    activation is { Kind: DataValueKind.List, Items.Count: 1 } &&
                    ReadString(activation.Items[0], "requires_expression") ==
                    "source.ownPowerNum?(Temporary_Powers.Temporary_Powers.Rising_Tide) >= 1" &&
                    activation.Items[0].FindObjectProperty("templates") is { Kind: DataValueKind.List, Items.Count: 1 } wrappers &&
                    IsTemplateAttribute(wrappers.Items[0], "Execute_Power") &&
                    wrappers.Items[0].FindObjectProperty("params")?.FindObjectProperty("power_names")?
                        .EnumerateStrings().SequenceEqual(["Redirects.Marine_Affinity.Rising_Tide"]) == true &&
                    timer != null &&
                    ReferencesTransitively(power, timerKey, records) &&
                    timerEffects is { Kind: DataValueKind.List, Items.Count: 3 };
        var expectedRequires = new[]
        {
            "source.ownPowerNum?(Temporary_Powers.Temporary_Powers.Rising_Tide) == 1",
            "source.ownPowerNum?(Temporary_Powers.Temporary_Powers.Rising_Tide) == 2",
            "source.ownPowerNum?(Temporary_Powers.Temporary_Powers.Rising_Tide) >= 3"
        };
        if (valid)
            for (var index = 0; index < 3; index++)
            {
                var group = timerEffects!.Items[index];
                var templates = group.FindObjectProperty("templates");
                valid &= ReadString(group, "requires_expression") == expectedRequires[index] &&
                         templates is { Kind: DataValueKind.List, Items.Count: 2 } &&
                         IsSelfTemplate(templates.Items[0]) &&
                         IsTemplateAttribute(templates.Items[0], "Recharge_Power") &&
                         templates.Items[0].FindObjectProperty("scale")?.NumberOrDefault() == -15d * (index + 1) &&
                         templates.Items[0].FindObjectProperty("flags")?.EnumerateStrings()
                             .Any(flag => flag.StartsWith("AdjustTimer", StringComparison.OrdinalIgnoreCase)) == true &&
                         IsTemplateAttribute(templates.Items[1], "Revoke_Power") &&
                         templates.Items[1].FindObjectProperty("params")?.FindObjectProperty("count")?.IntegerOrDefault() == index + 1;
            }
        if (!valid)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "HC-RISING-TIDE-003",
                "Brine's Rising Tide activation or one-to-three-stack recharge and consumption changed source shape.");
            return;
        }

        EnsurePlannerBinding(power, PlannerBinding(string.Empty, "shared-stack-recharge", timerKey,
            "activation_effects[0].templates[0]", copyLimit: 3, secondsPerFoe: 15d,
            grantedPowerKey: buffKey));
    }

    private static void CompileMementoMoriInput(
        PackageRecord shell, IReadOnlyDictionary<string, PackageRecord> records,
        ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        const string deadKey = "power:Redirects.Psionic_Armor.Memento_Mori_Dead";
        const string aliveKey = "power:Redirects.Psionic_Armor.Memento_Mori";
        var redirects = shell.TryGetProperty("redirect", out var branches) ? branches : null;
        var valid = ReadString(shell, "type") == "Click" &&
                    ReadInteger(shell, "max_targets_hit") == 10 &&
                    ReadNumber(shell, "recharge_time") == 300d &&
                    shell.TryGetProperty("effects", out var shellEffects) &&
                    shellEffects.Kind == DataValueKind.List && shellEffects.Items.Count == 0 &&
                    redirects is { Kind: DataValueKind.List, Items.Count: 2 } &&
                    ReadString(redirects.Items[0], "name") == "Redirects.Psionic_Armor.Memento_Mori_Dead" &&
                    ReadString(redirects.Items[0], "requires") == "source>kHitPoints% == 0" &&
                    ReadString(redirects.Items[1], "name") == "Redirects.Psionic_Armor.Memento_Mori" &&
                    ReadString(redirects.Items[1], "requires") == "1" &&
                    shell.References.Count(reference =>
                        reference.Relation.Equals("redirect", StringComparison.OrdinalIgnoreCase)) == 2 &&
                    shell.References.Any(reference => DataKeyComparer.Instance.Equals(reference.TargetKey, deadKey)) &&
                    shell.References.Any(reference => DataKeyComparer.Instance.Equals(reference.TargetKey, aliveKey));
        var repeated = new List<(string PowerKey, string Selector)>();
        var present = new List<(string PowerKey, string Selector)>();
        foreach (var key in new[] { deadKey, aliveKey })
        {
            if (!records.TryGetValue(key, out var payload) ||
                !payload.TryGetProperty("effects", out var effects) ||
                effects.Kind != DataValueKind.List || effects.Items.Count != 1 ||
                ReadString(payload, "type") != "Click" ||
                ReadInteger(payload, "max_targets_hit") != 10 ||
                ReadNumber(payload, "recharge_time") != 10d)
            {
                valid = false;
                continue;
            }

            var top = effects.Items[0];
            var groups = top.FindObjectProperty("child_effects");
            var templates = EnumerateSourceTemplates(effects, "effects")
                .ToDictionary(item => item.Path, item => item.Template, StringComparer.Ordinal);
            valid &= groups is { Kind: DataValueKind.List, Items.Count: 2 } &&
                     ReadString(groups.Items[0], "requires_expression") == "source>kHitPoints% == 0" &&
                     ReadString(groups.Items[1], "requires_expression") == "source>kHitPoints% > 0" &&
                     templates.Count == 15 &&
                     Matches("effects[0].templates[0]", "Recharge_Power", 290d, "Ignore") &&
                     templates["effects[0].templates[0]"].FindObjectProperty("flags")?.EnumerateStrings()
                         .Any(flag => flag.StartsWith("SetTimer", StringComparison.OrdinalIgnoreCase)) == true &&
                     Matches("effects[0].child_effects[0].child_effects[0].templates[0]", "Heal_Dmg", 3d, "Stack") &&
                     Matches("effects[0].child_effects[0].child_effects[0].templates[1]", "Endurance", 30d, "Stack") &&
                     Matches("effects[0].child_effects[0].child_effects[1].templates[0]", "HitPoints", 0.4d, "Stack") &&
                     Matches("effects[0].child_effects[1].templates[0]", "HitPoints", 3d, "Replace") &&
                     Matches("effects[0].child_effects[1].templates[1]", "HitPoints", 0.15d, "Stack") &&
                     Matches("effects[0].child_effects[1].templates[2]", "Heal_Dmg", 4d, "Replace") &&
                     Matches("effects[0].child_effects[1].templates[3]", "Heal_Dmg", 0.2d, "Stack");

            repeated.AddRange(new[]
            {
                "effects[0].child_effects[0].child_effects[0].templates[0]",
                "effects[0].child_effects[0].child_effects[0].templates[1]",
                "effects[0].child_effects[0].child_effects[1].templates[0]",
                "effects[0].child_effects[1].templates[1]",
                "effects[0].child_effects[1].templates[3]"
            }.Select(selector => (key, selector)));
            present.AddRange(new[]
            {
                "effects[0].child_effects[1].templates[0]",
                "effects[0].child_effects[1].templates[2]"
            }.Select(selector => (key, selector)));

            bool Matches(string path, string attribute, double scale, string stack) =>
                templates.TryGetValue(path, out var template) &&
                IsSelfTemplate(template) && IsTemplateAttribute(template, attribute) &&
                ReadString(template, "stack") == stack &&
                template.FindObjectProperty("scale")?.NumberOrDefault() == scale;
        }

        if (!valid || repeated.Count != 10 || present.Count != 4)
        {
            AddScenarioDiagnostic(shell, provider, diagnostics, "HC-MEMENTO-002",
                "Memento Mori's alive/defeated redirects, foe contributions, or recharge source changed shape.");
            return;
        }

        const string inputKey = "foes-hit";
        EnsurePlannerInput(shell, PlannerInput(inputKey, "Foes hit", "targets-affected",
            shell.Key, 0, 10, 1, 1, string.Empty));
        foreach (var (powerKey, selector) in repeated)
            EnsurePlannerBinding(shell, PlannerBinding(inputKey, "repeat-source-count", powerKey, selector, copyLimit: 10));
        foreach (var (powerKey, selector) in present)
            EnsurePlannerBinding(shell, PlannerBinding(inputKey, "source-presence-count", powerKey, selector));
        foreach (var key in new[] { deadKey, aliveKey })
            EnsurePlannerBinding(shell, PlannerBinding(inputKey, "set-recharge-on-hit", key,
                "effects[0].templates[0]", copyLimit: 1, secondsPerFoe: 290d));
    }

    private static void CompileStygianCircleInputs(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var effects = power.TryGetProperty("effects", out var source) ? source : null;
        var templates = effects is { Kind: DataValueKind.List }
            ? EnumerateTemplateGroups(effects).ToArray() : [];
        var expectedRequires = new[]
        {
            "((((((!target>arch eq 'Class_Lt_Grunt') && (!target>arch eq 'Class_Lt_Sniper')) && (!target>arch eq 'Class_Boss_Grunt')) && (!target>arch eq 'Class_Boss_Elite')) && (!target>arch eq 'Class_Boss_Archvillain')) && (!target>arch eq 'Class_Boss_Monster')) && (!target>enttype eq 'player')",
            "(target>arch eq 'Class_Lt_Grunt') || (target>arch eq 'Class_Lt_Sniper')",
            "((target>arch eq 'Class_Boss_Grunt') || (target>arch eq 'Class_Boss_Elite')) || (target>enttype eq 'player')",
            "(target>arch eq 'Class_Boss_Archvillain') || (target>arch eq 'Class_Boss_Monster')"
        };
        var valid = ReadString(power, "type") == "Click" && ReadInteger(power, "max_targets_hit") == 10 &&
                    effects?.Items.Count == 5 && templates.Length == 6 &&
                    templates[0].Path == "effects[0].templates[0]" &&
                    IsTemplateAttribute(templates[0].Template, "Null") &&
                    templates[1].Path == "effects[0].templates[1]" &&
                    IsSelfTemplate(templates[1].Template) &&
                    IsTemplateAttribute(templates[1].Template, "Endurance") &&
                    ReadString(templates[1].Template, "stack") == "Stack" &&
                    templates[1].Template.FindObjectProperty("scale")?.NumberOrDefault() == 20d;
        for (var index = 0; index < 4 && templates.Length == 6; index++)
        {
            var item = templates[index + 2];
            valid &= item.Path == $"effects[{index + 1}].templates[0]" &&
                     item.Requires == expectedRequires[index] &&
                     IsSelfTemplate(item.Template) && IsTemplateAttribute(item.Template, "Heal_Dmg") &&
                     ReadString(item.Template, "stack") == "Stack" &&
                     item.Template.FindObjectProperty("scale")?.NumberOrDefault() == index + 2d;
        }
        if (!valid)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "HC-STYGIAN-002",
                "Stygian Circle's rank-specific heal or shared Endurance return changed source shape.");
            return;
        }

        const string group = "stygian-corpse-ranks";
        var keys = new[] { "minion-corpses", "lieutenant-corpses", "boss-or-player-corpses",
            "archvillain-or-monster-corpses" };
        var labels = new[] { "Minion corpses", "Lieutenant corpses", "Boss or player corpses",
            "Archvillain or monster corpses" };
        for (var index = 0; index < keys.Length; index++)
        {
            EnsurePlannerInput(power, PlannerInput(keys[index], labels[index], "targets-affected",
                power.Key, 0, 10, index == 0 ? 1 : 0, 1, string.Empty, group, 10));
            EnsurePlannerBinding(power, PlannerBinding(keys[index], "repeat-source-count", power.Key,
                templates[index + 2].Path, copyLimit: 10,
                targetQualification: PlannerInputTargetQualification.SourceAssignedTargetRank));
        }
        EnsurePlannerBinding(power, PlannerBinding(keys[0], "source-group-total-count", power.Key,
            templates[1].Path, copyLimit: 10));
    }

    private static void CompileStygianReturnInput(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var effects = power.TryGetProperty("effects", out var source) ? source : null;
        var templates = effects is { Kind: DataValueKind.List }
            ? EnumerateTemplateGroups(effects).ToArray() : [];
        if (ReadString(power, "type") != "Click" || ReadInteger(power, "max_targets_hit") != 10 ||
            effects?.Items.Count != 1 || templates.Length != 5 ||
            templates[1].Path != "effects[0].templates[1]" ||
            templates[2].Path != "effects[0].templates[2]" ||
            !IsSelfTemplate(templates[1].Template) || !IsSelfTemplate(templates[2].Template) ||
            !IsTemplateAttribute(templates[1].Template, "Heal_Dmg") ||
            !IsTemplateAttribute(templates[2].Template, "Endurance") ||
            !IsTemplateAttribute(templates[3].Template, "Immobilized") ||
            !IsTemplateAttribute(templates[4].Template, "Execute_Power") ||
            !IsRepeatableStack(templates[1].Template) || !IsRepeatableStack(templates[2].Template) ||
            templates[1].Template.FindObjectProperty("scale")?.NumberOrDefault() != 3d ||
            templates[2].Template.FindObjectProperty("scale")?.NumberOrDefault() != 30d)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "HC-STYGIAN-003",
                "Stygian Return's per-foe heal or Endurance return changed source shape.");
            return;
        }

        const string inputKey = "nearby-foes";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Nearby foes", "targets-affected",
            power.Key, 0, 10, 1, 1, string.Empty));
        EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", power.Key,
            templates[1].Path, copyLimit: 10));
        EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", power.Key,
            templates[2].Path, copyLimit: 10));
    }

    private static void CompileBioAdaptationFoeInput(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var cap = ReadInteger(power, "max_targets_hit");
        var templates = power.TryGetProperty("effects", out var effects)
            ? EnumerateTemplateGroups(effects).ToArray() : [];
        var repeated = templates.Where(item => IsSelfTemplate(item.Template) &&
                                               ReadString(item.Template, "stack") == "10" &&
                                               IsNumericPlannerTemplate(item.Template)).ToArray();
        if (ReadString(power, "type") != "Toggle" || cap != 10 ||
            repeated.Length != 11 ||
            repeated.Count(item => item.Requires == "Source.Mode?(kRestedAdaptation)") != 2 ||
            repeated.Count(item => item.Requires == "Source.Mode?(kDefensiveAdaptation)") != 6 ||
            repeated.Count(item => item.Requires == string.Empty) != 3)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "HC-BIO-ADAPTATION-002",
                "Bio Armor Adaptation's per-foe Self effects or mutually exclusive mode groups changed source shape.");
            return;
        }

        const string inputKey = "nearby-foes";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Nearby foes", "targets-affected",
            power.Key, 0, cap, 1, 1, string.Empty));
        foreach (var item in repeated)
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", power.Key,
                item.Path, copyLimit: cap));
    }

    private static void CompileAssaultHybridStackInput(
        PackageRecord power, IReadOnlyDictionary<string, PackageRecord> records,
        ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var payloads = EnumerateMechanicalClosure(power, records).Where(record =>
            record.Key.StartsWith("power:Incarnate.Hybrid_Silent.Damage_Boost_",
                StringComparison.OrdinalIgnoreCase)).ToArray();
        var payload = payloads.Length == 1 ? payloads[0] : null;
        var effects = payload?.TryGetProperty("effects", out var source) == true
            ? EnumerateSourceTemplates(source, "effects").ToArray() : [];
        var damageTypes = new[] { "Smashing_Dmg", "Lethal_Dmg", "Fire_Dmg", "Cold_Dmg",
            "Energy_Dmg", "Negative_Energy_Dmg", "Psionic_Dmg", "Toxic_Dmg" };
        var cap = payload == null ? 0 : ReadInteger(payload, "number_allowed");
        if (ReadString(power, "type") != "Toggle" || payloads.Length != 1 ||
            ReadString(payload!, "type") != "Auto" || cap is not (3 or 5) ||
            effects.Length != 1 || effects[0].Path != "effects[0].templates[0]" ||
            !IsSelfTemplate(effects[0].Template) || !IsRepeatableStack(effects[0].Template) ||
            ReadString(effects[0].Template, "aspect") != "Strength" ||
            ReadString(effects[0].Template, "duration") != "10 seconds" ||
            effects[0].Template.FindObjectProperty("attribs")?.EnumerateStrings()
                .SequenceEqual(damageTypes) != true)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "HC-ASSAULT-HYBRID-002",
                "Assault Hybrid's granted proc stack or separate equipped bonus changed source shape.");
            return;
        }

        const string inputKey = "proc-stacks";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Assault proc stacks", "existing-stacks",
            power.Key, 0, cap, 0, 1, string.Empty));
        EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", payload!.Key,
            effects[0].Path, copyLimit: cap));
    }

    private static void CompileMeleeHybridInput(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var cap = ReadInteger(power, "max_targets_hit");
        var groups = power.TryGetProperty("effects", out var effects) && effects.Kind == DataValueKind.List
            ? effects.Items : [];
        var foeGroups = groups.Select((group, index) => (Group: group, Index: index))
            .Where(item => ReadString(item.Group, "requires_expression") ==
                           "!target>entref eq source>entref").ToArray();
        var foeEffects = foeGroups.Length == 1
            ? EnumerateSourceTemplates(foeGroups[0].Group, $"effects[{foeGroups[0].Index}]")
                .Where(item => IsSelfTemplate(item.Template) && IsNumericPlannerTemplate(item.Template))
                .ToArray()
            : [];
        var otherFoeEffects = foeGroups.Length == 1
            ? EnumerateSourceTemplates(foeGroups[0].Group, $"effects[{foeGroups[0].Index}]")
                .Where(item => !IsSelfTemplate(item.Template) &&
                               !IsTemplateAttribute(item.Template, "Taunt")).ToArray()
            : [];
        if (ReadString(power, "type") != "Toggle" || cap is not (5 or 8 or 10) ||
            foeEffects.Length is < 1 or > 4 ||
            foeEffects.Any(item => !IsRepeatableStack(item.Template)) ||
            otherFoeEffects.Length > 0 ||
            groups.Count(group => ReadString(group, "requires_expression") ==
                                  "target>entref eq source>entref") > 1)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "HC-MELEE-HYBRID-002",
                "Melee Hybrid's foe-dependent effects or separate fixed bonus changed source shape.");
            return;
        }

        const string inputKey = "nearby-foes";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Nearby foes", "targets-affected",
            power.Key, 0, cap, 1, 1, string.Empty));
        foreach (var item in foeEffects)
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", power.Key,
                item.Path, copyLimit: cap));
    }

    private static void CompileKineticPowerSiphonInput(
        PackageRecord power, IReadOnlyDictionary<string, PackageRecord> records,
        ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        const string payloadKey = "power:Temporary_Powers.Temporary_Powers.Power_Siphon";
        var shell = power.TryGetProperty("effects", out var shellEffects)
            ? EnumerateSourceTemplates(shellEffects, "effects").ToArray() : [];
        var payload = records.GetValueOrDefault(payloadKey);
        var source = payload?.TryGetProperty("effects", out var payloadEffects) == true
            ? EnumerateSourceTemplates(payloadEffects, "effects").ToArray() : [];
        var damageTypes = new[] { "Smashing_Dmg", "Lethal_Dmg", "Fire_Dmg", "Cold_Dmg",
            "Energy_Dmg", "Negative_Energy_Dmg", "Psionic_Dmg", "Toxic_Dmg" };
        if (ReadString(power, "type") != "Click" ||
            shell.Select(item => item.Path).SequenceEqual([
                "effects[0].templates[0]", "effects[0].templates[1]", "effects[0].templates[2]"
            ]) == false ||
            !IsTemplateAttribute(shell.ElementAtOrDefault(1).Template, "Grant_Power") ||
            !TemplateNamesPower(shell.ElementAtOrDefault(1).Template, payloadKey) ||
            !IsTemplateAttribute(shell.ElementAtOrDefault(2).Template, "ToHit") ||
            payload is not { Kind: RecordKind.Power } ||
            !ReferencesTransitively(power, payloadKey, records) ||
            ReadInteger(payload, "number_allowed") != 5 || source.Length != 1 ||
            source[0].Path != "effects[0].templates[0]" ||
            !IsSelfTemplate(source[0].Template) || !IsRepeatableStack(source[0].Template) ||
            ReadString(source[0].Template, "aspect") != "Strength" ||
            ReadString(source[0].Template, "duration") != "15 seconds" ||
            source[0].Template.FindObjectProperty("attribs")?.EnumerateStrings()
                .SequenceEqual(damageTypes) != true)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "HC-POWER-SIPHON-002",
                "Kinetic Attack Power Siphon's granted five-stack damage buff changed source shape.");
            return;
        }

        const string inputKey = "siphoned-strength-stacks";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Siphoned Strength stacks", "existing-stacks",
            power.Key, 0, 5, 1, 1, string.Empty));
        EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", payloadKey,
            source[0].Path, copyLimit: 5));
    }

    private static void CompileAdaptiveControlRechargeInput(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var cap = ReadInteger(power, "max_targets_hit");
        var baseRecharge = ReadNumber(power, "recharge_time");
        var timers = power.TryGetProperty("effects", out var effects)
            ? EnumerateSourceTemplates(effects, "effects").Where(item =>
                IsTemplateAttribute(item.Template, "Recharge_Power") &&
                item.Template.FindObjectProperty("flags")?.EnumerateStrings().Any(flag =>
                    flag.StartsWith("AdjustTimer", StringComparison.OrdinalIgnoreCase)) == true).ToArray()
            : [];
        var timer = timers.Length == 1 ? timers[0].Template : null;
        var scale = timer?.FindObjectProperty("scale")?.NumberOrDefault() ?? 0d;
        var powerNames = timer?.FindObjectProperty("params")?.FindObjectProperty("power_names");
        if (cap is < 1 or > 32 || baseRecharge <= 0 || timer is null || scale <= 0 ||
            !string.Equals(ReadString(timer, "target"), "Self", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(ReadString(timer, "table"), "Melee_Ones", StringComparison.OrdinalIgnoreCase) ||
            timer.FindObjectProperty("magnitude")?.NumberOrDefault(double.NaN) != 0d ||
            !string.Equals(timer.FindObjectProperty("params")?.FindObjectProperty("type")?.StringOrEmpty(),
                "Power", StringComparison.OrdinalIgnoreCase) ||
            powerNames?.Items.Count != 1 ||
            !string.Equals("power:" + powerNames.Items[0].StringOrEmpty(), power.Key,
                StringComparison.OrdinalIgnoreCase))
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "HC-CONTROL-RECHARGE-002",
                "Adaptive control recharge no longer has one bounded, self-targeted AdjustTimer for this power.");
            return;
        }

        const string inputKey = "affected-foes";
        // A saved planning assumption for one use, never a live combat target count.
        EnsurePlannerInput(power, PlannerInput(inputKey, "Foes affected", "targets-affected", power.Key,
            0, cap, 0, 1, string.Empty));
        EnsurePlannerBinding(power, PlannerBinding(inputKey, "adjust-recharge-timer", power.Key,
            timers[0].Path, secondsPerFoe: scale));
    }

    private static void CompileSentinelPowerDrainInput(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var returns = power.TryGetProperty("effects", out var effects)
            ? EnumerateSourceTemplates(effects, "effects").Where(item =>
                IsSelfTemplate(item.Template) && IsTemplateAttribute(item.Template, "Endurance") &&
                !HasSourceGroupTags(effects, item.Path)).ToArray()
            : [];
        if (ReadInteger(power, "max_targets_hit") != 10 || returns.Length != 1 ||
            !IsRepeatableStack(returns[0].Template) ||
            !string.Equals(ReadString(returns[0].Template, "aspect"), "Absolute", StringComparison.OrdinalIgnoreCase) ||
            returns[0].Template.FindObjectProperty("scale")?.NumberOrDefault() <= 0)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "HC-SENTINEL-DRAIN-001",
                "Sentinel Power Drain's per-foe self Endurance return has changed shape.");
            return;
        }

        const string inputKey = "foes-drained";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Foes drained", "targets-affected", power.Key,
            0, 10, 0, 1, string.Empty));
        EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", power.Key,
            returns[0].Path));
    }

    private static void CompileObscureSustenanceInput(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var group = power.TryGetProperty("effects", out var effects) && effects.Kind == DataValueKind.List &&
                    effects.Items.Count == 1 ? effects.Items[0] : null;
        var templates = group == null ? [] : EnumerateSourceTemplates(effects!, "effects").ToArray();
        var expected = new HashSet<string>(StringComparer.Ordinal)
        {
            "Heal_Dmg:0 seconds:Absolute",
            "Regeneration:10 seconds:Current", "Regeneration:20 seconds:Current",
            "Regeneration:60 seconds:Current",
            "Recovery:10 seconds:Current", "Recovery:20 seconds:Current",
            "Recovery:60 seconds:Current",
            "ToHit+Regeneration:60 seconds:Resistance"
        };
        var signatures = templates.Select(item =>
            $"{string.Join("+", item.Template.FindObjectProperty("attribs")?.EnumerateStrings() ?? [])}:" +
            $"{ReadString(item.Template, "duration")}:{ReadString(item.Template, "aspect")}").ToArray();
        if (group == null || !string.IsNullOrWhiteSpace(ReadString(group, "requires_expression")) ||
            group.FindObjectProperty("child_effects") is { Kind: DataValueKind.List, Items.Count: > 0 } ||
            templates.Length != 8 || signatures.Distinct(StringComparer.Ordinal).Count() != 8 ||
            signatures.Any(signature => !expected.Contains(signature)) ||
            templates.Any(item => ReadString(item.Template, "target") != "Self" ||
                                  (item.Template.FindObjectProperty("scale")?.NumberOrDefault() ?? 0d) <= 0))
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "HC-OBSCURE-TIME-002",
                "Obscure Sustenance's immediate heal or 10/20/60-second Self effects changed shape.");
            return;
        }

        const string inputKey = "elapsed-seconds";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Seconds after use", "elapsed-seconds", power.Key,
            0, 60, 0, 1, "s"));
        foreach (var item in templates.Where(item => ReadString(item.Template, "duration") != "0 seconds"))
        {
            var expiration = int.Parse(ReadString(item.Template, "duration").Split(' ')[0],
                System.Globalization.CultureInfo.InvariantCulture);
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "source-active-until", power.Key,
                item.Path, expiresAfterSeconds: expiration));
        }
    }

    private static void CompileDestinyTimeInput(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var templates = power.TryGetProperty("effects", out var effects)
            ? EnumerateSourceTemplates(effects, "effects").ToArray()
            : [];
        var timed = templates.Where(item =>
            ReadString(item.Template, "target") == "AnyAffected" &&
            ReadString(item.Template, "duration") != "0 seconds").ToArray();
        var unsupported = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Grant_Power", "Revoke_Power", "Create_Entity", "Execute_Power", "Null"
        };
        var durations = new List<int>();
        foreach (var item in timed)
        {
            var parts = ReadString(item.Template, "duration").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || parts[1] != "seconds" ||
                !double.TryParse(parts[0], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var seconds) ||
                !double.IsFinite(seconds) || seconds <= 0 || seconds > 120 ||
                item.Template.FindObjectProperty("attribs")?.EnumerateStrings().Any(unsupported.Contains) != false)
            {
                AddScenarioDiagnostic(power, provider, diagnostics, "HC-DESTINY-TIME-002",
                    "A Destiny timed ally effect has an unsupported duration or non-stat source shape.");
                return;
            }
            durations.Add((int)Math.Ceiling(seconds));
        }

        if (timed.Length is < 4 or > 32 || durations.Count != timed.Length)
        {
            AddScenarioDiagnostic(power, provider, diagnostics, "HC-DESTINY-TIME-002",
                "A Destiny power no longer contains its reviewed timed ally effects.");
            return;
        }

        const string inputKey = "elapsed-seconds";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Seconds after use", "elapsed-seconds", power.Key,
            0, durations.Max(), 0, 1, "s"));
        for (var index = 0; index < timed.Length; index++)
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "source-active-until", power.Key,
                timed[index].Path, expiresAfterSeconds: durations[index]));
    }

    private static void CompileDirectCountedPower(
        PackageRecord power,
        string inputKey,
        string label,
        ICollection<BuildDiagnostic> diagnostics,
        ProviderId provider,
        bool includeSingleSelfContributions,
        string? repeatedAttribute = null)
    {
        var cap = ReadInteger(power, "max_targets_hit");
        var templates = power.TryGetProperty("effects", out var effects)
            ? EnumerateSourceTemplates(effects, "effects").Where(item =>
                !HasSourceGroupTags(effects, item.Path)).ToArray()
            : [];
        var repeated = templates.Where(item => IsSelfTemplate(item.Template) &&
                                               IsNumericPlannerTemplate(item.Template) &&
                                               IsRepeatableStack(item.Template) &&
                                               (repeatedAttribute == null ||
                                                IsTemplateAttribute(item.Template, repeatedAttribute))).ToArray();
        var present = includeSingleSelfContributions
            ? templates.Where(item => IsSelfTemplate(item.Template) &&
                                      IsNumericPlannerTemplate(item.Template) &&
                                      IsSingleContributionStack(item.Template)).ToArray()
            : [];
        if (cap is < 1 or > 32 || repeated.Length == 0)
        {
            AddScenarioDiagnostic(power, provider, diagnostics,
                "MRB-POWER-SCENARIO-001",
                "A reviewed count-sensitive power no longer has a bounded repeated self contribution.");
            return;
        }

        EnsurePlannerInput(power, PlannerInput(inputKey, label, "targets-affected", power.Key,
            0, cap, 1, 1, string.Empty));
        foreach (var item in repeated)
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", power.Key, item.Path));
        foreach (var item in present)
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "source-presence-count", power.Key, item.Path));
    }

    private static void CompileNearbyAlliesPower(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var cap = ReadInteger(power, "max_targets_hit");
        var matches = power.TryGetProperty("effects", out var effects)
            ? EnumerateSourceTemplates(effects, "effects").Where(item =>
                IsSelfTemplate(item.Template) && IsNumericPlannerTemplate(item.Template) &&
                IsRepeatableStack(item.Template)).ToArray()
            : [];
        if (cap != 3 || matches.Length != 1 || matches[0].Path != "effects[0].templates[0]" ||
            effects?.Kind != DataValueKind.List || effects.Items.Count < 2 ||
            ReadString(effects.Items[0], "requires_expression") !=
            "(!target>entref eq source>entref) && (target>enttype eq 'player')" ||
            effects.Items[0].FindObjectProperty("templates")?.Items.Count != 1 ||
            effects.Items[0].FindObjectProperty("child_effects")?.Items.Count != 0 ||
            ReadString(matches[0].Template, "target") != "Self" ||
            ReadString(matches[0].Template, "jit_requires") != string.Empty)
        {
            AddScenarioDiagnostic(power, provider, diagnostics,
                "MRB-POWER-SCENARIO-002",
                "Phalanx Fighting no longer has its source-authored qualifying-ally contribution.");
            return;
        }

        // This is the number of allies qualifying for this power, not the
        // build-wide Team roster's generic In Range choice. The fixed self
        // contribution uses Replace and must remain present at zero allies.
        const string inputKey = "nearby-allies";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Nearby allies", "targets-affected", power.Key,
            0, cap, 0, 1, string.Empty));
        EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count",
            power.Key, matches[0].Path,
            targetQualification: PlannerInputTargetQualification.NearbyPlayerAlly));
    }

    private static void CompilePerRecipientEnduranceCost(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var cap = ReadInteger(power, "max_targets_hit");
        var matches = power.TryGetProperty("effects", out var effects)
            ? EnumerateSourceTemplates(effects, "effects").Where(item =>
                IsSelfTemplate(item.Template) && IsTemplateAttribute(item.Template, "Endurance") &&
                IsRepeatableStack(item.Template)).ToArray()
            : [];
        if (cap is < 1 or > 32 || matches.Length == 0)
        {
            AddScenarioDiagnostic(power, provider, diagnostics,
                "MRB-POWER-SCENARIO-003",
                "A reviewed per-recipient endurance cost no longer has a bounded source contribution.");
            return;
        }

        const string inputKey = "foes-repelled";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Foes repelled", "targets-affected", power.Key,
            0, cap, 1, 1, string.Empty));
        foreach (var item in matches)
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "additional-endurance-cost", power.Key, item.Path));
    }

    private static void ValidateFixedCostSonicRepulsion(
        PackageRecord power, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var hasPerTargetCost = power.TryGetProperty("effects", out var effects) &&
            EnumerateSourceTemplates(effects, "effects").Any(item =>
                IsSelfTemplate(item.Template) && IsTemplateAttribute(item.Template, "Endurance") &&
                IsRepeatableStack(item.Template));
        if (ReadNumber(power, "endurance_cost") > 0 && !hasPerTargetCost) return;

        AddScenarioDiagnostic(power, provider, diagnostics,
            "MRB-POWER-SCENARIO-003",
            "Sonic Repulsion no longer matches its reviewed fixed-cost, no-per-target-Endurance source shape.");
    }

    private static void CompilePsycheInputs(
        PackageRecord shell,
        IReadOnlyDictionary<string, PackageRecord> records,
        ICollection<BuildDiagnostic> diagnostics,
        ProviderId provider)
    {
        var payload = shell.References
            .Where(reference => reference.Relation.Equals("redirect", StringComparison.OrdinalIgnoreCase))
            .Select(reference => records.GetValueOrDefault(reference.TargetKey))
            .FirstOrDefault(record => record?.Kind == RecordKind.Power &&
                (record.Key.EndsWith(".Psionic_Armor.Consume_Psyche", StringComparison.OrdinalIgnoreCase) ||
                 record.Key.EndsWith(".Psionic_Armor.Devour_Psyche", StringComparison.OrdinalIgnoreCase)));
        var cap = payload == null ? 0 : ReadInteger(payload, "max_targets_hit");
        var templates = payload != null && payload.TryGetProperty("effects", out var effects)
            ? EnumerateSourceTemplatesByMode(effects, "effects").ToArray()
            : [];
        var repeated = templates.Where(item => IsSelfTemplate(item.Template) &&
                                               IsNumericPlannerTemplate(item.Template) &&
                                               Normalize(ReadString(item.Template, "stack")) is "refreshtocount" or "7")
            .ToArray();
        var present = templates.Where(item => IsSelfTemplate(item.Template) &&
                                              IsNumericPlannerTemplate(item.Template) &&
                                              IsSingleContributionStack(item.Template)).ToArray();
        var foeEffects = templates.Where(item =>
            ReadString(item.Template, "target") == "AnyAffected" &&
            IsNumericPlannerTemplate(item.Template)).ToArray();
        var timer = templates.Where(item => IsSelfTemplate(item.Template) &&
                                            IsTemplateAttribute(item.Template, "Recharge_Power") &&
                                            item.Template.FindObjectProperty("flags")?.EnumerateStrings().Any(flag =>
                                                flag.StartsWith("AdjustTimer", StringComparison.OrdinalIgnoreCase)) == true)
            .ToArray();
        var pveTimer = timer.Where(item => item.Pve).ToArray();
        var pvpTimer = timer.Where(item => item.Pvp).ToArray();
        var pveScale = pveTimer.Length == 1
            ? pveTimer[0].Template.FindObjectProperty("scale")?.NumberOrDefault() ?? 0d
            : 0d;
        var pvpScale = pvpTimer.Length == 1
            ? pvpTimer[0].Template.FindObjectProperty("scale")?.NumberOrDefault() ?? 0d
            : 0d;
        if (payload == null || cap is < 1 or > 32 || repeated.All(item => !item.Pve) ||
            repeated.All(item => !item.Pvp) || foeEffects.All(item => !item.Pve) ||
            foeEffects.All(item => !item.Pvp) || pveTimer.Length != 1 || pvpTimer.Length != 1 ||
            pveScale <= 0 || pveScale != pvpScale)
        {
            AddScenarioDiagnostic(shell, provider, diagnostics,
                "MRB-POWER-SCENARIO-004",
                "Consume/Devour Psyche no longer resolves its PvE/PvP bounded stack, target, and adaptive-recharge payload.");
            return;
        }

        const string targetsKey = "targets-hit";
        EnsurePlannerInput(shell, PlannerInput(targetsKey, "Foes hit", "targets-affected", shell.Key,
            0, cap, 1, 1, string.Empty));
        foreach (var item in repeated)
            EnsurePlannerBinding(shell, PlannerBinding(targetsKey, "repeat-source-count", payload.Key, item.Path,
                copyLimit: cap));
        foreach (var item in present)
            EnsurePlannerBinding(shell, PlannerBinding(targetsKey, "source-presence-count", payload.Key, item.Path,
                copyLimit: cap));
        foreach (var item in foeEffects)
            EnsurePlannerBinding(shell, PlannerBinding(targetsKey, "source-presence-count", payload.Key, item.Path,
                copyLimit: cap));
        EnsurePlannerBinding(shell, PlannerBinding(targetsKey, "adjust-recharge-timer", payload.Key, pveTimer[0].Path,
            secondsPerFoe: pveScale));
    }

    private static void CompileRadiationTherapyInput(
        PackageRecord shell,
        IReadOnlyDictionary<string, PackageRecord> records,
        ICollection<BuildDiagnostic> diagnostics,
        ProviderId provider)
    {
        const string payloadKey = "power:Redirects.Rad_Armor.Radiation_Therapy";
        if (!records.TryGetValue(payloadKey, out var payload) || payload.Kind != RecordKind.Power ||
            !ReferencesTransitively(shell, payloadKey, records) ||
            ReadInteger(payload, "max_targets_hit") is < 1 or > 32 ||
            !payload.TryGetProperty("effects", out var effects))
        {
            AddScenarioDiagnostic(shell, provider, diagnostics,
                "MRB-POWER-SCENARIO-007", "Radiation Therapy no longer resolves its bounded redirect payload.");
            return;
        }

        var templates = EnumerateSourceTemplates(effects, "effects").ToArray();
        var repeated = templates.Where(item => IsSelfTemplate(item.Template) &&
            IsRepeatableStack(item.Template) &&
            (IsTemplateAttribute(item.Template, "Heal_Dmg") ||
             IsTemplateAttribute(item.Template, "Endurance"))).ToArray();
        var timer = templates.Where(item => IsSelfTemplate(item.Template) &&
            IsTemplateAttribute(item.Template, "Recharge_Power") &&
            item.Template.FindObjectProperty("flags")?.EnumerateStrings().Any(flag =>
                flag.StartsWith("AdjustTimer", StringComparison.OrdinalIgnoreCase)) == true).ToArray();
        var secondsPerFoe = timer.Length == 1
            ? timer[0].Template.FindObjectProperty("scale")?.NumberOrDefault() ?? 0d
            : 0d;
        if (repeated.Length != 2 || timer.Length != 1 || secondsPerFoe <= 0)
        {
            AddScenarioDiagnostic(shell, provider, diagnostics,
                "MRB-POWER-SCENARIO-007", "Radiation Therapy's per-target heal, Endurance or timer shape changed.");
            return;
        }

        const string inputKey = "targets-hit";
        EnsurePlannerInput(shell, PlannerInput(inputKey, "Targets hit", "targets-affected", shell.Key,
            0, ReadInteger(payload, "max_targets_hit"), 1, 1, string.Empty));
        foreach (var item in repeated)
            EnsurePlannerBinding(shell, PlannerBinding(inputKey, "repeat-source-count", payload.Key, item.Path));
        EnsurePlannerBinding(shell, PlannerBinding(inputKey, "adjust-recharge-timer", payload.Key, timer[0].Path,
            secondsPerFoe: secondsPerFoe));
    }

    private static void CompileBioParasiticInput(
        PackageRecord power,
        ICollection<BuildDiagnostic> diagnostics,
        ProviderId provider)
    {
        var cap = ReadInteger(power, "max_targets_hit");
        var effects = power.TryGetProperty("effects", out var source) && source.Kind == DataValueKind.List
            ? source.Items
            : [];
        var efficient = effects.SelectMany((group, index) =>
        {
            var requirement = ReadString(group, "requires_expression");
            // In this family eval_flags=4 marks once-per-activation groups, including
            // the base and Defensive absorb. Only the Efficient group is per target.
            return requirement.Trim().Equals("Source.Mode?(kRestedAdaptation)", StringComparison.OrdinalIgnoreCase) &&
                   group.FindObjectProperty("eval_flags")?.IntegerOrDefault() == 0
                ? EnumerateSourceTemplates(group, $"effects[{index}]")
                : [];
        }).Where(item => IsSelfTemplate(item.Template) && IsRepeatableStack(item.Template) &&
            (IsTemplateAttribute(item.Template, "Regeneration") ||
             IsTemplateAttribute(item.Template, "Recovery"))).ToArray();
        if (cap is < 1 or > 32 || efficient.Length != 2 ||
            efficient.Count(item => IsTemplateAttribute(item.Template, "Regeneration")) != 1 ||
            efficient.Count(item => IsTemplateAttribute(item.Template, "Recovery")) != 1)
        {
            AddScenarioDiagnostic(power, provider, diagnostics,
                "MRB-POWER-SCENARIO-008", "Parasitic Aura/Leech's Efficient per-target source shape changed.");
            return;
        }

        const string inputKey = "targets-hit";
        EnsurePlannerInput(power, PlannerInput(inputKey, "Targets hit", "targets-affected", power.Key,
            0, cap, 1, 1, string.Empty));
        foreach (var item in efficient)
            EnsurePlannerBinding(power, PlannerBinding(inputKey, "repeat-source-count", power.Key, item.Path));
    }

    private static void CompileExecutedTransferInput(
        PackageRecord shell,
        IReadOnlyDictionary<string, PackageRecord> records,
        string payloadKey,
        string requiredAttribute,
        ICollection<BuildDiagnostic> diagnostics,
        ProviderId provider)
    {
        if (!records.TryGetValue(payloadKey, out var payload) || payload.Kind != RecordKind.Power ||
            !ReferencesTransitively(shell, payloadKey, records))
        {
            AddScenarioDiagnostic(shell, provider, diagnostics,
                "MRB-POWER-SCENARIO-005", "A reviewed executed transfer payload no longer resolves exactly.");
            return;
        }

        var cap = EnumerateMechanicalClosure(shell, records)
            .Select(record => ReadInteger(record, "max_targets_hit"))
            .Where(value => value is > 1 and <= 32)
            .DefaultIfEmpty(0)
            .Max();
        var matches = payload.TryGetProperty("effects", out var effects)
            ? EnumerateSourceTemplates(effects, "effects").Where(item =>
                IsPlannerAttribute(item.Template, requiredAttribute) && IsRepeatableStack(item.Template)).ToArray()
            : [];
        if (cap == 0 || matches.Length == 0)
        {
            AddScenarioDiagnostic(shell, provider, diagnostics,
                "MRB-POWER-SCENARIO-006", "A reviewed executed transfer no longer has a bounded repeated contribution.");
            return;
        }

        const string inputKey = "foes-affected";
        EnsurePlannerInput(shell, PlannerInput(inputKey, "Foes affected", "targets-affected", shell.Key,
            0, cap, 1, 1, string.Empty));
        foreach (var item in matches)
            EnsurePlannerBinding(shell, PlannerBinding(inputKey, "repeat-source-count", payload.Key, item.Path));
    }

    private static bool ReferencesTransitively(PackageRecord source, string targetKey,
        IReadOnlyDictionary<string, PackageRecord> records) =>
        EnumerateMechanicalClosure(source, records).Any(record => DataKeyComparer.Instance.Equals(record.Key, targetKey));

    private static IEnumerable<PackageRecord> EnumerateMechanicalClosure(PackageRecord source,
        IReadOnlyDictionary<string, PackageRecord> records)
    {
        var visited = new HashSet<string>(DataKeyComparer.Instance);
        var pending = new Queue<PackageRecord>();
        pending.Enqueue(source);
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            if (!visited.Add(current.Key)) continue;
            yield return current;
            foreach (var reference in current.References.Where(reference =>
                         reference.Relation.Equals("executed-power", StringComparison.OrdinalIgnoreCase) ||
                         reference.Relation.Equals("redirect", StringComparison.OrdinalIgnoreCase) ||
                         reference.Relation.Equals("granted-power", StringComparison.OrdinalIgnoreCase)))
                if (records.TryGetValue(reference.TargetKey, out var target) && target.Kind == RecordKind.Power)
                    pending.Enqueue(target);
        }
    }

    private static DataValue PlannerBinding(string inputKey, string kind, string powerKey, string sourceSelector,
        string priorInputKey = "", int copyLimit = 0, double secondsPerFoe = 0d,
        PlannerInputTargetQualification targetQualification = PlannerInputTargetQualification.None,
        int expiresAfterSeconds = 0, string grantedPowerKey = "")
    {
        var properties = new List<DataProperty>
        {
            new() { Name = "input_key", Value = DataValue.From(inputKey) },
            new() { Name = "kind", Value = DataValue.From(kind) },
            new() { Name = "source_selector", Value = DataValue.From(sourceSelector) },
            new() { Name = "power_key", Value = DataValue.From(powerKey) }
        };
        if (!string.IsNullOrWhiteSpace(priorInputKey))
            properties.Add(new DataProperty { Name = "prior_input_key", Value = DataValue.From(priorInputKey) });
        if (copyLimit > 0)
            properties.Add(new DataProperty { Name = "copy_limit", Value = DataValue.From((long)copyLimit) });
        if (secondsPerFoe > 0d)
            properties.Add(new DataProperty { Name = "seconds_per_foe", Value = DataValue.From(secondsPerFoe) });
        if (expiresAfterSeconds > 0)
            properties.Add(new DataProperty { Name = "minimum", Value = DataValue.From((long)expiresAfterSeconds) });
        if (!string.IsNullOrWhiteSpace(grantedPowerKey))
            properties.Add(new DataProperty { Name = "granted_power_key", Value = DataValue.From(grantedPowerKey) });
        if (targetQualification == PlannerInputTargetQualification.NearbyPlayerAlly)
            properties.Add(new DataProperty
            {
                Name = "target_qualification", Value = DataValue.From("nearby-player-ally")
            });
        if (targetQualification == PlannerInputTargetQualification.SourceAssignedTargetRank)
            properties.Add(new DataProperty
            {
                Name = "target_qualification", Value = DataValue.From("source-assigned-target-rank")
            });
        return DataValue.FromObject(properties);
    }

    private static void EnsurePlannerInput(PackageRecord power, DataValue input)
    {
        var items = power.TryGetProperty("planner_inputs", out var existing) && existing.Kind == DataValueKind.List
            ? existing.Items.ToList()
            : [];
        var key = input.FindObjectProperty("key")?.StringOrEmpty() ?? string.Empty;
        if (items.All(item => !string.Equals(item.FindObjectProperty("key")?.StringOrEmpty(), key,
                StringComparison.OrdinalIgnoreCase)))
            items.Add(input);
        SetProperty(power, "planner_inputs", DataValue.FromList(items));
    }

    private static void EnsurePlannerBinding(PackageRecord power, DataValue binding)
    {
        var items = power.TryGetProperty("planner_input_bindings", out var existing) && existing.Kind == DataValueKind.List
            ? existing.Items.ToList()
            : [];
        static string Field(DataValue value, string name) => value.FindObjectProperty(name)?.StringOrEmpty() ?? string.Empty;
        if (items.All(item => !string.Equals(Field(item, "input_key"), Field(binding, "input_key"), StringComparison.Ordinal) ||
                              !string.Equals(Field(item, "kind"), Field(binding, "kind"), StringComparison.Ordinal) ||
                              !string.Equals(Field(item, "power_key"), Field(binding, "power_key"), StringComparison.OrdinalIgnoreCase) ||
                              !string.Equals(Field(item, "source_selector"), Field(binding, "source_selector"), StringComparison.Ordinal)))
            items.Add(binding);
        SetProperty(power, "planner_input_bindings", DataValue.FromList(items));
    }

    private static bool IsSelfTemplate(DataValue template) =>
        Normalize(ReadString(template, "target")).Contains("self", StringComparison.Ordinal);

    private static bool IsPlannerAttribute(DataValue template, string attribute)
    {
        if (IsTemplateAttribute(template, attribute)) return true;
        if (!attribute.Equals("DamageBuff", StringComparison.OrdinalIgnoreCase) ||
            !ReadString(template, "aspect").Equals("Strength", StringComparison.OrdinalIgnoreCase))
            return false;
        return template.FindObjectProperty("attribs")?.EnumerateStrings().Any(value =>
            Normalize(value).EndsWith("dmg", StringComparison.Ordinal)) == true;
    }

    private static bool IsNumericPlannerTemplate(DataValue template)
    {
        var attributes = template.FindObjectProperty("attribs")?.EnumerateStrings().ToArray() ?? [];
        return attributes.Any(attribute =>
            !Normalize(attribute).EndsWith("power", StringComparison.Ordinal) &&
            Normalize(attribute) is not ("null" or "setmode" or "createentity" or "entcreate"));
    }

    private static bool IsRepeatableStack(DataValue template) => Normalize(ReadString(template, "stack")) is
        "stack" or "0" or "continuous" or "10" or "refreshtocount" or "7" or "stackthenignore" or "5";

    private static bool HasSourceGroupTags(DataValue effects, string selector)
    {
        var closingBracket = selector.IndexOf(']');
        if (!selector.StartsWith("effects[", StringComparison.Ordinal) ||
            closingBracket <= "effects[".Length ||
            !int.TryParse(selector.AsSpan("effects[".Length, closingBracket - "effects[".Length),
                out var index) || index < 0 || index >= effects.Items.Count)
            return true;
        return effects.Items[index].FindObjectProperty("tags") is { Kind: DataValueKind.List } tags &&
               tags.Items.Count > 0;
    }

    private static bool IsSingleContributionStack(DataValue template) => Normalize(ReadString(template, "stack")) is
        "replace" or "maximize" or "suppress" or "ignore" or "nostack" or "";

    private static void AddScenarioDiagnostic(PackageRecord power, ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics, string code, string message) => diagnostics.Add(new BuildDiagnostic
    {
        Severity = DiagnosticSeverity.Error,
        Code = code,
        Title = "Power scenario evidence changed",
        Message = message,
        Provider = provider,
        RecordKey = power.Key,
        SourcePath = power.SourcePath,
        Impact = DiagnosticImpactKind.PlayableCalculation,
        PlayableReachable = true
    });

    public static void CompileIncarnateLevelShiftMetadata(
        StagedProviderGraph graph, ICollection<BuildDiagnostic> diagnostics, ProviderId provider)
    {
        var records = graph.Records.ToDictionary(record => record.Key, DataKeyComparer.Instance);
        foreach (var power in records.Values.Where(record => record.Kind == RecordKind.Power))
        {
            var identity = DataKey.Parse(power.Key).Identity;
            var parts = identity.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || !parts[0].Equals("Incarnate", StringComparison.OrdinalIgnoreCase))
                continue;

            var branch = parts[1] switch
            {
                var value when value.Equals("Alpha", StringComparison.OrdinalIgnoreCase) => "Alpha",
                var value when value.Equals("Lore", StringComparison.OrdinalIgnoreCase) => "Lore",
                var value when value.Equals("Destiny", StringComparison.OrdinalIgnoreCase) => "Destiny",
                _ => string.Empty
            };
            if (string.IsNullOrEmpty(branch) || !power.TryGetProperty("effects", out var effects))
                continue;

            if (branch == "Alpha")
            {
                var shifts = EnumerateSourceTemplates(effects, "effects")
                    .Where(item => IsTemplateAttribute(item.Template, "Level_Shift"))
                    .ToArray();
                if (shifts.Length == 0) continue;
                if (shifts.Length != 1 || !TryReadPositiveWholeMagnitude(shifts[0].Template, out var amount))
                {
                    AddLevelShiftDiagnostic(power, provider, diagnostics,
                        "Alpha level-shift source evidence is ambiguous or has an unsupported magnitude.");
                    continue;
                }

                SetProperty(power, "planner_level_shift", LevelShiftMetadata(
                    branch, amount, "alpha-or-incarnate", shifts[0].Path, string.Empty));
                continue;
            }

            var expectedPayload = $"power:Incarnate.{branch}_Silent.Level_Shift";
            var grants = EnumerateSourceTemplates(effects, "effects")
                .Where(item => IsTemplateAttribute(item.Template, "Grant_Power") &&
                               TemplateNamesPower(item.Template, expectedPayload))
                .ToArray();
            if (grants.Length == 0) continue;
            if (grants.Length != 1 ||
                !records.TryGetValue(expectedPayload, out var payload) ||
                payload.Kind != RecordKind.Power ||
                !payload.TryGetProperty("effects", out var payloadEffects))
            {
                AddLevelShiftDiagnostic(power, provider, diagnostics,
                    $"{branch} level-shift grant does not resolve one exact retained payload.");
                continue;
            }

            var payloadShifts = EnumerateSourceTemplates(payloadEffects, "effects")
                .Where(item => IsTemplateAttribute(item.Template, "Level_Shift"))
                .ToArray();
            if (payloadShifts.Length != 1 ||
                !TryReadPositiveWholeMagnitude(payloadShifts[0].Template, out var payloadAmount) ||
                !power.References.Any(reference =>
                    reference.Relation.Equals("granted-power", StringComparison.OrdinalIgnoreCase) &&
                    DataKeyComparer.Instance.Equals(reference.TargetKey, expectedPayload)))
            {
                AddLevelShiftDiagnostic(power, provider, diagnostics,
                    $"{branch} level-shift payload evidence is missing or has an unsupported magnitude.");
                continue;
            }

            SetProperty(power, "planner_level_shift", LevelShiftMetadata(
                branch, payloadAmount, "incarnate", grants[0].Path, expectedPayload));
        }
    }

    private static DataValue LevelShiftMetadata(
        string branch, int amount, string eligibility, string sourceSelector, string payloadPowerKey)
    {
        var properties = new List<DataProperty>
        {
            new() { Name = "branch", Value = DataValue.From(branch) },
            new() { Name = "amount", Value = DataValue.From((long)amount) },
            new() { Name = "eligibility", Value = DataValue.From(eligibility) },
            new() { Name = "source_selector", Value = DataValue.From(sourceSelector) }
        };
        if (!string.IsNullOrWhiteSpace(payloadPowerKey))
            properties.Add(new DataProperty { Name = "payload_power_key", Value = DataValue.From(payloadPowerKey) });
        return DataValue.FromObject(properties);
    }

    private static bool TryReadPositiveWholeMagnitude(DataValue template, out int amount)
    {
        var value = template.FindObjectProperty("magnitude");
        var number = value?.Kind switch
        {
            DataValueKind.Integer => value.IntegerValue,
            DataValueKind.Number => value.NumberValue,
            _ => double.NaN
        };
        amount = double.IsFinite(number) && number > 0 && number <= int.MaxValue && number == Math.Truncate(number)
            ? checked((int)number)
            : 0;
        return amount > 0;
    }

    private static bool TemplateNamesPower(DataValue template, string powerKey)
    {
        if (!DataKey.TryParse(powerKey, out var parsed)) return false;
        return template.FindObjectProperty("params")?.FindObjectProperty("power_names")?
            .EnumerateStrings().Any(name => name.Equals(parsed.Identity, StringComparison.OrdinalIgnoreCase)) == true;
    }

    private static void AddLevelShiftDiagnostic(
        PackageRecord power,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics,
        string message)
    {
        diagnostics.Add(new BuildDiagnostic
        {
            Severity = DiagnosticSeverity.Error,
            Code = "MRBINCARNATE001",
            Title = "Incarnate level-shift evidence changed",
            Message = message,
            Provider = provider,
            RecordKey = power.Key,
            SourcePath = power.SourcePath,
            Impact = DiagnosticImpactKind.PlayableCalculation,
            PlayableReachable = power.Playable || power.Reachable
        });
    }

    private static void CompileDistanceChargeInputs(
        PackageRecord shell,
        PackageRecord payload,
        DataValue shellEffects,
        DataValue payloadEffects,
        ICollection<BuildDiagnostic> diagnostics,
        ProviderId provider)
    {
        var payloadMaximum = ReadInteger(payload, "max_targets_hit");
        var distanceDamage = EnumerateSourceTemplates(payloadEffects, "effects")
            .Where(item => IsTargetDamage(item.Template) &&
                           ReadString(item.Template, "magnitude_expression")
                               .Contains("distance", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var grants = EnumerateTemplateGroups(shellEffects)
            .Where(item => IsTemplateAttribute(item.Template, "Grant_Power") &&
                           item.Requires.Contains("distance", StringComparison.OrdinalIgnoreCase))
            .Select(item =>
            {
                var parameters = item.Template.FindObjectProperty("params");
                var grantedNames = parameters?.FindObjectProperty("power_names")?.EnumerateStrings().ToArray() ?? [];
                var grantedName = grantedNames.Length == 1 ? grantedNames[0] : string.Empty;
                return (item.Template, item.Path, item.Requires,
                    Count: parameters?.FindObjectProperty("count")?.IntegerOrDefault() ?? 0,
                    GrantedKey: string.IsNullOrWhiteSpace(grantedName)
                        ? string.Empty
                        : new DataKey("power", grantedName).Value);
            })
            .OrderBy(item => item.Count)
            .ToArray();
        if (payloadMaximum is < 1 or > 32 || distanceDamage.Length == 0 || grants.Length != 3 ||
            !grants.Select(item => item.Count).SequenceEqual([1, 2, 3]) ||
            grants.Any(item => string.IsNullOrWhiteSpace(item.GrantedKey) ||
                               !item.Requires.Contains($"distance' >= {(item.Count - 1) * 20}", StringComparison.OrdinalIgnoreCase)) ||
            !grants[0].Requires.Contains("distance' < 20", StringComparison.OrdinalIgnoreCase) ||
            !grants[1].Requires.Contains("distance' < 40", StringComparison.OrdinalIgnoreCase))
        {
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "HC-EXECUTED-PAYLOAD-001",
                Message = "The distance charge's executed payload or Blood Frenzy grants changed source shape.",
                Provider = provider,
                RecordKey = shell.Key,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });
            return;
        }

        const string distanceKey = "target-distance";
        SetProperty(shell, "planner_inputs", DataValue.FromList([
            PlannerInput(distanceKey, "Distance", "target-distance", shell.Key, 0, 65, 25, 1, "ft")
        ]));

        var bindings = new List<DataValue>();
        foreach (var item in distanceDamage)
        {
            bindings.Add(DataValue.FromObject([
                new DataProperty { Name = "input_key", Value = DataValue.From(distanceKey) },
                new DataProperty { Name = "kind", Value = DataValue.From("expression-variable") },
                new DataProperty { Name = "variable", Value = DataValue.From("distance") },
                new DataProperty { Name = "source_selector", Value = DataValue.From(item.Path) },
                new DataProperty { Name = "power_key", Value = DataValue.From(payload.Key) }
            ]));
        }

        foreach (var grant in grants)
        {
            var properties = new List<DataProperty>
            {
                new() { Name = "input_key", Value = DataValue.From(distanceKey) },
                new() { Name = "kind", Value = DataValue.From("derived-grant-count") },
                new() { Name = "source_selector", Value = DataValue.From(grant.Path) },
                new() { Name = "power_key", Value = DataValue.From(shell.Key) },
                new() { Name = "granted_power_key", Value = DataValue.From(grant.GrantedKey) },
                new() { Name = "grant_count", Value = DataValue.From((long)grant.Count) },
                new() { Name = "minimum", Value = DataValue.From((long)((grant.Count - 1) * 20)) }
            };
            if (grant.Count < 3)
                properties.Add(new DataProperty
                {
                    Name = "maximum_exclusive",
                    Value = DataValue.From((long)(grant.Count * 20))
                });
            bindings.Add(DataValue.FromObject(properties));
        }
        SetProperty(shell, "planner_input_bindings", DataValue.FromList(bindings));
        SetProperty(shell, "planner_primary_outcome_family", DataValue.From("Damage"));
    }

    private static DataValue PlannerInput(string key, string label, string kind, string owner,
        int minimum, int maximum, int fallback, int increment, string unit,
        string sharedLimitGroup = "", int sharedLimitMaximum = 0)
    {
        var properties = new List<DataProperty>
        {
            new() { Name = "key", Value = DataValue.From(key) },
            new() { Name = "label", Value = DataValue.From(label) },
            new() { Name = "kind", Value = DataValue.From(kind) },
            new() { Name = "owner", Value = DataValue.From(owner) },
            new() { Name = "minimum", Value = DataValue.From((long)minimum) },
            new() { Name = "maximum", Value = DataValue.From((long)maximum) },
            new() { Name = "default", Value = DataValue.From((long)fallback) },
            new() { Name = "increment", Value = DataValue.From((long)increment) }
        };
        if (!string.IsNullOrWhiteSpace(unit))
            properties.Add(new DataProperty { Name = "unit", Value = DataValue.From(unit) });
        if (!string.IsNullOrWhiteSpace(sharedLimitGroup))
        {
            properties.Add(new DataProperty { Name = "shared_limit_group", Value = DataValue.From(sharedLimitGroup) });
            properties.Add(new DataProperty { Name = "shared_limit_maximum", Value = DataValue.From((long)sharedLimitMaximum) });
        }
        return DataValue.FromObject(properties);
    }

    private static IEnumerable<(DataValue Template, string Path, string Requires)> EnumerateTemplateGroups(DataValue effects)
    {
        if (effects.Kind != DataValueKind.List) yield break;
        for (var groupIndex = 0; groupIndex < effects.Items.Count; groupIndex++)
        {
            var group = effects.Items[groupIndex];
            var requires = group.FindObjectProperty("requires_expression")?.StringOrEmpty() ?? string.Empty;
            var templates = group.FindObjectProperty("templates");
            if (templates?.Kind != DataValueKind.List) continue;
            for (var templateIndex = 0; templateIndex < templates.Items.Count; templateIndex++)
                yield return (templates.Items[templateIndex],
                    $"effects[{groupIndex}].templates[{templateIndex}]", requires);
        }
    }

    private static bool HasTargetDamage(DataValue effects) =>
        EnumerateSourceTemplates(effects, "effects").Any(item => IsTargetDamage(item.Template));

    private static bool IsTargetDamage(DataValue template)
    {
        var target = ReadString(template, "target");
        return !Normalize(target).Contains("self", StringComparison.Ordinal) &&
               ReadString(template, "aspect").Equals("Absolute", StringComparison.OrdinalIgnoreCase) &&
               (template.FindObjectProperty("attribs")?.EnumerateStrings()
                    .Any(attrib => Normalize(attrib).EndsWith("dmg", StringComparison.Ordinal)) ?? false);
    }

    private static bool IsTemplateAttribute(DataValue template, string attribute) =>
        template.FindObjectProperty("attribs")?.EnumerateStrings()
            .Any(value => value.Equals(attribute, StringComparison.OrdinalIgnoreCase)) == true;

    private static string ReadString(DataValue value, string name) =>
        value.FindObjectProperty(name)?.StringOrEmpty() ?? string.Empty;

    private static string ReadString(PackageRecord record, string name) =>
        record.TryGetProperty(name, out var value) ? value.StringOrEmpty() : string.Empty;

    private static int ReadInteger(PackageRecord record, string name) =>
        record.TryGetProperty(name, out var value) ? value.IntegerOrDefault() : 0;

    private static double ReadNumber(PackageRecord record, string name) =>
        record.TryGetProperty(name, out var value) ? value.NumberOrDefault() : 0d;

    private static IEnumerable<(DataValue Template, string Path)> EnumerateSourceTemplates(DataValue value, string path)
    {
        if (value.Kind == DataValueKind.List)
        {
            for (var index = 0; index < value.Items.Count; index++)
                foreach (var item in EnumerateSourceTemplates(value.Items[index], $"{path}[{index}]"))
                    yield return item;
        }
        else if (value.Kind == DataValueKind.Object)
        {
            if (path.Contains(".templates[", StringComparison.OrdinalIgnoreCase))
                yield return (value, path);
            else
                foreach (var property in value.Properties.Where(property => property.Value.Kind is DataValueKind.List or DataValueKind.Object))
                    foreach (var item in EnumerateSourceTemplates(property.Value, path + "." + property.Name))
                        yield return item;
        }
    }

    private static IEnumerable<(DataValue Template, string Path, bool Pve, bool Pvp)> EnumerateSourceTemplatesByMode(
        DataValue value, string path, bool pve = true, bool pvp = true)
    {
        if (value.Kind == DataValueKind.List)
        {
            for (var index = 0; index < value.Items.Count; index++)
                foreach (var item in EnumerateSourceTemplatesByMode(value.Items[index], $"{path}[{index}]", pve, pvp))
                    yield return item;
        }
        else if (value.Kind == DataValueKind.Object)
        {
            var mode = value.FindObjectProperty("is_pvp")?.StringOrEmpty();
            if (string.Equals(mode, "PVE_ONLY", StringComparison.OrdinalIgnoreCase)) pvp = false;
            if (string.Equals(mode, "PVP_ONLY", StringComparison.OrdinalIgnoreCase)) pve = false;
            if (path.Contains(".templates[", StringComparison.OrdinalIgnoreCase))
                yield return (value, path, pve, pvp);
            else
                foreach (var property in value.Properties.Where(property => property.Value.Kind is DataValueKind.List or DataValueKind.Object))
                    foreach (var item in EnumerateSourceTemplatesByMode(property.Value, path + "." + property.Name, pve, pvp))
                        yield return item;
        }
    }

    public static void CompileComputedTeamInherentMetadata(
        StagedProviderGraph graph,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        if (provider != ProviderId.Homecoming)
        {
            return;
        }

        const string inherentKey = "power:Inherent.Inherent.Vigilance";
        const string ownerKey = "archetype:Class_Defender";
        const string adjustmentKey = "power:Inherent.Inherent.Vigilance_PerTeamEndAdjustment";
        if (!graph.TryGet(inherentKey, out var inherent))
        {
            return;
        }

        if (!graph.TryGet(ownerKey, out var owner) || owner.Kind != RecordKind.Archetype ||
            !graph.TryGet(adjustmentKey, out var adjustment) || adjustment.Kind != RecordKind.Power)
        {
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "HC-COMPUTED-TEAM-001",
                Message = "Homecoming Vigilance computed-team records are incomplete.",
                Provider = provider,
                RecordKey = inherentKey,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                PlayableReachable = true
            });
            return;
        }

        SetProperty(inherent, "planner_inherent_owner_archetype_key", DataValue.From(ownerKey));
        SetProperty(inherent, "planner_inherent_presentation", DataValue.From("computed-team-context"));
        SetProperty(inherent, "planner_inherent_behavior", DataValue.From("computed-team-context"));
        SetProperty(inherent, "planner_team_adjustment_power_key", DataValue.From(adjustmentKey));
        if (!inherent.References.Any(reference =>
                reference.Relation.Equals("planner-state-resolution", StringComparison.OrdinalIgnoreCase) &&
                DataKeyComparer.Instance.Equals(reference.TargetKey, adjustmentKey)))
        {
            inherent.References.Add(new RecordReference
            {
                Relation = "planner-state-resolution",
                TargetKey = adjustmentKey,
                Required = true
            });
        }
    }

    private static bool IsPlannerClickBuff(
        PackageRecord power,
        IReadOnlyDictionary<string, PackageRecord> records,
        ICollection<BuildDiagnostic>? diagnostics, ProviderId provider)
    {
        if (!ReadStringValues(power, "type").Any(value =>
                Normalize(value) is "click" or "clickbuff") ||
            (provider == ProviderId.Homecoming &&
             power.Key.EndsWith(".Storm_Blast.Category_Five", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // An attack can also grant a timed Self effect. Its damage stays with the
        // attack, while the independent click-buff switch controls that Self
        // contribution in build totals.
        // Execute payloads under pet/redirect roots are delivery details, not
        // independently selectable player buffs. Keep the general execute rule
        // on the owning player power; redirected shells retain the narrower
        // reviewed maximum-health case below.
        if (HasSustainedCasterBuff(power) || HasSustainedMaximumHealthBuff(power) ||
            (!IsRedirectInfrastructure(power) &&
             !power.Key.StartsWith("power:Pets.", StringComparison.OrdinalIgnoreCase) &&
             !power.Key.StartsWith("power:Villain_Pets.", StringComparison.OrdinalIgnoreCase) &&
             HasSustainedExecutedCasterBuff(power, records)) ||
            HasReviewedParasiticCasterBuff(power, provider) || HasSummonedAllyAura(power, records) ||
            HasSustainedRedirectedCasterBuff(power, records) ||
            HasNamedReviewedHomecomingEmitterBuff(power, records, provider) ||
            IsReviewedAnonymousHomecomingBuff(power, diagnostics, provider))
        {
            return true;
        }

        return false;
    }

    private static bool HasSustainedRedirectedCasterBuff(
        PackageRecord power, IReadOnlyDictionary<string, PackageRecord> records)
    {
        if (!power.TryGetProperty("redirect", out var branches) || branches.Kind != DataValueKind.List)
            return false;

        var referenced = power.References
            .Where(reference => reference.Relation.Equals("redirect", StringComparison.OrdinalIgnoreCase))
            .Select(reference => reference.TargetKey)
            .ToHashSet(DataKeyComparer.Instance);
        foreach (var branch in branches.Items)
        {
            var name = branch.FindObjectProperty("name")?.StringOrEmpty() ?? string.Empty;
            var condition = branch.FindObjectProperty("requires")?.StringOrEmpty()?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name) || condition is "0" or "false")
                continue;

            var targetKey = new DataKey("power", name).Value;
            if (!referenced.Contains(targetKey) || !records.TryGetValue(targetKey, out var payload) ||
                payload.Kind != RecordKind.Power)
                continue;

            // A redirect is an alternate executed payload. Its Self stat effects
            // belong to the selected shell; a Self Range row only extends that
            // attack's delivery and does not alter the whole build.
            if (HasSustainedCasterBuff(payload, ignoreRangeOnly: true) ||
                HasSustainedExecutedCasterBuff(payload, records, maximumHealthOnly: true))
                return true;
        }

        return false;
    }

    private static bool HasSustainedExecutedCasterBuff(
        PackageRecord payload, IReadOnlyDictionary<string, PackageRecord> records,
        bool maximumHealthOnly = false)
    {
        var affectsPlayer = ReadStringValues(payload, "targets_affected").Any(IsCaster);
        foreach (var propertyName in new[] { "effects", "activation_effects" })
        {
            if (!payload.TryGetProperty(propertyName, out var groups))
                continue;
            foreach (var template in EnumerateClickBuffTemplates(groups))
            {
                if (template.FindObjectProperty("attribs")?.EnumerateStrings().Any(attribute =>
                        Normalize(attribute) == "executepower") != true)
                    continue;
                var target = Normalize(template.FindObjectProperty("target")?.StringOrEmpty() ?? "");
                if (target is not ("self" or "caster") &&
                    !(affectsPlayer && target is "anyaffected" or "affected" or "all"))
                    continue;
                var names = template.FindObjectProperty("params")?.FindObjectProperty("power_names")?
                    .EnumerateStrings() ?? [];
                foreach (var name in names)
                    if (records.TryGetValue(new DataKey("power", name).Value, out var executed) &&
                        executed.Kind == RecordKind.Power &&
                        ((!maximumHealthOnly && HasSustainedCasterBuff(executed, ignoreRangeOnly: true)) ||
                         HasSustainedMaximumHealthBuff(executed)))
                        return true;
            }
        }

        return false;
    }

    private static bool HasReviewedParasiticCasterBuff(PackageRecord power, ProviderId provider)
    {
        if (provider != ProviderId.Homecoming ||
            !(power.Key.EndsWith(".Bio_Organic_Armor.Parasitic_Aura", StringComparison.OrdinalIgnoreCase) ||
              power.Key.EndsWith(".Bio_Organic_Armor.Parasitic_Leech", StringComparison.OrdinalIgnoreCase)) ||
            !power.TryGetProperty("effects", out var effects))
            return false;

        // The foe debuff makes these powers offensive too, but their once-per-cast
        // self regeneration/recovery/absorb payload is a real sustained build buff.
        // Keep the exception tied to the reviewed source shape, not the power name alone.
        var baseGroup = effects.Kind == DataValueKind.List && effects.Items.Count > 0
            ? effects.Items[0]
            : null;
        return baseGroup?.FindObjectProperty("eval_flags")?.IntegerOrDefault() == 4 &&
               EnumerateSourceTemplates(baseGroup, "effects[0]").Any(item =>
                   IsSelfTemplate(item.Template) && IsSustainedBuffTemplate(item.Template) &&
                   (IsTemplateAttribute(item.Template, "Regeneration") ||
                    IsTemplateAttribute(item.Template, "Recovery") ||
                    IsTemplateAttribute(item.Template, "Absorb")));
    }

    private static bool HasNamedReviewedHomecomingEmitterBuff(
        PackageRecord power, IReadOnlyDictionary<string, PackageRecord> records, ProviderId provider)
    {
        if (provider != ProviderId.Homecoming ||
            !ReviewedHomecomingAnonymousBuffSuffixes.Any(suffix =>
                power.Key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) ||
            !ReadStringValues(power, "targets_affected").Any(IsCaster))
            return false;

        // These four reviewed click powers create a separate emitter. The
        // exported EntCreate power_names identify its Auto aura directly even
        // though entity_def is empty. The emitter's Ally (Alive) recipients
        // include its owner player: the emitter, not the player, is the caster.
        // Require an owner-eligible payload; an ally-only condition or attack
        // payload does not grant the player's active click-buff switch.
        foreach (var propertyName in new[] { "effects", "activation_effects" })
        {
            if (!power.TryGetProperty(propertyName, out var effects)) continue;
            foreach (var template in EnumerateObjectsDeep(effects))
            {
                if (template.FindObjectProperty("attribs")?.EnumerateStrings().Any(attribute =>
                        Normalize(attribute) == "createentity") != true ||
                    !string.Equals(template.FindObjectProperty("params")?.FindObjectProperty("type")?.StringOrEmpty(),
                        "EntCreate", StringComparison.OrdinalIgnoreCase) ||
                    !string.IsNullOrWhiteSpace(template.FindObjectProperty("params")?
                        .FindObjectProperty("entity_def")?.StringOrEmpty()) ||
                    !HasSustainedDuration(template.FindObjectProperty("duration")))
                    continue;

                var names = template.FindObjectProperty("params")?.FindObjectProperty("power_names")?
                    .EnumerateStrings() ?? [];
                foreach (var name in names)
                {
                    if (!records.TryGetValue(new DataKey("power", name).Value, out var payload) ||
                        ReadStringValues(payload, "target_requires").Any(value =>
                            !string.IsNullOrWhiteSpace(value)) ||
                        !IsAutomaticAllyAura(payload) ||
                        !HasUnconditionalOwnerEligibleAllyEffect(payload))
                        continue;
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasUnconditionalOwnerEligibleAllyEffect(PackageRecord payload)
    {
        foreach (var propertyName in new[] { "effects", "activation_effects" })
        {
            if (!payload.TryGetProperty(propertyName, out var groups) || groups.Kind != DataValueKind.List)
                continue;
            foreach (var group in groups.Items)
            {
                if (group.Kind != DataValueKind.Object ||
                    !string.IsNullOrWhiteSpace(group.FindObjectProperty("requires_expression")?.StringOrEmpty()) ||
                    group.FindObjectProperty("templates") is not { Kind: DataValueKind.List } templates)
                    continue;
                if (templates.Items.Any(template =>
                    Normalize(template.FindObjectProperty("target")?.StringOrEmpty() ?? "") is
                        "anyaffected" or "ally" or "friend" &&
                    IsSustainedBuffTemplate(template)))
                    return true;
            }
        }

        return false;
    }

    private static bool IsReviewedAnonymousHomecomingBuff(PackageRecord power,
        ICollection<BuildDiagnostic>? diagnostics, ProviderId provider)
    {
        // Some Homecoming ground/team buffs are implemented by anonymous server-created
        // emitters whose payload is absent from the export. Keep only the source-reviewed
        // sustained buff families. Anonymous entity lifetime by itself is never buff evidence;
        // in particular, Storm Blast's Category Five is an attack pseudo-pet.
        var targets = ReadStringValues(power, "target_type").Concat(ReadStringValues(power, "target_type_secondary"))
            .Concat(ReadStringValues(power, "targets_affected")).ToArray();
        if (targets.Length > 0 && !targets.Any(IsSelfOrAlly)) return false;
        var unresolved = new[] { "effects", "activation_effects" }
            .Where(name => power.TryGetProperty(name, out _))
            .Select(name => power.TryGetProperty(name, out var value) ? value : DataValue.Null())
            .SelectMany(EnumerateObjectsDeep)
            .Any(value =>
            {
                var parameters = value.FindObjectProperty("params");
                return !IsFoe(value.FindObjectProperty("target")?.StringOrEmpty() ?? "") &&
                       Normalize(value.FindObjectProperty("type")?.StringOrEmpty() ?? "") is not ("damage" or "knock" or "entcreate") &&
                       parameters?.FindObjectProperty("entity_def")?.Kind == DataValueKind.Null &&
                       Normalize(parameters.FindObjectProperty("type")?.StringOrEmpty() ?? "") == "entcreate" &&
                       value.FindObjectProperty("attribs")?.EnumerateStrings().Any(a => Normalize(a) == "createentity") == true &&
                       HasSustainedDuration(value.FindObjectProperty("duration")) &&
                       !new[] { "power_names", "powerset_names", "category_names" }.Any(name =>
                           parameters.FindObjectProperty(name)?.EnumerateStrings().Any(s => !string.IsNullOrWhiteSpace(s)) == true);
            });
        if (!unresolved) return false;
        if (provider != ProviderId.Homecoming ||
            !ReviewedHomecomingAnonymousBuffSuffixes.Any(suffix =>
                power.Key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (diagnostics != null && !diagnostics.Any(d => d.Code == "CLICK-BUFF-UNRESOLVED-SUMMON" && d.RecordKey == power.Key))
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Warning,
                Code = "CLICK-BUFF-UNRESOLVED-SUMMON",
                Provider = provider,
                RecordKey = power.Key,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                Message = "Retained the source-reviewed click-buff switch for a sustained team buff whose anonymous emitter has no exported entity or power payload. The switch classification is verified; emitted calculations remain unverified.",
                SuggestedResolution = "Import or verify the missing emitter payload before certifying its calculations."
            });
        return true;
    }

    private static bool HasSummonedAllyAura(PackageRecord power, IReadOnlyDictionary<string, PackageRecord> records)
    {
        // A non-commandable emitter can supply a real sustained ally buff. Inspect its
        // automatic payload, never infer a buff from entity lifetime, pet-only armor or
        // an attack/heal the pet's AI might choose to cast. This is classification only;
        // recipient/range/condition evaluation remains the runtime's responsibility.
        foreach (var reference in power.References.Where(r => r.Relation.Equals("summon-entity", StringComparison.OrdinalIgnoreCase)))
        {
            if (!records.TryGetValue(reference.TargetKey, out var entity) || entity.Kind != RecordKind.Entity ||
                !entity.TryGetProperty("pet_commandability", out var commandability) ||
                commandability.Kind is not (DataValueKind.Integer or DataValueKind.Number) || commandability.NumberOrDefault() > 0)
                continue;

            foreach (var payloadReference in entity.References)
            {
                if (!records.TryGetValue(payloadReference.TargetKey, out var payload)) continue;
                if (payloadReference.Relation.Equals("entity-power", StringComparison.OrdinalIgnoreCase) &&
                    IsAutomaticAllyAura(payload)) return true;
                if (!payloadReference.Relation.Equals("entity-powerset", StringComparison.OrdinalIgnoreCase) ||
                    payload.Kind != RecordKind.Powerset) continue;
                foreach (var member in payload.References.Where(r => r.Relation.Equals("powerset-power", StringComparison.OrdinalIgnoreCase)))
                    if (records.TryGetValue(member.TargetKey, out var memberPower) && IsAutomaticAllyAura(memberPower)) return true;
            }
        }

        // Deliberately bounded to entity -> power (or powerset -> power). Traversing
        // arbitrary pet graphs/AI here would turn a metadata classifier into a simulator.
        return false;
    }

    private static bool IsAutomaticAllyAura(PackageRecord power)
    {
        if (power.Kind != RecordKind.Power || !ReadStringValues(power, "type").Any(t => Normalize(t) == "auto") ||
            IsOffensive(power)) return false;

        var affectsAllies = ReadStringValues(power, "targets_affected").Any(IsExternalAlly);
        return new[] { "effects", "activation_effects" }
            .Where(name => power.TryGetProperty(name, out _))
            .Select(name => power.TryGetProperty(name, out var value) ? value : DataValue.Null())
            .SelectMany(EnumerateObjectsDeep)
            .Any(value =>
            {
                var target = value.FindObjectProperty("target")?.StringOrEmpty() ?? string.Empty;
                return (IsExternalAlly(target) || Normalize(target) == "anyaffected" && affectsAllies) &&
                       IsSustainedBuffTemplate(value);
            });
    }

    private static bool IsExternalAlly(string value) => Normalize(value) is var target &&
        (target.StartsWith("ally", StringComparison.Ordinal) || target.StartsWith("friend", StringComparison.Ordinal) ||
         target.StartsWith("team", StringComparison.Ordinal) || target is "owner" or "creator" or "8");

    private static bool HasSustainedCasterBuff(PackageRecord power, bool ignoreRangeOnly = false)
    {
        var affected = ReadStringValues(power, "targets_affected").ToArray();
        var affectsCaster = affected.Length > 0
            ? affected.Any(IsCaster)
            : ReadStringValues(power, "target_type")
                .Concat(ReadStringValues(power, "target_type_secondary"))
                .Any(IsCaster);

        return new[] { "effects", "activation_effects" }
            .Where(name => power.TryGetProperty(name, out _))
            .Select(name => power.TryGetProperty(name, out var value) ? value : DataValue.Null())
            .SelectMany(EnumerateClickBuffTemplates)
            .Any(value =>
            {
                // A subsecond heal on a revive is an instant outcome, not an
                // active build buff. Keep this duration check local to ClickBuff.
                if (!IsSustainedBuffTemplate(value) ||
                    (!HasSustainedDuration(value.FindObjectProperty("duration"), 1d) &&
                     string.IsNullOrWhiteSpace(value.FindObjectProperty("duration_expression")?.StringOrEmpty())))
                    return false;
                if (ignoreRangeOnly &&
                    value.FindObjectProperty("attribs")?.EnumerateStrings().All(attribute =>
                        Normalize(attribute) == "range") == true)
                    return false;
                var target = Normalize(value.FindObjectProperty("target")?.StringOrEmpty() ?? "");
                if (target is "self" or "caster")
                {
                    // A revive can have a short self-only stealth payload without being
                    // a sustained caster-stat buff. Keep substantive self effects such
                    // as Absorb Pain's regeneration penalty.
                    return affectsCaster || value.FindObjectProperty("attribs")?.EnumerateStrings().Any(attribute =>
                        !Normalize(attribute).StartsWith("stealthradius", StringComparison.Ordinal)) == true;
                }

                return affectsCaster && target is "anyaffected" or "affected" or "all";
            });
    }

    private static bool IsCaster(string value) => Normalize(value) is "self" or "caster";

    private static IEnumerable<DataValue> EnumerateClickBuffTemplates(DataValue groups)
    {
        if (groups.Kind == DataValueKind.List)
        {
            foreach (var group in groups.Items)
            foreach (var template in EnumerateClickBuffTemplates(group))
                yield return template;
            yield break;
        }
        if (groups.Kind != DataValueKind.Object)
            yield break;

        var tags = (groups.FindObjectProperty("tags")?.EnumerateStrings() ?? []).Select(Normalize);
        if (tags.Any(tag => tag is "defiance" or "increasestormstrength" or
                "attunebonus" or "apexpredator" or "senseisguidance" or "refreshreminder" ||
                tag.StartsWith("db", StringComparison.Ordinal) ||
                tag.StartsWith("streetcred", StringComparison.Ordinal)))
            yield break;

        if (groups.FindObjectProperty("templates") is { Kind: DataValueKind.List } templates)
        {
            // A Self damage-strength row beside a summoned entity or granted
            // power modifies that payload. It is not a lasting player buff.
            var hasCreatedPayload = templates.Items.Any(template =>
                template.FindObjectProperty("attribs")?.EnumerateStrings().Any(attribute =>
                    Normalize(attribute) is "createentity" or "grantpower") == true);
            foreach (var template in templates.Items)
            {
                var attributes = template.FindObjectProperty("attribs")?.EnumerateStrings().ToArray() ?? [];
                if (!hasCreatedPayload || Normalize(template.FindObjectProperty("aspect")?.StringOrEmpty() ?? "") != "strength" ||
                    attributes.Length == 0 || attributes.Any(attribute =>
                        !Normalize(attribute).EndsWith("dmg", StringComparison.Ordinal)))
                    yield return template;
            }
        }
        if (groups.FindObjectProperty("child_effects") is { Kind: DataValueKind.List } children)
            foreach (var template in EnumerateClickBuffTemplates(children))
                yield return template;
    }

    private static bool HasSustainedMaximumHealthBuff(PackageRecord power) =>
        new[] { "effects", "activation_effects" }
            .Where(name => power.TryGetProperty(name, out _))
            .Select(name => power.TryGetProperty(name, out var value) ? value : DataValue.Null())
            .SelectMany(EnumerateObjectsDeep)
            .Any(value =>
                Normalize(value.FindObjectProperty("target")?.StringOrEmpty() ?? "") is ("self" or "caster") &&
                Normalize(value.FindObjectProperty("aspect")?.StringOrEmpty() ?? "") == "maximum" &&
                value.FindObjectProperty("attribs")?.EnumerateStrings().Any(attribute =>
                    Normalize(attribute) == "hitpoints") == true &&
                IsSustainedBuffTemplate(value));

    private static bool IsSustainedBuffTemplate(DataValue value)
    {
        var target = value.FindObjectProperty("target")?.StringOrEmpty() ?? string.Empty;
        // AnyAffected is resolved against the owning power's TargetsAffected list. The
        // caller has already established that the power can affect self/allies, so only an
        // explicitly hostile template target should disqualify this row. Requiring every
        // template to repeat Self/Ally here incorrectly rejects provider-authored buffs such
        // as Incarnate.Destiny.Barrier_Core_Epiphany.
        if (IsFoe(target))
        {
            return false;
        }

        var duration = value.FindObjectProperty("duration");
        var durationExpression = value.FindObjectProperty("duration_expression")?.StringOrEmpty() ?? string.Empty;
        if (!HasSustainedDuration(duration) && string.IsNullOrWhiteSpace(durationExpression))
        {
            return false;
        }

        var type = Normalize(value.FindObjectProperty("type")?.StringOrEmpty() ?? string.Empty);
        var parameterType = Normalize(value.FindObjectProperty("params")?.FindObjectProperty("type")?.StringOrEmpty() ?? string.Empty);
        if (type is "damage" or "knock" or "entcreate" || parameterType == "entcreate")
        {
            return false;
        }

        var attributes = value.FindObjectProperty("attribs")?.EnumerateStrings().ToArray() ?? [];
        // Entity duration is a pet lifetime, not a buff duration. Current exports identify
        // creation in attribs/params while the template type is usually Magnitude. Cosmetic
        // translucency (including henchman relocation FX) is not a stat buff either. Reject
        // only this evidence; another template, activation effect or redirect may still buff.
        return attributes.Any(attribute => Normalize(attribute) is not
            ("null" or "canceleffects" or "createentity" or "entcreate" or "translucency" or
             "debtprotection" or
             "setmode" or "meter" or "globalchancemod") &&
            !Normalize(attribute).StartsWith("stealthradius", StringComparison.Ordinal));
    }

    private static bool HasSustainedDuration(DataValue? duration, double minimumSeconds = 0.25d)
    {
        if (duration == null)
        {
            return false;
        }

        if (duration.Kind is DataValueKind.Integer or DataValueKind.Number)
        {
            return duration.NumberOrDefault() > minimumSeconds;
        }

        var text = duration.StringOrEmpty().Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var token = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return double.TryParse(token, System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out var seconds) &&
               seconds > minimumSeconds;
    }

    private static bool IsOffensive(PackageRecord power)
    {
        if (ReadStringValues(power, "target_type")
            .Concat(ReadStringValues(power, "target_type_secondary"))
            .Concat(ReadStringValues(power, "targets_affected"))
            .Any(IsFoe))
        {
            return true;
        }

        if (ReadStringValues(power, "attack_types").Any(value =>
                OffensiveFragments.Any(fragment => Normalize(value).Contains(fragment, StringComparison.Ordinal))))
        {
            return true;
        }

        return new[] { "effects", "activation_effects" }
            .Where(name => power.TryGetProperty(name, out _))
            .Select(name => power.TryGetProperty(name, out var value) ? value : DataValue.Null())
            .SelectMany(EnumerateObjectsDeep)
            .Any(value =>
            {
                var target = value.FindObjectProperty("target")?.StringOrEmpty() ?? string.Empty;
                if (!IsFoe(target)) return false;
                var type = Normalize(value.FindObjectProperty("type")?.StringOrEmpty() ?? string.Empty);
                var attributes = value.FindObjectProperty("attribs")?.EnumerateStrings() ?? [];
                return type is "damage" or "knock" or "entcreate" ||
                       attributes.Any(attribute => OffensiveFragments.Any(fragment =>
                           Normalize(attribute).Contains(fragment, StringComparison.Ordinal)));
            });
    }

    private static IEnumerable<DataValue> EnumerateObjectsDeep(DataValue value)
    {
        if (value.Kind == DataValueKind.Object)
        {
            yield return value;
            foreach (var property in value.Properties)
            foreach (var nested in EnumerateObjectsDeep(property.Value))
                yield return nested;
        }
        else if (value.Kind == DataValueKind.List)
        {
            foreach (var item in value.Items)
            foreach (var nested in EnumerateObjectsDeep(item))
                yield return nested;
        }
    }

    private static bool IsFoe(string value) =>
        Normalize(value).Contains("foe", StringComparison.Ordinal) ||
        Normalize(value).Contains("enemy", StringComparison.Ordinal) ||
        Normalize(value).Contains("villain", StringComparison.Ordinal);

    private static bool IsSelfOrAlly(string value)
    {
        var normalized = Normalize(value);
        return normalized.Contains("self", StringComparison.Ordinal) ||
               normalized.Contains("caster", StringComparison.Ordinal) ||
               normalized.Contains("ally", StringComparison.Ordinal) ||
               normalized.Contains("friend", StringComparison.Ordinal) ||
               normalized.Contains("team", StringComparison.Ordinal) ||
               normalized.Contains("player", StringComparison.Ordinal);
    }

    private static string Normalize(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static void SetProperty(PackageRecord record, string name, DataValue value)
    {
        record.Properties.RemoveAll(property => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        record.Properties.Add(new DataProperty { Name = name, Value = value });
    }

    public static bool TryClassifyHardExcluded(
        PackageRecord record,
        ProviderCatalog catalog,
        out CatalogClassificationReason reason,
        out string explanation)
    {
        reason = CatalogClassificationReason.None;
        explanation = string.Empty;

        if (HomecomingReviewedScopeExclusions.IsReviewedRoot(record, catalog.Provider))
        {
            reason = CatalogClassificationReason.OutsidePlayerScope;
            explanation = "This exact source-verified event-marker or base-teleport implementation record has no character-build entry path; changed source or incoming links require review.";
            return true;
        }

        // Redirects are server-authored implementation powers. They are never
        // planner choices, but even placeholder/reward-looking redirect records
        // can be exact state or effect payloads and must remain available to the
        // runtime compiler.
        if (IsRedirectInfrastructure(record)) return false;

        // These are Homecoming source identities, not catalog presentation
        // decisions.  Pool.Fitness is the retired selectable pool replaced by
        // the provider's automatically granted Inherent.Fitness powers. Walk
        // has no useful static-build behavior and must not be retained merely
        // because the client exports it as an auto-issued/temporary power.
        if (catalog.Provider == ProviderId.Homecoming && IsOmittedHomecomingSystemRecord(record))
        {
            reason = CatalogClassificationReason.OutsidePlayerScope;
            explanation = DataKey.Parse(record.Key).Identity.StartsWith("Pool.Fitness", StringComparison.OrdinalIgnoreCase)
                ? "Homecoming retired the selectable Fitness pool; Mids uses the exact Inherent.Fitness powers instead."
                : "Walk is intentionally omitted because it has no useful static character-build behavior.";
            return true;
        }

        if (record.Kind != RecordKind.Power) return false;

        var identity = DataKey.Parse(record.Key).Identity;
        if (IsPlaceholder(record))
        {
            reason = CatalogClassificationReason.Placeholder;
            explanation = "Provider placeholder record has no selectable static-planner behavior.";
            return true;
        }

        if (identity.StartsWith("Inspirations.", StringComparison.OrdinalIgnoreCase))
        {
            reason = CatalogClassificationReason.PlannerIrrelevantReward;
            explanation = "Inspiration inventory/reward content is outside the static character-build model.";
            return true;
        }

        if (IsPlannerIrrelevantReward(record))
        {
            reason = CatalogClassificationReason.PlannerIrrelevantReward;
            explanation = "The power affects only XP, debt, Influence/Infamy, currency, or Inspiration rewards and does not change a static build.";
            return true;
        }

        if ((catalog.Provider == ProviderId.Homecoming && CosmeticDependencyPruner.IsVerifiedCosmeticPower(record)) ||
            IsCosmeticCostumePower(record))
        {
            reason = CatalogClassificationReason.PlannerIrrelevantCostume;
            explanation = "This is a cosmetic costume or disguise power. It changes appearance but does not belong in a static character build planner.";
            return true;
        }

        if (IsReviewedTestRecord(record, catalog))
        {
            reason = CatalogClassificationReason.TestOrDevelopmentRecord;
            explanation = "The exact provider catalog identifies this as test/development content rather than a player power.";
            return true;
        }

        return false;
    }

    private static bool IsOmittedHomecomingSystemRecord(PackageRecord record)
    {
        if (record.Kind is not (RecordKind.Power or RecordKind.Powerset)) return false;
        var identity = DataKey.Parse(record.Key).Identity;
        if (identity.Equals("Pool.Fitness", StringComparison.OrdinalIgnoreCase) ||
            identity.StartsWith("Pool.Fitness.", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return record.Kind == RecordKind.Power &&
               (identity.Equals("Inherent.Inherent.Walk", StringComparison.OrdinalIgnoreCase) ||
                identity.Equals("Temporary_Powers.Temporary_Powers.Walk", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsCosmeticCostumePower(PackageRecord record)
    {
        if (!HasTypedCostumeEffect(record)) return false;

        var powerset = OwningPowerset(record);
        var identity = string.IsNullOrWhiteSpace(powerset)
            ? DataKey.Parse(record.Key).Identity
            : DataKey.Parse(powerset).Identity;

        // A namespace and a Costume parameter do not prove that the whole power
        // is cosmetic. Prestige animal forms also grant movement buffs, so keep
        // any power with a non-costume effect or a gameplay link.
        var cosmeticNamespace = identity.StartsWith("Temporary_Powers.", StringComparison.OrdinalIgnoreCase) ||
                                identity.StartsWith("Prestige.", StringComparison.OrdinalIgnoreCase) ||
                                identity.StartsWith("Event.", StringComparison.OrdinalIgnoreCase) ||
                                identity.StartsWith("SummerEvent.", StringComparison.OrdinalIgnoreCase);
        if (!cosmeticNamespace ||
            record.TryGetProperty("redirect", out var redirects) &&
            (redirects.Kind != DataValueKind.List || redirects.Items.Count != 0) ||
            record.TryGetProperty("chain_into_power_name", out var chain) &&
            !string.IsNullOrWhiteSpace(chain.StringOrEmpty()) ||
            record.TryGetProperty("planner_state_payloads", out var payloads) &&
            (payloads.Kind != DataValueKind.List || payloads.Items.Count != 0))
            return false;

        if (record.TryGetProperty("attrib_cache", out var cache) &&
            (cache.Kind != DataValueKind.List || cache.Items.Any(attribute =>
                !attribute.StringOrEmpty().Equals("Set_Costume", StringComparison.OrdinalIgnoreCase))))
            return false;

        var costumeTemplates = 0;
        foreach (var property in new[] { "effects", "activation_effects" })
        {
            if (record.TryGetProperty(property, out var groups) &&
                !HasOnlyCostumeTemplates(groups, ref costumeTemplates))
                return false;
        }

        return costumeTemplates > 0;
    }

    private static bool HasOnlyCostumeTemplates(DataValue groups, ref int costumeTemplates)
    {
        if (groups.Kind != DataValueKind.List) return false;
        foreach (var group in groups.Items)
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
                costumeTemplates++;
            }

            if (group.FindObjectProperty("child_effects") is { } children &&
                !HasOnlyCostumeTemplates(children, ref costumeTemplates))
                return false;
        }

        return true;
    }

    private static bool HasTypedCostumeEffect(PackageRecord record)
    {
        foreach (var property in new[] { "effects", "activation_effects" })
        {
            if (!record.TryGetProperty(property, out var value)) continue;
            if (EnumerateNamedStringValues(value, "type")
                .Any(type => type.Equals("Costume", StringComparison.OrdinalIgnoreCase))) return true;
        }

        return false;
    }

    public static bool IsPlaceholder(PackageRecord record)
    {
        var identity = DataKey.Parse(record.Key).Identity;
        var finalSegment = identity.Split('.', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
        return finalSegment.Equals("Nothing", StringComparison.OrdinalIgnoreCase) ||
               record.DisplayName.Equals("Nothing", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReviewedTestRecord(PackageRecord record, ProviderCatalog catalog)
    {
        if (!catalog.TryGetEntry(record.Key, out var entry) ||
            entry.Disposition != CatalogDisposition.IntentionallyExcluded) return false;
        var identity = DataKey.Parse(record.Key).Identity;
        var testNamed = identity.Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Any(part => part.Equals("Test", StringComparison.OrdinalIgnoreCase) ||
                         part.EndsWith("_Test", StringComparison.OrdinalIgnoreCase) ||
                         part.StartsWith("Test_", StringComparison.OrdinalIgnoreCase));
        return testNamed && entry.Reason.Contains("test", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPlannerIrrelevantReward(PackageRecord record)
    {
        var attributes = ReadStringValues(record, "attrib_cache")
            .Concat(ReadEffectAttributes(record))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (attributes.Any(attribute => CombatAttributes.Contains(attribute))) return false;
        if (attributes.Length > 0 && attributes.All(IsPlannerIrrelevantAttribute)) return true;

        // Some reward powers are exported through Global_Chance_Mod and identify
        // their reward only in the exact internal identity/help. Require both the
        // reward family identity and corroborating source text; a display-name
        // fragment by itself is deliberately insufficient.
        var identity = DataKey.Parse(record.Key).Identity;
        var rewardIdentity = ContainsRewardTerm(identity);
        var help = record.TryGetProperty("display_help", out var helpValue)
            ? helpValue.StringOrEmpty()
            : string.Empty;
        return rewardIdentity && ContainsRewardTerm(help) &&
               identity.StartsWith("Temporary_Powers.", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPlannerIrrelevantAttribute(string value) =>
        PlannerIrrelevantAttributes.Contains(value) || ContainsRewardTerm(value);

    private static bool ContainsRewardTerm(string value) =>
        value.Contains("Experience", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("_XP", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("XP_", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("_Inf_", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("Influence", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("Infamy", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("Inspiration", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("Debt", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("Architect_Ticket", StringComparison.OrdinalIgnoreCase) ||
        value.Contains("Currency", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> ReadEffectAttributes(PackageRecord record)
    {
        foreach (var property in new[] { "effects", "activation_effects" })
        {
            if (!record.TryGetProperty(property, out var value)) continue;
            foreach (var text in EnumerateNamedStringValues(value, "attribs")) yield return text;
        }
    }

    private static IEnumerable<string> ReadStringValues(PackageRecord record, string property)
    {
        if (!record.TryGetProperty(property, out var value)) yield break;
        foreach (var text in EnumerateStrings(value)) yield return text;
    }

    private static IEnumerable<string> EnumerateNamedStringValues(DataValue value, string propertyName)
    {
        if (value.Kind == DataValueKind.Object)
        {
            foreach (var property in value.Properties)
            {
                if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var text in EnumerateStrings(property.Value)) yield return text;
                }
                foreach (var text in EnumerateNamedStringValues(property.Value, propertyName)) yield return text;
            }
        }
        else if (value.Kind == DataValueKind.List)
        {
            foreach (var item in value.Items)
                foreach (var text in EnumerateNamedStringValues(item, propertyName)) yield return text;
        }
    }

    private static IEnumerable<string> EnumerateStrings(DataValue value)
    {
        if (value.Kind == DataValueKind.String)
        {
            if (!string.IsNullOrWhiteSpace(value.StringValue)) yield return value.StringValue;
            yield break;
        }
        if (value.Kind == DataValueKind.List)
        {
            foreach (var item in value.Items)
                foreach (var text in EnumerateStrings(item)) yield return text;
        }
        else if (value.Kind == DataValueKind.Object)
        {
            foreach (var property in value.Properties)
                foreach (var text in EnumerateStrings(property.Value)) yield return text;
        }
    }
}
