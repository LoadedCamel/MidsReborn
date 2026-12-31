using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.PlannerRulesets;
using Mids_Reborn.UI.Forms.OptionsMenuItems;

namespace Mids_Reborn.Core.DatabaseSessions;

public interface IDatabaseSessionConsumer
{
    void SuspendDatabaseSessionUi();

    void ApplyDatabaseSession(DatabaseSession session);
}

public static class DatabaseSessionConsumerRegistry
{
    private static readonly object Gate = new();
    private static readonly List<WeakReference<IDatabaseSessionConsumer>> Consumers = [];

    public static void Register(IDatabaseSessionConsumer consumer)
    {
        ArgumentNullException.ThrowIfNull(consumer);
        lock (Gate)
        {
            Consumers.RemoveAll(reference => !reference.TryGetTarget(out var target) || ReferenceEquals(target, consumer));
            Consumers.Add(new WeakReference<IDatabaseSessionConsumer>(consumer));
        }
    }

    internal static void SuspendAll()
    {
        InvokeAll(consumer => consumer.SuspendDatabaseSessionUi());
    }

    internal static void ApplyAll(DatabaseSession session)
    {
        InvokeAll(consumer => consumer.ApplyDatabaseSession(session));
    }

    private static void InvokeAll(Action<IDatabaseSessionConsumer> action)
    {
        List<Exception>? failures = null;
        foreach (var consumer in Snapshot())
        {
            try
            {
                action(consumer);
            }
            catch (Exception exception)
            {
                (failures ??= []).Add(exception);
            }
        }

        if (failures is { Count: > 0 })
        {
            throw new AggregateException("One or more database-aware windows could not refresh.", failures);
        }
    }

    private static IReadOnlyList<IDatabaseSessionConsumer> Snapshot()
    {
        lock (Gate)
        {
            Consumers.RemoveAll(reference =>
                !reference.TryGetTarget(out var target) || target is Control { IsDisposed: true });
            return Consumers
                .Select(reference => reference.TryGetTarget(out var target) ? target : null)
                .Where(target => target != null)
                .Cast<IDatabaseSessionConsumer>()
                .ToArray();
        }
    }
}

public sealed class DatabaseSwitchCoordinator
{
    private static readonly Lazy<DatabaseSwitchCoordinator> LazyInstance = new(() => new DatabaseSwitchCoordinator());
    private readonly SemaphoreSlim _operationGate = new(1, 1);

    public static DatabaseSwitchCoordinator Instance => LazyInstance.Value;

    public async Task<PreparedDatabaseSwitch> PrepareAsync(
        string packagePath,
        Character? character,
        CancellationToken cancellationToken = default,
        Action? onRuntimePreparing = null)
    {
        if (LocalDatabaseEditorContext.Current != null)
        {
            throw new InvalidOperationException(
                "Save or discard the open Database Editor transaction before switching databases.");
        }

        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var lease = new OperationLease(_operationGate);
        var manager = DatabaseSessionManager.Instance;
        AssetSession? candidateAssets = null;
        try
        {
            var prepared = await manager.PrepareSwitchAsync(
                packagePath, character, cancellationToken, onRuntimePreparing).ConfigureAwait(false);
            var assetRoots = await ProviderAssetCache.PrepareRootsAsync(
                prepared.CandidateSession, cancellationToken).ConfigureAwait(false);
            candidateAssets = await manager.RunWithCandidateAsync(
                prepared.CandidateSession,
                () => AssetManager.PrepareSessionAsync(assetRoots, cancellationToken)).ConfigureAwait(false);
            var result = prepared with
            {
                PreviousAssets = AssetManager.CurrentSession,
                CandidateAssets = candidateAssets,
                PreviousConfiguration = new DatabaseConfigurationSnapshot(
                    MidsContext.Config?.ActiveDatabaseId,
                    MidsContext.Config?.DataPath,
                    MidsContext.Config?.SavePath)
            };
            result.OperationLease = lease;
            return result;
        }
        catch
        {
            candidateAssets?.Dispose();
            lease.Dispose();
            throw;
        }
    }

    public async Task CommitAsync(
        PreparedDatabaseSwitch prepared,
        Func<bool>? applyCandidateBuild = null,
        Func<bool>? restorePreviousBuild = null,
        CancellationToken cancellationToken = default,
        bool persistSelection = true)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        var candidateAssets = prepared.CandidateAssets ??
                              throw new InvalidOperationException("The database switch has no prepared asset session.");
        var previousAssets = prepared.PreviousAssets ?? AssetManager.CurrentSession;
        var priorConfiguration = prepared.PreviousConfiguration ?? new DatabaseConfigurationSnapshot(
            MidsContext.Config?.ActiveDatabaseId,
            MidsContext.Config?.DataPath,
            MidsContext.Config?.SavePath);
        var candidateActivated = false;

