using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.UI.Design.Extensions;
using Mids_Reborn.UI.Theming;
using Mids_Reborn.UI.Forms.OptionsMenuItems;

namespace Mids_Reborn.UI.Forms
{
    public partial class Loader : PerPixelAlpha
    {
        private delegate void LoadDataHandler(object? sender, bool success);
        private event LoadDataHandler? LoadData;

        private bool _useWebView;
        private bool _webViewReady;

        private readonly TaskCompletionSource<bool> _loadCompleteSource = new();
        private readonly DatabaseLaunchOptions _databaseLaunchOptions;
        private readonly Func<Task>? _initializeMainWindow;
        private readonly IReadOnlyList<string> _startupStory = StartupLoadingStories.PickRandom();
        private Task _storyPresentation = Task.CompletedTask;
        private int _requestedStoryLine = -1;
        private int _loadStarted;

        public Task LoadCompleted => _loadCompleteSource.Task;
        public Exception? StartupException { get; private set; }

        public Loader(DatabaseLaunchOptions? databaseLaunchOptions = null, Func<Task>? initializeMainWindow = null)
        {
            _databaseLaunchOptions = databaseLaunchOptions ?? new DatabaseLaunchOptions();
            _initializeMainWindow = initializeMainWindow;
            InitializeComponent();
            label.Text = _startupStory[0];
            Load += OnLoad;
            LoadData += OnLoadData;
            Shown += OnShown;
            FormClosed += OnFormClosed;
            webView.CoreWebView2InitializationCompleted += WebViewOnCoreWebView2InitializationCompleted;
            webView.NavigationCompleted += WebViewOnNavigationCompleted;
        }

        private void OnFormClosed(object? sender, FormClosedEventArgs e)
        {
            webView.Dispose();
        }

        private void OnShown(object? sender, EventArgs e)
        {
            InitializeWebView();
        }

        private void OnLoad(object? sender, EventArgs e)
        {
            RoundControlCorners(mainPanel);
            RoundControlCorners(webView);

            ConfigData.Initialize();
            ThemeManager.Initialize();
            var recoveryNotice = MidsContext.Config?.ConsumeStartupConfigurationNotice();
            if (!string.IsNullOrWhiteSpace(recoveryNotice))
            {
                BeginInvoke(new Action(() => MessageBox.Show(
                    this,
                    recoveryNotice,
                    "Settings Recovered",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning)));
            }
        }

        private async void InitializeWebView()
        {
            try
            {
                await webView.EnsureCoreWebView2Async(null);
            }
            catch (Exception)
            {
                _useWebView = false;
            }
            switch (_useWebView)
            {
                case false:
                    LoadData?.Invoke(this, false);
                    break;
                case true:
                    webView.CoreWebView2?.NavigateToString(Consts.InitHtml);
                    break;
            }
        }

        private void WebViewOnCoreWebView2InitializationCompleted(object? sender, CoreWebView2InitializationCompletedEventArgs e)
        {
            if (e.IsSuccess)
            {
                webView.CoreWebView2.SetVirtualHostNameToFolderMapping("appassets.mrb", AppContext.BaseDirectory, CoreWebView2HostResourceAccessKind.DenyCors);
                _useWebView = true;
            }
            else
            {
                _useWebView = false;
            }
        }

        private void WebViewOnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            LoadData?.Invoke(this, e.IsSuccess);
        }

        private async void OnLoadData(object? sender, bool success)
        {
            if (Interlocked.Exchange(ref _loadStarted, 1) != 0) return;
            _webViewReady = success switch
            {
                true => true,
                false => false
            };

            await PresentStoryThroughAsync(0);
            if (IsDisposed || Disposing) return;

            if (MidsContext.Config is null)
            {
                CompleteLoad(false);
                return;
            }

            bool databaseLoaded;
            string? attemptedPath = _databaseLaunchOptions.DatabasePath;
            if (!string.IsNullOrWhiteSpace(_databaseLaunchOptions.DatabasePath))
            {
                databaseLoaded = await MainModule.MidsController.LoadData(
                    _databaseLaunchOptions.DatabasePath,
                    persistSelection: true,
                    onRuntimePreparing: OnRuntimePreparing);
            }
            else switch (MidsContext.Config.FirstRun)
            {
                case true:
                    databaseLoaded = await MainModule.MidsController.SelectDefaultDatabase(OnRuntimePreparing);
                    break;
                default:
                    var configuredPath = ProviderPackageLocator.ResolveCanonicalOfficialPackage(
                        MidsContext.Config.DataPath,
                        AppDataPaths.BaseDataPath);
                    InstalledDatabaseDescriptor? installed = null;
                    if (!string.IsNullOrWhiteSpace(MidsContext.Config.ActiveDatabaseId))
                    {
                        installed = ProviderPackageLocator.FindById(
                            AppDataPaths.BaseDataPath, MidsContext.Config.ActiveDatabaseId);
                        if (installed is not null) configuredPath = installed.PackagePath;
                    }
                    attemptedPath = configuredPath;
                    databaseLoaded = !string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath) &&
                                     await MainModule.MidsController.LoadData(configuredPath,
                                         onRuntimePreparing: OnRuntimePreparing, reportFailure: false);
                    break;
            }

