using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.PlannerRulesets;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Omni;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace MidsReborn.DatabaseBuilder.Core.DomainCompilation;

internal static class ProviderEffectMapper
{
    public static Enums.ePowerType MapPowerType(string type)
    {
        var normalized = (type ?? string.Empty)
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("(", string.Empty, StringComparison.Ordinal)
            .Replace(")", string.Empty, StringComparison.Ordinal)
            .Trim()
            .ToLowerInvariant();
        return normalized switch
        {
            "auto" => Enums.ePowerType.Auto_,
            "toggle" => Enums.ePowerType.Toggle,
            "boost" => Enums.ePowerType.Boost,
            "inspiration" => Enums.ePowerType.Inspiration,
            "globalboost" or "globalenhancement" => Enums.ePowerType.GlobalBoost,
            _ => Enums.ePowerType.Click
        };
    }

    private const string BoostModAllowedTagPrefix = "BoostModAllowed:";
    private const string PowerBoostATag = "PowerBoostA";
    private const string PowerBoostBTag = "PowerBoostB";

    private enum TemplateSemantic
    {
        None,
        VectorDefense,
        VectorResistance
    }

    private enum PowerSemanticSourceKind
    {
        StandardPower,
        Boost,
        GlobalBoost,
        SetBonus
    }

    private enum ModifierTableFamily
    {
        BuffDamage,
        BuffDefense,
        BuffResistance,
        BoostSchedule,
        Ones,
        Other
    }

    private enum BoostEffectRole
    {
        None,
        EnhancementSchedule,
        HelperCarrier
    }

    private enum ChanceModScope
    {
        Global,
        PowerLocal
    }

    private readonly record struct MappedEffectSemantic(
        Enums.eEffectType EffectType,
        Enums.eEffectType ETModifies,
        Enums.eMez MezType,
        PowerSemanticSourceKind SourceKind,
        ModifierTableFamily TableFamily,
        BoostEffectRole BoostRole)
    {
        public static readonly MappedEffectSemantic None = new(
            Enums.eEffectType.None,
            Enums.eEffectType.None,
            Enums.eMez.None,
            PowerSemanticSourceKind.StandardPower,
            ModifierTableFamily.Other,
            BoostEffectRole.None);
    }

    public static Effect CreatePowerRedirectEffect(string sourcePowerFullName, OmniRedirectDefinition redirect)
    {
        var effect = new Effect
        {
            PowerFullName = sourcePowerFullName,
            EffectType = Enums.eEffectType.PowerRedirect,
            EffectClass = Enums.eEffectClass.Primary,
            BaseProbability = 1f,
            Override = redirect.Name,
            AdvancedConditions = OmniExpressionConverter.ToConditionSet(
                AdvancedConditionEvaluationMode.ReportOnly,
                sourcePowerFullName,
                redirect.Requires),
            OmniSource = $"{sourcePowerFullName}:redirect:{redirect.Name}"
        };

        return effect;
    }

    public static IEnumerable<Effect> FlattenEffects(
        OmniPowerDefinition power,
        ProviderCompilationDiagnostics? applyResult = null,
        IDatabase? database = null)
    {
        return FlattenEffectGroups(power, power.Effects, "effect", applyResult, database);
    }

    public static IEnumerable<Effect> FlattenEffectGroups(
        OmniPowerDefinition power,
        IReadOnlyList<OmniEffectDefinition> effectGroups,
        string sourcePrefix,
        ProviderCompilationDiagnostics? applyResult = null,
        IDatabase? database = null)
    {
        var uniqueId = 1;
        var focusFirePetPower = sourcePrefix == "effect" &&
                                MercenaryFocusFireSource.IsGuardedPetPower(power);
        for (var effectIndex = 0; effectIndex < effectGroups.Count; effectIndex++)
        {
            foreach (var flattened in FlattenEffect(
                         power,
                         effectGroups[effectIndex],
                         ref uniqueId,
                         applyResult,
                         [],
                         [],
                         $"{sourcePrefix}[{effectIndex}]",
                         inheritedIsPvp: null,
                         inheritedGroupChance: 1f,
                         database: database,
                         focusFirePetPower: focusFirePetPower))
            {
                yield return flattened;
            }
        }
    }

    private static IEnumerable<Effect> FlattenEffect(
        OmniPowerDefinition power,
        OmniEffectDefinition source,
        ref int uniqueId,
        ProviderCompilationDiagnostics? applyResult,
        IReadOnlyCollection<string> inheritedTags,
        IReadOnlyCollection<string> inheritedRequiresExpressions,
        string sourcePath,
        string? inheritedIsPvp,
        float inheritedGroupChance,
        IDatabase? database,
        bool focusFirePetPower)
    {
        var effects = new List<Effect>();
        var effectTags = MergeTags(inheritedTags, source.Tags, source.Flags).ToArray();
        var requiresExpressions = MergeRequiresExpressions(inheritedRequiresExpressions, source.RequiresExpression).ToArray();
        var combinedSourceRequires = JoinRequiresExpressions(requiresExpressions);
        var effectiveIsPvp = ResolveEffectiveIsPvp(inheritedIsPvp, source.IsPvp);
        var cumulativeGroupChance = Math.Clamp(inheritedGroupChance * source.Chance, 0f, 1f);
        if (effectTags.Length > 0)
        {
            applyResult?.AddLimited(applyResult.EffectGroupTagDetails,
                $"{power.FullName}: {string.Join(", ", effectTags)}");
            if (applyResult != null)
            {
                applyResult.EffectGroupTagsPreserved += effectTags.Length;
            }
        }

        for (var templateIndex = 0; templateIndex < source.Templates.Count; templateIndex++)
        {
            var template = source.Templates[templateIndex];
            if (string.IsNullOrWhiteSpace(template.Type))
            {
                applyResult?.AddLimited(applyResult.UnknownEffectMappingDetails, $"{power.FullName} template has no type.");
                if (applyResult != null)
                {
                    applyResult.UnknownEffectMappings++;
                }
            }

            var attribs = template.Attribs.Count == 0 ? [string.Empty] : template.Attribs;
            var templateSemantic = ClassifyTemplateSemantic(power, source, template, effectTags);
            if (applyResult != null && templateSemantic != TemplateSemantic.None)
            {
                switch (templateSemantic)
                {
                    case TemplateSemantic.VectorDefense:
                        applyResult.VectorDefenseTemplateOverrides++;
                        break;
                    case TemplateSemantic.VectorResistance:
                        applyResult.VectorResistanceTemplateOverrides++;
                        break;
                }

                applyResult.AddLimited(
                    applyResult.VectorTemplateSemanticOverrideDetails,
                    $"{power.FullName}: template semantic {DescribeTemplateSemantic(templateSemantic)} over attribs [{string.Join(", ", attribs.Where(static value => !string.IsNullOrWhiteSpace(value)))}] (tags=[{string.Join(", ", effectTags)}], aspect='{template.Aspect}', table='{template.Table}').");
            }

            for (var attribIndex = 0; attribIndex < attribs.Count; attribIndex++)
            {
                var attrib = attribs[attribIndex];
                var normalizedAttrib = Normalize(attrib);
                var mappedSemantic = MapEffectSemantic(power, source, template, attrib, effectTags, templateSemantic);
                var mappedType = mappedSemantic.EffectType;
                if (mappedType == Enums.eEffectType.None &&
                    IsKnownUnsupportedEffectAttrib(power, source, template, normalizedAttrib, template.Type, effectTags))
                {
                    applyResult?.AddLimited(
                        applyResult.KnownUnsupportedEffectMappingDetails,
                        $"{power.FullName} template type '{template.Type}' attrib '{attrib}' is a known unsupported stateful/scalar attrib and was preserved without coercion.");
                    if (applyResult != null)
                    {
                        applyResult.KnownUnsupportedEffectMappings++;
                    }
                }
                else if (mappedType == Enums.eEffectType.None && !string.IsNullOrWhiteSpace(template.Type))
                {
                    applyResult?.AddLimited(applyResult.UnknownEffectMappingDetails,
                        $"{power.FullName} template type '{template.Type}' attrib '{attrib}' did not map to a Mids effect type.");
                    if (applyResult != null)
                    {
                        applyResult.UnknownEffectMappings++;
                    }
                }

                if (string.IsNullOrWhiteSpace(attrib) && mappedType == Enums.eEffectType.None)
                {
                    applyResult?.AddLimited(applyResult.UnknownAttribMappingDetails, $"{power.FullName} has blank attrib.");
                    if (applyResult != null)
                    {
                        applyResult.UnknownAttribMappings++;
                    }
                }

                var modifierTable = string.IsNullOrWhiteSpace(template.Table)
                    ? "Melee_Ones"
                    : DatabaseAPI.NormalizeModifierTableName(template.Table);
                var conditionExpressions = requiresExpressions
                    .Concat(string.IsNullOrWhiteSpace(template.JitRequires) ? [] : [template.JitRequires])
                    .ToArray();
                var pvMode = MapPvMode(mappedType, effectiveIsPvp, template, out var pvModeSource);
                var stackPolicy = ImportedStackPolicyNormalizer.FromTemplate(template);
                foreach (var rawEvent in stackPolicy.SuppressEvents.Where(raw => !ImportedStackPolicyNormalizer.TryMapSuppressionEvent(raw, out _)))
                {
                    applyResult?.AddLimited(applyResult.UnknownEffectMappingDetails,
                        $"{power.FullName}: unsupported suppression event '{rawEvent}'; retained without guessing.");
                }
                var effect = new Effect
                {
                    PowerFullName = power.FullName,
                    UniqueID = uniqueId++,
                    EffectClass = Enums.eEffectClass.Primary,
                    EffectType = mappedType,
                    DamageType = MapDamageType(attrib, template.Table),
                    MezType = mappedSemantic.MezType != Enums.eMez.None
                        ? mappedSemantic.MezType
                        : MapMezType(attrib, template.Type),
                    ETModifies = mappedSemantic.ETModifies,
                    ToWho = MapToWho(power, template.Target, conditionExpressions),
                    IncludesOwnedPets = Normalize(template.Target).Equals("selfandpets", StringComparison.OrdinalIgnoreCase),
                    Stacking = ImportedStackPolicyNormalizer.ToCompatibilityStacking(stackPolicy),
                    StackPolicy = stackPolicy,
                    Suppression = ImportedStackPolicyNormalizer.GetSuppressionFlags(stackPolicy.SuppressEvents),
                    NearGround = template.Flags.Any(flag => Normalize(flag.Split('(')[0]) == "nearground"),
                    AttribType = focusFirePetPower &&
                                 requiresExpressions.Contains(MercenaryFocusFireSource.GroupRequirement) &&
                                 string.Equals(template.MagnitudeExpression,
                                     MercenaryFocusFireSource.DamageExpression, StringComparison.Ordinal)
                        ? Enums.eAttribType.Magnitude
                        : MapAttribType(attrib, template, mappedType),
                    Aspect = MapAspect(template.Aspect),
                    PvMode = pvMode,
                    Scale = focusFirePetPower &&
                            requiresExpressions.Contains(MercenaryFocusFireSource.GroupRequirement) &&
                            string.Equals(template.MagnitudeExpression,
                                MercenaryFocusFireSource.DamageExpression, StringComparison.Ordinal)
                        ? template.Scale * MercenaryFocusFirePlanner.DamageMultiplier
                        : template.Scale,
                    nMagnitude = template.Magnitude,
                    nDuration = template.Duration,
                    Ticks = ResolveInitialTicks(template),
                    ApplicationPeriodSeconds = float.IsFinite(template.ApplicationPeriod)
                        ? Math.Max(0f, template.ApplicationPeriod)
                        : 0f,
                    CancelOnMiss = template.Flags.Any(flag =>
                        Normalize(flag.Split('(')[0]) == "cancelonmiss"),
                    DelayedTime = source.Delay,
                    // Omni exports model effect-group chance and template tick chance separately.
                    // Some proc carriers intentionally author a 0 base chance and rely on
                    // GlobalChanceMod/PowerChanceMod to raise matching tagged payloads.
                    BaseProbability = ResolveBaseProbability(cumulativeGroupChance, template),
                    ProcsPerMinute = source.Ppm,
                    ModifierTable = modifierTable,
                    GrantBoosted = IsGrantBoostedTemplate(template.Type, attrib),
                    EffectId = effectTags.FirstOrDefault() ?? "Ones",
                    EffectTags = effectTags.ToList(),
                    OmniSource = $"{power.FullName}:{sourcePath}:template[{templateIndex}]:attrib[{attribIndex}]={attrib}",
                    AdvancedConditions = focusFirePetPower
                        ? MercenaryFocusFireSource.ToConditions(
                            power.FullName,
                            conditionExpressions,
                            MercenaryFocusFireSource.IsFallback(effectTags))
                        : OmniExpressionConverter.ToConditionSet(
                            AdvancedConditionEvaluationMode.ReportOnly,
                            power.FullName,
                            conditionExpressions)
                };
                ApplyPlannerMetadataTags(effect, power, effectTags, template);
                ApplyCombatModFlags(effect, template);
                TrackPvTargetAudit(power, combinedSourceRequires, template, effect, pvModeSource, applyResult);
                if (!DatabaseAPI.ModifierTableExists(effect.ModifierTable, database))
                {
                    applyResult?.AddLimited(applyResult.UnknownAttribMappingDetails,
                        $"{power.FullName} modifier table '{effect.ModifierTable}' did not resolve.");
                    applyResult?.AddLimited(applyResult.MissingModifierTableReferenceDetails,
                        $"{power.FullName}: modifier table '{effect.ModifierTable}' was not found in canonical class tables.");
                    if (applyResult != null)
                    {
                        applyResult.UnknownAttribMappings++;
                        applyResult.MissingModifierTableReferences++;
                    }
                }

                if (IsKnownHiddenStatefulEffect(effect))
                {
                    applyResult?.AddLimited(
                        applyResult.KnownHiddenStatefulEffectMappingDetails,
                        $"{power.FullName} template type '{template.Type}' attrib '{attrib}' mapped to hidden stateful effect {DescribeStatefulEffect(effect)}.");
                    if (applyResult != null)
                    {
                        applyResult.KnownHiddenStatefulEffectMappings++;
                    }
                }

                ApplySupportedExpressions(effect, template,
                    ignoreMagnitude: focusFirePetPower &&
                                     requiresExpressions.Contains(MercenaryFocusFireSource.GroupRequirement) &&
                                     string.Equals(template.MagnitudeExpression,
                                         MercenaryFocusFireSource.DamageExpression, StringComparison.Ordinal));
                ApplyModePayload(effect, template, applyResult);
                ApplyParams(effect, template, power.FullName, applyResult);

                if (IsZeroValueTagCarrier(effect))
                {
                    applyResult?.AddLimited(applyResult.ZeroValueTagCarrierDetails,
                        $"{power.FullName}: suppressed {effect.EffectType} tag carrier [{string.Join(", ", GetEffectTagValues(effect))}]");
                    if (applyResult != null)
                    {
                        applyResult.ZeroValueTagCarrierEffectsSuppressed++;
                    }

                    continue;
                }

                if (effect.EffectType == Enums.eEffectType.GlobalChanceMod)
                {
                    var chanceModScope = GetChanceModScope(template);
                    effect.OmniSource = ChanceModifierSupport.ApplyChanceModScope(
                        effect.OmniSource,
                        chanceModScope == ChanceModScope.PowerLocal);
                    var filterTags = GetEffectFilterTags(template).ToArray();
                    if (filterTags.Length > 0)
                    {
                        foreach (var filterTag in filterTags)
                        {
                            var gcmEffect = (Effect)effect.Clone();
                            gcmEffect.UniqueID = uniqueId++;
                            gcmEffect.Reward = filterTag;
                            effects.Add(gcmEffect);
                            TrackChanceModMapping(applyResult, power.FullName, chanceModScope, filterTag);
                            applyResult?.AddLimited(applyResult.TemplateFilterTagDetails,
                                $"{power.FullName}: {DescribeChanceModScope(chanceModScope)} chance mod filters {filterTag}");
                            if (applyResult != null)
                            {
                                applyResult.TemplateFilterTagsMapped++;
                            }
                        }

                        continue;
                    }

                    TrackChanceModMapping(applyResult, power.FullName, chanceModScope, string.Empty);
                }

                effects.Add(effect);
            }
        }

        for (var childIndex = 0; childIndex < source.ChildEffects.Count; childIndex++)
        {
            foreach (var flattened in FlattenEffect(
                         power,
                         source.ChildEffects[childIndex],
                         ref uniqueId,
                         applyResult,
                         effectTags,
                         requiresExpressions,
                         $"{sourcePath}:child[{childIndex}]",
                         effectiveIsPvp,
                         cumulativeGroupChance,
                         database,
                         focusFirePetPower))
            {
                effects.Add(flattened);
            }
        }

        return effects;
    }

