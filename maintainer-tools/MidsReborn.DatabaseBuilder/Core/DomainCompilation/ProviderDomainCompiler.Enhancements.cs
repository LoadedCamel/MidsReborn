using System.Text.RegularExpressions;
using Mids_Reborn.Core.Base.Data_Classes;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;

using Mids_Reborn.Core;
using Mids_Reborn.Core.Omni;

namespace MidsReborn.DatabaseBuilder.Core.DomainCompilation;

internal sealed partial class ProviderDomainCompiler
{

    private static Dictionary<string, (int Index, IPower Power)> BuildPowerLookup(IDatabase database)
    {
        return (database.Power ?? [])
            .Select((power, index) => new { power, index })
            .Where(item => item.power != null && !string.IsNullOrWhiteSpace(item.power.FullName))
            .GroupBy(item => CanonicalizeOmniFullName(item.power!.FullName), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => (group.First().index, group.First().power!),
                StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, int> BuildEnhancementClassLookup(IDatabase database)
    {
        var lookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var enhancementClasses = database.EnhancementClasses ?? Array.Empty<Enums.sEnhClass>();
        for (var index = 0; index < enhancementClasses.Length; index++)
        {
            var enhClass = enhancementClasses[index];
            AddLookup(lookup, enhClass.Name, index);
            AddLookup(lookup, enhClass.ShortName, index);
            AddLookup(lookup, enhClass.ClassID, index);
        }

        return lookup;
    }

    private static void AddLookup(IDictionary<string, int> lookup, string value, int id)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var normalized = NormalizeLookupKey(value);
        if (!lookup.ContainsKey(normalized))
        {
            lookup[normalized] = id;
        }
    }

    private static string NormalizeLookupKey(string value)
    {
        return Regex.Replace(value ?? string.Empty, @"[^A-Za-z0-9]+", string.Empty).Trim().ToLowerInvariant();
    }

    private static bool IsBoostScheduleEffect(IEffect effect)
    {
        return effect != null &&
               !string.IsNullOrWhiteSpace(effect.ModifierTable) &&
               effect.ModifierTable.Contains("_Boosts_", StringComparison.OrdinalIgnoreCase);
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;
    }

    private static Enums.eEnhance MapEnhanceFromEffect(IEffect effect)
    {
        return effect == null ? Enums.eEnhance.None : EnhancementEffectMapper.MapEnhanceFromEffect(effect);
    }

    private static ClassicEnhancementSourceVariantMetadata BuildClassicEnhancementSourceVariantMetadata(
        OmniEnhancementDefinition source,
        string sourceKey)
    {
        var normalizedTier = ClassicEnhancementVariantResolver.NormalizeTier(source.EnhancementType);
        var descriptor = ClassicEnhancementVariantResolver.BuildOriginDescriptor(
            source.Name,
            sourceKey,
            string.Empty,
            normalizedTier);

        return new ClassicEnhancementSourceVariantMetadata
        {
            SourceKey = sourceKey,
            Name = source.Name,
            Tier = source.EnhancementType,
            NormalizedTier = normalizedTier,
            DisplayName = source.DisplayName,
            Icon = source.Icon,
            Flavor = ClassicEnhancementVariantResolver.BuildFlavor(descriptor, normalizedTier),
            PrimaryOrigin = descriptor.PrimaryOrigin,
            SecondaryOrigin = descriptor.SecondaryOrigin,
            HasExplicitPrimaryOrigin = descriptor.HasExplicitPrimaryOrigin,
            CompatibleOrigins = descriptor.CompatibleOrigins.ToList()
        };
    }

    private static Recipe.RecipeRarity MapRecipeRarity(string rarityName)
    {
        var normalized = Regex.Replace(rarityName ?? string.Empty, "[^a-zA-Z0-9]+", string.Empty)
            .ToLowerInvariant();

        return normalized switch
        {
            "common" => Recipe.RecipeRarity.Common,
            "uncommon" => Recipe.RecipeRarity.Uncommon,
            "rare" => Recipe.RecipeRarity.Rare,
            "veryrare" => Recipe.RecipeRarity.UltraRare,
            "ultrarare" => Recipe.RecipeRarity.UltraRare,
            "archetype" => Recipe.RecipeRarity.Rare,
            "superiorarchetype" => Recipe.RecipeRarity.UltraRare,
            "winterpackseries" => Recipe.RecipeRarity.Rare,
            "superiorwinterpackseries" => Recipe.RecipeRarity.UltraRare,
            _ => Recipe.RecipeRarity.Common
        };
    }

    private static Salvage.SalvageOrigin MapSalvageOrigin(IEnumerable<string> workshops)
    {
        var values = workshops.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
        var hasTech = values.Any(value => value.Contains("Tech", StringComparison.OrdinalIgnoreCase));
        var hasMagic = values.Any(value => value.Contains("Arcane", StringComparison.OrdinalIgnoreCase) || value.Contains("Magic", StringComparison.OrdinalIgnoreCase));
        return hasTech && !hasMagic
            ? Salvage.SalvageOrigin.Tech
            : hasMagic && !hasTech
                ? Salvage.SalvageOrigin.Magic
                : Salvage.SalvageOrigin.Special;
    }

    private static int ParseInt(string? value)
    {
        return int.TryParse(value, out var parsed) ? parsed : 0;
    }

    private static string GetEnhancementUidFromReward(string enhancementReward)
    {
        if (string.IsNullOrWhiteSpace(enhancementReward))
        {
            return string.Empty;
        }

        var segments = enhancementReward.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 0 ? string.Empty : segments[^1];
    }
}
