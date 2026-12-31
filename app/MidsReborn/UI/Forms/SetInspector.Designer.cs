using Mids_Reborn.UI.Controls;

namespace Mids_Reborn.UI.Forms
{
    partial class SetInspector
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
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            components = new System.ComponentModel.Container();
            cbEffect = new MidsDropDownList();
            cbEffectType = new MidsDropDownList();
            cbEffectStr = new MidsDropDownList();
            cbPvMode = new MidsDropDownList();
            cbVariant = new MidsDropDownList();
            cbArchetype = new ArchetypeDropDownList();
            enhSetInfo1 = new EnhSetInfo();
            alvSets = new SetInspectorResultList();
            columnHeader1 = new ColumnHeader();
            setImageList = new ImageList(components);
            SuspendLayout();
            // 
            // cbEffect
            // 
            cbEffect.DropDownStyle = ComboBoxStyle.DropDownList;
            cbEffect.FormattingEnabled = true;
            cbEffect.Location = new Point(12, 12);
            cbEffect.Name = "cbEffect";
            cbEffect.Size = new Size(182, 23);
            cbEffect.TabIndex = 2;
            cbEffect.SelectedIndexChanged += CbEffect_SelectedIndexChanged;
            // 
            // cbEffectType
            // 
            cbEffectType.DropDownStyle = ComboBoxStyle.DropDownList;
            cbEffectType.FormattingEnabled = true;
            cbEffectType.Location = new Point(246, 12);
            cbEffectType.Name = "cbEffectType";
            cbEffectType.Size = new Size(170, 23);
            cbEffectType.TabIndex = 3;
            cbEffectType.SelectedIndexChanged += CbEffectType_SelectedIndexChanged;
            // 
            // cbEffectStr
            // 
            cbEffectStr.DropDownStyle = ComboBoxStyle.DropDownList;
            cbEffectStr.FormattingEnabled = true;
            cbEffectStr.Location = new Point(456, 12);
            cbEffectStr.Name = "cbEffectStr";
            cbEffectStr.Size = new Size(136, 23);
            cbEffectStr.TabIndex = 4;
            cbEffectStr.SelectedIndexChanged += CbEffectStr_SelectedIndexChanged;
            //
            // cbPvMode
            //
            cbPvMode.DropDownStyle = ComboBoxStyle.DropDownList;
            cbPvMode.FormattingEnabled = true;
            cbPvMode.Location = new Point(12, 41);
            cbPvMode.Name = "cbPvMode";
            cbPvMode.Size = new Size(98, 23);
            cbPvMode.TabIndex = 5;
            cbPvMode.SelectedIndexChanged += CbPvMode_SelectedIndexChanged;
            //
            // cbVariant
            //
            cbVariant.DropDownStyle = ComboBoxStyle.DropDownList;
            cbVariant.FormattingEnabled = true;
            cbVariant.Location = new Point(116, 41);
            cbVariant.Name = "cbVariant";
            cbVariant.Size = new Size(130, 23);
            cbVariant.TabIndex = 6;
            cbVariant.SelectedIndexChanged += CbVariant_SelectedIndexChanged;
            //
            // cbArchetype
            // 
            cbArchetype.DropDownStyle = ComboBoxStyle.DropDownList;
            cbArchetype.FormattingEnabled = true;
            cbArchetype.Location = new Point(12, 332);
            cbArchetype.Name = "cbArchetype";
            cbArchetype.Size = new Size(150, 24);
            cbArchetype.TabIndex = 8;
            cbArchetype.SelectedIndexChanged += CbArchetypeOnSelectedIndexChanged;
            // 
            // enhSetInfo1
            // 
            enhSetInfo1.Location = new Point(604, 12);
            enhSetInfo1.Name = "enhSetInfo1";
            enhSetInfo1.Size = new Size(478, 587);
            enhSetInfo1.TabIndex = 0;
            // 
            // alvSets
            //
            alvSets.Columns.Add(columnHeader1);
            alvSets.FullRowSelect = true;
            alvSets.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            alvSets.Location = new Point(12, 41);
            alvSets.MultiSelect = false;
            alvSets.Name = "alvSets";
            alvSets.Size = new Size(580, 272);
            alvSets.SmallImageList = setImageList;
            alvSets.TabIndex = 12;
            alvSets.UseCompatibleStateImageBehavior = false;
            alvSets.View = View.Details;
            alvSets.SelectedIndexChanged += AdvListView1OnSelectedIndexChanged;
            // 
            // columnHeader1
            // 
            columnHeader1.Text = "Set";
            columnHeader1.Width = 230;
            // 
            // setImageList
            // 
            setImageList.ColorDepth = ColorDepth.Depth32Bit;
            setImageList.ImageSize = new Size(24, 24);
            setImageList.TransparentColor = Color.Transparent;
            // 
            // SetInspector
            // 
            AutoScaleDimensions = new SizeF(7F, 15F);
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            BackColor = Color.Black;
            ClientSize = new Size(1094, 611);
            Controls.Add(enhSetInfo1);
            Controls.Add(alvSets);
            Controls.Add(cbArchetype);
            Controls.Add(cbEffectStr);
            Controls.Add(cbEffectType);
            Controls.Add(cbEffect);
            Controls.Add(cbVariant);
            Controls.Add(cbPvMode);
            DoubleBuffered = true;
            ForeColor = Color.WhiteSmoke;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            MaximizeBox = false;
            MinimumSize = new Size(760, 620);
            MinimizeBox = false;
            Name = "SetInspector";
            ShowInTaskbar = false;
            Text = "Set Inspector";
            ResumeLayout(false);
        }

        #endregion
        private MidsDropDownList cbEffect;
        private MidsDropDownList cbEffectType;
        private MidsDropDownList cbEffectStr;
        private MidsDropDownList cbPvMode;
        private MidsDropDownList cbVariant;
        private ArchetypeDropDownList cbArchetype;
        private Controls.AdvListView alvSets;
        private System.Windows.Forms.ColumnHeader columnHeader1;
        private System.Windows.Forms.ImageList setImageList;
        private EnhSetInfo enhSetInfo1;
    }
}
