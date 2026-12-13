using System.Drawing.Drawing2D;
using System.Globalization;

namespace VectorAnimationEngine;

internal sealed class ReleaseNotesPanel : UserControl
{
    private readonly ThemedScrollPanel _scrollHost;
    private readonly Font _titleFont;
    private readonly Font _headingFont;
    private readonly Font _bodyFont;
    private readonly Font _versionFont;
    private readonly Font _detailFont;
    private readonly UiLanguage _language;
    internal Label DocumentTitle { get; }

    public ReleaseNotesPanel()
        : this(ReleaseNotesCatalog.Entries, UiLocalization.CurrentLanguage)
    {
    }

    internal ReleaseNotesPanel(IReadOnlyList<ReleaseNoteEntry> entries, UiLanguage language)
        : this(entries, acknowledgedBy: null, language)
    {
    }

    internal ReleaseNotesPanel(ReleaseAcknowledgementEntry? acknowledgedBy, UiLanguage language)
        : this(entries: [], acknowledgedBy, language)
    {
    }

    internal ReleaseNotesPanel(
        IReadOnlyList<ReleaseNoteEntry> entries,
        ReleaseAcknowledgementEntry? acknowledgedBy,
        UiLanguage language)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _language = Enum.IsDefined(language) ? language : UiLanguage.English;
        var acknowledgementsOnly = acknowledgedBy is not null && entries.Count == 0;
        var chinese = _language == UiLanguage.SimplifiedChinese;
        var family = chinese ? "Microsoft YaHei UI" : "Segoe UI";
        _titleFont = new Font(family, acknowledgementsOnly ? 16 : 20, FontStyle.Bold);
        _headingFont = new Font(family, 13, FontStyle.Bold);
        _bodyFont = new Font(family, 12);
        _versionFont = new Font(family, 16, FontStyle.Bold);
        _detailFont = new Font("Segoe UI", 11);
        BackColor = Theme.Panel;
        MinimumSize = new Size(320, 160);
        AccessibleRole = AccessibleRole.Document;
        AccessibleName = UiLocalization.T(acknowledgementsOnly ? "Acknowledgements" : "Release Notes", _language);
        AccessibleDescription = UiLocalization.T(acknowledgementsOnly
            ? "Use arrow keys, Page Up, Page Down, Home, or End to read the acknowledgements."
            : "Use arrow keys, Page Up, Page Down, Home, or End to read the release notes.", _language);
        _scrollHost = new ThemedScrollPanel
        {
            Dock = DockStyle.Fill,
            BackColor = BackColor,
            UseDocumentScrollBar = !acknowledgementsOnly,
            TabStop = true,
            AccessibleRole = AccessibleRole.Document,
            AccessibleName = AccessibleName,
            AccessibleDescription = AccessibleDescription
        };
        Controls.Add(_scrollHost);
        var page = CreateTable();
        page.BackColor = BackColor;
        page.Padding = acknowledgementsOnly ? new Padding(22, 18, 22, 24) : new Padding(44, 32, 44, 38);
        if (!acknowledgementsOnly)
        {
            void ScaleMargins()
            {
                var inset = Math.Min(LogicalToDeviceUnits(44), Math.Max(12, _scrollHost.ContentViewportWidth / 16));
                page.Padding = new Padding(inset, LogicalToDeviceUnits(32), inset, LogicalToDeviceUnits(38));
            }
            _scrollHost.Resize += (_, _) => ScaleMargins();
            DpiChangedAfterParent += (_, _) => ScaleMargins();
        }
        _scrollHost.Content.Controls.Add(page);
        var title = UiLocalization.T("Changelog", _language);
        DocumentTitle = CreateLabel(acknowledgementsOnly ? acknowledgedBy!.ContentFor(_language).Title : title,
            _titleFont, Theme.Text, 20);
        AddRow(page, DocumentTitle);
        if (!acknowledgementsOnly)
        {
            foreach (var entry in entries) AddRelease(page, entry);
            if (entries.Count == 0)
            {
                AddRow(page, CreateLabel(UiLocalization.T("No release notes are enabled for this build.", _language), _bodyFont, Theme.Text, 0));
            }
            var group = CreateLabel(UiLocalization.T("QQ group: TBD", _language), _detailFont, Theme.Muted, 0);
            group.TextAlign = ContentAlignment.MiddleCenter;
            group.Margin = new Padding(0, 22, 0, 0);
            AddRow(page, group);
        }
        if (acknowledgedBy is not null)
        {
            var note = acknowledgedBy.ContentFor(_language);
            if (!acknowledgementsOnly) AddRow(page, CreateLabel(note.Title, _titleFont, Theme.Text, 10));
            AddRow(page, CreateLabel(note.Summary, _bodyFont, Theme.Text, 16));
            foreach (var section in note.Sections)
            {
                AddRow(page, CreateLabel(section.Heading, _headingFont, Theme.Text, 8));
                foreach (var item in section.Items) AddRow(page, CreateLabel("•  " + item, _bodyFont, Theme.Text, 8));
            }
        }
        page.ResumeLayout(true);
    }

    internal void FocusContent() => _scrollHost.Focus();

    private void AddRelease(TableLayoutPanel page, ReleaseNoteEntry entry)
    {
        var header = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Dock = DockStyle.Top,
            BackColor = Theme.AccentSurface,
            Padding = new Padding(18, 14, 18, 16),
            Margin = new Padding(0, 0, 0, 24)
        };
        var version = string.Format(CultureInfo.CurrentCulture, UiLocalization.T("Version {0}", _language), entry.Version);
        header.Controls.Add(CreateLabel(version, _versionFont, Theme.AccentLabel, 3));
        header.Controls.Add(CreateLabel(entry.ReleaseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _detailFont, Theme.Muted, 0));
        header.Paint += PaintCurve;
        AddRow(page, header);

        foreach (var section in entry.ContentFor(_language).Sections)
        {
            AddRow(page, CreateLabel(section.Heading, _headingFont, Theme.Text, 12));
            var list = CreateTable();
            list.ColumnCount = 2;
            list.ColumnStyles.Insert(0, new ColumnStyle(SizeType.Absolute, 22));
            list.Margin = new Padding(0, 0, 0, 16);
            foreach (var item in section.Items)
            {
                var row = list.RowCount++;
                list.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                list.Controls.Add(CreateLabel("•", _bodyFont, Theme.Accent, 0), 0, row);
                list.Controls.Add(CreateLabel(item, _bodyFont, Theme.Text, 14), 1, row);
            }
            list.ResumeLayout(true);
            AddRow(page, list);
        }
    }

    private static void PaintCurve(object? sender, PaintEventArgs e)
    {
        if (sender is not FlowLayoutPanel header) return;
        var unit = header.Height / 100f;
        var left = header.Width - 220 * unit;
        if (left < header.Controls[0].Right + 12) return;
        var graphics = e.Graphics;
        var state = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TranslateTransform(left, 0);
        graphics.ScaleTransform(unit, unit);
        using var curve = new Pen(Theme.AccentLabel, 2.5f);
        using var handle = new Pen(Color.FromArgb(165, Theme.AccentLabel), 1.5f);
        using var node = new SolidBrush(Theme.Panel);
        graphics.DrawBezier(curve, 0, 105, 44, 105, 65, 75, 108, 50);
        graphics.DrawBezier(curve, 108, 50, 151, 25, 184, 25, 226, 50);
        graphics.DrawLine(handle, 65, 75, 151, 25);
        graphics.FillEllipse(node, 61, 71, 8, 8);
        graphics.FillEllipse(node, 147, 21, 8, 8);
        graphics.DrawEllipse(handle, 61, 71, 8, 8);
        graphics.DrawEllipse(handle, 147, 21, 8, 8);
        graphics.FillRectangle(node, 103, 45, 10, 10);
        graphics.DrawRectangle(curve, 103, 45, 10, 10);
        graphics.Restore(state);
    }

    private static TableLayoutPanel CreateTable()
    {
        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Margin = Padding.Empty
        };
        table.SuspendLayout();
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return table;
    }

    private Label CreateLabel(string text, Font font, Color color, int gap)
    {
        var label = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Top,
            Font = font,
            ForeColor = color,
            Margin = new Padding(0, 0, 0, gap),
            Text = text,
            UseMnemonic = false,
            AccessibleName = text,
            AccessibleRole = AccessibleRole.StaticText
        };
        label.MouseDown += (_, _) => FocusContent();
        return label;
    }

    private static void AddRow(TableLayoutPanel table, Control control)
    {
        var row = table.RowCount++;
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(control, 0, row);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _titleFont.Dispose();
            _headingFont.Dispose();
            _bodyFont.Dispose();
            _versionFont.Dispose();
            _detailFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
