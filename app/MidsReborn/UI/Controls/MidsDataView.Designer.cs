using Mids_Reborn.Core;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls
{
    partial class MidsDataView
    {
        /// <summary> 
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary> 
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (!DesignMode)
                {
                    ThemeManager.ThemeChanged -= ThemeManagerOnThemeChanged;
                }

                DisposeFlipBuffer();

                if (!_isDocked)
                {
                    try { Redock(); } catch { /* swallow on dispose */ }
                }

                components?.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Component Designer generated code

        /// <summary> 
        /// Required method for Designer support - do not modify 
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(MidsDataView));
            headerPanel = new Panel();
            LockButton = new FontAwesome.Sharp.IconButton();
            DockButton = new FontAwesome.Sharp.IconButton();
            titlePanel = new Panel();
            title = new Label();
            dvPages = new FormPages();
            infoView = new Page();
            powerStatsGrid = new Mids_Reborn.UI.Controls.Test.PowerStatsGrid();
            infoOutcomeDisplay = new Mids_Reborn.UI.Controls.Test.PowerOutcomeDisplay();
            sliderHost = new Panel();
            midsTrackBar1 = new MidsTrackBar();
            infoLDesc = new MidsRichTextView();
            infoDescDivider = new Panel();
            infoSDesc = new RichTextBox();
            effectView = new Page();
            effectsGrid = new Mids_Reborn.UI.Controls.Test.PowerEffectsGrid();
            totalView = new Page();
            totalViewScrollPanel = new MidsVScrollPanel();
            enhanceView = new Page();
            pnlEnhActive = new Panel();
            pnlEnhInactive = new Panel();
            enhDataList = new PairedListEx();
            enhanceSubtitlePanel = new Panel();
            subTitle = new Label();
            headerPanel.SuspendLayout();
            titlePanel.SuspendLayout();
            dvPages.SuspendLayout();
            infoView.SuspendLayout();
            sliderHost.SuspendLayout();
            effectView.SuspendLayout();
            totalView.SuspendLayout();
            totalViewScrollPanel.ContentPanel.SuspendLayout();
            totalViewScrollPanel.SuspendLayout();
            enhanceView.SuspendLayout();
            enhanceSubtitlePanel.SuspendLayout();
            SuspendLayout();
            // 
            // headerPanel
            // 
            headerPanel.BackColor = Color.Transparent;
            headerPanel.Controls.Add(LockButton);
            headerPanel.Controls.Add(DockButton);
            headerPanel.Dock = DockStyle.Top;
            headerPanel.Location = new Point(0, 0);
            headerPanel.Name = "headerPanel";
            headerPanel.Size = new Size(400, 26);
            headerPanel.TabIndex = 0;
            headerPanel.Paint += HeaderPanel_Paint;
            headerPanel.MouseDown += HeaderPanel_MouseDown;
            headerPanel.MouseLeave += HeaderPanel_MouseLeave;
            headerPanel.MouseMove += HeaderPanel_MouseMove;
            // 
            // LockButton
            // 
            LockButton.Dock = DockStyle.Right;
            LockButton.FlatAppearance.BorderSize = 0;
            LockButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(55, 115, 220);
            LockButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(40, 40, 60);
            LockButton.FlatStyle = FlatStyle.Flat;
            LockButton.ForeColor = Color.LimeGreen;
            LockButton.IconChar = FontAwesome.Sharp.IconChar.LockOpen;
            LockButton.IconColor = Color.LimeGreen;
            LockButton.IconFont = FontAwesome.Sharp.IconFont.Auto;
            LockButton.IconSize = 24;
            LockButton.Location = new Point(342, 0);
            LockButton.Name = "LockButton";
            LockButton.Size = new Size(29, 26);
            LockButton.TabIndex = 3;
            LockButton.Tag = "KeepColors";
            LockButton.UseVisualStyleBackColor = true;
            // 
            // DockButton
            // 
            DockButton.Dock = DockStyle.Right;
            DockButton.FlatAppearance.BorderSize = 0;
            DockButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(55, 115, 220);
            DockButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(40, 40, 60);
            DockButton.FlatStyle = FlatStyle.Flat;
            DockButton.IconChar = FontAwesome.Sharp.IconChar.AnchorLock;
            DockButton.IconColor = Color.Silver;
            DockButton.IconFont = FontAwesome.Sharp.IconFont.Auto;
            DockButton.IconSize = 24;
            DockButton.Location = new Point(371, 0);
            DockButton.Name = "DockButton";
            DockButton.Size = new Size(29, 26);
            DockButton.TabIndex = 1;
            DockButton.Tag = "KeepColors";
            DockButton.UseVisualStyleBackColor = true;
            DockButton.Click += DockButton_Click;
            // 
            // titlePanel
            // 
            titlePanel.BackColor = Color.FromArgb(150, 0, 0, 0);
            titlePanel.Controls.Add(title);
            titlePanel.Dock = DockStyle.Top;
            titlePanel.ForeColor = Color.WhiteSmoke;
            titlePanel.Location = new Point(0, 26);
            titlePanel.Name = "titlePanel";
            titlePanel.Size = new Size(400, 32);
            titlePanel.TabIndex = 4;
            // 
            // title
            // 
            title.BackColor = Color.Transparent;
            title.Dock = DockStyle.Left;
            title.FlatStyle = FlatStyle.Flat;
            title.Font = new Font("Segoe UI", 11.25F, FontStyle.Bold | FontStyle.Underline, GraphicsUnit.Point, 0);
            title.Location = new Point(0, 0);
            title.Name = "title";
            title.Size = new Size(252, 32);
            title.TabIndex = 0;
            title.Text = "Title";
            title.TextAlign = ContentAlignment.MiddleLeft;
            // 
            // dvPages
            // 
            dvPages.BackColor = Color.Transparent;
            dvPages.Controls.Add(infoView);
            dvPages.Controls.Add(effectView);
            dvPages.Controls.Add(totalView);
            dvPages.Controls.Add(enhanceView);
            dvPages.Dock = DockStyle.Fill;
            dvPages.ForeColor = Color.WhiteSmoke;
            dvPages.Location = new Point(0, 58);
            dvPages.Name = "dvPages";
            dvPages.Pages.Add(infoView);
            dvPages.Pages.Add(effectView);
            dvPages.Pages.Add(totalView);
            dvPages.Pages.Add(enhanceView);
            dvPages.SelectedIndex = 0;
            dvPages.Size = new Size(400, 351);
            dvPages.TabIndex = 5;
            // 
            // infoView
            // 
            infoView.AccessibleRole = AccessibleRole.None;
            infoView.Anchor = AnchorStyles.None;
            infoView.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            infoView.BackColor = Color.Transparent;
            infoView.Controls.Add(powerStatsGrid);
            infoView.Controls.Add(infoOutcomeDisplay);
            infoView.Controls.Add(sliderHost);
            infoView.Controls.Add(infoLDesc);
            infoView.Controls.Add(infoDescDivider);
            infoView.Controls.Add(infoSDesc);
            infoView.Dock = DockStyle.Fill;
            infoView.ForeColor = Color.WhiteSmoke;
            infoView.Location = new Point(0, 0);
            infoView.Name = "infoView";
            infoView.Size = new Size(400, 351);
            infoView.TabIndex = 0;
            infoView.Title = "My First Page";
            // 
            // powerStatsGrid
            // 
            powerStatsGrid.BackColor = Color.FromArgb(1, 7, 15);
            powerStatsGrid.Dock = DockStyle.Fill;
            powerStatsGrid.Font = new Font("Segoe UI", 9.75F, FontStyle.Bold, GraphicsUnit.Point, 0);
            powerStatsGrid.GridPadding = 6;
            powerStatsGrid.Location = new Point(0, 143);
            powerStatsGrid.Name = "powerStatsGrid";
            powerStatsGrid.Size = new Size(400, 132);
            powerStatsGrid.TabIndex = 79;
            powerStatsGrid.TabStop = false;
            // 
            // infoOutcomeDisplay
            // 
            infoOutcomeDisplay.BackColor = Color.Transparent;
            infoOutcomeDisplay.Dock = DockStyle.Bottom;
            infoOutcomeDisplay.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point, 0);
            infoOutcomeDisplay.ForeColor = Color.WhiteSmoke;
            infoOutcomeDisplay.Location = new Point(0, 275);
            infoOutcomeDisplay.Name = "infoOutcomeDisplay";
            infoOutcomeDisplay.Size = new Size(400, 76);
            infoOutcomeDisplay.TabIndex = 78;
            // 
            // sliderHost
            // 
            sliderHost.Controls.Add(midsTrackBar1);
            sliderHost.Dock = DockStyle.Top;
            sliderHost.Location = new Point(0, 112);
            sliderHost.Name = "sliderHost";
            sliderHost.Size = new Size(400, 31);
            sliderHost.TabIndex = 82;
            sliderHost.Visible = false;
            // 
            // midsTrackBar1
            // 
            midsTrackBar1.BackColor = Color.Transparent;
            midsTrackBar1.Dock = DockStyle.Fill;
            midsTrackBar1.ForeColor = Color.WhiteSmoke;
            midsTrackBar1.Location = new Point(0, 0);
            midsTrackBar1.Name = "midsTrackBar1";
            midsTrackBar1.ShowValue = true;
            midsTrackBar1.Size = new Size(400, 31);
            midsTrackBar1.TabIndex = 81;
            midsTrackBar1.Text = "Targets:";
            midsTrackBar1.TextAlign = ContentAlignment.MiddleRight;
            midsTrackBar1.TextGap = 8;
            midsTrackBar1.TrackGap = 2;
            // 
            // infoLDesc
            // 
            infoLDesc.BackColor = Color.FromArgb(1, 7, 15);
            infoLDesc.BorderStyle = BorderStyle.None;
            infoLDesc.DetectUrls = false;
            infoLDesc.Dock = DockStyle.Top;
            infoLDesc.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point, 0);
            infoLDesc.ForeColor = Color.WhiteSmoke;
            infoLDesc.Location = new Point(0, 50);
            infoLDesc.Name = "infoLDesc";
            infoLDesc.Rtf = resources.GetString("infoLDesc.Rtf");
            infoLDesc.Size = new Size(400, 62);
            infoLDesc.TabIndex = 84;
            // 
            // infoDescDivider
            // 
            infoDescDivider.Dock = DockStyle.Top;
            infoDescDivider.Location = new Point(0, 44);
            infoDescDivider.Name = "infoDescDivider";
            infoDescDivider.Size = new Size(400, 6);
            infoDescDivider.TabIndex = 86;
            infoDescDivider.Paint += InfoDescDivider_Paint;
            // 
            // infoSDesc
            // 
            infoSDesc.BackColor = Color.FromArgb(1, 7, 15);
            infoSDesc.BorderStyle = BorderStyle.None;
            infoSDesc.Dock = DockStyle.Top;
            infoSDesc.Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold, GraphicsUnit.Point, 0);
            infoSDesc.ForeColor = Color.WhiteSmoke;
            infoSDesc.Location = new Point(0, 0);
            infoSDesc.Name = "infoSDesc";
            infoSDesc.ReadOnly = true;
            infoSDesc.ScrollBars = RichTextBoxScrollBars.None;
            infoSDesc.Size = new Size(400, 44);
            infoSDesc.TabIndex = 85;
            infoSDesc.Text = "";
            // 
            // effectView
            // 
            effectView.AccessibleRole = AccessibleRole.None;
            effectView.Anchor = AnchorStyles.None;
            effectView.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            effectView.BackColor = Color.Transparent;
            effectView.Controls.Add(effectsGrid);
            effectView.Dock = DockStyle.Fill;
            effectView.ForeColor = Color.WhiteSmoke;
            effectView.Location = new Point(0, 0);
            effectView.Name = "effectView";
            effectView.Size = new Size(400, 351);
            effectView.TabIndex = 1;
            effectView.Title = "My Page Title";
            // 
            // effectsGrid
            // 
            effectsGrid.Dock = DockStyle.Fill;
            effectsGrid.Font = new Font("Segoe UI", 9F, FontStyle.Bold, GraphicsUnit.Point, 0);
            effectsGrid.Location = new Point(0, 0);
            effectsGrid.Name = "effectsGrid";
            effectsGrid.Size = new Size(400, 351);
            effectsGrid.TabIndex = 0;
            effectsGrid.Text = "powerEffectsGrid1";
            // 
            // totalView
            // 
            totalView.AccessibleRole = AccessibleRole.None;
            totalView.Anchor = AnchorStyles.None;
            totalView.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            totalView.BackColor = Color.Transparent;
            totalView.Controls.Add(totalViewScrollPanel);
            totalView.Dock = DockStyle.Fill;
            totalView.ForeColor = Color.WhiteSmoke;
            totalView.Location = new Point(0, 0);
            totalView.Name = "totalView";
            totalView.Size = new Size(400, 351);
            totalView.TabIndex = 2;
            totalView.Title = "My Page Title";
            // 
            // totalViewScrollPanel
            // 
            // 
            // totalViewScrollPanel.ContentPanel
            // 
            totalViewScrollPanel.ContentPanel.BackColor = Color.Transparent;
            totalViewScrollPanel.ContentPanel.Location = new Point(0, 0);
            totalViewScrollPanel.ContentPanel.Margin = new Padding(0);
            totalViewScrollPanel.ContentPanel.Name = "ContentPanel";
            totalViewScrollPanel.ContentPanel.Size = new Size(400, 351);
            totalViewScrollPanel.ContentPanel.TabIndex = 0;
            totalViewScrollPanel.Dock = DockStyle.Fill;
            totalViewScrollPanel.Location = new Point(0, 0);
            totalViewScrollPanel.MinimumSize = new Size(64, 64);
            totalViewScrollPanel.Name = "totalViewScrollPanel";
            totalViewScrollPanel.Size = new Size(400, 351);
            totalViewScrollPanel.TabIndex = 0;
            totalViewScrollPanel.TabStop = true;
            // 
            // enhanceView
            // 
            enhanceView.AccessibleRole = AccessibleRole.None;
            enhanceView.Anchor = AnchorStyles.None;
            enhanceView.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            enhanceView.BackColor = Color.Transparent;
            enhanceView.Controls.Add(pnlEnhActive);
            enhanceView.Controls.Add(pnlEnhInactive);
            enhanceView.Controls.Add(enhDataList);
            enhanceView.Controls.Add(enhanceSubtitlePanel);
            enhanceView.Dock = DockStyle.Fill;
            enhanceView.ForeColor = Color.WhiteSmoke;
            enhanceView.Location = new Point(0, 0);
            enhanceView.Name = "enhanceView";
            enhanceView.Size = new Size(400, 351);
            enhanceView.TabIndex = 3;
            enhanceView.Title = "My Page Title";
            // 
            // pnlEnhActive
            // 
            pnlEnhActive.BackColor = Color.FromArgb(150, 0, 0, 0);
            pnlEnhActive.Location = new Point(0, 242);
            pnlEnhActive.Name = "pnlEnhActive";
            pnlEnhActive.Size = new Size(400, 50);
            pnlEnhActive.TabIndex = 84;
            // 
            // pnlEnhInactive
            // 
            pnlEnhInactive.BackColor = Color.FromArgb(150, 0, 0, 0);
            pnlEnhInactive.Location = new Point(0, 298);
            pnlEnhInactive.Name = "pnlEnhInactive";
            pnlEnhInactive.Size = new Size(400, 50);
            pnlEnhInactive.TabIndex = 0;
            // 
            // enhDataList
            // 
            enhDataList.BackColor = Color.FromArgb(150, 26, 28, 36);
            enhDataList.Font = new Font("Segoe UI Semibold", 9F, FontStyle.Bold, GraphicsUnit.Point, 0);
            enhDataList.HighlightColor = Color.CornflowerBlue;
            enhDataList.HighlightTextColor = Color.Black;
            enhDataList.ItemColor = Color.Silver;
            enhDataList.Location = new Point(0, 20);
            enhDataList.Name = "enhDataList";
            enhDataList.SampleRowsPerColumn = 10;
            enhDataList.SetItemsBold = false;
            enhDataList.ShowRuntimeSamples = true;
            enhDataList.Size = new Size(397, 216);
            enhDataList.TabIndex = 80;
            enhDataList.UseHighlighting = false;
            enhDataList.ValueAlternateColor = Color.Chartreuse;
            enhDataList.ValueColor = Color.WhiteSmoke;
            enhDataList.ValueConditionColor = Color.Firebrick;
            enhDataList.ValueSpecialColor = Color.SlateBlue;
            // 
            // enhanceSubtitlePanel
            // 
            enhanceSubtitlePanel.BackColor = Color.FromArgb(150, 26, 28, 36);
            enhanceSubtitlePanel.Controls.Add(subTitle);
            enhanceSubtitlePanel.Dock = DockStyle.Top;
            enhanceSubtitlePanel.ForeColor = Color.WhiteSmoke;
            enhanceSubtitlePanel.Location = new Point(0, 0);
            enhanceSubtitlePanel.Name = "enhanceSubtitlePanel";
            enhanceSubtitlePanel.Size = new Size(400, 19);
            enhanceSubtitlePanel.TabIndex = 5;
            // 
            // subTitle
            // 
            subTitle.BackColor = Color.Transparent;
            subTitle.Dock = DockStyle.Fill;
            subTitle.FlatStyle = FlatStyle.Flat;
            subTitle.Font = new Font("Segoe UI", 9.75F, FontStyle.Bold, GraphicsUnit.Point, 0);
            subTitle.Location = new Point(0, 0);
            subTitle.Name = "subTitle";
            subTitle.Size = new Size(400, 19);
            subTitle.TabIndex = 0;
            subTitle.Text = "Subtitle";
            subTitle.TextAlign = ContentAlignment.TopCenter;
            // 
            // MidsDataView
            // 
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.FromArgb(1, 7, 15);
            Controls.Add(dvPages);
            Controls.Add(titlePanel);
            Controls.Add(headerPanel);
            Font = new Font("Segoe UI", 9F);
            Name = "MidsDataView";
            Size = new Size(400, 409);
            Resize += MidsDataView_Resize;
            headerPanel.ResumeLayout(false);
            titlePanel.ResumeLayout(false);
            dvPages.ResumeLayout(false);
            infoView.ResumeLayout(false);
            sliderHost.ResumeLayout(false);
            effectView.ResumeLayout(false);
            totalView.ResumeLayout(false);
            totalViewScrollPanel.ContentPanel.ResumeLayout(false);
            totalViewScrollPanel.ContentPanel.PerformLayout();
            totalViewScrollPanel.ResumeLayout(false);
            enhanceView.ResumeLayout(false);
            enhanceSubtitlePanel.ResumeLayout(false);
            ResumeLayout(false);
        }

        #endregion

        private System.Windows.Forms.Panel headerPanel;
        private FontAwesome.Sharp.IconButton DockButton;
        private Panel titlePanel;
        private Label title;
        private FormPages dvPages;
        private Page infoView;
        private Page effectView;
        private Page totalView;
        private Page enhanceView;
        private MidsVScrollPanel totalViewScrollPanel;
        private PairedListEx enhDataList;
        private Panel enhanceSubtitlePanel;
        private Label subTitle;
        private Panel pnlEnhActive;
        private Panel pnlEnhInactive;
        private FontAwesome.Sharp.IconButton LockButton;
        internal MidsRichTextView infoLDesc;
        private Panel infoDescDivider;
        private RichTextBox infoSDesc;
        private Test.PowerStatsGrid powerStatsGrid;
        internal Test.PowerOutcomeDisplay infoOutcomeDisplay;
        private MidsTrackBar midsTrackBar1;
        private Panel sliderHost;
        private Test.PowerEffectsGrid effectsGrid;
    }
}
