using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using System.Text.RegularExpressions;
using MidsReborn.Data;

namespace MidsReborn.DatabaseBuilder.Core;

internal static class ProviderRuntimeParameterCompiler
{
    private const string PlayerCombatResource =
        "MidsReborn.DatabaseBuilder.Core.Inputs.CombatModifiers.SCORE.combat_mods.def";
    private const string VillainCombatResource =
        "MidsReborn.DatabaseBuilder.Core.Inputs.CombatModifiers.SCORE.combat_mods_villain.def";

    public static ProviderRuntimeParametersSection Compile(
        StagedProviderGraph graph,
        ProviderId provider,
        ProviderCatalog catalog,
        PlannerRuleSet rules,
        bool developmentPackage,
        List<BuildDiagnostic> diagnostics,
        string? sourceDirectory = null)
    {
        var profileId = $"{provider.ToString().ToLowerInvariant()}-runtime-v2";
        var combat = CompileCombatModifiers(provider, sourceDirectory, diagnostics);
        var blocks = new List<RuntimeParameterBlock>
        {
            Missing("server-scalars", RuntimeParameterCategory.ServerScalars),
            Missing("movement-and-perception", RuntimeParameterCategory.MovementAndPerception),
            combat.Bounds,
            combat.Modifiers,
            CompileEd(graph, provider, diagnostics),
            CompileEffectiveness(graph, provider, diagnostics),
            CompileExemplar(graph),
            CompileEnhancementGrades(graph),
            CompileEnhancementSpecialTypes(graph),
            CompileSetTaxonomy(graph),
            CompileOrigins(graph),
            CompileIncarnateBranches(graph, catalog)
        };

        ApplyProviderFacts(blocks, rules.PendingRuntimeParameterFacts, provider, diagnostics);

        foreach (var block in blocks.Where(block => !block.Complete && block.Category is not
                     (RuntimeParameterCategory.ServerScalars or RuntimeParameterCategory.MovementAndPerception)))
        {
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = developmentPackage ? DiagnosticSeverity.Warning : DiagnosticSeverity.Error,
                Code = "MRBRUNTIME001",
                Title = "Provider runtime parameter block is incomplete",
                GroupKey = "runtime:missing-provider-fact",
                Message = $"Runtime profile '{profileId}' has no verified complete {block.Category} block.",
                Provider = provider,
                SourcePath = block.Provenance.SourcePath,
                PlayableReachable = true,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                SuggestedResolution = "Export the value through Omni or add a provider-only typed fact with server-source provenance; do not copy old ServerData defaults."
            });
        }

        return new ProviderRuntimeParametersSection { ProfileId = profileId, Blocks = blocks };
    }

    public static IReadOnlyList<(string Path, string Hash)> GetCombatModifierInputIdentities(string? sourceDirectory)
    {
        var source = ReadCombatSources(sourceDirectory, diagnostics: null);
        return source is null
            ? []
            : [(source.Value.PlayerPath, source.Value.PlayerHash),
               (source.Value.VillainPath, source.Value.VillainHash)];
    }

    public static StaticPlannerProfile CompileStaticPlannerProfile(
        ProviderRuntimeParametersSection runtimeParameters,
        double baseToHit = 0.75d)
    {
        var block = runtimeParameters.Blocks.First(candidate =>
            candidate.Category == RuntimeParameterCategory.CombatModifierTables && candidate.Complete);
        var higher = block.Tables.First(table => table.Name == "player_higher_to_hit");
        var lower = block.Tables.First(table => table.Name == "player_lower_to_hit");
        var curve = new List<RelativeLevelToHitPoint>();
        for (var relativeLevel = -4; relativeLevel <= 8; relativeLevel++)
        {
            var table = relativeLevel > 0 ? higher : lower;
            var column = Math.Min(Math.Abs(relativeLevel), table.Columns - 1);
            var adjustment = table.Values[column] - 1d;
            curve.Add(new RelativeLevelToHitPoint
            {
                RelativeLevel = relativeLevel,
                BaseToHit = Math.Clamp(baseToHit + adjustment, 0.05d, 0.95d)
            });
        }
        return new StaticPlannerProfile
        {
            ProfileId = StaticPlannerProfile.SupportedProfileId,
            MinimumEnemyRelativeLevel = -4,
            MaximumEnemyRelativeLevel = 8,
            RelativeLevelToHitCurve = curve,
            AppliesTargetAccuracyScaling = true,
            AppliesTargetMagnitudeScaling = true,
            AppliesTargetDurationScaling = true,
            AppliesTeamSizeCombatBands = true,
            Provenance = new PackageProvenance
            {
                SourcePath = block.Provenance.SourcePath,
                SourceHash = block.Provenance.SourceHash,
                SourceField = "player HigherLevel/LowerLevel ToHit",
                SemanticReference = block.Provenance.SemanticReference,
                Reason = "Static planner curve derived from the selected provider combat-modifier source."
            }
        };
    }

    private static (RuntimeParameterBlock Bounds, RuntimeParameterBlock Modifiers) CompileCombatModifiers(
        ProviderId provider,
        string? sourceDirectory,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var source = ReadCombatSources(sourceDirectory, diagnostics, provider);
        if (source is null)
        {
            return (Missing("combat-level-bounds", RuntimeParameterCategory.CombatLevelBounds),
                Missing("combat-modifier-tables", RuntimeParameterCategory.CombatModifierTables));
        }

        try
        {
            var playerTokens = TokenizeCombatDefinition(source.Value.PlayerText);
            var villainTokens = TokenizeCombatDefinition(source.Value.VillainText);
            var pvpToHit = ReadScalar(playerTokens, "PvPToHitMod");
            var pvpElusivity = ReadScalar(playerTokens, "PvPElusivityMod");
            var levelToHit = ReadNumericList(playerTokens, "ToHitLevelMod");
            var playerBands = ReadCombatBands(playerTokens, requireTeamBand: true);
            var villainBands = ReadCombatBands(villainTokens, requireTeamBand: false);
            if (playerBands.Count == 0 || villainBands.Count != 1 || levelToHit.Count == 0)
            {
                throw new InvalidDataException("Combat definitions do not contain the required player and villain blocks.");
            }

            ValidateCombatBands(playerBands, "player");
            ValidateCombatBands(villainBands, "villain");
            var pairHash = CompositeHash(
                (source.Value.PlayerPath, source.Value.PlayerHash),
                (source.Value.VillainPath, source.Value.VillainHash));
            var reason = source.Value.IsOverride
                ? "Provider-owned combat modifier definitions override the shared SCORE defaults."
                : "Shared SCORE combat modifier definitions used when the provider supplies no override.";
            var bounds = new RuntimeParameterBlock
            {
                Id = "combat-level-bounds",
                Category = RuntimeParameterCategory.CombatLevelBounds,
                Complete = true,
                Numbers =
                [
                    new RuntimeNumberParameter { Name = "pvp_to_hit_mod", Value = pvpToHit },
                    new RuntimeNumberParameter { Name = "pvp_elusivity_mod", Value = pvpElusivity }
                ],
                Tables =
                [
                    new RuntimeNumericTable
                    {
                        Name = "player_to_hit_level_mod", Rows = 1, Columns = levelToHit.Count,
                        Values = levelToHit
                    }
                ],
                Provenance = new PackageProvenance
                {
                    SourcePath = source.Value.PlayerPath,
                    SourceHash = source.Value.PlayerHash,
                    SemanticReference = "combat_mods.def player scalars and ToHitLevelMod",
                    Reason = reason
                }
            };
            var modifiers = new RuntimeParameterBlock
            {
                Id = "combat-modifier-tables",
                Category = RuntimeParameterCategory.CombatModifierTables,
                Complete = true,
                Provenance = new PackageProvenance
                {
                    SourcePath = $"{source.Value.PlayerPath};{source.Value.VillainPath}",
                    SourceHash = pairHash,
                    SemanticReference =
                        $"player={source.Value.PlayerHash};villain={source.Value.VillainHash}",
                    Reason = reason
                }
            };
            modifiers.Tables.Add(new RuntimeNumericTable
            {
                Name = "player_team_bands", Rows = playerBands.Count, Columns = 2,
                Values = playerBands.SelectMany(band => new[] { (double)band.Min, band.Max }).ToList()
            });
            AddCombatTables(modifiers, "player", playerBands);
            AddCombatTables(modifiers, "villain", villainBands);
            return (bounds, modifiers);
        }
        catch (Exception exception) when (exception is InvalidDataException or FormatException or OverflowException)
        {
            diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "MRBCOMBAT002",
                Title = "Combat modifier definitions are invalid",
                GroupKey = "runtime:invalid-combat-modifiers",
                Message = exception.Message,
                Provider = provider,
                SourcePath = $"{source.Value.PlayerPath};{source.Value.VillainPath}",
                PlayableReachable = true,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                SuggestedResolution = "Correct the provider pair or remove both files to use the shared SCORE defaults."
            });
            return (Missing("combat-level-bounds", RuntimeParameterCategory.CombatLevelBounds),
                Missing("combat-modifier-tables", RuntimeParameterCategory.CombatModifierTables));
        }
    }

    private static (string PlayerText, string VillainText, string PlayerPath, string VillainPath,
        string PlayerHash, string VillainHash, bool IsOverride)? ReadCombatSources(
        string? sourceDirectory,
        ICollection<BuildDiagnostic>? diagnostics,
        ProviderId provider = ProviderId.Unknown)
    {
        var playerOverride = string.IsNullOrWhiteSpace(sourceDirectory)
            ? string.Empty
            : Path.Combine(Path.GetFullPath(sourceDirectory), "combat_mods.def");
        var villainOverride = string.IsNullOrWhiteSpace(sourceDirectory)
            ? string.Empty
            : Path.Combine(Path.GetFullPath(sourceDirectory), "combat_mods_villain.def");
        var hasPlayerOverride = !string.IsNullOrEmpty(playerOverride) && File.Exists(playerOverride);
        var hasVillainOverride = !string.IsNullOrEmpty(villainOverride) && File.Exists(villainOverride);
        if (hasPlayerOverride != hasVillainOverride)
        {
            diagnostics?.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "MRBCOMBAT001",
                Title = "Provider combat modifier override is incomplete",
                GroupKey = "runtime:partial-combat-override",
                Message = "A provider override must supply both combat_mods.def and combat_mods_villain.def.",
                Provider = provider,
                SourcePath = sourceDirectory ?? string.Empty,
                PlayableReachable = true,
                Impact = DiagnosticImpactKind.PlayableCalculation,
                SuggestedResolution = "Supply the missing definition or remove the partial override to use SCORE defaults."
            });
            return null;
        }

        if (hasPlayerOverride)
        {
            return (File.ReadAllText(playerOverride), File.ReadAllText(villainOverride),
                "combat_mods.def", "combat_mods_villain.def", FileHash(playerOverride), FileHash(villainOverride), true);
        }

        return (ReadResource(PlayerCombatResource), ReadResource(VillainCombatResource),
            "embedded://score/combat_mods.def", "embedded://score/combat_mods_villain.def",
            ResourceHash(PlayerCombatResource), ResourceHash(VillainCombatResource), false);
    }

    private static List<string> TokenizeCombatDefinition(string text) => Regex.Matches(
            Regex.Replace(text, @"//.*", string.Empty),
            @"[A-Za-z][A-Za-z0-9_]*|[-+]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][-+]?\d+)?|[{}]",
            RegexOptions.CultureInvariant)
        .Select(match => match.Value)
        .ToList();

    private static double ReadScalar(IReadOnlyList<string> tokens, string name)
    {
        var index = IndexOf(tokens, name);
        if (index < 0 || index + 1 >= tokens.Count || !TryNumber(tokens[index + 1], out var value))
            throw new InvalidDataException($"Combat definition is missing numeric '{name}'.");
        return value;
    }

    private static List<double> ReadNumericList(IReadOnlyList<string> tokens, string name)
    {
        var index = IndexOf(tokens, name);
        if (index < 0) throw new InvalidDataException($"Combat definition is missing '{name}'.");
        var values = new List<double>();
        while (++index < tokens.Count && TryNumber(tokens[index], out var value)) values.Add(value);
        return values;
    }

    private static List<(int Min, int Max, Dictionary<string, List<double>> Higher,
        Dictionary<string, List<double>> Lower)> ReadCombatBands(IReadOnlyList<string> tokens, bool requireTeamBand)
    {
        var result = new List<(int, int, Dictionary<string, List<double>>, Dictionary<string, List<double>>)>() ;
        var index = 0;
        while (index < tokens.Count)
        {
            if (!tokens[index].Equals("CombatMods", StringComparison.OrdinalIgnoreCase))
            {
                index++;
                continue;
            }
            index++;
            Expect(tokens, ref index, "{");
            var min = 1;
            var max = 8;
            var higher = new Dictionary<string, List<double>>(StringComparer.OrdinalIgnoreCase);
            var lower = new Dictionary<string, List<double>>(StringComparer.OrdinalIgnoreCase);
            while (index < tokens.Count && tokens[index] != "}")
            {
                var token = tokens[index++];
                if (token.Equals("MinSize", StringComparison.OrdinalIgnoreCase)) min = ReadInteger(tokens, ref index, "MinSize");
                else if (token.Equals("MaxSize", StringComparison.OrdinalIgnoreCase)) max = ReadInteger(tokens, ref index, "MaxSize");
                else if (token.Equals("HigherLevel", StringComparison.OrdinalIgnoreCase)) higher = ReadDirection(tokens, ref index);
                else if (token.Equals("LowerLevel", StringComparison.OrdinalIgnoreCase)) lower = ReadDirection(tokens, ref index);
            }
            Expect(tokens, ref index, "}");
            if (requireTeamBand && (min < 1 || max < min || max > 8))
                throw new InvalidDataException($"Player combat team band {min}-{max} is invalid.");
            result.Add((min, max, higher, lower));
        }
        return result;
    }

    private static Dictionary<string, List<double>> ReadDirection(IReadOnlyList<string> tokens, ref int index)
    {
        Expect(tokens, ref index, "{");
        var result = new Dictionary<string, List<double>>(StringComparer.OrdinalIgnoreCase);
        while (index < tokens.Count && tokens[index] != "}")
        {
            var name = tokens[index++];
            var values = new List<double>();
            while (index < tokens.Count && TryNumber(tokens[index], out var value))
            {
                values.Add(value);
                index++;
            }
            result[name] = values;
        }
        Expect(tokens, ref index, "}");
        return result;
    }

    private static void ValidateCombatBands(
        IReadOnlyList<(int Min, int Max, Dictionary<string, List<double>> Higher,
            Dictionary<string, List<double>> Lower)> bands,
        string owner)
    {
        var expectedStart = 1;
        int? columns = null;
        foreach (var band in bands.OrderBy(item => item.Min))
        {
            if (owner == "player" && band.Min != expectedStart)
                throw new InvalidDataException($"Player combat team bands are not contiguous at size {expectedStart}.");
            expectedStart = band.Max + 1;
            foreach (var direction in new[] { band.Higher, band.Lower })
            foreach (var metric in new[] { "ToHit", "Magnitude", "Duration", "Accuracy" })
            {
                if (!direction.TryGetValue(metric, out var values) || values.Count == 0 || values.Any(value => !double.IsFinite(value)))
                    throw new InvalidDataException($"{owner} combat table is missing a finite {metric} row.");
                columns ??= values.Count;
                if (values.Count != columns)
                    throw new InvalidDataException($"{owner} combat table rows have inconsistent lengths.");
            }
        }
        if (owner == "player" && expectedStart != 9)
            throw new InvalidDataException("Player combat team bands must cover team sizes 1 through 8 exactly once.");
    }

    private static void AddCombatTables(
        RuntimeParameterBlock block,
        string owner,
        IReadOnlyList<(int Min, int Max, Dictionary<string, List<double>> Higher,
            Dictionary<string, List<double>> Lower)> bands)
    {
        foreach (var (directionName, direction) in new[]
                 {
                     ("higher", (Func<(int Min, int Max, Dictionary<string, List<double>> Higher,
                         Dictionary<string, List<double>> Lower), Dictionary<string, List<double>>>)(band => band.Higher)),
                     ("lower", band => band.Lower)
                 })
        foreach (var metric in new[] { "to_hit", "magnitude", "duration", "accuracy" })
        {
            var sourceName = metric switch { "to_hit" => "ToHit", _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(metric) };
            var rows = bands.Select(band => direction(band)[sourceName]).ToArray();
            block.Tables.Add(new RuntimeNumericTable
            {
                Name = $"{owner}_{directionName}_{metric}", Rows = rows.Length, Columns = rows[0].Count,
                Values = rows.SelectMany(values => values).ToList()
            });
        }
    }

    private static int IndexOf(IReadOnlyList<string> tokens, string value)
    {
        for (var index = 0; index < tokens.Count; index++)
            if (tokens[index].Equals(value, StringComparison.OrdinalIgnoreCase)) return index;
        return -1;
    }

    private static int ReadInteger(IReadOnlyList<string> tokens, ref int index, string name)
    {
        if (index >= tokens.Count || !int.TryParse(tokens[index++], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw new InvalidDataException($"Combat definition has an invalid {name}.");
        return value;
    }

    private static void Expect(IReadOnlyList<string> tokens, ref int index, string value)
    {
        if (index >= tokens.Count || tokens[index++] != value)
            throw new InvalidDataException($"Combat definition expected '{value}'.");
    }

    private static bool TryNumber(string value, out double result) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result);

    private static string ReadResource(string name)
    {
        using var stream = typeof(ProviderRuntimeParameterCompiler).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException($"Embedded combat definition '{name}' is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string ResourceHash(string name)
    {
        using var stream = typeof(ProviderRuntimeParameterCompiler).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidDataException($"Embedded combat definition '{name}' is missing.");
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string FileHash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static string CompositeHash(params (string Path, string Hash)[] inputs)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var input in inputs.OrderBy(value => value.Path, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(input.Path));
            hash.AppendData([0]);
            hash.AppendData(Encoding.UTF8.GetBytes(input.Hash));
            hash.AppendData([0]);
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static void ApplyProviderFacts(
        List<RuntimeParameterBlock> blocks,
        IEnumerable<RuntimeParameterFact> facts,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        foreach (var fact in facts)
        {
            if (!TryVerifyEvidenceFile(fact, out var evidenceError))
            {
                diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = "MRBRUNTIME004",
                    Title = "Provider runtime evidence could not be verified",
                    GroupKey = "runtime:invalid-provider-evidence",
                    Message = $"Provider fact '{fact.Id}' cannot be applied: {evidenceError}",
                    Provider = provider,
                    SourcePath = fact.RuleFile,
                    SourceField = fact.Id,
                    PlayableReachable = true,
                    Impact = DiagnosticImpactKind.PlayableCalculation,
                    SuggestedResolution = "Restore the exact provider evidence file or update the reviewed fact and its SHA-256 together."
                });
                continue;
            }

            var existing = blocks.FirstOrDefault(block => block.Category == fact.Category);
            if (existing?.Complete == true && fact.Category == RuntimeParameterCategory.IncarnateBranches)
            {
                var expectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "no_shifts_max_enemy_relative_level",
                    "alpha_eligible_max_enemy_relative_level",
                    "incarnate_max_enemy_relative_level"
                };
                var values = fact.Integers
                    .Where(value => expectedNames.Contains(value.Key))
                    .ToDictionary(value => value.Key, value => value.Value, StringComparer.OrdinalIgnoreCase);
                var valid = fact.Integers.Count == expectedNames.Count && values.Count == expectedNames.Count &&
                            fact.Numbers.Count == 0 && fact.Booleans.Count == 0 &&
                            fact.Text.Count == 0 && fact.Tables.Count == 0 &&
                            values["no_shifts_max_enemy_relative_level"] is >= 0 and <= 8 &&
                            values["alpha_eligible_max_enemy_relative_level"] is >= 0 and <= 8 &&
                            values["incarnate_max_enemy_relative_level"] is >= 0 and <= 8 &&
                            values["no_shifts_max_enemy_relative_level"] <= values["alpha_eligible_max_enemy_relative_level"] &&
                            values["alpha_eligible_max_enemy_relative_level"] <= values["incarnate_max_enemy_relative_level"];
                if (!valid)
                {
                    diagnostics.Add(new BuildDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = "MRBRUNTIME007",
                        Title = "Provider level-shift rule override is invalid",
                        GroupKey = "runtime:invalid-level-shift-rules",
                        Message = $"Provider fact '{fact.Id}' must supply exactly the three ordered enemy-relative-level ceilings.",
                        Provider = provider,
                        SourcePath = fact.RuleFile,
                        SourceField = fact.Id,
                        PlayableReachable = true,
                        Impact = DiagnosticImpactKind.PlayableCalculation
                    });
                    continue;
                }

                existing.Integers = values
                    .OrderBy(value => value.Key, StringComparer.Ordinal)
                    .Select(value => new RuntimeIntegerParameter { Name = value.Key, Value = value.Value })
                    .ToList();
                existing.Provenance.SourcePath = fact.Evidence.SourcePath;
                existing.Provenance.SourceHash = fact.Evidence.ExpectedSourceHash;
                existing.Provenance.SemanticReference = fact.Evidence.ServerSemanticReference;
                existing.Provenance.SourceField = fact.Id;
                existing.Provenance.Reason = $"{fact.Reason} Enabled branches remain provider-catalog owned.";
                existing.Provenance.TemporaryFallback = true;
                continue;
            }
            if (existing?.Complete == true)
            {
                diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = "MRBRUNTIME002",
                    Title = "Provider runtime fact conflicts with Omni data",
                    GroupKey = "runtime:fact-conflict",
                    Message = $"Provider fact '{fact.Id}' supplies {fact.Category}, but Omni already supplies a complete block.",
                    Provider = provider,
                    SourcePath = fact.RuleFile,
                    SourceField = fact.Id,
                    SuggestedResolution = "Remove the temporary fact or reconcile it explicitly; facts never override complete Omni runtime data."
                });
                continue;
            }

            if (existing is not null) blocks.Remove(existing);
            blocks.Add(new RuntimeParameterBlock
            {
                Id = fact.Id,
                Category = fact.Category,
                Complete = true,
                Numbers = fact.Numbers.Select(value => new RuntimeNumberParameter { Name = value.Key, Value = value.Value }).ToList(),
                Integers = fact.Integers.Select(value => new RuntimeIntegerParameter { Name = value.Key, Value = value.Value }).ToList(),
                Booleans = fact.Booleans.Select(value => new RuntimeBooleanParameter { Name = value.Key, Value = value.Value }).ToList(),
                Text = fact.Text.Select(value => new RuntimeTextParameter { Name = value.Key, Values = value.Value }).ToList(),
                Tables = fact.Tables.Select(table => new RuntimeNumericTable
                {
                    Name = table.Name, Rows = table.Rows, Columns = table.Columns, Values = table.Values
                }).ToList(),
                Provenance = new PackageProvenance
                {
                    SourcePath = fact.Evidence.SourcePath,
                    SourceHash = fact.Evidence.ExpectedSourceHash,
                    SemanticReference = fact.Evidence.ServerSemanticReference,
                    Reason = fact.Reason,
                    TemporaryFallback = true
                }
            });
        }
    }

    private static bool TryVerifyEvidenceFile(RuntimeParameterFact fact, out string error)
    {
        try
        {
            if (Uri.TryCreate(fact.Evidence.SourcePath, UriKind.Absolute, out var uri) && !uri.IsFile)
            {
                error = $"evidence source '{fact.Evidence.SourcePath}' is not a local, hashable file.";
                return false;
            }

            var ruleDirectory = string.IsNullOrWhiteSpace(fact.RuleFile)
                ? Directory.GetCurrentDirectory()
                : Path.GetDirectoryName(Path.GetFullPath(fact.RuleFile)) ?? Directory.GetCurrentDirectory();
            var evidencePath = Path.IsPathFullyQualified(fact.Evidence.SourcePath)
                ? Path.GetFullPath(fact.Evidence.SourcePath)
                : Path.GetFullPath(Path.Combine(ruleDirectory, fact.Evidence.SourcePath));
            if (!File.Exists(evidencePath))
            {
                error = $"evidence file '{fact.Evidence.SourcePath}' does not exist (resolved to '{evidencePath}').";
                return false;
            }

            using var stream = File.OpenRead(evidencePath);
            var actual = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            if (!StringComparer.OrdinalIgnoreCase.Equals(actual, fact.Evidence.ExpectedSourceHash))
            {
                error = $"evidence file '{fact.Evidence.SourcePath}' has SHA-256 '{actual}', expected '{fact.Evidence.ExpectedSourceHash}'.";
                return false;
            }

            error = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            error = $"evidence file '{fact.Evidence.SourcePath}' could not be read: {exception.Message}";
            return false;
        }
    }

    private static RuntimeParameterBlock CompileEd(
        StagedProviderGraph graph,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var source = FindCalculation(graph, "enhancement_diversification");
        var block = Block("enhancement-diversification", RuntimeParameterCategory.EnhancementDiversification, Source(source),
            "ED thresholds imported from Omni.");
        if (source is null || !source.TryGetProperty("rules", out var rules)) return block;

        double[]? defaultThresholds = null;
        var schedules = new double[4][];
        foreach (var rule in rules.Items)
        {
            var thresholds = ReadEdThresholds(rule);
            if (thresholds is null) continue;
            if (rule.FindObjectProperty("is_default") is { Kind: DataValueKind.Boolean, BooleanValue: true })
            {
                defaultThresholds = thresholds;
            }

            foreach (var boostKey in rule.FindObjectProperty("boosts")?.EnumerateStrings() ?? [])
            {
                var schedule = EdScheduleForBoostKey(boostKey);
                if (schedules[schedule] is { } existing && !existing.SequenceEqual(thresholds))
                {
                    diagnostics.Add(new BuildDiagnostic
                    {
                        Severity = DiagnosticSeverity.Error,
                        Code = "MRBRUNTIME005",
                        Title = "Omni ED rules conflict for one Mids schedule",
                        GroupKey = "runtime:conflicting-ed-schedule",
                        Message = $"Omni boost rule '{boostKey}' supplies a different threshold curve for Mids ED schedule {schedule}.",
                        Provider = provider,
                        RecordKey = source.Key,
                        SourcePath = source.SourcePath,
                        PlayableReachable = true,
                        Impact = DiagnosticImpactKind.PlayableCalculation,
                        SuggestedResolution = "Model the distinct boost curve explicitly instead of silently choosing one threshold table."
                    });
                    return block;
                }
                schedules[schedule] = thresholds;
            }
        }

        for (var schedule = 0; schedule < schedules.Length; schedule++)
        {
            schedules[schedule] ??= defaultThresholds!;
        }
        if (schedules.Any(values => values is not { Length: 3 })) return block;

        block.Tables.Add(new RuntimeNumericTable
        {
            Name = "thresholds",
            Rows = 4,
            Columns = 3,
            Values = schedules.SelectMany(values => values).ToList()
        });
        block.Complete = true;
        return block;
    }

    private static RuntimeParameterBlock CompileEffectiveness(
        StagedProviderGraph graph,
        ProviderId provider,
        ICollection<BuildDiagnostic> diagnostics)
    {
        var sources = FindPlayableClassTables(graph);
        var block = Block("enhancement-effectiveness", RuntimeParameterCategory.EnhancementEffectiveness, sources,
            "Mids enhancement schedule matrices derived from provider Omni class Boosts tables.");
        var scheduleTables = new List<double[]>();
        foreach (var suffix in new[] { "33", "20", "40", "60" })
        {
            var authored = sources
                .Select(source => ReadNamedNumericTable(source, $"Melee_Boosts_{suffix}"))
                .ToArray();
            // Some current providers author 50 combat levels. The fixed 53-row
            // Mids matrix below repeats their last authored value for levels
            // beyond 50. Every playable class must supply the complete curve.
            if (authored.Length == 0 || authored.Any(values => values is not { Length: >= 50 }))
                return block;
            var candidates = authored.Cast<double[]>().ToArray();
            var first = candidates[0];
            if (candidates.Skip(1).Any(candidate => !candidate.SequenceEqual(first)))
            {
                diagnostics.Add(new BuildDiagnostic
                {
                    Severity = DiagnosticSeverity.Error,
                    Code = "MRBRUNTIME006",
                    Title = "Playable class enhancement schedules conflict",
                    GroupKey = "runtime:conflicting-enhancement-schedule",
                    Message = $"Playable provider class tables disagree on Melee_Boosts_{suffix}; the builder will not choose one implicitly.",
                    Provider = provider,
                    SourcePath = "tables",
                    PlayableReachable = true,
                    Impact = DiagnosticImpactKind.PlayableCalculation,
                    SuggestedResolution = "Confirm the provider schedule policy and model the differing class tables explicitly."
                });
                return block;
            }
            scheduleTables.Add(first);
        }

        AddScheduleRow("mult_to", multiplier: 1d);
        AddScheduleRow("mult_do", multiplier: 2d);
        AddScheduleRow("mult_so", multiplier: 4d);
        AddScheduleRow("mult_ho", multiplier: 4d);
        var io = new List<double>(53 * 4);
        for (var level = 0; level < 53; level++)
        for (var schedule = 0; schedule < 4; schedule++)
            io.Add(level < 9 ? 0d : scheduleTables[schedule][Math.Min(level, scheduleTables[schedule].Length - 1)]);
        block.Tables.Add(new RuntimeNumericTable { Name = "mult_io", Rows = 53, Columns = 4, Values = io });
        if (scheduleTables.Any(values => values.Length < 53))
            block.Provenance.Reason += " Values beyond the provider's last authored combat level repeat that final value in the 53-row Mids matrix.";
        block.Complete = true;
        return block;

        void AddScheduleRow(string name, double multiplier) => block.Tables.Add(new RuntimeNumericTable
        {
            Name = name,
            Rows = 1,
            Columns = 4,
            Values = scheduleTables.Select(values => values[0] * multiplier).ToList()
        });
    }

    private static double[]? ReadEdThresholds(DataValue rule)
    {
        foreach (var attributeRule in rule.FindObjectProperty("attribute_rules")?.Items ?? [])
        {
            var starts = attributeRule.FindObjectProperty("returns")?.Items
                .Select(item => Number(item.FindObjectProperty("start")))
                .Take(3)
                .ToArray();
            if (starts is { Length: 3 } && starts.All(double.IsFinite)) return starts;
        }
        return null;
    }

    private static int EdScheduleForBoostKey(string boostKey) => boostKey switch
    {
        "Range_Boost" or "Buff_Defense_Boost" or "Debuff_Defense_Boost" or "Res_Damage_Boost" or
            "Buff_ToHit_Boost" or "Debuff_ToHit_Boost" => 1,
        "Interrupt_Boost" => 2,
        "Knockback_Boost" => 3,
        _ => 0
    };

    private static PackageRecord[] FindPlayableClassTables(StagedProviderGraph graph)
    {
        var keys = graph.Records
            .Where(record => record.Kind == RecordKind.Archetype && record.Playable && record.Reachable)
            .SelectMany(record => record.References)
            .Where(reference => reference.Relation.Equals("archetype-class-table", StringComparison.OrdinalIgnoreCase))
            .Select(reference => reference.TargetKey)
            .ToHashSet(DataKeyComparer.Instance);
        var sources = graph.Records.Where(record => record.Kind == RecordKind.ClassTable && keys.Contains(record.Key))
            .OrderBy(record => record.Key, DataKeyComparer.Instance)
            .ToArray();
        return sources.Length > 0
            ? sources
            : graph.Records.Where(record => record.Kind == RecordKind.ClassTable)
                .OrderBy(record => record.Key, DataKeyComparer.Instance).ToArray();
    }

    private static double[]? ReadNamedNumericTable(PackageRecord source, string tableName)
    {
        if (!source.TryGetProperty("named_tables", out var namedTables) ||
            namedTables.FindObjectProperty(tableName) is not { Kind: DataValueKind.List } table)
            return null;
        var values = table.Items.Select(Number).ToArray();
        return values.All(double.IsFinite) ? values : null;
    }

    private static RuntimeParameterBlock CompileExemplar(StagedProviderGraph graph)
    {
        var source = FindCalculation(graph, "enhancement_exemplar_scaling");
        var block = Block("enhancement-exemplar-scaling", RuntimeParameterCategory.EnhancementExemplarScaling, Source(source),
            "Exemplar scaling imported from Omni.");
        if (source is null) return block;
        AddObjectListTable(block, source, "combat_levels", ["level", "limit", "weight", "pre_clamp", "post_clamp"]);
        block.Complete = block.Tables.Count == 1;
        return block;
    }

    private static RuntimeParameterBlock CompileEnhancementGrades(StagedProviderGraph graph)
    {
        var sources = graph.Records.Where(record => record.Kind == RecordKind.Enhancement).ToArray();
        var block = Block("enhancement-grades", RuntimeParameterCategory.EnhancementGrades, sources,
            "Enhancement grade identifiers imported from retained Omni enhancements.");
        var available = sources
            .Where(record => PropertyString(record, "enhancement_family").Equals("Classic", StringComparison.OrdinalIgnoreCase))
            .Select(record => PropertyString(record, "enhancement_type"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var values = new[] { "TO", "DO", "SO" }.Where(available.Contains).ToList();
        if (values.Count > 0) block.Text.Add(new RuntimeTextParameter { Name = "grades", Values = values });
        block.Complete = values.SequenceEqual(["TO", "DO", "SO"]);
        return block;
    }

    private static RuntimeParameterBlock CompileEnhancementSpecialTypes(StagedProviderGraph graph)
    {
        var sources = graph.Records.Where(record => record.Kind == RecordKind.Enhancement).ToArray();
        var block = Block("enhancement-special-types", RuntimeParameterCategory.EnhancementSpecialTypes, sources,
            "Special-origin enhancement type identifiers imported from retained Omni enhancements.");
        var available = sources
            .Where(record => PropertyString(record, "enhancement_family").Equals("Special", StringComparison.OrdinalIgnoreCase))
            .Select(record => PropertyString(record, "enhancement_type"))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var knownOrder = new[] { "Hamidon", "Hydra", "Titan", "DSync", "Synthetic", "Yin" };
        var values = knownOrder.Where(available.Contains)
            .Concat(available.Where(value => !knownOrder.Contains(value, StringComparer.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase))
            .ToList();
        if (values.Count > 0) block.Text.Add(new RuntimeTextParameter { Name = "special_types", Values = values });
        block.Complete = values.Count > 0;
        return block;
    }

    private static RuntimeParameterBlock CompileSetTaxonomy(StagedProviderGraph graph)
    {
        var sources = graph.Records.Where(record => record.Kind == RecordKind.EnhancementSet).ToArray();
        var block = Block("enhancement-set-taxonomy", RuntimeParameterCategory.EnhancementSetTaxonomy, sources,
            "Enhancement-set slotting categories imported from retained Omni enhancement sets.");
        var values = sources
            .Select(record => PropertyString(record, "group_name"))
            .Concat(sources.SelectMany(record =>
                record.TryGetProperty("conversion_groups", out var groups)
                    ? groups.EnumerateStrings()
                        .Where(value => value.StartsWith("Category:", StringComparison.OrdinalIgnoreCase))
                        .Select(value => value[(value.IndexOf(':') + 1)..].Trim())
                    : []))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (values.Count > 0) block.Text.Add(new RuntimeTextParameter { Name = "set_types", Values = values });
        block.Complete = values.Count > 0;
        return block;
    }

    private static RuntimeParameterBlock CompileOrigins(StagedProviderGraph graph)
    {
        var sources = graph.Records.Where(record => record.Kind == RecordKind.Origin).ToArray();
        var block = Block("origins", RuntimeParameterCategory.Origins, sources,
            "Origins derived from provider Omni SO/DO enhancement catalogs.");
        var values = sources.Select(record => record.InternalName).Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (values.Count > 0) block.Text.Add(new RuntimeTextParameter { Name = "origins", Values = values });
        block.Complete = values.Count > 0;
        return block;
    }

    private static RuntimeParameterBlock CompileIncarnateBranches(StagedProviderGraph graph, ProviderCatalog catalog)
    {
        var sources = graph.Records.Where(record => record.Kind == RecordKind.Powerset)
            .Where(record => DataKey.Parse(record.Key).Identity.StartsWith("Incarnate.", StringComparison.OrdinalIgnoreCase)).ToArray();
        var block = Block("incarnate-branches", RuntimeParameterCategory.IncarnateBranches, sources,
            "Incarnate availability is declared by the provider planner catalog, not inferred from surviving projections.");
        var values = catalog.IncarnateBranches.Enabled
            .Select(branch => DataKey.Parse(branch.PowersetKey).Identity.Split('.', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length >= 2)
            .Select(parts => parts[1])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (values.Count > 0) block.Text.Add(new RuntimeTextParameter { Name = "enabled", Values = values });
        block.Integers.AddRange([
            new RuntimeIntegerParameter { Name = "no_shifts_max_enemy_relative_level", Value = 5 },
            new RuntimeIntegerParameter { Name = "alpha_eligible_max_enemy_relative_level", Value = 5 },
            new RuntimeIntegerParameter { Name = "incarnate_max_enemy_relative_level", Value = 7 }
        ]);
        block.Complete = values.Count > 0 && catalog.IncarnateBranches.Enabled.All(branch => graph.Contains(branch.PowersetKey));
        // Catalogs can live in any reviewed workspace. Record their logical
        // filename, not the builder machine's path; SourceHash names the bytes.
        block.Provenance.SourcePath = Path.GetFileName(catalog.SourcePath);
        block.Provenance.SourceHash = catalog.Digest;
        block.Provenance.SourceField = "incarnate_branches.enabled; shared static encounter ceilings";
        block.Provenance.Reason = "Enabled Incarnate branches come from the provider catalog; static encounter ceilings default to +5/+5/+7 and may be replaced by an evidence-backed provider runtime fact.";
        return block;
    }

    private static RuntimeParameterBlock Missing(string id, RuntimeParameterCategory category) => new()
    {
        Id = id,
        Category = category,
        Complete = false,
        Provenance = new PackageProvenance
        {
            SourcePath = "provider-facts",
            Reason = "No verified Omni field or provider fact is currently available."
        }
    };

    private static RuntimeParameterBlock Block(
        string id,
        RuntimeParameterCategory category,
        IEnumerable<PackageRecord> sources,
        string reason)
    {
        var sourceArray = sources.OrderBy(source => source.SourcePath, StringComparer.Ordinal).ThenBy(source => source.Key, DataKeyComparer.Instance).ToArray();
        return new RuntimeParameterBlock
        {
            Id = id,
            Category = category,
            Provenance = new PackageProvenance
            {
                SourcePath = sourceArray.Length == 1 ? sourceArray[0].SourcePath : $"omni://{id}",
                SourceHash = CompositeHash(sourceArray),
                Reason = reason
            }
        };
    }

    private static IEnumerable<PackageRecord> Source(PackageRecord? record) => record is null ? [] : [record];

    private static PackageRecord? FindCalculation(StagedProviderGraph graph, string identity) => graph.Records.FirstOrDefault(record =>
        record.Kind == RecordKind.CalculationRule && DataKey.Parse(record.Key).Identity.Equals(identity, StringComparison.OrdinalIgnoreCase));

    private static void AddObjectListTable(RuntimeParameterBlock block, PackageRecord source, string propertyName, IReadOnlyList<string> columns)
    {
        if (!source.TryGetProperty(propertyName, out var list) || list.Kind != DataValueKind.List) return;
        var values = new List<double>();
        foreach (var row in list.Items)
        foreach (var column in columns)
            values.Add(Number(row.FindObjectProperty(column)));
        if (values.Count == 0) return;
        block.Tables.Add(new RuntimeNumericTable { Name = propertyName, Rows = list.Items.Count, Columns = columns.Count, Values = values });
        block.Text.Add(new RuntimeTextParameter { Name = $"{propertyName}_columns", Values = columns.ToList() });
    }

    private static List<string> DistinctStrings(IEnumerable<PackageRecord> records, string propertyName) => records
        .Select(record => record.TryGetProperty(propertyName, out var value) ? value.StringOrEmpty() : string.Empty)
        .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase)
        .Order(StringComparer.OrdinalIgnoreCase).ToList();

    private static string PropertyString(PackageRecord record, string propertyName) =>
        record.TryGetProperty(propertyName, out var value) ? value.StringOrEmpty() : string.Empty;

    private static List<double> ReadNumberList(DataValue value) => value.Kind == DataValueKind.List
        ? value.Items.Where(item => item.Kind is DataValueKind.Integer or DataValueKind.Number).Select(Number).ToList()
        : [];

    private static double Number(DataValue? value) => value?.Kind switch
    {
        DataValueKind.Integer => value.IntegerValue,
        DataValueKind.Number => value.NumberValue,
        _ => double.NaN
    };

    private static string CompositeHash(IEnumerable<PackageRecord> sources)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var source in sources)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(source.Key));
            hash.AppendData([0]);
            hash.AppendData(Encoding.UTF8.GetBytes(source.SourceHash));
            hash.AppendData([0]);
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
