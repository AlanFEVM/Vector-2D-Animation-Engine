namespace VectorAnimationEngine;

internal sealed class TerrainPasteDialog : ModernDialogForm
{
    public TerrainPasteDialog() : base(UiLocalization.T("Paste terrain from another scene"), new Size(560, 244))
    {
        AccessibleName = Text;
        DialogContent.Controls.Add(new Label
        {
            Text = UiLocalization.T("Bake the copied terrain into a lossless PNG for a distant background? The pasted image keeps transparency and lighting. Large images may be split. Choose Keep chunks to edit individual chunks after pasting."),
            Dock = DockStyle.Fill,
            ForeColor = Theme.Text,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = Theme.UiFont(10)
        });
        CancelButton = AddDialogAction(UiLocalization.T("Cancel"), DialogResult.Cancel);
        var keep = AddDialogAction(UiLocalization.T("Keep chunks"), DialogResult.No, DialogActionStyle.Primary);
        keep.Width = 148;
        var bake = AddDialogAction(UiLocalization.T("Bake lossless PNG"), DialogResult.Yes);
        bake.Width = 184;
        AcceptButton = keep;
        ActiveControl = keep;
        UiLocalization.Watch(this);
    }
}
