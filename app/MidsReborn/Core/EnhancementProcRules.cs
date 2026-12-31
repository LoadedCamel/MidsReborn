using System.Linq;

namespace Mids_Reborn.Core;

internal static class EnhancementProcRules
{
    public static bool IsProcToggleEligible(IEnhancement? enhancement)
    {
        if (enhancement == null)
        {
            return false;
        }

        var boostPower = enhancement.GetPower();
        if (HasToggleableProcEffect(boostPower))
        {
            return true;
        }

        // The serialized IsProc flag is legacy catalog metadata and cannot be
        // used as the runtime switch. Some provider catalogs historically set
        // it on deterministic uniques and even ordinary set pieces. Only an
        // actual chance/PPM effect can make an enhancement user-toggleable.
        return GetLinkedSpecialBonusPowers(enhancement)
            .Any(HasToggleableProcEffect);
    }

    public static bool HasToggleableProcEffect(IPower? boostPower)
    {
        if (boostPower?.Effects == null || boostPower.Effects.Length == 0)
        {
            return false;
        }

        return boostPower.Effects.Any(IsToggleableProcEffect);
    }

    public static bool IsToggleableProcEffect(IEffect? effect)
    {
        return effect is
        {
            Absorbed_Effect: false,
            EffectClass: not Enums.eEffectClass.Ignored
        } &&
        (effect.ProcsPerMinute > 0f ||
         effect.BaseProbability is > float.Epsilon and < 1f);
    }

    public static bool HasDeterministicSpecialEffect(IEnhancement? enhancement)
    {
        if (enhancement == null || IsProcToggleEligible(enhancement))
        {
            return false;
        }

        return enhancement.Effect.Any(effect => effect.Mode is Enums.eEffMode.FX or Enums.eEffMode.PowerProc) ||
               GetLinkedSpecialBonusPowers(enhancement).Count > 0;
    }

    public static IReadOnlyList<IPower> GetLinkedSpecialBonusPowers(IEnhancement? enhancement)
    {
        if (enhancement == null)
        {
            return Array.Empty<IPower>();
        }

        var enhancementIndex = ResolveEnhancementIndex(enhancement);
        if (enhancementIndex < 0 ||
            !DatabaseAPI.TryGetSetRawMemberPositionForEnhancement(
                enhancementIndex,
                out var setId,
                out var rawMemberPosition) ||
            setId < 0 ||
            setId >= DatabaseAPI.Database.EnhancementSets.Count)
        {
            return Array.Empty<IPower>();
        }

        var enhancementSet = DatabaseAPI.Database.EnhancementSets[setId];
        if (rawMemberPosition < 0 ||
            rawMemberPosition >= enhancementSet.SpecialBonus.Length)
        {
            return Array.Empty<IPower>();
        }

        return (enhancementSet.SpecialBonus[rawMemberPosition].Index ?? [])
            .Where(index => index >= 0 && index < DatabaseAPI.Database.Power.Length)
            .Select(index => DatabaseAPI.Database.Power[index])
            .Where(power => power != null)
            .ToArray()!;
    }

    private static int ResolveEnhancementIndex(IEnhancement enhancement)
    {
        if (enhancement.StaticIndex >= 0 &&
            enhancement.StaticIndex < DatabaseAPI.Database.Enhancements.Length &&
            ReferenceEquals(
                DatabaseAPI.Database.Enhancements[enhancement.StaticIndex],
                enhancement))
        {
            return enhancement.StaticIndex;
        }

        return string.IsNullOrWhiteSpace(enhancement.UID)
            ? -1
            : DatabaseAPI.GetEnhancementByUIDName(enhancement.UID);
    }
}
