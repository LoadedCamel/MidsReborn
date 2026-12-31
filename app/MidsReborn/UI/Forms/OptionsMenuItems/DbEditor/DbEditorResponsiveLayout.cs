namespace Mids_Reborn.UI.Forms.OptionsMenuItems.DbEditor;

/// <summary>
/// Builds the resizable shells used by the package-native database editors.
/// The original designer controls are deliberately reused so their event
/// handlers and accessibility identities remain intact.
/// </summary>
internal static class DbEditorResponsiveLayout
{
    private const int EditorPadding = 8;

    public static void ConfigureDatabaseMenu(
        Form form,
        TableLayoutPanel identity,
        TableLayoutPanel editors,
        TableLayoutPanel counts,
        IReadOnlyList<Button> footerButtons,
        Label? status = null)
    {
        PrepareResizableForm(form, new Size(760, 660));
        form.SuspendLayout();
        var identityHeight = ScaleForDpi(form, 64);
        var countHeight = ScaleForDpi(form, 106);

        var root = CreateRootLayout(status is null ? 4 : 5);
        var offset = status is null ? 0 : 1;
        if (status is not null)
        {
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            status.Dock = DockStyle.Fill;
            root.Controls.Add(status, 0, 0);
            root.SizeChanged += (_, _) => status.MaximumSize = new Size(Math.Max(100, root.ClientSize.Width - 16), 0);
        }
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, identityHeight));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, countHeight));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        foreach (var section in new[] { identity, editors, counts })
        {
            section.Dock = DockStyle.Fill;
            section.Margin = new Padding(3);
        }

        var footer = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = new Padding(0, 4, 0, 0),
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var buttonIndex = 0;
        foreach (var button in footerButtons)
        {
            button.Dock = DockStyle.Fill;
            button.MinimumSize = new Size(0, ScaleForDpi(form, 34));
            button.Margin = new Padding(4);
            footer.Controls.Add(button, buttonIndex % 2, buttonIndex / 2);
            buttonIndex++;
        }

        root.Controls.Add(identity, 0, offset);
        root.Controls.Add(editors, 0, offset + 1);
        root.Controls.Add(counts, 0, offset + 2);
        root.Controls.Add(footer, 0, offset + 3);
        form.Controls.Add(root);
        root.BringToFront();
        form.ResumeLayout(true);
    }

    public static void ConfigurePowerBrowser(
        Form form,
        Label filterLabel,
        ComboBox filter,
        Label filterHelp,
        ListView groups,
        ListView sets,
        ListView powers,
        Label selectedSet,
        Label selectedPower,
        Panel groupActions,
        IReadOnlyList<Button> groupButtons,
        Panel setActions,
        IReadOnlyList<Button> setButtons,
        Panel powerActions,
        IReadOnlyList<Button> powerButtons,
        IReadOnlyList<Button> tools,
        Button cancel,
        Button save)
    {
        PrepareResizableForm(form, new Size(1050, 600));
        form.SuspendLayout();
        var selectionHeight = ScaleForDpi(form, 26);
        var actionHeight = ScaleForDpi(form, 74);

        var root = CreateRootLayout(3);
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var toolbar = CreateFlowPanel(autoSize: true);
        ConfigureToolbarControl(filterLabel);
        ConfigureToolbarControl(filterHelp);
        filter.Width = Math.Max(filter.Width, 220);
        filter.Margin = new Padding(4, 4, 12, 4);
        toolbar.Controls.AddRange([filterLabel, filter, filterHelp]);
        root.Controls.Add(toolbar, 0, 0);

        var browsers = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = Padding.Empty
        };
        browsers.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        browsers.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
        browsers.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        browsers.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        ConfigureActionPanel(groupActions, groupButtons);
        ConfigureActionPanel(setActions, setButtons);
        ConfigureActionPanel(powerActions, powerButtons);
        browsers.Controls.Add(CreateBrowserColumn(groups, null, groupActions, selectionHeight, actionHeight), 0, 0);
        browsers.Controls.Add(CreateBrowserColumn(sets, selectedSet, setActions, selectionHeight, actionHeight), 1, 0);
        browsers.Controls.Add(CreateBrowserColumn(powers, selectedPower, powerActions, selectionHeight, actionHeight), 2, 0);
        root.Controls.Add(browsers, 0, 1);

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var toolFlow = CreateFlowPanel();
        toolFlow.AutoScroll = true;
        foreach (var button in tools)
        {
            ConfigureFooterButton(button);
            toolFlow.Controls.Add(button);
        }

        var closeFlow = CreateCommandFlow();
        ConfigureFooterButton(cancel);
        ConfigureFooterButton(save);
        closeFlow.Controls.AddRange([cancel, save]);
        footer.Controls.Add(toolFlow, 0, 0);
        footer.Controls.Add(closeFlow, 1, 0);
        root.Controls.Add(footer, 0, 2);

        form.Controls.Add(root);
        root.BringToFront();
        form.ResumeLayout(true);
    }

    public static void ConfigureEnhancementEditor(
        Form form,
        ListView enhancements,
        Label loading,
        IReadOnlyList<Button> editorButtons,
        Label filterLabel,
        TextBox filter,
        CheckBox disableImageReload,
        Button cancel,
        Button save)
    {
        PrepareResizableForm(form, new Size(720, 500));
        form.SuspendLayout();
        var actionWidth = ScaleForDpi(form, 104);

        var root = CreateRootLayout(2);
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, actionWidth));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var listHost = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 6, 0) };
        enhancements.Dock = DockStyle.Fill;
        enhancements.Margin = Padding.Empty;
        loading.AutoSize = false;
        loading.Anchor = AnchorStyles.None;
        listHost.Controls.Add(enhancements);
        listHost.Controls.Add(loading);
        loading.BringToFront();
        CenterOverlay(listHost, loading);
        listHost.Resize += (_, _) => CenterOverlay(listHost, loading);

        var actionFlow = CreateFlowPanel();
        actionFlow.FlowDirection = FlowDirection.TopDown;
        actionFlow.WrapContents = false;
        actionFlow.AutoScroll = true;
        foreach (var button in editorButtons)
        {
            button.Width = ScaleForDpi(form, 92);
            button.Height = Math.Max(button.Height, ScaleForDpi(form, 28));
            button.Margin = new Padding(3, 3, 3, 7);
            actionFlow.Controls.Add(button);
        }

        content.Controls.Add(listHost, 0, 0);
        content.Controls.Add(actionFlow, 1, 0);
        root.Controls.Add(content, 0, 0);

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = Padding.Empty,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        ConfigureToolbarControl(filterLabel);
        filter.Dock = DockStyle.Fill;
        filter.Margin = new Padding(4, 10, 8, 8);
        disableImageReload.AutoSize = true;
        disableImageReload.Margin = new Padding(4, 14, 12, 4);

        var closeFlow = CreateCommandFlow();
        ConfigureFooterButton(cancel);
        ConfigureFooterButton(save);
        closeFlow.Controls.AddRange([cancel, save]);

        footer.Controls.Add(filterLabel, 0, 0);
        footer.Controls.Add(filter, 1, 0);
        footer.Controls.Add(disableImageReload, 2, 0);
        footer.Controls.Add(closeFlow, 3, 0);
        root.Controls.Add(footer, 0, 1);

        form.Controls.Add(root);
        root.BringToFront();
        form.ResumeLayout(true);
    }

    public static void ConfigureSetListing(
        Form form,
        ListView sets,
        IReadOnlyList<Button> editorButtons,
        CheckBox disableImageReload,
        Button cancel,
        Button save)
    {
        PrepareResizableForm(form, new Size(720, 540));
        form.SuspendLayout();
        var actionWidth = ScaleForDpi(form, 108);

        var root = CreateRootLayout(2);
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, actionWidth));
        content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sets.Dock = DockStyle.Fill;
        sets.Margin = new Padding(0, 0, 6, 0);

        var actionFlow = CreateFlowPanel();
        actionFlow.FlowDirection = FlowDirection.TopDown;
        actionFlow.WrapContents = false;
        actionFlow.AutoScroll = true;
        foreach (var button in editorButtons)
        {
            button.Size = new Size(
                ScaleForDpi(form, 96),
                Math.Max(button.Height, ScaleForDpi(form, 28)));
            button.Margin = new Padding(3, 3, 3, 7);
            actionFlow.Controls.Add(button);
        }

        content.Controls.Add(sets, 0, 0);
        content.Controls.Add(actionFlow, 1, 0);
        root.Controls.Add(content, 0, 0);

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        disableImageReload.AutoSize = true;
        disableImageReload.Margin = new Padding(4, 14, 4, 4);

        var closeFlow = CreateCommandFlow();
        ConfigureFooterButton(cancel);
        ConfigureFooterButton(save);
        closeFlow.Controls.AddRange([cancel, save]);
        footer.Controls.Add(disableImageReload, 0, 0);
        footer.Controls.Add(closeFlow, 1, 0);
        root.Controls.Add(footer, 0, 1);

        form.Controls.Add(root);
        root.BringToFront();
        form.ResumeLayout(true);
    }

    public static void ConfigureSetEditor(
        Form form,
        Button image,
        Button clearImage,
        GroupBox information,
        IReadOnlyList<Control> stretchInformationControls,
        GroupBox members,
        ListView memberList,
        GroupBox bonuses,
        RichTextBox bonusPreview,
        Label slotLabel,
        ComboBox slotCount,
        ListBox selectedBonuses,
        TextBox alternate,
        ListView bonusList,
        TextBox bonusFilter,
        Label targetLabel,
        RadioButton anyTarget,
        RadioButton critterTarget,
        RadioButton playerTarget,
        Button cancel,
        Button save)
    {
        PrepareResizableForm(form, new Size(960, 620));
        form.SuspendLayout();
        var leftWidth = ScaleForDpi(form, 340);
        var identityHeight = ScaleForDpi(form, 244);
        var imageWidth = ScaleForDpi(form, 104);

        foreach (var control in stretchInformationControls)
        {
            control.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        }

        if (stretchInformationControls.OfType<RichTextBox>().FirstOrDefault() is { } description)
        {
            description.ScrollBars = RichTextBoxScrollBars.Vertical;
        }

        var root = CreateRootLayout(2);
        root.ColumnCount = 2;
        root.ColumnStyles.Clear();
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, leftWidth));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var left = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 0, 6, 0)
        };
        left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, identityHeight));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var identity = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        identity.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, imageWidth));
        identity.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        identity.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var imageFlow = CreateFlowPanel();
        imageFlow.FlowDirection = FlowDirection.TopDown;
        imageFlow.WrapContents = false;
        image.Width = ScaleForDpi(form, 98);
        clearImage.Width = ScaleForDpi(form, 98);
        imageFlow.Controls.AddRange([image, clearImage]);
        information.Dock = DockStyle.Fill;
        information.Margin = new Padding(4, 0, 0, 0);
        identity.Controls.Add(imageFlow, 0, 0);
        identity.Controls.Add(information, 1, 0);

        members.Dock = DockStyle.Fill;
        members.Margin = new Padding(0, 6, 0, 0);
        memberList.Dock = DockStyle.Fill;
        memberList.Margin = new Padding(6);
        left.Controls.Add(identity, 0, 0);
        left.Controls.Add(members, 0, 1);

        ConfigureBonusEditor(
            bonuses,
            bonusPreview,
            slotLabel,
            slotCount,
            selectedBonuses,
            alternate,
            bonusList,
            bonusFilter,
            ScaleForDpi(form, 104));
        root.Controls.Add(left, 0, 0);
        root.Controls.Add(bonuses, 1, 0);

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var targetFlow = CreateFlowPanel();
        foreach (var control in new Control[] { targetLabel, anyTarget, critterTarget, playerTarget })
        {
            ConfigureToolbarControl(control);
            targetFlow.Controls.Add(control);
        }

        var closeFlow = CreateCommandFlow();
        ConfigureFooterButton(cancel);
        ConfigureFooterButton(save);
        closeFlow.Controls.AddRange([cancel, save]);
        footer.Controls.Add(targetFlow, 0, 0);
        footer.Controls.Add(closeFlow, 1, 0);
        root.Controls.Add(footer, 0, 1);
        root.SetColumnSpan(footer, 2);

        form.Controls.Add(root);
        root.BringToFront();
        form.ResumeLayout(true);
    }

    private static void ConfigureBonusEditor(
        GroupBox bonuses,
        RichTextBox bonusPreview,
        Label slotLabel,
        ComboBox slotCount,
        ListBox selectedBonuses,
        TextBox alternate,
        ListView bonusList,
        TextBox bonusFilter,
        int selectedBonusHeight)
    {
        bonuses.Dock = DockStyle.Fill;
        bonuses.Margin = Padding.Empty;
        bonuses.Controls.Clear();

        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(6),
            Margin = Padding.Empty
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var selected = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = new Padding(0, 0, 6, 0)
        };
        selected.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        selected.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        selected.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        selected.RowStyles.Add(new RowStyle(SizeType.Absolute, selectedBonusHeight));
        selected.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bonusPreview.Dock = DockStyle.Fill;
        selectedBonuses.Dock = DockStyle.Fill;
        selectedBonuses.IntegralHeight = false;
        alternate.Dock = DockStyle.Fill;

        var slotFlow = CreateFlowPanel(autoSize: true);
        ConfigureToolbarControl(slotLabel);
        slotCount.Margin = new Padding(4);
        slotCount.Width = Math.Max(slotCount.Width, 110);
        slotFlow.Controls.AddRange([slotLabel, slotCount]);
        selected.Controls.Add(bonusPreview, 0, 0);
        selected.Controls.Add(slotFlow, 0, 1);
        selected.Controls.Add(selectedBonuses, 0, 2);
        selected.Controls.Add(alternate, 0, 3);

        var available = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty
        };
        available.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        available.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        available.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bonusList.Dock = DockStyle.Fill;
        bonusFilter.Dock = DockStyle.Fill;
        available.Controls.Add(bonusList, 0, 0);
        available.Controls.Add(bonusFilter, 0, 1);

        split.Controls.Add(selected, 0, 0);
        split.Controls.Add(available, 1, 0);
        bonuses.Controls.Add(split);
    }

    private static TableLayoutPanel CreateRootLayout(int rows)
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = rows,
            Padding = new Padding(EditorPadding),
            Margin = Padding.Empty
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return root;
    }

    private static TableLayoutPanel CreateBrowserColumn(
        ListView list,
        Label? selection,
        Panel actions,
        int selectionHeight,
        int actionHeight)
    {
        var column = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(3)
        };
        column.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        column.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        column.RowStyles.Add(new RowStyle(SizeType.Absolute, selectionHeight));
        column.RowStyles.Add(new RowStyle(SizeType.Absolute, actionHeight));

        list.Dock = DockStyle.Fill;
        list.Margin = Padding.Empty;
        var label = selection ?? new Label();
        label.Dock = DockStyle.Fill;
        label.AutoEllipsis = true;
        label.TextAlign = ContentAlignment.MiddleCenter;
        label.Margin = Padding.Empty;
        actions.Dock = DockStyle.Fill;
        actions.Margin = Padding.Empty;
        column.Controls.Add(list, 0, 0);
        column.Controls.Add(label, 0, 1);
        column.Controls.Add(actions, 0, 2);
        return column;
    }

    private static void ConfigureActionPanel(Panel panel, IEnumerable<Button> buttons)
    {
        panel.Controls.Clear();
        var flow = CreateFlowPanel();
        flow.AutoScroll = true;
        flow.WrapContents = true;
        foreach (var button in buttons)
        {
            button.Size = new Size(Math.Max(button.Width, 72), Math.Max(button.Height, 27));
            button.Margin = new Padding(3);
            flow.Controls.Add(button);
        }

        panel.Controls.Add(flow);
    }

    private static FlowLayoutPanel CreateFlowPanel(bool autoSize = false)
    {
        return new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = autoSize,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
    }

    private static FlowLayoutPanel CreateCommandFlow()
    {
        var commands = CreateFlowPanel(autoSize: true);
        commands.WrapContents = false;
        return commands;
    }

    private static void ConfigureToolbarControl(Control control)
    {
        if (control is Label or RadioButton or CheckBox)
        {
            control.AutoSize = true;
        }

        control.Margin = new Padding(4, 7, 4, 4);
    }

    private static void ConfigureFooterButton(Button button)
    {
        button.Height = Math.Max(button.Height, 32);
        button.Width = Math.Max(button.Width, 112);
        button.Margin = new Padding(3, 4, 3, 4);
    }

    private static void PrepareResizableForm(Form form, Size logicalMinimum)
    {
        form.FormBorderStyle = FormBorderStyle.Sizable;
        form.MaximizeBox = true;
        form.MinimizeBox = true;
        form.AutoScaleMode = AutoScaleMode.Dpi;
        var scale = Math.Max(1f, form.DeviceDpi / 96f);
        form.MinimumSize = new Size(
            (int)Math.Ceiling(logicalMinimum.Width * scale),
            (int)Math.Ceiling(logicalMinimum.Height * scale));
    }

    private static int ScaleForDpi(Form form, int logicalPixels)
    {
        var scale = Math.Max(1f, form.DeviceDpi / 96f);
        return (int)Math.Ceiling(logicalPixels * scale);
    }

    private static void CenterOverlay(Control host, Control overlay)
    {
        overlay.Left = Math.Max(0, (host.ClientSize.Width - overlay.Width) / 2);
        overlay.Top = Math.Max(0, (host.ClientSize.Height - overlay.Height) / 2);
    }
}
