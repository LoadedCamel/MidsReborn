using System.Diagnostics;
using System.Text.Json;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Controls.Test;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.Core.Utils;
using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
using System.Reflection;
using Microsoft.Web.WebView2.Core;

namespace Mids_Reborn.UI.Theming;

public static class ThemeManager
{
    private static readonly Dictionary<string, ApplicationTheme> BuiltInThemes = CreateBuiltInThemes();
    private static Dictionary<string, ApplicationTheme>? _runtimeThemes;
    private static readonly HashSet<string> ApplicationThemeNames = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> UserThemeFiles = new(StringComparer.OrdinalIgnoreCase);

    public readonly record struct ThemeEntry(string Name, bool IsUser);

    public static string DesignTimeThemeName { get; set; } = "Hero";

    public static ApplicationTheme DesignTime
        => BuiltInThemes.TryGetValue(DesignTimeThemeName, out var theme) ? theme : BuiltInThemes.Values.First();

    // public static IReadOnlyCollection<string> AvailableThemeNames
    //     => _runtimeThemes?.Keys ?? (IReadOnlyCollection<string>)BuiltInThemes.Keys;

    public static bool IsUserTheme(string name)
        => (_runtimeThemes?.ContainsKey(name) ?? false) && !ApplicationThemeNames.Contains(name);

    public static IReadOnlyCollection<ThemeEntry> AvailableThemes
    {
        get
        {
            // If runtime map exists, it contains built-ins + user themes; else use built-ins only.
            var dict = _runtimeThemes ?? BuiltInThemes;
            // For each key, user theme = exists in runtime but NOT in built-ins.
            var list = new List<ThemeEntry>(capacity: dict.Count);
            foreach (var name in dict.Keys)
                list.Add(new ThemeEntry(name, IsUserTheme(name)));
            return list;
        }
    }

    public static event Action? ThemeChanged;

    public static ApplicationTheme? CurrentTheme { get; private set; }

