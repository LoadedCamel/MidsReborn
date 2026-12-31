using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Omni;
using Mids_Reborn.Core.PlannerRulesets;
using System.Text.RegularExpressions;
using static Mids_Reborn.Core.Expressions;

namespace Mids_Reborn.Core.Base.Data_Classes
{
    public class Effect : IEffect, IComparable, ICloneable
    {
        private const string AdvancedConditionsMarker = "MRB_ADVANCED_EFFECT_CONDITIONS";
        private const string ModePayloadMarker = "MRB_EFFECT_MODE_PAYLOAD";
        private const string EffectTagsMarker = "MRB_EFFECT_TAGS";
        private const string OmniSourceMarker = "MRB_EFFECT_OMNI_SOURCE";
        private const string CombatModFlagsMarker = "MRB_EFFECT_COMBAT_MOD_FLAGS";
        private const string GrantBoostedMarker = "MRB_EFFECT_GRANT_BOOSTED";
        private const string IgnoreStrengthMarker = "MRB_EFFECT_IGNORE_STRENGTH";
        private const string StackPolicyMarker = "MRB_EFFECT_STACK_POLICY";
        private const string ApplicationPeriodMarker = "MRB_EFFECT_APPLICATION_PERIOD";
        private const string OwnedPetRecipientMarker = "MRB_EFFECT_OWNED_PET_RECIPIENT";
        private const string NamedEmitterPowersMarker = "MRB_EFFECT_NAMED_EMITTER_POWERS";
        private const string OptionalMetadataEnvelopeMarker = "MRB_EFFECT_OPTIONAL_METADATA_ENVELOPE";
        private const int OptionalMetadataEnvelopeVersion = 1;
        private static readonly Regex UidClassRegex = new("arch source(.owner)?> (Class_[^ ]*)", RegexOptions.IgnoreCase);
        private static readonly PlannerMode[] InherentPlannerModes =
        [
            PlannerMode.Assassination,
            PlannerMode.StalkerHidden,
            PlannerMode.Containment,
            PlannerMode.CriticalHit,
            PlannerMode.Domination,
            PlannerMode.Scourge,
            PlannerMode.PackMentality
        ];

        private IPower? power;
        private bool _publishedRuntimeDefinition;

        // Only calculation copies carry these values. Published catalog effects
        // retain the default state and reject writes through the accessors below.
        private EffectEvaluationState _evaluation;

        private struct EffectEvaluationState
        {
            public float Magnitude;
            public float Duration;
            public ProcEvaluationLineage ProcLineage;
            public PlannerResolvedEffectKind ResolvedKind;
            public bool? CombatSettingIncluded;
            public PlannerBuildRecipientKind? Recipient;
            public PlannerBuildRecipientContext? RecipientContext;
        }

        private static string FormatChancePercent(float probability)
        {
            return $"{DisplayValueFormatter.FormatPercentFromScale(probability, probability >= 0.975f ? 1 : 0)}%";
        }

        public double Rand => new Random().NextDouble();

        public Effect()
        {
            Validated = false;
            BaseProbability = 1f;
            Expressions = new Expressions();
            Reward = string.Empty;
            EffectClass = Enums.eEffectClass.Primary;
            EffectType = Enums.eEffectType.None;
            DisplayPercentageOverride = Enums.eOverrideBoolean.NoOverride;
            DamageType = Enums.eDamage.None;
            MezType = Enums.eMez.None;
            ETModifies = Enums.eEffectType.None;
            Summon = string.Empty;
            Stacking = Enums.eStacking.No;
            Suppression = Enums.eSuppress.None;
            Buffable = true;
            Resistible = true;
            UIDClassName = string.Empty;
            nIDClassName = -1;
            PvMode = Enums.ePvX.Any;
            ToWho = Enums.eToWho.Unspecified;
            AttribType = Enums.eAttribType.Magnitude;
            Aspect = Enums.eAspect.Str;
            ModifierTable = "Melee_Ones";
            PowerFullName = string.Empty;
            Absorbed_PowerType = Enums.ePowerType.Auto_;
            Absorbed_Power_nID = -1;
            Absorbed_Class_nID = -1;
            Absorbed_EffectID = -1;
            Override = string.Empty;
            buffMode = Enums.eBuffMode.Normal;
            Special = string.Empty;
            EffectId = "Ones";
            EffectTags = [];
            OmniSource = string.Empty;
            NamedEmitterPowerNames = [];
            GrantBoosted = false;
            StackPolicy = ImportedStackPolicy.Default;
            ModeName = string.Empty;
            ModeId = -1;
            ModeFlag = Enums.eModeFlags.None;
            RevokedPower = string.Empty;
            AdvancedConditions = new AdvancedConditionSet();
        }

        public Effect(IPower power) : this()
        {
            this.power = power;
        }

        public Effect(BinaryReader reader) : this()
        {
            PowerFullName = reader.ReadString();
            UniqueID = reader.ReadInt32();
            EffectClass = (Enums.eEffectClass)reader.ReadInt32();
            EffectType = (Enums.eEffectType)reader.ReadInt32();
            DamageType = (Enums.eDamage)reader.ReadInt32();
            MezType = (Enums.eMez)reader.ReadInt32();
            ETModifies = (Enums.eEffectType)reader.ReadInt32();
            Summon = reader.ReadString();
            DelayedTime = reader.ReadSingle();
            Ticks = reader.ReadInt32();
            Stacking = (Enums.eStacking)reader.ReadInt32();
            BaseProbability = reader.ReadSingle();
            Suppression = (Enums.eSuppress)reader.ReadInt32();
            Buffable = reader.ReadBoolean();
            Resistible = reader.ReadBoolean();
            _ = (Enums.eSpecialCase)reader.ReadInt32();
            VariableModifiedOverride = reader.ReadBoolean();
            IgnoreScaling = reader.ReadBoolean();
            PvMode = (Enums.ePvX)reader.ReadInt32();
            ToWho = (Enums.eToWho)reader.ReadInt32();
            DisplayPercentageOverride = (Enums.eOverrideBoolean)reader.ReadInt32();
            Scale = reader.ReadSingle();
            nMagnitude = reader.ReadSingle();
            nDuration = reader.ReadSingle();
            AttribType = (Enums.eAttribType)reader.ReadInt32();
            Aspect = (Enums.eAspect)reader.ReadInt32();
            ModifierTable = reader.ReadString();
            NearGround = reader.ReadBoolean();
            CancelOnMiss = reader.ReadBoolean();
            RequiresToHitCheck = reader.ReadBoolean();
            UIDClassName = reader.ReadString();
            nIDClassName = reader.ReadInt32();

            //MagnitudeExpression = reader.ReadString();

            //AssignExpression(MagnitudeExpression);
            // Here we create the instance of the Expression class and read the data back;

            Expressions = new Expressions
            {
                Duration = reader.ReadString(),
                Magnitude = reader.ReadString(),
                Probability = reader.ReadString()
            };

            Reward = reader.ReadString();
            EffectId = reader.ReadString();
            IgnoreED = reader.ReadBoolean();
            Override = reader.ReadString();
            ProcsPerMinute = reader.ReadSingle();
            var conditionalCount = reader.ReadInt32();
            for (var cIndex = 0; cIndex < conditionalCount; cIndex++)
            {
                _ = reader.ReadString();
                _ = reader.ReadString();
            }

            AdvancedConditions = new AdvancedConditionSet();
            if (!TryReadOptionalMetadataEnvelope(reader))
            {
                ReadOptionalMetadata(reader);
            }

            NormalizeConditionState();
        }

        private Effect(IEffect template) : this()
        {
            if (template is Effect evaluatedSource)
                _evaluation = evaluatedSource._evaluation;
            PowerFullName = template.PowerFullName;
            power = template.GetPower();
            Enhancement = template.Enhancement;
            UniqueID = template.UniqueID;
            EffectClass = template.EffectClass;
            EffectType = template.EffectType;
            DisplayPercentageOverride = template.DisplayPercentageOverride;
            DamageType = template.DamageType;
            MezType = template.MezType;
            ETModifies = template.ETModifies;
            Summon = template.Summon;
            Ticks = template.Ticks;
            ApplicationPeriodSeconds = template is Effect sourceEffect
                ? sourceEffect.ApplicationPeriodSeconds
                : 0f;
            DelayedTime = template.DelayedTime;
            Stacking = template.Stacking;
            BaseProbability = template.BaseProbability;
            Suppression = template.Suppression;
            Buffable = template.Buffable;
            Resistible = template.Resistible;
            VariableModifiedOverride = template.VariableModifiedOverride;
            IgnoreScaling = template.IgnoreScaling;
            IgnoreStrength = template.IgnoreStrength;
            isEnhancementEffect = template.isEnhancementEffect;
            PvMode = template.PvMode;
            ToWho = template.ToWho;
            Scale = template.Scale;
            nMagnitude = template.nMagnitude;
            nDuration = template.nDuration;
            AttribType = template.AttribType;
            Aspect = template.Aspect;
            ModifierTable = template.ModifierTable;
            NearGround = template.NearGround;
            CancelOnMiss = template.CancelOnMiss;
            ProcsPerMinute = template.ProcsPerMinute;
            Absorbed_Duration = template.Absorbed_Duration;
            PseudoPetRecurrence = template.PseudoPetRecurrence;
            Absorbed_Effect = template.Absorbed_Effect;
            Absorbed_PowerType = template.Absorbed_PowerType;
            Absorbed_Class_nID = template.Absorbed_Class_nID;
            Absorbed_Interval = template.Absorbed_Interval;
            Absorbed_EffectID = template.Absorbed_EffectID;
            buffMode = template.buffMode;
            if (template is not Effect)
            {
                Math_Duration = template.Math_Duration;
                Math_Mag = template.Math_Mag;
            }
            RequiresToHitCheck = template.RequiresToHitCheck;
            UIDClassName = template.UIDClassName;
            nIDClassName = template.nIDClassName;

            //MagnitudeExpression = template.MagnitudeExpression;

            Expressions = new Expressions
            {
                Duration = template.Expressions?.Duration ?? string.Empty,
                Magnitude = template.Expressions?.Magnitude ?? string.Empty,
                Probability = template.Expressions?.Probability ?? string.Empty
            };
            Reward = template.Reward;
            EffectId = template.EffectId;
            EffectTags = template.EffectTags?.ToList() ?? [];
            OmniSource = template.OmniSource;
            NamedEmitterPowerNames = template is Effect namedSource ? namedSource.NamedEmitterPowerNames.ToArray() : [];
            IncludesOwnedPets = template is Effect petSourceEffect && petSourceEffect.IncludesOwnedPets;
            GrantBoosted = template.GrantBoosted;
            StackPolicy = template is Effect stackEffect
                ? stackEffect.StackPolicy
                : ImportedStackPolicy.Default;
            UseCombatModMagnitude = template.UseCombatModMagnitude;
            UseCombatModDuration = template.UseCombatModDuration;
            ProcContributionFlags = template is Effect concreteEffect
                ? concreteEffect.ProcContributionFlags
                : ProcContributionFlags.None;
            IgnoreED = template.IgnoreED;
            Override = template.Override;
            ModeName = template.ModeName;
            ModeId = template.ModeId;
            ModeFlag = template.ModeFlag;
            RevokedPower = template.RevokedPower;
            AdvancedConditions = template.AdvancedConditions?.Clone() ?? new AdvancedConditionSet();
            NormalizeConditionState();
        }

        private int? SummonId { get; set; }

        private int? OverrideId { get; set; }

        private string _catalogMagnitudeExpression;
        public string MagnitudeExpression
        {
            get => _catalogMagnitudeExpression;
            set { ThrowIfPublishedEvaluationState(); _catalogMagnitudeExpression = value; }
        }

        private Expressions _catalogExpressions;
        public Expressions Expressions
        {
            get => _publishedRuntimeDefinition ? new Expressions { Duration = _catalogExpressions.Duration, Magnitude = _catalogExpressions.Magnitude, Probability = _catalogExpressions.Probability } : _catalogExpressions;
            set { ThrowIfPublishedEvaluationState(); _catalogExpressions = value; }
        }

        private AdvancedConditionSet _catalogAdvancedConditions;
        public AdvancedConditionSet AdvancedConditions
        {
            get => _publishedRuntimeDefinition ? _catalogAdvancedConditions.Clone() : _catalogAdvancedConditions;
            set { ThrowIfPublishedEvaluationState(); _catalogAdvancedConditions = value; }
        }

        private string _catalogOmniSource;
        public string OmniSource
        {
            get => _catalogOmniSource;
            set { ThrowIfPublishedEvaluationState(); _catalogOmniSource = value; }
        }
        private string[] _namedEmitterPowerNames = [];
        public string[] NamedEmitterPowerNames
        {
            get => _namedEmitterPowerNames.ToArray();
            set { ThrowIfPublishedEvaluationState(); _namedEmitterPowerNames = value?.ToArray() ?? []; }
        }
        private bool _catalogIncludesOwnedPets;
        public bool IncludesOwnedPets
        {
            get => _catalogIncludesOwnedPets;
            set { ThrowIfPublishedEvaluationState(); _catalogIncludesOwnedPets = value; }
        }
        private bool _catalogGrantBoosted;
        public bool GrantBoosted
        {
            get => _catalogGrantBoosted;
            set { ThrowIfPublishedEvaluationState(); _catalogGrantBoosted = value; }
        }
        private ImportedStackPolicy _catalogStackPolicy;
        internal ImportedStackPolicy StackPolicy
        {
            get => _catalogStackPolicy;
            set { ThrowIfPublishedEvaluationState(); _catalogStackPolicy = value; }
        }
        private bool _catalogUseCombatModMagnitude;
        public bool UseCombatModMagnitude
        {
            get => _catalogUseCombatModMagnitude;
            set { ThrowIfPublishedEvaluationState(); _catalogUseCombatModMagnitude = value; }
        }
        private bool _catalogUseCombatModDuration;
        public bool UseCombatModDuration
        {
            get => _catalogUseCombatModDuration;
            set { ThrowIfPublishedEvaluationState(); _catalogUseCombatModDuration = value; }
        }
        private ProcContributionFlags _catalogProcContributionFlags;
        internal ProcContributionFlags ProcContributionFlags
        {
            get => _catalogProcContributionFlags;
            set { ThrowIfPublishedEvaluationState(); _catalogProcContributionFlags = value; }
        }
        internal ProcEvaluationLineage ProcEvaluationLineage
        {
            get => _evaluation.ProcLineage;
            set
            {
                ThrowIfPublishedEvaluationState();
                _evaluation.ProcLineage = value;
            }
        }

