namespace VectorAnimationEngine;

/// <summary>
/// Shows which symbol the Basic Drawing workspace is editing. The caption is user data,
/// not a UI string, so it must not be rewritten by <see cref="UiLocalization"/> and it must
/// not treat '&amp;' in a symbol name as a mnemonic.
/// </summary>
internal sealed class DrawingObjectNameLabel : Label
{
    public DrawingObjectNameLabel()
    {
        AutoSize = false;
        AutoEllipsis = true;
        UseMnemonic = false;
        TextAlign = ContentAlignment.MiddleLeft;
        BackColor = Theme.Top;
        ForeColor = Theme.Text;
        Font = Theme.UiFont(9.5f);
        Margin = Padding.Empty;
        TabStop = false;
        AccessibleRole = AccessibleRole.StaticText;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }
}