    internal static async Task ApplyBasicWebThemeAsync(CoreWebView2? web)
    {
        if (web is null) return;
        var theme = CurrentTheme ?? DesignTime;
        var settings = theme.Settings!;
        static string Css(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        var variables = new Dictionary<string, string>
        {
            ["--mids-canvas"] = Css(settings.Page),
            ["--mids-panel"] = Css(settings.Card),
            ["--mids-raised"] = Css(settings.CardRaised),
            ["--mids-input"] = Css(settings.Input),
            ["--mids-border"] = Css(settings.Border),
            ["--mids-accent"] = Css(settings.Accent),
            ["--mids-accent-strong"] = Css(settings.AccentStrong),
            ["--mids-text"] = Css(settings.Text),
            ["--mids-muted"] = Css(settings.MutedText),
            ["--mids-focus"] = Css(settings.Focus),
            ["--mids-menu"] = Css(theme.MenuStrip.Background),
            ["--mids-menu-dropdown"] = Css(theme.MenuStrip.DropDownBackground),
            ["--mids-footer"] = Css(theme.Footer!.Background),
            ["--mids-scroll-track"] = Css(theme.ScrollPanel.Track),
            ["--mids-scroll-thumb"] = Css(theme.ScrollPanel.Bar)
        };
        var script = $"Object.entries({JsonSerializer.Serialize(variables)}).forEach(([name, color]) => document.documentElement.style.setProperty(name, color));";
        try { await web.ExecuteScriptAsync(script); }
        catch (InvalidOperationException) { /* Navigation or disposal can race a theme change. */ }
        catch (COMException) { /* WebView2 may be closing while the theme changes. */ }
    }

    internal static Control ToolHeading(string title, string subtitle)
    {
        var heading = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = Padding.Empty };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heading.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        heading.Controls.Add(new Label { Text = title, UseMnemonic = false, Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 20, FontStyle.Bold), AutoEllipsis = true }, 0, 0);
        heading.Controls.Add(new Label { Name = "toolSubtitle", Text = subtitle, UseMnemonic = false,
            Dock = DockStyle.Fill, Font = new Font("Segoe UI", 11.5f), AutoEllipsis = true }, 0, 1);
        return heading;
    }

    // Small composition helpers for existing forms, not a new window/control hierarchy.
    internal static MidsCardPanel ToolSection(Control content, string? title = null)
    {
        var card = new MidsCardPanel { Dock = DockStyle.Fill, Margin = new Padding(3, 4, 3, 4), Padding = new Padding(1), CornerRadius = 4 };
        content.Dock = DockStyle.Fill;
        content.Margin = Padding.Empty;
        if (title == null) { card.Padding = new Padding(8, 4, 8, 4); card.Controls.Add(content); }
        else
        {
            var rows = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            rows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            rows.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
            rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var band = new MidsCardPanel { Name = "toolSectionBand", Dock = DockStyle.Fill, CornerRadius = 0, Padding = Padding.Empty, Margin = Padding.Empty };
            band.Controls.Add(new Label { Name = "toolSectionHeading", Text = title, UseMnemonic = false, Font = new Font("Segoe UI", 12, FontStyle.Bold), Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(8, 3, 0, 0) });
            rows.Controls.Add(band, 0, 0);
            rows.Controls.Add(content, 0, 1);
            card.Controls.Add(rows);
        }
        return card;
    }

    internal static Control ToolFooter(Control commands)
    {
        var footer = new MidsCardPanel { Name = "toolFooter", Dock = DockStyle.Fill,
            CornerRadius = 0, Margin = Padding.Empty, Padding = new Padding(12, 3, 12, 3) };
        commands.Dock = DockStyle.Fill;
        commands.Margin = Padding.Empty;
        commands.Padding = Padding.Empty;
        footer.Controls.Add(commands);
        return footer;
    }

    private static void PaintToolBand(object? sender, PaintEventArgs e)
    {
        if (sender is not Control control || control.Width <= 0 || control.Height <= 0) return;
        var palette = (CurrentTheme ?? DesignTime).DataView;
        using var brush = new LinearGradientBrush(control.ClientRectangle, palette.HeaderTop, palette.Background, 90f);
        e.Graphics.FillRectangle(brush, control.ClientRectangle);
        using var border = new Pen(palette.HeaderBottom);
        e.Graphics.DrawLine(border, 0, control.Height - 1, control.Width, control.Height - 1);
        if (control.Name == "toolFlowSection") e.Graphics.DrawRectangle(border, 0, 0, control.Width - 1, control.Height - 1);
    }

    internal static string ToolBuildContext()
    {
        var toon = MidsContext.Character;
        return $"{(string.IsNullOrWhiteSpace(toon?.Name) ? "Unnamed Build" : toon.Name)}  •  {toon?.Archetype?.DisplayName}  •  Level {(toon?.Level ?? 0) + 1}  •  {(MidsContext.Config.Inc.DisablePvE ? "PvP" : "PvE")}";
    }

    private static void ToolHandleCreated(object? sender, EventArgs e)
    {
        if (sender is Form form) ApplyToolColors(form);
    }

    internal static void ShowCenteredTool(Form owner, Form tool)
    {
        if (tool.WindowState == FormWindowState.Minimized) tool.WindowState = FormWindowState.Normal;
        if (!tool.Visible)
        {
            tool.Owner = owner;
            tool.StartPosition = FormStartPosition.Manual;
            void CenterTool()
            {
                var area = Screen.FromControl(owner).WorkingArea;
                tool.Size = new Size(Math.Min(tool.Width, area.Width), Math.Min(tool.Height, area.Height));
                tool.Location = new Point(
                    Math.Clamp(owner.Left + (owner.Width - tool.Width) / 2, area.Left, Math.Max(area.Left, area.Right - tool.Width)),
                    Math.Clamp(owner.Top + (owner.Height - tool.Height) / 2, area.Top, Math.Max(area.Top, area.Bottom - tool.Height)));
            }
            // Load may resize the tool; center after those handlers as well.
            void Loaded(object? sender, EventArgs args) { CenterTool(); tool.Load -= Loaded; }
            tool.Load += Loaded;
            CenterTool();
            tool.Show(owner);
            tool.Load -= Loaded;
        }
        tool.Activate();
    }

    private static void EnsureToolChrome(Form form)
    {
        if (form.Controls.ContainsKey("toolChrome")) return;
        form.SuspendLayout();
        var content = form.Controls.Cast<Control>().ToArray();
        form.FormBorderStyle = FormBorderStyle.None;
        form.Padding = Padding.Empty;
        var shell = new TableLayoutPanel { Name = "toolChrome", Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, Padding = new Padding(2) };
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var body = new Panel { Name = "toolBody", Dock = DockStyle.Fill, Margin = Padding.Empty };
        foreach (var control in content) body.Controls.Add(control);
        var caption = new TableLayoutPanel { Name = "toolCaption", Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = Padding.Empty };
        caption.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        caption.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
        caption.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < 3; i++) caption.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 44));
        var title = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 0, 0), AutoEllipsis = true, UseMnemonic = false };
        void UpdateTitle() => title.Text = form.Text.Contains("Mids Reborn", StringComparison.Ordinal) ? form.Text : "Mids Reborn — " + form.Text;
        UpdateTitle();
        form.TextChanged += (_, _) => UpdateTitle();
        title.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            WinApi.ReleaseCapture();
            WinApi.SendMessage(form.Handle, 0xA1, 2, 0); // Native caption drag / snap.
        };
        void ToggleMaximize()
        {
            if (!form.MaximizeBox) return;
            form.WindowState = form.WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        }
        title.DoubleClick += (_, _) => ToggleMaximize();
        var applicationIcon = new PictureBox { Name = "toolApplicationIcon", Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(7), Image = (form.Icon ?? MRBResourceLib.Resources.MRB_Icon_Concept).ToBitmap() };
        applicationIcon.Disposed += (_, _) => applicationIcon.Image?.Dispose();
        caption.Controls.Add(applicationIcon, 0, 0);
        caption.Controls.Add(title, 1, 0);
        var captions = new[] { "—", "□", "×" };
        var names = new[] { "Minimize", "Maximize or restore", "Close window" };
        for (var i = 0; i < 3; i++)
        {
            if (i == 0 && !form.MinimizeBox || i == 1 && !form.MaximizeBox)
            {
                caption.ColumnStyles[i + 2].Width = 0;
                continue;
            }
            var action = i;
            var button = new Button { Text = captions[i], AccessibleName = names[i], Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat, Margin = Padding.Empty, UseVisualStyleBackColor = false, Font = new Font("Segoe UI", 15) };
            button.FlatAppearance.BorderSize = 0;
            button.Click += (_, _) => { if (action == 0) form.WindowState = FormWindowState.Minimized; else if (action == 1) ToggleMaximize(); else form.Close(); };
            caption.Controls.Add(button, i + 2, 0);
        }
        shell.Controls.Add(caption, 0, 0);
        shell.Controls.Add(body, 0, 1);
        form.Controls.Add(shell);
        form.ResumeLayout(true);
    }

    internal static bool HandleToolResize(Form form, ref Message message)
    {
        if (message.Msg == 0x24 && form.FormBorderStyle == FormBorderStyle.None)
        {
            var screen = Screen.FromRectangle(form.Bounds);
            var limits = Marshal.PtrToStructure<WinApi.MINMAXINFO>(message.LParam);
            limits.ptMaxPosition.X = screen.WorkingArea.Left - screen.Bounds.Left;
            limits.ptMaxPosition.Y = screen.WorkingArea.Top - screen.Bounds.Top;
            limits.ptMaxSize.X = screen.WorkingArea.Width;
            limits.ptMaxSize.Y = screen.WorkingArea.Height;
            limits.ptMinTrackSize.X = Math.Min(screen.WorkingArea.Width, form.MinimumSize.Width);
            limits.ptMinTrackSize.Y = Math.Min(screen.WorkingArea.Height, form.MinimumSize.Height);
            Marshal.StructureToPtr(limits, message.LParam, false);
            message.Result = IntPtr.Zero;
            return true;
        }
        if (message.Msg != 0x84 || form.FormBorderStyle != FormBorderStyle.None || form.WindowState != FormWindowState.Normal) return false;
        var point = form.PointToClient(new Point(unchecked((short)(long)message.LParam), unchecked((short)((long)message.LParam >> 16))));
        var edge = Math.Max(5, (int)Math.Round(5 * form.DeviceDpi / 96f));
        var left = point.X < edge; var right = point.X >= form.ClientSize.Width - edge;
        var top = point.Y < edge; var bottom = point.Y >= form.ClientSize.Height - edge;
        var hit = top ? left ? 13 : right ? 14 : 12 : bottom ? left ? 16 : right ? 17 : 15 : left ? 10 : right ? 11 : 0;
        if (hit == 0) return false;
        message.Result = (IntPtr)hit;
        return true;
    }

    // Shared native surfaces for the existing utility forms; their layouts stay form-owned.
    internal static void ApplyToolColors(Control root, DataViewTheme? palette = null)
    {
        if (root is CtlMultiGraph { PreserveChartStyle: true }) return;
        palette ??= (CurrentTheme ?? DesignTime).DataView;
        var surfaces = (CurrentTheme ?? DesignTime).Settings;
        root.BackColor = root.Name == "toolBody"
            ? palette.Background
            : root is Panel or Label or UserControl or PictureBox or MidsTrackBar or CheckBox ? Color.Transparent : palette.Background;
        root.ForeColor = root.Name == "toolWarning" ? Color.Gold : root.Name == "toolSubtitle" ? surfaces.MutedText : surfaces.Text;
        if (root is Form form)
        {
            if (form.Font.Name != "Segoe UI" || form.Font.SizeInPoints != 11) form.Font = new Font("Segoe UI", 11);
            EnsureToolChrome(form);
            form.HandleCreated -= ToolHandleCreated;
            form.HandleCreated += ToolHandleCreated;
        }
        if (root.Name is "toolCaption" or "toolFlowSection")
        {
            root.Paint -= PaintToolBand;
            root.Paint += PaintToolBand;
        }
        if (root.Parent?.Name == "toolCaption") root.BackColor = Color.Transparent;
        if (root is Button captionButton && root.Parent?.Name == "toolCaption")
        {
            var header = (CurrentTheme ?? DesignTime).Header;
            var isClose = captionButton.AccessibleName == "Close window";
            captionButton.UseVisualStyleBackColor = false;
            captionButton.ForeColor = header.WindowIcon;
            captionButton.FlatAppearance.MouseOverBackColor = isClose ? header.WindowIconCloseHover : header.WindowIconHover;
            captionButton.FlatAppearance.MouseDownBackColor = isClose ? header.WindowIconClosePressed : header.WindowIconPressed;
        }
        if (root is MidsSegmentedToggle segments)
        {
            segments.UseToolTabs = true;
            if (segments.Font.SizeInPoints != 10.5f) segments.Font = new Font("Segoe UI", 10.5f);
        }
        if (root is MidsCardPanel card)
        {
            card.CardColor = palette.Background;
            card.CardTopColor = root.Name is "toolFooter" or "toolSectionBand" ? palette.HeaderTop : Color.FromArgb(
                (palette.Background.R + palette.HeaderTop.R) / 2, (palette.Background.G + palette.HeaderTop.G) / 2, (palette.Background.B + palette.HeaderTop.B) / 2);
            card.CardBorderColor = palette.HeaderBottom;
        }
        if (root is MidsSettingsButton button)
        {
            button.UseToolPalette = true;
            if (button.Font.SizeInPoints != 10.5f) button.Font = new Font("Segoe UI", 10.5f);
        }
        if (root is Mids_Reborn.UI.Forms.Controls.AdvListView list) list.UseToolPalette = true;
        if (root is TableLayoutPanel table && table.RowStyles.Count == 0 && table.RowCount <= 1)
        {
            table.RowCount = 1;
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        }
        if (root is TabPage page)
        {
            page.UseVisualStyleBackColor = false;
            page.BackColor = palette.Background;
        }
        if (root is CtlMultiGraph graph)
        {
            graph.BackColor = palette.Background;
            graph.ColorFadeStart = graph.ColorFadeEnd = palette.Background;
            graph.ColorLines = palette.HeaderTop;
            graph.TextOutlineWidth = 0;
            graph.UseToolStyle = true;
            graph.ItemFontSizeOverride = 14;
        }
        if (root is MidsTrackBar track)
        {
            track.RectangularThumb = true;
            track.AccentColor = palette.TabActiveTop;
            track.TrackColor = palette.HeaderBottom;
        }
        if (root is TextBoxBase or ListBox or ListView or ComboBox or NumericUpDown)
            root.BackColor = palette.Background;
        if (root is ListView or ListBox or DataGridView or ScrollBar or TextBoxBase)
        {
            root.HandleCreated -= ToolControlHandleCreated;
            root.HandleCreated += ToolControlHandleCreated;
            if (root.IsHandleCreated) WinApi.SetWindowTheme(root.Handle, "DarkMode_Explorer", null);
        }
        if (root is DataGridView grid)
        {
            grid.BackgroundColor = palette.Background;
            grid.GridColor = palette.HeaderTop;
            grid.EnableHeadersVisualStyles = false;
            void ColorCells(DataGridViewCellStyle cells)
            {
                cells.BackColor = palette.Background;
                cells.ForeColor = surfaces.Text;
                cells.SelectionBackColor = palette.TabActiveTop;
                cells.SelectionForeColor = palette.Text;
            }
            // Retain each table's alignment, numeric formats, wrapping and padding.
            ColorCells(grid.DefaultCellStyle);
            ColorCells(grid.RowsDefaultCellStyle);
            ColorCells(grid.AlternatingRowsDefaultCellStyle);
            grid.AlternatingRowsDefaultCellStyle.BackColor = palette.GridRowOdd;
            ColorCells(grid.ColumnHeadersDefaultCellStyle);
            grid.ColumnHeadersDefaultCellStyle.BackColor = grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = palette.HeaderTop;
            foreach (DataGridViewColumn column in grid.Columns) ColorCells(column.DefaultCellStyle);
        }
        foreach (Control child in root.Controls) ApplyToolColors(child, palette);
        if (root is Form toolForm) ApplyToolWindowBorder(toolForm);
        root.Invalidate();
    }

    internal static void ApplyToolWindowBorder(Form form)
    {
        var theme = CurrentTheme ?? DesignTime;
        var settings = theme.Settings!;
        if (form.Controls["toolChrome"] is TableLayoutPanel chrome)
        {
            form.Padding = Padding.Empty;
            chrome.Padding = new Padding(2);
            chrome.BackColor = settings.Accent;
            chrome.Invalidate();
        }
        else if (form.FormBorderStyle == FormBorderStyle.None)
        {
            form.Padding = new Padding(2);
            form.BackColor = settings.Accent;
        }

        if (!form.IsHandleCreated) return;
        WinApi.SetDarkMode(form.Handle, true);
        WinApi.StylizeWindow(form.Handle, settings.Accent, theme.DataView.HeaderTop, settings.Text);
    }

    private static void ToolControlHandleCreated(object? sender, EventArgs e)
    {
        if (sender is Control control) WinApi.SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
    }

    public static void Initialize()
    {
        _runtimeThemes = new Dictionary<string, ApplicationTheme>(BuiltInThemes, StringComparer.OrdinalIgnoreCase);
        ApplicationThemeNames.Clear();
        UserThemeFiles.Clear();
        ApplicationThemeNames.UnionWith(BuiltInThemes.Keys);
        LoadThemeFolder(Path.Combine(AppContext.BaseDirectory, "Themes"), applicationOwned: true);
        Directory.CreateDirectory(AppDataPaths.UserThemesRoot);
        LoadThemeFolder(AppDataPaths.UserThemesRoot, applicationOwned: false);
    }

    public static void SetTheme(string themeName)
    {
        if (_runtimeThemes != null && _runtimeThemes.TryGetValue(themeName, out var theme))
        {
            if (CurrentTheme?.Name == themeName) return;

            CurrentTheme = theme;

            var cfg = MidsContext.Config;
            if (cfg != null)
                cfg.SelectedTheme = themeName;
            
            ThemeChanged?.Invoke();
        }
    }

    // A preview never changes the selected theme in the user's configuration.
    public static void PreviewTheme(ApplicationTheme theme)
    {
        CurrentTheme = theme;
        ThemeChanged?.Invoke();
    }

    public static ApplicationTheme CloneTheme(ApplicationTheme source)
    {
        var json = JsonSerializer.Serialize(source);
        return NormalizeTheme(JsonSerializer.Deserialize<ApplicationTheme>(json)
            ?? throw new InvalidOperationException("The theme could not be copied."));
    }

    public static bool TrySetThemeColor(ApplicationTheme draft, string group, string field, string value)
    {
        var groupProperty = typeof(ApplicationTheme).GetProperty(group, BindingFlags.Public | BindingFlags.Instance);
        var groupValue = groupProperty?.GetValue(draft);
        var colorProperty = groupValue?.GetType().GetProperty(field, BindingFlags.Public | BindingFlags.Instance);
        if (colorProperty?.PropertyType != typeof(Color) || !colorProperty.CanWrite ||
            value.Length != 9 || value[0] != '#' ||
            !uint.TryParse(value.AsSpan(1), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var argb)) return false;

        colorProperty.SetValue(groupValue, Color.FromArgb(unchecked((int)argb)));
        return true;
    }

    public static string SaveUserTheme(ApplicationTheme draft, string name, string sourceName)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 80 || name is "." or ".." ||
            name.EndsWith('.') || name.Any(ch => char.IsControl(ch) || Path.GetInvalidFileNameChars().Contains(ch)))
        {
            throw new ArgumentException("Enter a theme name of 1–80 characters without file-path characters.", nameof(name));
        }

        var editingSameUserTheme = IsUserTheme(sourceName) &&
            name.Equals(sourceName, StringComparison.OrdinalIgnoreCase);
        if ((_runtimeThemes?.ContainsKey(name) ?? BuiltInThemes.Keys.Any(key =>
                key.Equals(name, StringComparison.OrdinalIgnoreCase))) && !editingSameUserTheme)
        {
            throw new IOException($"A theme named '{name}' already exists. Choose another name.");
        }

        var root = AppDataPaths.UserThemesRoot;
        Directory.CreateDirectory(root);
        var path = editingSameUserTheme && UserThemeFiles.TryGetValue(sourceName, out var existing)
            ? existing
            : Path.Combine(root, name + ".json");
        if (!editingSameUserTheme && File.Exists(path))
        {
            throw new IOException("A theme file with that name already exists. Choose another name.");
        }

        var saved = CloneTheme(draft);
        saved.Name = name;
        WriteUserThemeFile(saved, path, editingSameUserTheme);
        return name;
    }

    internal static void WriteUserThemeFile(ApplicationTheme saved, string path, bool replace)
    {
        var root = Path.GetDirectoryName(path) ?? throw new ArgumentException("A theme folder is required.", nameof(path));
        Directory.CreateDirectory(root);
        var temporary = Path.Combine(root, $".theme-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(saved, new JsonSerializerOptions { WriteIndented = true }));
            if (replace && File.Exists(path))
            {
                File.Replace(temporary, path, path + ".previous");
            }
            else
            {
                File.Move(temporary, path);
            }
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public static void ReloadCustomThemes()
    {
        var previous = CurrentTheme?.Name;
        Initialize();

        if (!string.IsNullOrWhiteSpace(previous) && _runtimeThemes!.TryGetValue(previous, out var retained))
        {
            CurrentTheme = retained;
        }
        else
        {
            CurrentTheme = BuiltInThemes.Values.FirstOrDefault();
        }
        ThemeChanged?.Invoke();
    }

    private static void LoadThemeFolder(string folder, bool applicationOwned)
    {
        if (_runtimeThemes == null || !Directory.Exists(folder)) return;
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        foreach (var filePath in Directory.EnumerateFiles(folder, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var theme = JsonSerializer.Deserialize<ApplicationTheme>(File.ReadAllText(filePath), options);
                if (theme is null || string.IsNullOrWhiteSpace(theme.Name)) continue;
                if (_runtimeThemes.ContainsKey(theme.Name))
                {
                    Debug.WriteLine($"Theme '{theme.Name}' conflicts with an existing application theme and was ignored.");
                    continue;
                }
                _runtimeThemes[theme.Name] = NormalizeTheme(theme);
                if (applicationOwned) ApplicationThemeNames.Add(theme.Name);
                else UserThemeFiles[theme.Name] = filePath;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to load theme from '{Path.GetFileName(filePath)}': {ex.Message}");
            }
        }
    }

    private static ApplicationTheme NormalizeTheme(ApplicationTheme theme)
    {
        theme.ListView.Enabled = ResolveThemeColor(theme.ListView.Enabled, Color.LightBlue);
        theme.ListView.Selected = ResolveThemeColor(theme.ListView.Selected, Color.LightGreen);
        theme.ListView.Disabled = ResolveThemeColor(theme.ListView.Disabled, Color.LightGray);
        theme.ListView.SelectedDisabled = ResolveThemeColor(theme.ListView.SelectedDisabled, Color.DarkGreen);
        theme.ListView.Invalid = ResolveThemeColor(theme.ListView.Invalid, Color.Red);
        theme.ListView.Heading = ResolveThemeColor(theme.ListView.Heading, Color.Orange);
        theme.Footer ??= new FooterTheme();
        theme.MenuStrip.Background = ResolveOpaqueSurfaceColor(theme.MenuStrip.Background,
            theme.Settings?.Page ?? ResolveThemeColor(theme.DataView.Background, Color.FromArgb(5, 20, 34)));
        theme.MenuStrip.DropDownBackground = ResolveOpaqueSurfaceColor(theme.MenuStrip.DropDownBackground,
            theme.Settings?.Navigation ?? ResolveThemeColor(theme.DataView.Card, theme.MenuStrip.Background));
        theme.DataView.TabStripBackground = ResolveOpaqueSurfaceColor(theme.DataView.TabStripBackground,
            theme.DataView.Background);
        theme.PowerSlot = NormalizePowerSlotTheme(theme, theme.PowerSlot);
        theme.SegmentedToggle = NormalizeSegmentedToggleTheme(theme, theme.SegmentedToggle);
        theme.Settings = NormalizeSettingsTheme(theme, theme.Settings);
        theme.ListView.IncarnateGroupBackground = ResolveOpaqueSurfaceColor(
            theme.ListView.IncarnateGroupBackground,
            Blend(theme.DataView.Background, theme.Settings.Accent, 0.50f));
        return theme;
    }

    public static ApplicationTheme? GetTheme(string name)
    {
        var themes = _runtimeThemes ?? BuiltInThemes;
        return themes.TryGetValue(name, out var theme) ? theme : null;
    }

    private static SettingsTheme NormalizeSettingsTheme(ApplicationTheme theme, SettingsTheme? settings)
    {
        // Settings Design A deliberately uses its own layered surfaces. Pulling the raw
        // DataView colors through here made the shell nearly black and turned every
        // actionable control cyan, which is the denser Design B treatment.
        var isVillain = theme.Name.Contains("Villain", StringComparison.OrdinalIgnoreCase);
        var page = isVillain ? Color.FromArgb(23, 12, 20) : Color.FromArgb(5, 20, 34);
        var card = isVillain ? Color.FromArgb(36, 18, 29) : Color.FromArgb(10, 34, 55);
        var cardRaised = isVillain ? Color.FromArgb(45, 22, 36) : Color.FromArgb(14, 43, 69);
        var input = isVillain ? Color.FromArgb(17, 9, 15) : Color.FromArgb(5, 22, 36);
        var navigation = isVillain ? Color.FromArgb(27, 14, 23) : Color.FromArgb(6, 25, 42);
        var navigationTop = isVillain ? Color.FromArgb(92, 36, 58) : Color.FromArgb(13, 79, 124);
        var navigationBottom = isVillain ? Color.FromArgb(57, 24, 39) : Color.FromArgb(8, 49, 82);
        var border = isVillain ? Color.FromArgb(92, 54, 72) : Color.FromArgb(48, 82, 108);
        var accent = isVillain ? Color.FromArgb(177, 58, 91) : Color.FromArgb(29, 111, 190);
        var accentStrong = isVillain ? Color.FromArgb(218, 81, 116) : Color.FromArgb(43, 139, 225);
        var focus = Color.FromArgb(42, 218, 235);
        var textColor = Color.FromArgb(240, 246, 250);
        var muted = isVillain ? Color.FromArgb(190, 158, 172) : Color.FromArgb(166, 190, 207);
        settings ??= new SettingsTheme();
        settings.Page = ResolveThemeColor(settings.Page, page);
        settings.Card = ResolveThemeColor(settings.Card, card);
        settings.CardRaised = ResolveThemeColor(settings.CardRaised, cardRaised);
        settings.Input = ResolveThemeColor(settings.Input, input);
        settings.Navigation = ResolveThemeColor(settings.Navigation, navigation);
        settings.NavigationSelectedTop = ResolveThemeColor(settings.NavigationSelectedTop, navigationTop);
        settings.NavigationSelectedBottom = ResolveThemeColor(settings.NavigationSelectedBottom, navigationBottom);
        settings.Border = ResolveThemeColor(settings.Border, border);
        settings.Focus = ResolveThemeColor(settings.Focus, focus);
        settings.Accent = ResolveThemeColor(settings.Accent, accent);
        settings.AccentStrong = ResolveThemeColor(settings.AccentStrong, accentStrong);
        settings.Text = ResolveThemeColor(settings.Text, textColor);
        settings.MutedText = ResolveThemeColor(settings.MutedText, muted);
        settings.DisabledText = ResolveThemeColor(settings.DisabledText, Blend(muted, page, 0.43f));
        settings.Success = ResolveThemeColor(settings.Success, Color.FromArgb(86, 211, 154));
        settings.Warning = ResolveThemeColor(settings.Warning, Color.FromArgb(245, 184, 79));
        settings.Error = ResolveThemeColor(settings.Error, Color.FromArgb(242, 102, 111));
        settings.TrustOfficial = ResolveThemeColor(settings.TrustOfficial, settings.Success);
        settings.TrustCustom = ResolveThemeColor(settings.TrustCustom, settings.Warning);
        settings.TrustDevelopment = ResolveThemeColor(settings.TrustDevelopment, Color.FromArgb(91, 166, 255));
        return settings;
    }

    private static PowerSlotTheme NormalizePowerSlotTheme(ApplicationTheme theme, PowerSlotTheme? powerSlotTheme)
    {
        PowerSlotTheme derived = CreateDerivedPowerSlotTheme(theme);
        powerSlotTheme ??= new PowerSlotTheme();

        powerSlotTheme.Border = ResolveThemeColor(powerSlotTheme.Border, derived.Border);
        powerSlotTheme.GradientTop = ResolveThemeColor(powerSlotTheme.GradientTop, derived.GradientTop);
        powerSlotTheme.GradientBottom = ResolveThemeColor(powerSlotTheme.GradientBottom, derived.GradientBottom);
        powerSlotTheme.HoverGradientTop = ResolveThemeColor(powerSlotTheme.HoverGradientTop, derived.HoverGradientTop);
        powerSlotTheme.HoverGradientBottom = ResolveThemeColor(powerSlotTheme.HoverGradientBottom, derived.HoverGradientBottom);
        powerSlotTheme.OpenBorder = ResolveThemeColor(powerSlotTheme.OpenBorder, derived.OpenBorder);
        powerSlotTheme.EmptyFill = ResolveThemeColor(powerSlotTheme.EmptyFill, derived.EmptyFill);
        powerSlotTheme.DisabledFill = ResolveThemeColor(powerSlotTheme.DisabledFill, derived.DisabledFill);
        powerSlotTheme.ForeColor = ResolveThemeColor(powerSlotTheme.ForeColor, derived.ForeColor);
        powerSlotTheme.EmptySocketRim = ResolveOpaqueSurfaceColor(powerSlotTheme.EmptySocketRim,
            ResolveThemeColor(theme.DataView.HeaderBottom, derived.Border));
        powerSlotTheme.EmptySocketFillTop = ResolveOpaqueSurfaceColor(powerSlotTheme.EmptySocketFillTop,
            ResolveThemeColor(theme.DataView.HeaderTop, derived.GradientTop));
        powerSlotTheme.EmptySocketFillBottom = ResolveOpaqueSurfaceColor(powerSlotTheme.EmptySocketFillBottom,
            derived.EmptyFill);
        powerSlotTheme.EmptySocketHighlight = ResolveOpaqueSurfaceColor(powerSlotTheme.EmptySocketHighlight,
            derived.OpenBorder);
        return powerSlotTheme;
    }

    private static PowerSlotTheme CreateDerivedPowerSlotTheme(ApplicationTheme theme)
    {
        Color accent = ResolveThemeColor(theme.DataView.Accent, Color.FromArgb(32, 88, 182));
        Color accentLight = ResolveThemeColor(theme.MenuStrip.AccentLightColor, ResolveThemeColor(theme.DropDownList.HoverBorder, Color.FromArgb(126, 207, 255)));
        Color buttonTop = ResolveThemeColor(theme.Button.GradientTop, accent);
        Color buttonBottom = ResolveThemeColor(theme.Button.GradientBottom, Blend(buttonTop, Color.Black, 0.42f));
        Color headerDark = ResolveThemeColor(theme.Header.HeaderDark, buttonBottom);
        Color dataCard = ResolveThemeColor(theme.DataView.Card, headerDark);
        Color border = Blend(ResolveThemeColor(theme.Button.Border, accent), accent, 0.36f);
        Color gradientTop = Blend(buttonTop, accentLight, 0.14f);
        Color gradientBottom = Blend(buttonBottom, headerDark, 0.26f);
        Color openBorder = Blend(accentLight, accent, 0.18f);
        Color emptyFill = Blend(dataCard, headerDark, 0.34f);
        Color disabledFill = Blend(emptyFill, Color.Black, 0.24f);
        Color foreColor = ResolveThemeColor(theme.DataView.Text, ResolveThemeColor(theme.Button.ForeColor, Color.WhiteSmoke));

        return new PowerSlotTheme
        {
            Border = border,
            GradientTop = gradientTop,
            GradientBottom = gradientBottom,
            HoverGradientTop = Blend(gradientTop, Color.White, 0.10f),
            HoverGradientBottom = Blend(gradientBottom, Color.White, 0.06f),
            OpenBorder = openBorder,
            EmptyFill = emptyFill,
            DisabledFill = disabledFill,
            ForeColor = foreColor
        };
    }

    private static SegmentedToggleTheme NormalizeSegmentedToggleTheme(ApplicationTheme theme, SegmentedToggleTheme? segmentedToggleTheme)
    {
        var derived = CreateDerivedSegmentedToggleTheme(theme);
        segmentedToggleTheme ??= new SegmentedToggleTheme();

        segmentedToggleTheme.WellTop = ResolveThemeColor(segmentedToggleTheme.WellTop, derived.WellTop);
        segmentedToggleTheme.WellBottom = ResolveThemeColor(segmentedToggleTheme.WellBottom, derived.WellBottom);
        segmentedToggleTheme.Divider = ResolveThemeColor(segmentedToggleTheme.Divider, derived.Divider);
        segmentedToggleTheme.SelectedTop = ResolveThemeColor(segmentedToggleTheme.SelectedTop, derived.SelectedTop);
        segmentedToggleTheme.SelectedBottom = ResolveThemeColor(segmentedToggleTheme.SelectedBottom, derived.SelectedBottom);
        segmentedToggleTheme.SelectedBorder = ResolveThemeColor(segmentedToggleTheme.SelectedBorder, derived.SelectedBorder);
        segmentedToggleTheme.SelectedText = ResolveThemeColor(segmentedToggleTheme.SelectedText, derived.SelectedText);
        segmentedToggleTheme.SelectedTextOutline = ResolveThemeColor(segmentedToggleTheme.SelectedTextOutline, derived.SelectedTextOutline);
        segmentedToggleTheme.UnselectedText = ResolveThemeColor(segmentedToggleTheme.UnselectedText, derived.UnselectedText);
        segmentedToggleTheme.UnselectedTextOutline = ResolveThemeColor(segmentedToggleTheme.UnselectedTextOutline, derived.UnselectedTextOutline);
        return segmentedToggleTheme;
    }

    private static SegmentedToggleTheme CreateDerivedSegmentedToggleTheme(ApplicationTheme theme)
    {
        Color buttonTop = ResolveThemeColor(theme.Button.GradientTop, Color.FromArgb(70, 120, 180));
        Color buttonBottom = ResolveThemeColor(theme.Button.GradientBottom, Blend(buttonTop, Color.Black, 0.45f));
        Color toggledTop = ResolveThemeColor(theme.Button.ToggledGradientTop, buttonTop);
        Color toggledBottom = ResolveThemeColor(theme.Button.ToggledGradientBottom, buttonBottom);
        Color headerDark = ResolveThemeColor(theme.Header.HeaderDark, buttonBottom);
        Color dataCard = ResolveThemeColor(theme.DataView.Card, headerDark);
        Color wellTop = Blend(headerDark, dataCard, 0.14f);
        Color wellBottom = Blend(headerDark, Color.Black, 0.10f);
        Color divider = Blend(ResolveThemeColor(theme.Button.Border, buttonTop), wellBottom, 0.72f);
        Color selectedTop = toggledTop;
        Color selectedBottom = toggledBottom;

        return new SegmentedToggleTheme
        {
            WellTop = wellTop,
            WellBottom = wellBottom,
            Divider = divider,
            SelectedTop = selectedTop,
            SelectedBottom = selectedBottom,
            SelectedBorder = ResolveThemeColor(theme.Button.ToggledBorderColor, ResolveThemeColor(theme.MenuStrip.AccentColor, Color.Gold)),
            SelectedText = ResolveThemeColor(theme.Button.ToggledTextColor, ResolveThemeColor(theme.Button.ForeColor, Color.WhiteSmoke)),
            SelectedTextOutline = ResolveThemeColor(theme.Button.ToggledTextOutlineColor, ResolveThemeColor(theme.Button.TextOutlineColor, Color.Black)),
            UnselectedText = ResolveThemeColor(theme.Button.ForeColor, Color.WhiteSmoke),
            UnselectedTextOutline = ResolveThemeColor(theme.Button.TextOutlineColor, Color.Black)
        };
    }

    private static Color ResolveThemeColor(Color candidate, Color fallback)
    {
        return candidate.IsEmpty ? fallback : candidate;
    }

    private static Color ResolveOpaqueSurfaceColor(Color candidate, Color fallback)
    {
        // Older JSON themes can deserialize a missing Color as transparent black.
        return candidate.IsEmpty || candidate.A == 0 ? fallback : candidate;
    }

    private static Color Blend(Color first, Color second, float amountSecond)
    {
        amountSecond = Math.Clamp(amountSecond, 0f, 1f);
        float amountFirst = 1f - amountSecond;
        return Color.FromArgb(
            (int)Math.Round(first.A * amountFirst + second.A * amountSecond),
            (int)Math.Round(first.R * amountFirst + second.R * amountSecond),
            (int)Math.Round(first.G * amountFirst + second.G * amountSecond),
            (int)Math.Round(first.B * amountFirst + second.B * amountSecond));
    }

    private static Dictionary<string, ApplicationTheme> CreateBuiltInThemes()
    {
        var themes = new Dictionary<string, ApplicationTheme>();

        #region Hero Theme
        var hero = new ApplicationTheme
        {
            Name = "Hero",
            Button = new ButtonTheme
            {
                GradientTop = Color.FromArgb(70, 120, 180),
                GradientBottom = Color.FromArgb(25, 60, 110),
                HoverGradientTop = Color.FromArgb(100, 150, 210),
                HoverGradientBottom = Color.FromArgb(45, 85, 135),
                PressedGradientTop = Color.FromArgb(25, 60, 110),
                PressedGradientBottom = Color.FromArgb(70, 120, 180),
                Border = Color.FromArgb(0, 64, 128),
                ForeColor = Color.WhiteSmoke,
                TextOutlineColor = Color.Black,
                ToggledGradientTop = Color.FromArgb(70, 120, 180),
                ToggledGradientBottom = Color.FromArgb(25, 60, 110),
                ToggledBorderColor = Color.FromArgb(255, 192, 0),
                ToggledTextColor = Color.White,
                ToggledTextOutlineColor = Color.Black,
            },
            DataView = new DataViewTheme
            {
                Background = Color.FromArgb(2, 8, 15),
                Card = Color.FromArgb(10, 19, 29),
                Border = Color.FromArgb(38, 44, 58),
                Accent = Color.FromArgb(228, 177, 63),

                // Header tabs
                HeaderTop = Color.FromArgb(20, 54, 87),
                HeaderBottom = Color.FromArgb(28, 80, 128),
                TabActiveTop = Color.FromArgb(56, 118, 205),
                TabActiveBottom = Color.FromArgb(35, 86, 154),
                TabInactiveTop = Color.FromArgb(28, 28, 36),
                TabInactiveBottom = Color.FromArgb(20, 20, 28),
                TabBorder = Color.FromArgb(10, 10, 14),
                Text = Color.FromArgb(248, 241, 212),
                ValueText = Color.FromArgb(106,240,22),
                Muted = Color.FromArgb(225, 217, 192),

                // Controls
                Chip = Color.FromArgb(32, 40, 56),
                ChipActive = Color.FromArgb(52, 78, 124),
                Rail = Color.FromArgb(28, 32, 44),
                RailFill = Color.FromArgb(60, 112, 196),
                Thumb = Color.Gold,
                ThumbBorder = Color.FromArgb(24, 28, 36),

                // Grid
                GridHeaderTop = Color.FromArgb(30, 35, 48),
                GridHeaderBottom = Color.FromArgb(22, 26, 36),
                GridHeaderBorder = Color.FromArgb(12, 14, 20),
                GridRowEven = Color.FromArgb(2, 7, 14),
                GridRowOdd = Color.FromArgb(6, 23, 46),
                GridRowLine = Color.FromArgb(24, 28, 36),
                GridBandLow = Color.FromArgb(96, 212, 120),
                GridBandHigh = Color.FromArgb(230, 86, 86),
                GridBandMid = Color.FromArgb(144, 173, 28),
                GridNeutral = Color.FromArgb(185, 190, 200)
            },
            DropDownList = new DropDownListTheme
            {
                GradientTop = Color.FromArgb(70, 120, 180),
                GradientBottom = Color.FromArgb(25, 60, 110),
                HoverGradientTop = Color.FromArgb(100, 150, 210),
                HoverGradientBottom = Color.FromArgb(45, 85, 135),
                Border = Color.FromArgb(0, 64, 128),
                HoverBorder = Color.FromArgb(255, 173, 35),
                DropDownBackColor = Color.FromArgb(4, 34, 64),
                DropDownSelectionBackColor = Color.FromArgb(0, 80, 160),
                DropDownSelectionForeColor = Color.White,
                LockColor = Color.FromArgb(151, 185, 212),
                ForeColor = Color.WhiteSmoke,
                Arrow = Color.White,
                HoverArrow = Color.Gold,
                FocusBorder = Color.Gold
            },
            Header = new HeaderTheme
            {
                HeaderLight = Color.FromArgb(42, 64, 99),
                HeaderMid = Color.FromArgb(9, 39, 70),
                HeaderDark = Color.FromArgb(6, 33, 57),
                WindowIcon = Color.WhiteSmoke,
                WindowIconHover = Color.FromArgb(64, 100, 150, 210), 
                WindowIconPressed = Color.FromArgb(96, 45, 85, 135),
                WindowIconCloseHover = Color.FromArgb(220, 20, 60),
                WindowIconClosePressed = Color.FromArgb(139, 0, 0),
                LogoTargetColor = Color.FromArgb(70, 120, 180)
            },
            ListView = new ListViewTheme
            {
                ScrollBar = Color.FromArgb(40, 80, 130),
                ScrollButton = Color.FromArgb(70, 120, 180)
            },
            MenuStrip = new MenuStripTheme
            {
                ItemSelectedColor = Color.FromArgb(3, 111, 160),
                AccentColor = Color.Gold,
                AccentLightColor = Color.WhiteSmoke
            },
            PowerSlot = new PowerSlotTheme
            {
                Border = Color.FromArgb(32, 88, 182),
                GradientTop = Color.FromArgb(100, 165, 238),
                GradientBottom = Color.FromArgb(11, 65, 149),
                OpenBorder = Color.FromArgb(126, 207, 255),
                EmptyFill = Color.FromArgb(34, 48, 68),
                DisabledFill = Color.FromArgb(24, 34, 50),
                ForeColor = Color.FromArgb(245, 247, 252)
            },
            ScrollPanel = new ScrollPanelTheme
            {
                Track = Color.FromArgb(40, 80, 130),
                Bar = Color.FromArgb(70, 120, 180),
                Hover = Color.FromArgb(100, 150, 210)
            }
        };
        themes.Add(hero.Name, hero);
        #endregion

        #region Villain Theme
        var villain = new ApplicationTheme
        {
            Name = "Villain",
            Button = new ButtonTheme
            {
                GradientTop = Color.FromArgb(190, 90, 90),
                GradientBottom = Color.FromArgb(101, 28, 28),
                HoverGradientTop = Color.FromArgb(220, 120, 120),
                HoverGradientBottom = Color.FromArgb(131, 58, 58),
                PressedGradientTop = Color.FromArgb(101, 28, 28),
                PressedGradientBottom = Color.FromArgb(190, 90, 90),
                Border = Color.FromArgb(128, 0, 0),
                ForeColor = Color.White,
                TextOutlineColor = Color.Black,
                ToggledGradientTop = Color.FromArgb(190, 90, 90),
                ToggledGradientBottom = Color.FromArgb(101, 28, 28),
                ToggledBorderColor = Color.FromArgb(255, 80, 0),
                ToggledTextColor = Color.White,
                ToggledTextOutlineColor = Color.Black,
            },
            DataView = new DataViewTheme
            {
                Background = Color.FromArgb(8, 6, 8),
                Card = Color.FromArgb(20, 14, 18),
                Border = Color.FromArgb(54, 32, 40),
                Accent = Color.FromArgb(212, 64, 72),

                // Header tabs
                HeaderTop = Color.FromArgb(68, 12, 20),
                HeaderBottom = Color.FromArgb(110, 22, 30),
                TabActiveTop = Color.FromArgb(180, 60, 70),
                TabActiveBottom = Color.FromArgb(122, 34, 40),
                TabInactiveTop = Color.FromArgb(34, 24, 28),
                TabInactiveBottom = Color.FromArgb(24, 16, 20),
                TabBorder = Color.FromArgb(12, 8, 10),
                Text = Color.FromArgb(235, 235, 240),
                Muted = Color.FromArgb(185, 190, 200),

                // Controls
                Chip = Color.FromArgb(40, 28, 34),
                ChipActive = Color.FromArgb(96, 44, 56),
                Rail = Color.FromArgb(34, 24, 28),
                RailFill = Color.FromArgb(190, 90, 90),
                Thumb = Color.FromArgb(230, 220, 224),
                ThumbBorder = Color.FromArgb(32, 24, 28),

                // Grid
                GridHeaderTop = Color.FromArgb(36, 24, 28),
                GridHeaderBottom = Color.FromArgb(26, 18, 22),
                GridHeaderBorder = Color.FromArgb(16, 10, 14),
                GridRowEven = Color.FromArgb(18, 12, 16),
                GridRowOdd = Color.FromArgb(14, 10, 14),
                GridRowLine = Color.FromArgb(32, 20, 24),
                GridBandLow = Color.FromArgb(96, 212, 120),
                GridBandHigh = Color.FromArgb(236, 90, 90),
                GridNeutral = Color.FromArgb(185, 190, 200)
            },
            DropDownList = new DropDownListTheme
            {
                GradientTop = Color.FromArgb(190, 90, 90),
                GradientBottom = Color.FromArgb(101, 28, 28),
                HoverGradientTop = Color.FromArgb(220, 120, 120),
                HoverGradientBottom = Color.FromArgb(131, 58, 58),
                Border = Color.FromArgb(128, 0, 0),
                HoverBorder = Color.FromArgb(255, 80, 0),
                DropDownBackColor = Color.FromArgb(64, 4, 4),
                DropDownSelectionBackColor = Color.FromArgb(128, 0, 0),
                DropDownSelectionForeColor = Color.White,
                LockColor = Color.FromArgb(212, 151, 151),
                ForeColor = Color.White,
                Arrow = Color.White,
                HoverArrow = Color.Gold,
                FocusBorder = Color.Gold
            },
            Header = new HeaderTheme
            {
                HeaderLight = Color.FromArgb(99, 42, 42),
                HeaderMid = Color.FromArgb(70, 9, 9),
                HeaderDark = Color.FromArgb(57, 6, 6),
                WindowIcon = Color.WhiteSmoke,
                WindowIconHover = Color.FromArgb(64, 220, 120, 120),
                WindowIconPressed = Color.FromArgb(96, 131, 58, 58),
                WindowIconCloseHover = Color.FromArgb(231, 76, 60),
                WindowIconClosePressed = Color.FromArgb(192, 57, 43),
                LogoTargetColor = Color.FromArgb(190, 90, 90)
            },
            ListView = new ListViewTheme
            {
                ScrollBar = Color.FromArgb(140, 60, 60),
                ScrollButton = Color.FromArgb(190, 90, 90)
            },
            MenuStrip = new MenuStripTheme
            {
                ItemSelectedColor = Color.FromArgb(140, 50, 50),
                AccentColor = Color.FromArgb(255, 80, 0),
                AccentLightColor = Color.WhiteSmoke
            },
            PowerSlot = new PowerSlotTheme
            {
                Border = Color.FromArgb(138, 30, 40),
                GradientTop = Color.FromArgb(214, 100, 112),
                GradientBottom = Color.FromArgb(109, 17, 27),
                OpenBorder = Color.FromArgb(255, 141, 92),
                EmptyFill = Color.FromArgb(72, 40, 44),
                DisabledFill = Color.FromArgb(48, 28, 32),
                ForeColor = Color.FromArgb(248, 243, 244)
            },
            ScrollPanel = new ScrollPanelTheme
            {
                Track = Color.FromArgb(140, 60, 60),
                Bar = Color.FromArgb(190, 90, 90),
                Hover = Color.FromArgb(220, 120, 120)
            }
        };
        themes.Add(villain.Name, villain);
        #endregion

        #region Loyalist Theme
        var loyalist = new ApplicationTheme
        {
            Name = "Loyalist",
            Button = new ButtonTheme
            {
                GradientTop = Color.FromArgb(220, 190, 60),
                GradientBottom = Color.FromArgb(120, 100, 20),
                HoverGradientTop = Color.FromArgb(250, 215, 85),
                HoverGradientBottom = Color.FromArgb(145, 120, 40),
                PressedGradientTop = Color.FromArgb(120, 100, 20),
                PressedGradientBottom = Color.FromArgb(220, 190, 60),
                Border = Color.FromArgb(160, 120, 0),
                ForeColor = Color.WhiteSmoke,
                TextOutlineColor = Color.Black,
                ToggledGradientTop = Color.FromArgb(220, 190, 60),
                ToggledGradientBottom = Color.FromArgb(120, 100, 20),
                ToggledBorderColor = Color.FromArgb(0, 255, 255),
                ToggledTextColor = Color.WhiteSmoke,
                ToggledTextOutlineColor = Color.Black,
            },
            DataView = new DataViewTheme
            {
                Background = Color.FromArgb(8, 8, 6),
                Card = Color.FromArgb(20, 20, 14),
                Border = Color.FromArgb(58, 54, 38),
                Accent = Color.FromArgb(232, 196, 72),

                // Header tabs (steel + imperial gold)
                HeaderTop = Color.FromArgb(30, 44, 68),
                HeaderBottom = Color.FromArgb(48, 70, 102),
                TabActiveTop = Color.FromArgb(196, 160, 60),
                TabActiveBottom = Color.FromArgb(120, 100, 32),
                TabInactiveTop = Color.FromArgb(32, 34, 40),
                TabInactiveBottom = Color.FromArgb(24, 26, 32),
                TabBorder = Color.FromArgb(12, 12, 10),
                Text = Color.FromArgb(235, 235, 240),
                Muted = Color.FromArgb(185, 190, 200),

                // Controls
                Chip = Color.FromArgb(34, 32, 24),
                ChipActive = Color.FromArgb(78, 64, 36),
                Rail = Color.FromArgb(30, 32, 24),
                RailFill = Color.FromArgb(200, 170, 60),
                Thumb = Color.FromArgb(240, 236, 220),
                ThumbBorder = Color.FromArgb(36, 34, 26),

                // Grid
                GridHeaderTop = Color.FromArgb(36, 38, 46),
                GridHeaderBottom = Color.FromArgb(28, 30, 38),
                GridHeaderBorder = Color.FromArgb(18, 18, 16),
                GridRowEven = Color.FromArgb(20, 22, 28),
                GridRowOdd = Color.FromArgb(16, 18, 24),
                GridRowLine = Color.FromArgb(28, 28, 24),
                GridBandLow = Color.FromArgb(96, 212, 120),
                GridBandHigh = Color.FromArgb(230, 86, 86),
                GridNeutral = Color.FromArgb(185, 190, 200)
            },
            DropDownList = new DropDownListTheme
            {
                GradientTop = Color.FromArgb(220, 190, 60),
                GradientBottom = Color.FromArgb(120, 100, 20),
                HoverGradientTop = Color.FromArgb(250, 215, 85),
                HoverGradientBottom = Color.FromArgb(145, 120, 40),
                Border = Color.FromArgb(160, 120, 0),
                HoverBorder = Color.FromArgb(255, 255, 128),
                DropDownBackColor = Color.FromArgb(60, 50, 10),
                DropDownSelectionBackColor = Color.FromArgb(185, 145, 0),
                DropDownSelectionForeColor = Color.Black,
                LockColor = Color.FromArgb(200, 180, 120),
                ForeColor = Color.WhiteSmoke,
                Arrow = Color.White,
                HoverArrow = Color.Black,
                FocusBorder = Color.FromArgb(255, 255, 128)
            },
            Header = new HeaderTheme
            {
                HeaderLight = Color.FromArgb(99, 86, 42),
                HeaderMid = Color.FromArgb(70, 60, 9),
                HeaderDark = Color.FromArgb(57, 49, 6),
                WindowIcon = Color.WhiteSmoke,
                WindowIconHover = Color.FromArgb(64, 250, 215, 85),
                WindowIconPressed = Color.FromArgb(96, 145, 120, 40),
                WindowIconCloseHover = Color.FromArgb(231, 76, 60),
                WindowIconClosePressed = Color.FromArgb(192, 57, 43),
                LogoTargetColor = Color.FromArgb(220, 190, 60)
            },
            ListView = new ListViewTheme
            {
                ScrollBar = Color.FromArgb(170, 140, 40),
                ScrollButton = Color.FromArgb(220, 190, 60)
            },
            MenuStrip = new MenuStripTheme
            {
                ItemSelectedColor = Color.FromArgb(145, 120, 40),
                AccentColor = Color.FromArgb(0, 255, 255),
                AccentLightColor = Color.Black
            },
            PowerSlot = new PowerSlotTheme
            {
                Border = Color.FromArgb(150, 114, 24),
                GradientTop = Color.FromArgb(230, 196, 76),
                GradientBottom = Color.FromArgb(124, 93, 18),
                OpenBorder = Color.FromArgb(255, 233, 148),
                EmptyFill = Color.FromArgb(70, 60, 30),
                DisabledFill = Color.FromArgb(46, 38, 20),
                ForeColor = Color.FromArgb(248, 244, 231)
            },
            ScrollPanel = new ScrollPanelTheme
            {
                Track = Color.FromArgb(170, 140, 40),
                Bar = Color.FromArgb(220, 190, 60),
                Hover = Color.FromArgb(250, 215, 85)
            }
        };
        themes.Add(loyalist.Name, loyalist);
        #endregion

        #region Resistance Theme
        var resistance = new ApplicationTheme
        {
            Name = "Resistance",
            Button = new ButtonTheme
            {
                GradientTop = Color.FromArgb(60, 220, 220),
                GradientBottom = Color.FromArgb(20, 110, 110),
                HoverGradientTop = Color.FromArgb(100, 255, 255),
                HoverGradientBottom = Color.FromArgb(40, 140, 140),
                PressedGradientTop = Color.FromArgb(20, 110, 110),
                PressedGradientBottom = Color.FromArgb(60, 220, 220),
                Border = Color.FromArgb(0, 128, 128),
                ForeColor = Color.White,
                TextOutlineColor = Color.Black,
                ToggledGradientTop = Color.FromArgb(60, 220, 220),
                ToggledGradientBottom = Color.FromArgb(20, 110, 110),
                ToggledBorderColor = Color.FromArgb(255, 128, 0),
                ToggledTextColor = Color.White,
                ToggledTextOutlineColor = Color.Black,
            },
            DataView = new DataViewTheme
            {
                Background = Color.FromArgb(6, 8, 8),
                Card = Color.FromArgb(14, 20, 22),
                Border = Color.FromArgb(32, 54, 58),
                Accent = Color.FromArgb(255, 128, 0),

                // Header tabs (teal/cyan)
                HeaderTop = Color.FromArgb(20, 68, 78),
                HeaderBottom = Color.FromArgb(28, 96, 108),
                TabActiveTop = Color.FromArgb(64, 152, 164),
                TabActiveBottom = Color.FromArgb(32, 112, 122),
                TabInactiveTop = Color.FromArgb(22, 26, 28),
                TabInactiveBottom = Color.FromArgb(16, 20, 22),
                TabBorder = Color.FromArgb(10, 12, 12),
                Text = Color.FromArgb(235, 235, 240),
                Muted = Color.FromArgb(185, 190, 200),

                // Controls
                Chip = Color.FromArgb(26, 34, 36),
                ChipActive = Color.FromArgb(40, 96, 104),
                Rail = Color.FromArgb(24, 30, 32),
                RailFill = Color.FromArgb(60, 160, 172),
                Thumb = Color.FromArgb(220, 236, 240),
                ThumbBorder = Color.FromArgb(22, 30, 32),

                // Grid
                GridHeaderTop = Color.FromArgb(26, 34, 36),
                GridHeaderBottom = Color.FromArgb(18, 24, 26),
                GridHeaderBorder = Color.FromArgb(12, 16, 18),
                GridRowEven = Color.FromArgb(14, 20, 22),
                GridRowOdd = Color.FromArgb(12, 18, 20),
                GridRowLine = Color.FromArgb(22, 28, 30),
                GridBandLow = Color.FromArgb(96, 212, 120),
                GridBandHigh = Color.FromArgb(230, 86, 86),
                GridNeutral = Color.FromArgb(185, 190, 200)
            },
            DropDownList = new DropDownListTheme
            {
                GradientTop = Color.FromArgb(60, 220, 220),
                GradientBottom = Color.FromArgb(20, 110, 110),
                HoverGradientTop = Color.FromArgb(100, 255, 255),
                HoverGradientBottom = Color.FromArgb(40, 140, 140),
                Border = Color.FromArgb(0, 128, 128),
                HoverBorder = Color.FromArgb(128, 255, 255),
                DropDownBackColor = Color.FromArgb(10, 40, 40),
                DropDownSelectionBackColor = Color.FromArgb(0, 160, 160),
                DropDownSelectionForeColor = Color.Black,
                LockColor = Color.FromArgb(120, 200, 200),
                ForeColor = Color.White,
                Arrow = Color.White,
                HoverArrow = Color.Black,
                FocusBorder = Color.FromArgb(128, 255, 255)
            },
            Header = new HeaderTheme
            {
                HeaderLight = Color.FromArgb(42, 99, 99),
                HeaderMid = Color.FromArgb(9, 70, 70),
                HeaderDark = Color.FromArgb(6, 57, 57),
                WindowIcon = Color.WhiteSmoke,
                WindowIconHover = Color.FromArgb(64, 100, 255, 255),
                WindowIconPressed = Color.FromArgb(96, 40, 140, 140),
                WindowIconCloseHover = Color.FromArgb(220, 20, 60),
                WindowIconClosePressed = Color.FromArgb(139, 0, 0),
                LogoTargetColor = Color.FromArgb(60, 220, 220)
            },
            ListView = new ListViewTheme
            {
                ScrollBar = Color.FromArgb(40, 170, 170),
                ScrollButton = Color.FromArgb(60, 220, 220)
            },
            MenuStrip = new MenuStripTheme
            {
                ItemSelectedColor = Color.FromArgb(40, 140, 140),
                AccentColor = Color.FromArgb(255, 128, 0), 
                AccentLightColor = Color.WhiteSmoke
            },
            PowerSlot = new PowerSlotTheme
            {
                Border = Color.FromArgb(0, 120, 126),
                GradientTop = Color.FromArgb(92, 226, 226),
                GradientBottom = Color.FromArgb(14, 118, 126),
                OpenBorder = Color.FromArgb(164, 255, 241),
                EmptyFill = Color.FromArgb(26, 68, 70),
                DisabledFill = Color.FromArgb(18, 44, 46),
                ForeColor = Color.FromArgb(239, 248, 248)
            },
            ScrollPanel = new ScrollPanelTheme
            {
                Track = Color.FromArgb(40, 170, 170),
                Bar = Color.FromArgb(60, 220, 220),
                Hover = Color.FromArgb(100, 255, 255)
            }
        };
        themes.Add(resistance.Name, resistance);
        #endregion

        #region Rogue Theme
        var rogue = new ApplicationTheme
        {
            Name = "Rogue",
            Button = new ButtonTheme
            {
                GradientTop = Color.FromArgb(192, 192, 192),
                GradientBottom = Color.FromArgb(80, 80, 80),
                HoverGradientTop = Color.FromArgb(220, 220, 220),
                HoverGradientBottom = Color.FromArgb(110, 110, 110),
                PressedGradientTop = Color.FromArgb(80, 80, 80),
                PressedGradientBottom = Color.FromArgb(192, 192, 192),
                Border = Color.FromArgb(220, 20, 60),
                ForeColor = Color.WhiteSmoke,
                TextOutlineColor = Color.Black,
                ToggledGradientTop = Color.FromArgb(192, 192, 192),
                ToggledGradientBottom = Color.FromArgb(80, 80, 80),
                ToggledBorderColor = Color.FromArgb(255, 0, 0),
                ToggledTextColor = Color.WhiteSmoke,
                ToggledTextOutlineColor = Color.Black,
            },
            DataView = new DataViewTheme
            {
                Background = Color.FromArgb(6, 8, 6),
                Card = Color.FromArgb(16, 22, 18),
                Border = Color.FromArgb(34, 54, 38),
                Accent = Color.FromArgb(96, 176, 112),

                // Header tabs (hunter green)
                HeaderTop = Color.FromArgb(18, 64, 46),
                HeaderBottom = Color.FromArgb(26, 96, 70),
                TabActiveTop = Color.FromArgb(40, 130, 90),
                TabActiveBottom = Color.FromArgb(24, 96, 68),
                TabInactiveTop = Color.FromArgb(24, 28, 26),
                TabInactiveBottom = Color.FromArgb(18, 20, 18),
                TabBorder = Color.FromArgb(10, 12, 10),
                Text = Color.FromArgb(235, 235, 240),
                Muted = Color.FromArgb(185, 190, 200),

                // Controls
                Chip = Color.FromArgb(28, 40, 32),
                ChipActive = Color.FromArgb(52, 100, 84),
                Rail = Color.FromArgb(24, 32, 26),
                RailFill = Color.FromArgb(60, 140, 110),
                Thumb = Color.FromArgb(220, 236, 224),
                ThumbBorder = Color.FromArgb(24, 30, 26),

                // Grid
                GridHeaderTop = Color.FromArgb(28, 36, 30),
                GridHeaderBottom = Color.FromArgb(20, 28, 22),
                GridHeaderBorder = Color.FromArgb(14, 18, 14),
                GridRowEven = Color.FromArgb(16, 22, 18),
                GridRowOdd = Color.FromArgb(14, 20, 16),
                GridRowLine = Color.FromArgb(22, 28, 24),
                GridBandLow = Color.FromArgb(96, 212, 120),
                GridBandHigh = Color.FromArgb(230, 86, 86),
                GridNeutral = Color.FromArgb(185, 190, 200)
            },
            DropDownList = new DropDownListTheme
            {
                GradientTop = Color.FromArgb(192, 192, 192),
                GradientBottom = Color.FromArgb(80, 80, 80),
                HoverGradientTop = Color.FromArgb(220, 220, 220),
                HoverGradientBottom = Color.FromArgb(110, 110, 110),
                Border = Color.FromArgb(110, 110, 110),
                HoverBorder = Color.FromArgb(255, 0, 0),
                DropDownBackColor = Color.FromArgb(130, 130, 130),
                DropDownSelectionBackColor = Color.FromArgb(100, 100, 100),
                DropDownSelectionForeColor = Color.White,
                LockColor = Color.FromArgb(120, 120, 120),
                ForeColor = Color.Black,
                Arrow = Color.Black,
                HoverArrow = Color.FromArgb(255, 0, 0),
                FocusBorder = Color.FromArgb(255, 0, 0)
            },
            Header = new HeaderTheme
            {
                HeaderLight = Color.FromArgb(80, 80, 80),
                HeaderMid = Color.FromArgb(50, 50, 50),
                HeaderDark = Color.FromArgb(35, 35, 35),
                WindowIcon = Color.WhiteSmoke,
                WindowIconHover = Color.FromArgb(64, 160, 160, 160),
                WindowIconPressed = Color.FromArgb(96, 90, 90, 90),
                WindowIconCloseHover = Color.FromArgb(220, 20, 60),
                WindowIconClosePressed = Color.FromArgb(139, 0, 0),
                LogoTargetColor = Color.FromArgb(201, 24, 24)
            },
            ListView = new ListViewTheme
            {
                ScrollBar = Color.FromArgb(140, 140, 140),
                ScrollButton = Color.FromArgb(192, 192, 192)
            },
            MenuStrip = new MenuStripTheme
            {
                ItemSelectedColor = Color.FromArgb(90, 90, 90),
                AccentColor = Color.FromArgb(255, 0, 0), // Red
                AccentLightColor = Color.WhiteSmoke
            },
            PowerSlot = new PowerSlotTheme
            {
                Border = Color.FromArgb(150, 38, 56),
                GradientTop = Color.FromArgb(205, 205, 212),
                GradientBottom = Color.FromArgb(90, 90, 98),
                OpenBorder = Color.FromArgb(244, 96, 110),
                EmptyFill = Color.FromArgb(58, 58, 64),
                DisabledFill = Color.FromArgb(36, 36, 40),
                ForeColor = Color.FromArgb(245, 245, 248)
            },
            ScrollPanel = new ScrollPanelTheme
            {
                Track = Color.FromArgb(140, 140, 140),
                Bar = Color.FromArgb(192, 192, 192),
                Hover = Color.FromArgb(220, 220, 220)
            }
        };
        themes.Add(rogue.Name, rogue);
        #endregion

        #region Vigilante Theme
        var vigilante = new ApplicationTheme
        {
            Name = "Vigilante",
            Button = new ButtonTheme
            {
                GradientTop = Color.FromArgb(180, 120, 60),
                GradientBottom = Color.FromArgb(90, 60, 30),
                HoverGradientTop = Color.FromArgb(210, 145, 85),
                HoverGradientBottom = Color.FromArgb(110, 75, 40),
                PressedGradientTop = Color.FromArgb(90, 60, 30),
                PressedGradientBottom = Color.FromArgb(180, 120, 60),
                Border = Color.FromArgb(100, 65, 30),
                ForeColor = Color.WhiteSmoke,
                TextOutlineColor = Color.Black,
                ToggledGradientTop = Color.FromArgb(180, 120, 60),
                ToggledGradientBottom = Color.FromArgb(90, 60, 30),
                ToggledBorderColor = Color.FromArgb(255, 192, 0),
                ToggledTextColor = Color.WhiteSmoke,
                ToggledTextOutlineColor = Color.Black,
            },
            DataView = new DataViewTheme
            {
                Background = Color.FromArgb(10, 8, 6),
                Card = Color.FromArgb(22, 18, 14),
                Border = Color.FromArgb(58, 44, 32),
                Accent = Color.FromArgb(220, 130, 40),

                // Header tabs (amber/bronze)
                HeaderTop = Color.FromArgb(64, 44, 18),
                HeaderBottom = Color.FromArgb(94, 68, 28),
                TabActiveTop = Color.FromArgb(200, 120, 50),
                TabActiveBottom = Color.FromArgb(140, 80, 32),
                TabInactiveTop = Color.FromArgb(34, 28, 24),
                TabInactiveBottom = Color.FromArgb(26, 20, 16),
                TabBorder = Color.FromArgb(14, 10, 8),
                Text = Color.FromArgb(235, 235, 240),
                Muted = Color.FromArgb(185, 190, 200),

                // Controls
                Chip = Color.FromArgb(44, 34, 26),
                ChipActive = Color.FromArgb(96, 70, 40),
                Rail = Color.FromArgb(36, 28, 22),
                RailFill = Color.FromArgb(180, 120, 60),
                Thumb = Color.FromArgb(240, 232, 220),
                ThumbBorder = Color.FromArgb(36, 28, 22),

                // Grid
                GridHeaderTop = Color.FromArgb(40, 34, 26),
                GridHeaderBottom = Color.FromArgb(30, 26, 20),
                GridHeaderBorder = Color.FromArgb(18, 14, 10),
                GridRowEven = Color.FromArgb(22, 18, 14),
                GridRowOdd = Color.FromArgb(18, 14, 12),
                GridRowLine = Color.FromArgb(34, 26, 20),
                GridBandLow = Color.FromArgb(96, 212, 120),
                GridBandHigh = Color.FromArgb(230, 86, 86),
                GridNeutral = Color.FromArgb(185, 190, 200)
            },
            DropDownList = new DropDownListTheme
            {
                GradientTop = Color.FromArgb(180, 120, 60),
                GradientBottom = Color.FromArgb(90, 60, 30),
                HoverGradientTop = Color.FromArgb(210, 145, 85),
                HoverGradientBottom = Color.FromArgb(110, 75, 40),
                Border = Color.FromArgb(100, 65, 30),
                HoverBorder = Color.Gold,
                DropDownBackColor = Color.FromArgb(40, 25, 10),
                DropDownSelectionBackColor = Color.FromArgb(130, 90, 45),
                DropDownSelectionForeColor = Color.White,
                LockColor = Color.FromArgb(170, 130, 90),
                ForeColor = Color.WhiteSmoke,
                Arrow = Color.White,
                HoverArrow = Color.Gold,
                FocusBorder = Color.Gold
            },
            Header = new HeaderTheme
            {
                HeaderLight = Color.FromArgb(99, 64, 42),
                HeaderMid = Color.FromArgb(70, 39, 9),
                HeaderDark = Color.FromArgb(57, 33, 6),
                WindowIcon = Color.WhiteSmoke,
                WindowIconHover = Color.FromArgb(64, 210, 145, 85),
                WindowIconPressed = Color.FromArgb(96, 110, 75, 40),
                WindowIconCloseHover = Color.FromArgb(231, 76, 60),
                WindowIconClosePressed = Color.FromArgb(192, 57, 43),
                LogoTargetColor = Color.FromArgb(205, 127, 50)
            },
            ListView = new ListViewTheme
            {
                ScrollBar = Color.FromArgb(160, 100, 40),
                ScrollButton = Color.FromArgb(205, 127, 50)
            },
            MenuStrip = new MenuStripTheme
            {
                ItemSelectedColor = Color.FromArgb(110, 75, 40),
                AccentColor = Color.Gold,
                AccentLightColor = Color.WhiteSmoke
            },
            PowerSlot = new PowerSlotTheme
            {
                Border = Color.FromArgb(128, 82, 28),
                GradientTop = Color.FromArgb(204, 143, 76),
                GradientBottom = Color.FromArgb(87, 51, 24),
                OpenBorder = Color.FromArgb(255, 204, 124),
                EmptyFill = Color.FromArgb(72, 50, 30),
                DisabledFill = Color.FromArgb(48, 32, 20),
                ForeColor = Color.FromArgb(248, 239, 229)
            },
            ScrollPanel = new ScrollPanelTheme
            {
                Track = Color.FromArgb(160, 100, 40),
                Bar = Color.FromArgb(205, 127, 50),
                Hover = Color.FromArgb(220, 150, 60)
            }
        };
        themes.Add(vigilante.Name, vigilante);
        #endregion

        foreach (var themeName in themes.Keys.ToArray())
        {
            ApplyBuiltInCoveragePalette(themes[themeName]);
            themes[themeName] = NormalizeTheme(themes[themeName]);
        }

        return themes;
    }

    private static void ApplyBuiltInCoveragePalette(ApplicationTheme theme)
    {
        // Alignment artwork inspires the chrome; these colors never depend on
        // the alignment of the character currently being edited.
        var (canvasHex, panelHex, raisedHex, accentHex, secondaryHex, selectionHex) = theme.Name switch
        {
            "Hero" => ("#030A14", "#081829", "#102A46", "#1E6CA8", "#DCE7F2", "#E6B94A"),
            "Villain" => ("#100506", "#1D090B", "#321014", "#CE3322", "#FF6A2A", "#F2C14E"),
            "Vigilante" => ("#07101B", "#0D2035", "#153551", "#246AA3", "#E4B72C", "#FFD95C"),
            "Rogue" => ("#090A0B", "#15181B", "#252A2E", "#49545D", "#C33B45", "#E56870"),
            "Resistance" => ("#020B0D", "#07191D", "#0D2A30", "#00B6CC", "#48E6F0", "#F1B84B"),
            "Loyalist" => ("#0E0A02", "#1D1606", "#33270A", "#C79A13", "#F5D44D", "#EAFDFF"),
            _ => throw new InvalidOperationException($"Unknown built-in theme '{theme.Name}'.")
        };
        var canvas = ColorTranslator.FromHtml(canvasHex);
        var panel = ColorTranslator.FromHtml(panelHex);
        var raised = ColorTranslator.FromHtml(raisedHex);
        var accent = ColorTranslator.FromHtml(accentHex);
        var secondary = ColorTranslator.FromHtml(secondaryHex);
        var selection = ColorTranslator.FromHtml(selectionHex);

        var settings = theme.Settings ?? new SettingsTheme();
        settings.Page = canvas;
        settings.Card = panel;
        settings.CardRaised = raised;
        settings.Input = Blend(canvas, Color.Black, 0.14f);
        settings.Navigation = panel;
        settings.NavigationSelectedTop = raised;
        settings.NavigationSelectedBottom = panel;
        settings.Border = Blend(panel, accent, 0.30f);
        settings.Focus = selection;
        settings.Accent = accent;
        settings.AccentStrong = Blend(accent, Color.White, 0.15f);
        settings.Text = Color.FromArgb(240, 246, 250);
        settings.MutedText = Blend(secondary, settings.Text, 0.20f);
        settings.DisabledText = Blend(settings.MutedText, canvas, 0.35f);
        settings.Success = Color.FromArgb(79, 194, 122);
        settings.Warning = Color.FromArgb(241, 184, 75);
        settings.Error = Color.FromArgb(239, 90, 103);
        theme.Settings = settings;

        theme.Button.ToggledBorderColor = selection;
        theme.DropDownList.HoverBorder = selection;
        theme.DropDownList.FocusBorder = selection;
        theme.DropDownList.HoverArrow = selection;
        theme.MenuStrip.Background = canvas;
        theme.MenuStrip.DropDownBackground = panel;
        theme.MenuStrip.AccentColor = selection;
        theme.MenuStrip.AccentLightColor = settings.Text;
        theme.DataView.TabStripBackground = Blend(theme.DataView.Background, panel, 0.38f);
        theme.Footer = new FooterTheme
        {
            Background = canvas,
            SummaryText = settings.Text,
            BuildFileText = settings.MutedText,
            TotalSlotsText = settings.Text,
            SlotsLeftText = Color.FromArgb(115, 255, 110),
            SlotsOverLimitText = Color.FromArgb(255, 120, 120)
        };

        theme.ListView.Enabled = settings.Text;
        theme.ListView.Selected = selection;
        theme.ListView.Disabled = settings.DisabledText;
        theme.ListView.SelectedDisabled = Blend(selection, settings.DisabledText, 0.45f);
        theme.ListView.Invalid = settings.Error;
        theme.ListView.Heading = settings.MutedText;

        theme.PowerSlot.EmptySocketRim = Blend(accent, panel, 0.48f);
        theme.PowerSlot.EmptySocketFillTop = Blend(accent, panel, 0.65f);
        theme.PowerSlot.EmptySocketFillBottom = Blend(panel, Color.Black, 0.55f);
        theme.PowerSlot.EmptySocketHighlight = Blend(accent, Color.White, 0.30f);
    }
}
