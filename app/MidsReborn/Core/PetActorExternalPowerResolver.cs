using System.Globalization;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Omni;

namespace Mids_Reborn.Core;

internal sealed class PetActorExternalPowerSource
{
    public required string SourceName { get; init; }
    public required string SourceFullName { get; init; }
    public required IReadOnlyList<IPower> Powers { get; init; }
}

internal static class PetActorExternalPowerResolver
{
    private const string SupremacyPowerFullName = "Inherent.Inherent.Supremacy";

    public static IReadOnlyList<PetActorExternalPowerSource> GetOwnerExternalSources(
        Toon toon,
        RealPetActorRosterItem rosterItem,
        PlannerBuildRecipientContext recipient,
        IReadOnlyList<PetUpgradeOverlay> availableUpgrades,
        PetActorPreviewState previewState)
    {
        var excludedUpgradePowerNames = new HashSet<string>(
            availableUpgrades.Select(overlay => overlay.UpgradePowerFullName),
            StringComparer.OrdinalIgnoreCase);

        var sources = toon.CurrentBuild.Powers
            .Select((powerEntry, historyIndex) => new { powerEntry, historyIndex })
            .Where(pair => pair.powerEntry?.Power != null)
            .Where(pair => pair.historyIndex != rosterItem.SourceHistoryIndex)
            .Where(pair => pair.powerEntry!.StatInclude && pair.powerEntry.Active)
            .Where(pair => !excludedUpgradePowerNames.Contains(pair.powerEntry!.Power!.FullName))
            .Where(pair => previewState.InRange || !RequiresOwnerProximity(pair.powerEntry!.Power!))
            .Where(pair => OmniPowerRouting.RecipientMatchesPrimaryLane(pair.powerEntry!.Power!, recipient) ||
                           OmniPowerRouting.HasOwnedPetActivationEffects(pair.powerEntry.Power))
            .ToArray();
        if (sources.Length == 0)
        {
            return [];
        }

        // Resolve the owner's conditions, stack variables and enhancements before routing the buff.
        // A raw database power would contribute only one stack and omit slotted enhancements.
        var pipeline = new PowerCalculator(toon.CurrentBuild, toon.Archetype);
        pipeline.ExecuteAssemblyPhase();
        pipeline.ExecuteEnhancementBucketPhase();
        pipeline.ExecutePerPowerEnhancementMathPhase();

        return sources
            .Where(pair => pipeline.Result.PreBuffPowers[pair.historyIndex] != null)
            .Select(pair => pipeline.Result.PreBuffPowers[pair.historyIndex]!)
            .Select(power => new
            {
                Power = power,
                RoutedPower = CreateEvaluatedExternalPower(power, recipient)
            })
            .Where(pair => pair.RoutedPower != null && pair.RoutedPower.Effects.Length > 0)
            .Where(pair => pair.RoutedPower!.Effects.Any(effect =>
                effect.EffectType is not Enums.eEffectType.EntCreate and
                    not Enums.eEffectType.GrantPower and
                    not Enums.eEffectType.ExecutePower))
            .Select(pair => new PetActorExternalPowerSource
            {
                SourceName = pair.Power.DisplayName,
                SourceFullName = pair.Power.FullName,
                Powers = new[] { pair.RoutedPower! }
            })
            .ToArray();
    }

    private static IPower? CreateEvaluatedExternalPower(IPower power, PlannerBuildRecipientContext recipient)
    {
        var routedPower = OmniPowerRouting.CreatePlannerPower(power, recipient);
        if (routedPower == null)
        {
            return null;
        }

        // External powers serve both bucket passes. The enhancement pass treats DamageBuff.Math_Mag
        // as a strength multiplier, while these evaluated powers hold the final amount there.
        // Freeze that amount as the base magnitude so it is applied once in either pass.
        foreach (var effect in routedPower.Effects.Where(effect => effect.EffectType == Enums.eEffectType.DamageBuff))
        {
            var magnitude = effect.BuffedMag.ToString("R", CultureInfo.InvariantCulture);
            effect.AttribType = Enums.eAttribType.Expression;
            effect.MagnitudeExpression = magnitude;
            effect.Expressions.Magnitude = magnitude;
            effect.Math_Mag = 0;
        }

        return routedPower;
    }

    private static bool RequiresOwnerProximity(IPower power) =>
        power.FullName.Equals(SupremacyPowerFullName, StringComparison.OrdinalIgnoreCase) ||
        // Both the visible Pack Mentality control and its imported buff payload are owner auras.
        power.PowerName.Equals("Pack_Mentality", StringComparison.OrdinalIgnoreCase);
}
