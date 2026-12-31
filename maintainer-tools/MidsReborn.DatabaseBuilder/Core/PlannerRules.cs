using MidsReborn.Data;
using System.Security.Cryptography;
using System.Text;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MidsReborn.DatabaseBuilder.Core;

public sealed class PlannerRuleSet
{
    public const int CurrentSchemaVersion = 4;

    // Every provider has these named channels. Additional named channels come
    // from each class's Base vector; unnamed index_N slots are provenance only.
    private static readonly string[] CommonDamageChannels =
    [
        "smashing", "lethal", "fire", "cold", "energy", "negative_energy",
        "psionic", "heal", "special", "toxic", "radiation", "electrical"
    ];

    public List<FixedPowerSlotGrant> FixedPowerSlotGrants { get; } = [];

    public List<PlannerRuleOperation> PlannerOverrides { get; } = [];

    public List<DiagnosticWaiver> Waivers { get; } = [];

    public LegacyCompatibilityRules LegacyCompatibility { get; private set; } = new();

    public List<PlannerStateFamilyEnablement> PlannerStateFamilies { get; } = [];

    public List<StaticProjectionOverride> StaticProjectionOverrides { get; } = [];

    public string Digest { get; private set; } = string.Empty;

    public static PlannerRuleSet Load(string? directory, ProviderId provider)
    {
        var combined = new PlannerRuleSet
        {
            Digest = Convert.ToHexString(SHA256.HashData([])).ToLowerInvariant()
        };
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return combined;
        }

        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .WithEnumNamingConvention(UnderscoredNamingConvention.Instance)
            .WithDuplicateKeyChecking()
            .Build();

        var sharedPath = Path.Combine(directory, "shared.yaml");
        var providerPath = Path.Combine(directory, $"{provider.ToString().ToLowerInvariant()}.yaml");
        var shared = LoadFile(sharedPath, deserializer, "shared", isShared: true, provider);
        var providerFile = LoadFile(providerPath, deserializer, provider.ToString(), isShared: false, provider);

