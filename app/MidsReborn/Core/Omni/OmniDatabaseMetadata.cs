using System;
using System.Collections.Generic;
using System.Linq;
using Mids_Reborn.Core;
using Mids_Reborn.Core.PlannerRulesets;
using Newtonsoft.Json.Linq;

namespace Mids_Reborn.Core.Omni;

public enum OmniDatabaseImportSource
{
    Unknown = 0,
    Omni = 1
}

public enum OmniDataProviderId
{
    Unknown = 0,
    OmniHomecoming = 1,
    OmniRebirth = 2,
    OmniThunderspy = 3
}

public enum PlannerRulesetId
{
    Legacy = 0,
    Homecoming = 1,
    Ourodev = 2
}

public sealed class OmniDatabaseMetadata
{
    public OmniDatabaseImportSource ImportSource { get; set; } = OmniDatabaseImportSource.Unknown;
    public OmniDataProviderId DataProviderId { get; set; } = OmniDataProviderId.Unknown;
    public PlannerRulesetId PlannerRulesetId { get; set; } = PlannerRulesetId.Legacy;
    public int PlannerRulesetVersion { get; set; }
    public bool HasCanonicalOmniPlannerMath { get; set; }
    public Dictionary<string, OmniClassAttributeTable> ClassAttributes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public BuildProgressionMetadata BuildProgression { get; set; } = new();
    public EnhancementImportMetadata EnhancementImport { get; set; } = new();
}

