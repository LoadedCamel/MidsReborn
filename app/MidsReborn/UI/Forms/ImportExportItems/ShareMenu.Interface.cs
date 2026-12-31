using System.Text;
using Microsoft.Web.WebView2.WinForms;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Utils;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Design.Extensions;
using Mids_Reborn.UI.Forms.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms.ImportExportItems;

public partial class ShareMenu
{
    private readonly Dictionary<string, MidsSettingsButton> _navigation = new();
    private readonly Dictionary<string, Control> _pages = new();
    private readonly Dictionary<string, Panel> _swatches = new();
    private Panel _pageHost = null!;
    private Label _status = null!;
    private Label _chunkText = null!;
    private WebView2 _forumWebView = null!;
    private Label _forumLoading = null!;
    private string _forumOutput = string.Empty;
    private PictureBox _infographicPreview = null!;
    private MidsDropDownList _format = null!;
    private MidsDropDownList _theme = null!;
    private MidsDropDownList _themeFilter = null!;
    private CheckBox _includeAccolades = null!;
    private CheckBox _includeIncarnates = null!;
    private CheckBox _includeBreakdown = null!;
    private CheckBox _alternateInfographic = null!;
    private CheckBox _darkForumTheme = null!;
    private bool _settingForumControls;
    private string _activePage = "Datachunk";

    private SettingsTheme Palette => (ThemeManager.CurrentTheme?.Settings ?? ThemeManager.DesignTime.Settings)!;

