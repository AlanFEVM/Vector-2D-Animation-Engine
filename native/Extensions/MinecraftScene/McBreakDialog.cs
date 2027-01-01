namespace VectorAnimationEngine;

internal sealed class McBreakDialog : ModernDialogForm
{
    private readonly McParticleControls _editor;
    internal McParticleSettings Settings => _editor.Settings;

    internal McBreakDialog(string blockName, Bitmap blockTexture, int frame, float fps, int blockCount)
        : base(McParticleControls.L("Add break particles", "添加破坏粒子"), new Size(460, 674))
    {
        DialogContent.Padding = new Padding(6, 4, 6, 4);
        _editor = new McParticleControls(frame: frame, count: blockCount, blockName: blockName)
        {
            Dock = DockStyle.Fill
        };
        DialogContent.Controls.Add(_editor);
        _editor.LoadDraft(new McParticleSettings
        {
            Id = "block_break", Duration = 12, Seed = Random.Shared.Next(1, 1000000)
        }, blockTexture, fps);
        AcceptButton = AddDialogAction(McParticleControls.L("Create", "确认生成"), DialogResult.OK, DialogActionStyle.Primary);
        CancelButton = AddDialogAction("Cancel", DialogResult.Cancel);
        UiLocalization.Watch(this);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var work = Screen.FromControl(Owner ?? this).WorkingArea;
        Height = Math.Min(Height, work.Height - LogicalToDeviceUnits(24));
        CenterToParent();
    }
}
