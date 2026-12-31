namespace MidsReborn.DatabaseBuilder.Core.DomainCompilation;

internal sealed class ProviderCompilationDiagnostics
{
    public int PowersUpdated { get; set; }
    public int UnknownEffectMappings { get; set; }
    public int UnknownAttribMappings { get; set; }
    public int KnownHiddenStatefulEffectMappings { get; set; }
    public int KnownUnsupportedEffectMappings { get; set; }
    public int UnknownModesPreserved { get; set; }
    public int PlannerModePayloadsAdded { get; set; }
    public int EffectGroupTagsPreserved { get; set; }
    public int TemplateFilterTagsMapped { get; set; }
    public int GlobalChanceModsMapped { get; set; }
    public int PowerLocalChanceModsMapped { get; set; }
    public int UnsupportedEffectFilters { get; set; }
    public int MissingModifierTableReferences { get; set; }
    public int ZeroValueTagCarrierEffectsSuppressed { get; set; }
    public int PvModeInferredFromTable { get; set; }
    public int PvTargetAuditEntries { get; set; }
    public int VectorDefenseTemplateOverrides { get; set; }
    public int VectorResistanceTemplateOverrides { get; set; }
    public int ScopedPowerEnhancementLegalityRebuilt { get; set; }
    public int ScopedPowerEnhancementLegalityChanged { get; set; }
    public int ScopedPowerEnhancementLegalityPreserved { get; set; }
    public int ScopedPowerEnhancementLegalityEmptyAfterRebuild { get; set; }
    public int ScopedPowerEnhancementLegalityUnresolvedAfterRebuild { get; set; }
    public int ScopedPowerEnhancementLegalityUnresolvedLabelCount { get; set; }
    public int BoostPowerLegalityRepairInspected { get; set; }
    public int BoostPowerLegalityRepairRebuilt { get; set; }
    public int BoostPowerLegalityRepairPreserved { get; set; }
    public int BoostPowerLegalityRepairUnresolved { get; set; }
    public int SetBonusPowerLegalityRepairInspected { get; set; }
    public int SetBonusPowerLegalityRepairCleared { get; set; }
    public int SetBonusPowerLegalityRepairAlreadyEmpty { get; set; }
    public int BoostSetBonusPowerLegalityRepairChanged { get; set; }
    public List<string> UnknownEffectMappingDetails { get; } = [];
    public List<string> UnknownAttribMappingDetails { get; } = [];
    public List<string> KnownHiddenStatefulEffectMappingDetails { get; } = [];
    public List<string> KnownUnsupportedEffectMappingDetails { get; } = [];
    public List<string> UnknownModeDetails { get; } = [];
    public List<string> PlannerModePayloadDetails { get; } = [];
    public List<string> ScopedPowerEnhancementLegalityDetails { get; } = [];
    public List<string> ScopedPowerEnhancementLegalityUnknownLabelDetails { get; } = [];
    public List<string> BoostSetBonusPowerLegalityRepairDetails { get; } = [];
    public List<string> EffectGroupTagDetails { get; } = [];
    public List<string> TemplateFilterTagDetails { get; } = [];
    public List<string> ChanceModMappingDetails { get; } = [];
    public List<string> UnsupportedEffectFilterDetails { get; } = [];
    public List<string> MissingModifierTableReferenceDetails { get; } = [];
    public List<string> ZeroValueTagCarrierDetails { get; } = [];
    public List<string> PvTargetGatingAuditDetails { get; } = [];
    public List<string> VectorTemplateSemanticOverrideDetails { get; } = [];

    public void AddLimited(ICollection<string> target, string value, int limit = 500)
    {
        if (string.IsNullOrWhiteSpace(value) || target.Count >= limit || target.Contains(value))
        {
            return;
        }

        target.Add(value);
    }
}
