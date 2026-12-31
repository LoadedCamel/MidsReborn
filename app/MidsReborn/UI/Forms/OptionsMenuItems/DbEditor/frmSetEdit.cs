using System.Globalization;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.DatabaseSessions;
using MRBResourceLib;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems.DbEditor
{
    public partial class FrmSetEdit : Form
    {
        public readonly EnhancementSet MySet;
        private bool _loading;
        private int[] _setBonusList;
        private List<int> _lstBonusNid;

        public FrmSetEdit(ref EnhancementSet iSet)
        {
            Load += frmSetEdit_Load;
            _setBonusList = Array.Empty<int>();
            _loading = true;
            InitializeComponent();
            DbEditorResponsiveLayout.ConfigureSetEditor(
                this,
                btnImage,
                btnNoImage,
                groupBox1,
                [txtNameFull, txtNameShort, txtInternal, txtDesc, cbSetType],
                groupBox2,
                lvEnh,
                groupBox3,
                rtbBonus,
                label8,
                cbSlotCount,
                lstBonus,
                txtAlternate,
                lvBonusList,
                txtBonusFilter,
                label9,
                rbIfAny,
                rbIfCritter,
                rbIfPlayer,
                btnCancel,
                btnSave);
            ApplyMinimumIconLayout();
            Name = nameof(FrmSetEdit);
            Icon = Resources.MRB_Icon_Concept;
            btnImage.Image = Resources.enhData;
            MySet = new EnhancementSet(iSet);
        }

        private void ApplyMinimumIconLayout()
        {
            var iconSize = Math.Max(DbEditorIconLayout.MinimumIconSize, Math.Max(ilEnh.ImageSize.Width, ilEnh.ImageSize.Height));
            ilEnh.ImageSize = new Size(iconSize, iconSize);
        }

        private int BonusId()
        {
            return cbSlotCount.SelectedIndex;
        }

        private async void btnImage_Click(object sender, EventArgs e)
        {
            if (_loading)
                return;
            ImagePicker.InitialDirectory = AssetManager.GetDbEnhancementsPath();
            ImagePicker.FileName = MySet.Image;
            if (ImagePicker.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                var imageFile = await (LocalDatabaseEditorContext.Current?.ImportImageAsync(
                    ImagePicker.FileName, "Enhancements") ?? Task.FromResult(FileIO.StripPath(ImagePicker.FileName)));
                MySet.Image = imageFile;
                DisplayIcon();
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, exception.Message, "Import Image", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void btnNoImage_Click(object sender, EventArgs e)
        {
            MySet.Image = "";
            DisplayIcon();
        }

        private void btnCancel_Click(object? sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Hide();
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            MySet.LevelMin = (int)(udMinLevel.Value - 1);
            MySet.LevelMax = (int)(udMaxLevel.Value - 1);

            DialogResult = DialogResult.OK;
            Hide();
        }

        private void cbSetType_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading)
                return;
            MySet.SetType = cbSetType.SelectedIndex;
        }

        private void cbSlotX_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loading)
                return;
            DisplayBonus();
            DisplayBonusText();
        }

        private void udMaxLevel_Leave(object sender, EventArgs e)
        {
            var t = int.TryParse(udMaxLevel.Text, out var v);
            if (!t)
            {
                return;
            }
            SetMaxLevel(v);
            MySet.LevelMax = (int)(udMaxLevel.Value - 1);
        }

        private void udMaxLevel_ValueChanged(object sender, EventArgs e)
        {
            if (_loading)
            {
                return;
            }

            MySet.LevelMax = (int)(udMaxLevel.Value - 1);
            udMinLevel.Maximum = udMaxLevel.Value;
        }

        private void udMinLevel_Leave(object sender, EventArgs e)
        {
            var t = int.TryParse(udMinLevel.Text, out var v);
            if (!t)
            {
                return;
            }

            SetMinLevel(v);
            MySet.LevelMin = (int)(udMinLevel.Value - 1);
        }

        private void udMinLevel_ValueChanged(object sender, EventArgs e)
        {
            if (_loading)
            {
                return;
            }

            MySet.LevelMin = (int)(udMinLevel.Value - 1);
            udMaxLevel.Minimum = udMinLevel.Value;
        }

        private void txtAlternate_TextChanged(object sender, EventArgs e)
        {
            if (IsBonus())
            {
                MySet.Bonus[BonusId()].AltString = txtAlternate.Text;
            }
            else if (IsSpecial())
            {
                MySet.SpecialBonus[SpecialId()].AltString = txtAlternate.Text;
            }

            DisplayBonusText();
        }

        private void txtDesc_TextChanged(object sender, EventArgs e)
        {
            if (_loading)
            {
                return;
            }

            MySet.Desc = txtDesc.Text;
        }

        private void txtInternal_TextChanged(object sender, EventArgs e)
        {
            if (_loading)
            {
                return;
            }

            MySet.Uid = txtInternal.Text;
        }

        private void txtNameFull_TextChanged(object sender, EventArgs e)
        {
            if (_loading)
            {
                return;
            }

            MySet.DisplayName = txtNameFull.Text;
        }

        private void txtNameShort_TextChanged(object sender, EventArgs e)
        {
            if (_loading)
            {
                return;
            }

            MySet.ShortName = txtNameShort.Text;
        }

        private void lstBonus_DoubleClick(object sender, EventArgs e)
        {
            if (lstBonus.SelectedIndex < 0)
            {
                return;
            }

            var selectedIndex = lstBonus.SelectedIndex;
            var index1 = 0;
            if (IsBonus())
            {
                var numArray2 = new int[MySet.Bonus[BonusId()].Index.Length - 1];
                var strArray2 = new string[MySet.Bonus[BonusId()].Name.Length - 1];
                for (var index2 = 0; index2 < MySet.Bonus[BonusId()].Index.Length; index2++)
                {
                    if (index2 == selectedIndex)
                    {
                        continue;
                    }

                    numArray2[index1] = MySet.Bonus[BonusId()].Index[index2];
                    strArray2[index1] = MySet.Bonus[BonusId()].Name[index2];
                    index1++;
                }

                MySet.Bonus[BonusId()].Name = new string[numArray2.Length];
                MySet.Bonus[BonusId()].Index = new int[strArray2.Length];
                for (var index2 = 0; index2 < numArray2.Length; index2++)
                {
                    MySet.Bonus[BonusId()].Index[index2] = numArray2[index2];
                    MySet.Bonus[BonusId()].Name[index2] = strArray2[index2];
                }
            }
            else if (IsSpecial())
            {
                var numArray2 = new int[MySet.SpecialBonus[SpecialId()].Index.Length - 1];
                var strArray2 = new string[MySet.SpecialBonus[SpecialId()].Name.Length - 1];
                for (var index2 = 0; index2 < MySet.SpecialBonus[SpecialId()].Index.Length; index2++)
                {
                    if (index2 == selectedIndex)
                    {
                        continue;
                    }

                    numArray2[index1] = MySet.SpecialBonus[SpecialId()].Index[index2];
                    strArray2[index1] = MySet.SpecialBonus[SpecialId()].Name[index2];
                    index1++;
                }

                MySet.SpecialBonus[SpecialId()].Name = new string[numArray2.Length];
                MySet.SpecialBonus[SpecialId()].Index = new int[strArray2.Length];
                for (var index2 = 0; index2 < numArray2.Length; index2++)
                {
                    MySet.SpecialBonus[SpecialId()].Index[index2] = numArray2[index2];
                    MySet.SpecialBonus[SpecialId()].Name[index2] = strArray2[index2];
                }

                if (MySet.SpecialBonus[SpecialId()].Index.Length < 1)
                {
                    MySet.SpecialBonus[SpecialId()].Special = -1;
                }
            }

            DisplayBonus();
            DisplayBonusText();
        }

        private void lvBonusList_DoubleClick(object sender, EventArgs e)
        {
            if (lvBonusList.SelectedIndices.Count < 1)
            {
                return;
            }

            var index = (int) Math.Round(Convert.ToDouble(lvBonusList.SelectedItems[0].Tag));
            if (index < 0)
            {
                MessageBox.Show(@"Tag was less than 0!", @"Error", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
            }
            else
            {
                if (IsBonus())
                {
                    Array.Resize(ref MySet.Bonus[BonusId()].Name, MySet.Bonus[BonusId()].Name.Length + 1);
                    Array.Resize(ref MySet.Bonus[BonusId()].Index, MySet.Bonus[BonusId()].Index.Length + 1);
                    MySet.Bonus[BonusId()].Name[^1] = DatabaseAPI.Database.Power[index].FullName;
                    MySet.Bonus[BonusId()].Index[^1] = index;
                    MySet.Bonus[BonusId()].Slotted = cbSlotCount.SelectedIndex + 2;
                }
                else if (IsSpecial())
                {
                    MySet.SpecialBonus[SpecialId()].Special = SpecialId();
                    Array.Resize(ref MySet.SpecialBonus[SpecialId()].Name, MySet.SpecialBonus[SpecialId()].Name.Length + 1);
                    Array.Resize(ref MySet.SpecialBonus[SpecialId()].Index, MySet.SpecialBonus[SpecialId()].Index.Length + 1);
                    MySet.SpecialBonus[SpecialId()].Name[^1] = DatabaseAPI.Database.Power[index].FullName;
                    MySet.SpecialBonus[SpecialId()].Index[^1] = index;
                }

                DisplayBonus();
                DisplayBonusText();
            }
        }

        private void SetMaxLevel(int iValue)
        {
            udMaxLevel.Value = Math.Min(Math.Max(iValue, udMaxLevel.Minimum), udMaxLevel.Maximum);
        }

        private void SetMinLevel(int iValue)
        {
            udMinLevel.Value = Math.Min(Math.Max(iValue, udMinLevel.Minimum), udMinLevel.Maximum);
        }

        private int SpecialId()
        {
            return cbSlotCount.SelectedIndex - (MySet.Enhancements.Length - 1);
        }

        private void DisplayBonus()
        {
            try
            {
                lstBonus.BeginUpdate();
                lstBonus.Items.Clear();
                _lstBonusNid = new List<int>();
                if (IsBonus())
                {
                    var index1 = BonusId();
                    foreach (var powerNid in MySet.Bonus[index1].Index)
                    {
                        var p = DatabaseAPI.Database.Power[powerNid];
                        var pNameEx = $"{p.PowerName}{(p.FullName.ToLowerInvariant().Contains("pvp") ? " [PvP]" : "")}";
                        lstBonus.Items.Add(pNameEx);
                        _lstBonusNid.Add(powerNid);
                    }

                    txtAlternate.Text = MySet.Bonus[index1].AltString;
                }
                else if (IsSpecial())
                {
                    var index1 = SpecialId();
                    foreach (var idx in MySet.SpecialBonus[index1].Index)
                    {
                        lstBonus.Items.Add(DatabaseAPI.Database.Power[idx].PowerName);
                    }

                    txtAlternate.Text = MySet.SpecialBonus[index1].AltString;
                }

                lstBonus.EndUpdate();
                cbSlotCount.Enabled = MySet.Enhancements.Length > 1;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"{ex.Message}\r\n\n{ex.StackTrace}");
                //ProjectData.SetProjectError(ex);
                //ProjectData.ClearProjectError();
            }
        }

        private void DisplayBonusText()
        {
            var str1 = RTF.StartRTF();
            for (var index1 = 0; index1 < MySet.Bonus.Length; index1++)
            {
                if (MySet.Bonus[index1].Index.Length > 0)
                {
                    str1 += RTF.Color(RTF.ElementID.Black) + RTF.Bold($"{MySet.Bonus[index1].Slotted} Enhancements: ");
                }

                for (var index2 = 0; index2 < MySet.Bonus[index1].Index.Length; index2++)
                {
                    if (MySet.Bonus[index1].Index[index2] <= -1)
                    {
                        continue;
                    }

                    if (index2 > 0)
                    {
                        str1 += ", ";
                    }

                    str1 += RTF.Color(RTF.ElementID.Invention) + DatabaseAPI.Database.Power[MySet.Bonus[index1].Index[index2]].PowerName;
                }

                if (MySet.Bonus[index1].Index.Length > 0)
                {
                    str1 += RTF.Crlf() + "   " + RTF.Italic(MySet.GetEffectString(index1, false));
                }

                if (MySet.Bonus[index1].PvMode == Enums.ePvX.PvP)
                {
                    str1 += "(PvP)";
                }

                if (MySet.Bonus[index1].Index.Length > 0)
                {
                    str1 += RTF.Crlf();
                }
            }

            for (var index1 = 0; index1 < MySet.SpecialBonus.Length; index1++)
            {
                if (MySet.SpecialBonus[index1].Special > -1)
                {
                    var str2 = str1 + RTF.Color(RTF.ElementID.Black) + RTF.Bold("Special Case Enhancement: ") +
                               RTF.Color(RTF.ElementID.Invention);
                    if (MySet.Enhancements[MySet.SpecialBonus[index1].Special] > -1)
                    {
                        str2 += DatabaseAPI.Database
                            .Enhancements[MySet.Enhancements[MySet.SpecialBonus[index1].Special]].Name;
                    }

                    var str3 = str2 + RTF.Crlf();
                    for (var index2 = 0; index2 < MySet.SpecialBonus[index1].Index.Length; index2++)
                    {
                        if (MySet.SpecialBonus[index1].Index[index2] > -1)
                        {
                            if (index2 > 0)
                            {
                                str3 += ", ";
                            }

                            str3 += RTF.Color(RTF.ElementID.Invention) + DatabaseAPI.Database
                                .Power[MySet.SpecialBonus[index1].Index[index2]].PowerName;
                        }
                    }

                    str1 = str3 + RTF.Crlf() + "   " + RTF.Italic(MySet.GetEffectString(index1, true)) + RTF.Crlf();
                }

                if (MySet.SpecialBonus[index1].Index.Length > 0)
                {
                    str1 += RTF.Crlf();
                }
            }

            rtbBonus.Rtf = str1.Trim() + RTF.EndRTF();
        }

        private void DisplayIcon()
        {
            if (!string.IsNullOrWhiteSpace(MySet.Image))
            {
                var img = MySet.Image;
                string path;
                if (File.Exists(Path.Combine(AssetManager.GetEnhancementsPath(), img)))
                {
                    path = Path.Combine(AssetManager.GetEnhancementsPath(), img);
                }
                else if (File.Exists(Path.Combine(AssetManager.GetDbEnhancementsPath(), img)))
                {
                    path = Path.Combine(AssetManager.GetDbEnhancementsPath(), img);
                }
                else
                {
                    // If the specific image can't be found, we'll fall back to the cached Unknown icon.
                    path = null;
                }

                // Use the found image path, or the cached Unknown icon as a fallback.
                using var imageToDraw = (path != null) ? new ExtendedBitmap(path) : AssetManager.UnknownIcon;
                using var canvas = new ExtendedBitmap(48, 48);

                if (canvas.Graphics != null && imageToDraw?.Bitmap != null)
                {
                    if (AssetManager.TryGetSetBorderBitmap(MySet, out var borderImage) && borderImage?.Bitmap != null)
                    {
                        canvas.Graphics.DrawImage(borderImage.Bitmap, canvas.Graphics.ClipBounds);
                    }

                    DbEditorIconLayout.DrawImageAspectFit(canvas.Graphics, imageToDraw.Bitmap, Rectangle.Truncate(canvas.Graphics.ClipBounds));
                    btnImage.Image = new Bitmap(canvas.Bitmap);
                }
                btnImage.Text = MySet.Image;
            }
            else
            {
                // This is the case for a new set with no image assigned yet.
                using var canvas = new ExtendedBitmap(48, 48);
                if (canvas.Graphics == null) return;

                if (AssetManager.TryGetSetBorderBitmap(MySet, out var borderImage) && borderImage?.Bitmap != null)
                {
                    canvas.Graphics.DrawImage(borderImage.Bitmap, canvas.Graphics.ClipBounds);
                }

                btnImage.Image = new Bitmap(canvas.Bitmap);
                btnImage.Text = @"Select Image";
            }
        }

        private void DisplaySetData()
        {
            DisplaySetIcons();
            DisplayIcon();
            txtNameFull.Text = MySet.DisplayName;
            txtNameShort.Text = MySet.ShortName;
            txtDesc.Text = MySet.Desc;
            txtInternal.Text = MySet.Uid;
            SetMinLevel(MySet.LevelMin + 1);
            SetMaxLevel(MySet.LevelMax + 1);
            udMaxLevel.Minimum = udMinLevel.Value;
            udMinLevel.Maximum = udMaxLevel.Value;
            cbSetType.SelectedIndex = MySet.SetType;
            btnImage.Text = MySet.Image;
            DisplayBonusText();
            DisplayBonus();
        }

        private void DisplaySetIcons()
        {
            //FillImageList();
            var items = new string[2];
            lvEnh.BeginUpdate();
            lvEnh.Items.Clear();
            FillImageList();
            for (var imageIndex = 0; imageIndex < MySet.Enhancements.Length; imageIndex++)
            {
                var enhancement = DatabaseAPI.Database.Enhancements[MySet.Enhancements[imageIndex]];
                items[0] = $"{enhancement.Name} ({enhancement.ShortName})";
                items[1] = "";
                foreach (var enh in enhancement.ClassID)
                {
                    if (!string.IsNullOrWhiteSpace(items[1]))
                    {
                        var strArray1 = items;
                        var num3 = 1;
                        string[] strArray2;
                        IntPtr index2;
                        (strArray2 = strArray1)[(int) (index2 = (IntPtr) num3)] = strArray2[(int) index2] + ",";
                    }

                    var strArray3 = items;
                    var num4 = 1;
                    string[] strArray4;
                    IntPtr index3;
                    (strArray4 = strArray3)[(int) (index3 = (IntPtr) num4)] = strArray4[(int) index3] +
                                                                              DatabaseAPI.Database
                                                                                  .EnhancementClasses[
                                                                                      enh]
                                                                                  .ShortName;
                }

                lvEnh.Items.Add(new ListViewItem(items, imageIndex));
            }

            lvEnh.EndUpdate();
        }

        private void FillBonusCombos()
        {
            cbSlotCount.BeginUpdate();
            cbSlotCount.Items.Clear();
            for (var index = 0; index < MySet.Enhancements.Length - 1; index++)
            {
                cbSlotCount.Items.Add($"{index + 2} Enhancements");
            }

            var num2 = MySet.Enhancements.Length - 1;
            foreach (var idx in MySet.Enhancements)
            {
                cbSlotCount.Items.Add(DatabaseAPI.Database.Enhancements[idx].Name);
            }

            if (cbSlotCount.Items.Count > 0)
            {
                cbSlotCount.SelectedIndex = 0;
            }

            cbSlotCount.EndUpdate();
        }

        private void FillBonusList()
        {
            lvBonusList.BeginUpdate();
            lvBonusList.Items.Clear();
            lvBonusList.SelectedIndices.Clear();
            var items = new string[2];
            foreach (var b in _setBonusList)
            {
                items[1] = "";
                if (DatabaseAPI.Database.Power[b].Effects.Length > 0)
                {
                    items[1] = DatabaseAPI.Database.Power[b].Effects[0].BuildEffectStringShort(false, true);
                }

                items[0] = $"{DatabaseAPI.Database.Power[b].PowerName}{(DatabaseAPI.Database.Power[b].FullName.ToLowerInvariant().Contains("pvp") ? " [PvP]" : "")}";
                if (items[0].ToUpper(CultureInfo.InvariantCulture).Contains(txtBonusFilter.Text.ToUpper(CultureInfo.InvariantCulture)))
                {
                    lvBonusList.Items.Add(new ListViewItem(items)
                    {
                        Tag = b
                    });
                }
            }

            lvBonusList.Sort();
            lvBonusList.EndUpdate();
        }

        private void FillComboBoxes()
        {
            var names = DatabaseAPI.Database.SetTypes.Select(setType => setType.ShortName).ToList();
            cbSetType.BeginUpdate();
            cbSetType.Items.Clear();
            cbSetType.Items.AddRange(names.ToArray<object>());
            cbSetType.EndUpdate();
        }

        private void FillImageList()
        {
            var imageSize1 = ilEnh.ImageSize;
            var width1 = imageSize1.Width;
            imageSize1 = ilEnh.ImageSize;
            var height1 = imageSize1.Height;
            using var extendedBitmap = new ExtendedBitmap(width1, height1);
            if (extendedBitmap.Graphics == null) return;

            ilEnh.Images.Clear();
            foreach (var enhIndex in MySet.Enhancements)
            {
                var enhancement = DatabaseAPI.Database.Enhancements[enhIndex];
                if (enhancement.ImageIdx > -1)
                {
                    try
                    {
                        var gfxGrade = AssetManager.ToGfxGrade(enhancement.TypeID);
                        extendedBitmap.Graphics.Clear(Color.Transparent);
                        var graphics = extendedBitmap.Graphics;
                        var destRect = new Rectangle(0, 0, width1, height1);

                        AssetManager.DrawEnhancementAt(graphics, destRect, enhancement.ImageIdx, gfxGrade);

                        if (extendedBitmap.Bitmap != null)
                        {
                            ilEnh.Images.Add(extendedBitmap.Bitmap);
                        }
                    }
                    catch (Exception)
                    {
                        // Use the pre-cached UnknownPowerset bitmap directly
                        if (AssetManager.UnknownIcon?.Bitmap != null)
                        {
                            ilEnh.Images.Add(new Bitmap(AssetManager.UnknownIcon.Bitmap));
                        }
                    }
                }
                else
                {
                    var images = ilEnh.Images;
                    var imageSize2 = ilEnh.ImageSize;
                    var width2 = imageSize2.Width;
                    imageSize2 = ilEnh.ImageSize;
                    var height2 = imageSize2.Height;
                    var bitmap = new Bitmap(width2, height2);
                    images.Add(bitmap);
                }
            }
        }

        private void frmSetEdit_Load(object? sender, EventArgs e)
        {
            _setBonusList = DatabaseAPI.NidPowers("set_bonus.set_bonus");
            if (MySet.Bonus.Length < 1)
            {
                MySet.InitBonus();
            }

            FillComboBoxes();
            FillBonusCombos();
            FillBonusList();
            DisplaySetData();
            _loading = false;
            DisplayBonus();
        }

        private bool IsBonus()
        {
            return (cbSlotCount.SelectedIndex > -1) & (cbSlotCount.SelectedIndex < MySet.Enhancements.Length - 1);
        }

        private bool IsSpecial()
        {
            return (cbSlotCount.SelectedIndex >= MySet.Enhancements.Length - 1) & (cbSlotCount.SelectedIndex <
                MySet.Enhancements.Length + MySet.Enhancements.Length - 1);
        }

        private void TxtBonusFilter_TextChanged(object sender, EventArgs e)
        {
            FillBonusList();
        }
    }
}
