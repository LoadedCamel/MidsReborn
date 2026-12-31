using System;
using System.Linq;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;

namespace Mids_Reborn.Core;

internal static class OpportunityPlanner
{
    private const int ReadyThreshold = 50;

    public static int NormalizeMeterPercent(int value)
    {
        return Math.Max(0, Math.Min(100, value));
    }

    public static bool IsReady(int meterPercent)
    {
        return NormalizeMeterPercent(meterPercent) >= ReadyThreshold;
    }

    public static bool SupportsCurrentContext()
    {
        var build = MidsContext.Character?.CurrentBuild;
        var runtime = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
        return build != null &&
               runtime.TryGetControlByMode("opportunity", out var control) &&
               runtime.ShouldAutoGrantPower(build, control.Power);
    }

    public static void Synchronize(Build? build, ConfigData.CombatContext.OpportunitySettings? settings)
    {
        if (build?.Powers == null)
        {
            return;
        }

        var runtime = DatabaseSessionManager.Instance.Current.RuntimePlannerState;
        if (!runtime.TryGetControlByMode("opportunity", out var control))
            return;
        var supported = runtime.ShouldAutoGrantPower(build, control.Power);
        var meterPercent = supported
            ? NormalizeMeterPercent(settings?.MeterPercent ?? 0)
            : 0;

        if (settings != null)
        {
            settings.MeterPercent = meterPercent;
        }

        SyncPowerEntry(build, control.Power.FullName, meterPercent, isActive: true);
        if (runtime.TryGetVariableSyncTargets(control.Power.FullName, out var targets))
            foreach (var target in targets)
                SyncPowerEntry(build, target, meterPercent, isActive: supported);
    }

    private static void SyncPowerEntry(Build build, string powerFullName, int meterPercent, bool isActive)
    {
        var powerEntry = build.Powers.FirstOrDefault(entry =>
            entry?.Power?.FullName.Equals(powerFullName, StringComparison.OrdinalIgnoreCase) == true);
        if (powerEntry?.Power == null)
        {
            return;
        }

        powerEntry.VariableValue = meterPercent;
        powerEntry.StatInclude = isActive;
        powerEntry.Active = isActive &&
                            build.MeetsRequirement(powerEntry.Power, build.GetMaxLevel());
    }

}
