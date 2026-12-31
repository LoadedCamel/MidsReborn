#nullable enable
#nullable disable

#nullable enable

namespace Mids_Reborn.UI.Forms
{
    partial class FrmCombatContext
    {
        private System.ComponentModel.IContainer? components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                components?.Dispose();
            }

            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            components = new System.ComponentModel.Container();
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.FromArgb(12, 18, 24);
            ClientSize = new Size(1100, 740);
            Font = new Font("Noto Sans", 9.75F, FontStyle.Regular, GraphicsUnit.Point, 0);
            ForeColor = Color.WhiteSmoke;
            MinimumSize = new Size(900, 600);
            Name = "FrmCombatContext";
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Text = "Combat Context";
        }
    }
}