public sealed class EnhancementImportMetadata
{
    public string SourceRoot { get; set; } = string.Empty;
    public string SourceVersionStamp { get; set; } = string.Empty;
    public JToken? EnhancementDiversification { get; set; }
    public JToken? EnhancementEffectiveness { get; set; }
    public JToken? EnhancementExemplarScaling { get; set; }
    public JToken? EnhancementSetGroups { get; set; }
    public JToken? SetConversions { get; set; }
    public Dictionary<string, string> EnhancementSourceCategories { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> EnhancementSourceDisplayNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> EnhancementSourceFamilies { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> EnhancementSourceIcons { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> EnhancementSetSourceKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> EnhancementSetSourceGroups { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> EnhancementSetSourceIcons { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> EnhancementSetSourceRarityNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> SpecialFamilyCrosswalk { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> BoostPowerAliasCrosswalk { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> SetBonusPowerAliasCrosswalk { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> EnhancementAliasCrosswalk { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> EnhancementSetAliasCrosswalk { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> RecipeAliasCrosswalk { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> SalvageAliasCrosswalk { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ClassicEnhancementCanonicalBySourceKey { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ClassicEnhancementCanonicalByName { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ClassicEnhancementFoldKeys { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ClassicEnhancementSourceVariantMetadata> ClassicEnhancementSourcesByName { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<string>> ClassicEnhancementSourceNamesByCanonicalName { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> CategoryOnlyBoostPowerFullNames { get; set; } = [];
    public List<string> UnresolvedPowerLinks { get; set; } = [];
    public List<string> UnresolvedIconAliases { get; set; } = [];
    public List<string> UnconsumedBonusRequirements { get; set; } = [];
    public List<string> DeferredPowerPolicies { get; set; } = [];
    public List<string> ClassicEnhancementFoldAudit { get; set; } = [];

    private EnhancementImportMetadata CloneForRuntime()
    {
        var source = this;
        return new EnhancementImportMetadata
        {
            SourceRoot = source.SourceRoot,
            SourceVersionStamp = source.SourceVersionStamp,
            EnhancementDiversification = source.EnhancementDiversification?.DeepClone(),
            EnhancementEffectiveness = source.EnhancementEffectiveness?.DeepClone(),
            EnhancementExemplarScaling = source.EnhancementExemplarScaling?.DeepClone(),
            EnhancementSetGroups = source.EnhancementSetGroups?.DeepClone(),
            SetConversions = source.SetConversions?.DeepClone(),
            EnhancementSourceCategories = new Dictionary<string, string>(source.EnhancementSourceCategories, StringComparer.OrdinalIgnoreCase),
            EnhancementSourceDisplayNames = new Dictionary<string, string>(source.EnhancementSourceDisplayNames, StringComparer.OrdinalIgnoreCase),
            EnhancementSourceFamilies = new Dictionary<string, string>(source.EnhancementSourceFamilies, StringComparer.OrdinalIgnoreCase),
            EnhancementSourceIcons = new Dictionary<string, string>(source.EnhancementSourceIcons, StringComparer.OrdinalIgnoreCase),
            EnhancementSetSourceKeys = new Dictionary<string, string>(source.EnhancementSetSourceKeys, StringComparer.OrdinalIgnoreCase),
            EnhancementSetSourceGroups = new Dictionary<string, string>(source.EnhancementSetSourceGroups, StringComparer.OrdinalIgnoreCase),
            EnhancementSetSourceIcons = new Dictionary<string, string>(source.EnhancementSetSourceIcons, StringComparer.OrdinalIgnoreCase),
            EnhancementSetSourceRarityNames = new Dictionary<string, string>(source.EnhancementSetSourceRarityNames, StringComparer.OrdinalIgnoreCase),
            SpecialFamilyCrosswalk = new Dictionary<string, string>(source.SpecialFamilyCrosswalk, StringComparer.OrdinalIgnoreCase),
            BoostPowerAliasCrosswalk = new Dictionary<string, string>(source.BoostPowerAliasCrosswalk, StringComparer.OrdinalIgnoreCase),
            SetBonusPowerAliasCrosswalk = new Dictionary<string, string>(source.SetBonusPowerAliasCrosswalk, StringComparer.OrdinalIgnoreCase),
            EnhancementAliasCrosswalk = new Dictionary<string, string>(source.EnhancementAliasCrosswalk, StringComparer.OrdinalIgnoreCase),
            EnhancementSetAliasCrosswalk = new Dictionary<string, string>(source.EnhancementSetAliasCrosswalk, StringComparer.OrdinalIgnoreCase),
            RecipeAliasCrosswalk = new Dictionary<string, string>(source.RecipeAliasCrosswalk, StringComparer.OrdinalIgnoreCase),
            SalvageAliasCrosswalk = new Dictionary<string, string>(source.SalvageAliasCrosswalk, StringComparer.OrdinalIgnoreCase),
            ClassicEnhancementCanonicalBySourceKey = new Dictionary<string, string>(source.ClassicEnhancementCanonicalBySourceKey, StringComparer.OrdinalIgnoreCase),
            ClassicEnhancementCanonicalByName = new Dictionary<string, string>(source.ClassicEnhancementCanonicalByName, StringComparer.OrdinalIgnoreCase),
            ClassicEnhancementFoldKeys = new Dictionary<string, string>(source.ClassicEnhancementFoldKeys, StringComparer.OrdinalIgnoreCase),
            ClassicEnhancementSourcesByName = source.ClassicEnhancementSourcesByName.ToDictionary(
                pair => pair.Key,
                pair => new ClassicEnhancementSourceVariantMetadata
                {
                    SourceKey = pair.Value.SourceKey,
                    Name = pair.Value.Name,
                    Tier = pair.Value.Tier,
                    NormalizedTier = pair.Value.NormalizedTier,
                    DisplayName = pair.Value.DisplayName,
                    Icon = pair.Value.Icon,
                    Flavor = pair.Value.Flavor,
                    PrimaryOrigin = pair.Value.PrimaryOrigin,
                    SecondaryOrigin = pair.Value.SecondaryOrigin,
                    HasExplicitPrimaryOrigin = pair.Value.HasExplicitPrimaryOrigin,
                    CompatibleOrigins = pair.Value.CompatibleOrigins?.ToList() ?? []
                },
                StringComparer.OrdinalIgnoreCase),
            ClassicEnhancementSourceNamesByCanonicalName = source.ClassicEnhancementSourceNamesByCanonicalName.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.ToList(),
                StringComparer.OrdinalIgnoreCase),
            CategoryOnlyBoostPowerFullNames = source.CategoryOnlyBoostPowerFullNames.ToList(),
            UnresolvedPowerLinks = source.UnresolvedPowerLinks.ToList(),
            UnresolvedIconAliases = source.UnresolvedIconAliases.ToList(),
            UnconsumedBonusRequirements = source.UnconsumedBonusRequirements.ToList(),
            DeferredPowerPolicies = source.DeferredPowerPolicies.ToList(),
            ClassicEnhancementFoldAudit = source.ClassicEnhancementFoldAudit.ToList()
        };
    }

    public EnhancementImportMetadata CreateCompactRuntimeCopy()
    {
        var metadata = CloneForRuntime();
        // These source documents are used while compiling and auditing enhancements. Runtime
        // consumers use the compiled dictionaries above, so retaining the complete JSON trees
        // duplicates hundreds of thousands of JToken nodes without adding planner behavior.
        metadata.EnhancementSetGroups = null;
        metadata.SetConversions = null;
        metadata.UnresolvedPowerLinks.Clear();
        metadata.UnresolvedIconAliases.Clear();
        metadata.UnconsumedBonusRequirements.Clear();
        metadata.DeferredPowerPolicies.Clear();
        metadata.ClassicEnhancementFoldAudit.Clear();
        return metadata;
    }
}

public sealed class ClassicEnhancementSourceVariantMetadata
{
    public string SourceKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Tier { get; set; } = string.Empty;
    public string NormalizedTier { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public string Flavor { get; set; } = string.Empty;
    public string PrimaryOrigin { get; set; } = string.Empty;
    public string SecondaryOrigin { get; set; } = string.Empty;
    public bool HasExplicitPrimaryOrigin { get; set; }
    public List<string> CompatibleOrigins { get; set; } = [];
}
