using System.ComponentModel;
using System.Drawing.Drawing2D;
using Microsoft.DotNet.DesignTools.Designers;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

public enum MidsSettingsInputPreview
{
    Toggle,
    DropDown,
    Number,
    Button,
    Value,
    ActionGroup,
    Segmented,
    TextBox,
    List
}

/// <summary>
/// A designer-owned Settings row. Its copy and input geometry are serialized by
/// the WinForms designer; runtime code only installs the bound input control.
/// </summary>
[DefaultProperty(nameof(Title))]
[Designer(typeof(ParentControlDesigner))]
[ToolboxItem(true)]
public sealed class MidsSettingsRow : Panel
{
    private readonly Label _titleLabel;
    private readonly Label _descriptionLabel;
    private readonly Panel _inputHost;
    private readonly InputPreviewSurface _preview;
    private Control? _designerInput;
    private string _title = "Setting";
    private string _description = "Setting description";
    private int _inputWidth = 190;
    private bool _stacked;
    private bool _showCopy = true;
    private bool _runtimeOwnsCopy;

    [Category("Settings")]
    [DefaultValue("Setting")]
    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            _titleLabel.Text = _title;
            AccessibleName = _title;
        }
    }

    [Category("Settings")]
    [DefaultValue("Setting description")]
    public string Description
    {
        get => _description;
        set
        {
            _description = value ?? string.Empty;
            _descriptionLabel.Text = _description;
        }
    }

    [Category("Settings")]
    [DefaultValue(190)]
    public int InputWidth
    {
        get => _inputWidth;
        set
        {
            _inputWidth = Math.Max(58, value);
            PerformLayout();
        }
    }

    [Category("Settings")]
    [DefaultValue(false)]
    public bool Stacked
    {
        get => _stacked;
        set
        {
            _stacked = value;
            PerformLayout();
        }
    }

    [Category("Settings")]
    [DefaultValue(true)]
    public bool ShowCopy
    {
        get => _showCopy;
        set
        {
            _showCopy = value;
            _titleLabel.Visible = value;
            _descriptionLabel.Visible = value;
            PerformLayout();
        }
    }

    [Category("Settings")]
    [Description("When enabled, runtime state may replace the designer-authored title and description.")]
    [DefaultValue(false)]
    public bool RuntimeOwnsCopy
    {
        get => _runtimeOwnsCopy;
        set => _runtimeOwnsCopy = value;
    }

    [Category("Settings")]
    [DefaultValue(MidsSettingsInputPreview.Toggle)]
    public MidsSettingsInputPreview Preview
    {
        get => _preview.Preview;
        set
        {
            _preview.Preview = value;
            _preview.Invalidate();
        }
    }

    [Browsable(false)]
    public bool RuntimeBound { get; private set; }

    [Browsable(false)]
    public Rectangle CopyBounds => Rectangle.Union(_titleLabel.Bounds, _descriptionLabel.Bounds);

    [Browsable(false)]
    public Rectangle InputBounds => _inputHost.Bounds;

    [Browsable(false)]
    public Panel InputHost => _inputHost;

    [Browsable(false)]
    public IEnumerable<Control> DesignerInputControls => DesignerInputs();

    public MidsSettingsRow()
    {
        Height = 48;
        Margin = Padding.Empty;
        Padding = Padding.Empty;
        Tag = "setting-row";
        BackColor = Color.Transparent;

        _titleLabel = new Label
        {
            AutoEllipsis = true,
            Font = new Font("Segoe UI", 9.25f),
            Height = 19,
            Text = _title,
            UseMnemonic = false,
            BackColor = Color.Transparent,
            ForeColor = ThemeManager.DesignTime.Settings!.Text
        };
        _descriptionLabel = new Label
        {
            AutoEllipsis = true,
            Font = new Font("Segoe UI", 8.25f),
            Height = 18,
            Text = _description,
            UseMnemonic = false,
            Tag = "muted",
            BackColor = Color.Transparent,
            ForeColor = ThemeManager.DesignTime.Settings!.MutedText
        };
        _inputHost = new Panel
        {
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            Tag = "setting-input",
            BackColor = Color.Transparent
        };
        _preview = new InputPreviewSurface { Dock = DockStyle.Fill };
        _inputHost.Controls.Add(_preview);
        _inputHost.ControlAdded += (_, e) =>
        {
            if (!ReferenceEquals(e.Control, _preview)) _preview.Visible = false;
        };
        _inputHost.ControlRemoved += (_, _) =>
        {
            _preview.Visible = _inputHost.Controls.Cast<Control>().All(control => ReferenceEquals(control, _preview));
        };
        Controls.Add(_titleLabel);
        Controls.Add(_descriptionLabel);
        Controls.Add(_inputHost);
    }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        if (!IsInternalControl(e.Control))
        {
            _preview.Visible = false;
            e.Control.BringToFront();
        }
        PerformLayout();
    }

    protected override void OnControlRemoved(ControlEventArgs e)
    {
        base.OnControlRemoved(e);
        if (!IsInternalControl(e.Control) && !DesignerInputs().Any())
            _preview.Visible = _inputHost.Controls.Cast<Control>()
                .All(control => ReferenceEquals(control, _preview));
        PerformLayout();
    }

    internal void Bind(string title, string description, Control input, bool stacked)
    {
        _designerInput ??= DesignerInputs().FirstOrDefault();
        if (_designerInput is null || _runtimeOwnsCopy)
        {
            Title = title;
            Description = description;
        }
        Stacked = stacked;
        RuntimeBound = true;
        if (_designerInput is not null && !ReferenceEquals(_designerInput, input))
            CopyVisualBlueprint(_designerInput, input);
        if (_designerInput is not null && ReferenceEquals(_designerInput.Parent, this))
            Controls.Remove(_designerInput);
        _inputHost.Controls.Clear();
        _inputHost.Controls.Add(input);
        input.Margin = Padding.Empty;
        LayoutInput(input);
        input.SizeChanged += (_, _) => LayoutInput(input);
        _inputHost.SizeChanged += (_, _) => LayoutInput(input);
        PerformLayout();
    }

    internal void BindSurface(Control input)
    {
        ShowCopy = false;
        Stacked = true;
        RuntimeBound = true;
        _designerInput ??= DesignerInputs().FirstOrDefault();
        if (_designerInput is not null && !ReferenceEquals(_designerInput, input))
            CopyVisualBlueprint(_designerInput, input);
        if (_designerInput is not null && ReferenceEquals(_designerInput.Parent, this))
            Controls.Remove(_designerInput);
        _inputHost.Controls.Clear();
        _inputHost.Controls.Add(input);
        input.Margin = Padding.Empty;
        input.Dock = DockStyle.Fill;
        PerformLayout();
    }

    internal void ResetRuntimeBinding()
    {
        foreach (Control control in _inputHost.Controls.Cast<Control>().ToArray())
        {
            _inputHost.Controls.Remove(control);
            if (!ReferenceEquals(control, _preview) && !ReferenceEquals(control, _designerInput)) control.Dispose();
        }
        if (_designerInput is not null)
        {
            if (_designerInput.Parent is not null)
                _designerInput.Parent.Controls.Remove(_designerInput);
            Controls.Add(_designerInput);
        }
        else
        {
            _inputHost.Controls.Add(_preview);
            _preview.Dock = DockStyle.Fill;
        }
        RuntimeBound = false;
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        // Control.SetBounds can trigger layout while the base constructor is still
        // applying Height. The out-of-process WinForms designer instantiates this
        // path aggressively, before the row's child controls have been assigned.
        if (_titleLabel is null || _descriptionLabel is null || _inputHost is null)
            return;
        var scale = Math.Max(1f, DeviceDpi / 96f);
        var gap = Math.Max(16, (int)Math.Round(24 * scale));
        if (!_showCopy)
        {
            _titleLabel.Bounds = Rectangle.Empty;
            _descriptionLabel.Bounds = Rectangle.Empty;
            _inputHost.Bounds = ClientRectangle;
        }
        else if (_stacked)
        {
            _titleLabel.Bounds = new Rectangle(0, 1, Math.Max(1, ClientSize.Width), 19);
            _descriptionLabel.Bounds = new Rectangle(0, 21, Math.Max(1, ClientSize.Width), 18);
            _inputHost.Bounds = new Rectangle(0, 44, Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height - 44));
        }
        else
        {
            var maximumInput = Math.Max(58, ClientSize.Width - 176 - gap);
            var inputWidth = Math.Min(_inputWidth, maximumInput);
            var copyWidth = Math.Max(1, ClientSize.Width - inputWidth - gap);
            _titleLabel.Bounds = new Rectangle(0, 1, copyWidth, 19);
            _descriptionLabel.Bounds = new Rectangle(0, 21, copyWidth, 18);
            _inputHost.Bounds = new Rectangle(copyWidth + gap, 0, inputWidth, ClientSize.Height);
        }

        var designerInput = DesignerInputs().FirstOrDefault();
        if (designerInput is not null)
            LayoutDesignerInput(designerInput);

        var displayedInput = _inputHost.Controls.Cast<Control>()
            .FirstOrDefault(control => !ReferenceEquals(control, _preview));
        if (displayedInput is not null)
            LayoutInput(displayedInput);
    }

    private IEnumerable<Control> DesignerInputs() =>
        Controls.Cast<Control>().Where(control => !IsInternalControl(control));

    private bool IsInternalControl(Control control) =>
        ReferenceEquals(control, _titleLabel) ||
        ReferenceEquals(control, _descriptionLabel) ||
        ReferenceEquals(control, _inputHost);

    private void LayoutDesignerInput(Control input)
    {
        input.Dock = DockStyle.None;
        if (_stacked)
        {
            input.Bounds = _inputHost.Bounds;
            return;
        }

        input.Width = Math.Max(1, _inputHost.ClientSize.Width);
        input.Left = _inputHost.Left;
        input.Top = _inputHost.Top + Math.Max(0, (_inputHost.ClientSize.Height - input.Height) / 2);
    }

    private void LayoutInput(Control input)
    {
        if (_stacked || input.Dock == DockStyle.Fill)
        {
            input.Dock = DockStyle.Fill;
            return;
        }

        // InputWidth belongs to the row and defines the responsive input column.
        // Fill that column so a wide serialized dropdown/segmented control cannot
        // paint beyond its host and appear to overlap the setting copy.
        input.Width = Math.Max(1, _inputHost.ClientSize.Width);
        input.Left = 0;
        input.Top = Math.Max(0, (_inputHost.ClientSize.Height - input.Height) / 2);
    }

    private static void CopyVisualBlueprint(Control blueprint, Control target)
    {
        target.Size = blueprint.Size;
        target.Dock = blueprint.Dock;
        target.Anchor = blueprint.Anchor;
        target.Margin = blueprint.Margin;
        target.Padding = blueprint.Padding;
        target.Font = blueprint.Font;
        target.AutoSize = blueprint.AutoSize;
        target.MinimumSize = blueprint.MinimumSize;
        target.MaximumSize = blueprint.MaximumSize;
        target.TabIndex = blueprint.TabIndex;

        if (blueprint is MidsSettingsButton sourceButton && target is MidsSettingsButton targetButton)
        {
            targetButton.Role = sourceButton.Role;
            targetButton.TextAlign = sourceButton.TextAlign;
        }

        if (blueprint is Label sourceLabel && target is Label targetLabel)
        {
            targetLabel.TextAlign = sourceLabel.TextAlign;
            targetLabel.AutoEllipsis = sourceLabel.AutoEllipsis;
        }

        if (blueprint is TextBox sourceTextBox && target is TextBox targetTextBox)
        {
            targetTextBox.BorderStyle = sourceTextBox.BorderStyle;
            targetTextBox.Multiline = sourceTextBox.Multiline;
            targetTextBox.ReadOnly = sourceTextBox.ReadOnly;
            targetTextBox.TextAlign = sourceTextBox.TextAlign;
        }

        if (blueprint is FlowLayoutPanel sourceFlow && target is FlowLayoutPanel targetFlow)
        {
            targetFlow.FlowDirection = sourceFlow.FlowDirection;
            targetFlow.WrapContents = sourceFlow.WrapContents;
            targetFlow.AutoSizeMode = sourceFlow.AutoSizeMode;
        }

        if (blueprint is TableLayoutPanel sourceTable && target is TableLayoutPanel targetTable)
        {
            targetTable.GrowStyle = sourceTable.GrowStyle;
            targetTable.ColumnCount = sourceTable.ColumnCount;
            targetTable.RowCount = sourceTable.RowCount;
            targetTable.ColumnStyles.Clear();
            foreach (ColumnStyle style in sourceTable.ColumnStyles)
                targetTable.ColumnStyles.Add(new ColumnStyle(style.SizeType, style.Width));
            targetTable.RowStyles.Clear();
            foreach (RowStyle style in sourceTable.RowStyles)
                targetTable.RowStyles.Add(new RowStyle(style.SizeType, style.Height));
        }

        var sourceChildren = blueprint.Controls.Cast<Control>().ToArray();
        var targetChildren = target.Controls.Cast<Control>().ToArray();
        for (var index = 0; index < Math.Min(sourceChildren.Length, targetChildren.Length); index++)
        {
            if (sourceChildren[index].GetType() == targetChildren[index].GetType())
            {
                CopyVisualBlueprint(sourceChildren[index], targetChildren[index]);
                if (blueprint is TableLayoutPanel sourceLayout && target is TableLayoutPanel targetLayout)
                {
                    targetLayout.SetCellPosition(targetChildren[index], sourceLayout.GetCellPosition(sourceChildren[index]));
                    targetLayout.SetColumnSpan(targetChildren[index], sourceLayout.GetColumnSpan(sourceChildren[index]));
                    targetLayout.SetRowSpan(targetChildren[index], sourceLayout.GetRowSpan(sourceChildren[index]));
                }
            }
        }
    }

    private sealed class InputPreviewSurface : Control
    {
        public MidsSettingsInputPreview Preview { get; set; }

        public InputPreviewSurface()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var palette = (ThemeManager.CurrentTheme ?? ThemeManager.DesignTime).Settings!;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var height = Math.Min(32, Math.Max(20, ClientSize.Height - 8));
            var y = Math.Max(0, (ClientSize.Height - height) / 2);
            var bounds = new Rectangle(0, y, Math.Max(1, ClientSize.Width - 1), height);
            using var inputBrush = new SolidBrush(palette.Input);
            using var borderPen = new Pen(palette.Border);
            using var textBrush = new SolidBrush(palette.MutedText);
            using var accentBrush = new SolidBrush(palette.AccentStrong);
            using var font = new Font("Segoe UI", 8.25f);

            if (Preview == MidsSettingsInputPreview.Toggle)
            {
                bounds = new Rectangle(Math.Max(0, ClientSize.Width - 58), Math.Max(0, (ClientSize.Height - 22) / 2), 58, 22);
                using var path = Rounded(bounds, 11);
                e.Graphics.FillPath(accentBrush, path);
                e.Graphics.DrawPath(borderPen, path);
                e.Graphics.FillEllipse(Brushes.White, bounds.Right - 19, bounds.Top + 3, 16, 16);
                return;
            }

            if (Preview == MidsSettingsInputPreview.ActionGroup)
            {
                var buttonWidth = Math.Max(48, (bounds.Width - 16) / 3);
                for (var index = 0; index < 3; index++)
                {
                    var button = new Rectangle(bounds.Left + index * (buttonWidth + 8), bounds.Top, buttonWidth, bounds.Height);
                    e.Graphics.FillRectangle(inputBrush, button);
                    e.Graphics.DrawRectangle(borderPen, button);
                }
                return;
            }

            if (Preview == MidsSettingsInputPreview.Segmented)
            {
                e.Graphics.FillRectangle(inputBrush, bounds);
                e.Graphics.DrawRectangle(borderPen, bounds);
                var segmentWidth = Math.Max(1, bounds.Width / 3);
                e.Graphics.FillRectangle(accentBrush, new Rectangle(bounds.Left, bounds.Top, segmentWidth, bounds.Height));
                e.Graphics.DrawLine(borderPen, bounds.Left + segmentWidth, bounds.Top, bounds.Left + segmentWidth, bounds.Bottom);
                e.Graphics.DrawLine(borderPen, bounds.Left + segmentWidth * 2, bounds.Top, bounds.Left + segmentWidth * 2, bounds.Bottom);
                return;
            }

            if (Preview == MidsSettingsInputPreview.List)
            {
                bounds = new Rectangle(0, 0, Math.Max(1, ClientSize.Width - 1), Math.Max(1, ClientSize.Height - 1));
                e.Graphics.FillRectangle(inputBrush, bounds);
                e.Graphics.DrawRectangle(borderPen, bounds);
                for (var line = 16; line < bounds.Height; line += 28)
                    e.Graphics.DrawLine(borderPen, 8, line, Math.Max(8, bounds.Right - 8), line);
                return;
            }

            e.Graphics.FillRectangle(inputBrush, bounds);
            e.Graphics.DrawRectangle(borderPen, bounds);
            var previewText = Preview switch
            {
                MidsSettingsInputPreview.DropDown => "Select…        ▼",
                MidsSettingsInputPreview.Number => "10                 ▲",
                MidsSettingsInputPreview.Button => "Action",
                MidsSettingsInputPreview.Value => "Current value",
                MidsSettingsInputPreview.TextBox => "Text value",
                _ => string.Empty
            };
            TextRenderer.DrawText(e.Graphics, previewText, font, bounds, palette.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
        }

        private static GraphicsPath Rounded(Rectangle bounds, int radius)
        {
            var path = new GraphicsPath();
            var diameter = radius * 2;
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