        internal PlannerResolvedEffectKind ResolvedEffectKind
        {
            get => _evaluation.ResolvedKind;
            set
            {
                ThrowIfPublishedEvaluationState();
                _evaluation.ResolvedKind = value;
            }
        }
        // An assembly copy can carry its owner build's evaluated combat setting.
        // This is transient calculation state, never catalog or package data.
        internal bool? ResolvedCombatSettingIncluded
        {
            get => _evaluation.CombatSettingIncluded;
            set
            {
                ThrowIfPublishedEvaluationState();
                _evaluation.CombatSettingIncluded = value;
            }
        }

        private float _catalogProcsPerMinute;
        public float ProcsPerMinute
        {
            get => _catalogProcsPerMinute;
            set { ThrowIfPublishedEvaluationState(); _catalogProcsPerMinute = value; }
        }

        private bool _catalogCancelOnMiss;
        public bool CancelOnMiss
        {
            get => _catalogCancelOnMiss;
            set { ThrowIfPublishedEvaluationState(); _catalogCancelOnMiss = value; }
        }

        private float ActualProbability
        {
            get
            {
                return DatabaseAPI.GetServerRulesProfile()
                    .EvaluateProcProbability(
                        BuildEvaluationScope.Current is { } evaluation ? evaluation.Character : MidsContext.Character,
                        power,
                        this,
                        BaseProbability);
            }
        }

        public float MinProcChance => DatabaseAPI.GetServerRulesProfile().GetMinProcChance(ProcsPerMinute);
        public float MaxProcChance => DatabaseAPI.GetServerRulesProfile().GetMaxProcChance(ProcsPerMinute);

        public float Probability
        {
            get
            {
                if (!DatabaseAPI.GetServerRulesProfile().ShouldIncludePlannerEffect(power, this))
                {
                    return 0f;
                }

                if (!string.IsNullOrWhiteSpace(Expressions.Probability))
                {
                    var retValue = Parse(this, ExpressionType.Probability, out var error);
                    return error.Found ? 0 : Math.Max(0, Math.Min(1, retValue));
                }

                return ActualProbability;
            }

            set => BaseProbability = value;
        }

        public float Mag
        {
            get
            {
                return (EffectType == Enums.eEffectType.Damage ? -1 : 1) * AttribType switch
                {
                    Enums.eAttribType.Magnitude => Scale * nMagnitude * DatabaseAPI.GetModifier(this),
                    Enums.eAttribType.Duration => nMagnitude,
                    Enums.eAttribType.Expression when !string.IsNullOrWhiteSpace(Expressions.Magnitude) => Parse(this, ExpressionType.Magnitude, out _),
                    Enums.eAttribType.Expression => Scale * nMagnitude,
                    _ => 0
                };
            }
        }

        public float BuffedMag => Math.Abs(Math_Mag) > float.Epsilon ? Math_Mag : Mag;

        public float MagPercent => !DisplayPercentage ? BuffedMag : BuffedMag * 100f;

        public float Duration
        {
            get
            {
                return AttribType switch
                {
                    Enums.eAttribType.Magnitude => Math.Abs(Math_Duration) > 0.01 ? Math_Duration : nDuration,
                    Enums.eAttribType.Expression when !string.IsNullOrWhiteSpace(Expressions.Duration) => Parse(this, ExpressionType.Duration, out _),
                    Enums.eAttribType.Expression or Enums.eAttribType.Magnitude => Math.Abs(Math_Duration) > 0.01 ? Math_Duration : nDuration,
                    Enums.eAttribType.Duration => Math.Abs(Math_Duration) <= 0.01 ? Scale * DatabaseAPI.GetModifier(this) : Math_Duration,
                    _ => 0
                };
            }
        }

        public bool DisplayPercentage
        {
            //Computed at display-time unless an override has been set
            get
            {
                bool flag;
                switch (DisplayPercentageOverride)
                {
                    case Enums.eOverrideBoolean.TrueOverride:
                        flag = true;
                        break;
                    case Enums.eOverrideBoolean.FalseOverride:
                        flag = false;
                        break;
                    default:
                        if (EffectType is Enums.eEffectType.SilentKill or Enums.eEffectType.Mez or Enums.eEffectType.MezProtect)
                        {
                            flag = false;
                            break;
                        }

                        switch (Aspect)
                        {
                            case Enums.eAspect.Max:
                                if (EffectType is Enums.eEffectType.HitPoints or Enums.eEffectType.Absorb or Enums.eEffectType.Endurance or Enums.eEffectType.SpeedRunning or Enums.eEffectType.SpeedJumping or Enums.eEffectType.SpeedFlying)
                                    return false;
                                break;
                            case Enums.eAspect.Abs:
                                return false;
                            case Enums.eAspect.Cur:
                                if (EffectType is Enums.eEffectType.Mez or Enums.eEffectType.MezProtect or Enums.eEffectType.StealthRadius or Enums.eEffectType.StealthRadiusPlayer)
                                    return false;
                                break;
                        }

                        flag = true;
                        break;
                }

                return flag;
            }
        }

        public bool VariableModified
        {
            get
            {
                bool flag;
                if (VariableModifiedOverride)
                {
                    flag = false;
                }
                else
                {
                    var ps = power?.GetPowerSet();
                    var isPlannerVariablePower = power != null &&
                                                 Mids_Reborn.Core.DatabaseSessions.DatabaseSessionManager.Instance.Current.RuntimePlannerState
                                                     .IsVariablePlannerPower(power.FullName);
                    if (ps != null)
                        if (ps.nArchetype > -1)
                        {
                            if (!DatabaseAPI.Database.Classes[ps.nArchetype].Playable)
                                return false;
                        }
                        else if (ps.SetType is Enums.ePowerSetType.None or Enums.ePowerSetType.Accolade or Enums.ePowerSetType.Pet or Enums.ePowerSetType.SetBonus ||
                                 (ps.SetType == Enums.ePowerSetType.Temp && !isPlannerVariablePower))
                        {
                            return false;
                        }

                    if ((EffectType == Enums.eEffectType.EntCreate) & (ToWho == Enums.eToWho.Target) & PlannerStackRules.SupportsVariableCopyScaling(this) & !IgnoreScaling)
                    {
                        flag = true;
                    }
                    else if ((EffectType == Enums.eEffectType.DamageBuff) & (ToWho == Enums.eToWho.Target) & PlannerStackRules.SupportsVariableCopyScaling(this) & !IgnoreScaling)
                    {
                        flag = true;
                    }
                    else
                    {
                        if (power != null)
                        {
                            for (var index = 0; index <= power.Effects.Length - 1; ++index)
                            {
                                if ((power.Effects[index].EffectType == Enums.eEffectType.EntCreate) & (power.Effects[index].ToWho == Enums.eToWho.Target) & PlannerStackRules.SupportsVariableCopyScaling(power.Effects[index]))
                                {
                                    return false;
                                }
                            }
                        }

                        flag = ToWho == Enums.eToWho.Self && PlannerStackRules.SupportsVariableCopyScaling(this);
                    }
                }

                return flag;
            }
            set { }
        }

        public bool InherentSpecial => InherentPlannerModes.Any(HasSourceModeCondition);

        public bool InherentSpecial2 => HasSourceModeCondition(PlannerMode.Assassination) ||
                                        HasSourceModeCondition(PlannerMode.Containment) ||
                                        HasSourceModeCondition(PlannerMode.CriticalHit) ||
                                        HasSourceModeCondition(PlannerMode.Domination) ||
                                        HasSourceModeCondition(PlannerMode.Scourge) ||
                                        HasSourceModeCondition(PlannerMode.PackMentality);

        public bool HasConditions => AdvancedConditions is { Rows.Count: > 0 };

        public string ConditionIdentity => HasConditions
            ? AdvancedConditionCompiler.Compile(AdvancedConditions)
            : string.Empty;

        private bool _catalogIgnoreScaling;
        public bool IgnoreScaling
        {
            get => _catalogIgnoreScaling;
            set { ThrowIfPublishedEvaluationState(); _catalogIgnoreScaling = value; }
        }

        private bool _catalogIgnoreStrength;
        public bool IgnoreStrength
        {
            get => _catalogIgnoreStrength;
            set { ThrowIfPublishedEvaluationState(); _catalogIgnoreStrength = value; }
        }

        private float _catalogBaseProbability;
        public float BaseProbability
        {
            get => _catalogBaseProbability;
            set { ThrowIfPublishedEvaluationState(); _catalogBaseProbability = value; }
        }

        private bool _catalogIgnoreED;
        public bool IgnoreED
        {
            get => _catalogIgnoreED;
            set { ThrowIfPublishedEvaluationState(); _catalogIgnoreED = value; }
        }

        private string _catalogReward;
        public string Reward
        {
            get => _catalogReward;
            set { ThrowIfPublishedEvaluationState(); _catalogReward = value; }
        }

        private string _catalogEffectId;
        public string EffectId
        {
            get => _catalogEffectId;
            set { ThrowIfPublishedEvaluationState(); _catalogEffectId = value; }
        }

        private List<string> _catalogEffectTags;
        public List<string> EffectTags
        {
            get => _publishedRuntimeDefinition ? new List<string>(_catalogEffectTags) : _catalogEffectTags;
            set { ThrowIfPublishedEvaluationState(); _catalogEffectTags = value; }
        }

        private string _catalogSpecial;
        public string Special
        {
            get => _catalogSpecial;
            set { ThrowIfPublishedEvaluationState(); _catalogSpecial = value; }
        }

        public IPower? GetPower()
        {
            return power;
        }

        public void SetPower(IPower? power)
        {
            ThrowIfPublishedEvaluationState();
            this.power = power;
        }

        private IEnhancement _catalogEnhancement;
        public IEnhancement Enhancement
        {
            get => _catalogEnhancement;
            set { ThrowIfPublishedEvaluationState(); _catalogEnhancement = value; }
        }

        private int _catalognID;
        public int nID
        {
            get => _catalognID;
            set { ThrowIfPublishedEvaluationState(); _catalognID = value; }
        }

        private Enums.eEffectClass _catalogEffectClass;
        public Enums.eEffectClass EffectClass
        {
            get => _catalogEffectClass;
            set { ThrowIfPublishedEvaluationState(); _catalogEffectClass = value; }
        }

        private Enums.eEffectType _catalogEffectType;
        public Enums.eEffectType EffectType
        {
            get => _catalogEffectType;
            set { ThrowIfPublishedEvaluationState(); _catalogEffectType = value; }
        }

        private Enums.eOverrideBoolean _catalogDisplayPercentageOverride;
        public Enums.eOverrideBoolean DisplayPercentageOverride
        {
            get => _catalogDisplayPercentageOverride;
            set { ThrowIfPublishedEvaluationState(); _catalogDisplayPercentageOverride = value; }
        }

        private Enums.eDamage _catalogDamageType;
        public Enums.eDamage DamageType
        {
            get => _catalogDamageType;
            set { ThrowIfPublishedEvaluationState(); _catalogDamageType = value; }
        }

        private Enums.eMez _catalogMezType;
        public Enums.eMez MezType
        {
            get => _catalogMezType;
            set { ThrowIfPublishedEvaluationState(); _catalogMezType = value; }
        }

        private Enums.eEffectType _catalogETModifies;
        public Enums.eEffectType ETModifies
        {
            get => _catalogETModifies;
            set { ThrowIfPublishedEvaluationState(); _catalogETModifies = value; }
        }

        private string _catalogSummon;
        public string Summon
        {
            get => _catalogSummon;
            set { ThrowIfPublishedEvaluationState(); _catalogSummon = value; }
        }

        public int nSummon
        {
            get => SummonId ?? (EffectType == Enums.eEffectType.EntCreate
                ? DatabaseAPI.NidFromUidEntity(Summon)
                : DatabaseAPI.NidFromUidPower(Summon));
            set
            {
                ThrowIfPublishedEvaluationState();
                SummonId = value;
            }
        }


        private int _catalogTicks;
        public int Ticks
        {
            get => _catalogTicks;
            set { ThrowIfPublishedEvaluationState(); _catalogTicks = value; }
        }

        private float _catalogApplicationPeriodSeconds;
        internal float ApplicationPeriodSeconds
        {
            get => _catalogApplicationPeriodSeconds;
            set { ThrowIfPublishedEvaluationState(); _catalogApplicationPeriodSeconds = value; }
        }

        private float _catalogDelayedTime;
        public float DelayedTime
        {
            get => _catalogDelayedTime;
            set { ThrowIfPublishedEvaluationState(); _catalogDelayedTime = value; }
        }

        private Enums.eStacking _catalogStacking;
        public Enums.eStacking Stacking
        {
            get => _catalogStacking;
            set { ThrowIfPublishedEvaluationState(); _catalogStacking = value; }
        }

        private Enums.eSuppress _catalogSuppression;
        public Enums.eSuppress Suppression
        {
            get => _catalogSuppression;
            set { ThrowIfPublishedEvaluationState(); _catalogSuppression = value; }
        }
        // Transient routing context; never stored in a database or inferred from the player's state.
        internal PlannerBuildRecipientKind? ScenarioRecipient
        {
            get => _evaluation.Recipient;
            set
            {
                ThrowIfPublishedEvaluationState();
                _evaluation.Recipient = value;
            }
        }

        internal PlannerBuildRecipientContext? ScenarioRecipientContext
        {
            get => _evaluation.RecipientContext;
            set
            {
                ThrowIfPublishedEvaluationState();
                _evaluation.RecipientContext = value;
            }
        }

        private bool _catalogBuffable;
        public bool Buffable
        {
            get => _catalogBuffable;
            set { ThrowIfPublishedEvaluationState(); _catalogBuffable = value; }
        }

        private bool _catalogResistible;
        public bool Resistible
        {
            get => _catalogResistible;
            set { ThrowIfPublishedEvaluationState(); _catalogResistible = value; }
        }

        private string _catalogUIDClassName;
        public string UIDClassName
        {
            get => _catalogUIDClassName;
            set { ThrowIfPublishedEvaluationState(); _catalogUIDClassName = value; }
        }

        private int _catalognIDClassName;
        public int nIDClassName
        {
            get => _catalognIDClassName;
            set { ThrowIfPublishedEvaluationState(); _catalognIDClassName = value; }
        }

        private bool _catalogVariableModifiedOverride;
        public bool VariableModifiedOverride
        {
            get => _catalogVariableModifiedOverride;
            set { ThrowIfPublishedEvaluationState(); _catalogVariableModifiedOverride = value; }
        }

        private bool _catalogisEnhancementEffect;
        public bool isEnhancementEffect
        {
            get => _catalogisEnhancementEffect;
            set { ThrowIfPublishedEvaluationState(); _catalogisEnhancementEffect = value; }
        }