            if (!databaseLoaded)
            {
                var alternatives = ProviderPackageLocator.FindInstalledDescriptors(AppDataPaths.BaseDataPath)
                    .Any(database => database.CanLoad && !database.IsLegacyLayout &&
                                     !MidsContext.Config.FirstRun &&
                                     !string.Equals(database.PackagePath, attemptedPath, StringComparison.OrdinalIgnoreCase));
                if (alternatives)
                {
                    var recoveryPath = SelectRecoveryDatabase();
                    if (!string.IsNullOrWhiteSpace(recoveryPath))
                        await MainModule.MidsController.LoadData(recoveryPath, onRuntimePreparing: OnRuntimePreparing);
                }
            }
            // Present every remaining line before real main-window initialization begins.
            // The splash stays visible during that work without imposing a minimum duration.
            await PresentStoryThroughAsync(_startupStory.Count - 1);
            if (IsDisposed || Disposing) return;
            try
            {
                if (_initializeMainWindow != null) await _initializeMainWindow();
                if (IsDisposed || Disposing) return;
                CompleteLoad(true);
            }
            catch (Exception ex)
            {
                StartupException = ex;
                CompleteLoad(false);
            }
        }

        private string? SelectRecoveryDatabase()
        {
            MessageBox.Show(
                "The previously selected database is missing or cannot be found. Select an installed database to continue. Your previous selection will be preserved until another database loads successfully.",
                "Select a Database",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            using var selector = new DatabaseSelector(showCurrent: false);
            return selector.ShowDialog(this) == DialogResult.OK
                ? selector.SelectedDatabase
                : null;
        }

        private void CompleteLoad(bool success)
        {
            _loadCompleteSource.TrySetResult(success);
            DialogResult = success ? DialogResult.OK : DialogResult.Cancel;
            Close();
        }

        private void OnRuntimePreparing()
        {
            if (IsDisposed || Disposing) return;
            // Database preparation can report from a worker thread. Post the cosmetic
            // update without making that worker wait for WebView rendering.
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (!IsDisposed && !Disposing) _ = PresentStoryThroughAsync(1);
                }));
            }
            catch (InvalidOperationException) when (IsDisposed || Disposing || !IsHandleCreated)
            {
                // The splash closed before the progress notification could be delivered.
            }
        }

        private Task PresentStoryThroughAsync(int line)
        {
            // Serialize updates so fast loads, cache fallback, or late notifications cannot
            // skip a line or move the story backwards. All queue changes happen on the UI thread.
            while (_requestedStoryLine < line)
            {
                var text = _startupStory[++_requestedStoryLine];
                _storyPresentation = PresentAfterAsync(_storyPresentation, text);
            }
            return _storyPresentation;
        }

        private async Task PresentAfterAsync(Task previous, string text)
        {
            await previous;
            await ShowStoryLineAsync(text);
        }

        private async Task ShowStoryLineAsync(string text)
        {
            if (IsDisposed || Disposing) return;
            label.Text = text;
            if (!_webViewReady)
            {
                ShowFallbackMessage();
                return;
            }

            try
            {
                await webView.ExecuteScriptAsync($$"""
                    (() => {
                        const messageDiv = document.getElementById("message");
                        if (!messageDiv) return;
                        messageDiv.getAnimations().forEach(animation => animation.cancel());
                        messageDiv.textContent = {{JsonSerializer.Serialize(text)}};
                        messageDiv.animate([{ opacity: 0.6 }, { opacity: 1 }], { duration: 150 });
                    })();
                    """);
            }
            catch (Exception ex) when (ex is InvalidOperationException or COMException)
            {
                // A closing or unavailable WebView must not interrupt database startup.
                _webViewReady = false;
                ShowFallbackMessage();
            }
        }

        private void ShowFallbackMessage()
        {
            if (IsDisposed || Disposing) return;
            mainPanel.Visible = false;
            label.Visible = true;
            label.BringToFront();
            label.Refresh();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style |= 0x20000;
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var path = new GraphicsPath();
            path.AddRoundRectangle(new Rectangle(0, 0, Width, Height), 20);
            Region = new Region(path);
        }

        private static void RoundControlCorners(Control control)
        {
            using var path = new GraphicsPath();
            path.AddRoundRectangle(new Rectangle(0, 0, control.Width, control.Height), 20); // 20 is the corner radius
            control.Region = new Region(path);
        }
    }
}
