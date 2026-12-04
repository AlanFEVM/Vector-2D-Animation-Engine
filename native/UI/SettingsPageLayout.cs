namespace VectorAnimationEngine;

internal static class SettingsPageLayout
{
    public const int ContentInset = 24;
    public const int NumericFieldWidth = 96;
    public const int ChoiceFieldWidth = 208;

    public static TableLayoutPanel CreateContent(params int[] rowHeights)
    {
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.Panel,
            Padding = new Padding(ContentInset, 16, ContentInset, 20),
            ColumnCount = 1,
            RowCount = rowHeights.Length
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var height in rowHeights)
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        return content;
    }

    public static void AddHeading(TableLayoutPanel content, int row, string text)
    {
        var heading = new Label
        {
            Text = text,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            ForeColor = Theme.PanelSecondaryText,
            Font = Theme.UiFont(Theme.InspectorSectionFontSize),
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            UseMnemonic = false
        };
        if (row > 0)
        {
            heading.Padding = new Padding(0, 8, 0, 0);
            heading.Paint += (_, e) => InspectorModuleStyle.DrawDivider(heading, e.Graphics, 2 * heading.DeviceDpi / 96f);
        }
        content.Controls.Add(heading, 0, row);
    }

    public static TableLayoutPanel CreateChoiceField(Button left, Button right)
    {
        var field = new TableLayoutPanel
        {
            Anchor = AnchorStyles.Left,
            Size = new Size(ChoiceFieldWidth, Theme.ControlHeight),
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty
        };
        field.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        field.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        field.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        foreach (var button in new[] { left, right })
        {
            button.Dock = DockStyle.Fill;
            button.AccessibleName = button.Text;
            button.AccessibleRole = AccessibleRole.RadioButton;
        }
        left.Margin = new Padding(0, 0, 2, 0);
        right.Margin = new Padding(2, 0, 0, 0);
        field.Controls.Add(left, 0, 0);
        field.Controls.Add(right, 1, 0);
        return field;
    }

    public static void SetHelp(ToolTip toolTip, Control control, string text)
    {
        control.AccessibleDescription = text;
        toolTip.SetToolTip(control, UiLocalization.T(text));
    }

    public static void AddField(
        TableLayoutPanel fields, int row, Label label, Control editor, int width = 0)
    {
        fields.Controls.Add(label, 0, row);
        StyleField(editor, width);
        editor.AccessibleName = label.Text;
        if (width > 0)
        {
            editor.Dock = DockStyle.None;
            editor.Anchor = AnchorStyles.Left;
        }
        else editor.Dock = DockStyle.Fill;
        fields.Controls.Add(editor, 1, row);
    }

    public static void StyleField(Control editor, int width = 0)
    {
        InspectorModuleStyle.StyleField(editor);
        // SettingsDialog scales the entire layout from 96 DPI, including margins and minimum sizes.
        editor.Margin = new Padding(0, Theme.GapXs, 0, Theme.GapXs);
        editor.MinimumSize = new Size(width, Theme.ControlHeight);
        if (width > 0) editor.Size = editor.MinimumSize;
    }
}
