using System.Diagnostics;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Forms.OptionsMenuItems;

namespace Mids_Reborn.UI.Forms;

public partial class MainWindow2
{
    private ToolStripMenuItem? _showPowerDetailPopupsMenuItem;

    private void InitializeMenuCommands()
    {
        tsFileSaveAs.ShortcutKeys = Keys.Control | Keys.Shift | Keys.S;
        tsFileSaveAs.ShowShortcutKeys = true;
        toolStripMenuItem7.ShortcutKeys = Keys.F1;
        toolStripMenuItem7.ShowShortcutKeys = true;
        toolStripMenuItem7.Click += (_, _) => SupportSites.OpenGuide(this);
        toolStripMenuItem8.Click += (_, _) => SupportSites.OpenGuide(this, "quick-start");
        toolStripMenuItem9.Click += (_, _) => SupportSites.Website();
        kofiIconMenuItem.Click += (_, _) => SupportSites.KoFi();
        patreonIconMenuItem.Click += (_, _) => SupportSites.Patreon();
        tsBuildRcv.Click += (_, _) =>
        {
            using var manager = new BuildBackupManagerForm();
            manager.ShowDialog(this);
        };
        var recent = new ToolStripMenuItem("Recent Builds") { Name = "tsRecentBuilds" };
        recent.DropDownOpening += (_, _) => PopulateRecentBuilds(recent);
        PopulateRecentBuilds(recent);
        FileToolStripMenuItem.DropDownItems.Insert(2, recent);
        FileToolStripMenuItem.DropDownItems.Add(new ToolStripMenuItem("Open Builds Folder", null,
            (_, _) => OpenBuildsFolder()) { Name = "tsOpenBuildsFolder" });
        FileToolStripMenuItem.DropDownItems.Add(new ToolStripSeparator());
        FileToolStripMenuItem.DropDownItems.Add(new ToolStripMenuItem("E&xit", null, tsFileQuit_Click) { Name = "tsFileExit" });

        var boosting = new ToolStripMenuItem("Set IO Boosting") { Name = "tsInventionBoosting",
            ToolTipText = "Eligible crafted IOs only; Attuned and alternate slotting are unchanged." };
        for (var boost = 0; boost <= 5; boost++)
        {
            var level = (Enums.eEnhRelative)((int)Enums.eEnhRelative.Even + boost);
            boosting.DropDownItems.Add(new ToolStripMenuItem(boost == 0 ? "Unboosted" : $"+{boost}", null,
                (_, _) => CompleteBulkEnhancementEdit(MidsContext.Character?.CurrentBuild.SetEnhRelativeLevels(level, inventions: true) == true))
                { Name = $"tsBoost{boost}" });
        }
        var enhancements = new ToolStripMenuItem("Enhancements") { Name = "tsEnhancements" };
        enhancements.DropDownItems.AddRange([SetAllIOsToDefault35ToolStripMenuItem, boosting,
            ToolStripMenuItem1, ToolStripMenuItem2]);
        CharacterToolStripMenuItem.DropDownItems.Insert(2, enhancements);
        SetAllIOsToDefault35ToolStripMenuItem.ToolTipText = "Fixed-level common and set IOs; does not change Crafted/Attuned variants.";
        enhancements.DropDownOpening += (_, _) =>
        {
            var counts = MidsContext.Character?.CurrentBuild.GetBulkEnhancementCounts() ?? default;
            SetAllIOsToDefault35ToolStripMenuItem.Enabled = counts.Levels > 0;
            boosting.Enabled = counts.Boosting > 0;
            ToolStripMenuItem1.Enabled = counts.Grades > 0;
            ToolStripMenuItem2.Enabled = counts.Relative > 0;
        };
        ToggleCheckModeToolStripMenuItem.Click += (_, _) => FloatBuildSalvageHud(!MidsContext.EnhCheckMode);
        WindowToolStripMenuItem.DropDownOpening += (_, _) => ToggleCheckModeToolStripMenuItem.Checked = MidsContext.EnhCheckMode;

        ViewToolStripMenuItem.DropDownItems.Insert(4, new ToolStripMenuItem("Advanced Totals", null,
            (_, _) => { FloatTotals(true); fTotals2?.BringToFront(); }) { Name = "tsAdvancedTotals" });
        ConfigureEnhancementDisplayMenuCommands();
        var viewSectionSeparatorIndex = ViewToolStripMenuItem.DropDownItems.IndexOf(ToolStripSeparator13);
        ViewToolStripMenuItem.DropDownItems.Insert(
            viewSectionSeparatorIndex >= 0 ? viewSectionSeparatorIndex : ViewToolStripMenuItem.DropDownItems.Count,
            toolStripMenuItem5);
        toolStripMenuItem5.DropDownOpening += (_, _) => SetDamageMenuCheckMarks();
        SetDamageMenuCheckMarks();
        _showPowerDetailPopupsMenuItem = new ToolStripMenuItem("Show Power Detail Popups")
        {
            Name = "tsShowPowerDetailPopups",
            CheckOnClick = true,
            ToolTipText = "Show power and enhancement details while hovering over power lists and the build grid."
        };
        _showPowerDetailPopupsMenuItem.Click += (_, _) => CommitPowerDetailPopupPreference(_showPowerDetailPopupsMenuItem.Checked);
        var popupPreferenceIndex = ViewToolStripMenuItem.DropDownItems.IndexOf(ToolStripSeparator13);
        ViewToolStripMenuItem.DropDownItems.Insert(
            popupPreferenceIndex >= 0 ? popupPreferenceIndex : ViewToolStripMenuItem.DropDownItems.Count,
            _showPowerDetailPopupsMenuItem);
        ViewToolStripMenuItem.DropDownOpening += (_, _) => SyncPowerDetailPopupPreferenceUi();
        SyncPowerDetailPopupPreferenceUi();
        ViewToolStripMenuItem.DropDownItems.Add(new ToolStripSeparator());
        ViewToolStripMenuItem.DropDownItems.Add(new ToolStripMenuItem("Reset Window Positions", null,
            (_, _) => ResetToolWindowPositions()) { Name = "tsResetWindowPositions" });

        HelpToolStripMenuItem.DropDownItems.Insert(2, new ToolStripMenuItem("Keyboard && Mouse Guide", null,
            (_, _) => SupportSites.OpenGuide(this, "controls")) { Name = "tsKeyboardGuide" });
        HelpToolStripMenuItem.DropDownItems.Insert(5, new ToolStripMenuItem("Report a Problem…", null,
            (_, _) => SupportSites.ReportProblem()) { Name = "tsReportProblem" });
        HelpToolStripMenuItem.DropDownItems.Insert(6, new ToolStripMenuItem("Copy Diagnostic Summary", null,
            (_, _) => CopyDiagnosticSummary()) { Name = "tsCopyDiagnostics" });
    }

