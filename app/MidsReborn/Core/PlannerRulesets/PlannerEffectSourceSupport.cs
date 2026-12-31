using System.Text.RegularExpressions;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Omni;

namespace Mids_Reborn.Core.PlannerRulesets;

internal static partial class PlannerEffectSourceSupport
{
    public static bool IsSuppressedByScenario(IEffect effect)
    {
        var config = MidsContext.Config;
        if (config == null) return false;
        var recipient = (effect as Effect)?.ScenarioRecipient;
        if (recipient.HasValue && recipient != PlannerBuildRecipientKind.Player ||
            !recipient.HasValue && effect.GetPower()?.IsPetPower == true) return false;

        var self = effect.ToWho is Enums.eToWho.Self or Enums.eToWho.All or Enums.eToWho.Unspecified;
        var buildState = CombatContextState.TryGetActiveBuildState();
        var suppression = buildState == null
            ? config.Suppression
            : CombatContextState.GetEffectiveSuppression(buildState);
        if (self && (effect.Suppression & suppression) != Enums.eSuppress.None) return true;

        // Server NearGround does not prevent disabling status attributes from applying.
        if (!effect.NearGround || effect.EffectType == Enums.eEffectType.Mez &&
            effect.MezType is Enums.eMez.Held or Enums.eMez.Stunned or Enums.eMez.Immobilized or Enums.eMez.Sleep) return false;
        return self
            ? !config.CombatContextSettings.PlayerSettings.NearGround
            : !config.CombatContextSettings.TargetSettings.NearGround;
    }

    public static string GetCastAvailabilityDiagnostic(IPower power)
    {
        var context = MidsContext.Config?.CombatContextSettings;
        if (context == null) return string.Empty;
        if (power.CastFlags.HasFlag(Enums.eCastFlags.NearGround) && !context.PlayerSettings.NearGround)
            return "Cannot cast in this scenario: player must be near ground. Existing active effects are evaluated separately.";
        if (power.CastFlags.HasFlag(Enums.eCastFlags.TargetNearGround) && !context.TargetSettings.NearGround)
            return "Cannot cast in this scenario: enemy target must be near ground. Existing active effects are evaluated separately.";
        return string.Empty;
    }

    public static string DescribeSuppression(Enums.eSuppress flag) => flag switch
    {
        Enums.eSuppress.Sleep => "Asleep",
        Enums.eSuppress.Knocked => "Knocked back / down",
        Enums.eSuppress.Attacked => "Made an attack",
        Enums.eSuppress.AttackedNoException => "Made an attack (including this power)",
        Enums.eSuppress.ActivateAttackClick => "Activated a click attack",
        Enums.eSuppress.ActivatedPower => "Activated a power",
        Enums.eSuppress.AttackedByOther => "Attacked by another entity",
        Enums.eSuppress.HitByOther => "Hit by another entity",
        Enums.eSuppress.HitByFoe => "Hit by a foe",
        Enums.eSuppress.Damaged => "Took damage",
        Enums.eSuppress.MissionObjectClick => "Interacted with a mission object",
        Enums.eSuppress.Helped => "Used a helpful power",
        Enums.eSuppress.Phased1 => "Phased (legacy effect flag)",
        Enums.eSuppress.CommandedPet => "Commanded a pet",
        Enums.eSuppress.PseudoPetAttacked => "Pseudo-pet attacked",
        Enums.eSuppress.PseudoPetHelped => "Pseudo-pet used a helpful power",
        _ => flag.ToString()
    };

    public static bool ShouldSuppressFallbackEffect(IEffect? effect)
    {
        if (effect == null || !HasFallbackTag(effect))
        {
            return false;
        }

        var ownerPower = effect.GetPower();
        if (ownerPower?.Effects == null || string.IsNullOrWhiteSpace(effect.OmniSource))
        {
            return false;
        }

        var fallbackKey = NormalizeFallbackComparableSource(effect.OmniSource);
        if (string.IsNullOrWhiteSpace(fallbackKey))
        {
            return false;
        }

        return ownerPower.Effects.Any(peer =>
            !ReferenceEquals(peer, effect) &&
            !HasFallbackTag(peer) &&
            AreEquivalentFallbackPeers(effect, peer) &&
            string.Equals(
                NormalizeFallbackComparableSource(peer.OmniSource),
                fallbackKey,
                StringComparison.OrdinalIgnoreCase));
    }

    public static bool HasFallbackTag(IEffect? effect)
    {
        return effect?.EffectTags.Any(tag =>
            !string.IsNullOrWhiteSpace(tag) &&
            tag.StartsWith("Fallback", StringComparison.OrdinalIgnoreCase)) == true;
    }

    public static bool IsResolvedGlobalBoostRuntimePayload(IEffect? effect)
    {
        return effect is
               {
                   Absorbed_Effect: true,
                   Absorbed_PowerType: Enums.ePowerType.GlobalBoost,
                   AdvancedConditions.Rows.Count: > 0
               } &&
               effect.AdvancedConditions.Rows.All(row =>
                   row.EvaluationMode is AdvancedConditionEvaluationMode.RuntimeTargetOnly or
                       AdvancedConditionEvaluationMode.ReportOnly);
    }

    private static string NormalizeFallbackComparableSource(string? omniSource)
    {
        if (string.IsNullOrWhiteSpace(omniSource))
        {
            return string.Empty;
        }

        var normalized = omniSource.Trim();
        normalized = EffectGroupIndexRegex().Replace(normalized, ":effect[*]");
        normalized = ChildGroupIndexRegex().Replace(normalized, ":child[*]");
        return normalized;
    }

    private static bool AreEquivalentFallbackPeers(IEffect left, IEffect right)
    {
        return left.EffectType == right.EffectType &&
               left.EffectClass == right.EffectClass &&
               left.DamageType == right.DamageType &&
               left.MezType == right.MezType &&
               left.ETModifies == right.ETModifies &&
               left.ToWho == right.ToWho &&
               left.PvMode == right.PvMode &&
               left.AttribType == right.AttribType &&
               left.Aspect == right.Aspect &&
               left.Scale.Equals(right.Scale) &&
               left.nMagnitude.Equals(right.nMagnitude) &&
               left.nDuration.Equals(right.nDuration) &&
               left.DelayedTime.Equals(right.DelayedTime) &&
               left.Ticks == right.Ticks &&
               Power.GetDamageEffectApplicationPeriod(left).Equals(Power.GetDamageEffectApplicationPeriod(right)) &&
               left.BaseProbability.Equals(right.BaseProbability) &&
               left.ProcsPerMinute.Equals(right.ProcsPerMinute) &&
               left.IgnoreScaling == right.IgnoreScaling &&
               left.IgnoreStrength == right.IgnoreStrength &&
               StringEquals(left.Summon, right.Summon) &&
               StringEquals(left.Override, right.Override) &&
               StringEquals(left.RevokedPower, right.RevokedPower) &&
               StringEquals(left.Expressions?.Magnitude, right.Expressions?.Magnitude) &&
               StringEquals(left.Expressions?.Duration, right.Expressions?.Duration) &&
               StringEquals(left.Expressions?.Probability, right.Expressions?.Probability);
    }

    private static bool StringEquals(string? left, string? right)
    {
        return string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@":effect\[\d+\]", RegexOptions.IgnoreCase)]
    private static partial Regex EffectGroupIndexRegex();

    [GeneratedRegex(@":child\[\d+\]", RegexOptions.IgnoreCase)]
    private static partial Regex ChildGroupIndexRegex();
}