    private static float ResolveBaseProbability(float cumulativeGroupChance, OmniEffectTemplate template)
    {
        return Math.Clamp(cumulativeGroupChance * template.TickChance, 0f, 1f);
    }

    private static int ResolveInitialTicks(OmniEffectTemplate template)
    {
        var period = template.ApplicationPeriod;
        var duration = template.Duration;
        return period > 0f && duration > 0f
            ? (int)(1 + Math.Floor(duration / (double)period))
            : 0;
    }

    private static bool IsZeroValueTagCarrier(Effect effect)
    {
        if (effect.EffectType is Enums.eEffectType.SetMode or
            Enums.eEffectType.UnsetMode or
            Enums.eEffectType.GrantPower or
            Enums.eEffectType.ExecutePower or
            Enums.eEffectType.PowerRedirect or
            Enums.eEffectType.EntCreate or
            Enums.eEffectType.Null or
            Enums.eEffectType.GlobalChanceMod)
        {
            return false;
        }

        if (effect.EffectType != Enums.eEffectType.DamageBuff)
        {
            return false;
        }

        if (effect.AttribType == Enums.eAttribType.Expression &&
            (!string.IsNullOrWhiteSpace(effect.Expressions.Magnitude) ||
             !string.IsNullOrWhiteSpace(effect.Expressions.Duration)))
        {
            return false;
        }

        if (Math.Abs(effect.Scale) > 0.0001f || Math.Abs(effect.nMagnitude) > 0.0001f || effect.nDuration > 0)
        {
            return false;
        }

        return GetEffectTagValues(effect).Any(tag => !tag.Equals("Ones", StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<string> GetEffectTagValues(Effect effect)
    {
        if (!string.IsNullOrWhiteSpace(effect.EffectId))
        {
            yield return effect.EffectId;
        }

        foreach (var tag in effect.EffectTags.Where(tag => !string.IsNullOrWhiteSpace(tag)))
        {
            yield return tag;
        }
    }

    private static void ApplySupportedExpressions(
        Effect effect, OmniEffectTemplate template, bool ignoreMagnitude = false)
    {
        // Import only expressions that the planner can evaluate through the shared
        // Mids expression pipeline. Runtime-only server expressions still fall back
        // to the imported numeric values above.
        var durationCompatible = Expressions.CanEvaluatePlannerExpression(template.DurationExpression);
        var magnitudeCompatible = !ignoreMagnitude &&
                                  Expressions.CanEvaluatePlannerExpression(template.MagnitudeExpression);
        if (!string.IsNullOrWhiteSpace(template.PlannerProbabilityExpression))
        {
            effect.Expressions.Probability = template.PlannerProbabilityExpression;
            effect.BaseProbability = 0f;
        }
        if (!magnitudeCompatible &&
            template.MagnitudeExpression.Contains("distance", StringComparison.OrdinalIgnoreCase))
        {
            // The owning package may authorize this exact source template to use
            // a build-owned distance input. Preserve the source expression here;
            // ordinary unbound effects keep their imported numeric fallback.
            effect.Expressions.Magnitude = template.MagnitudeExpression;
        }
        if (!durationCompatible && !magnitudeCompatible)
        {
            return;
        }

        if (durationCompatible)
        {
            effect.AttribType = Enums.eAttribType.Expression;
            effect.Expressions.Duration = template.DurationExpression;
        }

        if (magnitudeCompatible)
        {
            effect.AttribType = Enums.eAttribType.Expression;
            effect.Expressions.Magnitude = template.MagnitudeExpression;
        }
    }

    private static void ApplyParams(
        Effect effect,
        OmniEffectTemplate template,
        string powerFullName,
        ProviderCompilationDiagnostics? applyResult)
    {
        if (template.Params == null)
        {
            return;
        }

        var type = template.Params.Value<string>("type") ?? string.Empty;
        switch (type.ToLowerInvariant())
        {
            case "entcreate":
                effect.EffectType = Enums.eEffectType.EntCreate;
                effect.Summon = template.Params.Value<string>("entity_def") ?? string.Empty;
                // Named emitters have no entity_def. Keep their authored power
                // references so the planner can evaluate an owner's aura.
                if (string.IsNullOrWhiteSpace(effect.Summon))
                    effect.NamedEmitterPowerNames = template.Params["power_names"]?
                        .Values<string>()
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Select(name => name!)
                        .ToArray() ?? [];
                break;
            case "grantpower":
            case "grantboostedpower":
                effect.EffectType = Enums.eEffectType.GrantPower;
                effect.GrantBoosted |= type.Equals("grantboostedpower", StringComparison.OrdinalIgnoreCase);
                effect.Summon = GetPowerParam(template.Params);
                break;
            case "power" when effect.EffectType == Enums.eEffectType.RevokePower:
                var powerName = GetPowerParam(template.Params);
                effect.RevokedPower = powerName;
                effect.Override = powerName;
                break;
            case "power" when effect.EffectType is Enums.eEffectType.GrantPower or Enums.eEffectType.ExecutePower:
                effect.Summon = GetPowerParam(template.Params);
                break;
            case "effectfilter":
                TrackUnsupportedEffectFilterParams(powerFullName, template.Params, applyResult);
                break;
        }
    }

    private static string GetPowerParam(JToken parameters)
    {
        return parameters["power_names"]?.Values<string>().FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ??
               parameters.Value<string>("power") ??
               parameters.Value<string>("power_name") ??
               parameters.Value<string>("power_full_name") ??
               string.Empty;
    }

    private static bool IsGrantBoostedTemplate(string type, string attrib)
    {
        return Normalize(type) == "grantboostedpower" || Normalize(attrib) == "grantboostedpower";
    }

    private static IEnumerable<string> MergeTags(params IEnumerable<string>?[] tagSets)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tagSet in tagSets)
        {
            foreach (var tag in tagSet ?? [])
            {
                var trimmed = tag.Trim();
                if (!string.IsNullOrWhiteSpace(trimmed) && seen.Add(trimmed))
                {
                    yield return trimmed;
                }
            }
        }
    }

    private static ChanceModScope GetChanceModScope(OmniEffectTemplate template)
    {
        return IsPowerLocalChanceModTemplate(template)
            ? ChanceModScope.PowerLocal
            : ChanceModScope.Global;
    }

    private static bool IsPowerLocalChanceModTemplate(OmniEffectTemplate template)
    {
        return template.Attribs.Any(attrib =>
                   attrib.Equals("Power_Chance_Mod", StringComparison.OrdinalIgnoreCase) ||
                   attrib.Equals("PowerChanceMod", StringComparison.OrdinalIgnoreCase)) ||
               template.Type.Equals("Power_Chance_Mod", StringComparison.OrdinalIgnoreCase) ||
               template.Type.Equals("PowerChanceMod", StringComparison.OrdinalIgnoreCase);
    }

    private static void TrackChanceModMapping(
        ProviderCompilationDiagnostics? applyResult,
        string powerFullName,
        ChanceModScope scope,
        string reward)
    {
        if (applyResult == null)
        {
            return;
        }

        if (scope == ChanceModScope.PowerLocal)
        {
            applyResult.PowerLocalChanceModsMapped++;
        }
        else
        {
            applyResult.GlobalChanceModsMapped++;
        }

        applyResult.AddLimited(
            applyResult.ChanceModMappingDetails,
            $"{powerFullName}: mapped {DescribeChanceModScope(scope)} chance mod reward '{(string.IsNullOrWhiteSpace(reward) ? "*" : reward)}'.");
    }

    private static string DescribeChanceModScope(ChanceModScope scope)
    {
        return scope == ChanceModScope.PowerLocal ? "power-local" : "global";
    }

    private static IEnumerable<string> MergeRequiresExpressions(
        IEnumerable<string>? inheritedExpressions,
        params string?[] currentExpressions)
    {
        foreach (var expression in inheritedExpressions ?? [])
        {
            if (!string.IsNullOrWhiteSpace(expression))
            {
                yield return expression.Trim();
            }
        }

        foreach (var expression in currentExpressions)
        {
            if (!string.IsNullOrWhiteSpace(expression))
            {
                yield return expression.Trim();
            }
        }
    }

    private static string JoinRequiresExpressions(IEnumerable<string> expressions)
    {
        return string.Join(" && ", expressions.Where(static expression => !string.IsNullOrWhiteSpace(expression)));
    }

    private static IEnumerable<string> GetEffectFilterTags(OmniEffectTemplate template)
    {
        if (template.Params != null &&
            string.Equals(template.Params.Value<string>("type"), "EffectFilter", StringComparison.OrdinalIgnoreCase))
        {
            var paramTags = ReadStringArray(template.Params["tags"]).ToArray();
            if (paramTags.Length > 0)
            {
                return paramTags;
            }
        }

        return MergeTags(template.Tags);
    }

    private static IEnumerable<string> ReadStringArray(Newtonsoft.Json.Linq.JToken? token)
    {
        if (token == null)
        {
            yield break;
        }

        if (token.Type == Newtonsoft.Json.Linq.JTokenType.Array)
        {
            foreach (var value in token.Values<string>())
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    yield return value.Trim();
                }
            }

            yield break;
        }