    private void ConfigureEnhancementDisplayMenuCommands()
    {
        tsViewIOLevels.CheckOnClick = true;
        tsViewSOLevels.CheckOnClick = true;
        tsViewRelative.CheckOnClick = true;
        tsViewSlotLevels.CheckOnClick = true;
        tsViewRelativeAsSigns.CheckOnClick = true;

        tsViewIOLevels.ToolTipText = "Show the base level of invention enhancements.";
        tsViewSOLevels.ToolTipText = "Show the base level of Single Origin and Hamidon Origin enhancements.";
        tsViewRelative.ToolTipText =
            "Show only the relative +x/-x suffix. IO and SO/HO base-level visibility is controlled separately.";
        tsViewRelativeAsSigns.ToolTipText =
            "Render an enabled relative suffix as repeated signs, such as +++, instead of +3.";

        toolStripMenuItem4.DropDownOpening += (_, _) => SyncEnhancementDisplayMenuState();
        SyncEnhancementDisplayMenuState();
    }

    private void SyncEnhancementDisplayMenuState()
    {
        if (MidsContext.Config is not { } config)
        {
            return;
        }

        tsViewIOLevels.Checked = !config.I9.HideIOLevels;
        tsViewSOLevels.Checked = config.ShowSoLevels;
        tsViewRelative.Checked = config.ShowEnhRel;
        tsViewSlotLevels.Checked = config.ShowSlotLevels;
        tsViewRelativeAsSigns.Checked = config.ShowRelSymbols;
    }

    private void CommitPowerDetailPopupPreference(bool enabled)
    {
        if (MidsContext.Config is not { } config) return;

        var previous = config.DisableShowPopup;
        config.DisableShowPopup = !enabled;
        if (config.DisableShowPopup) HidePopup();
        PersistMenuPreference(() => config.DisableShowPopup = previous);
        SyncPowerDetailPopupPreferenceUi();
    }

    private void SyncPowerDetailPopupPreferenceUi()
    {
        if (MidsContext.Config is not { } config) return;

        var enabled = !config.DisableShowPopup;
        if (_showPowerDetailPopupsMenuItem is not null)
            _showPowerDetailPopupsMenuItem.Checked = enabled;
        popupEx.ToggleState = enabled
            ? MidsVectorButton.States.ToggledOn
            : MidsVectorButton.States.ToggledOff;
    }

    private void PopulateRecentBuilds(ToolStripMenuItem menu)
    {
        foreach (var item in menu.DropDownItems.Cast<ToolStripItem>().ToArray()) item.Dispose();
        menu.DropDownItems.Clear();
        foreach (var path in MidsContext.Config?.RecentBuilds ?? [])
        {
            var exists = File.Exists(path);
            var item = new ToolStripMenuItem(Path.GetFileName(path).Replace("&", "&&") + (exists ? "" : " (missing)"))
                { Enabled = exists, ToolTipText = path, Tag = path };
            item.Click += (_, _) => OpenRecentBuild(path);
            menu.DropDownItems.Add(item);
        }
        if (menu.DropDownItems.Count == 0)
            menu.DropDownItems.Add(new ToolStripMenuItem("No recent builds") { Enabled = false });
        else
        {
            menu.DropDownItems.Add(new ToolStripSeparator());
            menu.DropDownItems.Add(new ToolStripMenuItem("Clear Recent List", null, (_, _) =>
            {
                var previous = MidsContext.Config!.RecentBuilds.ToList();
                MidsContext.Config.RecentBuilds.Clear();
                PersistMenuPreference(() => MidsContext.Config.RecentBuilds = previous);
            }));
        }
    }

