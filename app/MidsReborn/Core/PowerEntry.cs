using System;
using System.Drawing;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.PlannerRulesets;
using MidsReborn.Data;

namespace Mids_Reborn.Core
{
    public class PowerEntry : ICloneable
    {
        internal static IReadOnlyList<PlannerInputDefinition> GetPlannerInputs(IPower? power)
        {
            return power is Power definition ? definition.PlannerInputDefinitions : [];
        }

        internal static IReadOnlyList<(string Key, string Group, int Maximum, int Minimum)> GetSharedPlannerLimits(
            IPower? power)
        {
            return GetPlannerInputs(power)
                .Where(input => !string.IsNullOrWhiteSpace(input.SharedLimitGroup) &&
                                input.SharedLimitMaximum > 0)
                .Select(input => (input.Key, input.SharedLimitGroup, input.SharedLimitMaximum, input.Minimum))
                .ToArray();
        }

        internal static bool TryGetRecastOverlapInput(IPower? power, out string key,
            out int minimum, out int maximum, out int durationSeconds)
        {
            key = string.Empty;
            minimum = maximum = durationSeconds = 0;
            var descriptor = GetPlannerInputs(power).FirstOrDefault(item =>
                item.Kind == "recast-overlap");
            durationSeconds = descriptor.DurationSeconds;
            if (string.IsNullOrWhiteSpace(descriptor.Key) || descriptor.Minimum != 1 ||
                descriptor.Maximum is < 2 or > 5 || durationSeconds <= 0) return false;
            key = descriptor.Key;
            minimum = descriptor.Minimum;
            maximum = descriptor.Maximum;
            return true;
        }

        internal static int GetFeasibleRecastMaximum(IPower? metadataPower, IPower? effectivePower)
        {
            if (!TryGetRecastOverlapInput(metadataPower, out _, out var minimum,
                    out var maximum, out var durationSeconds)) return 0;
            if (effectivePower == null || !float.IsFinite(effectivePower.RechargeTime) ||
                effectivePower.RechargeTime < 0 || !float.IsFinite(effectivePower.ArcanaCastTime) ||
                effectivePower.ArcanaCastTime <= 0) return minimum;

            // Recharge starts after the cast. A later cast's buff must land before
            // the first application expires to be simultaneously active.
            var interval = (double)effectivePower.RechargeTime + effectivePower.ArcanaCastTime;
            var feasible = minimum;
            for (var copies = minimum + 1; copies <= maximum; copies++)
            {
                if ((copies - 1) * interval >= durationSeconds) break;
                feasible = copies;
            }
            return feasible;
        }

        internal static IReadOnlyDictionary<string, int> GetEffectivePlannerInputs(IPower? power, PowerEntry? entry)
            => GetEffectivePlannerInputs(power, entry, GetPlannerInputs(power));

        private static IReadOnlyDictionary<string, int> GetEffectivePlannerInputs(IPower? power, PowerEntry? entry,
            IReadOnlyList<PlannerInputDefinition> descriptors)
        {
            var values = descriptors.ToDictionary(input => input.Key,
                input => Math.Clamp(entry?.PlannerInputs.GetValueOrDefault(input.Key, input.DefaultValue)
                    ?? input.DefaultValue, input.Minimum, input.Maximum), StringComparer.Ordinal);
            if (values.Count > 1) ApplySharedPlannerLimits(power, values);
            return values;
        }

        internal static bool SetPlannerInput(IPower power, PowerEntry entry, string key, int requested)
        {
            var descriptors = GetPlannerInputs(power);
            var descriptor = descriptors.FirstOrDefault(input => input.Key == key);
            if (string.IsNullOrWhiteSpace(descriptor.Key)) return false;
            var before = GetEffectivePlannerInputs(power, entry);
            var values = descriptors.ToDictionary(input => input.Key,
                input => Math.Clamp(entry.PlannerInputs.GetValueOrDefault(input.Key, input.DefaultValue),
                    input.Minimum, input.Maximum), StringComparer.Ordinal);
            values[key] = Math.Clamp(requested, descriptor.Minimum, descriptor.Maximum);
            ApplySharedPlannerLimits(power, values, key);
            var shared = GetSharedPlannerLimits(power);
            var group = shared.FirstOrDefault(item => item.Key == key).Group;
            var correctedStoredValue = entry.PlannerInputs.TryGetValue(key, out var stored) && stored != values[key];
            if (!string.IsNullOrWhiteSpace(group))
                correctedStoredValue |= shared.Where(item => item.Group == group).Any(item =>
                    entry.PlannerInputs.TryGetValue(item.Key, out var previous) && previous != values[item.Key]);
            var changed = correctedStoredValue || values.Any(item => before[item.Key] != item.Value);
            if (!changed) return false;
            entry.PlannerInputs[key] = values[key];
            if (!string.IsNullOrWhiteSpace(group))
                foreach (var item in shared.Where(item => item.Group == group))
                    entry.PlannerInputs[item.Key] = values[item.Key];
            return true;
        }

