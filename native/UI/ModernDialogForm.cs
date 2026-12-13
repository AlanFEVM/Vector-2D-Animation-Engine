using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal enum DialogActionStyle
{
    Secondary,
    Primary,
    Danger
}

internal class ModernDialogForm : Form
{
    protected static Size SettingsDialogSize => new(900, 700);
    protected static Size ManagementDialogSize => new(1000, 640);
    protected static Size NameDialogSize => new(440, 224);
    private const int OpeningMotionDurationMilliseconds = 140;
    private readonly System.Windows.Forms.Timer _motionTimer = new() { Interval = 15 };
    private readonly Stopwatch _motionWatch = new();
    private readonly Panel _header = new();
    private readonly Label _titleLabel = new();
    private readonly SvgIconButton _closeButton = new(SvgIconKind.Close);
    private readonly Dictionary<Button, DialogActionStyle> _dialogActionStyles = [];
    private Point _settledLocation;
    private Point _motionOrigin;

    protected ModernDialogForm(string title, Size clientSize)
    {
        Text = title;
        ClientSize = clientSize;
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Theme.Border;
        DoubleBuffered = true;
        Font = Theme.UiFont();
        FormBorderStyle = FormBorderStyle.None;
        MinimumSize = new Size(Math.Min(clientSize.Width, 440), Math.Min(clientSize.Height, 240));
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        KeyPreview = true;
        Padding = new Padding(1);
        Opacity = UiMotion.AnimationsEnabled ? 0 : 1;

        var surface = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Panel,
            ColumnCount = 1,
            RowCount = 3,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        surface.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        surface.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        surface.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        surface.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        Controls.Add(surface);

        _header.Dock = DockStyle.Fill;
        _header.BackColor = Theme.Top;
        _header.Margin = Padding.Empty;
        _header.Padding = Padding.Empty;
        _header.Paint += (_, e) =>
        {
            using var border = new Pen(Theme.Border);
            using var accent = new SolidBrush(Theme.Accent);
            e.Graphics.DrawLine(border, 0, _header.Height - 1, _header.Width, _header.Height - 1);
            e.Graphics.FillRectangle(accent, 0, 0, 3, _header.Height - 1);
        };
        surface.Controls.Add(_header, 0, 0);

        var headerLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Top,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
        headerLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _header.Controls.Add(headerLayout);

        _titleLabel.Text = title;
        _titleLabel.Dock = DockStyle.Fill;
        _titleLabel.Padding = new Padding(16, 0, 0, 0);
        _titleLabel.ForeColor = Theme.Text;
        _titleLabel.BackColor = Theme.Top;
        _titleLabel.Font = Theme.UiFont(10.5f, FontStyle.Bold);
        _titleLabel.TextAlign = ContentAlignment.MiddleLeft;
        _titleLabel.AutoEllipsis = true;
        _titleLabel.Margin = Padding.Empty;
        headerLayout.Controls.Add(_titleLabel, 0, 0);

        Theme.StyleToolbarButton(_closeButton);
        _closeButton.AccessibleName = "Close";
        _closeButton.Dock = DockStyle.Fill;
        _closeButton.Margin = Padding.Empty;
        _closeButton.Click += (_, _) => RequestDialogResult(DialogResult.Cancel);
        headerLayout.Controls.Add(_closeButton, 1, 0);

        DialogContent.Dock = DockStyle.Fill;
        DialogContent.BackColor = Theme.Panel;
        DialogContent.Margin = Padding.Empty;
        DialogContent.Padding = new Padding(20, 18, 20, 18);
        surface.Controls.Add(DialogContent, 0, 1);

        var footer = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.PanelStrong,
            Margin = Padding.Empty,
            Padding = new Padding(20, 12, 20, 12)
        };
        footer.Paint += (_, e) =>
        {
            using var border = new Pen(Theme.Border);
            e.Graphics.DrawLine(border, 0, 0, footer.Width, 0);
        };
        surface.Controls.Add(footer, 0, 2);

        DialogActions.Dock = DockStyle.Fill;
        DialogActions.BackColor = Theme.PanelStrong;
        DialogActions.FlowDirection = FlowDirection.RightToLeft;
        DialogActions.WrapContents = false;
        DialogActions.Margin = Padding.Empty;
        DialogActions.Padding = Padding.Empty;
        footer.Controls.Add(DialogActions);