    private void OpenRecentBuild(string path)
    {
        if (!File.Exists(path))
        {
            MessageBox.Show(this, "This build is no longer at its recorded location. Use Open Build to locate it.", "Recent Build");
            return;
        }
        if (!ConfirmDiscardCurrentBuild("Current hero/villain data will be discarded, are you sure?")) return;
        FloatTop(false);
        try
        {
            if (Path.GetExtension(path).Equals(".mbd", StringComparison.OrdinalIgnoreCase)) LoadCharacterFile(path);
            else LoadLegacyOrGameFile(path);
        }
        finally { FloatTop(true); }
    }

    private void RememberSuccessfulBuild(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        var config = MidsContext.Config!;
        var previous = config.RecentBuilds.ToList();
        config.RememberBuild(path);
        // A preference-save failure does not undo a successfully saved or loaded build.
        PersistMenuPreference(() => config.RecentBuilds = previous);
    }

    private bool PersistMenuPreference(Action rollback, Action? persist = null)
    {
        try { (persist ?? MidsContext.Config!.SaveConfigChecked)(); return true; }
        catch (Exception ex)
        {
            rollback();
            MessageBox.Show(this, $"The preference could not be saved.\r\n{ex.Message}",
                "Settings Not Saved", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    private void CommitColumnLayout(int columns)
    {
        var config = MidsContext.Config!;
        var previousColumns = config.Columns;
        var previousStacking = config.ColumnStackingMode;
        SetColumns(columns);
        PersistMenuPreference(() => SetColumns(previousColumns, previousStacking));
        UpdateColumnLayoutMenuState(config.Columns);
    }

    private void OpenBuildsFolder()
    {
        try
        {
            var path = MidsContext.Config!.BuildsPath;
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        { MessageBox.Show(this, ex.Message, "Could Not Open Builds Folder", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    internal static string GetDiagnosticSummary()
    {
        var session = DatabaseSessionManager.Instance.Current;
        // Exclude file paths, build/character names, account names and logs.
        return $"Mids Reborn {MidsContext.DisplayVersionWithConfiguration}\r\n" +
               $"Technical version: {MidsContext.AssemblyVersion}\r\n" +
               $"File version: {MidsContext.AssemblyFileVersion}\r\n" +
               $"Release channel: {MidsContext.ReleaseLabel}\r\n" +
               $"Runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}\r\n" +
               $"OS: {System.Runtime.InteropServices.RuntimeInformation.OSDescription}\r\n" +
               $"Provider: {session.Provider}\r\nPackage version: {session.Version}\r\n" +
               $"Trust: {session.TrustKind}\r\nSchema: {session.Manifest.SchemaVersion}\r\n" +
               $"Runtime fingerprint: {session.RuntimeFingerprint}\r\n" +
               "No build contents, personal paths or logs are included. Nothing is uploaded automatically.";
    }

    private void CopyDiagnosticSummary()
    {
        try { Clipboard.SetText(GetDiagnosticSummary()); }
        catch (System.Runtime.InteropServices.ExternalException)
        { MessageBox.Show(this, "The clipboard is busy. Please try again.", "Copy Diagnostic Summary"); }
    }

    private void ResetToolWindowPositions()
    {
        MainModule.MidsController.SzFrmCompare = Rectangle.Empty;
        MainModule.MidsController.SzFrmData = Rectangle.Empty;
        MainModule.MidsController.SzFrmRecipe = Rectangle.Empty;
        MainModule.MidsController.SzFrmSets = Rectangle.Empty;
        MainModule.MidsController.SzFrmStats = Rectangle.Empty;
        MainModule.MidsController.SzFrmTotalsV2 = Rectangle.Empty;
        if (MidsContext.Config is { } config) config.MessageBoxLocation = null;
        var area = Screen.FromControl(this).WorkingArea;
        foreach (var form in Application.OpenForms.Cast<Form>().Where(form => form != this && form.Visible && !form.Modal).ToArray())
        {
            form.WindowState = FormWindowState.Normal;
            form.Location = new Point(area.Left + Math.Max(0, (area.Width - form.Width) / 2),
                area.Top + Math.Max(0, (area.Height - form.Height) / 2));
        }
    }

    private void CompleteBulkEnhancementEdit(bool changed)
    {
        if (changed) PowerModified(markModified: true);
    }
}