        private static void ApplySharedPlannerLimits(IPower? power, Dictionary<string, int> values,
            string? preferredKey = null)
        {
            foreach (var group in GetSharedPlannerLimits(power).GroupBy(item => item.Group, StringComparer.Ordinal))
            {
                var ordered = group.OrderBy(item => item.Key == preferredKey ? 0 : 1).ToArray();
                var remaining = Math.Max(0, ordered[0].Maximum - ordered.Sum(item => item.Minimum));
                foreach (var item in ordered)
                {
                    if (!values.TryGetValue(item.Key, out var requested)) continue;
                    var allowed = Math.Max(item.Minimum, Math.Min(requested, item.Minimum + remaining));
                    values[item.Key] = allowed;
                    remaining -= allowed - item.Minimum;
                }
            }
        }

        internal static IReadOnlyList<PlannerInputBinding> GetPlannerInputBindings(
            IPower? power, string? inputKey = null)
        {
            IReadOnlyList<PlannerInputBinding> bindings = power is Power definition
                ? definition.PlannerInputBindings
                : [];
            return string.IsNullOrWhiteSpace(inputKey)
                ? bindings
                : bindings.Where(binding => binding.InputKey.Equals(inputKey, StringComparison.Ordinal)).ToArray();
        }

        internal static bool TryGetAdaptiveRechargeInput(IPower? power, out string key, out string label,
            out int minimum, out int maximum, out int defaultValue, out float secondsPerFoe)
        {
            key = label = string.Empty;
            minimum = maximum = defaultValue = 0;
            secondsPerFoe = 0f;
            var descriptor = GetPlannerInputs(power).FirstOrDefault(input =>
                GetPlannerInputBindings(power, input.Key).Any(binding =>
                    binding.Kind == "adjust-recharge-timer"));
            if (string.IsNullOrWhiteSpace(descriptor.Key)) return false;
            var binding = GetPlannerInputBindings(power, descriptor.Key).First(item =>
                item.Kind == "adjust-recharge-timer");
            key = descriptor.Key;
            label = descriptor.Label;
            minimum = descriptor.Minimum;
            maximum = descriptor.Maximum;
            defaultValue = descriptor.DefaultValue;
            secondsPerFoe = binding.SecondsPerFoe;
            return !string.IsNullOrWhiteSpace(key) && minimum >= 0 && maximum >= minimum &&
                   defaultValue >= minimum && defaultValue <= maximum &&
                   float.IsFinite(secondsPerFoe) && secondsPerFoe > 0f;
        }

        internal static bool TryGetSetRechargeOnHitInput(IPower? power, out string key,
            out int minimum, out int maximum, out int defaultValue, out float secondsOnHit)
        {
            key = string.Empty;
            minimum = maximum = defaultValue = 0;
            secondsOnHit = 0f;
            var input = GetPlannerInputs(power).FirstOrDefault(item =>
                GetPlannerInputBindings(power, item.Key).Any(binding => binding.Kind == "set-recharge-on-hit"));
            if (string.IsNullOrWhiteSpace(input.Key)) return false;
            var bindings = GetPlannerInputBindings(power, input.Key)
                .Where(binding => binding.Kind == "set-recharge-on-hit").ToArray();
            if (bindings.Length != 2 || bindings.Any(binding => binding.CopyLimit != 1 ||
                    binding.SecondsPerFoe != bindings[0].SecondsPerFoe)) return false;
            key = input.Key;
            minimum = input.Minimum;
            maximum = input.Maximum;
            defaultValue = input.DefaultValue;
            secondsOnHit = bindings[0].SecondsPerFoe;
            return minimum == 0 && maximum >= 1 && defaultValue >= minimum &&
                   defaultValue <= maximum && float.IsFinite(secondsOnHit) && secondsOnHit > 0f;
        }

        internal static bool TryGetSharedStackRecharge(IPower? power, out string stackPowerName,
            out int maximumConsumed, out float secondsPerStack)
        {
            stackPowerName = string.Empty;
            maximumConsumed = 0;
            secondsPerStack = 0f;
            var bindings = GetPlannerInputBindings(power)
                .Where(binding => binding.Kind == "shared-stack-recharge").ToArray();
            if (bindings.Length != 1 || !DataKey.TryParse(bindings[0].GrantedPowerKey, out var stackKey) ||
                stackKey.Kind != "power" || bindings[0].InputKey.Length != 0 ||
                bindings[0].CopyLimit < 1 || bindings[0].SecondsPerFoe <= 0f)
                return false;
            stackPowerName = stackKey.Identity;
            maximumConsumed = bindings[0].CopyLimit;
            secondsPerStack = bindings[0].SecondsPerFoe;
            return true;
        }