        _header.MouseDown += BeginTitleDrag;
        _titleLabel.MouseDown += BeginTitleDrag;
        _motionTimer.Tick += (_, _) => TickDialogMotion();
    }

    protected Panel DialogContent { get; } = new();
    protected FlowLayoutPanel DialogActions { get; } = new();

    protected void UseContentTitle(Control title)
    {
        if (_header.Parent is not TableLayoutPanel surface) return;
        _header.Visible = false;
        surface.RowStyles[0].Height = 0;
        title.MouseDown += BeginTitleDrag;
    }

    protected void HideDialogActions()
    {
        if (DialogActions.Parent is not { Parent: TableLayoutPanel surface } footer) return;
        footer.Visible = false;
        surface.RowStyles[2].Height = 0;
    }

    internal bool IsDialogMotionRunning => _motionTimer.Enabled;
    internal bool IsDialogClosing => false;

    protected Button AddDialogAction(
        string text,
        DialogResult result,
        DialogActionStyle style = DialogActionStyle.Secondary,
        Func<bool>? canClose = null)
    {
        var button = new Button
        {
            Text = text,
            Width = 92,
            Height = 34,
            Margin = new Padding(8, 0, 0, 0),
            DialogResult = DialogResult.None
        };
        _dialogActionStyles[button] = style;
        StyleDialogAction(button, style);
        button.Click += (_, _) =>
        {
            if (result is DialogResult.OK or DialogResult.Yes && !CommitNumericDrafts(DialogContent)) return;
            if (canClose?.Invoke() == false) return;
            RequestDialogResult(result);
        };
        DialogActions.Controls.Add(button);
        return button;
    }

    protected static bool CommitNumericDrafts(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (!child.Visible || !child.Enabled) continue;
            if (child is ModernNumericUpDown numeric && !numeric.TryCommitInput())
            {
                numeric.SelectNextControl(null, true, true, true, false);
                return false;
            }
            if (!CommitNumericDrafts(child)) return false;
        }
        return true;
    }

    internal bool RefreshDialogActionTheme(Button button)
    {
        if (!_dialogActionStyles.TryGetValue(button, out var style)) return false;
        StyleDialogAction(button, style);
        return true;
    }

    protected void RequestDialogResult(DialogResult result)
    {
        DialogResult = result;
        Close();
    }

    protected void SetDialogTitle(string title)
    {
        Text = title;
        _titleLabel.Text = title;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ClassStyle |= 0x00020000;
            return parameters;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.RegisterCornerStyles(this);
        Theme.ApplyWindowCorners(this);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        var area = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height));
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        Location = new Point(Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)),
            Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        _settledLocation = Location;
        if (!UiMotion.AnimationsEnabled)
        {
            CompleteOpeningMotion();
            return;
        }

        _motionOrigin = new Point(Location.X, Location.Y + 12);
        Location = _motionOrigin;
        Opacity = 0;
        _motionWatch.Restart();
        _motionTimer.Start();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _motionTimer.Dispose();
        base.Dispose(disposing);
    }

    private void TickDialogMotion()
    {
        if (IsDisposed)
        {
            _motionTimer.Stop();
            return;
        }

        if (!UiMotion.AnimationsEnabled)
        {
            CompleteOpeningMotion();
            return;
        }

        var progress = Math.Clamp(
            _motionWatch.Elapsed.TotalMilliseconds / OpeningMotionDurationMilliseconds,
            0,
            1);
        var openingEase = 1 - Math.Pow(1 - progress, 3);
        Opacity = openingEase;
        Location = new Point(
            _settledLocation.X,
            _motionOrigin.Y + (int)Math.Round((_settledLocation.Y - _motionOrigin.Y) * openingEase));
        if (progress < 1) return;

        CompleteOpeningMotion();
    }

    private void CompleteOpeningMotion()
    {
        Opacity = 1;
        Location = _settledLocation;
        _motionTimer.Stop();
    }

    private static void StyleDialogAction(Button button, DialogActionStyle style)
    {
        switch (style)
        {
            case DialogActionStyle.Primary:
                Theme.StylePrimaryButton(button);
                break;
            case DialogActionStyle.Danger:
                Theme.StyleDangerButton(button);
                break;
            default:
                Theme.StyleStandardButton(button);
                break;
        }
    }

    private void BeginTitleDrag(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, 0x00A1, new IntPtr(2), IntPtr.Zero);
    }

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (message.Msg != 0x0084 || WindowState != FormWindowState.Normal) return;
        var packed = message.LParam.ToInt64();
        var point = PointToClient(new Point((short)(packed & 0xffff), (short)((packed >> 16) & 0xffff)));
        var grip = Math.Max(5, (int)Math.Round(6 * DeviceDpi / 96f));
        var left = point.X < grip;
        var right = point.X >= ClientSize.Width - grip;
        var top = point.Y < grip;
        var bottom = point.Y >= ClientSize.Height - grip;
        if (left && top) message.Result = (IntPtr)13;
        else if (right && top) message.Result = (IntPtr)14;
        else if (left && bottom) message.Result = (IntPtr)16;
        else if (right && bottom) message.Result = (IntPtr)17;
        else if (left) message.Result = (IntPtr)10;
        else if (right) message.Result = (IntPtr)11;
        else if (top) message.Result = (IntPtr)12;
        else if (bottom) message.Result = (IntPtr)15;
    }

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

}

internal sealed class ModernMessageDialog : ModernDialogForm
{
    private readonly TextBox _message = new() { ReadOnly = true, Multiline = true,
        WordWrap = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None };
    private readonly Panel _glyph = new();
    private readonly SvgIconKind _glyphKind;
    private readonly Color _glyphColor;