    private void BuildInterface()
    {
        Font = new Font("Segoe UI", 9.5f);
        SuspendLayout();

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            Margin = Padding.Empty, Padding = Padding.Empty
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
        Controls.Add(root);

        var header = new Panel { Dock = DockStyle.Fill, Tag = "navigation", Padding = new Padding(22, 8, 18, 6) };
        var heading = Label("Export & Share Build", 17, true);
        heading.Dock = DockStyle.Top;
        heading.Height = 31;
        var subtitle = Label("Copy or save a datachunk, formatted forum post, or infographic. No online service required.", 9, false, true);
        subtitle.Dock = DockStyle.Top;
        subtitle.Height = 25;
        header.Controls.Add(subtitle);
        header.Controls.Add(heading);
        root.Controls.Add(header, 0, 0);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 204));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.Controls.Add(body, 0, 1);

        var rail = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            Padding = new Padding(12, 14, 12, 0), Margin = Padding.Empty, Tag = "navigation"
        };
        body.Controls.Add(rail, 0, 0);
        _pageHost = new Panel { Dock = DockStyle.Fill, Tag = "page", Padding = Padding.Empty };
        body.Controls.Add(_pageHost, 1, 0);

        var section = Label("EXPORT FORMATS", 8, true, true);
        section.Width = 180;
        section.Height = 26;
        section.Margin = new Padding(0, 0, 0, 7);
        rail.Controls.Add(section);

        foreach (var name in new[] { "Datachunk", "Forum post", "Infographic" })
        {
            var button = ActionButton(name, () => SelectPage(name), MidsSettingsButtonRole.Navigation);
            button.Width = 180;
            button.Height = 42;
            button.Margin = new Padding(0, 0, 0, 5);
            button.Padding = new Padding(16, 0, 8, 0);
            button.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            button.TextAlign = ContentAlignment.MiddleLeft;
            button.AccessibleName = name + " export";
            rail.Controls.Add(button);
            _navigation.Add(name, button);
        }

        BuildDatachunkPage();
        BuildForumPage();
        BuildInfographicPage();

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
            Padding = new Padding(17, 8, 17, 8), Margin = Padding.Empty, Tag = "navigation"
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        _status = Label("Ready to share offline.", 9, false, true);
        _status.Dock = DockStyle.Fill;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        footer.Controls.Add(_status, 0, 0);
        var close = ActionButton("Close", Close);
        close.Dock = DockStyle.Fill;
        footer.Controls.Add(close, 1, 0);
        root.Controls.Add(footer, 0, 2);

        ThemeManager.ThemeChanged += OnThemeChanged;
        FormClosed += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            _infographicPreview.Image?.Dispose();
            _forumWebView.Dispose();
        };
        HandleCreated += (_, _) => ApplyWindowChrome();
        ApplyTheme();
        SelectPage("Datachunk");
        ResumeLayout(true);
    }

    private TableLayoutPanel Page(string name, string description)
    {
        var page = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
            Padding = new Padding(18, 14, 18, 14), Margin = Padding.Empty, Visible = false, Tag = "page"
        };
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
        page.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var title = Label(name, 13, true);
        title.Dock = DockStyle.Fill;
        page.Controls.Add(title, 0, 0);
        var help = Label(description, 9, false, true);
        help.Dock = DockStyle.Fill;
        page.Controls.Add(help, 0, 1);
        _pages.Add(name, page);
        _pageHost.Controls.Add(page);
        return page;
    }

    private void BuildDatachunkPage()
    {
        var page = Page("Datachunk", "Copy a text-based build or save it as a .txt attachment. For a normal build file, use File > Save As.");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            Padding = new Padding(12), Margin = Padding.Empty, Tag = "card"
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        _chunkText = PreviewLabel();
        layout.Controls.Add(PreviewHost(_chunkText), 0, 0);
        layout.Controls.Add(Actions(
            ActionButton("Copy datachunk", () => RunExport(() =>
            {
                Clipboard.SetText(_chunkText.Text);
                SetStatus("Datachunk copied to clipboard.");
            }), MidsSettingsButtonRole.Primary),
            ActionButton("Save as text…", SaveDatachunk)), 0, 1);
        page.Controls.Add(layout, 0, 2);
    }

    private void BuildForumPage()
    {
        var page = Page("Forum post", "Format a readable build post. The rendered preview approximates its appearance on a forum; forum styles may differ.");
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.Controls.Add(split, 0, 2);

        var options = new MidsVScrollPanel { Dock = DockStyle.Fill, Tag = "card", Margin = new Padding(0, 0, 9, 0) };
        var stack = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, Padding = new Padding(12), Margin = Padding.Empty
        };
        options.ContentPanel.Controls.Add(stack);
        split.Controls.Add(options, 0, 0);

        void Add(Control control)
        {
            control.Width = 265;
            control.Margin = new Padding(0, 0, 0, 8);
            stack.Controls.Add(control);
        }

        Add(Label("Format", 9, true));
        _format = DropDown();
        Add(_format);
        Add(Label("Color theme", 9, true));
        _themeFilter = DropDown();
        _themeFilter.Items.AddRange(["All themes", "Light themes", "Dark themes"]);
        Add(_themeFilter);
        _theme = DropDown();
        Add(_theme);

        var themeActions = Actions(
            ActionButton("Add…", AddForumTheme),
            ActionButton("Remove", RemoveForumTheme),
            ActionButton("Reset", ResetForumThemes));
        themeActions.Width = 265;
        themeActions.Height = 40;
        foreach (Control button in themeActions.Controls)
        {
            button.Width = 78;
            button.Margin = new Padding(0, 0, 6, 0);
        }
        Add(themeActions);

        var colors = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, Width = 265, Height = 66 };
        colors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        colors.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        colors.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        colors.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        foreach (var (name, index) in new[] { ("Title", 0), ("Headings", 1), ("Levels", 2), ("Slots", 3) })
        {
            var swatch = new Panel
            {
                Width = 28, Height = 21, Cursor = Cursors.Hand, Tag = "swatch",
                Margin = new Padding(0, 3, 7, 0)
            };
            var row = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false, Margin = Padding.Empty
            };
            row.Controls.Add(swatch);
            var caption = Label(name, 9);
            caption.Width = 82;
            caption.Height = 27;
            caption.Margin = Padding.Empty;
            row.Controls.Add(caption);
            colors.Controls.Add(row, index % 2, index / 2);
            _swatches.Add(name, swatch);
            swatch.Click += (_, _) => ChangeForumColor(name);
        }
        Add(colors);

        _darkForumTheme = Check("Dark forum theme");
        Add(_darkForumTheme);
        _includeAccolades = Check("Include accolades");
        Add(_includeAccolades);
        _includeIncarnates = Check("Include incarnates");
        Add(_includeIncarnates);
        _includeBreakdown = Check("Include bonus breakdown");
        Add(_includeBreakdown);

        var preview = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(12), Tag = "card" };
        preview.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        preview.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        var previewHost = new Panel { Dock = DockStyle.Fill, Tag = "input" };
        _forumWebView = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(16, 25, 35) };
        _forumLoading = Label("Open Forum post to render a preview.", 10, false, true);
        _forumLoading.Dock = DockStyle.Fill;
        _forumLoading.TextAlign = ContentAlignment.MiddleCenter;
        previewHost.Controls.Add(_forumWebView);
        previewHost.Controls.Add(_forumLoading);
        _forumLoading.BringToFront();
        preview.Controls.Add(previewHost, 0, 0);
        preview.Controls.Add(Actions(
            ActionButton("Refresh preview", RefreshForumPreview),
            ActionButton("Copy forum post", CopyForumPost, MidsSettingsButtonRole.Primary)), 0, 1);
        split.Controls.Add(preview, 1, 0);
        InitializeForumControls();
    }

    private void BuildInfographicPage()
    {
        var page = Page("Infographic", "Generate a 650 × 400 build preview locally; copy it or save a PNG to attach to a message.");
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2,
            Padding = new Padding(12), Margin = Padding.Empty, Tag = "card"
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        _infographicPreview = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
        layout.Controls.Add(_infographicPreview, 0, 0);
        _alternateInfographic = Check("Alternate background");
        _alternateInfographic.Checked = _share.InfoGraphic.UseAltImage;
        _alternateInfographic.CheckedChanged += (_, _) =>
        {
            _share.InfoGraphic.UseAltImage = _alternateInfographic.Checked;
            if (_activePage == "Infographic") RefreshInfographic();
        };
        var actions = Actions(
            _alternateInfographic,
            ActionButton("Copy image", CopyInfographic, MidsSettingsButtonRole.Primary),
            ActionButton("Save PNG…", SaveInfographic));
        layout.Controls.Add(actions, 0, 1);
        page.Controls.Add(layout, 0, 2);
    }

    private void SelectPage(string name)
    {
        _activePage = name;
        foreach (var (pageName, page) in _pages) page.Visible = pageName == name;
        foreach (var (pageName, button) in _navigation)
        {
            button.Tag = pageName == name ? "nav-selected" : null;
            button.Invalidate();
        }
        _share.LastPageIndex = Array.IndexOf(new[] { "Datachunk", "Forum post", "Infographic" }, name);
        if (name == "Datachunk" && _chunkText.Text.Length == 0)
            RunExport(() => _chunkText.Text = _buildManager.GetDataChunk());
        if (name == "Forum post")
        {
            StartForumWebView();
            if (_forumOutput.Length == 0) RefreshForumPreview();
        }
        if (name == "Infographic" && _infographicPreview.Image == null) RefreshInfographic();
    }

    private void InitializeForumControls()
    {
        var config = _share.ForumFormat;
        if (config.ColorThemes.Count == 0) config.ResetThemes();
        if (config.FormatCodes.Count == 0) config.ResetCodes();

        _settingForumControls = true;
        _format.DisplayMember = nameof(FormatCode.Name);
        foreach (var code in config.FormatCodes) _format.Items.Add(code);
        _format.SelectedItem = config.FormatCodes.FirstOrDefault(code => code.Name == config.SelectedFormatCode?.Name)
            ?? config.FormatCodes.First();
        config.SelectedFormatCode = (FormatCode)_format.SelectedItem!;
        _themeFilter.SelectedIndex = config.Filter switch { ThemeFilter.Light => 1, ThemeFilter.Dark => 2, _ => 0 };
        _includeAccolades.Checked = config.InclAccolades;
        _includeIncarnates.Checked = config.InclIncarnates;
        _includeBreakdown.Checked = config.InclBonusBreakdown;
        RefreshForumThemes();
        _settingForumControls = false;

        _format.SelectedIndexChanged += (_, _) =>
        {
            if (_settingForumControls) return;
            config.SelectedFormatCode = _format.SelectedItem as FormatCode;
            InvalidateForumPreview();
        };
        _themeFilter.SelectedIndexChanged += (_, _) =>
        {
            if (_settingForumControls) return;
            config.Filter = _themeFilter.SelectedIndex switch { 1 => ThemeFilter.Light, 2 => ThemeFilter.Dark, _ => ThemeFilter.Any };
            RefreshForumThemes();
            InvalidateForumPreview();
        };
        _theme.SelectedIndexChanged += (_, _) =>
        {
            if (_settingForumControls) return;
            config.SelectedTheme = _theme.SelectedItem as ColorTheme;
            UpdateForumSwatches();
            InvalidateForumPreview();
        };
        _darkForumTheme.CheckedChanged += (_, _) =>
        {
            if (_settingForumControls || config.SelectedTheme is null) return;
            config.SelectedTheme.DarkTheme = _darkForumTheme.Checked;
            InvalidateForumPreview();
        };
        _includeAccolades.CheckedChanged += (_, _) => { config.InclAccolades = _includeAccolades.Checked; InvalidateForumPreview(); };
        _includeIncarnates.CheckedChanged += (_, _) => { config.InclIncarnates = _includeIncarnates.Checked; InvalidateForumPreview(); };
        _includeBreakdown.CheckedChanged += (_, _) => { config.InclBonusBreakdown = _includeBreakdown.Checked; InvalidateForumPreview(); };
    }

    private void RefreshForumThemes()
    {
        var config = _share.ForumFormat;
        var selectedName = config.SelectedTheme?.Name;
        _settingForumControls = true;
        _theme.Items.Clear();
        _theme.DisplayMember = nameof(ColorTheme.Name);
        foreach (var theme in config.ColorThemes.Where(theme => theme != null &&
                     (config.Filter == ThemeFilter.Any || theme.DarkTheme == (config.Filter == ThemeFilter.Dark))))
            _theme.Items.Add(theme!);
        if (_theme.Items.Count == 0)
        {
            config.Filter = ThemeFilter.Any;
            _themeFilter.SelectedIndex = 0;
            foreach (var theme in config.ColorThemes) if (theme != null) _theme.Items.Add(theme);
        }
        _theme.SelectedItem = _theme.Items.Cast<ColorTheme>().FirstOrDefault(theme => theme.Name == selectedName)
            ?? _theme.Items.Cast<ColorTheme>().FirstOrDefault();
        config.SelectedTheme = _theme.SelectedItem as ColorTheme;
        _settingForumControls = false;
        UpdateForumSwatches();
    }

    private void UpdateForumSwatches()
    {
        var theme = _share.ForumFormat.SelectedTheme;
        if (theme == null) return;
        _swatches["Title"].BackColor = theme.Title;
        _swatches["Headings"].BackColor = theme.Headings;
        _swatches["Levels"].BackColor = theme.Levels;
        _swatches["Slots"].BackColor = theme.Slots;
        _settingForumControls = true;
        _darkForumTheme.Checked = theme.DarkTheme;
        _settingForumControls = false;
    }

    private void ChangeForumColor(string name)
    {
        var theme = _share.ForumFormat.SelectedTheme;
        if (theme == null) return;
        using var picker = new ColorDialogExt(this, name + " color") { Color = _swatches[name].BackColor };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        switch (name)
        {
            case "Title": theme.Title = picker.Color; break;
            case "Headings": theme.Headings = picker.Color; break;
            case "Levels": theme.Levels = picker.Color; break;
            case "Slots": theme.Slots = picker.Color; break;
        }
        UpdateForumSwatches();
        InvalidateForumPreview();
    }

    private void AddForumTheme()
    {
        using var creator = new ThemeCreator();
        if (creator.ShowDialog(this) != DialogResult.Continue || creator.CreatedTheme is null) return;
        _share.ForumFormat.AddTheme(creator.CreatedTheme);
        _share.ForumFormat.SelectedTheme = creator.CreatedTheme;
        RefreshForumThemes();
        InvalidateForumPreview();
    }

    private void RemoveForumTheme()
    {
        var selected = _share.ForumFormat.SelectedTheme;
        if (selected == null || _share.ForumFormat.ColorThemes.Count <= 1) return;
        _share.ForumFormat.ColorThemes.Remove(selected);
        RefreshForumThemes();
        InvalidateForumPreview();
    }

    private void ResetForumThemes()
    {
        _share.ForumFormat.ResetThemes();
        RefreshForumThemes();
        InvalidateForumPreview();
    }

    private void InvalidateForumPreview()
    {
        _forumOutput = string.Empty;
        if (_activePage == "Forum post") RefreshForumPreview();
    }

    private void RefreshForumPreview() => RunExport(() =>
    {
        var config = _share.ForumFormat;
        _forumOutput = ExportData(config.InclAccolades, config.InclIncarnates, config.InclBonusBreakdown);
        var plainText = config.SelectedFormatCode?.Type == ExportFormatType.None;
        var visualSource = plainText
            ? _forumOutput
            : ExportData(config.InclAccolades, config.InclIncarnates, config.InclBonusBreakdown,
                ExportFormatType.BbCode);
        ShowForumPreview(ForumPostPreview.Render(visualSource, config.SelectedTheme!, plainText));
        SetStatus("Rendering forum post preview…");
    });

    private void CopyForumPost() => RunExport(() =>
    {
        if (_forumOutput.Length == 0) RefreshForumPreview();
        if (_forumOutput.Length == 0) return;
        Clipboard.SetText(_forumOutput);
        SetStatus("Forum post copied to clipboard.");
    });

    private void SaveDatachunk() => RunExport(() =>
    {
        if (_chunkText.Text.Length == 0) _chunkText.Text = _buildManager.GetDataChunk();
        using var dialog = new SaveFileDialog
        {
            Title = "Save datachunk as text", Filter = "Text file (*.txt)|*.txt",
            DefaultExt = "txt", AddExtension = true, FileName = "Mids Build Datachunk.txt"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllText(dialog.FileName, _chunkText.Text, new UTF8Encoding(false));
        SetStatus("Datachunk text saved. Recipients can import it from the Import Datachunk window.");
    });

    private void RefreshInfographic() => RunExport(() =>
    {
        using var stream = new MemoryStream(InfoGraphic.Generate(_alternateInfographic.Checked));
        using var source = Image.FromStream(stream);
        var replacement = new Bitmap(source);
        var previous = _infographicPreview.Image;
        _infographicPreview.Image = replacement;
        previous?.Dispose();
        SetStatus("Infographic preview updated.");
    });

    private void CopyInfographic() => RunExport(() =>
    {
        if (_infographicPreview.Image == null) RefreshInfographic();
        if (_infographicPreview.Image == null) return;
        Clipboard.SetImage(_infographicPreview.Image);
        SetStatus("Infographic copied to clipboard.");
    });

    private void SaveInfographic() => RunExport(() =>
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Save build infographic", Filter = "PNG image (*.png)|*.png",
            DefaultExt = "png", AddExtension = true, FileName = "Mids Build Infographic.png"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllBytes(dialog.FileName, InfoGraphic.Generate(_alternateInfographic.Checked));
        SetStatus("Infographic PNG saved.");
    });

    private void RunExport(Action action)
    {
        try { action(); }
        catch (Exception error) { SetStatus("Export failed: " + error.Message, true); }
    }

    private void SetStatus(string message, bool error = false)
    {
        _status.Text = message;
        _status.ForeColor = error ? Palette.Error : Palette.MutedText;
    }

    private static MidsSettingsButton ActionButton(string text, Action action, MidsSettingsButtonRole role = MidsSettingsButtonRole.Secondary)
    {
        var button = new MidsSettingsButton { Text = text, Role = role, AccessibleName = text };
        button.Click += (_, _) => action();
        return button;
    }

    private static FlowLayoutPanel Actions(params Control[] controls)
    {
        var row = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, Padding = new Padding(0, 3, 0, 0), Margin = Padding.Empty
        };
        foreach (var control in controls)
        {
            control.Height = 34;
            control.Margin = new Padding(0, 0, 9, 0);
            if (control is Button) control.Width = Math.Max(92, control.GetPreferredSize(Size.Empty).Width);
            row.Controls.Add(control);
        }
        return row;
    }

    private static Label Label(string text, float size, bool bold = false, bool muted = false) => new()
    {
        Text = text, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft,
        Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
        Tag = muted ? "muted" : null
    };

    private static Label PreviewLabel() => new()
    {
        AutoSize = true,
        TextAlign = ContentAlignment.TopLeft,
        Font = new Font("Consolas", 9),
        Padding = new Padding(12),
        Tag = "input"
    };

    private static MidsVScrollPanel PreviewHost(Label content)
    {
        var host = new MidsVScrollPanel { Dock = DockStyle.Fill, Tag = "input", Margin = Padding.Empty };
        host.ContentPanel.Controls.Add(content);
        void FitContent(int width)
        {
            content.MaximumSize = new Size(Math.Max(80, width - 4), 0);
            host.RecalculateLayout();
        }
        host.AvailableClientWidthChanged += (_, width) => FitContent(width);
        content.SizeChanged += (_, _) => host.RecalculateLayout();
        return host;
    }

    private static MidsDropDownList DropDown() => new()
    {
        Height = 32, ItemHeight = 26
    };

    private static CheckBox Check(string text) => new()
    {
        Text = text, AutoSize = false, Width = 165, Height = 26, AccessibleName = text
    };

    private void OnThemeChanged()
    {
        if (IsDisposed) return;
        if (InvokeRequired) { BeginInvoke((Action)ApplyTheme); return; }
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        if (IsDisposed) return;
        ApplyThemeTo(this);
        ApplyWindowChrome();
        Invalidate(true);
    }

    private void ApplyThemeTo(Control root)
    {
        root.ForeColor = root.Tag as string == "muted" ? Palette.MutedText : Palette.Text;
        root.BackColor = (root.Tag as string) switch
        {
            "navigation" => Palette.Navigation,
            "card" => Palette.Card,
            "input" => Palette.Input,
            "page" => Palette.Page,
            "swatch" => root.BackColor,
            _ when root is TextBox or ComboBox => Palette.Input,
            _ => root.Parent?.BackColor ?? Palette.Page
        };
        foreach (Control child in root.Controls) ApplyThemeTo(child);
    }

    private void ApplyWindowChrome()
    {
        if (!IsHandleCreated) return;
        WinApi.SetDarkMode(Handle, true);
        WinApi.StylizeWindow(Handle, Palette.Accent, Palette.Navigation, Palette.Text);
    }
}