        internal static void PrepareDeclaredSelfGrant(IPower power, PowerEntry? entry)
        {
            if (entry?.Power == null) return;
            var values = GetEffectivePlannerInputs(entry.Power, entry);
            foreach (var binding in GetPlannerInputBindings(entry.Power).Where(binding =>
                         binding.Kind == "assumed-self-grant" &&
                         values.GetValueOrDefault(binding.InputKey) > 0))
            {
                var grant = power.Effects.SingleOrDefault(effect =>
                    BindingMatchesSource(binding.PowerKey, binding.SourceSelector, effect.OmniSource));
                if (grant == null || grant.EffectType != Enums.eEffectType.GrantPower ||
                    grant.ToWho != Enums.eToWho.Self ||
                    !DataKey.TryParse(binding.GrantedPowerKey, out var grantedKey) ||
                    !string.Equals(grant.Summon, grantedKey.Identity, StringComparison.OrdinalIgnoreCase) ||
                    grant.AdvancedConditions?.Rows.Count != 2)
                    throw new InvalidDataException(
                        $"Declared self grant no longer matches '{binding.SourceSelector}'. Rebuild the provider package.");

                // The selected stack count declares that this source-triggered
                // self grant happened. Remove its target-only trigger only on
                // this calculation copy, then use the usual grant expansion.
                grant.AdvancedConditions.Rows.Clear();
            }
        }

