namespace VectorAnimationEngine;

internal sealed class ReleaseNotesDialog : ModernDialogForm
{
    private static readonly Size PreferredWindowSize = new(756, 1020);

    public ReleaseNotesDialog()
        : base("Release Notes", PreferredWindowSize)
    {
        AccessibleName = "Release Notes";
        DialogContent.Padding = Padding.Empty;

        var releaseNotes = new ReleaseNotesPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty
        };
        DialogContent.Controls.Add(releaseNotes);

        UseContentTitle(releaseNotes.DocumentTitle);
        HideDialogActions();
        var close = new Button
        {
            AccessibleName = "Close",
            Text = "×",
            DialogResult = DialogResult.Cancel
        };
        Theme.StyleToolbarButton(close);
        close.BackColor = Theme.Panel;
        DialogContent.Layout += (_, _) =>
        {
            var side = LogicalToDeviceUnits(26);
            close.SetBounds(DialogContent.Width - LogicalToDeviceUnits(46), LogicalToDeviceUnits(8), side, side);
        };
        DialogContent.Controls.Add(close);
        close.BringToFront();
        AcceptButton = close;
        CancelButton = close;
        Shown += (_, _) => releaseNotes.FocusContent();

        UiLocalization.Watch(this);
    }

    protected override void OnLoad(EventArgs e)
    {
        var area = Screen.FromControl(Owner ?? this).WorkingArea;
        var preferred = LogicalToDeviceUnits(PreferredWindowSize);
        Size = new Size(Math.Min(preferred.Width, area.Width * 9 / 10), Math.Min(preferred.Height, area.Height * 9 / 10));
        if (Owner is not null) CenterToParent();
        base.OnLoad(e);
    }
}
