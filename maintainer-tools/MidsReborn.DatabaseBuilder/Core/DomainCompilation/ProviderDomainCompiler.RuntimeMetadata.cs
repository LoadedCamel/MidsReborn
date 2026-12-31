using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.PlannerRulesets;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Mids_Reborn.Core;
using Mids_Reborn.Core.Omni;

namespace MidsReborn.DatabaseBuilder.Core.DomainCompilation;

internal sealed partial class ProviderDomainCompiler
{
    internal sealed class OmniTagDefinition
    {
        [JsonProperty("tag")]
        public string Tag { get; set; } = string.Empty;

        [JsonProperty("bears")]
        public List<List<string>> Bears { get; set; } = [];
    }

    private static void ApplyInherentPresentation(IDatabase database, IPower midsPower, string powerFullName)
    {
        if (midsPower is not Power power)
            return;
        var presentation = ArchetypeInherentCatalog.TryGetPresentation(
            database.DataProviderId,
            powerFullName,
            ResolveOwningClassNames(database, midsPower),
            out var presentationType)
            ? presentationType
            : (ArchetypeInherentPresentationType?)null;
        power.SetInherentPresentation(presentation);
    }

    private static void ApplyPlannerRuntimeMetadata(IPower power, OmniPowerDefinition source)
    {
        if (power is not Power midsPower)
        {
            return;
        }

        midsPower.OmniRequiredModesRaw = NormalizeImportedModes(source.ModesRequired).ToArray();
        midsPower.OmniDisallowedModesRaw = NormalizeImportedModes(source.ModesDisallowed).ToArray();
        midsPower.OmniSuspendedModesRaw = NormalizeImportedModes(source.ModesSuspended).ToArray();
        midsPower.Acquisition = midsPower.Acquisition with
        {
            ServerAutoIssue = source.AutoIssue,
            ServerAutoIssueKeepsLevel = source.AutoIssueKeepsLevel
        };
        midsPower.OmniTargetRequiresRaw = source.TargetRequires ?? string.Empty;
        midsPower.TargetRoutingPolicy = PlannerConditionRoutingAnalyzer.Analyze(
            midsPower.OmniTargetRequiresRaw,
            midsPower.FullName);
        midsPower.ProcPolicy = ImportedProcPolicyNormalizer.Normalize(
            source.ProcAllowedValue,
            source.ProcsOnlyOnMainTarget,
            source.ProcIgnoreChainEffect,
            source.ProcIgnoreOverCap,
            out _);
        midsPower.OmniStackingLifetime = source.StackingLifetime;
        midsPower.MaxPowerLifetime = HasSourceJsonValue(source.MaxPowerLifetimeValue)
            ? source.MaxPowerLifetime : null;
        midsPower.MaxPowerLifetimeInGame = HasSourceJsonValue(source.MaxPowerLifetimeInGameValue)
            ? source.MaxPowerLifetimeInGame : null;
        ApplyBoostPolicy(midsPower, source);
        if (source.ActivationEffects == null || source.ActivationEffects.Count == 0)
        {
            midsPower.ActivationEffectsRuntime = [];
            return;
        }

        var activationEffects = ProviderEffectMapper.FlattenEffectGroups(source, source.ActivationEffects, "activation_effect")
            .Cast<IEffect>()
            .ToArray();
        foreach (var effect in activationEffects)
        {
            effect.PowerFullName = midsPower.FullName;
            effect.NormalizeConditionState();
            effect.SetPower(midsPower);
        }

        midsPower.ActivationEffectsRuntime = activationEffects;
    }

    private static List<string> NormalizeImportedModes(IEnumerable<string>? modes)
    {
        return (modes ?? [])
            .Where(mode => !string.IsNullOrWhiteSpace(mode))
            .Select(OmniModeMapper.Normalize)
            .Where(mode => !string.IsNullOrWhiteSpace(mode))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(mode => mode, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void ApplyBoostPolicy(Power power, OmniPowerDefinition source)
    {
        var categories = (source.AllowedBoostSetCats ?? [])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        power.HasImportedBoostPolicy = HasSourceJsonValue(source.BoostInfo) || categories.Length > 0;
        power.AllowedBoostSetCategories = categories;
        if (!HasSourceJsonValue(source.BoostInfo))
            return;

        if (source.BoostInfo is not JObject info)
            throw new InvalidDataException($"Power '{power.FullName}' has a non-object boost_info value.");

        if (info["boostable"]?.Type == JTokenType.Boolean)
            power.BoostBoostable = info.Value<bool>("boostable");
        if (info["attuned"]?.Type == JTokenType.Boolean)
            power.BoostUsePlayerLevel = info.Value<bool>("attuned");
        power.BoostMinSlotLevel = ReadBoostLevel(info, "min_slot_level");
        power.BoostMaxSlotLevel = ReadBoostLevel(info, "max_slot_level");
        power.BoostMinimumUseLevel = ReadBoostLevel(info, "minimum_use_level");
        power.BoostMaximumUseLevel = ReadBoostLevel(info, "maximum_use_level");
        power.BoostMaxBoostLevel = ReadBoostLevel(info, "max_boost_level");
        power.LinkedGlobalBonusPowerNames = ReadLinkedGlobalBonuses(info);
        power.UnmodeledBoostInfoFields = new[]
            {
                "bonuses_ignore_exemplar",
                "ignores_level_differences",
                "catalyzes_to",
                "min_bonus_level"
            }
            .Where(name => name != "min_bonus_level"
                ? HasPlannerRelevantBoostValue(info[name])
                : ReadBoostLevel(info, name) is > 1)
            .ToArray();
    }

    private static bool HasPlannerRelevantBoostValue(JToken? token) => token?.Type switch
    {
        null or JTokenType.Null => false,
        JTokenType.Boolean => token.Value<bool>(),
        JTokenType.String => !string.IsNullOrWhiteSpace(token.Value<string>()),
        JTokenType.Array => token.HasValues,
        JTokenType.Object => token.HasValues,
        _ => true
    };

    private static int? ReadBoostLevel(JObject info, string name)
    {
        var token = info[name];
        return token == null || token.Type == JTokenType.Null ? null : token.Value<int?>();
    }

    private static IReadOnlyList<string> ReadLinkedGlobalBonuses(JObject info)
    {
        if (info["global_bonuses"] is not JToken token || token.Type != JTokenType.Array)
            return [];

        var names = new List<string>();
        foreach (var entry in token.Children())
        {
            var powerName = entry.Type switch
            {
                JTokenType.Array => entry.Values<string>().FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)),
                JTokenType.String => entry.Value<string>(),
                JTokenType.Object => entry.Value<string>("power") ??
                                     entry.Value<string>("bonus_power") ??
                                     entry.Value<string>("full_name") ??
                                     entry.Value<string>("name"),
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(powerName) &&
                !names.Contains(powerName, StringComparer.OrdinalIgnoreCase))
                names.Add(powerName);
        }
        return names;
    }

    private static bool HasSourceJsonValue(JToken? token) =>
        token != null && token.Type != JTokenType.Null;

    private static IReadOnlyCollection<string> ResolveOwningClassNames(IDatabase database, IPower power)
    {
        var classNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var className in power.AdvancedRequirements.GetIncludedClassNames())
        {
            classNames.Add(Archetype.NormalizeClassName(className));
        }

        if (!string.IsNullOrWhiteSpace(power.ForcedClass))
        {
            classNames.Add(Archetype.NormalizeClassName(power.ForcedClass));
        }

        return classNames.ToArray();
    }
}