        var scalar = token.Type == Newtonsoft.Json.Linq.JTokenType.String
            ? token.ToString()
            : string.Empty;
        if (!string.IsNullOrWhiteSpace(scalar))
        {
            yield return scalar.Trim();
        }
    }

    private static bool HasMeaningfulEffectFilterToken(Newtonsoft.Json.Linq.JToken? token)
    {
        return ReadStringArray(token).Any();
    }

    private static void TrackUnsupportedEffectFilterParams(
        string powerFullName,
        Newtonsoft.Json.Linq.JObject parameters,
        ProviderCompilationDiagnostics? applyResult)
    {
        if (applyResult == null)
        {
            return;
        }

        var unsupportedKeys = new[]
        {
            "power_names",
            "power_name",
            "powers",
            "powerset_names",
            "powersets",
            "category_names",
            "categories"
        };
        var present = unsupportedKeys
            .Where(key => parameters.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out var token) &&
                          token is { Type: not Newtonsoft.Json.Linq.JTokenType.Null } &&
                          HasMeaningfulEffectFilterToken(token))
            .ToArray();
        if (present.Length == 0)
        {
            return;
        }

        applyResult.UnsupportedEffectFilters++;
        applyResult.AddLimited(applyResult.UnsupportedEffectFilterDetails,
            $"{powerFullName}: EffectFilter has report-only filters {string.Join(", ", present)}");
    }

    private static void ApplyModePayload(Effect effect, OmniEffectTemplate template, ProviderCompilationDiagnostics? applyResult)
    {
        if (effect.EffectType is not (Enums.eEffectType.SetMode or Enums.eEffectType.UnsetMode))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(template.ModeName))
        {
            effect.ModeName = OmniModeMapper.Normalize(template.ModeName);
            if (OmniModeMapper.TryFromModeName(effect.ModeName, out var resolvedModeId, out var resolvedFlag))
            {
                effect.ModeId = resolvedModeId;
                effect.ModeFlag = resolvedFlag;
            }
            else if (OmniModeMapper.TryToFlag(effect.ModeName, out var flag))
            {
                effect.ModeFlag = flag;
            }

            return;
        }

        var modeId = (int)MathF.Round(template.Magnitude);
        effect.ModeId = modeId;
        if (OmniModeMapper.TryFromModeId(modeId, out var mappedName, out var mappedFlag))
        {
            effect.ModeName = mappedName;
            effect.ModeFlag = mappedFlag;
            return;
        }

        effect.ModeName = $"Mode {modeId}";
        applyResult?.AddLimited(applyResult.UnknownModeDetails,
            $"{effect.PowerFullName}: {effect.EffectType} mode id {modeId} was preserved without a known Mids flag.");
        if (applyResult != null)
        {
            applyResult.UnknownModesPreserved++;
        }
    }

    private static Enums.eAspect MapAspect(string aspect)
    {
        return aspect?.Trim().ToLowerInvariant() switch
        {
            "cur" or "current" => Enums.eAspect.Cur,
            "max" or "maximum" => Enums.eAspect.Max,
            "res" or "resistance" => Enums.eAspect.Res,
            "abs" or "absolute" => Enums.eAspect.Abs,
            "str" or "strength" => Enums.eAspect.Str,
            _ => throw new InvalidDataException(
                $"Unrecognized Omni effect aspect '{aspect}'. Correct the source export before importing effects.")
        };
    }

    private static void TrackPvTargetAudit(
        OmniPowerDefinition power,
        string combinedSourceRequires,
        OmniEffectTemplate template,
        Effect effect,
        string pvModeSource,
        ProviderCompilationDiagnostics? applyResult)
    {
        if (applyResult == null)
        {
            return;
        }

        var targetsPlayer = TargetsEntity(combinedSourceRequires, "player") || TargetsEntity(template.JitRequires, "player");
        var targetsCritter = TargetsEntity(combinedSourceRequires, "critter") || TargetsEntity(template.JitRequires, "critter");

        if (pvModeSource == "modifier table")
        {
            applyResult.PvModeInferredFromTable++;
        }

        if (!IsFocusedPvTargetAuditPower(power.FullName))
        {
            return;
        }

        applyResult.PvTargetAuditEntries++;
        applyResult.AddLimited(applyResult.PvTargetGatingAuditDetails,
            $"{effect.OmniSource}: template.target='{template.Target}', targets_affected='{string.Join(", ", power.TargetsAffected)}', requires='{combinedSourceRequires}', jit='{template.JitRequires}', ToWho={effect.ToWho}, PvMode={effect.PvMode} ({pvModeSource}), conditions={FormatConditionRows(effect.AdvancedConditions)}");
    }

    private static bool IsFocusedPvTargetAuditPower(string fullName)
    {
        var normalized = Normalize(fullName);
        return normalized.Contains("enflame", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("rainofarrows", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatConditionRows(AdvancedConditionSet? conditions)
    {
        if (conditions is not { Rows.Count: > 0 })
        {
            return "none";
        }

        return string.Join("; ", conditions.Rows.Select(row =>
            $"{row.Link}:{row.Kind}:{row.Subject}{row.Operator}{row.Value}:mode={row.EvaluationMode}:unsupported={row.Unsupported}"));
    }

    private static Enums.ePvX MapPvMode(
        Enums.eEffectType mappedType,
        string effectiveIsPvp,
        OmniEffectTemplate template,
        out string inferenceSource)
    {
        switch (effectiveIsPvp)
        {
            case "pveonly":
                inferenceSource = "effect group is_pvp";
                return Enums.ePvX.PvE;

            case "pvponly":
                inferenceSource = "effect group is_pvp";
                return Enums.ePvX.PvP;

            case "either":
                inferenceSource = "effect group is_pvp";
                return Enums.ePvX.Any;
        }

        var table = Normalize(template.Table);
        if (table.Contains("pvp", StringComparison.OrdinalIgnoreCase))
        {
            inferenceSource = "modifier table";
            return Enums.ePvX.PvP;
        }

        if (table.Contains("pve", StringComparison.OrdinalIgnoreCase))
        {
            inferenceSource = "modifier table";
            return Enums.ePvX.PvE;
        }

        inferenceSource = mappedType == Enums.eEffectType.Damage
            ? "no explicit PvX split"
            : string.Empty;
        return Enums.ePvX.Any;
    }

    private static string ResolveEffectiveIsPvp(string? inheritedIsPvp, string? localIsPvp)
    {
        var inherited = Normalize(inheritedIsPvp);
        var local = Normalize(localIsPvp);

        if (string.IsNullOrWhiteSpace(inherited))
        {
            return local;
        }

        if (string.IsNullOrWhiteSpace(local) || local == "either")
        {
            return inherited;
        }

        if (inherited == "either" || inherited == local)
        {
            return local;
        }

        // Nested Omni effect groups combine through conjunction. When a parent already
        // restricts PvX scope, preserve that restriction instead of widening child rows.
        return inherited;
    }

    private static bool TargetsEntity(string expression, string entity)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return false;
        }

        var escaped = Regex.Escape(entity);
        return Regex.IsMatch(
                   expression,
                   $@"target\s*>\s*enttype\s*(?:eq|==)\s*['""]?{escaped}['""]?",
                   RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
                Regex.IsMatch(
                    expression,
                    $@"enttype\s+target\s*>\s*['""]?{escaped}['""]?\s*(?:eq|==)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static MappedEffectSemantic MapEffectSemantic(
        OmniPowerDefinition power,
        OmniEffectDefinition source,
        OmniEffectTemplate template,
        string attrib,
        IReadOnlyCollection<string> effectTags,
        TemplateSemantic templateSemantic)
    {
        var normalizedType = Normalize(template.Type);
        var normalizedAttrib = Normalize(attrib);
        var normalizedAspect = Normalize(template.Aspect);
        var normalizedTable = Normalize(template.Table);
        var normalizedTemplateTarget = Normalize(template.Target);
        var sourceKind = ClassifyPowerSemanticSourceKind(power);
        var tableFamily = ClassifyModifierTableFamily(template.Table);
        var boostRole = ClassifyBoostEffectRole(sourceKind, tableFamily);
        var isStrengthAspect = normalizedAspect is "str" or "strength";
        var isResistanceAspect = normalizedAspect is "res" or "resistance";
        var isDamageModifierTable = tableFamily == ModifierTableFamily.BuffDamage;
        var isDefenseModifierTable = tableFamily == ModifierTableFamily.BuffDefense;
        var isResistanceModifierTable = tableFamily == ModifierTableFamily.BuffResistance;
        var isActualDamageTemplate =
            normalizedAttrib.EndsWith("dmg", StringComparison.OrdinalIgnoreCase) ||
            normalizedAttrib.EndsWith("damage", StringComparison.OrdinalIgnoreCase) ||
            normalizedType == "damage" ||
            (normalizedType == "magnitude" &&
             !normalizedTemplateTarget.Contains("self", StringComparison.OrdinalIgnoreCase) &&
             isDamageModifierTable &&
             !isStrengthAspect &&
             !isResistanceAspect);

        MappedEffectSemantic Map(
            Enums.eEffectType effectType,
            Enums.eEffectType modifies = Enums.eEffectType.None,
            Enums.eMez mezType = Enums.eMez.None)
            => new(effectType, modifies, mezType, sourceKind, tableFamily, boostRole);

        if (TryMapPowerBoostCarrierEnhancementSemantic(
                power,
                source,
                template,
                effectTags,
                normalizedAttrib,
                normalizedType,
                normalizedTemplateTarget,
                sourceKind,
                tableFamily,
                boostRole,
                isStrengthAspect,
                out var earlyPowerBoostSemantic))
        {
            return earlyPowerBoostSemantic;
        }

        if (normalizedType == "powerredirect")
        {
            return Map(Enums.eEffectType.PowerRedirect);
        }

        if (normalizedType is "grantpower" or "grantboostedpower")
        {
            return Map(Enums.eEffectType.GrantPower);
        }

        if (normalizedType == "entcreate")
        {
            return Map(Enums.eEffectType.EntCreate);
        }

        if (normalizedAttrib is "grantpower" or "grantboostedpower")
        {
            return Map(Enums.eEffectType.GrantPower);
        }

        if (normalizedAttrib is "executepower")
        {
            return Map(Enums.eEffectType.ExecutePower);
        }

        if (normalizedAttrib is "createentity")
        {
            return Map(Enums.eEffectType.EntCreate);
        }

        if (normalizedAttrib is "revokepower")
        {
            return Map(Enums.eEffectType.RevokePower);
        }

        if (normalizedType is "globalchancemod" or "powerchancemod" ||
            normalizedAttrib is "globalchancemod" or "powerchancemod")
        {
            return Map(Enums.eEffectType.GlobalChanceMod);
        }

        if (normalizedAttrib is "setmode")
        {
            return Map(Enums.eEffectType.SetMode);
        }

        if (normalizedAttrib is "unsetmode")
        {
            return Map(Enums.eEffectType.UnsetMode);
        }

        if (normalizedAttrib is "setcostume")
        {
            return Map(Enums.eEffectType.SetCostume);
        }

        if (normalizedAttrib is "rechargepower")
        {
            return Map(Enums.eEffectType.RechargePower);
        }

        if (isResistanceAspect && TryMapResistanceAspectSemantic(
                power,
                source,
                template,
                effectTags,
                normalizedAttrib,
                sourceKind,
                tableFamily,
                boostRole,
                out var resistanceSemantic))
        {
            return resistanceSemantic;
        }

        // A resistance-aspect modifier is never the direct effect named by its
        // attribute. Unrepresented source attributes must remain unresolved.
        if (isResistanceAspect)
        {
            return MappedEffectSemantic.None;
        }

        if (normalizedAttrib is "healdmg" or "heal")
        {
            return Map(Enums.eEffectType.Heal);
        }

        if (TryMapGlobalBoostEnhancementSemantic(
                power,
                source,
                template,
                effectTags,
                templateSemantic,
                normalizedAttrib,
                normalizedType,
                normalizedTemplateTarget,
                sourceKind,
                tableFamily,
                boostRole,
                isStrengthAspect,
                out var enhancementSemantic))
        {
            return enhancementSemantic;
        }

        if (templateSemantic == TemplateSemantic.VectorDefense &&
            IsVectorDefenseSemanticAttrib(normalizedAttrib))
        {
            return Map(Enums.eEffectType.Defense);
        }

        if (templateSemantic == TemplateSemantic.VectorResistance &&
            IsVectorResistanceSemanticAttrib(normalizedAttrib))
        {
            return Map(Enums.eEffectType.Resistance);
        }

        if (normalizedAttrib is "null" or "canceleffects")
        {
            if (TryMapNullHelperCarrierSemantic(
                    power,
                    source,
                    template,
                    effectTags,
                    normalizedAttrib,
                    sourceKind,
                    tableFamily,
                    boostRole,
                    out var helperSemantic))
            {
                return helperSemantic;
            }

            return Map(Enums.eEffectType.Null);
        }

        if (isDefenseModifierTable)
        {
            return Map(Enums.eEffectType.Defense);
        }

        if (isResistanceModifierTable)
        {
            return Map(Enums.eEffectType.Resistance);
        }

        if (sourceKind is PowerSemanticSourceKind.Boost or PowerSemanticSourceKind.GlobalBoost &&
            boostRole == BoostEffectRole.EnhancementSchedule &&
            isStrengthAspect &&
            IsDamageVectorSelectorAttrib(normalizedAttrib))
        {
            if (IsResistanceBoostScheduleTable(normalizedTable))
            {
                return Map(Enums.eEffectType.Resistance);
            }

            if (IsDamageBoostScheduleTable(normalizedTable))
            {
                return Map(Enums.eEffectType.DamageBuff);
            }
        }

        if (IsDamageCategory(normalizedAttrib))
        {
            if (isStrengthAspect ||
                isDamageModifierTable && normalizedTemplateTarget.Contains("self", StringComparison.OrdinalIgnoreCase))
            {
                return Map(Enums.eEffectType.DamageBuff);
            }

            return isActualDamageTemplate ? Map(Enums.eEffectType.Damage) : MappedEffectSemantic.None;
        }

        if (normalizedAttrib.EndsWith("dmg", StringComparison.OrdinalIgnoreCase) ||
            normalizedAttrib.EndsWith("damage", StringComparison.OrdinalIgnoreCase))
        {
            if (isStrengthAspect)
            {
                return Map(Enums.eEffectType.DamageBuff);
            }

            return Map(Enums.eEffectType.Damage);
        }

        if (normalizedAttrib.EndsWith("defense", StringComparison.OrdinalIgnoreCase))
        {
            return Map(Enums.eEffectType.Defense);
        }

        if (normalizedAttrib.EndsWith("resistance", StringComparison.OrdinalIgnoreCase) ||
            normalizedAttrib.EndsWith("res", StringComparison.OrdinalIgnoreCase))
        {
            return Map(Enums.eEffectType.Resistance);
        }

        if (IsMezAttrib(normalizedAttrib) || normalizedType == "knock")
        {
            return Map(Enums.eEffectType.Mez);
        }

        return normalizedAttrib switch
        {
            "hitpoints" => Map(Enums.eEffectType.HitPoints),
            "absorb" => Map(Enums.eEffectType.Absorb),
            "viewattributes" => Map(Enums.eEffectType.ViewAttrib),
            "endurance" => Map(Enums.eEffectType.Endurance),
            "endurancecost" or "endurancediscount" => Map(Enums.eEffectType.EnduranceDiscount),
            "interrupttime" => Map(Enums.eEffectType.InterruptTime),
            "tohit" => Map(Enums.eEffectType.ToHit),
            "accuracy" => Map(Enums.eEffectType.Accuracy),
            "defense" => Map(Enums.eEffectType.Defense),
            "damage" => Map(Enums.eEffectType.Damage),
            "damagebuff" => Map(Enums.eEffectType.DamageBuff),
            "elusivitybase" => Map(Enums.eEffectType.Elusivity),
            "levelshift" => Map(Enums.eEffectType.LevelShift),
            "rechargetime" => Map(Enums.eEffectType.RechargeTime),
            "recovery" => Map(Enums.eEffectType.Recovery),
            "regeneration" => Map(Enums.eEffectType.Regeneration),
            "resistance" => Map(Enums.eEffectType.Resistance),
            "range" => Map(Enums.eEffectType.Range),
            "runningspeed" => Map(Enums.eEffectType.SpeedRunning),
            "speedrunning" => Map(Enums.eEffectType.SpeedRunning),
            "flyingspeed" => Map(Enums.eEffectType.SpeedFlying),
            "speedflying" => Map(Enums.eEffectType.SpeedFlying),
            "jumpingspeed" => Map(Enums.eEffectType.SpeedJumping),
            "speedjumping" => Map(Enums.eEffectType.SpeedJumping),
            "fly" => Map(Enums.eEffectType.Fly),
            "jumpheight" => Map(Enums.eEffectType.JumpHeight),
            "perceptionradius" => Map(Enums.eEffectType.PerceptionRadius),
            "stealthradiuspve" => Map(Enums.eEffectType.StealthRadius),
            "stealthradiuspvp" => Map(Enums.eEffectType.StealthRadiusPlayer),
            "threatlevel" => Map(Enums.eEffectType.ThreatLevel),
            "stealthradius" => Map(Enums.eEffectType.StealthRadius),
            "stealthradiusplayer" => Map(Enums.eEffectType.StealthRadiusPlayer),
            "slow" => Map(Enums.eEffectType.Slow),
            "movementcontrol" => Map(Enums.eEffectType.MovementControl),
            "movementfriction" => Map(Enums.eEffectType.MovementFriction),
            "translucency" => Map(Enums.eEffectType.Translucency),
            "rage" => Map(Enums.eEffectType.Rage),
            "onlyaffectsself" => Map(Enums.eEffectType.Mez),
            "untouchable" => Map(Enums.eEffectType.Mez),
            "intangible" => Map(Enums.eEffectType.Mez),
            "teleport" => Map(Enums.eEffectType.Mez),
            "afraid" => Map(Enums.eEffectType.Mez),
            "revoke" or "revokepower" => Map(Enums.eEffectType.RevokePower),
            "reward" => Map(Enums.eEffectType.Reward),
            "setmode" => Map(Enums.eEffectType.SetMode),
            "unsetmode" => Map(Enums.eEffectType.UnsetMode),
            "meter" => Map(Enums.eEffectType.Meter),
            "debtprotection" => Map(Enums.eEffectType.XPDebtProtection),
            "addtoken" => Map(Enums.eEffectType.TokenAdd),
            _ => Enum.TryParse<Enums.eEffectType>(normalizedAttrib, true, out var parsedAttrib)
                ? Map(parsedAttrib)
                : Enum.TryParse<Enums.eEffectType>(template.Type, true, out var parsedType)
                    ? Map(parsedType)
                    : MappedEffectSemantic.None
        };
    }

    private static bool TryMapResistanceAspectSemantic(
        OmniPowerDefinition power,
        OmniEffectDefinition source,
        OmniEffectTemplate template,
        IReadOnlyCollection<string> effectTags,
        string normalizedAttrib,
        PowerSemanticSourceKind sourceKind,
        ModifierTableFamily tableFamily,
        BoostEffectRole boostRole,
        out MappedEffectSemantic semantic)
    {
        semantic = MappedEffectSemantic.None;
        if (Normalize(template.Aspect) is not ("res" or "resistance"))
        {
            return false;
        }

        MappedEffectSemantic Map(
            Enums.eEffectType effectType,
            Enums.eEffectType modifies = Enums.eEffectType.None,
            Enums.eMez mezType = Enums.eMez.None)
            => new(effectType, modifies, mezType, sourceKind, tableFamily, boostRole);

        // Bare attack/defense vectors occupy fDefenseType; *_Dmg values
        // occupy fDamageType. Resistance to a defense vector is not damage
        // resistance, even when both carry the same Smashing/Fire/etc. name.
        if (IsDamageCategory(normalizedAttrib))
        {
            semantic = Map(Enums.eEffectType.ResEffect, Enums.eEffectType.Defense);
            return true;
        }

        if (IsVectorResistanceSemanticAttrib(normalizedAttrib))
        {
            semantic = Map(Enums.eEffectType.Resistance);
            return true;
        }

        if (IsMezAttrib(normalizedAttrib))
        {
            var mezType = MapMezType(normalizedAttrib, template.Type);
            semantic = Map(Enums.eEffectType.MezResist, mezType: mezType);
            return true;
        }

        if (TryMapResistanceModifiedEffectType(normalizedAttrib, out var modifiedEffectType))
        {
            semantic = Map(Enums.eEffectType.ResEffect, modifiedEffectType);
            return true;
        }

        return false;
    }

    private static bool TryMapPowerBoostCarrierEnhancementSemantic(
        OmniPowerDefinition power,
        OmniEffectDefinition source,
        OmniEffectTemplate template,
        IReadOnlyCollection<string> effectTags,
        string normalizedAttrib,
        string normalizedType,
        string normalizedTemplateTarget,
        PowerSemanticSourceKind sourceKind,
        ModifierTableFamily tableFamily,
        BoostEffectRole boostRole,
        bool isStrengthAspect,
        out MappedEffectSemantic semantic)
    {
        semantic = MappedEffectSemantic.None;
        var isAlphaSilentCarrier = IsAlphaSilentBoostCarrier(
            power,
            template,
            normalizedTemplateTarget,
            isStrengthAspect);
        if (!isAlphaSilentCarrier &&
            !IsTaggedPowerBoostPayload(effectTags, template, normalizedTemplateTarget, isStrengthAspect))
        {
            return false;
        }

        MappedEffectSemantic MapEnhancement(
            Enums.eEffectType modifies,
            Enums.eMez mezType = Enums.eMez.None)
            => new(
                Enums.eEffectType.Enhancement,
                modifies,
                mezType,
                sourceKind,
                tableFamily,
                boostRole);

        MappedEffectSemantic MapDirect(Enums.eEffectType effectType)
            => new(effectType, Enums.eEffectType.None, Enums.eMez.None, sourceKind, tableFamily, boostRole);

        if (HasPowerBoostTag(effectTags, PowerBoostBTag))
        {
            if (IsDamageVectorSelectorAttrib(normalizedAttrib))
            {
                semantic = MapDirect(Enums.eEffectType.DamageBuff);
                return true;
            }

            semantic = normalizedAttrib switch
            {
                "tohit" => MapEnhancement(Enums.eEffectType.ToHit),
                "defense" or "basedefense" or "elusivitybase" => MapEnhancement(Enums.eEffectType.Defense),
                _ => MappedEffectSemantic.None
            };

            return semantic != MappedEffectSemantic.None;
        }

        if (!isAlphaSilentCarrier && !HasPowerBoostTag(effectTags, PowerBoostATag))
        {
            return false;
        }

        if (IsMezAttrib(normalizedAttrib) || normalizedType == "knock")
        {
            semantic = MapEnhancement(Enums.eEffectType.Mez, MapMezType(normalizedAttrib, template.Type));
            return true;
        }

        semantic = normalizedAttrib switch
        {
            "accuracy" => MapEnhancement(Enums.eEffectType.Accuracy),
            "absorb" => MapEnhancement(Enums.eEffectType.Absorb),
            "endurance" => MapEnhancement(Enums.eEffectType.Endurance),
            "endurancecost" or "endurancediscount" => MapEnhancement(Enums.eEffectType.EnduranceDiscount),
            "heal" or "healdmg" => MapEnhancement(Enums.eEffectType.Heal),
            "hitpoints" => MapEnhancement(Enums.eEffectType.HitPoints),
            "jumpheight" => MapEnhancement(Enums.eEffectType.JumpHeight),
            "flyingspeed" or "speedflying" => MapEnhancement(Enums.eEffectType.SpeedFlying),
            "jumpingspeed" or "speedjumping" => MapEnhancement(Enums.eEffectType.SpeedJumping),
            "range" => MapEnhancement(Enums.eEffectType.Range),
            "rechargetime" => MapEnhancement(Enums.eEffectType.RechargeTime),
            "recovery" => MapEnhancement(Enums.eEffectType.Recovery),
            "regeneration" => MapEnhancement(Enums.eEffectType.Regeneration),
            "runningspeed" or "speedrunning" => MapEnhancement(Enums.eEffectType.SpeedRunning),
            "slow" => MapEnhancement(Enums.eEffectType.Slow),
            "tohit" => MapEnhancement(Enums.eEffectType.ToHit),
            _ => MappedEffectSemantic.None
        };

        return semantic != MappedEffectSemantic.None;
    }

    private static bool TryMapGlobalBoostEnhancementSemantic(
        OmniPowerDefinition power,
        OmniEffectDefinition source,
        OmniEffectTemplate template,
        IReadOnlyCollection<string> effectTags,
        TemplateSemantic templateSemantic,
        string normalizedAttrib,
        string normalizedType,
        string normalizedTemplateTarget,
        PowerSemanticSourceKind sourceKind,
        ModifierTableFamily tableFamily,
        BoostEffectRole boostRole,
        bool isStrengthAspect,
        out MappedEffectSemantic semantic)
    {
        semantic = MappedEffectSemantic.None;
        if (sourceKind != PowerSemanticSourceKind.GlobalBoost ||
            boostRole != BoostEffectRole.EnhancementSchedule ||
            !isStrengthAspect ||
            !normalizedTemplateTarget.Contains("self", StringComparison.OrdinalIgnoreCase) ||
            !HasTemplateFlag(template, "Boost"))
        {
            return false;
        }

        MappedEffectSemantic MapEnhancement(
            Enums.eEffectType modifies,
            Enums.eMez mezType = Enums.eMez.None)
            => new(
                Enums.eEffectType.Enhancement,
                modifies,
                mezType,
                sourceKind,
                tableFamily,
                boostRole);

        if (templateSemantic == TemplateSemantic.VectorDefense &&
            IsVectorDefenseSemanticAttrib(normalizedAttrib))
        {
            semantic = MapEnhancement(Enums.eEffectType.Defense);
            return true;
        }

        if (IsMezAttrib(normalizedAttrib) || normalizedType == "knock")
        {
            semantic = MapEnhancement(Enums.eEffectType.Mez, MapMezType(normalizedAttrib, template.Type));
            return true;
        }

        semantic = normalizedAttrib switch
        {
            "accuracy" => MapEnhancement(Enums.eEffectType.Accuracy),
            "tohit" => MapEnhancement(Enums.eEffectType.ToHit),
            "defense" or "basedefense" or "elusivitybase" => MapEnhancement(Enums.eEffectType.Defense),
            "endurancecost" or "endurancediscount" => MapEnhancement(Enums.eEffectType.EnduranceDiscount),
            "endurance" => MapEnhancement(Enums.eEffectType.Endurance),
            "heal" or "healdmg" => MapEnhancement(Enums.eEffectType.Heal),
            "hitpoints" => MapEnhancement(Enums.eEffectType.HitPoints),
            "jumpheight" => MapEnhancement(Enums.eEffectType.JumpHeight),
            "flyingspeed" or "speedflying" => MapEnhancement(Enums.eEffectType.SpeedFlying),
            "jumpingspeed" or "speedjumping" => MapEnhancement(Enums.eEffectType.SpeedJumping),
            "range" => MapEnhancement(Enums.eEffectType.Range),
            "rechargetime" => MapEnhancement(Enums.eEffectType.RechargeTime),
            "recovery" => MapEnhancement(Enums.eEffectType.Recovery),
            "regeneration" => MapEnhancement(Enums.eEffectType.Regeneration),
            "runningspeed" or "speedrunning" => MapEnhancement(Enums.eEffectType.SpeedRunning),
            "slow" => MapEnhancement(Enums.eEffectType.Slow),
            "absorb" => MapEnhancement(Enums.eEffectType.Absorb),
            _ => MappedEffectSemantic.None
        };

        return semantic != MappedEffectSemantic.None;
    }

    private static bool TryMapNullHelperCarrierSemantic(
        OmniPowerDefinition power,
        OmniEffectDefinition source,
        OmniEffectTemplate template,
        IReadOnlyCollection<string> effectTags,
        string normalizedAttrib,
        PowerSemanticSourceKind sourceKind,
        ModifierTableFamily tableFamily,
        BoostEffectRole boostRole,
        out MappedEffectSemantic semantic)
    {
        semantic = MappedEffectSemantic.None;
        if (normalizedAttrib is not ("null" or "canceleffects") ||
            boostRole != BoostEffectRole.HelperCarrier && sourceKind != PowerSemanticSourceKind.SetBonus)
        {
            return false;
        }

        var normalizedTags = CollectNormalizedTemplateTags(source, template, effectTags);
        var plannerText = GetPlannerSemanticText(power);

        MappedEffectSemantic Map(
            Enums.eEffectType effectType,
            Enums.eEffectType modifies = Enums.eEffectType.None,
            Enums.eMez mezType = Enums.eMez.None)
            => new(effectType, modifies, mezType, sourceKind, tableFamily, boostRole);

        if (normalizedTags.Contains("defense", StringComparer.OrdinalIgnoreCase) ||
            plannerText.Contains("defense", StringComparison.OrdinalIgnoreCase) ||
            plannerText.Contains("def(", StringComparison.OrdinalIgnoreCase))
        {
            semantic = Map(Enums.eEffectType.Defense);
            return true;
        }

        if (normalizedTags.Contains("res", StringComparer.OrdinalIgnoreCase) ||
            normalizedTags.Contains("resistance", StringComparer.OrdinalIgnoreCase) ||
            (!HasProtectionLanguage(plannerText) &&
             (plannerText.Contains("+res", StringComparison.OrdinalIgnoreCase) ||
              plannerText.Contains("resistance", StringComparison.OrdinalIgnoreCase))))
        {
            semantic = Map(Enums.eEffectType.Resistance);
            return true;
        }

        if (normalizedTags.Contains("knock", StringComparer.OrdinalIgnoreCase) ||
            plannerText.Contains("knockback", StringComparison.OrdinalIgnoreCase) ||
            plannerText.Contains("-kb", StringComparison.OrdinalIgnoreCase))
        {
            semantic = Map(Enums.eEffectType.MezProtect, mezType: Enums.eMez.Knockback);
            return true;
        }

        if (normalizedTags.Contains("perception", StringComparer.OrdinalIgnoreCase) ||
            plannerText.Contains("perception", StringComparison.OrdinalIgnoreCase))
        {
            semantic = Map(Enums.eEffectType.PerceptionRadius);
            return true;
        }

        if (normalizedTags.Contains("rechargetime", StringComparer.OrdinalIgnoreCase) ||
            plannerText.Contains("recharge", StringComparison.OrdinalIgnoreCase))
        {
            semantic = Map(Enums.eEffectType.RechargeTime);
            return true;
        }

        if (plannerText.Contains("slow effect", StringComparison.OrdinalIgnoreCase) ||
            plannerText.Contains("slow resistance", StringComparison.OrdinalIgnoreCase))
        {
            semantic = Map(Enums.eEffectType.ResEffect, Enums.eEffectType.SpeedRunning);
            return true;
        }

        if (normalizedTags.Contains("movement", StringComparer.OrdinalIgnoreCase) ||
            plannerText.Contains("run speed", StringComparison.OrdinalIgnoreCase) ||
            plannerText.Contains("running speed", StringComparison.OrdinalIgnoreCase))
        {
            semantic = Map(Enums.eEffectType.SpeedRunning);
            return true;
        }

        return false;
    }

    private static PowerSemanticSourceKind ClassifyPowerSemanticSourceKind(OmniPowerDefinition power)
    {
        return MapPowerType(power.Type) switch
        {
            Enums.ePowerType.Boost => PowerSemanticSourceKind.Boost,
            Enums.ePowerType.GlobalBoost => PowerSemanticSourceKind.GlobalBoost,
            _ => ClassifyPowerSemanticSourceKindFromIdentity(power)
        };
    }

    private static PowerSemanticSourceKind ClassifyPowerSemanticSourceKindFromIdentity(OmniPowerDefinition power)
    {
        var identity = !string.IsNullOrWhiteSpace(power.Powerset)
            ? power.Powerset
            : power.FullName;
        var root = identity.Split('.', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? identity;
        return Normalize(root) switch
        {
            "boosts" => PowerSemanticSourceKind.Boost,
            "setbonus" => PowerSemanticSourceKind.SetBonus,
            _ => PowerSemanticSourceKind.StandardPower
        };
    }

    private static ModifierTableFamily ClassifyModifierTableFamily(string table)
    {
        var normalizedTable = Normalize(table);
        if (string.IsNullOrWhiteSpace(normalizedTable))
        {
            return ModifierTableFamily.Other;
        }

        if (normalizedTable.Contains("buffdef", StringComparison.OrdinalIgnoreCase) ||
            normalizedTable.Contains("defense", StringComparison.OrdinalIgnoreCase) ||
            normalizedTable.EndsWith("def", StringComparison.OrdinalIgnoreCase))
        {
            return ModifierTableFamily.BuffDefense;
        }

        if (normalizedTable.Contains("resdmg", StringComparison.OrdinalIgnoreCase) ||
            normalizedTable.Contains("resistance", StringComparison.OrdinalIgnoreCase) ||
            normalizedTable.EndsWith("res", StringComparison.OrdinalIgnoreCase))
        {
            return ModifierTableFamily.BuffResistance;
        }

        if (normalizedTable.Contains("boosts", StringComparison.OrdinalIgnoreCase))
        {
            return ModifierTableFamily.BoostSchedule;
        }

        if (normalizedTable.Contains("buffdmg", StringComparison.OrdinalIgnoreCase) ||
            normalizedTable.Contains("damage", StringComparison.OrdinalIgnoreCase) ||
            normalizedTable.EndsWith("dmg", StringComparison.OrdinalIgnoreCase))
        {
            return ModifierTableFamily.BuffDamage;
        }

        if (normalizedTable.EndsWith("ones", StringComparison.OrdinalIgnoreCase))
        {
            return ModifierTableFamily.Ones;
        }

        return ModifierTableFamily.Other;
    }

    private static BoostEffectRole ClassifyBoostEffectRole(
        PowerSemanticSourceKind sourceKind,
        ModifierTableFamily tableFamily)
    {
        if (sourceKind is PowerSemanticSourceKind.Boost or PowerSemanticSourceKind.GlobalBoost &&
            tableFamily == ModifierTableFamily.BoostSchedule)
        {
            return BoostEffectRole.EnhancementSchedule;
        }

        if (sourceKind == PowerSemanticSourceKind.GlobalBoost && tableFamily == ModifierTableFamily.Ones)
        {
            return BoostEffectRole.EnhancementSchedule;
        }

        if (sourceKind is PowerSemanticSourceKind.Boost or PowerSemanticSourceKind.SetBonus &&
            tableFamily == ModifierTableFamily.Ones)
        {
            return BoostEffectRole.HelperCarrier;
        }

        return BoostEffectRole.None;
    }

    private static bool IsResistanceBoostScheduleTable(string normalizedTable)
    {
        return normalizedTable.Contains("boosts20", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDamageBoostScheduleTable(string normalizedTable)
    {
        return normalizedTable.Contains("boosts33", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryMapResistanceModifiedEffectType(string normalizedAttrib, out Enums.eEffectType effectType)
    {
        effectType = normalizedAttrib switch
        {
            "accuracy" => Enums.eEffectType.Accuracy,
            "defense" or "basedefense" => Enums.eEffectType.Defense,
            "endurance" => Enums.eEffectType.Endurance,
            "endurancediscount" or "endurancecost" => Enums.eEffectType.EnduranceDiscount,
            "healdmg" or "heal" => Enums.eEffectType.Heal,
            "recovery" => Enums.eEffectType.Recovery,
            "regeneration" => Enums.eEffectType.Regeneration,
            "rechargetime" or "xrechargetime" => Enums.eEffectType.RechargeTime,
            "tohit" => Enums.eEffectType.ToHit,
            "perceptionradius" => Enums.eEffectType.PerceptionRadius,
            "runningspeed" or "speedrunning" or "maxrunspeed" => Enums.eEffectType.SpeedRunning,
            "flyingspeed" or "speedflying" or "maxflyspeed" => Enums.eEffectType.SpeedFlying,
            "jumpingspeed" or "speedjumping" or "maxjumpspeed" => Enums.eEffectType.SpeedJumping,
            "jumpheight" => Enums.eEffectType.JumpHeight,
            _ => Enums.eEffectType.None
        };

        return effectType != Enums.eEffectType.None;
    }

    private static bool HasProtectionLanguage(string plannerText)
    {
        return plannerText.Contains("protection", StringComparison.OrdinalIgnoreCase) ||
               plannerText.Contains("protect", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasExplicitResistanceLanguage(string plannerText, IReadOnlyCollection<string> explicitTags)
    {
        return explicitTags.Contains("status", StringComparer.OrdinalIgnoreCase) ||
               explicitTags.Contains("res", StringComparer.OrdinalIgnoreCase) ||
               explicitTags.Contains("resistance", StringComparer.OrdinalIgnoreCase) ||
               plannerText.Contains("resistance", StringComparison.OrdinalIgnoreCase) ||
               plannerText.Contains("resist", StringComparison.OrdinalIgnoreCase) ||
               plannerText.Contains("+res", StringComparison.OrdinalIgnoreCase) ||
               plannerText.Contains("reduces", StringComparison.OrdinalIgnoreCase);
    }

    private static Enums.eAttribType MapAttribType(string attrib, OmniEffectTemplate template, Enums.eEffectType effectType)
    {
        var normalizedType = Normalize(template.Type);
        if (normalizedType == "duration")
        {
            return Enums.eAttribType.Duration;
        }

        if (normalizedType == "expression")
        {
            return Enums.eAttribType.Expression;
        }

        // Omni exports represent most control mezzes as AttribMod rows where Scale carries
        // the base duration and Magnitude carries the mez strength. Mids expects that shape
        // as AttribType.Duration so Duration derives from Scale*table while Mag remains the
        // raw mez magnitude. Without this, rows like Held/Sleep/Stun import as "0s, Mag 44.7"
        // and planner states such as Domination cannot affect the actual control duration.
        if (effectType is Enums.eEffectType.Mez or Enums.eEffectType.MezProtect &&
            normalizedType == "attribmod" &&
            (HasTemplateFlag(template, "CombatModDuration") || HasTemplateFlag(template, "ResistDuration")))
        {
            var mezType = MapMezType(attrib, template.Type);
            if (mezType is not (Enums.eMez.Knockback or Enums.eMez.Knockup or Enums.eMez.Repel))
            {
                return Enums.eAttribType.Duration;
            }
        }

        return Enums.eAttribType.Magnitude;
    }

    private static void ApplyCombatModFlags(Effect effect, OmniEffectTemplate template)
    {
        effect.IgnoreED = HasTemplateFlag(template, "BoostIgnoreDiminishing");
        effect.IgnoreStrength = HasTemplateFlag(template, "IgnoreStrength");
        effect.UseCombatModMagnitude = HasTemplateFlag(template, "CombatModMagnitude");
        effect.UseCombatModDuration = HasTemplateFlag(template, "CombatModDuration");
    }

    private static void ApplyPlannerMetadataTags(
        Effect effect,
        OmniPowerDefinition power,
        IReadOnlyCollection<string> effectTags,
        OmniEffectTemplate template)
    {
        var normalizedTarget = Normalize(template.Target);
        var normalizedAspect = Normalize(template.Aspect);
        var isAlphaSilentCarrier = IsAlphaSilentBoostCarrier(
            power,
            template,
            normalizedTarget,
            normalizedAspect is "str" or "strength");
        if ((!HasPowerBoostCarrierTag(effectTags) && !isAlphaSilentCarrier) ||
            string.IsNullOrWhiteSpace(template.BoostModAllowed))
        {
            return;
        }

        var tag = $"{BoostModAllowedTagPrefix}{template.BoostModAllowed}";
        if (!effect.EffectTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
        {
            effect.EffectTags.Add(tag);
        }
    }

    private static bool HasTemplateFlag(OmniEffectTemplate template, string flagName)
    {
        return template.Flags.Any(flag => Normalize(flag).Contains(Normalize(flagName), StringComparison.OrdinalIgnoreCase));
    }

    private static Enums.eDamage MapDamageType(string attrib, string table)
    {
        var normalizedAttrib = Normalize(attrib);
        if (normalizedAttrib is "basedefense" or "elusivitybase" or "baseresistance")
        {
            return Enums.eDamage.None;
        }

        switch (normalizedAttrib)
        {
            case "smashing":
                return Enums.eDamage.Smashing;
            case "lethal":
                return Enums.eDamage.Lethal;
            case "fire":
                return Enums.eDamage.Fire;
            case "cold":
                return Enums.eDamage.Cold;
            case "negativeenergy":
            case "negative":
                return Enums.eDamage.Negative;
            case "energy":
                return Enums.eDamage.Energy;
            case "toxic":
                return Enums.eDamage.Toxic;
            case "psionic":
            case "psi":
                return Enums.eDamage.Psionic;
            case "melee":
                return Enums.eDamage.Melee;
            case "ranged":
                return Enums.eDamage.Ranged;
            case "area":
            case "aoe":
                return Enums.eDamage.AoE;
        }

        var combined = $"{normalizedAttrib} {Normalize(table)}";
        if (combined.Contains("smashing", StringComparison.OrdinalIgnoreCase)) return Enums.eDamage.Smashing;
        if (combined.Contains("lethal", StringComparison.OrdinalIgnoreCase)) return Enums.eDamage.Lethal;
        if (combined.Contains("fire", StringComparison.OrdinalIgnoreCase)) return Enums.eDamage.Fire;
        if (combined.Contains("cold", StringComparison.OrdinalIgnoreCase)) return Enums.eDamage.Cold;
        if (combined.Contains("negativeenergy", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("negative", StringComparison.OrdinalIgnoreCase)) return Enums.eDamage.Negative;
        if (combined.Contains("energy", StringComparison.OrdinalIgnoreCase)) return Enums.eDamage.Energy;
        if (combined.Contains("toxic", StringComparison.OrdinalIgnoreCase)) return Enums.eDamage.Toxic;
        if (combined.Contains("psionic", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("psi", StringComparison.OrdinalIgnoreCase)) return Enums.eDamage.Psionic;
        if (combined.Contains("melee", StringComparison.OrdinalIgnoreCase)) return Enums.eDamage.Melee;
        if (combined.Contains("ranged", StringComparison.OrdinalIgnoreCase)) return Enums.eDamage.Ranged;
        if (combined.Contains("aoe", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("area", StringComparison.OrdinalIgnoreCase)) return Enums.eDamage.AoE;
        return Enums.eDamage.None;
    }

    private static Enums.eMez MapMezType(string attrib, string type)
    {
        var combined = $"{Normalize(attrib)} {Normalize(type)}";
        if (combined.Contains("confus", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Confused;
        if (combined.Contains("hold", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("held", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Held;
        if (combined.Contains("immobil", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Immobilized;
        if (combined.Contains("knockback", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Knockback;
        if (combined.Contains("knockup", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Knockup;
        if (combined.Contains("knock", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Knockback;
        if (combined.Contains("placate", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Placate;
        if (combined.Contains("repel", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Repel;
        if (combined.Contains("sleep", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Sleep;
        if (combined.Contains("stun", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Stunned;
        if (combined.Contains("taunt", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Taunt;
        if (combined.Contains("terror", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("fear", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Terrorized;
        if (combined.Contains("afraid", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Afraid;
        if (combined.Contains("onlyaffectsself", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.OnlyAffectsSelf;
        if (combined.Contains("untouchable", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Untouchable;
        if (combined.Contains("intangible", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Intangible;
        if (combined.Contains("teleport", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.Teleport;
        if (combined.Contains("phase", StringComparison.OrdinalIgnoreCase)) return Enums.eMez.CombatPhase;
        return Enums.eMez.None;
    }

    private static bool IsKnownUnsupportedEffectAttrib(
        OmniPowerDefinition power,
        OmniEffectDefinition source,
        OmniEffectTemplate template,
        string normalizedAttrib,
        string templateType,
        IReadOnlyCollection<string> effectTags)
    {
        if (normalizedAttrib is "scriptnotify" or "avoid" or "evade")
        {
            return true;
        }

        return IsHiddenStatefulVectorTemplate(power, source, template, effectTags) &&
               (IsDamageVectorSelectorAttrib(normalizedAttrib) ||
                IsVectorDefenseOrResistanceSelectorAttrib(normalizedAttrib));
    }

    private static bool IsKnownHiddenStatefulEffect(Effect effect)
    {
        return effect.EffectType == Enums.eEffectType.Rage ||
               effect is { EffectType: Enums.eEffectType.Mez, MezType: Enums.eMez.OnlyAffectsSelf or Enums.eMez.Untouchable or Enums.eMez.Intangible };
    }

    private static string DescribeStatefulEffect(Effect effect)
    {
        if (effect.EffectType == Enums.eEffectType.Mez)
        {
            return $"{effect.EffectType}:{effect.MezType}";
        }

        return effect.EffectType.ToString();
    }

    private static TemplateSemantic ClassifyTemplateSemantic(
        OmniPowerDefinition power,
        OmniEffectDefinition source,
        OmniEffectTemplate template,
        IReadOnlyCollection<string> effectTags)
    {
        var sourceKind = ClassifyPowerSemanticSourceKind(power);
        var normalizedAttribs = (template.Attribs.Count == 0 ? [string.Empty] : template.Attribs)
            .Select(Normalize)
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .ToArray();
        if (normalizedAttribs.Length == 0)
        {
            return TemplateSemantic.None;
        }

        if (sourceKind is PowerSemanticSourceKind.StandardPower or PowerSemanticSourceKind.GlobalBoost &&
            normalizedAttribs.Any(IsActualDamagePayloadAttrib))
        {
            return TemplateSemantic.None;
        }

        if (!normalizedAttribs.All(IsVectorDefenseOrResistanceSelectorAttrib))
        {
            return TemplateSemantic.None;
        }

        if (IsHiddenStatefulVectorTemplate(power, source, template, effectTags))
        {
            return TemplateSemantic.None;
        }

        if (HasDefenseEvidence(power, source, template, effectTags, normalizedAttribs))
        {
            return TemplateSemantic.VectorDefense;
        }

        if (HasResistanceEvidence(power, source, template, effectTags, normalizedAttribs))
        {
            return TemplateSemantic.VectorResistance;
        }

        var normalizedAspect = Normalize(template.Aspect);
        if (normalizedAttribs.Length > 1)
        {
            if (normalizedAspect is "cur" or "current")
            {
                return TemplateSemantic.VectorDefense;
            }

            if (normalizedAspect is "res" or "resistance")
            {
                return TemplateSemantic.VectorResistance;
            }
        }

        return TemplateSemantic.None;
    }

    private static bool HasPlannerDefenseOrResistanceEvidence(
        OmniPowerDefinition power,
        OmniEffectDefinition source,
        OmniEffectTemplate template,
        IReadOnlyCollection<string> effectTags,
        IReadOnlyCollection<string> normalizedAttribs)
    {
        return HasDefenseEvidence(power, source, template, effectTags, normalizedAttribs) ||
               HasResistanceEvidence(power, source, template, effectTags, normalizedAttribs);
    }

    private static bool HasDefenseEvidence(
        OmniPowerDefinition power,
        OmniEffectDefinition source,
        OmniEffectTemplate template,
        IReadOnlyCollection<string> effectTags,
        IReadOnlyCollection<string> normalizedAttribs)
    {
        var plannerText = GetPlannerSemanticText(power);
        if (normalizedAttribs.Contains("basedefense", StringComparer.OrdinalIgnoreCase) ||
            normalizedAttribs.Contains("defense", StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        if (CollectNormalizedTemplateTags(source, template, effectTags)
            .Contains("defense", StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        var normalizedTable = Normalize(template.Table);
        if (normalizedTable.Contains("buffdef", StringComparison.OrdinalIgnoreCase) ||
            normalizedTable.Contains("defense", StringComparison.OrdinalIgnoreCase) ||
            normalizedTable.EndsWith("def", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return plannerText.Contains("defense", StringComparison.OrdinalIgnoreCase) ||
               plannerText.Contains("def(", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasResistanceEvidence(
        OmniPowerDefinition power,
        OmniEffectDefinition source,
        OmniEffectTemplate template,
        IReadOnlyCollection<string> effectTags,
        IReadOnlyCollection<string> normalizedAttribs)
    {
        var plannerText = GetPlannerSemanticText(power);
        if (normalizedAttribs.Contains("baseresistance", StringComparer.OrdinalIgnoreCase) ||
            normalizedAttribs.Contains("resistance", StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        var normalizedAspect = Normalize(template.Aspect);
        if (normalizedAspect is "res" or "resistance")
        {
            return true;
        }

        if (CollectNormalizedTemplateTags(source, template, effectTags)
            .Any(tag => tag is "resistance" or "res"))
        {
            return true;
        }

        var normalizedTable = Normalize(template.Table);
        if (normalizedTable.Contains("resdmg", StringComparison.OrdinalIgnoreCase) ||
            normalizedTable.Contains("resistance", StringComparison.OrdinalIgnoreCase) ||
            normalizedTable.EndsWith("res", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return plannerText.Contains("resistance", StringComparison.OrdinalIgnoreCase) ||
               plannerText.Contains("resist", StringComparison.OrdinalIgnoreCase) ||
               plannerText.Contains("res(", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyCollection<string> CollectNormalizedTemplateTags(
        OmniEffectDefinition source,
        OmniEffectTemplate template,
        IReadOnlyCollection<string> effectTags)
    {
        return MergeTags(source.Tags, source.Flags, template.Tags, effectTags)
            .Select(Normalize)
            .Where(static tag => !string.IsNullOrWhiteSpace(tag))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsTaggedPowerBoostPayload(
        IReadOnlyCollection<string> effectTags,
        OmniEffectTemplate template,
        string normalizedTemplateTarget,
        bool isStrengthAspect)
    {
        if (!isStrengthAspect ||
            string.IsNullOrWhiteSpace(template.BoostModAllowed) ||
            !HasPowerBoostCarrierTag(effectTags))
        {
            return false;
        }

        return normalizedTemplateTarget.Contains("self", StringComparison.OrdinalIgnoreCase) ||
               normalizedTemplateTarget.Contains("all", StringComparison.OrdinalIgnoreCase) ||
               normalizedTemplateTarget.Contains("anyaffected", StringComparison.OrdinalIgnoreCase) ||
               normalizedTemplateTarget.Contains("affected", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAlphaSilentBoostCarrier(
        OmniPowerDefinition power,
        OmniEffectTemplate template,
        string normalizedTemplateTarget,
        bool isStrengthAspect)
    {
        if (!isStrengthAspect ||
            !power.FullName.StartsWith("Incarnate.Alpha_Silent.", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(template.BoostModAllowed) ||
            !HasExactBoostTemplateFlag(template))
        {
            return false;
        }

        return normalizedTemplateTarget.Contains("self", StringComparison.OrdinalIgnoreCase) ||
               normalizedTemplateTarget.Contains("all", StringComparison.OrdinalIgnoreCase) ||
               normalizedTemplateTarget.Contains("anyaffected", StringComparison.OrdinalIgnoreCase) ||
               normalizedTemplateTarget.Contains("affected", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasExactBoostTemplateFlag(OmniEffectTemplate template)
    {
        return template.Flags.Any(flag => Normalize(flag) is "boost" or "boost(11)");
    }

    private static bool HasPowerBoostCarrierTag(IReadOnlyCollection<string> effectTags)
    {
        return HasPowerBoostTag(effectTags, PowerBoostATag) || HasPowerBoostTag(effectTags, PowerBoostBTag);
    }

    private static bool HasPowerBoostTag(IReadOnlyCollection<string> effectTags, string tag)
    {
        return effectTags.Any(value => string.Equals(value, tag, StringComparison.OrdinalIgnoreCase));
    }

    private static string GetPlannerSemanticText(OmniPowerDefinition power)
    {
        return Normalize(string.Join(" ",
            power.FullName,
            power.DisplayName,
            power.DisplayShortHelp,
            power.DisplayHelp));
    }

    private static bool IsHiddenStatefulVectorTemplate(
        OmniPowerDefinition power,
        OmniEffectDefinition source,
        OmniEffectTemplate template,
        IReadOnlyCollection<string> effectTags)
    {
        var normalizedFlagsAndTags = MergeTags(template.Flags, source.Tags, template.Tags, effectTags)
            .Select(Normalize)
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .ToArray();
        if (normalizedFlagsAndTags.Any(flag =>
                flag.Contains("hidefrominfo", StringComparison.OrdinalIgnoreCase) ||
                flag.Contains("placate", StringComparison.OrdinalIgnoreCase) ||
                flag.Contains("scriptnotify", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var plannerText = GetPlannerSemanticText(power);
        if (IsSupportOnlyStatefulVectorCarrier(power, plannerText))
        {
            return true;
        }

        var hasExplicitPlannerStatSemantic = plannerText.Contains("def(", StringComparison.OrdinalIgnoreCase) ||
                                             plannerText.Contains("res(", StringComparison.OrdinalIgnoreCase) ||
                                             plannerText.Contains("defense", StringComparison.OrdinalIgnoreCase) ||
                                             plannerText.Contains("resistance", StringComparison.OrdinalIgnoreCase);
        var normalizedTable = Normalize(template.Table);
        var sourceAttribs = source.Templates
            .SelectMany(item => item.Attribs)
            .Select(Normalize)
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .ToArray();
        var hasStealthRadiusSibling = sourceAttribs.Any(attrib => attrib.StartsWith("stealthradius", StringComparison.OrdinalIgnoreCase));
        var hasTranslucencySibling = sourceAttribs.Contains("translucency", StringComparer.OrdinalIgnoreCase);
        var hasSetModeSibling = sourceAttribs.Contains("setmode", StringComparer.OrdinalIgnoreCase);
        var isStealthCarrierTable = normalizedTable.EndsWith("ones", StringComparison.OrdinalIgnoreCase);
        if (isStealthCarrierTable && hasStealthRadiusSibling && (hasTranslucencySibling || hasSetModeSibling))
        {
            return true;
        }

        return !hasExplicitPlannerStatSemantic &&
               (plannerText.Contains("placate", StringComparison.OrdinalIgnoreCase) ||
                plannerText.Contains("avoid", StringComparison.OrdinalIgnoreCase) ||
                plannerText.Contains("evade", StringComparison.OrdinalIgnoreCase) ||
                plannerText.Contains("stealth", StringComparison.OrdinalIgnoreCase) ||
                plannerText.Contains("hide", StringComparison.OrdinalIgnoreCase) ||
                plannerText.Contains("transluc", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSupportOnlyStatefulVectorCarrier(OmniPowerDefinition power, string plannerText)
    {
        var normalizedPowerName = Normalize(power.FullName);
        return normalizedPowerName.Contains("battleeuphoria", StringComparison.OrdinalIgnoreCase) ||
               normalizedPowerName.Contains("defianceold", StringComparison.OrdinalIgnoreCase) ||
               normalizedPowerName.Contains("defiancebuff", StringComparison.OrdinalIgnoreCase) ||
               normalizedPowerName.Contains("furybuff", StringComparison.OrdinalIgnoreCase) ||
               normalizedPowerName.Contains("opportunitymeter", StringComparison.OrdinalIgnoreCase) ||
               normalizedPowerName.Contains("primalenergymeter", StringComparison.OrdinalIgnoreCase) ||
               normalizedPowerName.Contains("ragebuff", StringComparison.OrdinalIgnoreCase) ||
               normalizedPowerName.Contains("supremacy", StringComparison.OrdinalIgnoreCase) ||
               normalizedPowerName.Contains("teleportfoe", StringComparison.OrdinalIgnoreCase) ||
               plannerText.Contains("opportunitymeter", StringComparison.OrdinalIgnoreCase) ||
               plannerText.Contains("battleeuphoria", StringComparison.OrdinalIgnoreCase) ||
               plannerText.Contains("primalenergy", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsActualDamagePayloadAttrib(string normalizedAttrib)
    {
        return normalizedAttrib is "damage" or "damagebuff" ||
               normalizedAttrib.EndsWith("dmg", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.EndsWith("damage", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsVectorDefenseOrResistanceSelectorAttrib(string normalizedAttrib)
    {
        return normalizedAttrib is "basedefense" or "baseresistance" or "defense" or "resistance" ||
               IsDamageVectorSelectorAttrib(normalizedAttrib);
    }

    private static bool IsVectorDefenseSemanticAttrib(string normalizedAttrib)
    {
        return normalizedAttrib is "basedefense" or "defense" || IsDamageVectorSelectorAttrib(normalizedAttrib);
    }

    private static bool IsVectorResistanceSemanticAttrib(string normalizedAttrib)
    {
        return normalizedAttrib is "baseresistance" or "resistance" || IsDamageVectorSelectorAttrib(normalizedAttrib);
    }

    private static string DescribeTemplateSemantic(TemplateSemantic templateSemantic)
    {
        return templateSemantic switch
        {
            TemplateSemantic.VectorDefense => "VectorDefense",
            TemplateSemantic.VectorResistance => "VectorResistance",
            _ => "None"
        };
    }

    private static bool IsMezAttrib(string normalizedAttrib)
    {
        return normalizedAttrib.Contains("confus", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("hold", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("held", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("immobil", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("knock", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("placate", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("repel", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("sleep", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("stun", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("taunt", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("afraid", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("teleport", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("terror", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.Contains("fear", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDamageCategory(string normalizedAttrib)
    {
        return normalizedAttrib is
            "smashing" or
            "lethal" or
            "fire" or
            "cold" or
            "energy" or
            "negativeenergy" or
            "negative" or
            "toxic" or
            "psionic" or
            "psi" or
            "melee" or
            "ranged" or
            "area" or
            "aoe";
    }

    private static bool IsDamageVectorSelectorAttrib(string normalizedAttrib)
    {
        if (IsDamageCategory(normalizedAttrib))
        {
            return true;
        }

        if (normalizedAttrib.EndsWith("dmg", StringComparison.OrdinalIgnoreCase))
        {
            var root = normalizedAttrib[..^3];
            return IsDamageCategory(root);
        }

        if (normalizedAttrib.EndsWith("damage", StringComparison.OrdinalIgnoreCase))
        {
            var root = normalizedAttrib[..^6];
            return IsDamageCategory(root);
        }

        return false;
    }

    private static bool IsDamageAttrib(string attrib)
    {
        var normalizedAttrib = Normalize(attrib);
        return IsDamageCategory(normalizedAttrib) ||
               normalizedAttrib.EndsWith("dmg", StringComparison.OrdinalIgnoreCase) ||
               normalizedAttrib.EndsWith("damage", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBlasterDefianceDamageStrength(
        OmniPowerDefinition power,
        string attrib,
        string aspect,
        string target,
        string table)
    {
        var normalizedAspect = Normalize(aspect);
        if (normalizedAspect is not ("str" or "strength") || !IsDamageAttrib(attrib))
        {
            return false;
        }

        var normalizedTarget = Normalize(target);
        if (!normalizedTarget.Contains("self", StringComparison.OrdinalIgnoreCase) &&
            !normalizedTarget.Contains("caster", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var normalizedTable = Normalize(table);
        if (!normalizedTable.EndsWith("ones", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return power.FullName.StartsWith("Blaster_", StringComparison.OrdinalIgnoreCase) ||
               power.Archetypes.Any(a => a.Equals("blaster", StringComparison.OrdinalIgnoreCase));
    }

    private static Enums.eToWho MapToWho(OmniPowerDefinition power, string templateTarget, IReadOnlyCollection<string>? requiresExpressions = null)
    {
        var target = Normalize(templateTarget);
        if (target.Contains("caster", StringComparison.OrdinalIgnoreCase) ||
            target.Contains("self", StringComparison.OrdinalIgnoreCase))
        {
            return Enums.eToWho.Self;
        }

        if (target.Contains("all", StringComparison.OrdinalIgnoreCase))
        {
            return Enums.eToWho.All;
        }

        if (target.Contains("anyaffected", StringComparison.OrdinalIgnoreCase) ||
            target.Contains("affected", StringComparison.OrdinalIgnoreCase))
        {
            return MapAffectedToWho(power, requiresExpressions);
        }

        if (target.Contains("target", StringComparison.OrdinalIgnoreCase))
        {
            return Enums.eToWho.Target;
        }

        return PowerAffectsSelf(power) ? Enums.eToWho.Self : Enums.eToWho.Target;
    }

    private static Enums.eToWho MapAffectedToWho(OmniPowerDefinition power, IReadOnlyCollection<string>? requiresExpressions)
    {
        var affectsSelf = PowerAffectsSelf(power);
        var affectsFriendlies = PowerAffectsFriendlies(power);
        var affectsHostiles = PowerAffectsHostiles(power);
        var combinedRequires = requiresExpressions == null
            ? string.Empty
            : string.Join(" ", requiresExpressions.Where(expr => !string.IsNullOrWhiteSpace(expr)));

        if (ContainsExplicitHostileTargeting(combinedRequires))
        {
            return Enums.eToWho.Target;
        }

        if (affectsSelf && affectsFriendlies && !affectsHostiles)
        {
            return Enums.eToWho.All;
        }

        if (affectsHostiles)
        {
            return Enums.eToWho.Target;
        }

        if (affectsSelf)
        {
            return Enums.eToWho.Self;
        }

        return Enums.eToWho.Target;
    }

    private static bool PowerAffectsSelf(OmniPowerDefinition power)
    {
        // TargetType is the thing the caster selects (often Self for a pet or
        // ally-centered cast); TargetsAffected describes who receives an
        // AnyAffected template. Do not promote a pet/ally payload to Self.
        return EffectRecipients(power).Any(IsSelfSpecifier);
    }

    private static bool PowerAffectsFriendlies(OmniPowerDefinition power)
    {
        return EffectRecipients(power).Any(IsFriendlySpecifier);
    }

    private static bool PowerAffectsHostiles(OmniPowerDefinition power)
    {
        return EffectRecipients(power).Any(IsHostileSpecifier);
    }

    private static bool PowerAffectsOthers(OmniPowerDefinition power)
    {
        return EffectRecipients(power).Any(IsOtherSpecifier);
    }

    private static IEnumerable<string> EffectRecipients(OmniPowerDefinition power) =>
        power.TargetsAffected.Count > 0 || power.TargetsAutoHit.Count > 0
            ? power.TargetsAffected.Concat(power.TargetsAutoHit)
            : new[] { power.TargetType, power.TargetTypeSecondary };

    private static bool IsSelfSpecifier(string value)
    {
        var normalized = Normalize(value);
        return normalized.Contains("self", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("caster", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsOtherSpecifier(string value)
    {
        var normalized = Normalize(value);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        return !IsSelfSpecifier(normalized) &&
               (normalized.Contains("ally", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("friend", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("teammate", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("league", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("target", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("foe", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("enemy", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("villain", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("critter", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("player", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("affected", StringComparison.OrdinalIgnoreCase) ||
                normalized.Contains("any", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsFriendlySpecifier(string value)
    {
        var normalized = Normalize(value);
        if (string.IsNullOrWhiteSpace(normalized) || IsSelfSpecifier(normalized))
        {
            return false;
        }

        return normalized.Contains("ally", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("friend", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("teammate", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("league", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsHostileSpecifier(string value)
    {
        var normalized = Normalize(value);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        return normalized.Contains("foe", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("enemy", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("villain", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains("critter", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsExplicitHostileTargeting(string requiresExpression)
    {
        if (string.IsNullOrWhiteSpace(requiresExpression))
        {
            return false;
        }

        var normalized = Normalize(requiresExpression);
        return normalized.Contains("targetisfriend") ||
               normalized.Contains("enttypetargetplayereq") ||
               normalized.Contains("targetentrefsourceentrefeq") ||
               normalized.Contains("archtargetclass");
    }

    private static string Normalize(string value)
    {
        return (value ?? string.Empty)
            .Replace("_", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace(".", string.Empty, StringComparison.Ordinal)
            .Trim()
            .ToLowerInvariant();
    }
}