        AddFile(combined, shared, sharedPath, isShared: true, provider);
        AddFile(combined, providerFile, providerPath, isShared: false, provider);
        ValidateCombined(combined);
        combined.Digest = ComputeDigest(sharedPath, providerPath);
        return combined;
    }

    private static string ComputeDigest(params string[] paths)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var path in paths.OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal))
        {
            var name = Encoding.UTF8.GetBytes(Path.GetFileName(path));
            hash.AppendData(name);
            hash.AppendData([0]);
            if (File.Exists(path)) hash.AppendData(File.ReadAllBytes(path));
            hash.AppendData([0]);
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    internal void ApplyProviderFacts(
        StagedProviderGraph graph,
        ProviderId provider,
        List<BuildDiagnostic> diagnostics,
        IEnumerable<FixedPowerSlotGrantFact> facts)
    {
        foreach (var fact in facts)
        {
            if (!graph.TryGet(fact.TargetPower, out var target))
            {
                AddFactError(diagnostics, provider, fact, "MRBFACT001", $"Fixed-slot target '{fact.TargetPower}' does not exist.");
                continue;
            }

            if (target.Kind != RecordKind.Power)
            {
                AddFactError(diagnostics, provider, fact, "MRBFACT002", $"Fixed-slot target '{fact.TargetPower}' is not a power.");
                continue;
            }

            var basis = ParseLevelBasis(fact.LevelBasis);
            var levels = fact.GrantLevels.OrderBy(level => level).ToList();
            var provenance = new PackageProvenance
            {
                SourcePath = target.SourcePath,
                SourceHash = target.SourceHash,
                SourceField = fact.TemporaryUntilOmniField,
                SemanticReference = fact.Evidence.ServerSemanticReference,
                Reason = fact.Reason,
                TemporaryFallback = true
            };

            if (!string.IsNullOrWhiteSpace(fact.TemporaryUntilOmniField) &&
                target.TryGetProperty(fact.TemporaryUntilOmniField, out var omniValue) &&
                omniValue.Kind != DataValueKind.Null)
            {
                var omniLevels = ReadIntegerList(omniValue);
                provenance.TemporaryFallback = false;
                if (!levels.SequenceEqual(omniLevels))
                {
                    AddFactError(
                        diagnostics,
                        provider,
                        fact,
                        "MRBFACT003",
                        $"Omni field '{fact.TemporaryUntilOmniField}' supplies [{string.Join(", ", omniLevels)}], but the temporary rule supplies [{string.Join(", ", levels)}].");
                    continue;
                }

                diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Information,
                    Code = "MRBFACT010",
                    Message = $"Omni now supplies '{fact.TemporaryUntilOmniField}' for '{fact.TargetPower}'; remove the matching temporary provider fact.",
                    Provider = provider,
                    RecordKey = fact.TargetPower,
                    SourcePath = target.SourcePath,
                    SourceField = fact.TemporaryUntilOmniField,
                    PlayableReachable = true
                });
            }
            else
            {
                if (!StringComparer.OrdinalIgnoreCase.Equals(fact.Evidence.OmniSourcePath, target.SourcePath))
                {
                    AddFactError(diagnostics, provider, fact, "MRBFACT004", $"Fact source path '{fact.Evidence.OmniSourcePath}' does not match '{target.SourcePath}'.");
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(fact.Evidence.ExpectedSourceHash, target.SourceHash))
                {
                    AddFactError(diagnostics, provider, fact, "MRBFACT005", $"Fact source changed upstream. Expected '{fact.Evidence.ExpectedSourceHash}', found '{target.SourceHash}'.");
                    continue;
                }
            }

            FixedPowerSlotGrants.Add(new FixedPowerSlotGrant
            {
                RuleKey = DataKey.Parse(fact.Id).Value,
                TargetPowerKey = DataKey.Parse(fact.TargetPower).Value,
                LevelBasis = basis,
                GrantLevels = levels,
                Provenance = provenance
            });
        }
    }

    internal void ApplyPlannerOverrides(StagedProviderGraph graph, ProviderId provider, List<BuildDiagnostic> diagnostics)
    {
        foreach (var operation in PlannerOverrides)
        {
            try
            {
                Apply(operation, graph, provider, diagnostics);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or InvalidDataException)
            {
                AddOverrideError(operation, graph, provider, diagnostics, ex.Message);
            }
        }
    }

    // These fields are generated after ordinary planner rules run. A reviewed patch must
    // replace the finished metadata rather than be overwritten or merged by a classifier.
    internal void ApplyFinalPlannerOverrides(StagedProviderGraph graph, ProviderId provider, List<BuildDiagnostic> diagnostics)
    {
        foreach (var operation in PlannerOverrides.Where(operation =>
                     operation.Operation.Trim().Equals("click-buff", StringComparison.OrdinalIgnoreCase) ||
                     operation.Operation.Trim().Equals("planner-input", StringComparison.OrdinalIgnoreCase) ||
                     operation.Operation.Trim().Equals("patch", StringComparison.OrdinalIgnoreCase) &&
                     operation.Properties.Keys.Any(IsGeneratedPlannerProperty)))
        {
            try
            {
                var target = GetRequiredTarget(graph, operation);
                VerifyExpectedHash(operation, target, provider);
                if (target.Kind != RecordKind.Power)
                    throw new InvalidOperationException($"Generated planner metadata override '{operation.Id}' must target a power.");

                if (operation.Operation.Trim().Equals("click-buff", StringComparison.OrdinalIgnoreCase))
                {
                    if (operation.ExpectedClickBuff is not bool expected || operation.ClickBuff is not bool corrected)
                        throw new InvalidOperationException($"Click-buff correction '{operation.Id}' is missing its original or replacement Boolean.");
                    var current = target.TryGetProperty("planner_click_buff", out var value) &&
                                  value.Kind == DataValueKind.Boolean
                        ? value.BooleanValue
                        : throw new InvalidOperationException($"Click-buff correction '{operation.Id}' has no generated Boolean value.");
                    if (current != expected)
                        throw new InvalidOperationException($"Click-buff correction '{operation.Id}' expected planner_click_buff={expected}, found {current}.");
                    target.Properties.RemoveAll(property => property.Name == "planner_click_buff");
                    target.Properties.Add(new DataProperty
                    {
                        Name = "planner_click_buff", Value = DataValue.From(corrected)
                    });
                    continue;
                }

                if (operation.Operation.Trim().Equals("planner-input", StringComparison.OrdinalIgnoreCase))
                {
                    ApplyPlannerInputCorrection(operation, graph);
                    continue;
                }

                var properties = ConvertProperties(operation.Properties
                    .Where(pair => IsGeneratedPlannerProperty(pair.Key))
                    .ToDictionary(pair => pair.Key, pair => pair.Value));
                foreach (var property in properties)
                {
                    NormalizeGeneratedPlannerScalars(property);
                    var valid = property.Value.Kind == DataValueKind.Null || (property.Name switch
                    {
                        "planner_click_buff" => property.Value.Kind == DataValueKind.Boolean,
                        "planner_inputs" or "planner_input_bindings" => property.Value.Kind == DataValueKind.List,
                        "planner_primary_outcome_family" => property.Value.Kind == DataValueKind.String &&
                            property.Value.StringValue is "Damage" or "Heal" or "Absorb" or "Endurance" or "Defense",
                        _ => false
                    });
                    if (!valid)
                        throw new InvalidOperationException($"Generated planner metadata override '{operation.Id}' has an invalid '{property.Name}' value.");
                }

                foreach (var property in properties)
                {
                    target.Properties.RemoveAll(existing => StringComparer.Ordinal.Equals(existing.Name, property.Name));
                    // An explicit YAML null removes generated metadata. A remaining input or
                    // binding must still pass the normal package pair/source validation.
                    if (property.Value.Kind != DataValueKind.Null)
                        target.Properties.Add(property);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or InvalidDataException)
            {
                AddOverrideError(operation, graph, provider, diagnostics, ex.Message);
            }
        }
    }

    private static bool IsGeneratedPlannerProperty(string property) => property is
        "planner_click_buff" or "planner_inputs" or "planner_input_bindings" or
        "planner_primary_outcome_family";

    internal static PlannerInputRuleSnapshot ReadPlannerInput(PackageRecord power, string inputKey)
    {
        if (power.Kind != RecordKind.Power ||
            !power.TryGetProperty("planner_inputs", out var definitions) || definitions.Kind != DataValueKind.List ||
            !power.TryGetProperty("planner_input_bindings", out var bindings) || bindings.Kind != DataValueKind.List)
            throw new InvalidOperationException($"Power '{power.Key}' has no complete planner input metadata.");

        static DataValue? Field(DataValue item, string name) => item.Kind == DataValueKind.Object
            ? item.Properties.SingleOrDefault(property => property.Name == name)?.Value
            : null;
        static string Text(DataValue item, string name) => Field(item, name) is { Kind: DataValueKind.String } value
            ? value.StringValue : throw new InvalidOperationException($"Planner input field '{name}' is not a string.");
        static int Number(DataValue item, string name) => Field(item, name) is { Kind: DataValueKind.Integer } value &&
            value.IntegerValue is >= int.MinValue and <= int.MaxValue
            ? (int)value.IntegerValue : throw new InvalidOperationException($"Planner input field '{name}' is not an integer.");

        var matching = definitions.Items.Where(item => item.Kind == DataValueKind.Object &&
            Field(item, "key") is { Kind: DataValueKind.String } key && key.StringValue == inputKey).ToArray();
        if (matching.Length != 1)
            throw new InvalidOperationException($"Power '{power.Key}' has no unique planner input '{inputKey}'.");
        var definition = matching[0];
        return new PlannerInputRuleSnapshot
        {
            Label = Text(definition, "label"), Minimum = Number(definition, "minimum"),
            Maximum = Number(definition, "maximum"), DefaultValue = Number(definition, "default"),
            Bindings = bindings.Items.Where(item => item.Kind == DataValueKind.Object &&
                Field(item, "input_key") is { Kind: DataValueKind.String } key && key.StringValue == inputKey)
                .Select(item => new PlannerInputBindingSelector
                {
                    Kind = Text(item, "kind"), PowerKey = Text(item, "power_key"),
                    SourceSelector = Text(item, "source_selector")
                }).ToList()
        };
    }

    internal static PlannerInputRuleSnapshot ReadPlannerInput(PowerPlannerInputContract power, string inputKey)
    {
        var definition = power.Definitions.Single(item => item.Key == inputKey);
        return new PlannerInputRuleSnapshot
        {
            Label = definition.Label,
            Minimum = definition.Minimum,
            Maximum = definition.Maximum,
            DefaultValue = definition.DefaultValue,
            Bindings = power.Bindings.Where(item => item.InputKey == inputKey)
                .Select(item => new PlannerInputBindingSelector
                {
                    Kind = item.Kind,
                    PowerKey = item.PowerKey,
                    SourceSelector = item.SourceSelector
                }).ToList()
        };
    }

    private static void ApplyPlannerInputCorrection(PlannerRuleOperation operation, StagedProviderGraph graph)
    {
        var target = GetRequiredTarget(graph, operation);
        var correction = operation.PlannerInput ?? throw new InvalidOperationException(
            $"Planner-input correction '{operation.Id}' has no typed payload.");
        var actual = ReadPlannerInput(target, correction.InputKey);
        if (!SnapshotsEqual(actual, correction.Expected))
            throw new InvalidOperationException($"Planner-input correction '{operation.Id}' no longer matches generated input '{correction.InputKey}'.");

        if (correction.Corrected.Bindings.Count != actual.Bindings.Count ||
            string.IsNullOrWhiteSpace(correction.Corrected.Label) ||
            correction.Corrected.Minimum < 0 || correction.Corrected.Maximum < correction.Corrected.Minimum ||
            correction.Corrected.DefaultValue < correction.Corrected.Minimum ||
            correction.Corrected.DefaultValue > correction.Corrected.Maximum)
            throw new InvalidOperationException($"Planner-input correction '{operation.Id}' has invalid replacement bounds or bindings.");
        for (var index = 0; index < actual.Bindings.Count; index++)
        {
            var original = actual.Bindings[index];
            var corrected = correction.Corrected.Bindings[index];
            if (original.Kind != corrected.Kind ||
                !DataKeyComparer.Instance.Equals(original.PowerKey, corrected.PowerKey) ||
                !graph.TryGet(corrected.PowerKey, out var bindingPower) ||
                !IsAuthoredEffectTemplate(bindingPower, corrected.SourceSelector))
                throw new InvalidOperationException($"Planner-input correction '{operation.Id}' binding '{corrected.SourceSelector}' does not identify an authored effect object on '{corrected.PowerKey}'.");
        }

        var definitions = target.Properties.Single(property => property.Name == "planner_inputs").Value.Items;
        var definition = definitions.Single(item => item.FindObjectProperty("key")?.StringOrEmpty() == correction.InputKey);
        SetField(definition, "label", DataValue.From(correction.Corrected.Label));
        SetField(definition, "minimum", DataValue.From((long)correction.Corrected.Minimum));
        SetField(definition, "maximum", DataValue.From((long)correction.Corrected.Maximum));
        SetField(definition, "default", DataValue.From((long)correction.Corrected.DefaultValue));

        var bindings = target.Properties.Single(property => property.Name == "planner_input_bindings").Value.Items
            .Where(item => item.FindObjectProperty("input_key")?.StringOrEmpty() == correction.InputKey).ToArray();
        for (var index = 0; index < bindings.Length; index++)
            SetField(bindings[index], "source_selector", DataValue.From(correction.Corrected.Bindings[index].SourceSelector));

        // The same reviewed fields form the typed package section. Refuse metadata
        // that cannot be represented by that contract, before package validation.
        _ = PlannerInputCatalogSection.FromReviewedRecords([target]);

        static void SetField(DataValue value, string name, DataValue replacement) =>
            value.Properties.Single(property => property.Name == name).Value = replacement;
    }

    internal static bool SnapshotsEqual(PlannerInputRuleSnapshot left, PlannerInputRuleSnapshot right) =>
        left.Label == right.Label && left.Minimum == right.Minimum &&
        left.Maximum == right.Maximum && left.DefaultValue == right.DefaultValue &&
        left.Bindings.Count == right.Bindings.Count &&
        left.Bindings.Zip(right.Bindings).All(pair =>
            pair.First.Kind == pair.Second.Kind &&
            DataKeyComparer.Instance.Equals(pair.First.PowerKey, pair.Second.PowerKey) &&
            pair.First.SourceSelector == pair.Second.SourceSelector);

    internal static DataValue? ResolveSelector(PackageRecord power, string selector)
    {
        DataValue? current = DataValue.FromObject(power.Properties);
        foreach (var segment in selector.Split('.'))
        {
            var bracket = segment.IndexOf('[');
            var name = bracket < 0 ? segment : segment[..bracket];
            current = current?.Kind == DataValueKind.Object
                ? current.Properties.SingleOrDefault(property => property.Name == name)?.Value : null;
            if (current == null) return null;
            if (bracket < 0) continue;
            if (!segment.EndsWith(']') || current.Kind != DataValueKind.List ||
                !int.TryParse(segment[(bracket + 1)..^1], out var index) ||
                index < 0 || index >= current.Items.Count) return null;
            current = current.Items[index];
        }
        return current;
    }

    internal static bool IsAuthoredEffectTemplate(PackageRecord power, string selector) =>
        selector.StartsWith("effects[", StringComparison.Ordinal) &&
        selector.Contains(".templates[", StringComparison.Ordinal) &&
        ResolveSelector(power, selector) is { Kind: DataValueKind.Object } effect &&
        effect.FindObjectProperty("attribs") is { Kind: DataValueKind.List, Items.Count: > 0 };

    private static void NormalizeGeneratedPlannerScalars(DataProperty property)
    {
        // YamlDotNet's object-valued properties preserve scalar text. Convert only
        // the fields whose package schema requires numbers or a Boolean; labels,
        // keys, selectors, and other intentional strings stay untouched.
        if (property.Name == "planner_click_buff" && property.Value.Kind == DataValueKind.String &&
            bool.TryParse(property.Value.StringValue, out var clickBuff))
        {
            property.Value = DataValue.From(clickBuff);
            return;
        }

        if (property.Name is not ("planner_inputs" or "planner_input_bindings") ||
            property.Value.Kind != DataValueKind.List)
            return;

        foreach (var descriptor in property.Value.Items.Where(item => item.Kind == DataValueKind.Object))
        foreach (var field in descriptor.Properties.Where(field => field.Value.Kind == DataValueKind.String))
        {
            if (field.Name == "seconds_per_foe" &&
                double.TryParse(field.Value.StringValue, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var seconds))
            {
                field.Value = DataValue.From(seconds);
            }
            else if (field.Name is "minimum" or "maximum" or "default" or "increment" or
                     "duration_seconds" or "shared_limit_maximum" or "copy_limit" or
                     "grant_count" or "maximum_exclusive" &&
                     long.TryParse(field.Value.StringValue, System.Globalization.NumberStyles.Integer,
                         System.Globalization.CultureInfo.InvariantCulture, out var integer))
            {
                field.Value = DataValue.From(integer);
            }
        }
    }

    private static void AddOverrideError(PlannerRuleOperation operation, StagedProviderGraph graph,
        ProviderId provider, List<BuildDiagnostic> diagnostics, string message)
    {
        graph.TryGet(operation.Key, out var target);
        var expectedHash = operation.Shared
            ? operation.ExpectedSourceHashes.GetValueOrDefault(provider.ToString().ToLowerInvariant(), string.Empty)
            : operation.ExpectedSourceHash;
        var stale = target is not null && !StringComparer.OrdinalIgnoreCase.Equals(expectedHash, target.SourceHash);
        var guardedField = stale ? DescribeGuardedField(operation, target!) : string.Empty;
        diagnostics.Add(new BuildDiagnostic
        {
            Severity = DiagnosticSeverity.Error,
            Code = "MRBRULE001",
            Message = stale
                ? $"{message} Rule '{operation.Id}' in '{operation.RuleFile}' guards " +
                  $"'{operation.SourceSelector}'.{guardedField}"
                : message,
            Provider = provider,
            RecordKey = operation.Key,
            SourcePath = stale ? target!.SourcePath : operation.RuleFile,
            SourceField = stale ? operation.SourceSelector : string.Empty,
            RuleId = stale ? operation.Id : string.Empty,
            ExpectedSourceHash = stale ? expectedHash : string.Empty,
            ActualSourceHash = stale ? target!.SourceHash : string.Empty,
            SuggestedResolution = stale
                ? "Compare the reviewed and current Omni records. Confirm every changed mechanic before updating or removing this rule; do not replace only its source hash."
                : string.Empty
        });
    }

    private static string DescribeGuardedField(PlannerRuleOperation operation, PackageRecord target)
    {
        if (operation.Operation.Equals("effect-applicability", StringComparison.OrdinalIgnoreCase) &&
            TryParseEffectGroupSelector(operation.SourceSelector, out var index) &&
            target.TryGetProperty("effects", out var effects) &&
            effects.Kind == DataValueKind.List && index < effects.Items.Count)
        {
            var current = effects.Items[index].FindObjectProperty("is_pvp")?.StringOrEmpty() ?? "<missing>";
            return $" Expected is_pvp='{operation.ExpectedIsPvp}'; current source is_pvp='{current}'.";
        }
        if (operation.Operation.Equals("click-buff", StringComparison.OrdinalIgnoreCase) &&
            target.TryGetProperty("planner_click_buff", out var clickBuff) &&
            clickBuff.Kind == DataValueKind.Boolean)
            return $" Expected generated click-buff={operation.ExpectedClickBuff}; current generated click-buff={clickBuff.BooleanValue}.";
        return string.Empty;
    }

    internal void ValidatePlayableArchetypeCaps(StagedProviderGraph graph, ProviderId provider, List<BuildDiagnostic> diagnostics)
    {
        const string resistanceProperty = "planner_damage_resistance_cap";
        const string damageProperty = "planner_damage_strength_cap";
        foreach (var archetype in graph.Records.Where(record => record.Kind == RecordKind.Archetype && record.Playable))
        {
            if (archetype.TryGetProperty(resistanceProperty, out _) || archetype.TryGetProperty(damageProperty, out _))
                AddCapError(archetype, provider, diagnostics, "MRBCAP003",
                    "A flat planner cap would compete with this class's named source vectors.");

            var requiredChannels = CommonDamageChannels.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (archetype.TryGetProperty("attrib_base", out var baseAttributes) &&
                FindObjectField(baseAttributes, "damage_type") is { Kind: DataValueKind.Object } baseDamage)
                requiredChannels.UnionWith(baseDamage.Properties.Select(property => property.Name)
                    .Where(name => !name.StartsWith("index_", StringComparison.OrdinalIgnoreCase)));

            var levelCount = archetype.TryGetProperty("attrib_max", out var maximum) &&
                             FindObjectField(maximum, "hit_points") is { Kind: DataValueKind.List } hitPoints
                ? hitPoints.Items.Count
                : 0;
            if (levelCount < 50)
            {
                AddCapError(archetype, provider, diagnostics, "MRBCAP004",
                    "The named class profile has no complete combat-level vector for maximum hit points.");
                continue;
            }

            ValidateNamedCapVector(archetype, provider, diagnostics, "attrib_resistance_max", "MRBCAP001",
                requiredChannels, levelCount);
            ValidateNamedCapVector(archetype, provider, diagnostics, "attrib_strength_max", "MRBCAP002",
                requiredChannels, levelCount);
        }
    }

    private static void ValidateNamedCapVector(PackageRecord archetype, ProviderId provider,
        List<BuildDiagnostic> diagnostics, string sourceField, string code,
        IReadOnlySet<string> channels, int levelCount)
    {
        var root = archetype.TryGetProperty(sourceField, out var value) ? value : null;
        var damage = root is null ? null : FindObjectField(root, "damage_type");
        var missing = new List<string>();
        foreach (var channel in channels.OrderBy(name => name, StringComparer.Ordinal))
        {
            var values = damage is null ? null : FindObjectField(damage, channel);
            if (values is not { Kind: DataValueKind.List } || values.Items.Count != levelCount ||
                values.Items.Any(item => item.Kind is not (DataValueKind.Number or DataValueKind.Integer) ||
                    !double.IsFinite(item.Kind == DataValueKind.Integer ? item.IntegerValue : item.NumberValue) ||
                    (item.Kind == DataValueKind.Integer ? item.IntegerValue : item.NumberValue) <= 0))
                missing.Add(channel);
        }

        if (missing.Count > 0)
            AddCapError(archetype, provider, diagnostics, code,
                $"'{sourceField}.damage_type' is missing complete named vectors ({levelCount} combat levels) for: {string.Join(", ", missing)}.");
    }

    private static DataValue? FindObjectField(DataValue value, string name)
    {
        // Omni stores each class attribute block as a one-row array containing
        // named attributes; each leveled attribute then holds its 105 values.
        if (value.Kind == DataValueKind.List && value.Items.Count == 1 &&
            value.Items[0].Kind == DataValueKind.Object)
            value = value.Items[0];
        return value.Kind == DataValueKind.Object
            ? value.Properties.FirstOrDefault(property => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value
            : null;
    }

    private static void AddCapError(PackageRecord archetype, ProviderId provider,
        List<BuildDiagnostic> diagnostics, string code, string message) => diagnostics.Add(new BuildDiagnostic
    {
        Severity = DiagnosticSeverity.Error,
        Code = code,
        Message = $"Playable archetype '{archetype.Key}': {message}",
        Provider = provider,
        RecordKey = archetype.Key,
        SourcePath = archetype.SourcePath,
        PlayableReachable = true
    });

    internal IReadOnlyList<RuleAuditEntry> CreateAuditEntries(
        StagedProviderGraph graph,
        ProviderId provider,
        IReadOnlyList<BuildDiagnostic> diagnostics)
    {
        var entries = new List<RuleAuditEntry>();
        entries.AddRange(CreatePipelineAuditEntries(graph, provider, diagnostics));
        foreach (var fact in PendingFixedPowerSlotFacts)
        {
            var applied = FixedPowerSlotGrants.FirstOrDefault(grant =>
                DataKeyComparer.Instance.Equals(grant.RuleKey, fact.Id));
            var blocked = diagnostics.Any(diagnostic =>
                !diagnostic.Waived && diagnostic.Severity == DiagnosticSeverity.Error &&
                diagnostic.Code.StartsWith("MRBFACT", StringComparison.OrdinalIgnoreCase) &&
                DataKeyComparer.Instance.Equals(diagnostic.RecordKey, fact.TargetPower));
            entries.Add(new RuleAuditEntry
            {
                RuleId = fact.Id,
                Kind = RuleAuditKind.ProviderFact,
                Status = blocked ? RuleAuditStatus.Blocked :
                    applied is { Provenance.TemporaryFallback: false } ? RuleAuditStatus.SupersededByOmni :
                    applied != null ? RuleAuditStatus.Applied : RuleAuditStatus.Unused,
                Provider = provider,
                Scope = provider.ToString().ToLowerInvariant(),
                TargetKey = fact.TargetPower,
                RuleFile = fact.RuleFile,
                SourcePath = fact.Evidence.OmniSourcePath,
                ExpectedSourceHash = fact.Evidence.ExpectedSourceHash,
                Reason = fact.Reason,
                SemanticReference = fact.Evidence.ServerSemanticReference,
                TemporaryFallback = applied?.Provenance.TemporaryFallback ?? true,
                RecordsChanged = applied == null ? [] : [fact.TargetPower]
            });
        }

        foreach (var fact in PendingRuntimeParameterFacts)
        {
            var targetKey = new DataKey(
                "runtime-parameter",
                $"{provider.ToString().ToLowerInvariant()}:{fact.Category.ToString().ToLowerInvariant()}").Value;
            var blocked = diagnostics.Any(diagnostic =>
                !diagnostic.Waived && diagnostic.Severity == DiagnosticSeverity.Error &&
                diagnostic.Code.StartsWith("MRBRUNTIME", StringComparison.OrdinalIgnoreCase) &&
                SameRuleFile(diagnostic.SourcePath, fact.RuleFile) &&
                (diagnostic.SourceField.Equals(fact.Id, StringComparison.OrdinalIgnoreCase) ||
                 diagnostic.Message.Contains($"'{fact.Id}'", StringComparison.OrdinalIgnoreCase)));
            entries.Add(new RuleAuditEntry
            {
                RuleId = fact.Id,
                Kind = RuleAuditKind.ProviderFact,
                Status = blocked ? RuleAuditStatus.Blocked : RuleAuditStatus.Applied,
                Provider = provider,
                Scope = provider.ToString().ToLowerInvariant(),
                TargetKey = targetKey,
                RuleFile = fact.RuleFile,
                SourcePath = fact.Evidence.SourcePath,
                ExpectedSourceHash = fact.Evidence.ExpectedSourceHash,
                Reason = fact.Reason,
                SemanticReference = fact.Evidence.ServerSemanticReference,
                TemporaryFallback = true,
                RecordsChanged = blocked ? [] : [targetKey]
            });
        }

        foreach (var operation in PlannerOverrides)
        {
            var blocked = diagnostics.Any(diagnostic =>
                !diagnostic.Waived && diagnostic.Severity == DiagnosticSeverity.Error &&
                diagnostic.Code.StartsWith("MRBRULE", StringComparison.OrdinalIgnoreCase) &&
                DataKeyComparer.Instance.Equals(diagnostic.RecordKey, operation.Key));
            entries.Add(new RuleAuditEntry
            {
                RuleId = operation.Id,
                Kind = operation.Shared ? RuleAuditKind.SharedPlannerOverride : RuleAuditKind.ProviderPlannerOverride,
                Status = blocked ? RuleAuditStatus.Blocked : RuleAuditStatus.Applied,
                Provider = provider,
                Scope = operation.Shared ? "shared" : provider.ToString().ToLowerInvariant(),
                TargetKey = operation.Key,
                RuleFile = operation.RuleFile,
                ExpectedSourceHash = operation.Shared
                    ? operation.ExpectedSourceHashes.GetValueOrDefault(provider.ToString().ToLowerInvariant(), string.Empty)
                    : operation.ExpectedSourceHash,
                Reason = operation.Reason,
                RecordsChanged = graph.Contains(operation.Key) ? [operation.Key] : []
            });
        }

        foreach (var family in PlannerStateFamilies)
        {
            var familyKey = new DataKey(
                "planner-state-family",
                $"{provider.ToString().ToLowerInvariant()}:{family.Family}").Value;
            var compiled = graph.PlannerState.Families.FirstOrDefault(candidate =>
                DataKeyComparer.Instance.Equals(candidate.FamilyKey, familyKey));
            var controls = compiled == null
                ? []
                : graph.PlannerState.Controls
                    .Where(control => compiled.ControlRuleKeys.Contains(control.RuleKey, DataKeyComparer.Instance))
                    .ToArray();
            var affectedKeys = controls.Select(control => control.PowerKey)
                .Concat(compiled?.RequiredImportedControlPowerKeys ?? [])
                .Distinct(DataKeyComparer.Instance)
                .Order(DataKeyComparer.Instance)
                .ToArray();
            var incomplete = diagnostics.Any(diagnostic =>
                !diagnostic.Waived && diagnostic.Severity == DiagnosticSeverity.Error &&
                diagnostic.Code.StartsWith("MRBSTATE", StringComparison.OrdinalIgnoreCase) &&
                SameRuleFile(diagnostic.SourcePath, family.RuleFile) &&
                (diagnostic.SourceField.Equals(family.Family, StringComparison.OrdinalIgnoreCase) ||
                 diagnostic.Message.Contains($"'{family.Family}'", StringComparison.OrdinalIgnoreCase) ||
                 affectedKeys.Contains(diagnostic.RecordKey, DataKeyComparer.Instance)));
            entries.Add(new RuleAuditEntry
            {
                RuleId = $"planner-state-family:{provider.ToString().ToLowerInvariant()}:{family.Family}",
                Kind = RuleAuditKind.PlannerStateFamily,
                Status = compiled == null
                    ? incomplete ? RuleAuditStatus.Blocked : RuleAuditStatus.Unused
                    : incomplete ? RuleAuditStatus.Incomplete : RuleAuditStatus.Applied,
                Provider = provider,
                Scope = provider.ToString().ToLowerInvariant(),
                TargetKey = familyKey,
                RuleFile = family.RuleFile,
                SourcePath = family.EvidenceReference,
                Reason = family.Reason,
                SemanticReference = family.EvidenceReference,
                RecordsChanged = affectedKeys
            });
        }

        foreach (var projection in StaticProjectionOverrides)
        {
            var resolutionKey = StaticProjectionResolutionKey(provider, projection);
            var compiled = graph.PlannerState.Families
                .SelectMany(family => family.Resolutions)
                .FirstOrDefault(resolution => DataKeyComparer.Instance.Equals(resolution.ResolutionKey, resolutionKey));
            var blocked = diagnostics.Any(diagnostic =>
                !diagnostic.Waived && diagnostic.Severity == DiagnosticSeverity.Error &&
                diagnostic.Code.StartsWith("MRBSTATE2", StringComparison.OrdinalIgnoreCase) &&
                (diagnostic.SourceField.Equals(projection.Id, StringComparison.OrdinalIgnoreCase) ||
                 DataKeyComparer.Instance.Equals(diagnostic.RecordKey, resolutionKey)));
            entries.Add(new RuleAuditEntry
            {
                RuleId = projection.Id,
                Kind = RuleAuditKind.StaticProjectionRule,
                Status = blocked ? RuleAuditStatus.Blocked :
                    compiled == null ? RuleAuditStatus.Unused : RuleAuditStatus.Applied,
                Provider = provider,
                Scope = provider.ToString().ToLowerInvariant(),
                TargetKey = resolutionKey,
                RuleFile = projection.RuleFile,
                SourcePath = projection.EvidenceReference,
                Reason = projection.Reason,
                SemanticReference = projection.EvidenceReference,
                RecordsChanged = compiled == null
                    ? []
                    : compiled.RequiredControlRuleKeys
                        .Concat(compiled.RequiredArchetypeKeys)
                        .Concat(compiled.RequiredPowersetKeys)
                        .Concat(compiled.PayloadPowerKeys)
                        .Concat(compiled.ResolverPowerKeys)
                        .Distinct(DataKeyComparer.Instance)
                        .Order(DataKeyComparer.Instance)
                        .ToArray()
            });
        }

        foreach (var waiver in Waivers)
        {
            var matched = diagnostics.Where(diagnostic =>
                diagnostic.Waived &&
                StringComparer.OrdinalIgnoreCase.Equals(diagnostic.Code, waiver.Code) &&
                DataKeyComparer.Instance.Equals(diagnostic.RecordKey, waiver.RecordKey)).ToArray();
            entries.Add(new RuleAuditEntry
            {
                RuleId = $"waiver:{provider.ToString().ToLowerInvariant()}:{waiver.Code}:{waiver.RecordKey}",
                Kind = RuleAuditKind.DiagnosticWaiver,
                Status = matched.Length > 0 ? RuleAuditStatus.Applied : RuleAuditStatus.Unused,
                Provider = provider,
                Scope = provider.ToString().ToLowerInvariant(),
                TargetKey = waiver.RecordKey,
                RuleFile = waiver.RuleFile,
                SourcePath = waiver.SourcePath,
                ExpectedSourceHash = waiver.ExpectedSourceHash,
                Reason = waiver.Reason,
                RecordsChanged = matched.Select(diagnostic => diagnostic.RecordKey).Distinct(DataKeyComparer.Instance).ToArray()
            });
        }

        var legacyEvidenceStale = diagnostics.Any(diagnostic =>
            diagnostic.Code.Equals("MRBLEGACY005", StringComparison.OrdinalIgnoreCase) &&
            SameRuleFile(diagnostic.SourcePath, LegacyCompatibility.RuleFile));
        foreach (var alias in LegacyCompatibility.PowersetAliases)
        {
            var sourcePrefix = alias.SourcePowerset.TrimEnd('.') + ".";
            var matched = graph.LegacyCompatibility.Where(entry =>
                    entry.ResolutionMethod == LegacyResolutionMethod.ReviewedProviderAlias &&
                    entry.OriginalTarget.StartsWith(sourcePrefix, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var incomplete = legacyEvidenceStale || matched.Any(entry => entry.Status == LegacyResolutionStatus.Unresolved);
            entries.Add(new RuleAuditEntry
            {
                RuleId = $"legacy-powerset-alias:{provider.ToString().ToLowerInvariant()}:{alias.SourcePowerset}",
                Kind = RuleAuditKind.LegacyPowersetAlias,
                Status = incomplete ? RuleAuditStatus.Incomplete :
                    matched.Length > 0 ? RuleAuditStatus.Applied : RuleAuditStatus.Unused,
                Provider = provider,
                Scope = provider.ToString().ToLowerInvariant(),
                TargetKey = alias.TargetPowerset,
                RuleFile = LegacyCompatibility.RuleFile,
                SourcePath = matched.Select(entry => entry.Provenance.SourcePath).FirstOrDefault(path => !string.IsNullOrWhiteSpace(path)) ?? string.Empty,
                ExpectedSourceHash = LegacyCompatibility.ExpectedSnapshotHash,
                Reason = alias.Reason,
                SemanticReference = alias.SourcePowerset,
                RecordsChanged = ResolvedLegacyTargets(matched)
            });
        }

        foreach (var mapping in LegacyCompatibility.Mappings)
        {
            var matched = graph.LegacyCompatibility.Where(entry =>
                    entry.ResolutionMethod == LegacyResolutionMethod.ReviewedOverride &&
                    entry.Kind.ToString().Equals(mapping.Kind, StringComparison.OrdinalIgnoreCase) &&
                    entry.StaticIndex == mapping.StaticIndex &&
                    entry.LegacyName.Equals(mapping.LegacyName, StringComparison.OrdinalIgnoreCase) &&
                    entry.LegacyFullName.Equals(mapping.LegacyFullName, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var incomplete = legacyEvidenceStale || matched.Any(entry => entry.Status == LegacyResolutionStatus.Unresolved);
            var identity = mapping.StaticIndex?.ToString() ?? mapping.LegacyFullName;
            entries.Add(new RuleAuditEntry
            {
                RuleId = $"legacy-mapping:{provider.ToString().ToLowerInvariant()}:{mapping.Kind.ToLowerInvariant()}:{identity}",
                Kind = RuleAuditKind.LegacyMappingOverride,
                Status = incomplete ? RuleAuditStatus.Incomplete :
                    matched.Length > 0 ? RuleAuditStatus.Applied : RuleAuditStatus.Unused,
                Provider = provider,
                Scope = provider.ToString().ToLowerInvariant(),
                TargetKey = mapping.IntentionallyUnmapped ? "intentionally-unmapped" : mapping.TargetKey,
                RuleFile = LegacyCompatibility.RuleFile,
                SourcePath = matched.Select(entry => entry.Provenance.SourcePath).FirstOrDefault(path => !string.IsNullOrWhiteSpace(path)) ?? string.Empty,
                ExpectedSourceHash = LegacyCompatibility.ExpectedSnapshotHash,
                Reason = mapping.Reason,
                SemanticReference = mapping.LegacyFullName,
                RecordsChanged = ResolvedLegacyTargets(matched)
            });
        }

        foreach (var translation in LegacyCompatibility.BuildTranslations)
        {
            var matched = graph.LegacyCompatibility.Where(entry =>
                    entry.ResolutionMethod == LegacyResolutionMethod.ProviderBuildTranslation &&
                    entry.Provenance.SemanticReference.Equals(translation.Id, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var scopedMatched = graph.ScopedBuildTranslations.Any(rule =>
                rule.RuleId.Equals(translation.Id, StringComparison.OrdinalIgnoreCase));
            var blocked = diagnostics.Any(diagnostic =>
                !diagnostic.Waived && diagnostic.Severity == DiagnosticSeverity.Error &&
                diagnostic.Code.StartsWith("MRBTRANSLATION", StringComparison.OrdinalIgnoreCase) &&
                SameRuleFile(diagnostic.SourcePath, LegacyCompatibility.RuleFile) &&
                (diagnostic.SourceField.Equals(translation.Id, StringComparison.OrdinalIgnoreCase) ||
                 diagnostic.Message.Contains($"'{translation.Id}'", StringComparison.OrdinalIgnoreCase)));
            entries.Add(new RuleAuditEntry
            {
                RuleId = translation.Id,
                Kind = RuleAuditKind.LegacyBuildTranslation,
                Status = blocked ? RuleAuditStatus.Blocked :
                    matched.Length > 0 || scopedMatched ? RuleAuditStatus.Applied : RuleAuditStatus.Unused,
                Provider = provider,
                Scope = provider.ToString().ToLowerInvariant(),
                TargetKey = translation.TargetKey,
                RuleFile = LegacyCompatibility.RuleFile,
                SourcePath = LegacyCompatibility.PackageRulePath,
                Reason = translation.Reason,
                SemanticReference = translation.LegacyUid,
                RecordsChanged = ResolvedLegacyTargets(matched)
            });
        }

        return entries;
    }

    private static IReadOnlyList<RuleAuditEntry> CreatePipelineAuditEntries(
        StagedProviderGraph graph,
        ProviderId provider,
        IReadOnlyList<BuildDiagnostic> diagnostics)
    {
        var imported = graph.Records
            .Where(record => !record.PlannerOnly)
            .OrderBy(record => record.Key, DataKeyComparer.Instance)
            .Select(record => record.Key)
            .ToArray();
        var transformed = graph.Records
            .Where(record => record.Properties.Any(property =>
                property.Name.Equals("relational_power_order", StringComparison.OrdinalIgnoreCase) ||
                property.Name.Equals("power_choice_group", StringComparison.OrdinalIgnoreCase)))
            .OrderBy(record => record.Key, DataKeyComparer.Instance)
            .Select(record => record.Key)
            .ToArray();
        var compatibility = graph.Aliases.Select(alias => alias.SourceKey)
            .Concat(graph.LegacyCompatibility.Select(entry => entry.TargetDataKey))
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(DataKeyComparer.Instance)
            .Order(DataKeyComparer.Instance)
            .ToArray();
        var hidden = graph.Records
            .Where(record => record.Visibility is RecordVisibility.HiddenDependency or RecordVisibility.Excluded)
            .OrderBy(record => record.Key, DataKeyComparer.Instance)
            .Select(record => record.Key)
            .ToArray();
        var projected = graph.PlannerState.Families
            .SelectMany(family => family.Resolutions)
            .SelectMany(resolution => resolution.PayloadPowerKeys
                .Concat(resolution.ResolverPowerKeys)
                .Concat(resolution.RequiredControlRuleKeys))
            .Distinct(DataKeyComparer.Instance)
            .Order(DataKeyComparer.Instance)
            .ToArray();

        return
        [
            PipelineEntry(
                "pipeline:omni-import",
                RuleAuditKind.ImportRule,
                "package-section:records",
                "MidsReborn.DatabaseBuilder/Core/DomainCompilation/ProviderDomainCompiler.cs",
                imported,
                diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                    (diagnostic.Code.StartsWith("MRBJSON", StringComparison.OrdinalIgnoreCase) ||
                     diagnostic.Code.StartsWith("MRBREF", StringComparison.OrdinalIgnoreCase) ||
                     diagnostic.Code.StartsWith("MRBUPSERT", StringComparison.OrdinalIgnoreCase))),
                "Imports provider records and preserves mechanically required references, including Redirects dependencies."),
            PipelineEntry(
                "pipeline:relational-transforms",
                RuleAuditKind.TransformRule,
                "package-section:record-relations",
                "MidsReborn.DatabaseBuilder/Core/RelationalPowerPlacementCompiler.cs",
                transformed,
                diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                    diagnostic.Code is "MRBDB161" or "MRBDB162"),
                "Applies authoritative obtainable-level placement and imported mutually-exclusive choice annotations."),
            PipelineEntry(
                "pipeline:compatibility",
                RuleAuditKind.CompatibilityRule,
                "package-section:legacy-compatibility",
                "MidsReborn.DatabaseBuilder/Core/LegacyMapImporter.cs",
                compatibility,
                diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                    (diagnostic.Code.StartsWith("MRBLEGACY", StringComparison.OrdinalIgnoreCase) ||
                     diagnostic.Code.StartsWith("MRBTRANSLATION", StringComparison.OrdinalIgnoreCase))),
                "Compiles reviewed aliases and historical build-reference compatibility."),
            PipelineEntry(
                "pipeline:hidden-dependencies",
                RuleAuditKind.ExclusionRule,
                "package-section:hidden-dependencies",
                "MidsReborn.DatabaseBuilder/Core/DatabaseBuildEngine.cs",
                hidden,
                diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                    diagnostic.Code.StartsWith("MRBSELECT", StringComparison.OrdinalIgnoreCase)),
                "Keeps non-selectable mechanical dependencies in the package while excluding them from normal planner selection."),
            PipelineEntry(
                "pipeline:static-projections",
                RuleAuditKind.StaticProjectionRule,
                "package-section:planner-state-resolutions",
                "MidsReborn.DatabaseBuilder/Core/PlannerStateCompiler.cs",
                projected,
                diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error &&
                    diagnostic.Code.StartsWith("MRBSTATE", StringComparison.OrdinalIgnoreCase)),
                "Compiles deterministic static planner-state cases from imported mechanics without copying payload effects.")
        ];

        RuleAuditEntry PipelineEntry(
            string id,
            RuleAuditKind kind,
            string target,
            string sourceFile,
            IReadOnlyList<string> affected,
            IEnumerable<BuildDiagnostic> blockingDiagnostics,
            string reason)
        {
            var blocking = blockingDiagnostics.Where(diagnostic => !diagnostic.Waived).ToArray();
            var message = blocking.Length == 0
                ? $"Applied to {affected.Count:N0} retained record(s) or package section entries."
                : string.Join(" ", blocking.Take(3).Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"));
            return new RuleAuditEntry
            {
                RuleId = id,
                Kind = kind,
                Status = blocking.Length == 0 ? RuleAuditStatus.Applied : RuleAuditStatus.Blocked,
                Provider = provider,
                Scope = provider.ToString().ToLowerInvariant(),
                TargetKey = target,
                RuleFile = sourceFile,
                SourcePath = sourceFile,
                Reason = reason,
                DiagnosticMessage = message,
                RecordsChanged = affected.Take(200).ToArray(),
                AffectedRecordCount = affected.Count
            };
        }
    }

    private static bool SameRuleFile(string left, string right) =>
        !string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right) &&
        Path.GetFullPath(left).Equals(Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    private static string StaticProjectionResolutionKey(ProviderId provider, StaticProjectionOverride projection) =>
        new DataKey(
            "planner-state-resolution",
            $"{provider.ToString().ToLowerInvariant()}:{projection.Family}:override:{DataKey.Parse(projection.Id).Identity}").Value;

    private static IReadOnlyList<string> ResolvedLegacyTargets(IEnumerable<LegacyCompatibilityEntry> entries) =>
        entries.Where(entry => !string.IsNullOrWhiteSpace(entry.TargetDataKey))
            .Select(entry => entry.TargetDataKey)
            .Distinct(DataKeyComparer.Instance)
            .Order(DataKeyComparer.Instance)
            .ToArray();

    internal void ApplyWaivers(List<BuildDiagnostic> diagnostics, BuildCounters counters, StagedProviderGraph graph, string sourceDirectory)
    {
        foreach (var waiver in Waivers)
        {
            var diagnostic = diagnostics.FirstOrDefault(candidate =>
                !candidate.Waived &&
                StringComparer.OrdinalIgnoreCase.Equals(waiver.Code, candidate.Code) &&
                StringComparer.OrdinalIgnoreCase.Equals(waiver.RecordKey, candidate.RecordKey) &&
                (string.IsNullOrWhiteSpace(waiver.SourcePath) || StringComparer.OrdinalIgnoreCase.Equals(waiver.SourcePath, candidate.SourcePath)));
            if (diagnostic == null)
            {
                continue;
            }

            if (IsNonWaivable(diagnostic.Code))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(waiver.RecordKey) &&
                (!graph.TryGet(waiver.RecordKey, out var record) ||
                 !StringComparer.OrdinalIgnoreCase.Equals(record.SourceHash, waiver.ExpectedSourceHash)))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(waiver.RecordKey) &&
                !StringComparer.OrdinalIgnoreCase.Equals(
                    OmniSourceGuard.ComputeHash(sourceDirectory, waiver.SourcePath),
                    waiver.ExpectedSourceHash))
            {
                continue;
            }

            diagnostic.Waived = true;
            diagnostic.WaiverReason = $"{waiver.Reason} Approved by {waiver.ApprovedBy} at {waiver.ApprovedAtUtc}.";
            counters.Waivers++;
        }
    }

    private static PlannerRuleFile LoadFile(
        string path,
        IDeserializer deserializer,
        string expectedScope,
        bool isShared,
        ProviderId provider)
    {
        if (!File.Exists(path))
        {
            return new PlannerRuleFile { Scope = expectedScope.ToLowerInvariant() };
        }

        try
        {
            using var reader = File.OpenText(path);
            var file = deserializer.Deserialize<PlannerRuleFile>(reader) ?? new PlannerRuleFile();
            if (file.SchemaVersion != CurrentSchemaVersion)
            {
                throw new InvalidDataException($"Rule file '{path}' uses schema {file.SchemaVersion}; expected {CurrentSchemaVersion}.");
            }

            if (!file.Scope.Equals(expectedScope, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Rule file '{path}' has scope '{file.Scope}', expected '{expectedScope.ToLowerInvariant()}'.");
            }

            if (isShared && (file.ProviderFacts.FixedPowerSlotGrants.Count > 0 || file.ProviderFacts.RuntimeParameters.Count > 0))
            {
                throw new InvalidDataException("Shared rules cannot declare provider facts.");
            }

            if (isShared && file.Waivers.Count > 0)
            {
                throw new InvalidDataException("Shared rules cannot contain diagnostic waivers.");
            }

            if (isShared && file.PlannerStateFamilies.Count > 0)
            {
                throw new InvalidDataException("Planner-state family enablement must be provider-specific.");
            }

            if (isShared && file.StaticProjectionOverrides.Count > 0)
            {
                throw new InvalidDataException("Static-projection overrides must be provider-specific.");
            }

            if (isShared && (file.LegacyCompatibility.PowersetAliases.Count > 0 ||
                             file.LegacyCompatibility.Mappings.Count > 0 ||
                             file.LegacyCompatibility.BuildTranslations.Count > 0))
            {
                throw new InvalidDataException("Legacy compatibility corrections must be provider-specific.");
            }


            if (!isShared && provider != ProviderId.Homecoming &&
                (file.LegacyCompatibility.PowersetAliases.Count > 0 || file.LegacyCompatibility.Mappings.Count > 0))
            {
                throw new InvalidDataException("Only Homecoming can override the embedded LegacyLoadMap snapshot; use build_translations for provider-specific index or UID translations.");
            }

            return file;
        }
        catch (Exception ex) when (ex is not InvalidDataException)
        {
            throw new InvalidDataException($"Rule file '{path}' is invalid for {provider}: {ex.Message}", ex);
        }
    }

    private static void AddFile(PlannerRuleSet combined, PlannerRuleFile file, string path, bool isShared, ProviderId provider)
    {
        var ruleFileHash = File.Exists(path)
            ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant()
            : Convert.ToHexString(SHA256.HashData([])).ToLowerInvariant();
        foreach (var operation in file.PlannerOverrides)
        {
            if (operation.Providers.Count > 0)
            {
                if (!isShared || operation.Providers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != operation.Providers.Count ||
                    operation.Providers.Any(name => name is not ("homecoming" or "rebirth" or "thunderspy")) ||
                    operation.ExpectedSourceHashes.Count != operation.Providers.Count ||
                    operation.Providers.Any(name => !operation.ExpectedSourceHashes.TryGetValue(name, out var hash) || !IsSha256(hash)))
                    throw new InvalidDataException($"Shared override '{operation.Id}' has invalid providers or source hashes.");
                if (!operation.Providers.Contains(provider.ToString(), StringComparer.OrdinalIgnoreCase))
                    continue;
            }
            operation.RuleFile = path;
            operation.PackageRulePath = $"rules/{Path.GetFileName(path)}";
            operation.RuleFileHash = ruleFileHash;
            operation.Shared = isShared;
            combined.PlannerOverrides.Add(operation);
        }

        foreach (var waiver in file.Waivers)
        {
            waiver.RuleFile = path;
            combined.Waivers.Add(waiver);
        }

        foreach (var fact in file.ProviderFacts.FixedPowerSlotGrants)
        {
            fact.RuleFile = path;
            combined.PendingFixedPowerSlotFacts.Add(fact);
        }

        foreach (var fact in file.ProviderFacts.RuntimeParameters)
        {
            fact.RuleFile = path;
            combined.PendingRuntimeParameterFacts.Add(fact);
        }

        foreach (var family in file.PlannerStateFamilies)
        {
            family.RuleFile = path;
            family.PackageRulePath = $"rules/{Path.GetFileName(path)}";
            family.RuleFileHash = ruleFileHash;
            combined.PlannerStateFamilies.Add(family);
        }

        foreach (var projection in file.StaticProjectionOverrides)
        {
            projection.RuleFile = path;
            projection.PackageRulePath = $"rules/{Path.GetFileName(path)}";
            projection.RuleFileHash = ruleFileHash;
            combined.StaticProjectionOverrides.Add(projection);
        }

        if (!isShared)
        {
            file.LegacyCompatibility.RuleFile = path;
            file.LegacyCompatibility.PackageRulePath = $"rules/{Path.GetFileName(path)}";
            combined.LegacyCompatibility = file.LegacyCompatibility;
        }
    }

    internal List<FixedPowerSlotGrantFact> PendingFixedPowerSlotFacts { get; } = [];

    internal List<RuntimeParameterFact> PendingRuntimeParameterFacts { get; } = [];

    private static void ValidateCombined(PlannerRuleSet rules)
    {
        var factIds = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var fact in rules.PendingFixedPowerSlotFacts)
        {
            if (!DataKey.TryParse(fact.Id, out var factKey) || !factKey.Kind.Equals("slotgrant", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Fixed-slot fact ID '{fact.Id}' must be a slotgrant stable key.");
            if (!factIds.Add(factKey.Value)) throw new InvalidDataException($"Duplicate provider fact '{fact.Id}'.");
            if (!DataKey.TryParse(fact.TargetPower, out var target) || !target.Kind.Equals("power", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Fixed-slot target '{fact.TargetPower}' must be a power stable key.");
            if (fact.GrantLevels.Count == 0 || fact.GrantLevels.Any(level => level <= 0) || fact.GrantLevels.Distinct().Count() != fact.GrantLevels.Count)
                throw new InvalidDataException($"Fixed-slot fact '{fact.Id}' must contain unique positive grant levels.");
            _ = ParseLevelBasis(fact.LevelBasis);
            if (string.IsNullOrWhiteSpace(fact.Reason) || string.IsNullOrWhiteSpace(fact.Evidence.OmniSourcePath) ||
                !IsSha256(fact.Evidence.ExpectedSourceHash) || string.IsNullOrWhiteSpace(fact.Evidence.ServerSemanticReference) ||
                string.IsNullOrWhiteSpace(fact.TemporaryUntilOmniField))
                throw new InvalidDataException($"Fixed-slot fact '{fact.Id}' is missing required provenance.");
        }

        foreach (var fact in rules.PendingRuntimeParameterFacts)
        {
            if (!DataKey.TryParse(fact.Id, out var key) || !key.Kind.Equals("runtime-fact", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Runtime parameter fact ID '{fact.Id}' must be a runtime-fact stable key.");
            if (!factIds.Add(key.Value)) throw new InvalidDataException($"Duplicate provider fact '{fact.Id}'.");
            if (fact.Category == RuntimeParameterCategory.Unknown || !Enum.IsDefined(fact.Category))
                throw new InvalidDataException($"Runtime parameter fact '{fact.Id}' has an invalid category.");
            if ((int)fact.Category is 3 or 4)
                throw new InvalidDataException(
                    $"Runtime parameter fact '{fact.Id}' is invalid: Server combat-modifier tables are outside the static planner database contract.");
            if (string.IsNullOrWhiteSpace(fact.Reason) || string.IsNullOrWhiteSpace(fact.Evidence.SourcePath) ||
                !IsSha256(fact.Evidence.ExpectedSourceHash) || string.IsNullOrWhiteSpace(fact.Evidence.ServerSemanticReference))
                throw new InvalidDataException($"Runtime parameter fact '{fact.Id}' is missing provider-source provenance.");
            if (fact.Numbers.Count + fact.Integers.Count + fact.Booleans.Count + fact.Text.Count + fact.Tables.Count == 0)
                throw new InvalidDataException($"Runtime parameter fact '{fact.Id}' has no typed values.");
            foreach (var table in fact.Tables)
                if (table.Rows <= 0 || table.Columns <= 0 || (long)table.Rows * table.Columns != table.Values.Count || table.Values.Any(value => !double.IsFinite(value)))
                    throw new InvalidDataException($"Runtime parameter fact '{fact.Id}' contains an invalid table '{table.Name}'.");
        }

        var plannerFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in rules.PlannerStateFamilies)
        {
            if (string.IsNullOrWhiteSpace(family.Family) || !plannerFamilies.Add(family.Family) ||
                string.IsNullOrWhiteSpace(family.Reason) || string.IsNullOrWhiteSpace(family.EvidenceReference))
                throw new InvalidDataException($"Planner-state family '{family.Family}' must be unique and include a reason and evidence reference.");
            var archetypeKeys = new HashSet<string>(DataKeyComparer.Instance);
            foreach (var key in family.RequiredArchetypes)
            {
                if (!DataKey.TryParse(key, out var parsed) ||
                    !parsed.Kind.Equals("archetype", StringComparison.OrdinalIgnoreCase) ||
                    !archetypeKeys.Add(parsed.Value))
                    throw new InvalidDataException(
                        $"Planner-state family '{family.Family}' has an invalid or duplicate required archetype key '{key}'.");
            }
        }


        var projectionIds = new HashSet<string>(DataKeyComparer.Instance);
        foreach (var projection in rules.StaticProjectionOverrides)
        {
            if (!DataKey.TryParse(projection.Id, out var id) ||
                !id.Kind.Equals("static-projection", StringComparison.OrdinalIgnoreCase) ||
                !projectionIds.Add(id.Value))
                throw new InvalidDataException($"Static-projection override ID '{projection.Id}' must be a unique static-projection stable key.");
            if (string.IsNullOrWhiteSpace(projection.Family) ||
                !plannerFamilies.Contains(projection.Family))
                throw new InvalidDataException($"Static-projection override '{projection.Id}' must target an enabled planner-state family.");
            if (projection.RequiredControlPowers.Count == 0 || projection.PayloadPowers.Count != 1)
                throw new InvalidDataException($"Static-projection override '{projection.Id}' requires at least one control and exactly one imported payload power.");
            if (string.IsNullOrWhiteSpace(projection.Reason) || string.IsNullOrWhiteSpace(projection.EvidenceReference))
                throw new InvalidDataException($"Static-projection override '{projection.Id}' requires a reason and evidence reference.");
            ValidateStableKeys(projection.RequiredControlPowers, "power", projection.Id, "required control");
            ValidateStableKeys(projection.RequiredArchetypes, "archetype", projection.Id, "required archetype");
            ValidateStableKeys(projection.RequiredPowersets, "powerset", projection.Id, "required powerset");
            ValidateStableKeys(projection.PayloadPowers, "power", projection.Id, "payload");
            ValidateStableKeys(projection.ResolverPowers, "power", projection.Id, "resolver");
        }

        var operationIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var writes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var operation in rules.PlannerOverrides)
        {
            if (string.IsNullOrWhiteSpace(operation.Id) || !operationIds.Add(operation.Id))
                throw new InvalidDataException($"Planner override IDs must be non-empty and unique ('{operation.Id}').");
            if (string.IsNullOrWhiteSpace(operation.Reason))
                throw new InvalidDataException($"Planner override '{operation.Id}' requires a reason.");
            var action = operation.Operation.Trim().ToLowerInvariant();
            var sourceTargeting = action is "patch" or "hide" or "expose" or "project" or "effect-applicability" or "click-buff" or "planner-input";
            if (sourceTargeting && operation.Shared)
            {
                IReadOnlyList<string> providers = operation.Providers.Count == 0
                    ? ["homecoming", "rebirth", "thunderspy"]
                    : operation.Providers;
                if (!string.IsNullOrWhiteSpace(operation.ExpectedSourceHash) ||
                    operation.ExpectedSourceHashes.Count != providers.Count ||
                    providers.Any(provider => !operation.ExpectedSourceHashes.TryGetValue(provider, out var hash) || !IsSha256(hash)))
                    throw new InvalidDataException(
                        $"Shared source-targeting override '{operation.Id}' requires an expected_source_hash for each selected provider.");
            }
            else if (sourceTargeting && !operation.Shared && !IsSha256(operation.ExpectedSourceHash))
            {
                throw new InvalidDataException($"Provider override '{operation.Id}' requires a 64-character expected_source_hash.");
            }
            if (action == "effect-applicability" &&
                (!TryParseEffectGroupSelector(operation.SourceSelector, out _) ||
                 !IsPvMode(operation.ExpectedIsPvp) || !IsPvMode(operation.IsPvp) ||
                 string.Equals(operation.ExpectedIsPvp, operation.IsPvp, StringComparison.OrdinalIgnoreCase) ||
                 operation.Properties.Count != 0))
                throw new InvalidDataException($"Effect applicability override '{operation.Id}' requires an effects[N] selector, distinct expected_is_pvp/is_pvp values, and no whole-record properties.");
            if (action == "click-buff" &&
                (operation.SourceSelector != "planner_click_buff" ||
                 operation.ExpectedClickBuff is null || operation.ClickBuff is null ||
                 operation.ExpectedClickBuff == operation.ClickBuff || operation.Properties.Count != 0))
                throw new InvalidDataException($"Click-buff correction '{operation.Id}' requires the planner_click_buff selector, distinct expected/current Boolean values, and no whole-record properties.");
            if (action == "planner-input")
            {
                var correction = operation.PlannerInput;
                if (correction == null || string.IsNullOrWhiteSpace(correction.InputKey) ||
                    operation.SourceSelector != $"planner_inputs[{correction.InputKey}]" ||
                    operation.Properties.Count != 0 || correction.Expected == null || correction.Corrected == null ||
                    correction.Expected.Bindings.Count == 0 ||
                    correction.Expected.Bindings.Count != correction.Corrected.Bindings.Count ||
                    string.IsNullOrWhiteSpace(correction.Corrected.Label) ||
                    correction.Corrected.Minimum < 0 || correction.Corrected.Maximum < correction.Corrected.Minimum ||
                    correction.Corrected.DefaultValue < correction.Corrected.Minimum ||
                    correction.Corrected.DefaultValue > correction.Corrected.Maximum ||
                    SnapshotsEqual(correction.Expected, correction.Corrected) ||
                    correction.Expected.Bindings.Zip(correction.Corrected.Bindings).Any(pair =>
                        pair.First.Kind != pair.Second.Kind ||
                        !DataKeyComparer.Instance.Equals(pair.First.PowerKey, pair.Second.PowerKey) ||
                        string.IsNullOrWhiteSpace(pair.Second.SourceSelector)))
                    throw new InvalidDataException($"Planner-input correction '{operation.Id}' must change an existing input's label, bounds, default, or exact binding selectors; it cannot add an input or change binding kinds or owners.");
            }
            IEnumerable<string> writeSelectors = action switch
            {
                "effect-applicability" => [operation.SourceSelector + ".is_pvp"],
                "click-buff" => ["planner_click_buff"],
                "planner-input" => [operation.SourceSelector],
                _ => operation.Properties.Keys.DefaultIfEmpty("$record")
            };
            foreach (var property in writeSelectors)
                if (!writes.Add($"{operation.Key}|{property}"))
                    throw new InvalidDataException($"Multiple planner overrides write '{operation.Key}' property '{property}'.");
        }

        foreach (var operation in rules.PlannerOverrides.Where(operation =>
                     operation.Operation.Equals("planner-input", StringComparison.OrdinalIgnoreCase)))
            if (rules.PlannerOverrides.Any(other =>
                    !ReferenceEquals(other, operation) &&
                    DataKeyComparer.Instance.Equals(other.Key, operation.Key) &&
                    other.Operation.Equals("patch", StringComparison.OrdinalIgnoreCase) &&
                    other.Properties.Keys.Any(name => name is "planner_inputs" or "planner_input_bindings")))
                throw new InvalidDataException($"Planner-input correction '{operation.Id}' conflicts with a whole-list metadata patch on '{operation.Key}'.");

        foreach (var waiver in rules.Waivers)
        {
            if (string.IsNullOrWhiteSpace(waiver.Code) || string.IsNullOrWhiteSpace(waiver.RecordKey) ||
                string.IsNullOrWhiteSpace(waiver.ExpectedSourceHash) || string.IsNullOrWhiteSpace(waiver.Reason) ||
                string.IsNullOrWhiteSpace(waiver.Impact) || string.IsNullOrWhiteSpace(waiver.ApprovedBy) ||
                !DateTimeOffset.TryParse(waiver.ApprovedAtUtc, out _))
                throw new InvalidDataException($"Waiver '{waiver.Code}' is missing its exact fingerprint, impact, or approval metadata.");
        }

        static void ValidateStableKeys(IEnumerable<string> keys, string expectedKind, string id, string field)
        {
            var unique = new HashSet<string>(DataKeyComparer.Instance);
            foreach (var key in keys)
            {
                if (!DataKey.TryParse(key, out var parsed) ||
                    !parsed.Kind.Equals(expectedKind, StringComparison.OrdinalIgnoreCase) ||
                    !unique.Add(parsed.Value))
                    throw new InvalidDataException($"Static-projection override '{id}' has an invalid or duplicate {field} key '{key}'.");
            }
        }

        if (rules.LegacyCompatibility.PowersetAliases.Count > 0 || rules.LegacyCompatibility.Mappings.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(rules.LegacyCompatibility.ExpectedSnapshotHash))
                throw new InvalidDataException("Legacy compatibility overrides require expected_snapshot_hash.");

            var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var mapping in rules.LegacyCompatibility.Mappings)
            {
                if (!Enum.TryParse<LegacyRecordKind>(mapping.Kind, true, out var kind) || kind == LegacyRecordKind.Unknown)
                    throw new InvalidDataException($"Legacy mapping override kind '{mapping.Kind}' is invalid.");
                if (kind == LegacyRecordKind.EnhancementSet && mapping.StaticIndex.HasValue)
                    throw new InvalidDataException("Legacy enhancement-set mapping overrides must not specify static_index.");
                if (kind != LegacyRecordKind.EnhancementSet && !mapping.StaticIndex.HasValue)
                    throw new InvalidDataException($"Legacy {kind} mapping overrides require static_index.");
                var identity = $"{kind}|{mapping.StaticIndex?.ToString() ?? string.Empty}|{mapping.LegacyName}|{mapping.LegacyFullName}";
                if (!identities.Add(identity)) throw new InvalidDataException($"Duplicate legacy mapping override '{identity}'.");
                if (mapping.IntentionallyUnmapped != string.IsNullOrWhiteSpace(mapping.TargetKey))
                    throw new InvalidDataException($"Legacy mapping override '{identity}' must specify exactly one of target_key or intentionally_unmapped.");
                if (!string.IsNullOrWhiteSpace(mapping.TargetKey) && !DataKey.TryParse(mapping.TargetKey, out _))
                    throw new InvalidDataException($"Legacy mapping override target '{mapping.TargetKey}' is not a stable key.");
                if (string.IsNullOrWhiteSpace(mapping.Reason))
                    throw new InvalidDataException($"Legacy mapping override '{identity}' requires a reason.");
            }

            foreach (var alias in rules.LegacyCompatibility.PowersetAliases)
            {
                if (string.IsNullOrWhiteSpace(alias.SourcePowerset) || string.IsNullOrWhiteSpace(alias.TargetPowerset) || string.IsNullOrWhiteSpace(alias.Reason))
                    throw new InvalidDataException("Legacy powerset aliases require source_powerset, target_powerset, and reason.");
            }
        }

        var translationIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var translationIdentities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var translation in rules.LegacyCompatibility.BuildTranslations)
        {
            if (string.IsNullOrWhiteSpace(translation.Id) || !translationIds.Add(translation.Id))
                throw new InvalidDataException($"Build translation IDs must be non-empty and unique ('{translation.Id}').");
            if (!Enum.TryParse<LegacyRecordKind>(translation.Kind, true, out var kind) || kind == LegacyRecordKind.Unknown)
                throw new InvalidDataException($"Build translation '{translation.Id}' has invalid record kind '{translation.Kind}'.");
            if (!Enum.TryParse<LegacyBuildReferenceType>(translation.ReferenceType, true, out var referenceType) || referenceType == LegacyBuildReferenceType.Unknown)
                throw new InvalidDataException($"Build translation '{translation.Id}' has an invalid reference_type.");
            if (referenceType == LegacyBuildReferenceType.Index && (!translation.StaticIndex.HasValue || translation.StaticIndex.Value < 0))
                throw new InvalidDataException($"Indexed build translation '{translation.Id}' requires a non-negative static_index.");
            if (referenceType != LegacyBuildReferenceType.Index && translation.StaticIndex.HasValue)
                throw new InvalidDataException($"Non-index build translation '{translation.Id}' must not specify static_index.");
            if (referenceType == LegacyBuildReferenceType.Display)
            {
                if (kind != LegacyRecordKind.Enhancement || string.IsNullOrWhiteSpace(translation.LegacyDisplayName) ||
                    string.IsNullOrWhiteSpace(translation.SavedReference))
                    throw new InvalidDataException($"Display-only translation '{translation.Id}' requires the historical enhancement display and exact saved reference.");
            }
            else if (string.IsNullOrWhiteSpace(translation.LegacyUid))
                throw new InvalidDataException($"Build translation '{translation.Id}' requires the exact old legacy_uid.");
            var scoped = !string.IsNullOrWhiteSpace(translation.SourceId);
            if (scoped && (!IsSha256(translation.SourceHash) || string.IsNullOrWhiteSpace(translation.DatabaseVersion) ||
                           string.IsNullOrWhiteSpace(translation.Evidence)))
                throw new InvalidDataException($"Scoped translation '{translation.Id}' requires a source hash, database version, and evidence.");
            if (!scoped && translation.SourceRange.Count > 0)
                throw new InvalidDataException($"Unscoped translation '{translation.Id}' cannot cover historical sources.");
            var coveredIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { translation.SourceId };
            foreach (var covered in translation.SourceRange)
            {
                if (string.IsNullOrWhiteSpace(covered.SourceId) || !coveredIds.Add(covered.SourceId) ||
                    !IsSha256(covered.SourceHash) || string.IsNullOrWhiteSpace(covered.DatabaseVersion))
                    throw new InvalidDataException($"Translation '{translation.Id}' has duplicate or invalid historical range evidence.");
            }
            if (!scoped && (referenceType == LegacyBuildReferenceType.Display || translation.IntentionallyRetired ||
                            !string.IsNullOrWhiteSpace(translation.SourceHash) || !string.IsNullOrWhiteSpace(translation.SavedContext)))
                throw new InvalidDataException($"Translation '{translation.Id}' requires a historical source scope for this decision.");
            if (translation.IntentionallyRetired == !string.IsNullOrWhiteSpace(translation.TargetKey))
                throw new InvalidDataException($"Translation '{translation.Id}' must choose exactly one of target_key or intentionally_retired.");
            if (!translation.IntentionallyRetired && !DataKey.TryParse(translation.TargetKey, out _))
                throw new InvalidDataException($"Build translation '{translation.Id}' target '{translation.TargetKey}' is not a stable key.");
            var target = translation.IntentionallyRetired ? default : DataKey.Parse(translation.TargetKey);
            var expectedKind = kind switch
            {
                LegacyRecordKind.Power => "power",
                LegacyRecordKind.Enhancement => "enhancement",
                LegacyRecordKind.EnhancementSet => "enhancement-set",
                _ => string.Empty
            };
            if (!translation.IntentionallyRetired && !target.Kind.Equals(expectedKind, StringComparison.Ordinal))
                throw new InvalidDataException($"Build translation '{translation.Id}' requires a '{expectedKind}:' target key.");
            if (scoped && !translation.IntentionallyRetired && !IsSha256(translation.TargetIdentityHash))
                throw new InvalidDataException($"Scoped translation '{translation.Id}' requires the reviewed target identity hash.");
            if (string.IsNullOrWhiteSpace(translation.Reason))
                throw new InvalidDataException($"Build translation '{translation.Id}' requires a reason.");
            foreach (var sourceId in coveredIds)
            {
                var identity = $"{sourceId}|{kind}|{referenceType}|{translation.StaticIndex?.ToString() ?? string.Empty}|{translation.LegacyUid}|{translation.LegacyDisplayName}|{translation.SavedReference}|{translation.SavedContext}";
                if (!translationIdentities.Add(identity))
                    throw new InvalidDataException($"Overlapping provider build translation '{identity}'.");
            }
        }

    }

    private static GrantLevelBasis ParseLevelBasis(string value) => value.Trim().ToLowerInvariant() switch
    {
        "character_level" => GrantLevelBasis.CharacterLevel,
        "levels_since_power_acquired" => GrantLevelBasis.LevelsSincePowerAcquired,
        _ => throw new InvalidDataException($"Unsupported fixed-slot level basis '{value}'.")
    };

    private static bool IsSha256(string value) =>
        value.Length == 64 && value.All(character => char.IsAsciiHexDigit(character));

    private static List<int> ReadIntegerList(DataValue value)
    {
        if (value.Kind != DataValueKind.List || value.Items.Any(item => item.Kind != DataValueKind.Integer || item.IntegerValue is < int.MinValue or > int.MaxValue))
            throw new InvalidDataException("Omni fixed-slot schedules must be integer arrays.");
        return value.Items.Select(item => (int)item.IntegerValue).OrderBy(level => level).ToList();
    }

    private static bool IsNonWaivable(string code) =>
        code.StartsWith("MRBDB", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("MRBREF", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("MRBUPSERT", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("MRBJSON", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("MRBSCHEMA", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("MRBLEGACY", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("MRBCATALOG", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("MRBRUNTIME", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("MRBORIGIN", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("MRBRULE", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("MRBFACT", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("MRBPROG", StringComparison.OrdinalIgnoreCase) ||
        code.StartsWith("MRBSELECT", StringComparison.OrdinalIgnoreCase);

    private static void AddFactError(List<BuildDiagnostic> diagnostics, ProviderId provider, FixedPowerSlotGrantFact fact, string code, string message)
    {
        diagnostics.Add(new BuildDiagnostic
        {
            Severity = DiagnosticSeverity.Error,
            Code = code,
            Message = message,
            Provider = provider,
            RecordKey = fact.TargetPower,
            SourcePath = fact.RuleFile,
            PlayableReachable = true
        });
    }

    private static void Apply(PlannerRuleOperation operation, StagedProviderGraph graph, ProviderId provider, List<BuildDiagnostic> diagnostics)
    {
        var action = operation.Operation.Trim().ToLowerInvariant();
        switch (action)
        {
            case "add":
                if (graph.Contains(operation.Key)) throw new InvalidOperationException($"Rule add target '{operation.Key}' already exists.");
                if (!Enum.TryParse<RecordKind>(operation.Kind, true, out var kind) || kind == RecordKind.Unknown)
                    throw new InvalidOperationException($"Rule add target '{operation.Key}' has invalid record kind '{operation.Kind}'.");
                graph.AddRecord(new PackageRecord
                {
                    Key = DataKey.Parse(operation.Key).Value,
                    Kind = kind,
                    InternalName = operation.InternalName,
                    DisplayName = operation.DisplayName,
                    PlannerOnly = true,
                    Reachable = true,
                    Visibility = ParseVisibility(operation.Visibility, RecordVisibility.HiddenDependency),
                    SourcePath = operation.PackageRulePath,
                    SourceHash = operation.RuleFileHash,
                    Properties = ConvertProperties(operation.Properties)
                });
                break;
            case "patch":
                // Classifiers produce these fields later in the build. Apply any other
                // patch fields now, then replay only generated metadata in the final pass.
                var earlyProperties = operation.Properties
                    .Where(pair => !IsGeneratedPlannerProperty(pair.Key))
                    .ToDictionary(pair => pair.Key, pair => pair.Value);
                if (earlyProperties.Count == 0 &&
                    string.IsNullOrWhiteSpace(operation.InternalName) &&
                    string.IsNullOrWhiteSpace(operation.DisplayName) &&
                    string.IsNullOrWhiteSpace(operation.Visibility))
                    break;
                var target = GetRequiredTarget(graph, operation);
                VerifyExpectedHash(operation, target, provider);
                if ((earlyProperties.ContainsKey("planner_damage_resistance_cap") ||
                     earlyProperties.ContainsKey("planner_damage_strength_cap")) &&
                    target.Kind != RecordKind.Archetype)
                    throw new InvalidOperationException($"Archetype-cap override '{operation.Id}' must target an archetype.");
                if (!string.IsNullOrWhiteSpace(operation.InternalName)) target.InternalName = operation.InternalName;
                if (!string.IsNullOrWhiteSpace(operation.DisplayName)) target.DisplayName = operation.DisplayName;
                if (!string.IsNullOrWhiteSpace(operation.Visibility)) target.Visibility = ParseVisibility(operation.Visibility, target.Visibility);
                foreach (var property in ConvertProperties(earlyProperties))
                {
                    if (property.Name == "planner_damage_resistance_cap")
                    {
                        if (property.Value.Kind == DataValueKind.String &&
                            double.TryParse(property.Value.StringValue, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                            property.Value = DataValue.From(parsed);
                        if (property.Value.Kind != DataValueKind.Number ||
                            !double.IsFinite(property.Value.NumberValue) ||
                            property.Value.NumberValue <= 0 || property.Value.NumberValue > 1)
                            throw new InvalidOperationException($"Resistance-cap override '{operation.Id}' must provide a fractional cap greater than zero and no greater than one.");
                    }
                    else if (property.Name == "planner_damage_strength_cap")
                    {
                        if (property.Value.Kind == DataValueKind.String &&
                            double.TryParse(property.Value.StringValue, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                            property.Value = DataValue.From(parsed);
                        if (property.Value.Kind != DataValueKind.Number ||
                            !double.IsFinite(property.Value.NumberValue) ||
                            property.Value.NumberValue <= 0 || property.Value.NumberValue > 10)
                            throw new InvalidOperationException($"Damage-strength-cap override '{operation.Id}' must provide a factor greater than zero and no greater than ten.");
                    }
                    target.Properties.RemoveAll(existing => StringComparer.Ordinal.Equals(existing.Name, property.Name));
                    target.Properties.Add(property);
                }
                break;
            case "effect-applicability":
                ApplyEffectApplicability(operation, graph, provider);
                break;
            case "click-buff":
            case "planner-input":
                // Classifiers supply the original values later in the build.
                break;
            case "hide":
                var hiddenTarget = GetRequiredTarget(graph, operation);
                VerifyExpectedHash(operation, hiddenTarget, provider);
                hiddenTarget.Visibility = RecordVisibility.HiddenDependency;
                break;
            case "expose":
                var exposedTarget = GetRequiredTarget(graph, operation);
                VerifyExpectedHash(operation, exposedTarget, provider);
                exposedTarget.Visibility = RecordVisibility.Selectable;
                break;
            case "project":
                var projectedTarget = GetRequiredTarget(graph, operation);
                VerifyExpectedHash(operation, projectedTarget, provider);
                if (string.IsNullOrWhiteSpace(operation.ProjectionKey)) throw new InvalidOperationException($"Projection rule for '{operation.Key}' has no projection_key.");
                graph.Projections.Add(new PowerProjection
                {
                    ProjectionKey = DataKey.Parse(operation.ProjectionKey).Value,
                    PowerKey = operation.Key,
                    ContainerKey = operation.ContainerKey,
                    DisplayGroup = operation.DisplayGroup,
                    Order = operation.Order,
                    Selectable = operation.Selectable,
                    Surface = ParseSurface(operation.Surface),
                    AudienceScope = ProjectionAudienceScope.All
                });
                break;
            case "alias":
                if (operation.TargetProvider == ProviderId.Unknown || string.IsNullOrWhiteSpace(operation.TargetKey))
                    throw new InvalidOperationException($"Alias rule for '{operation.Key}' must specify target_provider and target_key.");
                if (operation.TargetProvider != provider)
                    throw new InvalidOperationException($"Alias rule for '{operation.Key}' targets {operation.TargetProvider}, but the package being built is {provider}. The reviewed source provider may differ; the target must belong to the package.");
                graph.Aliases.Add(new ProviderAlias
                {
                    SourceProvider = operation.SourceProvider == ProviderId.Unknown ? provider : operation.SourceProvider,
                    SourceKey = DataKey.Parse(operation.Key).Value,
                    TargetProvider = operation.TargetProvider,
                    TargetKey = DataKey.Parse(operation.TargetKey).Value,
                    Reason = operation.Reason
                });
                break;
            default:
                diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = "MRBRULE002",
                    Message = $"Unknown planner operation '{operation.Operation}'.",
                    Provider = provider,
                    RecordKey = operation.Key,
                    SourcePath = operation.RuleFile
                });
                break;
        }
    }

    private static PackageRecord GetRequiredTarget(StagedProviderGraph graph, PlannerRuleOperation operation) =>
        graph.TryGet(operation.Key, out var target) ? target : throw new InvalidOperationException($"Rule target '{operation.Key}' does not exist.");

    private static void ApplyEffectApplicability(PlannerRuleOperation operation, StagedProviderGraph graph,
        ProviderId provider)
    {
        var target = GetRequiredTarget(graph, operation);
        VerifyExpectedHash(operation, target, provider);
        if (target.Kind != RecordKind.Power || !TryParseEffectGroupSelector(operation.SourceSelector, out var index) ||
            !target.TryGetProperty("effects", out var effects) || effects.Kind != DataValueKind.List ||
            index >= effects.Items.Count || effects.Items[index].Kind != DataValueKind.Object)
            throw new InvalidOperationException($"Effect applicability override '{operation.Id}' has no matching source effect group.");

        var group = effects.Items[index];
        var flag = group.Properties.SingleOrDefault(property => property.Name == "is_pvp");
        if (flag?.Value.Kind != DataValueKind.String ||
            !string.Equals(flag.Value.StringValue, operation.ExpectedIsPvp, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Effect applicability override '{operation.Id}' expected {operation.SourceSelector}.is_pvp='{operation.ExpectedIsPvp}', found '{flag?.Value.StringValue ?? "<missing>"}'.");
        if (group.Properties.Any(property => property.Name is "planner_source_is_pvp" or "planner_applicability_override"))
            throw new InvalidOperationException($"Effect applicability override '{operation.Id}' found an already corrected source group.");

        // The original game-data flag remains inspectable in the package. The source
        // hash and rule audit identify the exact export and the reviewed correction.
        group.Properties.Add(new DataProperty { Name = "planner_source_is_pvp", Value = DataValue.From(flag.Value.StringValue) });
        group.Properties.Add(new DataProperty { Name = "planner_applicability_override", Value = DataValue.From(operation.Id) });
        flag.Value = DataValue.From(operation.IsPvp.ToUpperInvariant());
    }

    private static bool TryParseEffectGroupSelector(string selector, out int index)
    {
        index = -1;
        return !string.IsNullOrWhiteSpace(selector) && selector.StartsWith("effects[", StringComparison.Ordinal) && selector.EndsWith(']') &&
               int.TryParse(selector.AsSpan(8, selector.Length - 9),
                   System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out index) &&
               index >= 0;
    }

    private static bool IsPvMode(string value) => value?.ToUpperInvariant() is "PVE_ONLY" or "PVP_ONLY" or "EITHER";

    private static void VerifyExpectedHash(PlannerRuleOperation operation, PackageRecord target, ProviderId provider)
    {
        var expected = operation.Shared
            ? operation.ExpectedSourceHashes.GetValueOrDefault(provider.ToString().ToLowerInvariant(), string.Empty)
            : operation.ExpectedSourceHash;
        if (!StringComparer.OrdinalIgnoreCase.Equals(expected, target.SourceHash))
            throw new InvalidOperationException($"Rule target '{operation.Key}' changed upstream. Expected source hash '{expected}', found '{target.SourceHash}'.");
    }

    private static RecordVisibility ParseVisibility(string value, RecordVisibility fallback) =>
        Enum.TryParse<RecordVisibility>(value, true, out var visibility) ? visibility : fallback;

    private static PlannerSurface ParseSurface(string value) =>
        Enum.TryParse<PlannerSurface>(value, true, out var surface) && surface != PlannerSurface.Unspecified
            ? surface
            : throw new InvalidOperationException($"Planner projection surface '{value}' is invalid.");

    private static List<DataProperty> ConvertProperties(Dictionary<string, object?> source) => source
        .Select(pair => new DataProperty { Name = pair.Key, Value = ConvertValue(pair.Value) })
        .OrderBy(property => property.Name, StringComparer.Ordinal)
        .ToList();

    private static DataValue ConvertValue(object? value) => value switch
    {
        null => DataValue.Null(),
        bool boolean => DataValue.From(boolean),
        byte or sbyte or short or ushort or int or uint or long => DataValue.From(Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture)),
        float or double or decimal => DataValue.From(Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture)),
        string text => DataValue.From(text),
        IDictionary<object, object> dictionary => DataValue.FromObject(dictionary.Select(pair => new DataProperty
        {
            Name = Convert.ToString(pair.Key, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
            Value = ConvertValue(pair.Value)
        })),
        System.Collections.IEnumerable sequence => DataValue.FromList(sequence.Cast<object?>().Select(ConvertValue)),
        _ => DataValue.From(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture))
    };
}

public sealed class PlannerRuleFile
{
    public int SchemaVersion { get; set; } = PlannerRuleSet.CurrentSchemaVersion;
    public string Scope { get; set; } = string.Empty;
    public ProviderFacts ProviderFacts { get; set; } = new();
    public List<PlannerRuleOperation> PlannerOverrides { get; set; } = [];
    public List<DiagnosticWaiver> Waivers { get; set; } = [];
    public LegacyCompatibilityRules LegacyCompatibility { get; set; } = new();
    public List<PlannerStateFamilyEnablement> PlannerStateFamilies { get; set; } = [];
    public List<StaticProjectionOverride> StaticProjectionOverrides { get; set; } = [];
}

public sealed class PlannerStateFamilyEnablement
{
    public string Family { get; set; } = string.Empty;
    public List<string> RequiredArchetypes { get; set; } = [];
    public string Reason { get; set; } = string.Empty;
    public string EvidenceReference { get; set; } = string.Empty;
    [YamlIgnore] public string RuleFile { get; set; } = string.Empty;
    [YamlIgnore] public string PackageRulePath { get; set; } = string.Empty;
    [YamlIgnore] public string RuleFileHash { get; set; } = string.Empty;
}

public sealed class StaticProjectionOverride
{
    public string Id { get; set; } = string.Empty;
    public string Family { get; set; } = string.Empty;
    public List<string> RequiredControlPowers { get; set; } = [];
    public List<string> RequiredArchetypes { get; set; } = [];
    public List<string> RequiredPowersets { get; set; } = [];
    public List<string> PayloadPowers { get; set; } = [];
    public List<string> ResolverPowers { get; set; } = [];
    public string Reason { get; set; } = string.Empty;
    public string EvidenceReference { get; set; } = string.Empty;
    [YamlIgnore] public string RuleFile { get; set; } = string.Empty;
    [YamlIgnore] public string PackageRulePath { get; set; } = string.Empty;
    [YamlIgnore] public string RuleFileHash { get; set; } = string.Empty;
}

public sealed class LegacyCompatibilityRules
{
    public string ExpectedSnapshotHash { get; set; } = string.Empty;
    public List<LegacyPowersetAliasRule> PowersetAliases { get; set; } = [];
    public List<LegacyMappingOverrideRule> Mappings { get; set; } = [];
    public List<LegacyBuildTranslationRule> BuildTranslations { get; set; } = [];
    [YamlIgnore] public string RuleFile { get; set; } = string.Empty;
    [YamlIgnore] public string PackageRulePath { get; set; } = string.Empty;
}

public enum LegacyBuildReferenceType
{
    Unknown = 0,
    Index = 1,
    Uid = 2,
    Display = 3
}

public sealed class LegacyBuildTranslationRule
{
    public string Id { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string ReferenceType { get; set; } = string.Empty;
    public int? StaticIndex { get; set; }
    public string LegacyUid { get; set; } = string.Empty;
    public string LegacyDisplayName { get; set; } = string.Empty;
    public string SavedReference { get; set; } = string.Empty;
    public string SourceId { get; set; } = string.Empty;
    public string SourceHash { get; set; } = string.Empty;
    public string DatabaseVersion { get; set; } = string.Empty;
    public string SavedContext { get; set; } = string.Empty;
    public string Evidence { get; set; } = string.Empty;
    public string TargetIdentityHash { get; set; } = string.Empty;
    public List<LegacyBuildTranslationSourceScope> SourceRange { get; set; } = [];
    public bool IntentionallyRetired { get; set; }
    public string TargetKey { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public bool OverrideExisting { get; set; }
}

public sealed class LegacyBuildTranslationSourceScope
{
    public string SourceId { get; set; } = string.Empty;
    public string SourceHash { get; set; } = string.Empty;
    public string DatabaseVersion { get; set; } = string.Empty;
}

public sealed class LegacyPowersetAliasRule
{
    public string SourcePowerset { get; set; } = string.Empty;
    public string TargetPowerset { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

public sealed class LegacyMappingOverrideRule
{
    public string Kind { get; set; } = string.Empty;
    public int? StaticIndex { get; set; }
    public string LegacyName { get; set; } = string.Empty;
    public string LegacyFullName { get; set; } = string.Empty;
    public string TargetKey { get; set; } = string.Empty;
    public bool IntentionallyUnmapped { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public sealed class ProviderFacts
{
    public List<FixedPowerSlotGrantFact> FixedPowerSlotGrants { get; set; } = [];
    public List<RuntimeParameterFact> RuntimeParameters { get; set; } = [];
}

public sealed class RuntimeParameterFact
{
    public string Id { get; set; } = string.Empty;
    public RuntimeParameterCategory Category { get; set; }
    public string Reason { get; set; } = string.Empty;
    public Dictionary<string, double> Numbers { get; set; } = [];
    public Dictionary<string, long> Integers { get; set; } = [];
    public Dictionary<string, bool> Booleans { get; set; } = [];
    public Dictionary<string, List<string>> Text { get; set; } = [];
    public List<RuntimeParameterFactTable> Tables { get; set; } = [];
    public RuntimeParameterFactEvidence Evidence { get; set; } = new();
    [YamlIgnore] public string RuleFile { get; set; } = string.Empty;
}

public sealed class RuntimeParameterFactTable
{
    public string Name { get; set; } = string.Empty;
    public int Rows { get; set; }
    public int Columns { get; set; }
    public List<double> Values { get; set; } = [];
}

public sealed class RuntimeParameterFactEvidence
{
    public string SourcePath { get; set; } = string.Empty;
    public string ExpectedSourceHash { get; set; } = string.Empty;
    public string ServerSemanticReference { get; set; } = string.Empty;
}

public sealed class FixedPowerSlotGrantFact
{
    public string Id { get; set; } = string.Empty;
    public string TargetPower { get; set; } = string.Empty;
    public string LevelBasis { get; set; } = string.Empty;
    public List<int> GrantLevels { get; set; } = [];
    public string TemporaryUntilOmniField { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public ProviderFactEvidence Evidence { get; set; } = new();
    [YamlIgnore] public string RuleFile { get; set; } = string.Empty;
}

public sealed class ProviderFactEvidence
{
    public string OmniSourcePath { get; set; } = string.Empty;
    public string ExpectedSourceHash { get; set; } = string.Empty;
    public string ServerSemanticReference { get; set; } = string.Empty;
}

public sealed class PlannerRuleOperation
{
    public string Id { get; set; } = string.Empty;
    public string Operation { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string InternalName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Visibility { get; set; } = string.Empty;
    public string ExpectedSourceHash { get; set; } = string.Empty;
    public string SourceSelector { get; set; } = string.Empty;
    public string ExpectedIsPvp { get; set; } = string.Empty;
    public string IsPvp { get; set; } = string.Empty;
    public bool? ExpectedClickBuff { get; set; }
    public bool? ClickBuff { get; set; }
    public PlannerInputRuleCorrection? PlannerInput { get; set; }
    public Dictionary<string, string> ExpectedSourceHashes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Providers { get; set; } = [];
    public Dictionary<string, object?> Properties { get; set; } = [];
    public string ProjectionKey { get; set; } = string.Empty;
    public string ContainerKey { get; set; } = string.Empty;
    public string DisplayGroup { get; set; } = string.Empty;
    public int Order { get; set; }
    public bool Selectable { get; set; }
    public string Surface { get; set; } = string.Empty;
    public ProviderId TargetProvider { get; set; }
    public ProviderId SourceProvider { get; set; }
    public string TargetKey { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    [YamlIgnore] public string RuleFile { get; set; } = string.Empty;
    [YamlIgnore] public string PackageRulePath { get; set; } = string.Empty;
    [YamlIgnore] public string RuleFileHash { get; set; } = string.Empty;
    [YamlIgnore] public bool Shared { get; set; }
}

public sealed class PlannerInputRuleCorrection
{
    public string InputKey { get; set; } = string.Empty;
    public PlannerInputRuleSnapshot Expected { get; set; } = new();
    public PlannerInputRuleSnapshot Corrected { get; set; } = new();
}

public sealed class PlannerInputRuleSnapshot
{
    public string Label { get; set; } = string.Empty;
    public int Minimum { get; set; }
    public int Maximum { get; set; }
    public int DefaultValue { get; set; }
    public List<PlannerInputBindingSelector> Bindings { get; set; } = [];
}

public sealed class PlannerInputBindingSelector
{
    public string Kind { get; set; } = string.Empty;
    public string PowerKey { get; set; } = string.Empty;
    public string SourceSelector { get; set; } = string.Empty;
}

public sealed class DiagnosticWaiver
{
    public string Code { get; set; } = string.Empty;
    public string RecordKey { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public string ExpectedSourceHash { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string Impact { get; set; } = string.Empty;
    public string ApprovedBy { get; set; } = string.Empty;
    public string ApprovedAtUtc { get; set; } = string.Empty;
    [YamlIgnore] public string RuleFile { get; set; } = string.Empty;
}
