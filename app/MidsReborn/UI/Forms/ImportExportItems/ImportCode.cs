using Mids_Reborn.Core.Utils;
using Mids_Reborn.UI.Forms.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms.ImportExportItems
{
    public partial class ImportCode : Form
    {
        protected override void WndProc(ref Message message)
        {
            if (!ThemeManager.HandleToolResize(this, ref message)) base.WndProc(ref message);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ThemeManager.ThemeChanged -= ApplyToolTheme;
            base.Dispose(disposing);
        }

        internal DataClassifier.ClassificationResult ImportClassificationResult { get; private set; }

        public ImportCode()
        {
            InitializeComponent();
            Icon = MRBResourceLib.Resources.MRB_Icon_Concept;
            ThemeManager.ThemeChanged += ApplyToolTheme;
            ApplyToolTheme();
            Shown += (_, _) => tbChunkBox.Focus();
            tbChunkBox.TextChanged += (_, _) => importStatus.Text = string.Empty;
            tbChunkBox.AllowDrop = true;
            tbChunkBox.DragEnter += (_, args) =>
            {
                args.Effect = TryGetTextFile(args.Data, out var ignoredPath) ? DragDropEffects.Copy : DragDropEffects.None;
            };
            tbChunkBox.DragDrop += (_, args) =>
            {
                if (TryGetTextFile(args.Data, out var path)) LoadDatachunkFile(path);
            };
        }

        private void ApplyToolTheme()
        {
            if (!IsDisposed) ThemeManager.ApplyToolColors(this);
        }

        private void BrowseForDatachunk()
        {
            using var dialog = new OpenFileDialog
            {
                Title = "Open a datachunk text file",
                Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*"
            };
            if (dialog.ShowDialog(this) == DialogResult.OK) LoadDatachunkFile(dialog.FileName);
        }

        private void LoadDatachunkFile(string path)
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length > 4 * 1024 * 1024)
                    throw new InvalidDataException("The datachunk text file is missing or exceeds 4 MB.");
                tbChunkBox.Text = File.ReadAllText(path);
            }
            catch (Exception error)
            {
                MessageBoxEx.Show(error.Message, "Unable to open datachunk", MessageBoxEx.MessageBoxExButtons.Ok,
                    MessageBoxEx.MessageBoxExIcon.Error);
            }
        }

        private static bool TryGetTextFile(IDataObject? data, out string path)
        {
            path = string.Empty;
            if (data?.GetData(DataFormats.FileDrop) is not string[] { Length: 1 } files ||
                !files[0].EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) return false;
            path = files[0];
            return true;
        }

        private void BdImport_Click(object sender, EventArgs e)
        {
            var chunkData = tbChunkBox.Text.Trim();
            if (chunkData.Length == 0)
            {
                importStatus.Text = "Paste build data first.";
                tbChunkBox.Focus();
                return;
            }

            ImportClassificationResult = DataClassifier.ClassifyAndExtractData(chunkData);

            if (ImportClassificationResult.IsValid && ImportClassificationResult.Type != DataClassifier.DataType.UnkBase64)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
            else if (ImportClassificationResult is { IsValid: true, Type: DataClassifier.DataType.UnkBase64 })
            {
                var result = MessageBoxEx.ShowDialog("This may be a MBD chunk that is missing its header.\r\nDo you wish to import it anyways?", "Unknown Base64 detected!", MessageBoxEx.MessageBoxExButtons.YesNo, MessageBoxEx.MessageBoxExIcon.Warning);
                if (result == DialogResult.Yes)
                {
                    DialogResult = DialogResult.OK;
                    Close();
                }
                else
                {
                    DialogResult = DialogResult.None;
                }
            }
            else
            {
                MessageBoxEx.Show("Please double check the data chunk and try again.", "Invalid chunk data detected!", MessageBoxEx.MessageBoxExButtons.Ok, MessageBoxEx.MessageBoxExIcon.Error);
                DialogResult = DialogResult.None;
            }
        }
    }
}
