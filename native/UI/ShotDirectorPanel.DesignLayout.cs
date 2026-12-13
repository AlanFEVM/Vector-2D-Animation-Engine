namespace VectorAnimationEngine;

internal sealed partial class ShotDirectorPanel
{
    private readonly Label _sceneCamerasCaption = DesignCaption("Scene cameras", true);
    private readonly CameraSectionToggle _lensDisclosure = new("Lens settings") { Text = "Lens settings" };
    private readonly CameraSectionToggle _transformDisclosure = new("Transform") { Text = "Transform" };
    private readonly CameraSectionToggle _displayDisclosure = new("Display & preview") { Text = "Display & preview" };
    private readonly Label _styleCaption = DesignCaption("Camera style", true);
    private readonly ComboBox _designStyleEditor = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Camera style" };
    private bool _updatingStyleSelection;
    private readonly Label _cameraStatus = DesignCaption("", true);
    private readonly Label _emptyCameras = DesignCaption("No camera yet", true);
    private bool _designedCameraInitialized;
    private bool _layingOutDesignedCamera;
    private int _microMotionBottom;
    private readonly CollapseMotion _collapse;

    private void InitializeDesignedCamera()
    {
        _toolbar.Visible = false;
        InspectorModuleStyle.StylePageTitle(_title);
        _inspectorTitle.Visible = false;
        _inspector.ShowScrollBar = true;
        _inspector.ContentPadding = new Padding(0, 0, 2, 0);
        _inspector.ScrollOverClosedSelectors = true;
        _inspector.AnimateFocusScroll = true;
        _inspector.Content.Paint += PaintCameraSections;
        ParallaxEditor.SetSectionLayoutHandler(LayoutCameraSectionChange);
        _simpleCameraStyle.Visible = false;
        _designStyleEditor.Items.AddRange([new CameraStyleItem("Simplified"), new CameraStyleItem("Standard")]);
        Theme.StyleComboBox(_designStyleEditor);
        Theme.StyleComboBoxSelection(_designStyleEditor, Font.Size, Theme.ControlHeight);
        _designStyleEditor.SelectedIndex = _simpleCameraStyle.Checked ? 0 : 1;
        _designStyleEditor.SelectedIndexChanged += (_, _) =>
        {
            if (!_updatingStyleSelection && _designStyleEditor.SelectedIndex >= 0)
                _simpleCameraStyle.Checked = _designStyleEditor.SelectedIndex == 0;
        };
        _simpleCameraStyle.CheckedChanged += (_, _) =>
        {
            _updatingStyleSelection = true;
            try { _designStyleEditor.SelectedIndex = _simpleCameraStyle.Checked ? 0 : 1; }
            finally { _updatingStyleSelection = false; }
        };
        _inspector.Content.Controls.AddRange([_lensDisclosure, _transformDisclosure, _displayDisclosure,
            _styleCaption, _designStyleEditor]);
        foreach (var disclosure in new[] { _lensDisclosure, _transformDisclosure, _displayDisclosure })
            InitializeDesignedSection(disclosure);
        Controls.AddRange([_sceneCamerasCaption, _cameraStatus, _emptyCameras,
            _addShotButton, _locateButton, _moveUpButton, _moveDownButton, _removeButton]);
        _emptyCameras.TextAlign = ContentAlignment.MiddleCenter;
        _addShotButton.TabIndex = 0;
        _addShotButton.AccessibleName = "New camera";
        _locateButton.AccessibleName = "Locate";
        _cameraList.TabIndex = 1;
        _locateButton.TabIndex = 2;
        _moveUpButton.TabIndex = 3;
        _moveDownButton.TabIndex = 4;
        _removeButton.TabIndex = 5;
        _previewButton.TabIndex = 6;
        _inspector.TabIndex = 7;
        _designedCameraInitialized = true;
    }

    private void PaintCameraSections(object? sender, PaintEventArgs e)
    {
        var gap = ScaleMetric(6);
        InspectorModuleStyle.DrawSection(e.Graphics, _lensDisclosure, _transformDisclosure.Top - gap);
        InspectorModuleStyle.DrawSection(e.Graphics, _transformDisclosure, _displayDisclosure.Top - gap, _resetCameraButton.Right);
        InspectorModuleStyle.DrawSection(e.Graphics, _displayDisclosure, _microMotionDisclosure.Top - gap);
        InspectorModuleStyle.DrawSection(e.Graphics, _microMotionDisclosure, _microMotionBottom);
        if (ParallaxEditor.Visible)
            InspectorModuleStyle.DrawSection(e.Graphics, ParallaxEditor.Heading, ParallaxEditor.Bottom,
                offset: ParallaxEditor.Location);
    }

