namespace Mids_Reborn.Core;

internal static class PowersetIdentityResolver
{
    public static IPowerset? ResolveExact(
        IEnumerable<IPowerset?> available,
        IPowerset? selected)
    {
        return selected == null
            ? null
            : available.FirstOrDefault(powerset => powerset?.nID == selected.nID);
    }

    public static IPowerset? ResolvePreferred(
        IReadOnlyCollection<IPowerset?> available,
        IPowerset? selected,
        IPowerset? fallback)
    {
        if (available.Count == 0)
        {
            return fallback;
        }

        return ResolveExact(available, selected) ??
               ResolveExact(available, fallback);
    }
}