        private Enums.ePvX _catalogPvMode;
        public Enums.ePvX PvMode
        {
            get => _catalogPvMode;
            set { ThrowIfPublishedEvaluationState(); _catalogPvMode = value; }
        }

        private Enums.eToWho _catalogToWho;
        public Enums.eToWho ToWho
        {
            get => _catalogToWho;
            set { ThrowIfPublishedEvaluationState(); _catalogToWho = value; }
        }

        private float _catalogScale;
        public float Scale
        {
            get => _catalogScale;
            set { ThrowIfPublishedEvaluationState(); _catalogScale = value; }
        }

        private float _catalognMagnitude;
        public float nMagnitude
        {
            get => _catalognMagnitude;
            set { ThrowIfPublishedEvaluationState(); _catalognMagnitude = value; }
        }

        private float _catalognDuration;
        public float nDuration
        {
            get => _catalognDuration;
            set { ThrowIfPublishedEvaluationState(); _catalognDuration = value; }
        }

        private Enums.eAttribType _catalogAttribType;
        public Enums.eAttribType AttribType
        {
            get => _catalogAttribType;
            set { ThrowIfPublishedEvaluationState(); _catalogAttribType = value; }
        }

        private Enums.eAspect _catalogAspect;
        public Enums.eAspect Aspect
        {
            get => _catalogAspect;
            set { ThrowIfPublishedEvaluationState(); _catalogAspect = value; }
        }

        private string _catalogModifierTable;
        public string ModifierTable
        {
            get => _catalogModifierTable;
            set { ThrowIfPublishedEvaluationState(); _catalogModifierTable = value; }
        }

        private string _catalogPowerFullName;
        public string PowerFullName
        {
            get => _catalogPowerFullName;
            set { ThrowIfPublishedEvaluationState(); _catalogPowerFullName = value; }
        }

        private bool _catalogNearGround;
        public bool NearGround
        {
            get => _catalogNearGround;
            set { ThrowIfPublishedEvaluationState(); _catalogNearGround = value; }
        }

        private bool _catalogRequiresToHitCheck;
        public bool RequiresToHitCheck
        {
            get => _catalogRequiresToHitCheck;
            set { ThrowIfPublishedEvaluationState(); _catalogRequiresToHitCheck = value; }
        }

        public float Math_Mag
        {
            get => _evaluation.Magnitude;
            set
            {
                ThrowIfPublishedEvaluationState();
                _evaluation.Magnitude = value;
            }
        }

        public float Math_Duration
        {
            get => _evaluation.Duration;
            set
            {
                ThrowIfPublishedEvaluationState();
                _evaluation.Duration = value;
            }
        }

        internal void PublishAsRuntimeDefinition()
        {
            _evaluation = default;
            _publishedRuntimeDefinition = true;
        }

        private void ThrowIfPublishedEvaluationState()
        {
            if (_publishedRuntimeDefinition)
                throw new InvalidOperationException(
                    $"Evaluation state cannot be written to published catalog effect '{OmniSource}'. Clone its power for evaluation or editing.");
        }

        private bool _catalogAbsorbed_Effect;
        public bool Absorbed_Effect
        {
            get => _catalogAbsorbed_Effect;
            set { ThrowIfPublishedEvaluationState(); _catalogAbsorbed_Effect = value; }
        }

        private Enums.ePowerType _catalogAbsorbed_PowerType;
        public Enums.ePowerType Absorbed_PowerType
        {
            get => _catalogAbsorbed_PowerType;
            set { ThrowIfPublishedEvaluationState(); _catalogAbsorbed_PowerType = value; }
        }

        private int _catalogAbsorbed_Power_nID;
        public int Absorbed_Power_nID
        {
            get => _catalogAbsorbed_Power_nID;
            set { ThrowIfPublishedEvaluationState(); _catalogAbsorbed_Power_nID = value; }
        }

        private float _catalogAbsorbed_Duration;
        public float Absorbed_Duration
        {
            get => _catalogAbsorbed_Duration;
            set { ThrowIfPublishedEvaluationState(); _catalogAbsorbed_Duration = value; }
        }

        private int _catalogAbsorbed_Class_nID;
        public int Absorbed_Class_nID
        {
            get => _catalogAbsorbed_Class_nID;
            set { ThrowIfPublishedEvaluationState(); _catalogAbsorbed_Class_nID = value; }
        }

        private float _catalogAbsorbed_Interval;
        public float Absorbed_Interval
        {
            get => _catalogAbsorbed_Interval;
            set { ThrowIfPublishedEvaluationState(); _catalogAbsorbed_Interval = value; }
        }

        private int _catalogAbsorbed_EffectID;
        public int Absorbed_EffectID
        {
            get => _catalogAbsorbed_EffectID;
            set { ThrowIfPublishedEvaluationState(); _catalogAbsorbed_EffectID = value; }
        }

        private PseudoPetRecurrenceInfo? _catalogPseudoPetRecurrence;
        public PseudoPetRecurrenceInfo? PseudoPetRecurrence
        {
            get => _catalogPseudoPetRecurrence;
            set { ThrowIfPublishedEvaluationState(); _catalogPseudoPetRecurrence = value; }
        }

        private Enums.eBuffMode _catalogbuffMode;
        public Enums.eBuffMode buffMode
        {
            get => _catalogbuffMode;
            set { ThrowIfPublishedEvaluationState(); _catalogbuffMode = value; }
        }

        private int _catalogUniqueID;
        public int UniqueID
        {
            get => _catalogUniqueID;
            set { ThrowIfPublishedEvaluationState(); _catalogUniqueID = value; }
        }

        private string _catalogOverride;
        public string Override
        {
            get => _catalogOverride;
            set { ThrowIfPublishedEvaluationState(); _catalogOverride = value; }
        }

        private string _catalogModeName;
        public string ModeName
        {
            get => _catalogModeName;
            set { ThrowIfPublishedEvaluationState(); _catalogModeName = value; }
        }

        private int _catalogModeId;
        public int ModeId
        {
            get => _catalogModeId;
            set { ThrowIfPublishedEvaluationState(); _catalogModeId = value; }
        }

        private Enums.eModeFlags _catalogModeFlag;
        public Enums.eModeFlags ModeFlag
        {
            get => _catalogModeFlag;
            set { ThrowIfPublishedEvaluationState(); _catalogModeFlag = value; }
        }

        private string _catalogRevokedPower;
        public string RevokedPower
        {
            get => _catalogRevokedPower;
            set { ThrowIfPublishedEvaluationState(); _catalogRevokedPower = value; }
        }

        private bool _catalogValidated;
        public bool Validated
        {
            get => _catalogValidated;
            set { ThrowIfPublishedEvaluationState(); _catalogValidated = value; }
        }

        public bool IsFromProc => ProcsPerMinute > 0.0f;

        public void NormalizeConditionState()
        {
            AdvancedConditions ??= new AdvancedConditionSet();
        }

        private bool HasSourceModeCondition(PlannerMode mode)
        {
            return AdvancedConditions is { Rows.Count: > 0 } &&
                   AdvancedConditions.Rows.Any(row =>
                       row.Kind == AdvancedConditionKind.SourceMode &&
                       !row.Negated &&
                       row.EvaluationMode == AdvancedConditionEvaluationMode.BuildEvaluated &&
                       OmniModeMapper.TryGetPlannerMode(row.Subject, out var plannerMode) &&
                       plannerMode == mode);
        }

        internal bool HasPlannerModeCondition(PlannerMode mode)
        {
            return HasSourceModeCondition(mode);
        }

        public int nOverride
        {
            get => OverrideId ?? DatabaseAPI.NidFromUidPower(Override);
            set
            {
                ThrowIfPublishedEvaluationState();
                OverrideId = value;
            }
        }

        public bool isDamage()
        {
            return EffectType is Enums.eEffectType.Defense or Enums.eEffectType.DamageBuff or Enums.eEffectType.Resistance or Enums.eEffectType.Damage or Enums.eEffectType.Elusivity;
        }

        private string GetDisplayClassName()
        {
            if (power is Power concretePower && !string.IsNullOrWhiteSpace(concretePower.OmniDisplayClassName))
            {
                return concretePower.OmniDisplayClassName;
            }

            return DatabaseAPI.ResolveClassName();
        }

        public string BuildEffectStringShort(bool noMag = false, bool simple = false, bool useBaseProbability = false)
        {
            // precompute commonly reused fragments 
            string magText = string.Empty;
            string chanceText = string.Empty;
            string toWhoText = string.Empty;
            string extraSuffix = string.Empty;
            string trailing = string.Empty; // often " over X seconds" etc.

            // Final effect label (short, player-friendly)
            string effectLabel = GetEffectLabelShort();

            // Variable flag shown when the power is variable-scaled and we are not set to "IgnoreScaling"
            if (power is { VariableEnabled: true } && VariableModified && !IgnoreScaling)
                extraSuffix = " (V)";

            // Short target suffix unless "simple"
            if (!simple)
            {
                toWhoText = ToWho switch
                {
                    Enums.eToWho.Target => " to Tgt",
                    Enums.eToWho.Self => " to Slf",
                    _ => string.Empty
                };
            }

            // Chance (use current or base)
            if (useBaseProbability)
            {
                if (BaseProbability < 1.0)
                    chanceText = $"{DisplayValueFormatter.FormatPercentFromScale(BaseProbability, 0)}% chance";
            }
            else
            {
                if (Probability < 1.0)
                    chanceText = $"{DisplayValueFormatter.FormatPercentFromScale(Probability, 0)}% chance";
            }

            // Magnitude (percent or raw) unless suppressed
            if (!noMag)
            {
                magText = DisplayValueFormatter.FormatMagnitude(MagPercent);
                if (DisplayPercentage)
                    magText += "%";
            }

            // build main string by EffectType 
            string result;

            switch (EffectType)
            {
                case Enums.eEffectType.None:
                    {
                        // Special-only line (e.g., "Debt Protection")
                        result = Special;
                        if (Special == "Debt Protection" && !noMag) result = $"{magText}% {result}";
                        break;
                    }

                case Enums.eEffectType.Damage:
                case Enums.eEffectType.DamageBuff:
                case Enums.eEffectType.Defense:
                case Enums.eEffectType.Resistance:
                case Enums.eEffectType.Elusivity:
                    {
                        // For Damage type, include ticks and 'over' duration if present
                        var dmgShort = Enum.GetName(typeof(Enums.eDamageShort), (Enums.eDamageShort)DamageType);

                        if (EffectType == Enums.eEffectType.Damage)
                        {
                            var leadMag = magText;
                            if (Ticks > 0)
                            {
                                leadMag = $"{Ticks} * {leadMag}";
                                if (Duration > 0.0) trailing = $" over {DisplayValueFormatter.FormatSeconds(Duration)} seconds";
                                else if (Absorbed_Duration > 0.0) trailing = $" over {DisplayValueFormatter.FormatSeconds(Absorbed_Duration)} seconds";
                            }

                            result = $"{leadMag} {dmgShort} {effectLabel}{toWhoText}{trailing}";
                            break;
                        }

                        // For non-Damage: append (type) when present
                        var typed = DamageType == Enums.eDamage.None ? string.Empty : $"({dmgShort})";
                        result = $"{magText} {effectLabel}{typed}{toWhoText}{trailing}";
                        break;
                    }

                case Enums.eEffectType.Endurance:
                    {
                        if (noMag) { result = "+Max End"; break; }
                        result = $"{magText} {effectLabel}{toWhoText}{trailing}";
                        break;
                    }

                case Enums.eEffectType.GrantPower:
                case Enums.eEffectType.ExecutePower:
                    {
                        var pow = DatabaseAPI.GetPowerByFullName(Summon);
                        var shown = pow == null ? $" {Summon}" : $" {pow.DisplayName}";
                        result = $"{effectLabel}{shown}{FormatGrantBoostedSuffix()}{toWhoText}";
                        break;
                    }

                case Enums.eEffectType.SetMode:
                case Enums.eEffectType.UnsetMode:
                    {
                        var shown = FormatModePayload();
                        result = string.IsNullOrWhiteSpace(shown)
                            ? $"{effectLabel}{toWhoText}{trailing}"
                            : $"{effectLabel} {shown}{toWhoText}{trailing}";
                        break;
                    }

                case Enums.eEffectType.RevokePower:
                    {
                        var revoke = FormatPowerPayload(RevokedPower, Override);
                        result = string.IsNullOrWhiteSpace(revoke)
                            ? $"{effectLabel}{toWhoText}"
                            : $"{effectLabel} {revoke}{toWhoText}";
                        break;
                    }

                case Enums.eEffectType.Heal:
                case Enums.eEffectType.HitPoints:
                    {
                        if (noMag) { result = "+Max HP"; break; }

                        if (Aspect == Enums.eAspect.Cur)
                        {
                            // Current-value heal uses % of HP directly
                            result = $"{DisplayValueFormatter.FormatPercentFromScale(BuffedMag)}% {effectLabel}{toWhoText}{trailing}";
                        }
                        else if (!DisplayPercentage)
                        {
                            // Non-% display: show (percent of Max HP) after raw value
                            var baseHitPoints = DatabaseAPI.GetClassHitPoints(GetDisplayClassName());
                            var pctOfMax = DisplayValueFormatter.FormatPercentValue(BuffedMag / baseHitPoints * 100d);
                            result = $"{magText} ({pctOfMax}%) {effectLabel}{toWhoText}{trailing}";
                        }
                        else
                        {
                            // % display: also show raw HP from %
                            var rawHp = DisplayValueFormatter.FormatNumber(BuffedMag / 100f * DatabaseAPI.GetClassHitPoints(GetDisplayClassName()));
                            result = $"{rawHp} ({magText}) {effectLabel}{toWhoText}{trailing}";
                        }
                        break;
                    }

                case Enums.eEffectType.Mez:
                    {
                        var mezName = Enum.GetName(MezType.GetType(), MezType); // uses eMez long token
                        if (Duration > 0.0 && (!simple || (MezType != Enums.eMez.None && MezType != Enums.eMez.Knockback && MezType != Enums.eMez.Knockup)))
                            trailing = $"{DisplayValueFormatter.FormatSeconds(Duration)} second ";

                        var magPart = $" (Mag {magText})";
                        result = $"{trailing}{mezName}{magPart}{toWhoText}";
                        break;
                    }

                case Enums.eEffectType.MezProtect:
                    {
                        if (Duration > 0.0 && (!simple || (MezType != Enums.eMez.None && MezType != Enums.eMez.Knockback && MezType != Enums.eMez.Knockup)))
                            trailing = $"{DisplayValueFormatter.FormatSeconds(Duration)} second ";

                        var magPart = $" (Mag {magText})";
                        result = $"{trailing}{effectLabel}{magPart}{toWhoText}";
                        break;
                    }

                case Enums.eEffectType.MezResist:
                    {
                        var magPart = noMag ? string.Empty : $" {magText}";
                        result = $"{effectLabel}{magPart}{toWhoText}{trailing}";
                        break;
                    }

                case Enums.eEffectType.Recovery:
                    {
                        if (noMag) { result = "+Recovery"; break; }

                        if (DisplayPercentage)
                        {
                            var perSec = DisplayValueFormatter.FormatRate(BuffedMag * (DatabaseAPI.GetClassBaseRecovery(GetDisplayClassName()) * Statistics.BaseMagic));
                            result = $"{magText} ({perSec} /s) {effectLabel}{toWhoText}{trailing}";
                        }
                        else
                        {
                            result = $"{magText} {effectLabel}{toWhoText}{trailing}";
                        }
                        break;
                    }

                case Enums.eEffectType.Regeneration:
                    {
                        if (noMag) { result = "+Regeneration"; break; }

                        if (DisplayPercentage)
                        {
                            var hps = DisplayValueFormatter.FormatRate(DatabaseAPI.GetClassHitPoints(GetDisplayClassName()) / 100.0 * (BuffedMag * DatabaseAPI.GetClassBaseRegen(GetDisplayClassName()) * 1.66666662693024));
                            result = $"{magText} ({hps} HP/s) {effectLabel}{toWhoText}{trailing}";
                        }
                        else
                        {
                            result = $"{magText} {effectLabel}{toWhoText}{trailing}";
                        }
                        break;
                    }

                case Enums.eEffectType.ResEffect:
                    {
                        result = $"{magText} {effectLabel}{toWhoText}{trailing}";
                        break;
                    }

                case Enums.eEffectType.StealthRadius:
                case Enums.eEffectType.StealthRadiusPlayer:
                    {
                        result = $"{magText}ft {effectLabel}{toWhoText}{trailing}";
                        break;
                    }

                case Enums.eEffectType.EntCreate:
                    {
                        var idx = DatabaseAPI.NidFromUidEntity(Summon);
                        var entityName = idx <= -1 ? $" {Summon}" : $" {DatabaseAPI.Database.Entities[idx].DisplayName}";
                        result = Duration <= 9999
                            ? $"{effectLabel}{entityName}{toWhoText}{trailing}"
                            : $"{effectLabel}{entityName}{toWhoText}";
                        break;
                    }

                case Enums.eEffectType.GlobalChanceMod:
                    {
                        // Prints: "<mag> GlobalChanceMod <Reward> "
                        result = $"{magText} {effectLabel} {Reward}{toWhoText}{trailing}";
                        break;
                    }

                default:
                    {
                        // Default (works for most buff/debuff types)
                        result = $"{magText} {effectLabel}{toWhoText}{trailing}";
                        break;
                    }
            }

            // Chance suffix (when present)
            string chanceSuffix = string.Empty;
            if (!string.IsNullOrEmpty(chanceText))
                chanceSuffix = $" ({BuildCs(chanceText, string.Empty)})";

            // Final trim + extras
            var final = $"{result.Trim()}{chanceSuffix}{extraSuffix}";
            return final;
        }

