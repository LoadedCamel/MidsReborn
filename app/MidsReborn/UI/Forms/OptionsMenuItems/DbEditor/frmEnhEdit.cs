using System.Runtime.CompilerServices;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.UI.Design.Extensions;
using MRBResourceLib;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems.DbEditor
{
    public partial class frmEnhEdit : Form
    {
        private frmBusy _bFrm;
        private List<string> SpecialEnhTypes;
        private List<string[]> LvItems;
        private List<int> LvItemIndexes;
        private ListviewExt.LvKeyboardNavHandler LvKbHandler;

        public frmEnhEdit()
        {
            Load += frmEnhEdit_Load;
            InitializeComponent();
            DbEditorResponsiveLayout.ConfigureEnhancementEditor(
                this,
                lvEnh,
                lblLoading,
                [btnUp, btnDown, btnAdd, btnClone, btnEdit, btnDelete],
                label1,
                txtFilter,
                NoReload,
                btnCancel,
                btnSave);
            ApplyMinimumIconLayout();
            Name = nameof(frmEnhEdit);
            Icon = Resources.MRB_Icon_Concept;
            SpecialEnhTypes = DatabaseAPI.Database.SpecialEnhancements.Select(specEnh => specEnh.Name.Replace(" Origin", string.Empty)).ToList();
            LvItemIndexes = [];
            LvKbHandler = lvEnh.AssignKeyboardNavHandler();
        }

        private void ApplyMinimumIconLayout()
        {
            var iconSize = Math.Max(DbEditorIconLayout.MinimumIconSize, Math.Max(ilEnh.ImageSize.Width, ilEnh.ImageSize.Height));
            ilEnh.ImageSize = new Size(iconSize, iconSize);
        }

        private void btnAdd_Click(object sender, EventArgs e)
        {
            IEnhancement iEnh = new Enhancement();
            using var frmEnhData = new frmEnhData(ref iEnh, DatabaseAPI.Database.Enhancements[^1].StaticIndex + 1);
            frmEnhData.ShowDialog();
            if (frmEnhData.DialogResult != DialogResult.OK)
            {
                return;
            }
            
            var dbEnhancements = DatabaseAPI.Database.Enhancements.ToList();
            var newEnhancement = new Enhancement(frmEnhData.myEnh) { IsNew = true };
            dbEnhancements.Add(newEnhancement);
            DatabaseAPI.Database.Enhancements = dbEnhancements.ToArray();
            if (newEnhancement.nIDSet > 0)
            {
                var es = DatabaseAPI.Database.EnhancementSets[newEnhancement.nIDSet];
                var setEnhancements = es.Enhancements.ToList();
                setEnhancements.Add(newEnhancement.StaticIndex);
                es.Enhancements = setEnhancements.ToArray();
            }

            DisplayList(true);
            lvEnh.Items[^1].Selected = true;
            lvEnh.Items[^1].EnsureVisible();
        }

        private void btnCancel_Click(object? sender, EventArgs e)
        {
            Hide();
        }

        private void btnClone_Click(object sender, EventArgs e)
        {
            if (!TryGetSelectedEnhancementIndex(out var selectedEnhancementIndex))
            {
                return;
            }

            var oldEnhancement = DatabaseAPI.Database.Enhancements[selectedEnhancementIndex];
            var maxStaticIndex = DatabaseAPI.Database.Enhancements.Max(e => e.StaticIndex);
            using var frmEnhData = new frmEnhData(ref oldEnhancement, maxStaticIndex + 1);
            frmEnhData.ShowDialog();
            if (frmEnhData.DialogResult != DialogResult.OK)
            {
                return;
            }

            var dbEnhancements = DatabaseAPI.Database.Enhancements.ToList();
            var newEnhancement = new Enhancement(frmEnhData.myEnh) { IsNew = true, StaticIndex = -1 };
            dbEnhancements.Add(newEnhancement);
            DatabaseAPI.Database.Enhancements = dbEnhancements.ToArray();
            DisplayList(true);
            lvEnh.Items[^1].Selected = true;
            lvEnh.Items[^1].EnsureVisible();
        }

        private void btnDelete_Click(object sender, EventArgs e)
        {
            if (lvEnh.SelectedIndices.Count <= 0 || MessageBox.Show($"Really delete enhancement: {LvItems[lvEnh.SelectedIndices[0]][0]}?", "Are you sure?", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            var selectedRowIndex = lvEnh.SelectedIndices[0];
            if (!TryGetSelectedEnhancementIndex(out var selectedIndex))
            {
                return;
            }

            var enhancementArray = new Enhancement[DatabaseAPI.Database.Enhancements.Length];
            var index1 = 0;
            var enh = DatabaseAPI.Database.Enhancements[selectedIndex];
            if (enh.nIDSet > -1)
            {
                //Remove it from the enhancement set too.

                DatabaseAPI.Database.EnhancementSets[enh.nIDSet].Enhancements = DatabaseAPI.Database.EnhancementSets[enh.nIDSet].Enhancements.Where(staticIndex => staticIndex != enh.StaticIndex).ToArray();
            }

            for (var index2 = 0; index2 < DatabaseAPI.Database.Enhancements.Length; index2++)
            {
                if (index2 == selectedIndex)
                {
                    continue;
                }

                enhancementArray[index1++] = new Enhancement(DatabaseAPI.Database.Enhancements[index2]);
            }

            DatabaseAPI.Database.Enhancements = new IEnhancement[DatabaseAPI.Database.Enhancements.Length - 1];
            for (var index2 = 0; index2 < DatabaseAPI.Database.Enhancements.Length; index2++)
            {
                DatabaseAPI.Database.Enhancements[index2] = new Enhancement(enhancementArray[index2]);
            }

            DisplayList(true);
            if (lvEnh.Items.Count <= 0)
            {
                return;
            }

            if (lvEnh.Items.Count > 0)
            {
                var rowToSelect = Math.Min(selectedRowIndex, lvEnh.Items.Count - 1);
                lvEnh.Items[rowToSelect].Selected = true;
                lvEnh.Items[rowToSelect].EnsureVisible();
            }
        }

        private void btnDown_Click(object sender, EventArgs e)
        {
            if (!TryGetSelectedEnhancementIndex(out var enhIndex))
            {
                return;
            }

            var selectedIndex = lvEnh.SelectedIndices[0];
            if (selectedIndex >= lvEnh.Items.Count - 1)
            {
                return;
            }

            var enhList = DatabaseAPI.Database.Enhancements.ToList();
            enhList.Reverse(enhIndex, 2);
            DatabaseAPI.Database.Enhancements = enhList.ToArray();
            DisplayList(true);
            lvEnh.Items[selectedIndex + 1].Selected = true;
            lvEnh.Items[selectedIndex + 1].EnsureVisible();
        }

        private void btnEdit_Click(object sender, EventArgs e)
        {
            if (!TryGetSelectedEnhancementIndex(out var selectedIndex))
            {
                return;
            }

            using var frmEnhData = new frmEnhData(ref DatabaseAPI.Database.Enhancements[selectedIndex], 0);
            frmEnhData.ShowDialog();
            if (frmEnhData.DialogResult != DialogResult.OK)
            {
                return;
            }

            var newEnhancement = new Enhancement(frmEnhData.myEnh) { IsModified = true };
            DatabaseAPI.Database.Enhancements[selectedIndex] = newEnhancement;
            UpdateListItem(selectedIndex);
            DisplayList();
        }

        private void BusyHide()
        {
            _bFrm.Close();
        }

        private void BusyMsg(string sMessage)
        {
            _bFrm.SetMessage(sMessage);
            _bFrm.Show(this);
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            BusyMsg("Saving, please wait...");
            foreach (var power in DatabaseAPI.Database.Power)
            {
                power.BaseRechargeTime = power.RechargeTime;
            }

            Array.Sort(DatabaseAPI.Database.Power);
            var serializer = Serializer.GetSerializer();
            DatabaseAPI.AssignStaticIndexValues(serializer, false);
            DatabaseAPI.AssignRecipeIDs();
            LocalDatabaseEditorContext.RegisterFormMutation();
            DatabaseAPI.MatchAllIDs();
            Task.Delay(1000).Wait();
            MainWindow2.MainInstance?.UpdateTitle();
            BusyHide();
            DialogResult = DialogResult.OK;
            Hide();
        }

        private void btnUp_Click(object sender, EventArgs e)
        {
            if (!TryGetSelectedEnhancementIndex(out var enhIndex))
            {
                return;
            }

            var selectedIndex = lvEnh.SelectedIndices[0];
            if (selectedIndex < 1)
            {
                return;
            }

            var enhList = DatabaseAPI.Database.Enhancements.ToList();
            enhList.Reverse(enhIndex - 1, 2);
            DatabaseAPI.Database.Enhancements = enhList.ToArray();
            DisplayList(true);
            lvEnh.Items[selectedIndex - 1].Selected = true;
            lvEnh.Items[selectedIndex - 1].EnsureVisible();
        }

        private void DisplayList(bool forceUpdate = false)
        {
            ImageUpdate();

            LvItems = [];
            LvItemIndexes = [];
            for (var index = 0; index < DatabaseAPI.Database.Enhancements.Length; index++)
            {
                if (!string.IsNullOrWhiteSpace(txtFilter.Text) &&
                    !DatabaseAPI.Database.Enhancements[index].LongName.ToLowerInvariant().Contains(txtFilter.Text.ToLowerInvariant()))
                {
                    continue;
                }

                LvItemIndexes.Add(index);
                LvItems.Add(GetEnhancementData(index));
            }

            if (forceUpdate)
            {
                lvEnh.VirtualListSize = 0;
            }

            lvEnh.VirtualListSize = LvItems.Count;
        }

        private void FillImageList()
        {
            var imageSize1 = ilEnh.ImageSize;
            var width1 = imageSize1.Width;
            imageSize1 = ilEnh.ImageSize;
            var height1 = imageSize1.Height;
            using var extendedBitmap = new ExtendedBitmap(width1, height1);
            ilEnh.Images.Clear();
            foreach (var enh in DatabaseAPI.Database.Enhancements)
            {
                if (!string.IsNullOrWhiteSpace(txtFilter.Text) &&
                    !enh.LongName.ToLowerInvariant().Contains(txtFilter.Text.ToLowerInvariant()))
                {
                    continue;
                }

                extendedBitmap.Graphics.Clear(Color.Transparent);
                var destRect = new Rectangle(0, 0, width1, height1);
                AssetManager.TryDrawNamedEnhancementAt(
                    extendedBitmap.Graphics,
                    destRect,
                    enh);

                // ImageList normally copies the bitmap into its native image store. Make that
                // ownership explicit so the reusable drawing surface cannot make every row
                // appear to contain the final rendered icon.
                using var rowImage = new Bitmap(extendedBitmap.Bitmap);
                ilEnh.Images.Add(rowImage);
            }
        }

        private void frmEnhEdit_Load(object? sender, EventArgs e)
        {
            _bFrm = new frmBusy();
            lvEnh.EnableDoubleBuffer();
            Show();
            Refresh();
            DisplayList();
            lblLoading.Visible = false;
            lvEnh.Select();
        }

        private void ImageUpdate()
        {
            if (NoReload.Checked)
            {
                return;
            }

            FillImageList();
        }

        private void lvEnh_DoubleClick(object sender, EventArgs e)
        {
            btnEdit_Click(RuntimeHelpers.GetObjectValue(sender), e);
        }

        private void NoReload_CheckedChanged(object sender, EventArgs e)
        {
            ImageUpdate();
        }

        private bool TryGetSelectedEnhancementIndex(out int enhancementIndex)
        {
            enhancementIndex = -1;
            if (lvEnh.SelectedIndices.Count <= 0)
            {
                return false;
            }

            var selectedRowIndex = lvEnh.SelectedIndices[0];
            if (selectedRowIndex < 0 || selectedRowIndex >= LvItemIndexes.Count)
            {
                return false;
            }

            enhancementIndex = LvItemIndexes[selectedRowIndex];
            return enhancementIndex >= 0 && enhancementIndex < DatabaseAPI.Database.Enhancements.Length;
        }

        private string[] GetEnhancementData(int index)
        {
            var item = new string[7];
            var enhancement = DatabaseAPI.Database.Enhancements[index];
            item[0] = $"{enhancement.Name} ({enhancement.ShortName}) - {enhancement.StaticIndex}";
            item[1] = Enum.GetName(typeof(Enums.eType), enhancement.TypeID);
            item[2] = $"{enhancement.LevelMin + 1}-{enhancement.LevelMax + 1}";
            item[3] = $"{enhancement.Effect.Length}";
            var enhancementClasses = DatabaseAPI.Database.EnhancementClasses ?? [];
            item[4] = string.Join(", ", (enhancement.ClassID ?? [])
                .Select(classId => classId >= 0 && classId < enhancementClasses.Length
                    ? enhancementClasses[classId].ShortName
                    : $"Missing class #{classId}"));
            item[6] = enhancement.UID;

            if (enhancement.nIDSet >= 0 && enhancement.nIDSet < DatabaseAPI.Database.EnhancementSets.Count)
            {
                item[5] = DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet].DisplayName;
                item[0] = $"{item[5]}: {item[0]}";
            }
            else
            {
                item[5] = enhancement.nIDSet < 0 ? "" : $"Missing set #{enhancement.nIDSet}";
            }

            return item;
        }

        private void UpdateListItem(int index)
        {
            var listIndex = LvItemIndexes.IndexOf(index);
            if (listIndex >= 0)
            {
                LvItems[listIndex] = GetEnhancementData(index);
            }
        }

        private void txtFilter_TextChanged(object sender, EventArgs e)
        {
            DisplayList();
            btnUp.Enabled = string.IsNullOrEmpty(txtFilter.Text);
            btnDown.Enabled = string.IsNullOrEmpty(txtFilter.Text);
        }

        private void lvEnh_RetrieveVirtualItem(object sender, RetrieveVirtualItemEventArgs e)
        {
            if (e.ItemIndex >= LvItems.Count)
            {
                //Debug.WriteLine($"frmEnhEdit.lvEnh_RetrieveVirtualItem() out of range exception - trying to get index {e.ItemIndex} / max index: {(LvItems.Count == 0 ? "(no items)" : $"{LvItems.Count - 1}")}");
                e.Item = new ListViewItem(LvItems[0], 0);
                
                return;
            }

            e.Item = new ListViewItem(LvItems[e.ItemIndex], e.ItemIndex);
        }

        private void lvEnh_KeyPress(object sender, KeyPressEventArgs e)
        {
            LvKbHandler.ProcessInput(e.KeyChar.ToString(), LvItems, 0);
            LocalDatabaseEditorContext.RegisterFormMutation();
        }
    }
}
