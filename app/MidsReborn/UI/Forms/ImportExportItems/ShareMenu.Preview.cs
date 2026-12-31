using Microsoft.Web.WebView2.Core;
using Mids_Reborn.Core;

namespace Mids_Reborn.UI.Forms.ImportExportItems;

public partial class ShareMenu
{
    private string _pendingForumHtml = string.Empty;
    private bool _forumWebViewReady;
    private bool _forumWebViewStarting;
    private ulong _latestForumNavigationId;

    private async void StartForumWebView()
    {
        if (_forumWebViewStarting) return;
        _forumWebViewStarting = true;
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(
                userDataFolder: Path.Combine(AppDataPaths.UserDataRoot, "WebView2", "SharePreview"));
            if (IsDisposed) return;
            await _forumWebView.EnsureCoreWebView2Async(environment);
            if (IsDisposed || _forumWebView.CoreWebView2 is not { } browser) return;

            browser.Settings.IsScriptEnabled = false;
            browser.Settings.AreHostObjectsAllowed = false;
            browser.Settings.IsWebMessageEnabled = false;
            browser.Settings.AreDevToolsEnabled = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.NavigationStarting += (_, navigation) =>
            {
                // NavigateToString uses a data: URL in WebView2's navigation event.
                // The HTML comes solely from ForumPostPreview; no external URLs are allowed.
                if (navigation.Uri.StartsWith("data:text/html;charset=utf-8;base64,", StringComparison.OrdinalIgnoreCase))
                    _latestForumNavigationId = navigation.NavigationId;
                else if (!string.Equals(navigation.Uri, "about:blank", StringComparison.OrdinalIgnoreCase))
                    navigation.Cancel = true;
            };
            browser.NewWindowRequested += (_, request) => request.Handled = true;
            browser.DownloadStarting += (_, download) => download.Cancel = true;
            browser.NavigationCompleted += (_, navigation) =>
            {
                if (IsDisposed || _latestForumNavigationId == 0 ||
                    navigation.NavigationId != _latestForumNavigationId) return;
                _forumLoading.Visible = !navigation.IsSuccess;
                if (!navigation.IsSuccess)
                {
                    _forumLoading.Text = "The rendered preview could not load. Copy forum post is still available.";
                    SetStatus("Forum preview could not load: " + navigation.WebErrorStatus, true);
                }
                else SetStatus("Forum post preview updated.");
            };

            _forumWebViewReady = true;
            if (_pendingForumHtml.Length > 0) _forumWebView.NavigateToString(_pendingForumHtml);
        }
        catch (Exception error)
        {
            if (IsDisposed) return;
            _forumLoading.Text = "The rendered preview needs the WebView2 runtime. Copy forum post is still available.";
            SetStatus("Forum preview unavailable: " + error.Message, true);
        }
    }

    private void ShowForumPreview(string html)
    {
        _pendingForumHtml = html;
        if (!_forumWebViewReady) return;
        _forumLoading.Text = "Rendering forum post…";
        _forumLoading.Visible = true;
        _forumWebView.NavigateToString(html);
    }
}
