using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Omni;

namespace Mids_Reborn.Core;

public static partial class DatabaseAPI
{
    public static int GetClassHitPoints(string className, int? zeroBasedLevel = null)
    {
        var resolvedClass = ResolveExplicitClassName(className);
        var fallbackArchetype = GetArchetypeByClassName(resolvedClass);
        var fallback = fallbackArchetype?.Hitpoints ?? 0;
        return (int)Math.Round(GetClassLeveledAttributeOrLegacy(
            resolvedClass, "hit_points", AttributeTableKind.Max,
            ResolveClassCombatLevel(zeroBasedLevel), fallback));
    }

    public static float GetClassBaseRecovery(string className)
    {
        var resolvedClass = ResolveExplicitClassName(className);
        var fallbackArchetype = GetArchetypeByClassName(resolvedClass);
        var fallback = fallbackArchetype?.BaseRecovery ?? 1.67f;
        return GetClassBaseAttributeOrLegacy(resolvedClass, "recovery", fallback);
    }

    public static float GetClassBaseRegen(string className)
    {
        var resolvedClass = ResolveExplicitClassName(className);
        var fallbackArchetype = GetArchetypeByClassName(resolvedClass);
        var fallback = fallbackArchetype?.BaseRegen ?? 1f;
        return GetClassBaseAttributeOrLegacy(resolvedClass, "regeneration", fallback);
    }

    public static float GetClassBaseThreat(string className)
    {
        var resolvedClass = ResolveExplicitClassName(className);
        var fallbackArchetype = GetArchetypeByClassName(resolvedClass);
        var fallback = fallbackArchetype?.BaseThreat ?? 1f;
        return GetClassBaseAttributeOrLegacy(resolvedClass, "threat_level", fallback);
    }

    public static float GetClassRechargeCap(string className, int? zeroBasedLevel = null)
    {
        var resolvedClass = ResolveExplicitClassName(className);
        var fallbackArchetype = GetArchetypeByClassName(resolvedClass);
        var fallback = fallbackArchetype?.RechargeCap ?? 5f;
        return GetClassLeveledAttributeOrLegacy(
            resolvedClass, "recharge_time", AttributeTableKind.Max,
            ResolveClassCombatLevel(zeroBasedLevel), fallback);
    }

    public static float GetClassResistanceCap(string className, int? zeroBasedLevel = null)
    {
        var resolvedClass = ResolveExplicitClassName(className);
        var fallbackArchetype = GetArchetypeByClassName(resolvedClass);
        var level = ResolveClassCombatLevel(zeroBasedLevel);
        var fallback = fallbackArchetype?.ResCap ?? 0.9f;
        return GetClassResistanceCapOrLegacy(resolvedClass, Enums.eDamage.Smashing, level, fallback);
    }

    private static string ResolveExplicitClassName(string className)
    {
        if (!string.IsNullOrWhiteSpace(className))
        {
            return className;
        }

        return ResolveClassName();
    }
}
