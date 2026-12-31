using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Mids_Reborn.Core;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.UI.Theming;
using MRBResourceLib;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems.DbEditor.DatabasePackageEditor;

public sealed partial class frmDatabasePackageEditorPreview : Form
{
    internal const string DocumentRelativePath = "UI/Forms/OptionsMenuItems/DbEditor/DatabasePackageEditor/database-package-editor.html";
    private static readonly Uri DocumentUri = new("https://database-editor.midsreborn.local/database-package-editor.html");
    private static readonly Uri RuntimeImageOrigin = new("https://database-editor-assets.midsreborn.local/");

    private readonly WebView2 _webView;
    private readonly Label _loadingLabel;
    private bool _initializationStarted;
    private LocalDatabaseEditSession? _editSession;
    private IDisposable? _editorContext;
    private bool _committed;
    private bool _discardRequested;
    private bool _closeSaveInProgress;

    public frmDatabasePackageEditorPreview()
    {
        Name = nameof(frmDatabasePackageEditorPreview);
        Text = $"{DatabaseAPI.DatabaseName} — Database Package Editor";
        Icon = Resources.MRB_Icon_Concept;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(900, 650);
        ClientSize = new Size(1500, 900);
        BackColor = Color.FromArgb(6, 19, 31);
        ForeColor = Color.White;
        KeyPreview = true;
        ShowInTaskbar = false;

        _webView = new WebView2
        {
            Name = "packageEditorWebView",
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = BackColor
        };
        _loadingLabel = new Label
        {
            Name = "packageEditorLoadingLabel",
            Dock = DockStyle.Fill,
            Text = "Opening Database Package Editor…",
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = BackColor,
            ForeColor = ForeColor
        };

        Controls.Add(_webView);
        Controls.Add(_loadingLabel);
        _loadingLabel.BringToFront();

        ThemeManager.ThemeChanged += ApplyBasicTheme;
        ApplyBasicTheme();

        Shown += OnShown;
        FormClosing += OnFormClosing;
        KeyDown += (_, args) =>
        {
            if (args.KeyCode == Keys.Escape)
            {
                Close();
            }
        };
        FormClosed += (_, _) =>
        {
            ThemeManager.ThemeChanged -= ApplyBasicTheme;
            if (_webView.CoreWebView2 is { } web)
            {
                web.WebResourceRequested -= OnWebResourceRequested;
            }

            _editorContext?.Dispose();
            _editSession?.Dispose();
            _webView.Dispose();
        };
    }

    private async void OnShown(object? sender, EventArgs e)
    {
        if (_initializationStarted)
        {
            return;
        }

        _initializationStarted = true;
        var documentPath = Path.Combine(AppContext.BaseDirectory, DocumentRelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(documentPath))
        {
            ShowFailure("The bundled Database Package Editor is missing. Rebuild or repair this Mids installation.");
            return;
        }

        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(
                userDataFolder: Path.Combine(AppDataPaths.UserDataRoot, "WebView2", "DatabasePackageEditorPreview"));
            if (IsDisposed)
            {
                return;
            }

            await _webView.EnsureCoreWebView2Async(environment);
            if (IsDisposed || _webView.CoreWebView2 is not { } web)
            {
                return;
            }

            web.SetVirtualHostNameToFolderMapping(
                DocumentUri.Host,
                Path.GetDirectoryName(documentPath)!,
                CoreWebView2HostResourceAccessKind.Deny);
            web.AddWebResourceRequestedFilter(
                $"{RuntimeImageOrigin.Scheme}://{RuntimeImageOrigin.Host}/runtime-image/*",
                CoreWebView2WebResourceContext.All);
            web.Settings.AreHostObjectsAllowed = false;
            web.Settings.AreDevToolsEnabled = false;
            web.Settings.AreDefaultContextMenusEnabled = false;
            web.NavigationStarting += (_, args) =>
            {
                if (!IsPreviewUri(args.Uri))
                {
                    args.Cancel = true;
                }
            };
            web.NewWindowRequested += (_, args) => args.Handled = true;
            web.DownloadStarting += (_, args) => args.Cancel = true;
            web.WebResourceRequested += OnWebResourceRequested;
            web.WebMessageReceived += OnWebMessageReceived;
            web.WindowCloseRequested += (_, _) => Close();
            web.NavigationCompleted += OnNavigationCompleted;
            web.Navigate(DocumentUri.AbsoluteUri);
        }
        catch (Exception ex)
        {
            ShowFailure("The Database Package Editor could not start. Check the WebView2 runtime and try again.\r\n\r\n" + ex.Message);
        }
    }

    private async void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (IsDisposed)
        {
            return;
        }

        if (!e.IsSuccess)
        {
            ShowFailure("The Database Package Editor could not be loaded. Close this window and try again.");
            return;
        }

        _loadingLabel.Visible = false;
        await ThemeManager.ApplyBasicWebThemeAsync(_webView.CoreWebView2);
    }

    private void ApplyBasicTheme()
    {
        if (IsDisposed) return;
        var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!;
        BackColor = palette.Page;
        ForeColor = palette.Text;
        _loadingLabel.BackColor = palette.Page;
        _loadingLabel.ForeColor = palette.Text;
        _webView.DefaultBackgroundColor = palette.Page;
        _ = ThemeManager.ApplyBasicWebThemeAsync(_webView.CoreWebView2);
    }

    internal static bool IsPreviewUri(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host.Equals(DocumentUri.Host, StringComparison.OrdinalIgnoreCase) &&
        uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 &&
        uri.AbsolutePath.Equals(DocumentUri.AbsolutePath, StringComparison.Ordinal);

    private void ShowFailure(string message)
    {
        if (IsDisposed)
        {
            return;
        }

        _loadingLabel.Text = message;
        _loadingLabel.Visible = true;
        _loadingLabel.BringToFront();
    }

    private async void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_committed || _discardRequested || _editSession is null || !_editSession.IsDirty)
        {
            return;
        }

        e.Cancel = true;
        if (_closeSaveInProgress)
        {
            return;
        }

        var saveChoice = "Yes — Save changes";
        var choice = MessageBox.Show(this,
            "Save this database draft before closing?\r\n\r\n" +
            saveChoice + "\r\n" +
            "No — Discard the draft\r\n" +
            "Cancel — Return to the editor",
            "Unsaved database edits", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

        if (choice == DialogResult.No)
        {
            _discardRequested = true;
            e.Cancel = false;
            return;
        }

        if (choice != DialogResult.Yes)
        {
            return;
        }

        _closeSaveInProgress = true;
        try
        {
            if (await TrySaveDatabaseAsync(saveAsNew: false))
            {
                BeginInvoke(Close);
            }
        }
        finally
        {
            _closeSaveInProgress = false;
        }
    }
}
