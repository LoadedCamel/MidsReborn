using System.Reflection;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Theming;
using MRBResourceLib;

namespace Mids_Reborn.UI.Forms.WindowMenuItems;

// This is deliberately an editor for the existing theme document, not a second theme system.
public sealed class frmThemeEditor : Form
{
    internal const string DocumentRelativePath = "UI/Forms/WindowMenuItems/theme-editor.html";
    private static readonly Uri DocumentUri = new("https://theme-editor.midsreborn.local/theme-editor.html");

    private readonly WebView2 _webView;
    private readonly Label _loading;
    private readonly ApplicationTheme _original;
    private readonly ApplicationTheme _draft;
    private readonly string _sourceName;
    private bool _started;
    private bool _saved;

    public frmThemeEditor()
    {
        _original = ThemeManager.CurrentTheme ?? ThemeManager.DesignTime;
        _draft = ThemeManager.CloneTheme(_original);
        _sourceName = _original.Name;

        Name = nameof(frmThemeEditor);
        Text = "Mids Theme Editor";
        Icon = Resources.MRB_Icon_Concept;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(850, 600);
        var workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1366, 768);
        ClientSize = new Size(Math.Min(1240, workArea.Width - 80), Math.Min(790, workArea.Height - 80));
        BackColor = Color.FromArgb(6, 19, 31);
        ForeColor = Color.White;
        ShowInTaskbar = false;

