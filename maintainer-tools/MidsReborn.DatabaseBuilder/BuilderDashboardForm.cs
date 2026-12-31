using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using MidsReborn.DatabaseBuilder.Core;

namespace MidsReborn.DatabaseBuilder.Desktop;

internal sealed class BuilderDashboardForm : Form
{
    private readonly WebView2 _webView = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(10, 15, 25) };
    private readonly Label _fallback = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Color.WhiteSmoke,
        BackColor = Color.FromArgb(10, 15, 25),
        Font = new Font("Segoe UI", 12),
        Visible = false
    };
    private readonly CancellationTokenSource _lifetime = new();
    private BuilderEventBatcher? _batcher;
    private DashboardBridge? _bridge;
    private ProviderBuildCoordinator? _coordinator;

    public BuilderDashboardForm()
    {
        Text = "Mids Reborn Database Builder";
        Width = 1440;
        Height = 940;
        MinimumSize = new Size(1050, 700);
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(_webView);
        Controls.Add(_fallback);
        Shown += OnShown;
        FormClosing += OnFormClosing;
        FormClosed += OnFormClosed;
    }

    private async void OnShown(object? sender, EventArgs e)
    {
        try
        {
            var dashboardDirectory = Path.Combine(AppContext.BaseDirectory, "Dashboard");
            var indexPath = Path.Combine(dashboardDirectory, "index.html");
            if (!File.Exists(indexPath))
            {
                ShowFallback($"Dashboard assets are missing. Build them from:\n{Path.Combine(AppContext.BaseDirectory, "Dashboard")}\n\nThe command-line builder remains available.");
                return;
            }

            await _webView.EnsureCoreWebView2Async(null);
            _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            _webView.CoreWebView2.Settings.AreDevToolsEnabled = true;
            _webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "builder.mrb",
                dashboardDirectory,
                CoreWebView2HostResourceAccessKind.DenyCors);
            _webView.CoreWebView2.NavigationStarting += OnNavigationStarting;
            _webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;

            var runs = new BuildRunStore();
            var history = new BuildRunHistoryRepository();
            runs.Load(await history.LoadAsync(_lifetime.Token));
            _coordinator = new ProviderBuildCoordinator(new DatabaseBuildEngine(), runs);
            var drafts = new PlannerRuleDraftService();
            var catalogReviews = new CatalogReviewBatchService();
            var legacyReviews = new LegacyReviewBatchService();
            var buildTranslations = new BuildTranslationDraftService();
            _batcher = new BuilderEventBatcher(events => _bridge?.PostBuilderEventsAsync(events) ?? Task.CompletedTask);
            _bridge = new DashboardBridge(_webView, _coordinator, runs, drafts, catalogReviews, legacyReviews, buildTranslations, history, _batcher);
            _webView.Source = new Uri("https://builder.mrb/index.html");
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            ShowFallback($"WebView2 could not be started:\n\n{ex.Message}\n\nInstall the Microsoft Edge WebView2 Runtime and restart Database Builder.");
        }
        catch (Exception ex)
        {
            ShowFallback($"WebView2 could not be started:\n\n{ex.Message}\n\nRestart Database Builder. If the problem continues, report this error.");
        }
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) || !uri.Host.Equals("builder.mrb", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out uri) && uri.Scheme is "https" or "http")
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
        }
    }

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_bridge is null) return;
        try
        {
            await _bridge.HandleAsync(e.WebMessageAsJson, _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // The form is closing; no UI response is required.
        }
        catch (Exception exception)
        {
            try
            {
                await _bridge.ReportUnhandledErrorAsync(exception);
            }
            catch
            {
                // A failed WebView response must never terminate the desktop builder.
            }
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        _coordinator?.Cancel();
        _lifetime.Cancel();
    }

    private async void OnFormClosed(object? sender, FormClosedEventArgs e)
    {
        try
        {
            if (_batcher is not null) await _batcher.DisposeAsync();
        }
        catch
        {
            // Shutdown cleanup cannot be surfaced after the host window has closed.
        }
        finally
        {
            _webView.Dispose();
            _lifetime.Dispose();
        }
    }

    private void ShowFallback(string message)
    {
        _fallback.Text = message;
        _fallback.Visible = true;
        _fallback.BringToFront();
    }
}