    private ModernMessageDialog(
        string message,
        string caption,
        MessageBoxButtons buttons,
        MessageBoxIcon icon,
        MessageBoxDefaultButton defaultButton)
        : base(caption, ResolveSize(message))
    {
        AccessibleName = caption;
        (_glyphKind, _glyphColor) = ResolveGlyph(icon);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.Panel,
            ColumnCount = 2,
            RowCount = 1,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        DialogContent.Controls.Add(layout);

        _glyph.Dock = DockStyle.Top;
        _glyph.Height = 44;
        _glyph.Margin = Padding.Empty;
        _glyph.BackColor = Theme.Panel;
        _glyph.Paint += (_, e) => SvgIcons.Draw(e.Graphics, _glyphKind, new Rectangle(0, 0, 44, 44), _glyphColor);
        layout.Controls.Add(_glyph, 0, 0);

        _message.Text = UiLocalization.T(message);
        _message.Dock = DockStyle.Fill;
        _message.ForeColor = Theme.Text;
        _message.BackColor = Theme.Panel;
        _message.Font = Theme.UiFont(9.7f);
        _message.TabStop = true;
        _message.AccessibleName = UiLocalization.T("Message details");
        layout.Controls.Add(_message, 1, 0);

        ConfigureButtons(buttons, icon, defaultButton);
        var copy = AddDialogAction("Copy details", DialogResult.None, canClose: () =>
        {
            try { if (_message.Text.Length > 0) Clipboard.SetText(_message.Text); }
            catch (ExternalException) { _message.Focus(); _message.SelectAll(); }
            return false;
        });
        copy.AutoSize = true;
        UiLocalization.Watch(this);
    }

    public static DialogResult Show(
        IWin32Window? owner,
        string message,
        string caption,
        MessageBoxButtons buttons = MessageBoxButtons.OK,
        MessageBoxIcon icon = MessageBoxIcon.None,
        MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
    {
        using var dialog = new ModernMessageDialog(message, caption, buttons, icon, defaultButton);
        return owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
    }

    private void ConfigureButtons(
        MessageBoxButtons buttons,
        MessageBoxIcon icon,
        MessageBoxDefaultButton defaultButton)
    {
        var definitions = buttons switch
        {
            MessageBoxButtons.OKCancel => new[] { ("OK", DialogResult.OK), ("Cancel", DialogResult.Cancel) },
            MessageBoxButtons.YesNo => new[] { ("Yes", DialogResult.Yes), ("No", DialogResult.No) },
            MessageBoxButtons.YesNoCancel => new[] { ("Yes", DialogResult.Yes), ("No", DialogResult.No), ("Cancel", DialogResult.Cancel) },
            MessageBoxButtons.RetryCancel => new[] { ("Retry", DialogResult.Retry), ("Cancel", DialogResult.Cancel) },
            MessageBoxButtons.AbortRetryIgnore => new[] { ("Abort", DialogResult.Abort), ("Retry", DialogResult.Retry), ("Ignore", DialogResult.Ignore) },
            _ => new[] { ("OK", DialogResult.OK) }
        };
        var requestedDefaultIndex = defaultButton switch
        {
            MessageBoxDefaultButton.Button2 => 1,
            MessageBoxDefaultButton.Button3 => 2,
            _ => 0
        };
        var defaultIndex = Math.Clamp(requestedDefaultIndex, 0, definitions.Length - 1);
        Button? defaultAction = null;
        Button? cancelAction = null;
        for (var index = definitions.Length - 1; index >= 0; index--)
        {
            var definition = definitions[index];
            var destructive = icon == MessageBoxIcon.Warning
                && definition.Item2 is DialogResult.Yes or DialogResult.Abort;
            var style = destructive
                ? DialogActionStyle.Danger
                : index == defaultIndex ? DialogActionStyle.Primary : DialogActionStyle.Secondary;
            var action = AddDialogAction(definition.Item1, definition.Item2, style);
            if (index == defaultIndex) defaultAction = action;
            if (definition.Item2 is DialogResult.Cancel or DialogResult.No or DialogResult.OK) cancelAction ??= action;
        }
        AcceptButton = defaultAction;
        CancelButton = cancelAction;
    }

    private static Size ResolveSize(string message)
    {
        using var font = Theme.UiFont(9.7f);
        var measured = TextRenderer.MeasureText(
            message,
            font,
            new Size(430, 1000),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        return new Size(520, Math.Clamp(154 + measured.Height, 220, 390));
    }

    private static (SvgIconKind Kind, Color Color) ResolveGlyph(MessageBoxIcon icon)
    {
        return icon switch
        {
            MessageBoxIcon.Warning => (SvgIconKind.Warning, Theme.Warning),
            MessageBoxIcon.Error => (SvgIconKind.Error, Theme.Danger),
            MessageBoxIcon.Question => (SvgIconKind.Question, Theme.Accent),
            _ => (SvgIconKind.Info, Theme.Accent)
        };
    }
}
