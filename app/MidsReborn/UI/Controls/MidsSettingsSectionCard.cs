using System.ComponentModel;
using Microsoft.DotNet.DesignTools.Designers;
using Mids_Reborn.UI.Theming;

namespace Mids_Reborn.UI.Controls;

/// <summary>
/// A Settings card whose setting rows are direct designer children. Keeping the
/// rows in the normal Controls collection is important for the VS 2022
/// out-of-process WinForms designer: every row is visible in Document Outline and
/// can be selected, added, removed, or reordered on the design surface.
/// </summary>
[DefaultProperty(nameof(Title))]
[Designer(typeof(ParentControlDesigner))]
[ToolboxItem(true)]
public sealed class MidsSettingsSectionCard : MidsCardPanel
{
    private readonly Label _titleLabel;
    private readonly Label _descriptionLabel;
    private string _title = "Section";
    private string _description = string.Empty;

    [Category("Settings")]
    [DefaultValue("Section")]
    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? string.Empty;
            _titleLabel.Text = _title;
            PerformLayout();
        }
    }

    [Category("Settings")]
    [DefaultValue("")]
    public string Description
    {
        get => _description;
        set
        {
            _description = value ?? string.Empty;
            _descriptionLabel.Text = _description;
            _descriptionLabel.Visible = !string.IsNullOrWhiteSpace(_description);
            PerformLayout();
        }
    }

    [Category("Settings")]
    [DefaultValue(false)]
    public bool FullWidth { get; set; }

    [Browsable(false)]
    public IEnumerable<MidsSettingsRow> SettingRows => Controls.OfType<MidsSettingsRow>();

    public MidsSettingsSectionCard()
    {
        Height = 160;
        Margin = new Padding(0, 0, 10, 10);
        Padding = new Padding(12);

        _titleLabel = new Label
        {
            AutoEllipsis = true,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI Semibold", 10.5f),
            Height = 20,
            Text = _title,
            UseMnemonic = false,
            Name = "titleLabel",
            ForeColor = ThemeManager.DesignTime.Settings!.Text
        };
        _descriptionLabel = new Label
        {
            AutoEllipsis = true,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 8.25f),
            Height = 18,
            Text = _description,
            Tag = "muted",
            UseMnemonic = false,
            Visible = false,
            Name = "descriptionLabel",
            ForeColor = ThemeManager.DesignTime.Settings!.MutedText
        };

        // The form designer owns all other children (the setting rows).
        Controls.Add(_titleLabel);
        Controls.Add(_descriptionLabel);
    }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (_titleLabel is null || _descriptionLabel is null)
            return;

        var contentWidth = Math.Max(1, ClientSize.Width - Padding.Horizontal);
        _titleLabel.Bounds = new Rectangle(Padding.Left, Padding.Top, contentWidth, 20);
        var hasDescription = !string.IsNullOrWhiteSpace(_description);
        _descriptionLabel.Visible = hasDescription;
        _descriptionLabel.Bounds = new Rectangle(Padding.Left, Padding.Top + 21, contentWidth, 18);

        var top = Padding.Top + (hasDescription ? 44 : 28);
        foreach (var row in SettingRows)
        {
            top += row.Margin.Top;
            row.Bounds = new Rectangle(Padding.Left + row.Margin.Left, top,
                Math.Max(1, contentWidth - row.Margin.Horizontal), row.Height);
            top += row.Height + row.Margin.Bottom;
        }
    }
}
