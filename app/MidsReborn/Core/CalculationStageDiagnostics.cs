using Mids_Reborn.Core.Base.Data_Classes;

namespace Mids_Reborn.Core;

internal sealed record SourceEligibilityStageDiagnostics(
    IReadOnlyList<string> MathSources,
    IReadOnlyList<string> BuffedSources,
    IReadOnlyList<string> SelfBuffSources)
{
    public static SourceEligibilityStageDiagnostics Capture(
        ActorPowerAssemblyResult actorAssembly)
    {
        return new SourceEligibilityStageDiagnostics(
            GetPowerNames(actorAssembly.IncludedMathPowers),
            GetPowerNames(actorAssembly.IncludedBuffedPowers),
            GetPowerNames(actorAssembly.IncludedSelfBuffPowers));
    }

    private static IReadOnlyList<string> GetPowerNames(IEnumerable<IPower> powers)
    {
        return Array.AsReadOnly(powers
            .Select(power => power.FullName ?? power.DisplayName ?? string.Empty)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToArray());
    }
}