        _webView = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = BackColor };
        _loading = new Label
        {
            Dock = DockStyle.Fill,
            Text = "Opening Theme Editor…",
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = BackColor,
            ForeColor = ForeColor
        };
        Controls.Add(_webView);
        Controls.Add(_loading);
        _loading.BringToFront();

        ThemeManager.ThemeChanged += ApplyBasicTheme;
        ApplyBasicTheme();

        Shown += OnShown;
        FormClosing += (_, _) =>
        {
            if (!_saved) ThemeManager.PreviewTheme(_original);
        };
        FormClosed += (_, _) =>
        {
            ThemeManager.ThemeChanged -= ApplyBasicTheme;
            if (_webView.CoreWebView2 is { } web)
                web.WebMessageReceived -= OnWebMessageReceived;
            _webView.Dispose();
        };
    }

    private async void OnShown(object? sender, EventArgs args)
    {
        if (_started) return;
        _started = true;
        var path = Path.Combine(AppContext.BaseDirectory, DocumentRelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path))
        {
            ShowFailure("The Theme Editor page is missing. Rebuild or repair Mids.");
            return;
        }

        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(
                userDataFolder: Path.Combine(AppDataPaths.UserDataRoot, "WebView2", "ThemeEditor"));
            if (IsDisposed) return;
            await _webView.EnsureCoreWebView2Async(environment);
            if (IsDisposed || _webView.CoreWebView2 is not { } web) return;

            web.SetVirtualHostNameToFolderMapping(DocumentUri.Host, Path.GetDirectoryName(path)!,
                CoreWebView2HostResourceAccessKind.Deny);
            web.Settings.AreHostObjectsAllowed = false;
            web.Settings.AreDevToolsEnabled = false;
            web.Settings.AreDefaultContextMenusEnabled = false;
            web.NavigationStarting += (_, e) =>
            {
                if (!string.Equals(e.Uri, DocumentUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            web.NewWindowRequested += (_, e) => e.Handled = true;
            web.DownloadStarting += (_, e) => e.Cancel = true;
            web.WebMessageReceived += OnWebMessageReceived;
            web.NavigationCompleted += (_, e) =>
            {
                if (IsDisposed) return;
                if (e.IsSuccess)
                {
                    _loading.Visible = false;
                    _ = ThemeManager.ApplyBasicWebThemeAsync(web);
                }
                else ShowFailure("The Theme Editor page could not load.");
            };
            web.Navigate(DocumentUri.AbsoluteUri);
        }
        catch (Exception exception)
        {
            ShowFailure("The Theme Editor could not start. Check the WebView2 runtime.\r\n\r\n" + exception.Message);
        }
    }

    private void ApplyBasicTheme()
    {
        if (IsDisposed) return;
        var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!;
        BackColor = palette.Page;
        ForeColor = palette.Text;
        _loading.BackColor = palette.Page;
        _loading.ForeColor = palette.Text;
        _webView.DefaultBackgroundColor = palette.Page;
        _ = ThemeManager.ApplyBasicWebThemeAsync(_webView.CoreWebView2);
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (IsDisposed || !string.Equals(args.Source, DocumentUri.AbsoluteUri, StringComparison.OrdinalIgnoreCase)) return;
        var message = args.WebMessageAsJson;
        if (message.Length > 1024) return;

        try
        {
            using var document = JsonDocument.Parse(message);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("action", out var actionElement) ||
                actionElement.ValueKind != JsonValueKind.String) return;
            switch (actionElement.GetString())
            {
                case "ready":
                    SendSnapshot();
                    break;
                case "color":
                    if (TryReadString(root, "group", out var group) &&
                        TryReadString(root, "field", out var field) &&
                        TryReadString(root, "value", out var value) &&
                        ThemeManager.TrySetThemeColor(_draft, group, field, value))
                    {
                        ThemeManager.PreviewTheme(_draft);
                    }
                    break;
                case "save":
                    if (TryReadString(root, "name", out var name)) Save(name);
                    break;
                case "cancel":
                    Close();
                    break;
            }
        }
        catch (JsonException)
        {
            SendError("The editor sent an invalid message.");
        }
    }

    private static bool TryReadString(JsonElement root, string key, out string value)
    {
        value = "";
        if (!root.TryGetProperty(key, out var element) || element.ValueKind != JsonValueKind.String) return false;
        value = element.GetString() ?? "";
        return value.Length <= 128;
    }

    private void SendSnapshot()
    {
        var suggestedName = _sourceName;
        if (!ThemeManager.IsUserTheme(_sourceName))
        {
            var stem = _sourceName + " Custom";
            suggestedName = stem;
            for (var suffix = 2; ThemeManager.AvailableThemes.Any(entry =>
                     entry.Name.Equals(suggestedName, StringComparison.OrdinalIgnoreCase)); suffix++)
                suggestedName = $"{stem} {suffix}";
        }

        var groups = typeof(ApplicationTheme).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.Name != nameof(ApplicationTheme.Name))
            .Select(property =>
            {
                var value = property.GetValue(_draft);
                return new
                {
                    name = property.Name,
                    colors = value?.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                        .Where(color => color.PropertyType == typeof(Color))
                        .Select(color => new
                        {
                            field = color.Name,
                            value = ToHex((Color)color.GetValue(value)!)
                        }).ToArray()
                };
            })
            .Where(group => group.colors is { Length: > 0 })
            .ToArray();
        Send(new
        {
            action = "snapshot",
            source = _sourceName,
            name = suggestedName,
            groups
        });
    }

    private static string ToHex(Color value) => $"#{value.A:X2}{value.R:X2}{value.G:X2}{value.B:X2}";

    private void Save(string name)
    {
        var previousSelection = MidsContext.Config.SelectedTheme;
        var fileSaved = false;
        try
        {
            var savedName = ThemeManager.SaveUserTheme(_draft, name, _sourceName);
            fileSaved = true;
            ThemeManager.ReloadCustomThemes();
            ThemeManager.SetTheme(savedName);
            MidsContext.Config.SelectedTheme = savedName;
            MidsContext.Config.SaveConfigChecked();
            _saved = true;
            Close();
        }
        catch (Exception exception)
        {
            MidsContext.Config.SelectedTheme = previousSelection;
            ThemeManager.PreviewTheme(_original);
            SendError(fileSaved
                ? "The theme file was saved, but Mids could not make it the selected theme. " +
                  "It remains in your user themes folder. " + exception.Message
                : exception.Message);
        }
    }

    private void SendError(string message) => Send(new { action = "error", message });

    private void Send(object payload) => _webView.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(payload));

    private void ShowFailure(string message)
    {
        _loading.Text = message;
        _loading.Visible = true;
        _loading.BringToFront();
    }
}