        try
        {
            await DatabaseSessionManager.Instance.CommitSwitchAsync(
                prepared,
                (_, _) => RunOnUiThreadAsync(() =>
                    DatabaseSessionManager.Instance.RunWithCandidate(prepared.CandidateSession, () =>
                    {
                        DatabaseSessionConsumerRegistry.SuspendAll();
                        AssetManager.ActivateSession(candidateAssets);
                        candidateActivated = true;
                        ResetRuntimeCaches();
                        if (applyCandidateBuild != null && !applyCandidateBuild())
                        {
                            throw new InvalidDataException("The open build could not be rebound to the selected database.");
                        }

                        DatabaseSessionConsumerRegistry.ApplyAll(prepared.CandidateSession);
                        if (persistSelection)
                        {
                            PersistSelection(prepared.CandidateSession);
                        }
                    })),
                (_, _) => RunOnUiThreadAsync(() =>
                    DatabaseSessionManager.Instance.RunWithCandidate(prepared.PreviousSession, () =>
                    {
                        if (candidateActivated)
                        {
                            AssetManager.ActivateSession(previousAssets);
                        }
                        ResetRuntimeCaches();
                        if (restorePreviousBuild != null && !restorePreviousBuild())
                        {
                            throw new InvalidDataException("The previous build could not be restored after the database switch failed.");
                        }
                        RestoreConfiguration(priorConfiguration);
                        DatabaseSessionConsumerRegistry.ApplyAll(prepared.PreviousSession);
                    })),
                cancellationToken).ConfigureAwait(false);

            prepared.Committed = true;
            try
            {
                await RunOnUiThreadAsync(CloseDatabaseDependentWindows).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                System.Diagnostics.Debug.WriteLine($"A database-dependent window could not be closed: {exception}");
            }
            finally
            {
                previousAssets.Dispose();
            }
        }
        catch
        {
            if (!ReferenceEquals(AssetManager.CurrentSession, candidateAssets))
            {
                candidateAssets.Dispose();
            }
            throw;
        }
        finally
        {
            Interlocked.Exchange(ref prepared.OperationLease, null)?.Dispose();
        }
    }

    public async Task<DatabaseSession> ActivateInitialAsync(
        string packagePath,
        CancellationToken cancellationToken = default,
        bool persistSelection = true,
        Action? onRuntimePreparing = null)
    {
        using var prepared = await PrepareAsync(
            packagePath, MidsContext.Character, cancellationToken,
            onRuntimePreparing: onRuntimePreparing).ConfigureAwait(false);
        await CommitAsync(
            prepared,
            cancellationToken: cancellationToken,
            persistSelection: persistSelection).ConfigureAwait(false);
        return prepared.CandidateSession;
    }

    private static void PersistSelection(DatabaseSession session)
    {
        if (MidsContext.Config is null) return;
        MidsContext.Config.DataPath = session.PackagePath;
        MidsContext.Config.ActiveDatabaseId = session.DatabaseId;
        MidsContext.Config.SavePath = Path.GetDirectoryName(session.PackagePath) ?? AppDataPaths.BaseDataPath;
        MidsContext.Config.SaveConfigChecked();
    }

    private static void RestoreConfiguration(DatabaseConfigurationSnapshot snapshot)
    {
        if (MidsContext.Config is null) return;
        MidsContext.Config.ActiveDatabaseId = snapshot.ActiveDatabaseId ?? string.Empty;
        MidsContext.Config.DataPath = snapshot.DataPath;
        MidsContext.Config.SavePath = snapshot.SavePath;
        MidsContext.Config.SaveConfigChecked();
    }

    private static void ResetRuntimeCaches()
    {
        PetActorPowerResolver.ResetOverlayCatalog();
        EnhancementMathPolicy.ResetCache();
        if (MidsContext.Character is Toon toon) toon.ResetDatabaseSessionCaches();
    }

    private static Task RunOnUiThreadAsync(Action action)
    {
        var target = Application.OpenForms.Cast<Form>().FirstOrDefault(form => form.IsHandleCreated && !form.IsDisposed);
        if (target is null || !target.InvokeRequired)
        {
            action();
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        target.BeginInvoke(new Action(() =>
        {
            try
            {
                action();
                completion.SetResult();
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        }));
        return completion.Task;
    }

    private static void CloseDatabaseDependentWindows()
    {
        var databaseDependentTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "frmData", "frmRecipeViewer", "frmSetViewer", "frmSetFind", "frmCompare",
            "frmTotalsV2", "frmStats", "frmBuildSalvageHud", "frmAccolade", "FrmIncarnate",
            "frmPrestige", "frmRotationHelper", "FrmPetActorDetails", "FrmEntityDetails",
            "frmTemp", "SetInspector", "FrmCombatContext", "frmDPSCalc", "frmTeam"
        };
        foreach (var form in Application.OpenForms.Cast<Form>().ToArray())
        {
            if (form is frmCalcOpt || !databaseDependentTypes.Contains(form.GetType().Name)) continue;
            form.Close();
        }
    }

    private sealed class OperationLease(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;

        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }
}