        internal static void ApplyPlannerScenarioMetadata(IPower power, PowerEntry? entry, Build ownerBuild)
        {
            var metadataPower = entry?.Power ?? power;
            if (metadataPower is Power { PrimaryPayloadPowerKey: { Length: > 0 } payloadKey } &&
                DataKey.TryParse(payloadKey, out var parsedPayload) &&
                DatabaseAPI.GetPowerByFullName(parsedPayload.Identity) is { } payloadPower)
            {
                power.EffectArea = payloadPower.EffectArea;
                power.Radius = payloadPower.Radius;
                power.Arc = payloadPower.Arc;
                power.MaxTargets = payloadPower.MaxTargets;
            }

            var inputs = GetPlannerInputs(metadataPower);
            var descriptors = inputs.ToDictionary(input => input.Key, StringComparer.Ordinal);
            var inputValues = GetEffectivePlannerInputs(metadataPower, entry, inputs);
            var bindings = GetPlannerInputBindings(metadataPower);
            foreach (var binding in bindings.Where(binding =>
                         binding.Kind == "expression-variable" &&
                         binding.Variable.Equals("distance", StringComparison.OrdinalIgnoreCase) &&
                         descriptors.ContainsKey(binding.InputKey)))
            {
                var descriptor = descriptors[binding.InputKey];
                var value = inputValues[descriptor.Key];
                foreach (var effect in power.Effects.Where(effect =>
                             BindingMatchesSource(binding.PowerKey, binding.SourceSelector, effect.OmniSource)))
                {
                    if (string.IsNullOrWhiteSpace(effect.Expressions.Magnitude)) continue;
                    effect.Expressions.Magnitude = Regex.Replace(
                        effect.Expressions.Magnitude,
                        @"\bdistance\b",
                        value.ToString(CultureInfo.InvariantCulture),
                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    effect.AttribType = Enums.eAttribType.Expression;
                }
            }

            foreach (var binding in bindings.Where(binding => binding.Kind is
                         "repeat-source-count" or "source-group-total-count" or "source-presence-count" or
                         "combat-context-team-count" or "additional-endurance-cost" or
                         "source-active-until"))
            {
                var requested = binding.Kind switch
                {
                    "combat-context-team-count" => ownerBuild.CombatContextState.TeamRoster.Count(slot => slot.InRange),
                    "source-group-total-count" => inputs.Where(input =>
                            input.SharedLimitGroup == descriptors[binding.InputKey].SharedLimitGroup)
                        .Sum(input => ResolvePlannerCount(input.Key, inputValues)),
                    _ => ResolvePlannerCount(binding.InputKey, inputValues)
                };
                if (!string.IsNullOrWhiteSpace(binding.PriorInputKey))
                    requested += ResolvePlannerCount(binding.PriorInputKey, inputValues);
                if (binding.CopyLimit > 0) requested = Math.Min(requested, binding.CopyLimit);
                requested = Math.Max(0, requested);

                foreach (var effect in power.Effects.Where(effect =>
                             BindingMatchesSource(binding.PowerKey, binding.SourceSelector, effect.OmniSource)))
                {
                    if (binding.Kind == "source-active-until")
                    {
                        if (requested >= binding.Minimum) effect.Scale = 0f;
                        continue;
                    }

                    if (binding.Kind == "source-presence-count")
                    {
                        if (requested == 0) effect.Scale = 0f;
                        continue;
                    }

                    if (binding.Kind == "additional-endurance-cost")
                    {
                        // Omni's per-target endurance drains use the source table and scale
                        // with a zero literal magnitude. The Mids effect model represents that
                        // table-scaled unit with magnitude 1; normalize only this exact,
                        // validated binding before applying the requested recipient count.
                        if (effect is Effect concreteEffect &&
                            concreteEffect.AttribType == Enums.eAttribType.Magnitude &&
                            Math.Abs(concreteEffect.nMagnitude) <= float.Epsilon &&
                            Math.Abs(concreteEffect.Scale) > float.Epsilon)
                            concreteEffect.nMagnitude = 1f;
                        effect.Scale *= requested;
                        continue;
                    }

                    effect.Scale *= requested == 0
                        ? 0
                        : PlannerStackRules.GetPlannerVisibleCopyCount(effect, requested);

                    // The declared local count stands for qualifying targets. Satisfy
                    // that target check only on this calculation copy of the effect.
                    if (requested > 0 && binding.TargetQualification != PlannerInputTargetQualification.None)
                        SatisfyPlannerTargetQualification(effect, binding.TargetQualification);
                }
            }

        }

        internal static void ApplyPlannerAdditionalEnduranceCost(IPower power, PowerEntry? entry)
        {
            var metadataPower = entry?.Power ?? power;
            var bindings = GetPlannerInputBindings(metadataPower)
                .Where(binding => binding.Kind == "additional-endurance-cost")
                .ToArray();
            if (bindings.Length == 0) return;
            var additionalCost = power.Effects.Where(effect =>
                    effect.PvXInclude() &&
                    effect.CanInclude() &&
                    !PlannerEffectSourceSupport.IsSuppressedByScenario(effect) &&
                    bindings.Any(binding => BindingMatchesSource(
                        binding.PowerKey, binding.SourceSelector, effect.OmniSource)))
                .Sum(effect => Math.Abs(effect.BuffedMag));
            power.EndCost += additionalCost;
        }

        private static int ResolvePlannerCount(string inputKey, IReadOnlyDictionary<string, int> values) =>
            !string.IsNullOrWhiteSpace(inputKey) && values.TryGetValue(inputKey, out var value) ? value : 0;

        private static void SatisfyPlannerTargetQualification(
            IEffect effect, PlannerInputTargetQualification qualification)
        {
            if (qualification == PlannerInputTargetQualification.SourceAssignedTargetRank)
            {
                const string prefix = "Warshade_Defensive.Umbral_Aura.Stygian_Circle:effect[";
                var expectedRows = effect.OmniSource.StartsWith(prefix + "1]:template[0]:", StringComparison.Ordinal) ? 7
                    : effect.OmniSource.StartsWith(prefix + "2]:template[0]:", StringComparison.Ordinal) ? 2
                    : effect.OmniSource.StartsWith(prefix + "3]:template[0]:", StringComparison.Ordinal) ? 3
                    : effect.OmniSource.StartsWith(prefix + "4]:template[0]:", StringComparison.Ordinal) ? 2
                    : 0;
                var rankRows = effect.AdvancedConditions?.Rows;
                if (expectedRows == 0 || rankRows?.Count != expectedRows ||
                    rankRows.Any(row => row.Kind is not (AdvancedConditionKind.TargetArchetype or
                        AdvancedConditionKind.TargetEntityType)))
                    throw new InvalidDataException(
                        $"Rank-qualified planner input no longer matches '{effect.OmniSource}'. Rebuild the provider package.");

                // The selected count declares qualifying defeated targets for this
                // calculation copy, including a mix of ranks in one use.
                rankRows.Clear();
                return;
            }
            if (qualification != PlannerInputTargetQualification.NearbyPlayerAlly)
                throw new InvalidDataException($"Unsupported planner target qualification '{qualification}'.");

            var rows = effect.AdvancedConditions?.Rows;
            if (rows is not { Count: 2 } ||
                rows[0].Kind != AdvancedConditionKind.TargetEntityType ||
                rows[0].EvaluationMode != AdvancedConditionEvaluationMode.RuntimeTargetOnly ||
                rows[0].RawExpression != "!target>entref eq source>entref" ||
                rows[1].Kind != AdvancedConditionKind.TargetEntityType ||
                rows[1].EvaluationMode != AdvancedConditionEvaluationMode.RuntimeTargetOnly ||
                rows[1].RawExpression != "target>enttype eq 'player'")
                throw new InvalidDataException(
                    $"Planner target qualification no longer matches '{effect.OmniSource}'. Rebuild the provider package.");

            // Only the calculation copy changes. The package and authored power
            // keep both source conditions for inspection and future revisions.
            rows.Clear();
        }

        internal static bool BindingMatchesSource(string powerKey, string selector, string omniSource)
        {
            if (!DataKey.TryParse(powerKey, out var parsed) ||
                string.IsNullOrWhiteSpace(selector) || string.IsNullOrWhiteSpace(omniSource))
                return false;
            var sourceSelector = selector
                .Replace("].child_effects[", "]:child[", StringComparison.Ordinal)
                .Replace("].templates[", "]:template[", StringComparison.Ordinal);
            if (sourceSelector.StartsWith("effects[", StringComparison.Ordinal))
                sourceSelector = "effect[" + sourceSelector["effects[".Length..];
            return omniSource.StartsWith(
                       $"{parsed.Identity}:{sourceSelector}:attrib[",
                       StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsVisiblePlannerModeControl(IPower? power)
        {
            return power != null &&
                   DatabaseSessionManager.Instance.Current.RuntimePlannerState.ContainsControl(power) &&
                   power.ShowStatToggle &&
                   power.InherentType != Enums.eGridType.None;
        }

        public static bool ShouldDefaultAutoIncluded(IPower? power)
        {
            return power?.PowerType == Enums.ePowerType.Auto_ && !IsVisiblePlannerModeControl(power);
        }

        public static bool ShouldForceAutoIncluded(IPower? power)
        {
            return ShouldDefaultAutoIncluded(power) &&
                   power?.ShowStatToggle == false;
        }

        private static int GetInitialFreeSlotCount(IPower power)
        {
            if (!power.Slottable ||
                string.Equals(power.GetPowerSet()?.GroupName, "Incarnate", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            var policy = DatabaseAPI.GetBuildProgressionPolicy(MidsContext.Config?.DataPath);
            return Math.Clamp(policy.GetInitialFreeEnhancementSlotCount(), 0, 6);
        }

        public PowerEntry(IPower? power)
        {
            StatInclude = false;
            Level = -1;
            if (power == null)
            {
                IDXPower = -1;
                NIDPowerset = -1;
                NIDPower = -1;
            }
            else
            {
                IDXPower = power.PowerSetIndex;
                NIDPower = power.PowerIndex;
                NIDPowerset = power.PowerSetID;
            }

            Tag = false;
            Slots = Array.Empty<SlotEntry>();
            SubPowers = Array.Empty<PowerSubEntry>();
            VariableValue = 0;
            ProcInclude = false;
            InherentSlotsUsed = 0;
        }

        public PowerEntry(int iLevel = -1, IPower? power = null, bool chosen = false)
        {
            StatInclude = false;
            Level = iLevel;
            Chosen = chosen;
            InherentSlotsUsed = 0;
            if (power != null)
            {
                NIDPowerset = power.PowerSetID;
                IDXPower = power.PowerSetIndex;
                NIDPower = power.PowerIndex;
                if (power.NIDSubPower.Length > 0)
                {
                    SubPowers = new PowerSubEntry[power.NIDSubPower.Length];
                    for (var index = 0; index < SubPowers.Length; index++)
                    {
                        SubPowers[index] = new PowerSubEntry
                        {
                            nIDPower = power.NIDSubPower[index]
                        };
                        SubPowers[index].Powerset = DatabaseAPI.Database.Power[SubPowers[index].nIDPower].PowerSetID;
                        SubPowers[index].Power = DatabaseAPI.Database.Power[SubPowers[index].nIDPower].PowerSetIndex;
                    }
                }
                else
                {
                    SubPowers = Array.Empty<PowerSubEntry>();
                }

                var initialFreeSlotCount = GetInitialFreeSlotCount(power);
                if (initialFreeSlotCount > 0)
                {
                    Slots = new SlotEntry[initialFreeSlotCount];
                    for (var slotIndex = 0; slotIndex < Slots.Length; slotIndex++)
                    {
                        Slots[slotIndex].Enhancement = new I9Slot();
                        Slots[slotIndex].FlippedEnhancement = new I9Slot();
                        Slots[slotIndex].Level = iLevel;
                        Slots[slotIndex].Source = SlotSourceKind.AutoBase;
                    }
                }
                else
                {
                    Slots = Array.Empty<SlotEntry>();
                }

                if (ShouldDefaultAutoIncluded(power) ||
                    power.PowerType == Enums.ePowerType.Toggle && power.AlwaysToggle)
                {
                    StatInclude = true;
                }
            }
            else
            {
                IDXPower = -1;
                NIDPowerset = -1;
                NIDPower = -1;
                Slots = Array.Empty<SlotEntry>();
                SubPowers = Array.Empty<PowerSubEntry>();
            }

            Tag = false;
            if (Power != null && Power.VariableStart > Power.VariableMin && Power.VariableStart <= Power.VariableMax)
            {
                VariableValue = Power.VariableStart;
            }
            else
            {
                VariableValue = 0;
            }
            ProcInclude = false;
        }

        public int Level { get; set; }
        public int NIDPowerset { get; set; }
        public int IDXPower { get; set; }
        public int NIDPower { get; set; }
        public bool Tag { get; set; }
        public bool StatInclude { get; set; }
        public bool ProcInclude { get; set; }
        // Resolved activation for this build. Recomputed from StatInclude,
        // requirements, and planner state; never stored on the catalog power.
        public bool Active { get; set; }
        public int InherentSlotsUsed { get; set; }
        // Power-local declared scenario inputs. An absent key uses the package
        // descriptor default; an explicitly saved zero remains zero.
        public Dictionary<string, int> PlannerInputs { get; set; } = new(StringComparer.Ordinal);

        // Legacy stack/mode value belongs to this build entry. Previously the
        // same value was stored twice under unused "virtual" and "internal"
        // accessors, leaving two mutable copies for a single planner choice.
        public int VariableValue { get; set; }
        public SlotEntry[] Slots { get; set; }
        public PowerSubEntry[] SubPowers { get; set; }

        public bool Chosen { get; }

        public Enums.ePowerState State => Power == null
            ? Chosen ? Enums.ePowerState.Empty : Enums.ePowerState.Disabled
            : Enums.ePowerState.Used;

        public IPower? Power => DatabaseAPI.GetPowerDefinition(NIDPower);

        // The chosen value belongs to this build entry. Legacy calculation copies
        // can mirror it into Power.Stacks, but catalog definitions are never the
        // source of a character's stack count.
        internal int GetPlannerStackCount() =>
            DatabaseSessionManager.Instance.Current.RuntimePlannerState
                .GetMirroredStackValue(Power, VariableValue);

        public IPowerset? PowerSet => Power != null ? DatabaseAPI.Database.Powersets[Power.PowerSetID] : null;

        public bool AllowFrontLoading => Power is { AllowFrontLoading: true };

        public bool IsPurchasedSlotBeforePower(SlotEntry slot) =>
            !AllowFrontLoading && slot.Source == SlotSourceKind.Bought && slot.Level < Level;

        public string Name => Power != null ? Power.DisplayName : "";

        public bool IsSummonEntry => Power is { IsSummonPower: true };

        public bool IsPetEntry => Power is  { IsPetPower: true };

        public bool Virtual => !Chosen && SubPowers.Length > 0;

        public int SlotCount => Slots?.Length ?? 0;

        public object Clone()
        {
            var powerEntry = new PowerEntry(Level, Power, Chosen)
            {
                StatInclude = StatInclude,
                ProcInclude = ProcInclude,
                Active = Active,
                Tag = Tag,
                VariableValue = VariableValue,
                PlannerInputs = new Dictionary<string, int>(PlannerInputs, StringComparer.Ordinal),
                InherentSlotsUsed = InherentSlotsUsed,
                NIDPower = NIDPower,
                NIDPowerset = NIDPowerset,
                IDXPower = IDXPower,
                SubPowers = SubPowers.Select(source => new PowerSubEntry
                {
                    nIDPower = source.nIDPower,
                    Power = source.Power,
                    Powerset = source.Powerset,
                    StatInclude = source.StatInclude
                }).ToArray(),
                Slots = new SlotEntry[Slots.Length]
            };
            for (var index = 0; index < SlotCount; index++)
            {
                powerEntry.Slots[index].Level = Slots[index].Level;
                powerEntry.Slots[index].Source = Slots[index].Source;
                powerEntry.Slots[index].GrantedRuleId = Slots[index].GrantedRuleId;
                powerEntry.Slots[index].Enhancement = Slots[index].Enhancement.Clone() as I9Slot;
                powerEntry.Slots[index].FlippedEnhancement = Slots[index].FlippedEnhancement.Clone() as I9Slot;
            }

            return powerEntry;
        }

        internal bool ClearActiveEnhancements()
        {
            var changed = false;
            for (var i = 0; i < SlotCount; i++)
            {
                if (Slots[i].Enhancement.Enh < 0) continue;
                Slots[i].Enhancement = new I9Slot();
                changed = true;
            }
            return changed;
        }

        public void ClearInvisibleSlots()
        {
            Slots = SlotCount switch
            {
                > 0 when (Power == null && !Chosen || Power is {Slottable: false}) => Array.Empty<SlotEntry>(),
                > 6 => Slots.Take(6).ToArray(),
                _ => Slots
            };
        }

        public void Assign(PowerEntry? iPe)
        {
            Level = iPe.Level;
            NIDPowerset = iPe.NIDPowerset;
            IDXPower = iPe.IDXPower;
            NIDPower = iPe.NIDPower;
            Tag = iPe.Tag;
            StatInclude = iPe.StatInclude;
            Active = iPe.Active;
            VariableValue = iPe.VariableValue;
            PlannerInputs = new Dictionary<string, int>(iPe.PlannerInputs, StringComparer.Ordinal);
            ProcInclude = iPe.ProcInclude;
            InherentSlotsUsed = iPe.InherentSlotsUsed;
            if (iPe.Slots != null)
            {
                Slots = new SlotEntry[iPe.Slots.Length];
                for (var index = 0; index < Slots.Length; index++)
                {
                    Slots[index].Assign(iPe.Slots[index]);
                }
            }
            else
            {
                Slots = Array.Empty<SlotEntry>();
            }

            if (iPe.SubPowers != null)
            {
                SubPowers = new PowerSubEntry[iPe.SubPowers.Length];
                for (var index = 0; index < SubPowers.Length; index++)
                {
                    SubPowers[index].Assign(iPe.SubPowers[index]);
                }
            }
            else
            {
                SubPowers = Array.Empty<PowerSubEntry>();
            }
        }

        public bool HasProc()
        {
            for (var index = 0; index < SlotCount; index++)
            {
                if (Slots[index].Enhancement.Enh < 0) continue;
                var enh = DatabaseAPI.Database.Enhancements[Slots[index].Enhancement.Enh];
                if (EnhancementProcRules.IsProcToggleEligible(enh))
                {
                    return true;
                }
            }
            return false;
        }

        public bool CanIncludeForStats(Build ownerBuild)
        {
            ArgumentNullException.ThrowIfNull(ownerBuild);
            var power = Power;
            if (power == null)
            {
                return false;
            }

            if (!power.ShowStatToggle)
            {
                return false;
            }

            // Combat Context owns meter state; its build tile is not a second on/off switch.
            if (DatabaseSessionManager.Instance.Current.RuntimePlannerState.IsCombatMeterControl(power.FullName))
            {
                return false;
            }

            // Informational and context-computed archetype inherents are automatic.
            // Their effects remain active, but the build tile must not imply that the
            // player can independently toggle the mechanic.
            if (InherentPowerOrder.IsAutomatic(power))
            {
                return false;
            }

            if (DatabaseSessionManager.Instance.Current.RuntimePlannerState.IsControlForced(power, ownerBuild))
            {
                return false;
            }

            if (IsVisiblePlannerModeControl(power))
            {
                return true;
            }

            return power?.PowerType switch
            {
                Enums.ePowerType.Auto_ => true,
                Enums.ePowerType.Click when power.ClickBuff => !IsPetOnlyClick(power),
                Enums.ePowerType.Toggle => true,
                _ => false
            };
        }

        // Legacy callers outside build evaluation still use the selected UI build.
        // Calculations and current UI callers pass their owner explicitly above.
        [Obsolete("Pass the owning Build to CanIncludeForStats(Build).")]
        public bool CanIncludeForStats() =>
            MidsContext.Character?.CurrentBuild is { } build && CanIncludeForStats(build);

        internal static bool IsPetOnlyClick(IPower? power)
        {
            if (power?.PowerType != Enums.ePowerType.Click) return false;
            var affected = power.EntitiesAffected;
            return affected.HitsPets() && !affected.HitsCaster() &&
                   !affected.HitsFriends() && !affected.HitsFoes();
        }

        public void CheckVariableBounds()
        {
            if (Power is not { VariableEnabled: true })
            {
                VariableValue = 0;
            }
            else if (Power.VariableMin > VariableValue)
            {
                VariableValue = Power.VariableMin;
            }
            else
            {
                if (Power.VariableMax >= VariableValue)
                    return;
                VariableValue = Power.VariableMax;
            }
        }

        public void ValidateSlots()
        {
            for (var index = 0; index < Slots.Length; index++)
            {
                if (!DatabaseAPI.ValidateEnhancementForPower(Power, Slots[index].Enhancement.Enh).IsValid)
                {
                    Slots[index].Enhancement = new I9Slot();
                }

                if (!DatabaseAPI.ValidateEnhancementForPower(Power, Slots[index].FlippedEnhancement.Enh).IsValid)
                {
                    Slots[index].FlippedEnhancement = new I9Slot();
                }
            }
        }

        public void Reset()
        {
            NIDPowerset = -1;
            IDXPower = -1;
            NIDPower = -1;
            Tag = false;
            StatInclude = false;
            ProcInclude = false;
            Active = false;
            InherentSlotsUsed = 0;
            SubPowers = Array.Empty<PowerSubEntry>();
            if (Slots.Length != 1 || Slots[0].Enhancement.Enh != -1)
                return;
            Slots = Array.Empty<SlotEntry>();
        }

        public PopUp.Section? PopSubPowerListing(string sTitle, Color disabledColor, Color enabledColor)
        {
            var section = new PopUp.Section();
            section.Add(sTitle, PopUp.Colors.Title);
            foreach (var subPower in SubPowers)
            {
                if (subPower.nIDPower > -1)
                {
                    section.Add(DatabaseAPI.Database.Power[subPower.nIDPower].DisplayName, subPower.StatInclude ? enabledColor : disabledColor, 0.9f, FontStyle.Bold, 1);
                }
            }

            return section;
        }

        public int AddSlot(int iLevel, bool isInherent = false)
        {
            return AddSlot(iLevel, isInherent ? SlotSourceKind.Granted : SlotSourceKind.Bought);
        }

        public int AddSlot(int iLevel, SlotSourceKind source, string? grantedRuleId = null)
        {
            int slotIdx;
            if ((Slots.Length > 5) | !DatabaseAPI.Database.Power[NIDPower].Slottable)
            {
                slotIdx = -1;
            }
            else
            {
                int index1;
                if (Slots.Length == 0)
                {
                    Slots = new SlotEntry[1];
                    index1 = 0;
                }
                else
                {
                    var num2 = 0;
                    for (var index2 = 1; index2 < Slots.Length; index2++)
                    {
                        if (Slots[index2].Level <= iLevel)
                        {
                            num2 = index2;
                        }
                    }

                    index1 = num2 + 1;

                    var slotEntryArray = new SlotEntry[Slots.Length + 1];

                    var index3 = -1;

                    for (var index2 = 0; index2 < slotEntryArray.Length; index2++)
                    {
                        if (index2 == index1)
                        {
                            continue;
                        }
                        ++index3;
                        slotEntryArray[index2].Assign(Slots[index3]);
                    }

                    Slots = new SlotEntry[slotEntryArray.Length];
                    for (var index2 = 0; index2 < Slots.Length; index2++)
                    {
                        if (index2 == index1)
                        {
                            continue;
                        }
                        Slots[index2].Assign(slotEntryArray[index2]);
                    }
                }

                Slots[index1].Enhancement = new I9Slot();
                Slots[index1].FlippedEnhancement = new I9Slot();
                Slots[index1].Level = iLevel;
                Slots[index1].Source = source;
                Slots[index1].GrantedRuleId = source == SlotSourceKind.Granted ? grantedRuleId : null;
                slotIdx = index1;
            }
            return slotIdx;
        }

        public int AddSlot2(int lvl)
        {
            if ((Slots.Length > 5) | !DatabaseAPI.Database.Power[NIDPower].Slottable)
            {
                return -1;
            }
            else
            {
                if (Slots.Length == 0)
                {
                    Slots = new SlotEntry[1];
                    Slots[0].Enhancement = new I9Slot();
                    Slots[0].FlippedEnhancement = new I9Slot();
                    Slots[0].Level = lvl;
                    Slots[0].Source = SlotSourceKind.AutoBase;

                    return 0;
                }

                var slotsList = Slots.ToList();
                slotsList.Add(new SlotEntry
                {
                    Enhancement = new I9Slot(),
                    FlippedEnhancement = new I9Slot(),
                    Level = lvl,
                    Source = SlotSourceKind.Bought
                });

                Slots = slotsList.ToArray();

                return Slots.Length - 1;
            }
        }

        public bool CanRemoveSlot(int slotIdx, out string message)
        {
            message = string.Empty;
            if (slotIdx < 0 || slotIdx > Slots.Length - 1)
            {
                return false;
            }

            if ((slotIdx == 0) & (NIDPowerset > -1))
            {
                message = "This slot was added automatically and can't be removed without also removing the power.";
                return false;
            }

            if (slotIdx > 0 && Slots[slotIdx].Source == SlotSourceKind.Granted)
            {
                message = "This fixed slot is supplied by the active provider and cannot be removed or reassigned.";
                return false;
            }

            if (slotIdx != 0 || Slots.Length <= 1)
            {
                return true;
            }

            message = "This slot was added automatically with a power, and can't be removed until you've removed all other slots from this power.";
            return false;
        }

        public void RemoveBoughtSlots()
        {
            if (Slots.Length <= 1)
            {
                return;
            }

            Slots = Slots
                .Where((slot, index) => index == 0 || slot.Source == SlotSourceKind.Granted)
                .ToArray();
            InherentSlotsUsed = Slots.Count(slot => slot.Source == SlotSourceKind.Granted);
        }
    }
}