        public string BuildEffectString(bool simple = false, string specialCat = "", bool noMag = false, bool grouped = false, bool useBaseProbability = false, bool fromPopup = false, bool editorDisplay = false, bool dvDisplay = false, bool ignoreConditions = false)
        {
            // precompute common fragments
            var sBuild = string.Empty;
            var sSubEffect = string.Empty;
            var sSubSubEffect = string.Empty;
            var sMag = string.Empty;
            var sDuration = string.Empty;
            var sChance = string.Empty;
            var sTarget = string.Empty;
            var sPvx = string.Empty;
            var sStack = string.Empty;
            var sBuff = string.Empty;
            var sDelay = string.Empty;
            var sResist = string.Empty;
            var sSpecial = string.Empty;
            var sSuppress = string.Empty;
            var sVariable = string.Empty;
            var sToHit = string.Empty;
            var sEnh = string.Empty;
            var sSuppressShort = string.Empty;
            var sConditional = string.Empty;
            var sNearGround = string.Empty;
            var sMagExp = string.Empty;
            var sProbExp = string.Empty;

            // Variable flag
            if (power is { VariableEnabled: true } && (VariableModified | ToWho == Enums.eToWho.Self))
                if (!IgnoreScaling)
                    sVariable = " (Variable)";

            if (isEnhancementEffect) sEnh = "(From Enh) ";

            // Central label (LONG) - replaces all prior enum-name lookups
            var sEffect = GetEffectLabelLong();

            // Target & ToHit
            if (!simple)
            {
                // var aff = power?.EntitiesAffected ?? Enums.eEntity.None;
                // var aut = power?.EntitiesAutoHit ?? Enums.eEntity.None;
                // sTarget = ToWho.ToPhrase(aff, aut);
                sTarget = ToWho switch
                {
                    Enums.eToWho.Target => " to Target",
                    Enums.eToWho.Self => " to Self",
                    _ => sTarget
                };
                if (RequiresToHitCheck) sToHit = " requires ToHit check";
            }

            // ----- Chance / PPM / Base-vs-current probability -----
            if (!string.IsNullOrWhiteSpace(Expressions.Probability))
            {
                var pct = (decimal)Math.Max(0, Math.Min(100, Parse(this, ExpressionType.Probability, out _) * 100));
                var formattedChance = DisplayValueFormatter.FormatPercentValue((double)pct, 0);
                sChance = editorDisplay ? $"{formattedChance}% Variable Chance" : $"{formattedChance}% chance";
                if (editorDisplay) sProbExp = $"Probability Expression: {Expressions.Probability}";
            }

            if (string.IsNullOrEmpty(sChance))
            {
                if (ProcsPerMinute > 0 && Probability < 0)
                {
                    sChance = $"{ProcsPerMinute} PPM";
                }
                else if (useBaseProbability)
                {
                    if (BaseProbability < 1 && BaseProbability >= 0)
                    {
                        sChance = $"{FormatChancePercent(BaseProbability)} chance";
                        sChance += EffectId is "" or "Ones" ? "" : " ";
                        if (EffectId is not "" and not "Ones") sChance += $"when {EffectId}";
                        if (CancelOnMiss) sChance += ", Cancels on Miss";
                        if (ProcsPerMinute > 0)
                            sChance = fromPopup | editorDisplay
                                ? $"{ProcsPerMinute} PPM"
                                : $"{ProcsPerMinute} PPM/{DisplayValueFormatter.FormatPercentFromScale(Probability, 0)}% chance";
                    }
                }
                else
                {
                    if (Probability < 1 && Probability >= 0)
                    {
                        sChance = $"{FormatChancePercent(Probability)} chance";
                        sChance += EffectId is "" or "Ones" ? "" : " ";
                        if (EffectId is not "" and not "Ones" && !fromPopup) sChance += $"when {EffectId}";
                        if (CancelOnMiss) sChance += ", Cancels on Miss";
                        if (ProcsPerMinute > 0)
                            sChance = fromPopup | editorDisplay
                                ? $"{ProcsPerMinute} PPM"
                                : $"{ProcsPerMinute} PPM/{DisplayValueFormatter.FormatPercentFromScale(Probability, 0)}% chance";
                    }
                }
            }

            // Resistibility banner (non-resistible)
            var resistPresent = false;
            if (!Resistible)
            {
                if ((!simple & ToWho != Enums.eToWho.Self) | EffectType == Enums.eEffectType.Damage)
                {
                    sResist = "Non-resistible";
                    resistPresent = true;
                }
            }

            if (NearGround) sNearGround = " (Must be near ground)";

            // PvX tail
            switch (PvMode)
            {
                case Enums.ePvX.PvE:
                    sPvx = resistPresent ? "by Critters" : "to Critters";
                    if (EffectType == Enums.eEffectType.Heal & Aspect == Enums.eAspect.Abs & Mag > 0 &
                        PvMode == Enums.ePvX.PvE) sPvx = "in PvE";
                    if (ToWho == Enums.eToWho.Self) sPvx = "in PvE";
                    break;
                case Enums.ePvX.PvP:
                    sPvx = resistPresent ? "by Players" : "to Players";
                    if (ToWho == Enums.eToWho.Self) sPvx = "in PvP";
                    break;
                case Enums.ePvX.Any:
                    break;
            }

            // Buffability, stacking, delay
            if (!simple)
            {
                if (!Buffable & EffectType != Enums.eEffectType.DamageBuff)
                    sBuff = IgnoreED ? " [Ignores Enhancements, Buffs & ED]" : " [Ignores Enhancements & Buffs]";

                var stackDescription = PlannerStackRules.GetDisplayDescription(this);
                if (!string.IsNullOrWhiteSpace(stackDescription))
                {
                    sStack = $"\n  {stackDescription}";
                }

                if (DelayedTime > 0)
                    sDelay = $"after {DisplayValueFormatter.FormatSeconds(DelayedTime)} seconds";
            }

            // Conditions
            if (!ignoreConditions)
            {
                if (AdvancedConditions is { Rows.Count: > 0 })
                {
                    sConditional = FormatAdvancedConditionSummary(AdvancedConditions);
                }
            }

            // Duration / interval banner (same rules as before)
            if (!simple || (Scale > 0 && EffectType is Enums.eEffectType.Mez or Enums.eEffectType.MezProtect or Enums.eEffectType.Endurance
                                      && !(fromPopup && EffectType == Enums.eEffectType.Endurance &&
                                           Aspect == Enums.eAspect.Max)))
            {
                sDuration = string.Empty;
                var sForOver = EffectType switch
                {
                    Enums.eEffectType.Damage or Enums.eEffectType.Endurance => " over ",
                    Enums.eEffectType.SilentKill => " in ",
                    Enums.eEffectType.Mez when MezType is Enums.eMez.Knockback or Enums.eMez.Knockup => "For ",
                    _ => " for "
                };

                if (Duration > 0 & (EffectType != Enums.eEffectType.Damage | Ticks > 0))
                    sDuration += $"{sForOver}{DisplayValueFormatter.FormatSeconds(Duration)} seconds";
                else if (Absorbed_Duration > 0 & (EffectType != Enums.eEffectType.Damage | Ticks > 0))
                    sDuration += $"{sForOver}{DisplayValueFormatter.FormatSeconds(Absorbed_Duration)} seconds";
                else
                    sDuration += " ";

                if (Absorbed_Interval > 0 & Absorbed_Interval < 900)
                    sDuration +=
                        $" every {DisplayValueFormatter.FormatSeconds(Absorbed_Interval)} seconds{(EffectType == Enums.eEffectType.Mez && (MezType is Enums.eMez.Knockback or Enums.eMez.Knockup) ? ": " : "")}";

                if (PseudoPetRecurrence is { IsValid: true } recurrence)
                {
                    sDuration += $" ({recurrence.ToDisplayText()})";
                }
            }

            // Magnitude text (Variable/Expression aware)
            if (!noMag & EffectType != Enums.eEffectType.SilentKill)
            {
                if (Expressions.Magnitude != "" & AttribType == Enums.eAttribType.Expression)
                {
                    var mag = BuffedMag * (DisplayPercentage ? 100 : 1);
                    var absAllowed = new List<Enums.eEffectType>
                    {
                        Enums.eEffectType.Damage, Enums.eEffectType.DamageBuff, Enums.eEffectType.Defense,
                        Enums.eEffectType.Resistance
                    };

                    if (editorDisplay)
                    {
                        sMag = mag > float.Epsilon && absAllowed.Any(x => x == EffectType)
                            ? $"{DisplayValueFormatter.FormatNumber(Math.Abs(mag), 2)}{(DisplayPercentage ? "%" : "")} Variable"
                            : $"{DisplayValueFormatter.FormatNumber(mag, 2)}{(DisplayPercentage ? "%" : "")} Variable";

                        sMagExp = $"Mag Expression: {Expressions.Magnitude.Replace("modifier>current", ModifierTable)}";
                    }
                    else
                    {
                        sMag = mag > float.Epsilon && absAllowed.Any(x => x == EffectType)
                            ? $"{DisplayValueFormatter.FormatNumber(Math.Abs(mag), 2)}{(DisplayPercentage ? "%" : "")}"
                            : $"{DisplayValueFormatter.FormatNumber(mag, 1)}{(DisplayPercentage ? "%" : "")}";
                    }
                }
                else if (EffectType == Enums.eEffectType.PerceptionRadius)
                {
                    var perceptionDistance = Statistics.BasePerception * BuffedMag;
                    sMag = MidsContext.Config.CoDEffectFormat & !fromPopup
                        ? $"({Scale * (AttribType == Enums.eAttribType.Magnitude ? nMagnitude : 1):####0.####} x {ModifierTable}){(DisplayPercentage ? "%" : "")} ({perceptionDistance}ft)"
                        : DisplayPercentage
                            ? $"{DisplayValueFormatter.FormatPercentFromScale(BuffedMag)}% ({DisplayValueFormatter.FormatDistance(perceptionDistance)}ft)"
                            : $"{DisplayValueFormatter.FormatDistance(perceptionDistance)}ft";
                }
                else
                {
                    sMag = MidsContext.Config.CoDEffectFormat & EffectType is not (Enums.eEffectType.Mez or Enums.eEffectType.MezProtect) & !fromPopup
                        ? $"({Scale * (AttribType == Enums.eAttribType.Magnitude ? nMagnitude : 1):####0.####} x {ModifierTable}){(DisplayPercentage ? "%" : "")}"
                        : $"{(EffectType == Enums.eEffectType.Enhancement & ETModifies != Enums.eEffectType.EnduranceDiscount ? BuffedMag > 0 ? "+" : "-" : "")}{DisplayValueFormatter.FormatNumber(BuffedMag * (DisplayPercentage ? 100 : 1))}{(DisplayPercentage ? "%" : "")}";
                }

                if (Expressions.Duration != "" & AttribType == Enums.eAttribType.Expression & editorDisplay)
                    sMagExp +=
                        $"{(sMagExp == "" ? "" : " - ")}Duration Expression: {Expressions.Duration.Replace("modifier>current", ModifierTable)}";
            }

            // Suppression banners
            if (!simple)
            {
                sSuppress = string.Empty;
                if ((Suppression & Enums.eSuppress.ActivateAttackClick) == Enums.eSuppress.ActivateAttackClick)
                    sSuppress += "\n  Suppressed when Attacking.";
                if ((Suppression & Enums.eSuppress.Attacked) == Enums.eSuppress.Attacked)
                    sSuppress += "\n  Suppressed when Attacked.";
                if ((Suppression & Enums.eSuppress.HitByFoe) == Enums.eSuppress.HitByFoe)
                    sSuppress += "\n  Suppressed when Hit.";
                if ((Suppression & Enums.eSuppress.MissionObjectClick) == Enums.eSuppress.MissionObjectClick)
                    sSuppress += "\n  Suppressed when MissionObjectClick.";
                if ((Suppression & Enums.eSuppress.Held) == Enums.eSuppress.Held ||
                    (Suppression & Enums.eSuppress.Immobilized) == Enums.eSuppress.Immobilized ||
                    (Suppression & Enums.eSuppress.Sleep) == Enums.eSuppress.Sleep ||
                    (Suppression & Enums.eSuppress.Stunned) == Enums.eSuppress.Stunned ||
                    (Suppression & Enums.eSuppress.Terrorized) == Enums.eSuppress.Terrorized)
                    sSuppress += "\n  Suppressed when Mezzed.";
                if ((Suppression & Enums.eSuppress.Knocked) == Enums.eSuppress.Knocked)
                    sSuppress += "\n  Suppressed when Knocked.";
                if ((Suppression & Enums.eSuppress.Confused) == Enums.eSuppress.Confused)
                    sSuppress += "\n  Suppressed when Confused.";
            }
            else
            {
                if ((Suppression & Enums.eSuppress.ActivateAttackClick) == Enums.eSuppress.ActivateAttackClick ||
                    (Suppression & Enums.eSuppress.Attacked) == Enums.eSuppress.Attacked ||
                    (Suppression & Enums.eSuppress.HitByFoe) == Enums.eSuppress.HitByFoe)
                    sSuppressShort = "Combat Suppression";
            }

            // TYPE-SPECIFIC RENDERING 
            switch (EffectType)
            {
                case Enums.eEffectType.Elusivity:
                case Enums.eEffectType.Damage:
                case Enums.eEffectType.Resistance:
                case Enums.eEffectType.DamageBuff:
                case Enums.eEffectType.Defense:
                {
                    if (string.IsNullOrEmpty(specialCat))
                    {
                        sSubEffect = grouped ? "%VALUE%" : Enum.GetName(DamageType.GetType(), DamageType);

                        if (EffectType == Enums.eEffectType.Damage)
                        {
                            if (PseudoPetRecurrence is { IsValid: true } recurrence) sMag = $"{recurrence.TicksPerSpawn} x {sMag}";
                            else if (Ticks > 0) sMag = $"{Ticks} x {sMag}";
                            sBuild = $"{sMag} {sSubEffect} {sEffect}{sTarget}{sDuration}";
                        }
                        else
                        {
                            var paren = DamageType == Enums.eDamage.None ? string.Empty : $"({sSubEffect})";
                            sBuild = $"{sMag} {sEffect}{paren}{sTarget}{sDuration}";
                        }
                    }
                    else
                    {
                        sBuild = $"{sMag} {specialCat} {sTarget}{sDuration}";
                    }

                    break;
                }

                case Enums.eEffectType.StealthRadius:
                case Enums.eEffectType.StealthRadiusPlayer:
                    sBuild = $"{sMag}ft {sEffect}{sTarget}{sDuration}";
                    break;

                case Enums.eEffectType.Mez:
                {
                    sSubEffect = Enum.GetName(MezType.GetType(), MezType);
                    if (AttribType == Enums.eAttribType.Magnitude & nDuration > 0 & Aspect == Enums.eAspect.Str)
                    {
                        sBuild =
                            $"{(MidsContext.Config.CoDEffectFormat & !fromPopup ? $"({Scale * nMagnitude:####0.####} x {ModifierTable})%" : sMag)} {sSubEffect}{sTarget}{sDuration}";
                    }
                    else
                    {
                        if (Duration > 0 & (!simple | (MezType != Enums.eMez.None & MezType != Enums.eMez.Knockback &
                                                       MezType != Enums.eMez.Knockup)))
                            sDuration =
                                $"{(MidsContext.Config.CoDEffectFormat & !fromPopup ? $"({Scale:####0.####} x {ModifierTable})" : DisplayValueFormatter.FormatSeconds(Duration))} second ";
                        if (!noMag)
                            sMag =
                                $" ({(MezType is Enums.eMez.Knockback or Enums.eMez.Knockup && MidsContext.Config.CoDEffectFormat ? $"{Scale * nMagnitude:####0.####} x {ModifierTable}" : $"Mag {sMag}")})";

                        sBuild = $"{sDuration}{sSubEffect}{sMag}{sTarget}";
                    }

                    break;
                }

                case Enums.eEffectType.MezProtect:
                {
                    sSubEffect = GetEffectLabelLong();
                    if (Duration > 0 & (!simple | (MezType != Enums.eMez.None & MezType != Enums.eMez.Knockback &
                                                   MezType != Enums.eMez.Knockup)))
                        sDuration =
                            $"{(MidsContext.Config.CoDEffectFormat & !fromPopup ? $"({Scale:####0.####} x {ModifierTable})" : DisplayValueFormatter.FormatSeconds(Duration))} second ";
                    if (!noMag)
                        sMag = $" (Mag {sMag})";

                    sBuild = $"{sDuration}{sSubEffect}{sMag}{sTarget}";
                    break;
                }

                case Enums.eEffectType.MezResist:
                {
                    sSubEffect = GetEffectLabelLong();
                    if (!noMag) sMag = $" {sMag}";
                    sBuild = $"{sMag} {sEffect}{sTarget}{sDuration}";
                    break;
                }

                case Enums.eEffectType.ResEffect:
                {
                    sBuild = $"{sMag} {sEffect}{sTarget}{sDuration}";
                    break;
                }

                case Enums.eEffectType.Enhancement:
                {
                    sBuild = $"{sMag} {sEffect}{sTarget}{sDuration}";
                    break;
                }

                case Enums.eEffectType.None:
                {
                    sBuild = Special;
                    if (Special == "Debt Protection") sBuild = $"{sMag}% {sBuild}";
                    break;
                }

                case Enums.eEffectType.Heal:
                case Enums.eEffectType.HitPoints:
                {
                    if (!noMag)
                    {
                        if (Ticks > 0) sMag = $"{Ticks} x {sMag}";
                        if (Aspect == Enums.eAspect.Cur)
                        {
                            sBuild = $"{DisplayValueFormatter.FormatPercentFromScale(BuffedMag)}% {sEffect}{sTarget}{sDuration}";
                        }
                        else
                        {
                            sBuild = DisplayPercentage
                                ? $"{DisplayValueFormatter.FormatNumber(BuffedMag / 100 * DatabaseAPI.GetClassHitPoints(GetDisplayClassName()))} HP ({sMag}) {sEffect}{sTarget}{sDuration}"
                                : $"{sMag} HP ({DisplayValueFormatter.FormatPercentValue(BuffedMag / DatabaseAPI.GetClassHitPoints(GetDisplayClassName()) * 100d)}%) {sEffect}{sTarget}{sDuration}";
                        }
                    }
                    else
                    {
                        sBuild = "+Max HP";
                    }

                    break;
                }

                case Enums.eEffectType.Regeneration:
                    sBuild = !noMag
                        ? (DisplayPercentage
                            ? $"{sMag} ({DisplayValueFormatter.FormatRate(DatabaseAPI.GetClassHitPoints(GetDisplayClassName()) / 100f * (BuffedMag * DatabaseAPI.GetClassBaseRegen(GetDisplayClassName()) * Statistics.BaseMagic))} HP/sec) {sEffect}{sTarget}{sDuration}"
                            : $"{sMag} {sEffect}{sTarget}{sDuration}")
                        : "+Regeneration";
                    break;

                case Enums.eEffectType.Recovery:
                    sBuild = !noMag
                        ? (DisplayPercentage
                            ? $"{sMag} ({DisplayValueFormatter.FormatRate(BuffedMag * (DatabaseAPI.GetClassBaseRecovery(GetDisplayClassName()) * Statistics.BaseMagic))} End/sec) {sEffect}{sTarget}{sDuration}"
                            : $"{sMag} {sEffect}{sTarget}{sDuration}")
                        : "+Recovery";
                    break;

                case Enums.eEffectType.EntCreate:
                {
                    sResist = string.Empty;
                    var summon = DatabaseAPI.NidFromUidEntity(Summon);
                    var tSummon = summon > -1
                        ? " " + (MidsContext.Config.CoDEffectFormat
                            ? $"({DatabaseAPI.Database.Entities[summon].UID})"
                            : DatabaseAPI.Database.Entities[summon].DisplayName)
                        : " " + Summon;
                    sBuild = $"{sEffect}{tSummon}{sTarget}{(Duration > 9999 ? "" : sDuration)}";
                    break;
                }

                case Enums.eEffectType.Endurance:
                {
                    if (Ticks > 0) sMag = $"{Ticks} x {sMag}";
                    if (noMag) sBuild = "+Max End";
                    else if (Aspect == Enums.eAspect.Max) sBuild = $"{sMag}% Max End{sTarget}{sDuration}";
                    else sBuild = $"{sMag} {sEffect}{sTarget}{sDuration}";
                    break;
                }

                case Enums.eEffectType.GrantPower:
                case Enums.eEffectType.ExecutePower:
                {
                    sResist = string.Empty;
                    var pID = DatabaseAPI.GetPowerByFullName(Summon);
                    var tGrant = pID != null
                        ? $" {(MidsContext.Config.CoDEffectFormat ? $"({pID.FullName})" : pID.DisplayName)}"
                        : $" {Summon}";
                    sBuild =
                        $"{sEffect}{tGrant}{FormatGrantBoostedSuffix()}{sTarget}{(Math.Abs(Duration) < float.Epsilon ? "" : $" for {Duration}s")}{(Ticks > 0 & EffectType == Enums.eEffectType.ExecutePower ? $" ({Ticks} tick{(Ticks == 1 ? "" : "s")})" : "")}";
                    break;
                }

                case Enums.eEffectType.GlobalChanceMod:
                    sBuild = $"{sMag} {sEffect} {Reward}{sTarget}{sDuration}";
                    break;

                case Enums.eEffectType.PowerRedirect:
                {
                    sBuild = !string.IsNullOrWhiteSpace(Override)
                        ? $"{sEffect}{sTarget} ({DatabaseAPI.GetPowerByFullName(Override)?.DisplayName ?? Override})"
                        : $"{sEffect}{sTarget} ({Override})";
                    break;
                }

                case Enums.eEffectType.SetMode:
                case Enums.eEffectType.UnsetMode:
                {
                    var mode = FormatModePayload();
                    sBuild = string.IsNullOrWhiteSpace(mode)
                        ? $"{sEffect}{sTarget}{sDuration}"
                        : $"{sEffect} {mode}{sTarget}{sDuration}";
                    break;
                }

                case Enums.eEffectType.RevokePower:
                {
                    var revoke = FormatPowerPayload(RevokedPower, Override);
                    sBuild = string.IsNullOrWhiteSpace(revoke)
                        ? $"{sEffect}{sTarget}"
                        : $"{sEffect} {revoke}{sTarget}";
                    break;
                }

                default:
                    sBuild = $"{sMag} {sEffect}{sTarget}{sDuration}";
                    break;
            }

            // trailing conditionals / banners
            var sExtra = string.Empty;
            var sExtra2 = string.Empty;

            if (!string.IsNullOrEmpty(sChance + sResist + sPvx + sDelay + sSpecial + sConditional + sToHit +
                                      sSuppressShort))
            {
                sExtra = BuildCs(sChance, sExtra);
                sExtra = BuildCs(sDelay, sExtra);
                sExtra = BuildCs(sSuppressShort, sExtra);
                sExtra = BuildCs(sResist, sExtra);

                sExtra2 = BuildCs(sChance, sExtra2);
                sExtra2 = BuildCs(sDelay, sExtra2);
                sExtra2 = BuildCs(sSuppressShort, sExtra2);
                sExtra2 = BuildCs(sResist, sExtra2);

                if (!string.IsNullOrEmpty(sPvx))
                {
                    sExtra = !string.IsNullOrEmpty(sSpecial)
                        ? BuildCs(sPvx + ", if " + sSpecial, sExtra, resistPresent)
                        : BuildCs(sPvx, sExtra, resistPresent);
                    sExtra2 = !string.IsNullOrEmpty(sConditional)
                        ? BuildCs(sPvx + ", if " + sConditional, sExtra2, resistPresent)
                        : BuildCs(sPvx, sExtra2, resistPresent);
                }
                else
                {
                    if (!string.IsNullOrEmpty(sSpecial)) sExtra = BuildCs("if " + sSpecial, sExtra);
                    if (!string.IsNullOrEmpty(sConditional)) sExtra2 = BuildCs("if " + sConditional, sExtra2);
                }

                sExtra = BuildCs(sToHit, sExtra);
                sExtra = " (" + sExtra + ")";
                sExtra2 = BuildCs(sToHit, sExtra2);
                sExtra2 = " (" + sExtra2 + ")";

                if (AttribType == Enums.eAttribType.Expression && !editorDisplay && !dvDisplay)
                {
                    const string sType = " [Expression Based]";
                    sExtra += sType;
                    sExtra2 += sType;
                }
            }

            sExtra = BuildCs(sNearGround, sExtra);
            if (sExtra.Equals(" ()")) sExtra = "";

            // final string (with editor diagnostics)
            var sFinal = string.Empty;
            if (AttribType == Enums.eAttribType.Expression && editorDisplay)
                sFinal =
                    $"{(sEnh + sBuild + (sConditional != "" ? sExtra2 : sExtra) + sBuff + sVariable + sStack + sSuppress).Replace("--", "-").Trim()}\r\n{sMagExp}\n{sProbExp}";
            else
                sFinal = (sEnh + sBuild + (sConditional != "" ? sExtra2 : sExtra) + sBuff + sVariable + sStack +
                          sSuppress).Replace("--", "-").Trim();

            sFinal = sFinal
                .Replace("( ", "(").Replace("  ", " ")
                .Replace("(, ", "(")
                .Replace("chance )", "chance)")
                .Replace("SelfFor ", "Self for ")
                .Replace("TargetFor ", "Target for ");

            return sFinal;
        }

        private static string FormatAdvancedConditionSummary(AdvancedConditionSet conditions)
        {
            var parts = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < conditions.Rows.Count; i++)
            {
                var row = conditions.Rows[i];
                var rowText = FormatAdvancedConditionRow(row);
                if (string.IsNullOrWhiteSpace(rowText) || !seen.Add(rowText))
                {
                    continue;
                }

                var link = parts.Count == 0
                    ? string.Empty
                    : row.Link == AdvancedConditionLink.Or ? "OR " : "AND ";
                parts.Add($"{link}{rowText}");
            }

            return string.Join(" ", parts);
        }

        private static string FormatAdvancedConditionRow(AdvancedConditionRow row)
        {
            return row.Kind switch
            {
                AdvancedConditionKind.PowerActive => FormatPowerCondition("Power active", row.Subject, row.Value, row.Negated),
                AdvancedConditionKind.PowerTaken => FormatPowerCondition("Power taken", row.Subject, row.Value, row.Negated),
                AdvancedConditionKind.SourceOwnPower => FormatOwnPowerCondition(row.Subject, row.Negated),
                AdvancedConditionKind.SourceMode => $"Mode is {(row.Negated ? "not " : string.Empty)}{FormatModeName(row)}",
                AdvancedConditionKind.TargetMode => $"Target mode is {(row.Negated ? "not " : string.Empty)}{FormatModeName(row)}",
                AdvancedConditionKind.TargetEntityType when row.TargetScope != AdvancedConditionTargetScope.Unknown => $"Target is {FormatTargetScope(row.TargetScope)}",
                AdvancedConditionKind.TargetEntityType => $"Target entity {FormatOperatorPhrase(row.Operator)} {CleanConditionValue(row.Value)}",
                AdvancedConditionKind.TargetGroup when row.Subject.Equals("tag", StringComparison.OrdinalIgnoreCase) => $"Target {(row.Negated ? "does not have" : "has")} tag {CleanConditionValue(row.Value)}",
                AdvancedConditionKind.CharacterArchetype => $"Archetype {FormatOperatorPhrase(row.Operator)} {CleanConditionValue(row.Value)}",
                AdvancedConditionKind.CharacterLevel => $"Level {FormatOperatorPhrase(row.Operator)} {CleanConditionValue(row.Value)}",
                AdvancedConditionKind.PowerStacks => $"{FormatPowerName(row.Subject)} stacks {FormatOperatorPhrase(row.Operator)} {CleanConditionValue(row.Value)}",
                AdvancedConditionKind.TeamMembers => $"Team members {CleanConditionValue(row.Subject)} {FormatOperatorPhrase(row.Operator)} {CleanConditionValue(row.Value)}",
                AdvancedConditionKind.CombatSetting => $"{ConfigData.CombatContext.FormatSettingName(row.Subject)} {FormatOperatorPhrase(row.Operator)} {CleanConditionValue(row.Value)}",
                AdvancedConditionKind.PowerCount => $"{CleanConditionValue(row.Subject)} count {FormatOperatorPhrase(row.Operator)} {CleanConditionValue(row.Value)}",
                AdvancedConditionKind.PowerRequirementGroup => FormatPowerRequirementGroup(row),
                AdvancedConditionKind.BooleanLiteral => FormatBooleanLiteral(row),
                AdvancedConditionKind.BoostsSlotted => $"Boosts slotted {CleanConditionValue(row.Subject)} {FormatOperatorPhrase(row.Operator)} {CleanConditionValue(row.Value)}",
                AdvancedConditionKind.AdvancedExpression => FormatRawAdvancedExpression(row.RawExpression),
                _ => FormatRawAdvancedExpression(row.RawExpression)
            };
        }

        private static string FormatPowerCondition(string label, string powerFullName, string value, bool negated)
        {
            var falseValue = bool.TryParse(value, out var boolValue) && !boolValue;
            return $"{label} is {(negated ^ falseValue ? "not " : string.Empty)}{FormatPowerName(powerFullName)}";
        }

        private static string FormatOwnPowerCondition(string powerFullName, bool negated)
        {
            return $"{(negated ? "Does not have" : "Has")} {FormatPowerName(powerFullName)}";
        }

        private static string FormatPowerRequirementGroup(AdvancedConditionRow row)
        {
            var first = FormatPowerName(row.Subject);
            if (string.IsNullOrWhiteSpace(row.Value))
            {
                return $"Requires {first}";
            }

            return $"Requires {first} and {FormatPowerName(row.Value)}";
        }

        private static string FormatPowerName(string powerFullName)
        {
            if (string.IsNullOrWhiteSpace(powerFullName))
            {
                return string.Empty;
            }

            return DatabaseAPI.GetPowerByFullName(powerFullName)?.DisplayName ?? powerFullName;
        }

        private static string FormatModeName(AdvancedConditionRow row)
        {
            var mode = row.Subject;
            if (row.RawExpression.Contains("kEngaged", StringComparison.OrdinalIgnoreCase))
            {
                mode = "Engaged";
            }
            else if (row.RawExpression.Contains("kOutOfCombat", StringComparison.OrdinalIgnoreCase))
            {
                mode = "OutOfCombat";
            }

            if (OmniModeMapper.TryGetPlannerMode(mode, out var plannerMode) ||
                PlannerModeMapper.TryGetPlannerMode(mode, out plannerMode))
            {
                return PlannerModeMapper.ToDisplayName(plannerMode);
            }

            return CleanConditionValue(mode)
                .Replace("FastSnipe", "Fast Snipe", StringComparison.OrdinalIgnoreCase)
                .Replace("CriticalHit", "Critical Hit", StringComparison.OrdinalIgnoreCase)
                .Replace("DefensiveAdaptation", "Defensive Adaptation", StringComparison.OrdinalIgnoreCase)
                .Replace("EfficientAdaptation", "Efficient Adaptation", StringComparison.OrdinalIgnoreCase)
                .Replace("OffensiveAdaptation", "Offensive Adaptation", StringComparison.OrdinalIgnoreCase);
        }

        private static string FormatTargetScope(AdvancedConditionTargetScope scope)
        {
            return scope switch
            {
                AdvancedConditionTargetScope.Self => "Self",
                AdvancedConditionTargetScope.Pet => "Pet",
                AdvancedConditionTargetScope.Player => "Player",
                AdvancedConditionTargetScope.Ally => "Ally",
                AdvancedConditionTargetScope.Foe => "Foe",
                _ => "Unknown"
            };
        }

        private static string FormatOperatorPhrase(AdvancedConditionOperator op)
        {
            return op switch
            {
                AdvancedConditionOperator.NotEquals => "is not",
                AdvancedConditionOperator.GreaterThan => ">",
                AdvancedConditionOperator.LessThan => "<",
                AdvancedConditionOperator.GreaterThanOrEqual => ">=",
                AdvancedConditionOperator.LessThanOrEqual => "<=",
                _ => "is"
            };
        }

        private static string FormatRawAdvancedExpression(string expression)
        {
            if (string.IsNullOrWhiteSpace(expression))
            {
                return string.Empty;
            }

            var cleaned = expression.Trim();
            if (cleaned.Equals("1", StringComparison.OrdinalIgnoreCase) ||
                cleaned.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            if (AdvancedConditionEvaluator.TryDescribePreservedTargetExpression(cleaned, out var targetDescription))
            {
                return targetDescription;
            }

            cleaned = Regex.Replace(
                cleaned,
                @"(?:source\.)?Mode\?\(([^)]+)\)",
                match => $"Mode is {FormatModeName(match.Groups[1].Value)}",
                RegexOptions.IgnoreCase);
            cleaned = Regex.Replace(
                cleaned,
                @"(?:source\.)?ownPower\?\(([^)]+)\)",
                match => $"Has {FormatPowerName(match.Groups[1].Value)}",
                RegexOptions.IgnoreCase);
            cleaned = Regex.Replace(
                cleaned,
                @"\b([^\s()]+)\s+Mode\?",
                match => $"Mode is {FormatModeName(match.Groups[1].Value)}",
                RegexOptions.IgnoreCase);
            cleaned = Regex.Replace(
                cleaned,
                @"\b([^\s()]+)\s+ownPower\?",
                match => $"Has {FormatPowerName(match.Groups[1].Value)}",
                RegexOptions.IgnoreCase);

            return CleanConditionValue(cleaned)
                .Replace("||", "OR", StringComparison.OrdinalIgnoreCase)
                .Replace("&&", "AND", StringComparison.OrdinalIgnoreCase)
                .Replace("( ", "(")
                .Replace(" )", ")")
                .Replace("  ", " ");
        }

        private static string FormatModeName(string mode)
        {
            if (OmniModeMapper.TryGetPlannerMode(mode, out var plannerMode) ||
                PlannerModeMapper.TryGetPlannerMode(mode, out plannerMode))
            {
                return PlannerModeMapper.ToDisplayName(plannerMode);
            }

            return CleanConditionValue(mode)
                .Replace("FastSnipe", "Fast Snipe", StringComparison.OrdinalIgnoreCase)
                .Replace("OutOfCombat", "Out of Combat", StringComparison.OrdinalIgnoreCase)
                .Replace("CriticalHit", "Critical Hit", StringComparison.OrdinalIgnoreCase)
                .Replace("DefensiveAdaptation", "Defensive Adaptation", StringComparison.OrdinalIgnoreCase)
                .Replace("EfficientAdaptation", "Efficient Adaptation", StringComparison.OrdinalIgnoreCase)
                .Replace("OffensiveAdaptation", "Offensive Adaptation", StringComparison.OrdinalIgnoreCase);
        }

        private static string CleanConditionValue(string value)
        {
            return (value ?? string.Empty)
                .Trim()
                .Trim('\'', '"')
                .Replace("kEngaged", "Engaged", StringComparison.OrdinalIgnoreCase)
                .Replace("kOutOfCombat", "OutOfCombat", StringComparison.OrdinalIgnoreCase)
                .Replace("kFastSnipe", "Fast Snipe", StringComparison.OrdinalIgnoreCase)
                .Replace('_', ' ');
        }

        private string GetEffectLabelShort()
        {
            if (EffectType is Enums.eEffectType.Enhancement) return EnhancementShort();
            if (EffectType is Enums.eEffectType.ResEffect) return ResEffectShort();
            if (EffectType is Enums.eEffectType.MezProtect) return MezProtectShort();
            if (EffectType is Enums.eEffectType.MezResist) return MezResistShort();
            return Enums.GetEffectNameShort(EffectType);
        }

        private string GetEffectLabelLong()
        {
            if (EffectType == Enums.eEffectType.Enhancement) return EnhancementLong();
            if (EffectType == Enums.eEffectType.ResEffect) return ResEffectLong();
            if (EffectType is Enums.eEffectType.MezProtect) return MezProtectLong();
            if (EffectType is Enums.eEffectType.MezResist) return MezResistLong();
            return Enums.GetEffectName(EffectType);
        }

        private string EnhancementShort()
        {
            if (ETModifies == Enums.eEffectType.Mez)
                return $"{Enums.GetMezNameShort((Enums.eMezShort)MezType)} Str";

            return ETModifies switch
            {
                Enums.eEffectType.Heal => "Heal Str",
                Enums.eEffectType.Defense => "Defense Str",
                Enums.eEffectType.ToHit => "To-Hit Str",
                Enums.eEffectType.Resistance => "Resistance Str",
                Enums.eEffectType.Endurance => "Endurance Str",     // sign tells restore vs drain
                Enums.eEffectType.Recovery => "Recovery Str",
                Enums.eEffectType.Regeneration => "Regeneration Str",
                Enums.eEffectType.Slow => "Slow Str",
                Enums.eEffectType.RechargeTime => "Recharge Str",      // sign tells faster vs slower
                Enums.eEffectType.Damage => DamageType == Enums.eDamage.None
                                                    ? "Damage Str"
                                                    : $"{Enums.GetDamageNameShort(DamageType)} Dam Str",
                _ => $"{EnhancementTargetNameShort()} Str"
            };
        }

        private string ResEffectShort()
        {
            if (ETModifies == Enums.eEffectType.Mez)
                return $"{Enums.GetMezNameShort((Enums.eMezShort)MezType)} Str Res";

            return ETModifies switch
            {
                Enums.eEffectType.Heal => "Heal Str Res",
                Enums.eEffectType.Defense => "Def Str Res",
                Enums.eEffectType.ToHit => "To-Hit Str Res",
                Enums.eEffectType.Resistance => "Resistance Str Res",
                Enums.eEffectType.Endurance => "End Str Res",
                Enums.eEffectType.Recovery => "Recovery Str Res",
                Enums.eEffectType.Regeneration => "Regen Str Res",
                Enums.eEffectType.Slow => "Slow Str Res",
                Enums.eEffectType.RechargeTime => "RechTime Str Res",
                Enums.eEffectType.Damage => DamageType == Enums.eDamage.None
                                                    ? "Damage Str Res"
                                                    : $"{Enums.GetDamageNameShort(DamageType)} Dam Str Res",
                _ => $"{EnhancementTargetNameShort()} Str Res"
            };
        }

        private string MezProtectShort()
        {
            return MezSemantics.GetStatusProtectionLabel(MezType, shortForm: true);
        }

        private static string FormatBooleanLiteral(AdvancedConditionRow row)
        {
            var literalValue = bool.TryParse(row.Value, out var boolValue)
                ? boolValue
                : row.Value == "1";
            if (row.Negated)
            {
                literalValue = !literalValue;
            }

            return literalValue ? "Always true" : "Always false";
        }

        private string MezProtectLong()
        {
            return MezSemantics.GetStatusProtectionLabel(MezType);
        }

        private string MezResistShort()
        {
            return MezSemantics.GetStatusResistanceLabel(MezType, shortForm: true);
        }

        private string EnhancementLong()
        {
            if (ETModifies == Enums.eEffectType.Mez)
                return $"{Enums.GetMezName(MezType)} Strength";

            return ETModifies switch
            {
                Enums.eEffectType.Heal => "Heal Strength",
                Enums.eEffectType.Defense => "Defense Strength",
                Enums.eEffectType.ToHit => "To-Hit Strength",
                Enums.eEffectType.Resistance => "Resistance Strength",
                Enums.eEffectType.Endurance => "Endurance Strength",     // neutral; sign determines drain/restore
                Enums.eEffectType.Recovery => "Recovery Strength",
                Enums.eEffectType.Regeneration => "Regeneration Strength",
                Enums.eEffectType.Slow => "Slow Strength",
                Enums.eEffectType.RechargeTime => "RechargeTime Strength",
                Enums.eEffectType.Damage => DamageType == Enums.eDamage.None
                                                    ? "Damage Strength"
                                                    : $"{Enums.GetDamageName(DamageType)} Damage Strength",
                _ => $"{EnhancementTargetNameLong()} Strength"
            };
        }

        private string ResEffectLong()
        {
            if (ETModifies == Enums.eEffectType.Mez)
                return $"{Enums.GetMezName(MezType)} Strength Resistance";

            return ETModifies switch
            {
                Enums.eEffectType.Heal => "Heal Strength Resistance",
                Enums.eEffectType.Defense => "Defense Strength Resistance",
                Enums.eEffectType.ToHit => "To-Hit Strength Resistance",
                Enums.eEffectType.Resistance => "Resistance Strength Resistance",
                Enums.eEffectType.Endurance => "Endurance Strength Resistance",
                Enums.eEffectType.Recovery => "Recovery Strength Resistance",
                Enums.eEffectType.Regeneration => "Regeneration Strength Resistance",
                Enums.eEffectType.Slow => "Slow Strength Resistance",
                Enums.eEffectType.RechargeTime => "RechargeTime Strength Resistance",
                Enums.eEffectType.Damage => DamageType == Enums.eDamage.None
                                                    ? "Damage Strength Resistance"
                                                    : $"{Enums.GetDamageName(DamageType)} Damage Strength Resistance",
                _ => $"{EnhancementTargetNameLong()} Strength Resistance"
            };
        }

        private string MezResistLong()
        {
            return MezSemantics.GetStatusResistanceLabel(MezType);
        }


        private string EnhancementTargetNameShort()
        {
            return ETModifies is Enums.eEffectType.None or Enums.eEffectType.Null or Enums.eEffectType.NullBool
                ? "Effect"
                : Enums.GetEffectNameShort(ETModifies);
        }

        private string EnhancementTargetNameLong()
        {
            return ETModifies is Enums.eEffectType.None or Enums.eEffectType.Null or Enums.eEffectType.NullBool
                ? "Effect"
                : Enums.GetEffectName(ETModifies);
        }

        private string FormatModePayload()
        {
            if (!string.IsNullOrWhiteSpace(ModeName))
            {
                return ModeName;
            }

            if (ModeFlag != Enums.eModeFlags.None)
            {
                return ModeFlag.ToString();
            }

            return ModeId >= 0
                ? $"Mode {ModeId}"
                : string.Empty;
        }

        private static string FormatPowerPayload(params string?[] candidates)
        {
            foreach (var candidate in candidates)
            {
                if (string.IsNullOrWhiteSpace(candidate))
                {
                    continue;
                }

                return DatabaseAPI.GetPowerByFullName(candidate)?.DisplayName ?? candidate;
            }

            return string.Empty;
        }

        private string FormatGrantBoostedSuffix()
        {
            return EffectType == Enums.eEffectType.GrantPower && GrantBoosted
                ? " (inherits source slotting)"
                : string.Empty;
        }


        public void StoreTo(ref BinaryWriter writer)
        {
            writer.Write(PowerFullName);
            writer.Write(UniqueID);
            writer.Write((int)EffectClass);
            writer.Write((int)EffectType);
            writer.Write((int)DamageType);
            writer.Write((int)MezType);
            writer.Write((int)ETModifies);
            writer.Write(Summon);
            writer.Write(DelayedTime);
            writer.Write(Ticks);
            writer.Write((int)Stacking);
            writer.Write(BaseProbability);
            writer.Write((int)Suppression);
            writer.Write(Buffable);
            writer.Write(Resistible);
            writer.Write((int)Enums.eSpecialCase.None);
            writer.Write(VariableModifiedOverride);
            writer.Write(IgnoreScaling);
            writer.Write((int)PvMode);
            writer.Write((int)ToWho);
            writer.Write((int)DisplayPercentageOverride);
            writer.Write(Scale);
            writer.Write(nMagnitude);
            writer.Write(nDuration);
            writer.Write((int)AttribType);
            writer.Write((int)Aspect);
            writer.Write(ModifierTable);
            writer.Write(NearGround);
            writer.Write(CancelOnMiss);
            writer.Write(RequiresToHitCheck);
            writer.Write(UIDClassName);
            writer.Write(nIDClassName);

            //Here we write in the Expression class properties
            writer.Write(Expressions.Duration);
            writer.Write(Expressions.Magnitude);
            writer.Write(Expressions.Probability);

            writer.Write(Reward);
            writer.Write(EffectId);
            writer.Write(IgnoreED);
            writer.Write(Override);
            writer.Write(ProcsPerMinute);

            writer.Write(0);
            StoreOptionalMetadataEnvelope(writer);
        }

        private void StoreOptionalMetadataEnvelope(BinaryWriter writer)
        {
            BinaryMetadataEnvelope.Write(writer, OptionalMetadataEnvelopeMarker, OptionalMetadataEnvelopeVersion,
                payloadWriter => WriteOptionalMetadataPayload(payloadWriter));
        }

        private void WriteOptionalMetadataPayload(BinaryWriter writer)
        {
            AdvancedConditionSet.StoreMarked(writer, AdvancedConditionsMarker, AdvancedConditions);
            StoreModePayload(writer);
            StoreEffectTags(writer);
            StoreOmniSource(writer);
            StoreCombatModFlags(writer);
            StoreGrantBoosted(writer);
            StoreIgnoreStrength(writer);
            StoreStackPolicy(writer);
            StoreApplicationPeriod(writer);
            // Keep existing schema-11 records byte-identical when this new
            // recipient fact is absent, so their runtime fingerprints remain valid.
            if (IncludesOwnedPets)
            {
                writer.Write(OwnedPetRecipientMarker);
                writer.Write(true);
            }
            if (NamedEmitterPowerNames.Length > 0)
            {
                writer.Write(NamedEmitterPowersMarker);
                writer.Write(NamedEmitterPowerNames.Length);
                foreach (var name in NamedEmitterPowerNames)
                    writer.Write(name);
            }
        }

        private bool TryReadOptionalMetadataEnvelope(BinaryReader reader)
        {
            return BinaryMetadataEnvelope.TryRead(reader, OptionalMetadataEnvelopeMarker, OptionalMetadataEnvelopeVersion,
                (_, payloadReader) => ReadOptionalMetadata(payloadReader));
        }

        private void ReadOptionalMetadata(BinaryReader reader)
        {
            if (AdvancedConditionSet.TryReadMarked(reader, AdvancedConditionsMarker, out var advancedConditions))
            {
                AdvancedConditions = advancedConditions;
            }

            TryReadModePayload(reader);
            if (!TryReadEffectTags(reader) && !string.IsNullOrWhiteSpace(EffectId))
            {
                EffectTags = [EffectId];
            }

            TryReadOmniSource(reader);
            TryReadCombatModFlags(reader);
            TryReadGrantBoosted(reader);
            TryReadIgnoreStrength(reader);
            TryReadStackPolicy(reader);
            TryReadApplicationPeriod(reader);
            if (BinaryMetadataEnvelope.TryReadMarkedBoolean(reader, OwnedPetRecipientMarker, out var includesOwnedPets))
                IncludesOwnedPets = includesOwnedPets;
            if (BinaryMetadataEnvelope.TryConsumeMarker(reader, NamedEmitterPowersMarker))
            {
                var count = reader.ReadInt32();
                if (count is < 0 or > 128)
                    throw new InvalidDataException($"Invalid named emitter power count: {count}.");
                NamedEmitterPowerNames = Enumerable.Range(0, count).Select(_ => reader.ReadString()).ToArray();
            }
        }

        private void StoreApplicationPeriod(BinaryWriter writer)
        {
            writer.Write(ApplicationPeriodMarker);
            writer.Write(ApplicationPeriodSeconds);
        }

        private void TryReadApplicationPeriod(BinaryReader reader)
        {
            if (BinaryMetadataEnvelope.TryReadMarkedSingle(reader, ApplicationPeriodMarker, out var value))
            {
                ApplicationPeriodSeconds = float.IsFinite(value) ? Math.Max(0f, value) : 0f;
            }
        }

        private void StoreModePayload(BinaryWriter writer)
        {
            writer.Write(ModePayloadMarker);
            writer.Write(1);
            writer.Write(ModeName ?? string.Empty);
            writer.Write(ModeId);
            writer.Write((int)ModeFlag);
            writer.Write(RevokedPower ?? string.Empty);
        }

        private void TryReadModePayload(BinaryReader reader)
        {
            if (!reader.BaseStream.CanSeek)
            {
                return;
            }

            var position = reader.BaseStream.Position;
            try
            {
                if (!BinaryMetadataEnvelope.TryConsumeMarker(reader, ModePayloadMarker))
                {
                    reader.BaseStream.Position = position;
                    return;
                }

                var version = reader.ReadInt32();
                if (version > 1)
                {
                    throw new InvalidDataException($"Unsupported effect mode payload version {version}.");
                }

                ModeName = reader.ReadString();
                ModeId = reader.ReadInt32();
                ModeFlag = (Enums.eModeFlags)reader.ReadInt32();
                RevokedPower = reader.ReadString();
            }
            catch (EndOfStreamException)
            {
                reader.BaseStream.Position = position;
            }
            catch (IOException)
            {
                reader.BaseStream.Position = position;
            }
        }

        private void StoreEffectTags(BinaryWriter writer)
        {
            writer.Write(EffectTagsMarker);
            writer.Write(1);
            var tags = DistinctTags(EffectTags).ToArray();
            writer.Write(tags.Length);
            foreach (var tag in tags)
            {
                writer.Write(tag);
            }
        }

        private bool TryReadEffectTags(BinaryReader reader)
        {
            if (!reader.BaseStream.CanSeek)
            {
                return false;
            }

            var position = reader.BaseStream.Position;
            try
            {
                if (!BinaryMetadataEnvelope.TryConsumeMarker(reader, EffectTagsMarker))
                {
                    reader.BaseStream.Position = position;
                    return false;
                }

                var version = reader.ReadInt32();
                if (version > 1)
                {
                    throw new InvalidDataException($"Unsupported effect tags version {version}.");
                }

                var count = reader.ReadInt32();
                EffectTags = [];
                for (var index = 0; index < count; index++)
                {
                    var tag = reader.ReadString();
                    if (!string.IsNullOrWhiteSpace(tag) &&
                        !EffectTags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    {
                        EffectTags.Add(tag);
                    }
                }

                return true;
            }
            catch (EndOfStreamException)
            {
                reader.BaseStream.Position = position;
                return false;
            }
            catch (IOException)
            {
                reader.BaseStream.Position = position;
                return false;
            }
        }

        private void StoreOmniSource(BinaryWriter writer)
        {
            writer.Write(OmniSourceMarker);
            writer.Write(1);
            writer.Write(OmniSource ?? string.Empty);
        }

        private void TryReadOmniSource(BinaryReader reader)
        {
            if (!reader.BaseStream.CanSeek)
            {
                return;
            }

            var position = reader.BaseStream.Position;
            try
            {
                if (!BinaryMetadataEnvelope.TryConsumeMarker(reader, OmniSourceMarker))
                {
                    reader.BaseStream.Position = position;
                    return;
                }

                var version = reader.ReadInt32();
                if (version > 1)
                {
                    throw new InvalidDataException($"Unsupported effect Omni source version {version}.");
                }

                OmniSource = reader.ReadString();
            }
            catch (EndOfStreamException)
            {
                reader.BaseStream.Position = position;
            }
            catch (IOException)
            {
                reader.BaseStream.Position = position;
            }
        }

        private void StoreCombatModFlags(BinaryWriter writer)
        {
            writer.Write(CombatModFlagsMarker);
            writer.Write(1);
            writer.Write(UseCombatModMagnitude);
            writer.Write(UseCombatModDuration);
        }

        private void StoreGrantBoosted(BinaryWriter writer)
        {
            writer.Write(GrantBoostedMarker);
            writer.Write(1);
            writer.Write(GrantBoosted);
        }

        private void StoreIgnoreStrength(BinaryWriter writer)
        {
            writer.Write(IgnoreStrengthMarker);
            writer.Write(1);
            writer.Write(IgnoreStrength);
        }

        private void StoreStackPolicy(BinaryWriter writer)
        {
            writer.Write(StackPolicyMarker);
            writer.Write(1);
            writer.Write((int)StackPolicy.Mode);
            writer.Write((int)StackPolicy.CasterMode);
            writer.Write(StackPolicy.StackLimit);
            writer.Write(StackPolicy.StackKey ?? string.Empty);
            writer.Write(StackPolicy.RawStack ?? string.Empty);
            writer.Write(StackPolicy.RawCasterStack ?? string.Empty);
            writer.Write(StackPolicy.HasImportedMetadata);
            writer.Write(StackPolicy.SuppressEvents.Length);
            foreach (var value in StackPolicy.SuppressEvents)
            {
                writer.Write(value ?? string.Empty);
            }
        }

        private void TryReadCombatModFlags(BinaryReader reader)
        {
            if (!reader.BaseStream.CanSeek)
            {
                return;
            }

            var position = reader.BaseStream.Position;
            try
            {
                if (!BinaryMetadataEnvelope.TryConsumeMarker(reader, CombatModFlagsMarker))
                {
                    reader.BaseStream.Position = position;
                    return;
                }

                var version = reader.ReadInt32();
                if (version > 1)
                {
                    throw new InvalidDataException($"Unsupported effect combat-mod flags version {version}.");
                }

                UseCombatModMagnitude = reader.ReadBoolean();
                UseCombatModDuration = reader.ReadBoolean();
            }
            catch (EndOfStreamException)
            {
                reader.BaseStream.Position = position;
            }
            catch (IOException)
            {
                reader.BaseStream.Position = position;
            }
        }

        private void TryReadGrantBoosted(BinaryReader reader)
        {
            if (!reader.BaseStream.CanSeek)
            {
                return;
            }

            var position = reader.BaseStream.Position;
            try
            {
                if (!BinaryMetadataEnvelope.TryConsumeMarker(reader, GrantBoostedMarker))
                {
                    reader.BaseStream.Position = position;
                    return;
                }

                var version = reader.ReadInt32();
                if (version > 1)
                {
                    throw new InvalidDataException($"Unsupported effect grant-boosted version {version}.");
                }

                GrantBoosted = reader.ReadBoolean();
            }
            catch (EndOfStreamException)
            {
                reader.BaseStream.Position = position;
            }
            catch (IOException)
            {
                reader.BaseStream.Position = position;
            }
        }

        private void TryReadIgnoreStrength(BinaryReader reader)
        {
            if (!reader.BaseStream.CanSeek)
            {
                return;
            }

            var position = reader.BaseStream.Position;
            try
            {
                if (!BinaryMetadataEnvelope.TryConsumeMarker(reader, IgnoreStrengthMarker))
                {
                    reader.BaseStream.Position = position;
                    return;
                }

                var version = reader.ReadInt32();
                if (version > 1)
                {
                    throw new InvalidDataException($"Unsupported effect ignore-strength version {version}.");
                }

                IgnoreStrength = reader.ReadBoolean();
            }
            catch (EndOfStreamException)
            {
                reader.BaseStream.Position = position;
            }
            catch (IOException)
            {
                reader.BaseStream.Position = position;
            }
        }

        private void TryReadStackPolicy(BinaryReader reader)
        {
            if (!reader.BaseStream.CanSeek)
            {
                return;
            }

            var position = reader.BaseStream.Position;
            try
            {
                if (!BinaryMetadataEnvelope.TryConsumeMarker(reader, StackPolicyMarker))
                {
                    reader.BaseStream.Position = position;
                    return;
                }

                var version = reader.ReadInt32();
                if (version > 1)
                {
                    throw new InvalidDataException($"Unsupported effect stack policy version {version}.");
                }

                var mode = (ImportedStackMode)reader.ReadInt32();
                var casterMode = (ImportedCasterStackMode)reader.ReadInt32();
                var stackLimit = reader.ReadInt32();
                var stackKey = reader.ReadString();
                var rawStack = reader.ReadString();
                var rawCasterStack = reader.ReadString();
                var hasImportedMetadata = reader.ReadBoolean();
                var count = reader.ReadInt32();
                var suppressEvents = new string[Math.Max(0, count)];
                for (var index = 0; index < suppressEvents.Length; index++)
                {
                    suppressEvents[index] = reader.ReadString();
                }

                StackPolicy = new ImportedStackPolicy(
                    mode,
                    casterMode,
                    stackLimit,
                    stackKey,
                    suppressEvents,
                    rawStack,
                    rawCasterStack,
                    hasImportedMetadata);
            }
            catch (EndOfStreamException)
            {
                reader.BaseStream.Position = position;
            }
            catch (IOException)
            {
                reader.BaseStream.Position = position;
            }
        }

        private static IEnumerable<string> DistinctTags(IEnumerable<string>? tags)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var tag in tags ?? [])
            {
                if (!string.IsNullOrWhiteSpace(tag) && seen.Add(tag.Trim()))
                {
                    yield return tag.Trim();
                }
            }
        }

        public int SetTicks(float iDuration, float iInterval)
        {
            Ticks = 0;
            if (iInterval > 0)
            {
                Ticks = (int)(1 + Math.Floor(iDuration / (double)iInterval));
            }

            return Ticks;
        }

        public bool ValidateConditional(string cPowername)
        {
            return BooleanExprPreprocessor.Parse(this, cPowername);
        }

        public bool ValidateConditional(string cType, string cPowername)
        {
            return BooleanExprPreprocessor.Parse(this, cType, cPowername);
        }

        public bool ValidateConditional(int index)
        {
            if (AdvancedConditions is not { Rows.Count: > 0 })
            {
                return true;
            }

            return index >= 0 &&
                   index < AdvancedConditions.Rows.Count &&
                   AdvancedConditionEvaluator.EvaluateRow(this, AdvancedConditions.Rows[index]);
        }

        public bool ValidateConditional()
        {
            return BooleanExprPreprocessor.Parse(this);
        }

        public bool CanInclude()
        {
            if (this.HasResolvedEffectKind(PlannerResolvedEffectKind.ConditionalPseudoPetChild))
            {
                return false;
            }

            if (PlannerEffectSourceSupport.IsSuppressedByScenario(this) || PlannerEffectSourceSupport.ShouldSuppressFallbackEffect(this))
            {
                return false;
            }

            if (ResolvedCombatSettingIncluded is { } included)
            {
                return included;
            }

            if (!HasConditions || BuildEvaluationScope.Current == null && MidsContext.Character == null)
            {
                return true;
            }

            // Canonical cross-power application has already validated the active
            // Global Enhancement and its host power. Conditions that require the
            // live attack target remain report-only in a static planner and must
            // not discard the attached payload (for example Defensive
            // Adaptation's self heal after a hostile attack).
            if (PlannerEffectSourceSupport.IsResolvedGlobalBoostRuntimePayload(this))
            {
                return true;
            }

            return BooleanExprPreprocessor.Parse(this);
        }

        public bool CanGrantPower()
        {
            if (PlannerEffectSourceSupport.IsSuppressedByScenario(this) || PlannerEffectSourceSupport.ShouldSuppressFallbackEffect(this))
            {
                return false;
            }

            if (!HasConditions || BuildEvaluationScope.Current == null && MidsContext.Character == null)
            {
                return true;
            }
            return BooleanExprPreprocessor.Parse(this);
        }

        public bool PvXInclude()
        {
            return DatabaseAPI.GetPlannerRuleset().EffectMatchesCurrentMode(this);
        }

        public int CompareTo(object? obj)
        {
            //Less than zero This instance is less than obj. 
            //Zero This instance is equal to obj. 
            //Greater than zero This instance is greater than obj. 
            //
            //A.CompareTo(A) is required to return zero.
            //
            //If A.CompareTo(B) returns zero then B.CompareTo(A) is required to return zero.
            //
            //If A.CompareTo(B) returns zero and B.CompareTo(C) returns zero then A.CompareTo(C) is required to return zero.
            //
            //If A.CompareTo(B) returns a value other than zero then B.CompareTo(A) is required to return a value of the opposite sign.
            //
            //If A.CompareTo(B) returns a value x not equal to zero, and B.CompareTo(C) returns a value y of the same sign as x, then A.CompareTo(C) is required to return a value of the same sign as x and y.

            if (obj == null)
                return 1;

            if (obj is Effect effect)
            {
                var nVariableFlag = 0;
                if (VariableModified & effect.VariableModified == false)
                {
                    nVariableFlag = 1;
                }
                else if (VariableModified == false & effect.VariableModified)
                {
                    nVariableFlag = -1;
                }

                if (nVariableFlag == 0)
                {
                    if (Suppression < effect.Suppression)
                    {
                        nVariableFlag = 1;
                    }
                    else if (Suppression > effect.Suppression)
                    {
                        nVariableFlag = -1;
                    }
                }

                if (effect.EffectType == Enums.eEffectType.None & EffectType != Enums.eEffectType.None)
                    return -1;
                if (effect.EffectType != Enums.eEffectType.None & EffectType == Enums.eEffectType.None)
                    return 1;

                if (EffectType > effect.EffectType)
                    return 1;
                if (EffectType < effect.EffectType)
                    return -1;

                if (IgnoreED && !effect.IgnoreED)
                    return 1;
                if (!IgnoreED && effect.IgnoreED)
                    return -1;

                if (EffectId != effect.EffectId)
                    return string.CompareOrdinal(EffectId, effect.EffectId);
                if (Reward != effect.Reward)
                    return string.CompareOrdinal(Reward, effect.Reward);

                if (Expressions.Magnitude != effect.Expressions.Magnitude)
                {
                    return string.CompareOrdinal(Expressions.Magnitude, effect.Expressions.Magnitude);
                }
                if (Expressions.Duration != effect.Expressions.Duration)
                {
                    return string.CompareOrdinal(Expressions.Duration, effect.Expressions.Duration);
                }

                if (Expressions.Probability != effect.Expressions.Probability)
                {
                    return string.CompareOrdinal(Expressions.Probability, effect.Expressions.Probability);
                }

                //EffectType is the same, go more detailed.
                if (effect.isDamage())
                {
                    if (DamageType > effect.DamageType)
                        return 1;
                    if (DamageType < effect.DamageType)
                        return -1;
                    if (Mag > effect.Mag)
                        return 1;
                    if (Mag < effect.Mag)
                        return -1;
                    return nVariableFlag;
                }
                if (effect.EffectType == Enums.eEffectType.ResEffect)
                {
                    if (ETModifies > effect.ETModifies)
                        return 1;
                    if (ETModifies < effect.ETModifies)
                        return -1;
                    if (Mag > effect.Mag)
                        return 1;
                    if (Mag < effect.Mag)
                        return -1;
                    return nVariableFlag;
                }
                if (effect.EffectType is Enums.eEffectType.Mez or Enums.eEffectType.MezProtect or Enums.eEffectType.MezResist)
                {
                    if (MezType > effect.MezType)
                        return 1;
                    if (MezType < effect.MezType)
                        return -1;
                    if (Mag > effect.Mag)
                        return 1;
                    if (Mag < effect.Mag)
                        return -1;
                    if (Duration > effect.Duration)
                        return 1;
                    if (Duration < effect.Duration)
                        return -1;
                    return nVariableFlag;
                }
                if (effect.EffectType == Enums.eEffectType.Enhancement)
                {
                    if (ETModifies > effect.ETModifies)
                        return 1;
                    if (ETModifies < effect.ETModifies)
                        return -1;
                    if (Mag > effect.Mag)
                        return 1;
                    if (Mag < effect.Mag)
                        return -1;
                    if (Duration > effect.Duration)
                        return 1;
                    if (Duration < effect.Duration)
                        return -1;
                    return nVariableFlag;
                }
                if (effect.EffectType == Enums.eEffectType.None)
                {
                    return string.CompareOrdinal(Special, effect.Special);
                }
                return nVariableFlag;
            }

            throw new ArgumentException("Compare failed, object is not a Power Effect class");
        }

        public bool AffectsPetsOnly()
        {
            if (string.IsNullOrWhiteSpace(Reward) ||
                Reward.IndexOf("Set_Bonus", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            var effectPower = power ?? GetPower();
            if (effectPower == null || string.IsNullOrWhiteSpace(effectPower.SetName))
            {
                return false;
            }

            var enhancementSet = DatabaseAPI.GetEnhancementSetByBoostName(effectPower.SetName);
            if (enhancementSet == null)
            {
                return false;
            }

            var setTypeName = DatabaseAPI.GetSetTypeByIndex(enhancementSet.SetType).Name;
            return !string.IsNullOrWhiteSpace(setTypeName) &&
                   setTypeName.IndexOf("Pet", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public Damage GetDamage()
        {
            if (!Power.ShouldIncludeDamageEffect(this))
            {
                return new Damage { Type = Enums.eDamage.None, Value = 0 };
            }

            var owner = power ?? GetPower();
            return new Damage
            {
                Type = DamageType,
                Value = Power.GetDamageEffectTotal(this, owner, absolute: false, applyReturnScaling: false)
            };
        }

        public object Clone()
        {
            return new Effect(this);
        }

        private static string BuildCs(string iValue, string iStr, bool noComma = false)
        {
            if (string.IsNullOrEmpty(iValue))
            {
                return iStr;
            }

            if (!string.IsNullOrEmpty(iStr))
            {
                iStr += noComma ? " " : ", ";
            }

            iStr += iValue;

            return iStr;
        }

        public string SummonedEntityName
        {
            get
            {
                var summonId = nSummon;
                return summonId switch
                {
                    <= -1 => Summon,
                    > -1 when summonId < DatabaseAPI.Database.Entities.Length => DatabaseAPI.Database.Entities[summonId]
                        .DisplayName,
                    _ => ""
                };
            }
        }

        public EffectIdentifier GenerateIdentifier()
        {
            return new EffectIdentifier
            {
                Mag = BuffedMag,
                EffectType = EffectType,
                ETModifies = ETModifies,
                ToWho = ToWho,
                PvMode = PvMode,
                Suppression = Suppression,
                ConditionIdentity = ConditionIdentity,
                IgnoreScaling = IgnoreScaling,
                IgnoreStrength = IgnoreStrength,
                IgnoreED = IgnoreED,
                Buffable = Buffable,
                Probability = Probability,
                Duration = Duration,
                Ticks = Ticks,
                ApplicationPeriodSeconds = ApplicationPeriodSeconds,
                Stacking = Stacking,
                RequiresToHitCheck = RequiresToHitCheck,
                CancelOnMiss = CancelOnMiss,
                Resistible = Resistible,
                DelayedTime = DelayedTime,
                PPM = ProcsPerMinute
            };
        }
    }

    public struct Damage
    {
        public Enums.eDamage Type;
        public float Value;
    }

    public class KeyValue<TKey, TValue>
    {
        public TKey Key { get; set; }
        public TValue Value { get; set; }

        public KeyValue()
        {
            Validated = false;
        }

        public KeyValue(TKey key, TValue value)
        {
            Key = key;
            Value = value;
        }

        public bool Validated { get; set; }
    }

    public struct EffectIdentifier
    {
        public float Mag;
        public Enums.eEffectType EffectType;
        public Enums.eEffectType ETModifies;
        public Enums.eToWho ToWho;
        public Enums.ePvX PvMode;
        public Enums.eSuppress Suppression;
        public string ConditionIdentity;
        public bool IgnoreScaling;
        public bool IgnoreStrength;
        public bool IgnoreED;
        public bool Buffable;
        public float Probability;
        public float Duration;
        public int Ticks;
        internal float ApplicationPeriodSeconds;
        public Enums.eStacking Stacking;
        public bool RequiresToHitCheck;
        public bool CancelOnMiss;
        public bool Resistible;
        public float DelayedTime;
        public float PPM;

        /// <summary>
        /// Compare an EffectIdentifier instance against another.
        /// </summary>
        /// <remarks>Only atomic fields are taken in account here, comparing conditionals yields to aberrant results</remarks>
        /// <param name="target">The other EffectIdentifier instance to compare with.</param>
        /// <returns>true if all atomic fields are equals, false otherwise. For floats, they're considered equals when distance is below float.Epsilon .</returns>
        public bool Compare(EffectIdentifier target)
        {
            return Math.Abs(Math.Round(Mag, 3) - Math.Round(target.Mag, 3)) < float.Epsilon &
                   EffectType == target.EffectType &
                   ETModifies == target.ETModifies &
                   ToWho == target.ToWho &
                   PvMode == target.PvMode &
                   Suppression == target.Suppression &
                   string.Equals(ConditionIdentity, target.ConditionIdentity, StringComparison.OrdinalIgnoreCase) &
                   IgnoreScaling == target.IgnoreScaling &
                   IgnoreStrength == target.IgnoreStrength &
                   IgnoreED == target.IgnoreED &
                   Buffable == target.Buffable &
                   Math.Abs(Probability - target.Probability) < float.Epsilon &
                   Math.Abs(Duration - target.Duration) < float.Epsilon &
                   Ticks == target.Ticks &
                   Math.Abs(ApplicationPeriodSeconds - target.ApplicationPeriodSeconds) < float.Epsilon &
                   Stacking == target.Stacking &
                   RequiresToHitCheck == target.RequiresToHitCheck &
                   CancelOnMiss == target.CancelOnMiss &
                   Resistible == target.Resistible &
                   Math.Abs(DelayedTime - target.DelayedTime) < float.Epsilon &
                   Math.Abs(PPM - target.PPM) < float.Epsilon;
            //Conditionals.Equals(target.Conditionals);
        }
    }
}