    private void InitializeDesignedSection(CameraSectionToggle disclosure)
    {
        disclosure.UseInspectorSectionText = true;
        Theme.StyleToolbarButton(disclosure);
        disclosure.LayoutSectionChange = LayoutCameraSectionChange;
        disclosure.Click += (_, _) => PerformLayout();
    }

    private void LayoutCameraSectionChange(CameraSectionToggle disclosure, Action layout)
    {
        var openingHeight = disclosure.Expanded ? 0 : ScaleMetric(36 + RowStep * 2);
        _inspector.LayoutSectionChange(disclosure, openingHeight, () =>
        {
            layout();
            if (disclosure.Parent == _inspector.Content) _collapse.Toggle(disclosure, disclosure.Expanded);
        });
    }

    private void LayoutDesignedCamera()
    {
        if (!_designedCameraInitialized || _layingOutDesignedCamera) return;
        _layingOutDesignedCamera = true;
        SuspendLayout();
        _inspector.SuspendContentLayout();
        try
        {
        var inset = ScaleMetric(InspectorModuleStyle.SectionInset);
        var right = Math.Max(inset + 1, ClientSize.Width - ThemedScrollPanel.ScrollTrackWidth - _inspector.ContentPadding.Right - inset);
        var width = right - inset;
        _title.SetBounds(inset + ScaleMetric(24), ScaleMetric(16), Math.Max(1, width - ScaleMetric(58)), ScaleMetric(28));
        _previewButton.SetBounds(right - ScaleMetric(28), ScaleMetric(16), ScaleMetric(28), ScaleMetric(28));
        _sceneCamerasCaption.Text = $"{UiLocalization.T("Scene cameras")}  {_state.Shots.Length}";
        var compactCommands = width < ScaleMetric(240);
        _addShotButton.Text = compactCommands ? string.Empty : UiLocalization.T("New camera");
        var addWidth = compactCommands ? ScaleMetric(32)
            : Math.Max(ScaleMetric(96), TextRenderer.MeasureText(_addShotButton.Text, _addShotButton.Font).Width
                + ScaleMetric(Theme.ControlHeight) + ScaleMetric(14));
        _sceneCamerasCaption.SetBounds(inset, ScaleMetric(66), Math.Max(1, width - addWidth - ScaleMetric(8)), ScaleMetric(28));
        _addShotButton.SetBounds(right - addWidth, ScaleMetric(64), addWidth, ScaleMetric(Theme.ControlHeight));
        _cameraList.ItemHeight = ScaleMetric(40);
        var visibleRows = Math.Clamp((Height - ScaleMetric(400)) / _cameraList.ItemHeight, 1, 3);
        var listHeight = Math.Clamp(_state.Shots.Length, 1, visibleRows) * _cameraList.ItemHeight;
        _cameraList.SetBounds(inset, ScaleMetric(104), width, listHeight);
        _emptyCameras.Bounds = _cameraList.Bounds;
        _emptyCameras.Visible = _state.Shots.Length == 0;
        _cameraList.Visible = _state.Shots.Length > 0;
        if (_emptyCameras.Visible) _emptyCameras.BringToFront();
        var commandsY = _cameraList.Bottom + ScaleMetric(4);
        _locateButton.SetBounds(inset, commandsY, compactCommands ? ScaleMetric(28) : Math.Max(1, width - ScaleMetric(104)), ScaleMetric(28));
        _locateButton.Text = compactCommands ? string.Empty : UiLocalization.T("Locate");
        _moveUpButton.SetBounds(right - ScaleMetric(92), commandsY, ScaleMetric(28), ScaleMetric(28));
        _moveDownButton.SetBounds(right - ScaleMetric(60), commandsY, ScaleMetric(28), ScaleMetric(28));
        _removeButton.SetBounds(right - ScaleMetric(28), commandsY, ScaleMetric(28), ScaleMetric(28));
        var inspectorTop = commandsY + ScaleMetric(40);
        var footerHeight = ScaleMetric(30);
        _inspector.SetBounds(0, inspectorTop, ClientSize.Width, Math.Max(1, Height - inspectorTop - footerHeight));
        _cameraStatus.Text = ActiveShot() is { } shot
            ? $"{shot.Name} · {UiLocalization.T(shot.Framing.Kind == SceneShotCameraKind.TwoD ? "2D Camera" : "3D Camera")}" : UiLocalization.T("No camera yet");
        _cameraStatus.SetBounds(inset, Math.Max(inspectorTop, Height - footerHeight), width, footerHeight);

        var y = ScaleMetric(8);
        var sectionGap = ScaleMetric(6);
        var tabIndex = 0;
        var rowStep = ScaleMetric(RowStep);
        var rowHeight = ScaleMetric(RowHeight);
        void Heading(CameraSectionToggle disclosure, int actionWidth = 0)
        {
            disclosure.SetBounds(inset, y, Math.Max(1, width - actionWidth), ScaleMetric(28));
            disclosure.TabIndex = tabIndex++;
            y += ScaleMetric(36);
        }
        void FieldAt(Control editor, CameraSectionToggle disclosure, int blockTop, int offset, int blockHeight,
            bool applicable, Label? caption = null)
        {
            caption ??= editor.Tag as Label;
            var revealed = applicable && _collapse.ShowsRow(disclosure, offset + rowHeight, blockHeight);
            editor.Visible = revealed;
            editor.TabStop = revealed && editor.Enabled;
            if (caption is not null) caption.Visible = revealed;
            if (!revealed) return;
            editor.TabIndex = tabIndex++;
            LayoutDesignedField(editor, blockTop + offset, right, caption);
        }
        // Rows keep their expanded offsets; only the block height animates, so a section
        // reveals its rows in order and slides the sections below it.
        Heading(_lensDisclosure);
        var lensRows = 5 + (_experimental3DEnabled ? 3 : 0);
        var lensHeight = lensRows * rowStep;
        var lensTop = y;
        var lensRow = 0;
        void LensField(Control editor, bool applicable = true)
        {
            FieldAt(editor, _lensDisclosure, lensTop, lensRow * rowStep, lensHeight, applicable);
            if (applicable) lensRow++;
        }
        LensField(_nameEditor);
        LensField(_aspectRatioEditor);
        LensField(_cameraPlaybackFps);
        LensField(_detailEditor, _experimental3DEnabled);
        LensField(_kindEditor, _experimental3DEnabled);
        LensField(_projectionEditor);
        var orthographic = (_projectionEditor.SelectedItem as ProjectionItem)?.Projection == CameraProjection.Orthographic;
        LensField(_focalLength, _experimental3DEnabled || !orthographic);
        LensField(_orthographicSize, _experimental3DEnabled || orthographic);
        y = lensTop + (int)Math.Round(lensHeight * _collapse.Progress(_lensDisclosure)) + sectionGap;
        var resetWidth = ScaleMetric(compactCommands ? 32 : 88);
        _resetCameraButton.Text = compactCommands ? string.Empty : UiLocalization.T("Reset");
        _resetCameraButton.SetBounds(right - resetWidth, y, resetWidth, ScaleMetric(28));
        Heading(_transformDisclosure, resetWidth + ScaleMetric(4));
        _resetCameraButton.TabIndex = tabIndex++;
        _resetCameraButton.BringToFront();
        var transformTop = y;
        // Measure the current axes even while collapsed. Planar rotation occupies just one row.
        var gap = ScaleMetric(FieldGap);
        var position = LayoutAxisRow(transformTop, right, _positionX, _positionY, _positionZ);
        var rotation = LayoutAxisRow(position.Bottom + gap, right, _rotationX, _rotationY, _rotationZ);
        var zoomOffset = rotation.Bottom + gap - transformTop;
        var transformHeight = zoomOffset + (_experimental3DEnabled ? 0 : rowStep);
        void RevealAxes(Control group, ModernNumericUpDown first)
        {
            var revealed = _collapse.ShowsRow(_transformDisclosure, group.Bottom - transformTop, transformHeight);
            group.Visible = revealed;
            if (first.Tag is Label caption) caption.Visible = revealed;
            if (revealed) group.TabIndex = tabIndex++;
        }
        RevealAxes(position, _positionX);
        RevealAxes(rotation, _rotationX);
        FieldAt(_zoomEditor, _transformDisclosure, transformTop, zoomOffset, transformHeight, !_experimental3DEnabled);
        y = transformTop + (int)Math.Round(transformHeight * _collapse.Progress(_transformDisclosure)) + sectionGap;
        Heading(_displayDisclosure);
        var displayHeight = rowStep * 2;
        var displayTop = y;
        FieldAt(_designStyleEditor, _displayDisclosure, displayTop, 0, displayHeight, true, caption: _styleCaption);
        FieldAt(_previewModeEditor, _displayDisclosure, displayTop, rowStep, displayHeight, true);
        y = displayTop + (int)Math.Round(displayHeight * _collapse.Progress(_displayDisclosure)) + sectionGap;
        _microMotionBottom = LayoutMicroMotion(y, right, ref tabIndex);
        y = _microMotionBottom + sectionGap;
        var showParallax = ActiveShot()?.Framing.Kind == SceneShotCameraKind.TwoD;
        ParallaxEditor.Visible = showParallax;
        if (showParallax)
        {
            ParallaxEditor.TabIndex = tabIndex++;
            ParallaxEditor.SetBounds(inset, y, width, ParallaxEditor.Height);
            y += ParallaxEditor.Height + ScaleMetric(8);
        }
        if (_curveEditor is { Visible: true } curveEditor)
            curveEditor.SetBounds(inset, y, width, curveEditor.Height);
        }
        finally
        {
            ResumeLayout(false);
            try
            {
                _inspector.ResumeContentLayout(performLayout: true);
                _inspector.Content.Invalidate();
            }
            finally { _layingOutDesignedCamera = false; }
        }
    }

