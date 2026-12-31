using Mids_Reborn.Core.Base.Master_Classes;

namespace Mids_Reborn.Core;

/// <summary>
/// Immutable, build-local inherent-power layout. Database power objects remain
/// untouched and may therefore be shared safely across characters.
/// </summary>
internal sealed class InherentLayoutMap
{
    private readonly IReadOnlyDictionary<string, int> _locations;

    private InherentLayoutMap(IReadOnlyDictionary<string, int> locations)
    {
        _locations = locations;
    }

    public static InherentLayoutMap Empty { get; } =
        new(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

    public static InherentLayoutMap Create(IEnumerable<IPower> orderedPowers)
    {
        var locations = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        foreach (var power in orderedPowers)
        {
            var key = GetKey(power);
            if (!string.IsNullOrWhiteSpace(key) && !locations.ContainsKey(key))
            {
                locations[key] = index;
            }

            index++;
        }

        return new InherentLayoutMap(locations);
    }

    public int GetLocation(IPower? power)
    {
        var key = GetKey(power);
        return !string.IsNullOrWhiteSpace(key) && _locations.TryGetValue(key, out var location)
            ? location
            : -1;
    }

    private static string GetKey(IPower? power)
    {
        if (power == null)
        {
            return string.Empty;
        }

        return !string.IsNullOrWhiteSpace(power.FullName)
            ? power.FullName
            : $"{power.PowerSetID}:{power.PowerIndex}";
    }
}
