using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.Core
{
    public abstract class SupportSites
    {
        private static Form? _guideWindow;
        private static WebView2? _guideView;

        public static void DiscordServer()
        {
            LaunchBrowser("https://discord.gg/mids-reborn-593336669004890113");
        }

        public static void Website() 
        {
            LaunchBrowser("https://midsreborn.com");
        }

        public static void KoFi()
        {
            LaunchBrowser("https://ko-fi.com/metalios");
        }

        public static void Patreon()
        {
            LaunchBrowser("https://www.patreon.com/midsreborn");
        }

        public static void GoToGitHub()
        {
            LaunchBrowser("https://github.com/LoadedCamel/MidsReborn");
        }

        private static void LaunchBrowser(string iUri)
        {
            try
            {
                Process.Start(new ProcessStartInfo { UseShellExecute = true, FileName = iUri });
            }
            catch (Win32Exception ex)
            {
                MessageBox.Show($"Could not open the requested page. {ex.Message}", "Mids Reborn", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        internal static Uri GetGuideUri(string section) => new(
            "https://help.midsreborn.local/guide.html#" +
            (section is "quick-start" or "menus" or "tools" or "enhancements" or "results" or
                "controls" or "share" or "support" or
                "database-editor" or "database-effects" or "database-translations"
                ? section
                : "overview"));

        internal static bool IsLocalGuideUri(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            uri.Scheme == "https" && uri.Host == "help.midsreborn.local" && uri.IsDefaultPort &&
            uri.UserInfo.Length == 0 && uri.AbsolutePath == "/guide.html";

        public static async void OpenGuide(Form owner, string section = "overview")
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Help", "guide.html");
            if (!File.Exists(path))
            {
                MessageBox.Show(owner, "The bundled guide is missing. Re-extract or repair the application installation.", "Mids Help");
                return;
            }
            var destination = GetGuideUri(section);
            if (_guideWindow is { IsDisposed: false } existing)
            {
                existing.Tag = destination; // Last request wins even while WebView2 initializes.
                if (_guideView?.Tag is true && _guideView.CoreWebView2 is { } ready)
                {
                    try { ready.Navigate(destination.AbsoluteUri); }
                    catch (Exception ex)
                    {
                        MessageBox.Show(existing, "Help navigation failed. Close this window and try again.\r\n" + ex.Message, "Mids Help");
                    }
                }
                ThemeManager.ShowCenteredTool(owner, existing);
                return;
            }

            var colors = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).DataView;
            var area = Screen.FromControl(owner).WorkingArea;
            var window = new Form
            {
                Name = "MidsHelp", Text = "Mids Help", Icon = owner.Icon,
                AutoScaleMode = AutoScaleMode.Dpi, StartPosition = FormStartPosition.Manual,
                Size = new Size(Math.Min(1000, area.Width), Math.Min(760, area.Height)),
                MinimumSize = new Size(Math.Min(480, area.Width), Math.Min(360, area.Height)),
                BackColor = colors.Background, ForeColor = colors.Text, KeyPreview = true,
                ShowInTaskbar = false, Tag = destination
            };
            var loading = new Label { Dock = DockStyle.Fill, Text = "Opening help…", TextAlign = ContentAlignment.MiddleCenter };
            var view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = colors.Background };
            window.Controls.Add(view);
            window.Controls.Add(loading);
            loading.BringToFront();
            _guideWindow = window;
            _guideView = view;
            window.KeyDown += (_, args) => { if (args.KeyCode == Keys.Escape) window.Close(); };
            window.Disposed += (_, _) =>
            {
                ThemeManager.ThemeChanged -= ApplyGuideTheme;
                if (_guideWindow != window) return;
                _guideWindow = null;
                _guideView = null;
            };
            ThemeManager.ThemeChanged += ApplyGuideTheme;
            ThemeManager.ShowCenteredTool(owner, window); // Modeless: the build remains usable beside the instructions.
            try
            {
                var environment = await CoreWebView2Environment.CreateAsync(
                    userDataFolder: Path.Combine(AppDataPaths.UserDataRoot, "WebView2", "Help"));
                if (window.IsDisposed) return;
                await view.EnsureCoreWebView2Async(environment);
                if (window.IsDisposed) return;
                var web = view.CoreWebView2;
                web.SetVirtualHostNameToFolderMapping("help.midsreborn.local", Path.GetDirectoryName(path)!, CoreWebView2HostResourceAccessKind.Deny);
                web.Settings.AreHostObjectsAllowed = false;
                web.Settings.AreDevToolsEnabled = false;
                web.Settings.AreDefaultContextMenusEnabled = false;
                web.NavigationStarting += (_, args) =>
                {
                    if (IsLocalGuideUri(args.Uri)) return;
                    args.Cancel = true;
                    if (args.IsUserInitiated) OpenExternalHelpLink(args.Uri);
                };
                web.NewWindowRequested += (_, args) =>
                {
                    args.Handled = true;
                    if (args.IsUserInitiated) OpenExternalHelpLink(args.Uri);
                };
                web.DownloadStarting += (_, args) => args.Cancel = true;
                web.DocumentTitleChanged += (_, _) => { if (!window.IsDisposed) window.Text = web.DocumentTitle; };
                web.WebMessageReceived += (_, args) =>
                {
                    if (IsLocalGuideUri(args.Source) && args.WebMessageAsJson == "\"close\"") window.Close();
                };
                web.NavigationCompleted += (_, args) =>
                {
                    if (window.IsDisposed) return;
                    if (!args.IsSuccess && args.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled) return;
                    if (!args.IsSuccess)
                    {
                        loading.Text = "Help could not be loaded. Close this window and try again, or repair the application installation.";
                        loading.Visible = true;
                        loading.BringToFront();
                        return;
                    }
                    loading.Visible = false;
                    ApplyGuideTheme();
                };
                view.Tag = true; // Publish readiness only after local routing and event guards exist.
                web.Navigate(((Uri)window.Tag).AbsoluteUri);
            }
            catch (Exception ex)
            {
                if (window.IsDisposed) return;
                loading.Text = "In-app help could not start. Check the WebView2 runtime and writable user-data folder.\r\n\r\n" + ex.Message;
                loading.BringToFront();
            }
        }

        private static void OpenExternalHelpLink(string value)
        {
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && uri.Host != "help.midsreborn.local")
                LaunchBrowser(uri.AbsoluteUri);
        }

        private static async void ApplyGuideTheme()
        {
            var window = _guideWindow;
            var view = _guideView;
            if (window is null || window.IsDisposed || view?.CoreWebView2 is null) return;
            var colors = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).DataView;
            window.BackColor = view.DefaultBackgroundColor = colors.Background;
            window.ForeColor = colors.Text;
            var properties = new Dictionary<string, string>
            {
                ["--page"] = ColorTranslator.ToHtml(colors.Background), ["--card"] = ColorTranslator.ToHtml(colors.Card),
                ["--text"] = ColorTranslator.ToHtml(colors.Text), ["--muted"] = ColorTranslator.ToHtml(colors.Muted),
                ["--accent"] = ColorTranslator.ToHtml(colors.Accent), ["--border"] = ColorTranslator.ToHtml(colors.Border)
            };
            try
            {
                await view.CoreWebView2.ExecuteScriptAsync("Object.entries(" + System.Text.Json.JsonSerializer.Serialize(properties) +
                    ").forEach(([key,value])=>document.documentElement.style.setProperty(key,value));");
            }
            catch (Exception ex) { Debug.WriteLine($"Help theme refresh: {ex.Message}"); }
        }

        public static void ReportProblem() => LaunchBrowser("https://github.com/LoadedCamel/MidsReborn/issues");

    }
}