    private void LayoutDesignedField(Control editor, int top, int right, Label? caption = null)
    {
        var left = ScaleMetric(InspectorModuleStyle.SectionInset);
        var start = DesignedFieldStart(right);
        caption ??= editor.Tag as Label;
        if (caption is not null)
        {
            var labelHeight = Math.Min(ScaleMetric(RowHeight), caption.Font.Height + ScaleMetric(4));
            caption.SetBounds(left, top + (ScaleMetric(RowHeight) - labelHeight) / 2,
                Math.Max(1, start - left - ScaleMetric(8)), labelHeight);
        }
        editor.SetBounds(start, top, Math.Max(1, right - start), ScaleMetric(RowHeight));
    }

    private int DesignedFieldStart(int right)
    {
        var left = ScaleMetric(InspectorModuleStyle.SectionInset);
        return left + (int)Math.Floor((right - left) * 0.48f);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        SvgIcons.Draw(e.Graphics, SvgIconKind.Camera, new Rectangle(ScaleMetric(InspectorModuleStyle.SectionInset), ScaleMetric(21), ScaleMetric(18), ScaleMetric(18)), Theme.PanelSecondaryText);
        InspectorModuleStyle.DrawDivider(this, e.Graphics, ScaleMetric(54));
        InspectorModuleStyle.DrawDivider(this, e.Graphics, _inspector.Top - ScaleMetric(6));
        InspectorModuleStyle.DrawDivider(this, e.Graphics, _cameraStatus.Top);
    }

