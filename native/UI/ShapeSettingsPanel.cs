namespace VectorAnimationEngine;

internal readonly record struct ShapeSettingsState(ShapeKind Shape, int VertexCount);

internal sealed class ShapeSettingsChangedEventArgs(ShapeSettingsState state) : EventArgs
{
    public ShapeSettingsState State { get; } = state;
}

internal sealed class ShapeSettingsPanel : UserControl
{
    private readonly InspectorModuleStyle.Section _section;
    private readonly Label _vertexCountLabel = InspectorModuleStyle.CreateFieldLabel("Sides");
    private readonly ModernNumericUpDown _vertexCount = new();
    private ShapeKind _shape = ShapeKind.Polygon;
    private bool _updating;

    public ShapeSettingsPanel()
    {
        BackColor = Theme.Panel;
        ForeColor = Theme.Text;
        Font = Theme.UiFont();
        AutoScaleMode = AutoScaleMode.None;
        _section = new("Shape Settings", PerformLayout);

        BuildUi();
        SetState(new(ShapeKind.Polygon, 6));
    }

    public int PreferredHeight => _section.Height;

    internal static bool SupportsShape(ShapeKind shape) => shape is ShapeKind.Polygon or ShapeKind.Star;

    public event EventHandler<ShapeSettingsChangedEventArgs>? SettingsChanged;

    public ShapeSettingsState State => new(_shape, (int)_vertexCount.Value);

    public void SetState(ShapeSettingsState state)
    {
        var shape = state.Shape;
        if (!SupportsShape(shape)) return;
        _shape = shape;
        var polygon = shape == ShapeKind.Polygon;
        _updating = true;
        try
        {
            var label = polygon ? "Sides" : "Points";
            _vertexCountLabel.Text = UiLocalization.T(label);
            _vertexCount.Minimum = 3m;
            _vertexCount.Maximum = polygon ? 64m : 32m;
            _vertexCount.Value = Math.Clamp(state.VertexCount, 3, polygon ? 64 : 32);
        }
        finally
        {
            _updating = false;
        }
    }

    private void BuildUi()
    {
        _vertexCountLabel.Dock = DockStyle.None;
        InspectorModuleStyle.StyleField(_vertexCount);
        _vertexCount.Font = Theme.UiFont(11f);
        _vertexCount.DecimalPlaces = 0;
        _vertexCount.Increment = 1m;
        _vertexCount.AccessibleName = "Polygon sides or star points";
        _vertexCount.AccessibleDescription = "Polygon sides or star points";
        _vertexCount.ValueChanged += (_, _) => UpdateSettings();
        _section.Body.Controls.AddRange([_vertexCountLabel, _vertexCount]);
        Controls.Add(_section);
        UiLocalization.Watch(this);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_section is null) return;
        _section.Arrange(0, ClientSize.Width, LogicalToDeviceUnits(40));
        var width = _section.Body.ClientSize.Width;
        var split = (int)Math.Floor(width * 0.48f);
        var height = LogicalToDeviceUnits(Theme.ControlHeight);
        _vertexCountLabel.SetBounds(0, 0, Math.Max(1, split - LogicalToDeviceUnits(8)), height);
        _vertexCount.SetBounds(split, 0, width - split, height);
        Height = PreferredHeight;
    }

    private void UpdateSettings()
    {
        if (_updating) return;
        SettingsChanged?.Invoke(this, new(State));
    }
}
