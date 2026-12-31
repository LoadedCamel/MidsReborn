using Mids_Reborn.Core.Base.Master_Classes;
using Mids_Reborn.UI.Controls;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Forms.Controls
{
    public partial class MessageBoxEx : Form
    {
        public enum MessageBoxExButtons
        {
            Ok,
            OkayCancel,
            YesNo,
            YesNoCancel
        }

        public enum MessageBoxExIcon
        {
            Error,
            Information,
            Protected,
            Question,
            Warning
        }

        private readonly Dictionary<MessageBoxExIcon, Bitmap> _icons = new()
        {
            { MessageBoxExIcon.Error, SystemIcons.Error.ToBitmap() },
            { MessageBoxExIcon.Information, SystemIcons.Information.ToBitmap() },
            { MessageBoxExIcon.Protected, SystemIcons.Shield.ToBitmap() },
            { MessageBoxExIcon.Question, SystemIcons.Question.ToBitmap() },
            { MessageBoxExIcon.Warning, SystemIcons.Warning.ToBitmap() }
        };

        private string? _message;
        public string? Message
        {
            get => _message;
            set
            {
                _message = value;
                messageText.Text = _message;
            }
        }

        private string? _title;
        public string? Title
        {
            get => _title;
            set
            {
                _title = value;
                titleText.Text = string.IsNullOrWhiteSpace(_title) ? "Mids Reborn" : _title;
                Text = titleText.Text;
            }
        }

        private MessageBoxExButtons _buttons;
        public MessageBoxExButtons Buttons
        {
            get => _buttons;
            set
            {
                _buttons = value;
                InitializeButtons(_buttons);
            }
        }

        private MessageBoxExIcon _icon;
        public MessageBoxExIcon MessageBoxIcon
        {
            get => _icon;
            private init
            {
                _icon = value;
                iconImage.Image = _icons[_icon];
            }
        }

        private bool ShowIgnore { get; set; }
        private bool CenterParent { get; set; }
        private bool _positionInitialized;
        private Point _dragOrigin;
        private bool _dragging;

        public MessageBoxEx(string title, string message, MessageBoxExButtons buttons,
            MessageBoxExIcon icon = MessageBoxExIcon.Information, bool centerParent = false, bool showIgnore = false)
        {
            InitializeComponent();
            foreach (var dragSurface in new Control[] { titlePanel, titleText })
            {
                dragSurface.MouseDown += TitleMouseDown;
                dragSurface.MouseMove += TitleMouseMove;
                dragSurface.MouseUp += TitleMouseUp;
            }
            ThemeManager.ThemeChanged += ApplyTheme;
            Title = title;
            Message = message;
            Buttons = buttons;
            MessageBoxIcon = icon;
            CenterParent = centerParent;
            ShowIgnore = showIgnore;
            ApplyTheme();
        }

        public MessageBoxEx(string message, MessageBoxExButtons buttons,
            MessageBoxExIcon icon = MessageBoxExIcon.Information, bool centerParent = false, bool showIgnore = false)
            : this("Mids Reborn", message, buttons, icon, centerParent, showIgnore)
        {
        }

        public void SetButtonLabels(string? primaryText = null, string? secondaryText = null,
            string? cancelText = null)
        {
            if (!string.IsNullOrWhiteSpace(primaryText)) btnOkay.Text = primaryText;
            if (!string.IsNullOrWhiteSpace(secondaryText)) btnSecondary.Text = secondaryText;
            if (!string.IsNullOrWhiteSpace(cancelText)) btnCancel.Text = cancelText;
            LayoutButtons();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            chkIgnore.Visible = ShowIgnore;
            chkIgnore.Enabled = ShowIgnore;
            FitToMessage();
            InitializePosition();
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            if (!_positionInitialized || WindowState != FormWindowState.Normal) return;
            if (MidsContext.Config is { } config) config.MessageBoxLocation = Location;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings;
            using var pen = new Pen(palette.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, ClientSize.Width - 1), Math.Max(0, ClientSize.Height - 1));
        }

        private void InitializeButtons(MessageBoxExButtons messageBoxButtons)
        {
            ConfigureButton(btnOkay, true, "OK", DialogResult.OK, MidsSettingsButtonRole.Primary);
            ConfigureButton(btnSecondary, false, "No", DialogResult.No, MidsSettingsButtonRole.Secondary);
            ConfigureButton(btnCancel, false, "Cancel", DialogResult.Cancel, MidsSettingsButtonRole.Secondary);
            AcceptButton = btnOkay;
            CancelButton = null;

            switch (messageBoxButtons)
            {
                case MessageBoxExButtons.Ok:
                    break;
                case MessageBoxExButtons.OkayCancel:
                    ConfigureButton(btnCancel, true, "Cancel", DialogResult.Cancel, MidsSettingsButtonRole.Secondary);
                    CancelButton = btnCancel;
                    break;
                case MessageBoxExButtons.YesNo:
                    ConfigureButton(btnOkay, true, "Yes", DialogResult.Yes, MidsSettingsButtonRole.Primary);
                    ConfigureButton(btnSecondary, true, "No", DialogResult.No, MidsSettingsButtonRole.Secondary);
                    CancelButton = btnSecondary;
                    break;
                case MessageBoxExButtons.YesNoCancel:
                    ConfigureButton(btnOkay, true, "Yes", DialogResult.Yes, MidsSettingsButtonRole.Primary);
                    ConfigureButton(btnSecondary, true, "No", DialogResult.No, MidsSettingsButtonRole.Secondary);
                    ConfigureButton(btnCancel, true, "Cancel", DialogResult.Cancel, MidsSettingsButtonRole.Secondary);
                    CancelButton = btnCancel;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(messageBoxButtons), messageBoxButtons, null);
            }

            LayoutButtons();
        }

        private static void ConfigureButton(MidsSettingsButton button, bool visible, string text,
            DialogResult result, MidsSettingsButtonRole role)
        {
            button.Visible = visible;
            button.Enabled = visible;
            button.Text = text;
            button.DialogResult = result;
            button.Role = role;
        }

        private void FitToMessage()
        {
            var workingArea = Screen.FromControl(this).WorkingArea;
            var width = Math.Min(ClientSize.Width, Math.Max(320, workingArea.Width - 32));
            ClientSize = new Size(width, ClientSize.Height);
            PerformLayout();

            var proposedWidth = Math.Max(180, messageText.ClientSize.Width);
            var measured = TextRenderer.MeasureText(messageText.Text, messageText.Font,
                new Size(proposedWidth, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
            var bodyHeight = Math.Max(messagePanel.MinimumSize.Height,
                measured.Height + messagePanel.Padding.Vertical + 4);
            var maximumBody = Math.Max(messagePanel.MinimumSize.Height,
                (int)(workingArea.Height * 0.45) - titlePanel.Height - footerPanel.Height);
            bodyHeight = Math.Min(bodyHeight, maximumBody);
            ClientSize = new Size(width, titlePanel.Height + bodyHeight + footerPanel.Height + Padding.Vertical);
            LayoutButtons();
        }

        private void InitializePosition()
        {
            var saved = MidsContext.Config?.MessageBoxLocation;
            if (saved.HasValue)
            {
                StartPosition = FormStartPosition.Manual;
                var constrained = ConstrainToWorkingArea(saved.Value);
                Location = constrained;
                if (constrained != saved.Value && MidsContext.Config is { } config)
                {
                    config.MessageBoxLocation = constrained;
                }
            }
            else if (CenterParent && Owner is not null)
            {
                CenterToParent();
            }
            else
            {
                CenterToScreen();
            }

            _positionInitialized = true;
        }

        private Point ConstrainToWorkingArea(Point requested)
        {
            var area = Screen.FromPoint(requested).WorkingArea;
            return new Point(
                Math.Clamp(requested.X, area.Left, Math.Max(area.Left, area.Right - Width)),
                Math.Clamp(requested.Y, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        }

        private void TitleMouseDown(object? sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _dragOrigin = e.Location;
            _dragging = true;
        }

        private void TitleMouseMove(object? sender, MouseEventArgs e)
        {
            if (!_dragging || e.Button != MouseButtons.Left) return;
            Location = new Point(Left + e.X - _dragOrigin.X, Top + e.Y - _dragOrigin.Y);
        }

        private void TitleMouseUp(object? sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) _dragging = false;
        }

        private void FooterPanel_Resize(object? sender, EventArgs e) => LayoutButtons();

        private void LayoutButtons()
        {
            if (footerPanel is null) return;
            var right = footerPanel.ClientSize.Width - 14;
            foreach (var button in new[] { btnCancel, btnSecondary, btnOkay })
            {
                if (!button.Enabled) continue;
                button.Left = right - button.Width;
                button.Top = Math.Max(1, (footerPanel.ClientSize.Height - button.Height) / 2);
                right = button.Left - 8;
            }
        }

        private void ApplyTheme()
        {
            if (IsDisposed) return;
            var theme = ThemeManager.CurrentTheme ?? ThemeManager.DesignTime;
            var palette = theme.Settings;
            var dataView = theme.DataView;
            BackColor = palette.Border;
            ForeColor = palette.Text;
            mainPanel.BackColor = dataView.Background;
            titlePanel.BackColor = dataView.HeaderTop;
            titleText.BackColor = Color.Transparent;
            titleText.ForeColor = palette.Text;
            titleSeparator.BackColor = dataView.HeaderBottom;
            messagePanel.BackColor = dataView.Background;
            messageText.BackColor = Color.Transparent;
            messageText.ForeColor = palette.Text;
            footerPanel.BackColor = palette.Page;
            footerSeparator.BackColor = palette.Border;
            chkIgnore.BackColor = palette.Page;
            chkIgnore.ForeColor = palette.MutedText;
            Invalidate(true);
        }

        private void BtnOkay_Click(object sender, EventArgs e)
        {
            DialogResult = chkIgnore.Checked ? DialogResult.Ignore : btnOkay.DialogResult;
            Close();
        }

        private void BtnSecondary_Click(object sender, EventArgs e)
        {
            DialogResult = btnSecondary.DialogResult;
            Close();
        }

        private void BtnCancel_Click(object sender, EventArgs e)
        {
            DialogResult = btnCancel.DialogResult;
            Close();
        }

        public static DialogResult ShowDialog(string message, string title, MessageBoxExButtons buttons,
            MessageBoxExIcon icon = MessageBoxExIcon.Information, bool showIgnore = false,
            string? primaryText = null, string? secondaryText = null, string? cancelText = null)
        {
            using var msgBox = new MessageBoxEx(title, message, buttons, icon, showIgnore: showIgnore);
            msgBox.SetButtonLabels(primaryText, secondaryText, cancelText);
            return msgBox.ShowDialog();
        }

        public static DialogResult ShowDialog(IWin32Window owner, string message, string title,
            MessageBoxExButtons buttons, MessageBoxExIcon icon = MessageBoxExIcon.Information,
            bool centerToParent = false, bool showIgnore = false, string? primaryText = null,
            string? secondaryText = null, string? cancelText = null)
        {
            using var msgBox = new MessageBoxEx(title, message, buttons, icon, centerToParent, showIgnore);
            msgBox.SetButtonLabels(primaryText, secondaryText, cancelText);
            return msgBox.ShowDialog(owner);
        }

        public static void Show(string message, string title, MessageBoxExButtons buttons,
            MessageBoxExIcon icon = MessageBoxExIcon.Information, bool showIgnore = false)
        {
            var msgBox = new MessageBoxEx(title, message, buttons, icon, showIgnore: showIgnore) { TopMost = true };
            msgBox.Show();
        }

        public static void Show(IWin32Window owner, string message, string title, MessageBoxExButtons buttons,
            MessageBoxExIcon icon = MessageBoxExIcon.Information, bool centerToParent = false, bool showIgnore = false)
        {
            var msgBox = new MessageBoxEx(title, message, buttons, icon, centerToParent, showIgnore) { TopMost = true };
            msgBox.Show(owner);
        }
    }
}
