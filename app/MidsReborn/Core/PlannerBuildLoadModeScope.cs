using Mids_Reborn.Core.Base.Data_Classes;

namespace Mids_Reborn.Core;

internal enum BuildTransitionKind
{
    BlankBuild,
    LoadedBuild
}

internal enum PlannerBuildLevelSource
{
    Serialized,
    Inferred,
    DefaultMaximum
}

internal readonly record struct PlannerBuildLoadResolution(
    Enums.dmModes PreviousMode,
    Enums.dmModes EffectiveMode,
    PlannerBuildLevelSource LevelSource,
    int EffectiveLevel);

internal sealed class PlannerBuildLoadModeScope : IDisposable
{
    private readonly ConfigData _config;
    private readonly Action _persist;
    private bool _committed;
    private bool _disposed;

    private PlannerBuildLoadModeScope(ConfigData config, Action persist)
    {
        _config = config;
        _persist = persist;
        PreviousMode = ConfigData.NormalizePlannerBuildMode(config.BuildMode);
        _config.BuildMode = Enums.dmModes.Respec;
    }

    internal Enums.dmModes PreviousMode { get; }

    internal static PlannerBuildLoadModeScope Begin(ConfigData config, Action? persist = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new PlannerBuildLoadModeScope(config, persist ?? config.SaveConfig);
    }

    internal PlannerBuildLoadResolution Resolve(Toon toon)
    {
        ArgumentNullException.ThrowIfNull(toon);

        PlannerBuildLevelSource source;
        if (toon.HasExplicitBuildLevel)
        {
            toon.ReconcileStaticBuildLevelWithCurrentBuild();
            source = PlannerBuildLevelSource.Serialized;
        }
        else if (toon.InitializeStaticBuildLevelFromLoadedBuild())
        {
            source = PlannerBuildLevelSource.Inferred;
        }
        else
        {
            toon.SetExplicitBuildLevel(Character.MaxLevel);
            source = PlannerBuildLevelSource.DefaultMaximum;
        }

        return new PlannerBuildLoadResolution(
            PreviousMode,
            Enums.dmModes.Respec,
            source,
            toon.GetEffectiveStaticBuildLevel());
    }

    internal void Commit(PlannerBuildLoadResolution resolution)
    {
        ThrowIfDisposed();
        if (resolution.EffectiveMode != Enums.dmModes.Respec)
        {
            throw new ArgumentException("A loaded build must resolve to Respec mode.", nameof(resolution));
        }

        _config.BuildMode = Enums.dmModes.Respec;
        if (PreviousMode != Enums.dmModes.Respec)
        {
            _persist();
        }

        _committed = true;
    }

    internal void Rollback()
    {
        if (_disposed || _committed)
        {
            return;
        }

        _config.BuildMode = PreviousMode;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Rollback();
        _disposed = true;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}

internal static class PlannerBuildLoadPolicy
{
    internal static void InitializeBlankBuild(Toon? toon, ConfigData? config)
    {
        if (toon is null || config is null)
        {
            return;
        }

        config.BuildMode = ConfigData.NormalizePlannerBuildMode(config.BuildMode);
        if (config.BuildMode == Enums.dmModes.Respec && !toon.HasExplicitBuildLevel)
        {
            toon.SetExplicitBuildLevel(Character.MaxLevel);
        }
    }
}
