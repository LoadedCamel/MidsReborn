namespace Mids_Reborn.Core;

// One build-wide assumption about the enemy currently marked by the owner's
// Mercenary attack. It does not model attacks, uptime, or other Masterminds.
public enum MercenaryFocusFireAttack
{
    None,
    Burst,
    Slug,
    M30Grenade
}

public static class MercenaryFocusFirePlanner
{
    public const float DamageMultiplier = 1.033f;
    public const int MarkDurationSeconds = 30;

    public static string GetOwnerPowerFullName(MercenaryFocusFireAttack attack) => attack switch
    {
        MercenaryFocusFireAttack.Burst => "Mastermind_Summon.Mercenaries.Burst",
        MercenaryFocusFireAttack.Slug => "Mastermind_Summon.Mercenaries.Slug",
        MercenaryFocusFireAttack.M30Grenade => "Mastermind_Summon.Mercenaries.M30_Grenade",
        _ => string.Empty
    };

    public static bool HasAnyOwnerPower(Build? build) =>
        Enum.GetValues<MercenaryFocusFireAttack>()
            .Skip(1)
            .Any(attack => HasOwnerPower(build, attack));

    public static bool HasOwnerPower(Build? build, MercenaryFocusFireAttack attack)
    {
        var name = GetOwnerPowerFullName(attack);
        return name.Length > 0 && build?.Powers.Any(entry =>
            entry is { Chosen: true, Power: { } power } &&
            string.Equals(power.FullName, name, StringComparison.OrdinalIgnoreCase)) == true;
    }

    // The server condition is (target Burst mark AND pet PersonalAttack1)
    // OR (target Slug mark AND pet PersonalAttack2) OR
    // (target M30 mark AND pet PersonalAttack3). The source attack sets the
    // matching mark and pet mode together for 30 seconds. The planner declares
    // exactly one such pair and requires that source attack in the build.
    public static bool IsActive(Build? build, ConfigData.CombatContext? context)
    {
        var selected = context?.MercenaryFocusFireAttack ?? MercenaryFocusFireAttack.None;
        return HasOwnerPower(build, selected);
    }
}
