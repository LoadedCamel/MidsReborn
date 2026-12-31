using Mids_Reborn.Core.BuildFile;

namespace Mids_Reborn.UI.Forms;

public sealed class BuildEnhancementIntegrityDialog : Form
{
    public BuildEnhancementIntegrityDialog(BuildEnhancementIntegrityReport report)
    {
        Text = "Build Loaded with Enhancement Warnings";
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(680, 430);
        Size = new Size(760, 520);
        Font = new Font("Segoe UI", 9.5f);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18),
            ColumnCount = 1,
            RowCount = 4
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(new Label
        {
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 14f),
            Text = "Some enhancements could not be preserved exactly"
        }, 0, 0);
        layout.Controls.Add(new Label
        {
            AutoSize = true,
            MaximumSize = new Size(700, 0),
            Margin = new Padding(0, 8, 0, 12),
            Text = $"The build loaded successfully. {report.BuildSummary()}. Invalid selections were removed or normalized."
        }, 0, 1);

        var details = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Text = string.Join(Environment.NewLine, report.Issues.Take(10).Select(issue =>
                $"• {issue.Location}: {issue.Detail}")) +
                   (report.Issues.Count > 10 ? $"{Environment.NewLine}…and {report.Issues.Count - 10} more. Use Copy Detailed Report for all entries." : string.Empty)
        };
        layout.Controls.Add(details, 0, 2);

        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0, 14, 0, 0)
        };
        var close = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true, Padding = new Padding(16, 4, 16, 4) };
        var copy = new Button { Text = "Copy Detailed Report", AutoSize = true, Padding = new Padding(12, 4, 12, 4) };
        copy.Click += (_, _) => Clipboard.SetText(report.BuildDetailedReport());
        actions.Controls.Add(close);
        actions.Controls.Add(copy);
        layout.Controls.Add(actions, 0, 3);
        Controls.Add(layout);
        AcceptButton = close;
    }
}
