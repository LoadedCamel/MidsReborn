namespace Mids_Reborn.UI.Forms.Controls
{
    partial class MessageBoxEx
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Mids_Reborn.UI.Theming.ThemeManager.ThemeChanged -= ApplyTheme;
                foreach (var image in _icons.Values)
                {
                    image.Dispose();
                }

                components?.Dispose();
            }

            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        private void InitializeComponent()
        {
            mainPanel = new System.Windows.Forms.Panel();
            messagePanel = new System.Windows.Forms.TableLayoutPanel();
            iconImage = new System.Windows.Forms.PictureBox();
            messageText = new System.Windows.Forms.Label();
            footerPanel = new System.Windows.Forms.Panel();
            footerSeparator = new System.Windows.Forms.Panel();
            chkIgnore = new System.Windows.Forms.CheckBox();
            btnOkay = new Mids_Reborn.UI.Controls.MidsSettingsButton();
            btnSecondary = new Mids_Reborn.UI.Controls.MidsSettingsButton();
            btnCancel = new Mids_Reborn.UI.Controls.MidsSettingsButton();
            titlePanel = new System.Windows.Forms.Panel();
            titleText = new System.Windows.Forms.Label();
            titleSeparator = new System.Windows.Forms.Panel();
            mainPanel.SuspendLayout();
            messagePanel.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)iconImage).BeginInit();
            footerPanel.SuspendLayout();
            titlePanel.SuspendLayout();
            SuspendLayout();
            //
            // mainPanel
            //
            mainPanel.Controls.Add(messagePanel);
            mainPanel.Controls.Add(footerPanel);
            mainPanel.Controls.Add(titlePanel);
            mainPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            mainPanel.Location = new System.Drawing.Point(1, 1);
            mainPanel.Name = "mainPanel";
            mainPanel.Size = new System.Drawing.Size(498, 148);
            mainPanel.TabIndex = 0;
            //
            // messagePanel
            //
            messagePanel.ColumnCount = 2;
            messagePanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 42F));
            messagePanel.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            messagePanel.Controls.Add(iconImage, 0, 0);
            messagePanel.Controls.Add(messageText, 1, 0);
            messagePanel.Dock = System.Windows.Forms.DockStyle.Fill;
            messagePanel.Location = new System.Drawing.Point(0, 31);
            messagePanel.Margin = new System.Windows.Forms.Padding(0);
            messagePanel.MinimumSize = new System.Drawing.Size(0, 68);
            messagePanel.Name = "messagePanel";
            messagePanel.Padding = new System.Windows.Forms.Padding(14, 9, 14, 9);
            messagePanel.RowCount = 1;
            messagePanel.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            messagePanel.Size = new System.Drawing.Size(498, 69);
            messagePanel.TabIndex = 1;
            //
            // iconImage
            //
            iconImage.Dock = System.Windows.Forms.DockStyle.Fill;
            iconImage.Location = new System.Drawing.Point(14, 9);
            iconImage.Margin = new System.Windows.Forms.Padding(0);
            iconImage.Name = "iconImage";
            iconImage.Size = new System.Drawing.Size(42, 51);
            iconImage.SizeMode = System.Windows.Forms.PictureBoxSizeMode.CenterImage;
            iconImage.TabIndex = 0;
            iconImage.TabStop = false;
            //
            // messageText
            //
            messageText.Dock = System.Windows.Forms.DockStyle.Fill;
            messageText.Font = new System.Drawing.Font("Segoe UI", 9F);
            messageText.Location = new System.Drawing.Point(64, 9);
            messageText.Margin = new System.Windows.Forms.Padding(8, 0, 0, 0);
            messageText.Name = "messageText";
            messageText.Size = new System.Drawing.Size(420, 51);
            messageText.TabIndex = 1;
            messageText.Text = "Message text";
            messageText.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            messageText.UseMnemonic = false;
            //
            // footerPanel
            //
            footerPanel.Controls.Add(footerSeparator);
            footerPanel.Controls.Add(chkIgnore);
            footerPanel.Controls.Add(btnOkay);
            footerPanel.Controls.Add(btnSecondary);
            footerPanel.Controls.Add(btnCancel);
            footerPanel.Dock = System.Windows.Forms.DockStyle.Bottom;
            footerPanel.Location = new System.Drawing.Point(0, 100);
            footerPanel.Name = "footerPanel";
            footerPanel.Size = new System.Drawing.Size(498, 48);
            footerPanel.TabIndex = 2;
            footerPanel.Resize += FooterPanel_Resize;
            //
            // footerSeparator
            //
            footerSeparator.Dock = System.Windows.Forms.DockStyle.Top;
            footerSeparator.Location = new System.Drawing.Point(0, 0);
            footerSeparator.Name = "footerSeparator";
            footerSeparator.Size = new System.Drawing.Size(498, 1);
            footerSeparator.TabIndex = 4;
            //
            // chkIgnore
            //
            chkIgnore.AutoSize = true;
            chkIgnore.Enabled = false;
            chkIgnore.Location = new System.Drawing.Point(14, 15);
            chkIgnore.Name = "chkIgnore";
            chkIgnore.Size = new System.Drawing.Size(120, 19);
            chkIgnore.TabIndex = 0;
            chkIgnore.Text = "Don't show again";
            chkIgnore.UseVisualStyleBackColor = false;
            chkIgnore.Visible = false;
            //
            // btnOkay
            //
            btnOkay.DialogResult = System.Windows.Forms.DialogResult.OK;
            btnOkay.Location = new System.Drawing.Point(204, 7);
            btnOkay.MinimumSize = new System.Drawing.Size(82, 34);
            btnOkay.Name = "btnOkay";
            btnOkay.Role = Mids_Reborn.UI.Controls.MidsSettingsButtonRole.Primary;
            btnOkay.Size = new System.Drawing.Size(82, 34);
            btnOkay.TabIndex = 1;
            btnOkay.Text = "OK";
            btnOkay.UseVisualStyleBackColor = false;
            btnOkay.Click += BtnOkay_Click;
            //
            // btnSecondary
            //
            btnSecondary.Location = new System.Drawing.Point(294, 7);
            btnSecondary.MinimumSize = new System.Drawing.Size(104, 34);
            btnSecondary.Name = "btnSecondary";
            btnSecondary.Role = Mids_Reborn.UI.Controls.MidsSettingsButtonRole.Secondary;
            btnSecondary.Size = new System.Drawing.Size(104, 34);
            btnSecondary.TabIndex = 2;
            btnSecondary.Text = "No";
            btnSecondary.UseVisualStyleBackColor = false;
            btnSecondary.Click += BtnSecondary_Click;
            //
            // btnCancel
            //
            btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            btnCancel.Location = new System.Drawing.Point(406, 7);
            btnCancel.MinimumSize = new System.Drawing.Size(78, 34);
            btnCancel.Name = "btnCancel";
            btnCancel.Role = Mids_Reborn.UI.Controls.MidsSettingsButtonRole.Secondary;
            btnCancel.Size = new System.Drawing.Size(78, 34);
            btnCancel.TabIndex = 3;
            btnCancel.Text = "Cancel";
            btnCancel.UseVisualStyleBackColor = false;
            btnCancel.Click += BtnCancel_Click;
            //
            // titlePanel
            //
            titlePanel.Controls.Add(titleText);
            titlePanel.Controls.Add(titleSeparator);
            titlePanel.Dock = System.Windows.Forms.DockStyle.Top;
            titlePanel.Location = new System.Drawing.Point(0, 0);
            titlePanel.Name = "titlePanel";
            titlePanel.Padding = new System.Windows.Forms.Padding(12, 0, 12, 1);
            titlePanel.Size = new System.Drawing.Size(498, 31);
            titlePanel.TabIndex = 0;
            //
            // titleText
            //
            titleText.Dock = System.Windows.Forms.DockStyle.Fill;
            titleText.Font = new System.Drawing.Font("Segoe UI Semibold", 9.5F);
            titleText.Location = new System.Drawing.Point(12, 0);
            titleText.Name = "titleText";
            titleText.Size = new System.Drawing.Size(474, 30);
            titleText.TabIndex = 0;
            titleText.Text = "Mids Reborn";
            titleText.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            titleText.UseMnemonic = false;
            //
            // titleSeparator
            //
            titleSeparator.Dock = System.Windows.Forms.DockStyle.Bottom;
            titleSeparator.Location = new System.Drawing.Point(12, 30);
            titleSeparator.Name = "titleSeparator";
            titleSeparator.Size = new System.Drawing.Size(474, 1);
            titleSeparator.TabIndex = 1;
            //
            // MessageBoxEx
            //
            AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi;
            BackColor = System.Drawing.Color.FromArgb(45, 65, 89);
            ClientSize = new System.Drawing.Size(500, 150);
            Controls.Add(mainPanel);
            DoubleBuffered = true;
            Font = new System.Drawing.Font("Segoe UI", 9F);
            ForeColor = System.Drawing.Color.WhiteSmoke;
            FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
            KeyPreview = true;
            MinimumSize = new System.Drawing.Size(420, 140);
            Name = "MessageBoxEx";
            Padding = new System.Windows.Forms.Padding(1);
            ShowInTaskbar = false;
            StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            Text = "Mids Reborn";
            TopMost = true;
            mainPanel.ResumeLayout(false);
            messagePanel.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)iconImage).EndInit();
            footerPanel.ResumeLayout(false);
            footerPanel.PerformLayout();
            titlePanel.ResumeLayout(false);
            ResumeLayout(false);
        }

        #endregion

        private System.Windows.Forms.Panel mainPanel;
        private System.Windows.Forms.TableLayoutPanel messagePanel;
        private System.Windows.Forms.PictureBox iconImage;
        private System.Windows.Forms.Label messageText;
        private System.Windows.Forms.Panel footerPanel;
        private System.Windows.Forms.Panel footerSeparator;
        private System.Windows.Forms.CheckBox chkIgnore;
        private Mids_Reborn.UI.Controls.MidsSettingsButton btnOkay;
        private Mids_Reborn.UI.Controls.MidsSettingsButton btnSecondary;
        private Mids_Reborn.UI.Controls.MidsSettingsButton btnCancel;
        private System.Windows.Forms.Panel titlePanel;
        private System.Windows.Forms.Label titleText;
        private System.Windows.Forms.Panel titleSeparator;
    }
}
