using System.Runtime.InteropServices;
using FontAwesome.Sharp;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms.WindowMenuItems;

public partial class frmAbout : Form
{
    public frmAbout()
    {
        InitializeComponent();
        try
        {
            using var source = Image.FromFile(Path.Combine(AppContext.BaseDirectory, "Assets", "mids_resurgence.png"));
            aboutLogo.Image = new Bitmap(source); // Release the installed asset's file handle.
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or OutOfMemoryException)
        {
            logoFallback.Visible = true;
            logoFallback.BringToFront();
        }
        Load += (_, _) => { RefreshDetails(); ApplyTheme(); };
        ThemeManager.ThemeChanged += ApplyTheme;
        ApplyTheme();
    }

    private void RefreshDetails()
    {
        var releaseLabel = string.IsNullOrWhiteSpace(MidsContext.ReleaseLabel)
            ? string.Empty
            : $"  •  {MidsContext.ReleaseLabel}";
        versionLabel.Text = $"Version {MidsContext.DisplayVersionWithConfiguration}{releaseLabel}  •  " +
                            $"{(Environment.Is64BitProcess ? "64-bit" : "32-bit")}  •  .NET {Environment.Version.Major}";
        databaseName.Text = DatabaseAPI.DatabaseName;
        var database = DatabaseAPI.Database;
        databaseIssue.Text = $"Issue {database.Issue}" +
                             (database.PageVol > 0 ? $" {database.PageVolText} {database.PageVol}" : string.Empty);
        databaseDate.Text = database.Date == DateTime.MinValue
            ? "Database version prepared: unavailable"
            : $"Database version prepared: {database.Date:MM/dd/yyyy}";
    }

    internal string GetDetailsText()
    {
        RefreshDetails();
        return $"{MidsContext.AppName} {MidsContext.DisplayVersionWithConfiguration}\r\n" +
               $"Release channel: {MidsContext.ReleaseLabel}\r\n" +
               $"Technical version: {MidsContext.AssemblyVersion}\r\n" +
               $"File version: {MidsContext.AssemblyFileVersion}\r\n" +
               $"Architecture: {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}\r\n" +
               $"Runtime: {RuntimeInformation.FrameworkDescription}\r\n\r\n" +
               $"Database: {databaseName.Text}\r\nDatabase Issue: {databaseIssue.Text}\r\n" +
               $"Database Package: {DatabaseAPI.Database.Version}\r\n{databaseDate.Text}";
    }

    private void btnCopy_Click(object? sender, EventArgs e)
    {
        try { Clipboard.SetText(GetDetailsText()); }
        catch (ExternalException)
        {
            MessageBox.Show(this, "The clipboard is busy. Please try again.", "Copy details", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void ViewIdentity(object? sender, LinkLabelLinkClickedEventArgs e)
    {
        // The owner runs the normal transactional Settings workflow after this
        // modal closes. Identity is the first card on Settings' General page.
        DialogResult = DialogResult.Yes;
        Close();
    }

    private void ApplyTheme()
    {
        ThemeManager.ApplyToolColors(this);
        var theme = ThemeManager.CurrentTheme ?? ThemeManager.DesignTime;
        databaseCard.CardTopColor = databaseCard.CardColor = theme.DataView.Background;
        databaseDivider.BackColor = theme.Settings!.MutedText;
        descriptionLabel.ForeColor = databaseDate.ForeColor = identityNote.ForeColor = theme.Settings.MutedText;
        foreach (var link in projectLinks.Controls.Cast<Control>().SelectMany(panel => panel.Controls.OfType<LinkLabel>()).Append(identityLink))
        {
            link.LinkColor = link.VisitedLinkColor = ControlPaint.Light(theme.Button.GradientTop, 0.55f);
            link.ActiveLinkColor = theme.Header.WindowIcon;
        }
        foreach (var icon in projectLinks.Controls.Cast<Control>().SelectMany(panel => panel.Controls.OfType<IconPictureBox>()))
            icon.IconColor = theme.Header.WindowIcon;
        foreach (var separator in projectLinks.Controls.OfType<Panel>().Where(panel => panel.Name == "projectLinkDivider"))
            separator.BackColor = theme.DataView.HeaderBottom;
        supportMenu.Renderer = new Mids_Reborn.UI.Controls.MidsMenuStripRenderer(theme.MenuStrip);
    }
}