    private static Label DesignCaption(string text, bool secondary = false)
    {
        var label = InspectorModuleStyle.CreateTextLabel();
        label.Text = text;
        label.ForeColor = secondary ? Theme.PanelSecondaryText : Theme.Text;
        label.Font = Theme.UiFont(secondary ? Theme.InspectorLabelFontSize : Theme.InspectorSectionFontSize);
        label.BackColor = Color.Transparent;
        return label;
    }

    private sealed record CameraStyleItem(string Name)
    {
        public override string ToString() => UiLocalization.T(Name);
    }

    internal sealed class CameraSectionToggle : SvgIconButton
    {
        public CameraSectionToggle(string name, bool expanded = true)
            : base(expanded ? SvgIconKind.ChevronDown : SvgIconKind.ChevronRight)
        {
            Expanded = expanded;
            IsDisclosureHeader = true;
            AccessibleName = name;
        }

        public bool Expanded { get; private set; }
        internal Action<CameraSectionToggle, Action>? LayoutSectionChange { get; set; }

        /// <summary>Opens or closes the section without relying on the control being selectable.</summary>
        internal void SetExpanded(bool expanded)
        {
            if (Expanded == expanded) return;
            OnClick(EventArgs.Empty);
        }

        protected override void OnClick(EventArgs e)
        {
            void Toggle()
            {
                Expanded = !Expanded;
                Icon = Expanded ? SvgIconKind.ChevronDown : SvgIconKind.ChevronRight;
                base.OnClick(e);
                Invalidate();
            }

            if (LayoutSectionChange is { } layout) layout(this, Toggle);
            else Toggle();
            AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
        }

        protected override AccessibleObject CreateAccessibilityInstance() => new SectionAccessibleObject(this);

        private sealed class SectionAccessibleObject(CameraSectionToggle owner) : ControlAccessibleObject(owner)
        {
            public override AccessibleStates State => base.State
                | (owner.Expanded ? AccessibleStates.Expanded : AccessibleStates.Collapsed);
        }
    }
}
