using Mids_Reborn.Core.Base.Data_Classes;

namespace Mids_Reborn.Core;

internal sealed record BuildReferenceDiagnostic(int Slot, string SerializedIdentity);

internal sealed record BuildLoadResult(
    GridNormalizationResult Normalization,
    IReadOnlyList<BuildReferenceDiagnostic> UnresolvedReferences,
    IReadOnlyList<PowerChoiceRepair> PowerChoiceRepairs,
    ActorCalculationSnapshot? CalculationSnapshot,
    int ValidationPasses,
    int CalculationPasses);

/// <summary>
/// Commits a deserialized character model at one boundary. Format readers only
/// populate the model; this transaction performs the single normalization,
/// validation, calculation, and lock refresh consumed by the UI.
/// </summary>
internal static class BuildLoadTransaction
{
    public static BuildLoadResult Commit(Toon? toon)
    {
        if (toon == null)
        {
            return new BuildLoadResult(
                new GridNormalizationResult(),
                Array.Empty<BuildReferenceDiagnostic>(),
                Array.Empty<PowerChoiceRepair>(),
                null,
                0,
                0);
        }

        toon.ResetLevel();
        var normalization = BuildGridNormalizer.Normalize(toon);
        toon.ReconcileStaticBuildLevelWithCurrentBuild();
        toon.Validate();
        toon.ApplyPendingPlannerControls();
        toon.Lock();
        toon.RefreshPoolLocks();
        toon.GenerateBuffedPowerArray();

        return new BuildLoadResult(
            normalization,
            toon.LastUnresolvedBuildReferences.ToArray(),
            toon.LastPowerChoiceRepairs.ToArray(),
            toon.LastCalculationSnapshot?.PlayerActorSnapshot,
            1,
            1);
    }
}
