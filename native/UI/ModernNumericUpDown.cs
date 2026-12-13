﻿﻿﻿﻿﻿using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace VectorAnimationEngine;

internal sealed class NumericInteractionEventArgs : EventArgs
{
    public NumericInteractionEventArgs(decimal initialValue, decimal value, bool changed)
    {
        InitialValue = initialValue;
        Value = value;
        Changed = changed;
    }

    public decimal InitialValue { get; }
    public decimal Value { get; }
    public bool Changed { get; }
}

internal sealed class ModernNumericUpDown : UserControl
{
    public bool UseSecondaryText { get; set; }
    public bool TrimTrailingZeros { get; set; }
    internal bool GroupedAppearance { get; set; }
    private bool _useAccentText;
    internal bool UseAccentText
    {
        get => _useAccentText;
        set
        {
            if (_useAccentText == value) return;
            _useAccentText = value;
            RetargetVisual();
        }
    }

    private bool _lightweightAppearance;
    internal bool LightweightAppearance
    {
        get => _lightweightAppearance;
        set
        {
            if (_lightweightAppearance == value) return;
            _lightweightAppearance = value;
            LayoutChildren();
            RetargetVisual();
        }
    }

    private const int LogicalDeadZonePixels = 4;
    private const int LogicalPixelsPerIncrement = 4;
    private const int LogicalStepperWidth = 18;
    private const int MaxLocalUndoEntries = 32;

    private readonly NumericEditorTextBox _editor = new()
    {
        BorderStyle = BorderStyle.None,
        BackColor = Theme.Field,
        ForeColor = Theme.Text,
        Font = Theme.UiFont(),
        TextAlign = HorizontalAlignment.Left,
        AccessibleRole = AccessibleRole.Text,
        Cursor = Cursors.SizeWE
    };
    private readonly NumericStepButton _increaseButton = new(1) { AccessibleName = "Increase value" };
    private readonly NumericStepButton _decreaseButton = new(-1) { AccessibleName = "Decrease value" };
    private bool _updatingEditorText;
    private bool _pointerPending;
    private bool _endingInteraction;
    private bool _stepperInteracting;
    private bool _scrubCursorHidden;
    private int _pressScreenX;
    private int _pressScreenY;
    private int _lastScreenX;
    private int _pixelRemainder;
    private int _wheelDelta;
    private decimal _interactionStartValue;
    private decimal _stepperStartValue;
    private decimal _rawScrubValue;
    private decimal _scrubIncrement = 1;
    private decimal _minimum;
    private decimal _maximum = 100;
    private decimal _increment = 1;
    private decimal _value;
    private int _decimalPlaces;
    private bool _interactionChanged;
    private bool _stepperInteractionChanged;
    private bool _hovered;
    private string _suffix = string.Empty;
    private bool _showSuffix;
    private Rectangle _suffixBounds;
    private ErrorProvider? _validation;
    private bool _mixedValue;
    private string _inputError = "";
    private ToolTip? _inputHelp;
    private bool _draftStartedMixed;
    private readonly List<decimal> _localUndo = new();
    private readonly List<decimal> _localRedo = new();
    private long? _localHistorySequence;
    private bool _applyingKeyboardValue;

    internal MainForm? HistoryOwner { get; set; }
    private MainForm? FindHistoryOwner() => HistoryOwner ?? FindForm() as MainForm;

    public bool MixedValue
    {
        get => _mixedValue;
        set
        {
            if (_mixedValue == value) return;
            if (!_applyingKeyboardValue) ClearLocalHistory();
            _mixedValue = value;
            _draftStartedMixed = false;
            UpdateEditorText();
        }
    }

    public ModernNumericUpDown()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.UserPaint |
            ControlStyles.SupportsTransparentBackColor,
            true);
        AutoSize = false;
        BackColor = Theme.Field;
        ForeColor = Theme.Text;
        Font = Theme.UiFont();
        Height = Theme.ControlHeightCompact;
        MinimumSize = new Size(0, Theme.ControlHeightCompact);
        AccessibleRole = AccessibleRole.SpinButton;

        _editor.PointerMouseDown += HandleEditorMouseDown;
        _editor.PointerMouseMove += HandleEditorMouseMove;
        _editor.PointerMouseUp += HandleEditorMouseUp;
        _editor.MouseCaptureChanged += HandleEditorCaptureChanged;
        _editor.MouseWheel += HandleChildMouseWheel;
        _editor.MouseEnter += (_, _) => UpdateHoverState();
        _editor.MouseLeave += (_, _) =>
        {
            if (LightweightAppearance) SetHovered(false);
            else UpdateHoverState();
        };
        _editor.GotFocus += (_, _) => RetargetVisual();
        _editor.TextChanged += (_, _) =>
        {
            if (_updatingEditorText) return;
            _draftStartedMixed |= _mixedValue;
            _mixedValue = false;
            SetInputError("");
        };
        _editor.LostFocus += (_, _) =>
        {
            CommitEditorText();
            if (FindHistoryOwner() is not null) ClearLocalHistory();
            RetargetVisual();
        };
        _editor.KeyDown += HandleEditorKeyDown;

        _increaseButton.PressStarted += (_, _) => BeginStepperInteraction();
        _increaseButton.StepRequested += (_, _) => StepValue(1);
        _increaseButton.PressEnded += (_, _) => EndStepperInteraction(canceled: false);
        _increaseButton.MouseWheel += HandleChildMouseWheel;
        _decreaseButton.PressStarted += (_, _) => BeginStepperInteraction();
        _decreaseButton.StepRequested += (_, _) => StepValue(-1);
        _decreaseButton.PressEnded += (_, _) => EndStepperInteraction(canceled: false);
        _decreaseButton.MouseWheel += HandleChildMouseWheel;

        Controls.Add(_editor);
        Controls.Add(_increaseButton);
        Controls.Add(_decreaseButton);
        Cursor = Cursors.SizeWE;
        UpdateEditorAccessibility();
        UpdateEditorText();
    }

    public event EventHandler? ValueChanged;
    public event EventHandler<NumericInteractionEventArgs>? InteractionStarted;
    public event EventHandler<NumericInteractionEventArgs>? InteractionCompleted;
    public event EventHandler<NumericInteractionEventArgs>? InteractionCanceled;

    [Browsable(false)]
    public bool IsScrubbing { get; private set; }

    public decimal Minimum
    {
        get => _minimum;
        set
        {
            _minimum = value;
            if (_maximum < _minimum) _maximum = _minimum;
            Value = _value;
        }
    }

    public decimal Maximum
    {
        get => _maximum;
        set
        {
            _maximum = value;
            if (_minimum > _maximum) _minimum = _maximum;
            Value = _value;
        }
    }

    public decimal Increment
    {
        get => _increment;
        set => _increment = Math.Max(0.0000000000000000000000000001m, value);
    }

    [DefaultValue(false)]
    public bool WheelAdjustsHoveredDigit { get; set; }
    public bool MouseWheelChangesValue { get; set; }

    public int DecimalPlaces
    {
        get => _decimalPlaces;
        set
        {
            var next = Math.Clamp(value, 0, 28);
            if (_decimalPlaces == next) return;
            _decimalPlaces = next;
            Value = _value;
            UpdateEditorText();
        }
    }

    public decimal Value
    {
        get => _value;
        set
        {
            var next = QuantizeAndClamp(value);
            if (_value == next)
            {
                if (!_editor.Focused && _inputError.Length == 0) UpdateEditorText();
                return;
            }

            if (!_applyingKeyboardValue) ClearLocalHistory();
            _value = next;
            SetInputError("");
            UpdateEditorText();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    [Category("Accessibility")]
    [DefaultValue("")]
    [Description("Unit text exposed to accessibility clients without becoming part of the editable numeric text.")]
    public string Suffix
    {
        get => _suffix;
        set
        {
            var next = value?.Trim() ?? string.Empty;
            if (string.Equals(_suffix, next, StringComparison.Ordinal)) return;
            _suffix = next;
            UpdateEditorAccessibility();
            LayoutChildren();
            Invalidate();
        }
    }

    [DefaultValue(false)]
    public bool ShowSuffix
    {
        get => _showSuffix;
        set
        {
            if (_showSuffix == value) return;
            _showSuffix = value;
            LayoutChildren();
            Invalidate();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateEditorAccessibility();
        LayoutChildren();
        RetargetVisual();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutChildren();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        _editor.Font = Font;
        LayoutChildren();
    }

    protected override void OnForeColorChanged(EventArgs e)
    {
        base.OnForeColorChanged(e);
        RetargetVisual();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        if (!Enabled)
        {
            if (IsScrubbing) EndInteraction(canceled: false);
            if (_stepperInteracting) EndStepperInteraction(canceled: false);
        }

        _editor.Enabled = Enabled;
        _increaseButton.Enabled = Enabled;
        _decreaseButton.Enabled = Enabled;
        RetargetVisual();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        UpdateHoverState();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        // A lightweight field can lose the parent's mouse tracking when the pointer
        // leaves the inner editor, so clear the hover state instead of re-testing it.
        SetHovered(false);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!TryAdjustFromMouseWheel(e, incrementOverride: null)) base.OnMouseWheel(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!_editor.Focused && ContainsFocus && HandleEditorHistoryKey(keyData)) return true;
        if (keyData == Keys.Escape && !IsScrubbing && !_stepperInteracting && _editor.Focused
            && (_inputError.Length > 0 || _draftStartedMixed || _editor.Text != FormattedValue()))
        {
            RestoreKeyboardDraft();
            return true;
        }
        if (keyData == Keys.Escape && IsScrubbing)
        {
            EndInteraction(canceled: true);
            return true;
        }

        if (keyData == Keys.Escape && _stepperInteracting)
        {
            EndStepperInteraction(canceled: true);
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private bool HandleEditorHistoryKey(Keys keyData)
    {
        if ((keyData & (Keys.Control | Keys.Alt)) == Keys.None) return false;
        var host = FindHistoryOwner();
        var command = host?.ResolveNumericHistoryShortcut(keyData) ?? Keys.None;
        var localCommand = command != Keys.None ? command : keyData;
        if (localCommand == (Keys.Control | Keys.Shift | Keys.Z)) localCommand = Keys.Control | Keys.Y;
        if (localCommand is not ((Keys.Control | Keys.Z) or (Keys.Control | Keys.Y))) return false;
        if (IsScrubbing || _stepperInteracting || host?.NumericHistoryCommandsBlocked == true) return true;

        var redo = localCommand == (Keys.Control | Keys.Y);
        if (_inputError.Length > 0 || _draftStartedMixed || _editor.Text != FormattedValue())
        {
            if (!redo) RestoreKeyboardDraft();
            return true;
        }

        var source = redo ? _localRedo : _localUndo;
        var target = redo ? _localUndo : _localRedo;
        if (_localHistorySequence != host?.NumericEditHistorySequence) ClearLocalHistory();
        if (source.Count > 0)
        {
            var next = source[^1];
            if (next < Minimum || next > Maximum)
            {
                ClearLocalHistory();
                return true;
            }
            source.RemoveAt(source.Count - 1);
            target.Add(Value);
            ApplyKeyboardValue(next, recordLocalHistory: false);
        }
        else if (command != Keys.None)
        {
            host?.ReplayNumericDocumentHistory(redo);
        }
        return true;
    }

    private void ClearLocalHistory()
    {
        _localUndo.Clear();
        _localRedo.Clear();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        using var fill = new SolidBrush(ResolveVisualColor());
        using var border = new Pen(
            SystemInformation.HighContrast
                ? ContainsFocus ? SystemColors.Highlight : SystemColors.WindowText
                : _inputError.Length > 0 ? Theme.Danger : Theme.ControlOutline,
            Math.Max(1f, DeviceDpi / 96f));
        e.Graphics.Clear(Theme.GetCornerBackground(this));
        if (!SystemInformation.HighContrast && (IsLightweightIdle
            || GroupedAppearance && !ContainsFocus && _inputError.Length == 0))
            e.Graphics.FillRectangle(fill, ClientRectangle);
        else
            Theme.PaintUiSurface(e.Graphics, fill, border, Rectangle.Inflate(ClientRectangle, -1, -1));
        if (!_suffixBounds.IsEmpty)
        {
            TextRenderer.DrawText(e.Graphics, Suffix, Font, _suffixBounds,
                SystemInformation.HighContrast ? ForeColor
                    : Theme.ReadableText(fill.Color, Enabled ? Theme.Muted : Theme.DisabledText),
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding
                | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _validation?.Dispose();
            _inputHelp?.Dispose();
            RestoreScrubCursor();
            _editor.PointerMouseDown -= HandleEditorMouseDown;
            _editor.PointerMouseMove -= HandleEditorMouseMove;
            _editor.PointerMouseUp -= HandleEditorMouseUp;
            _editor.MouseCaptureChanged -= HandleEditorCaptureChanged;
            _editor.MouseWheel -= HandleChildMouseWheel;
            _editor.KeyDown -= HandleEditorKeyDown;
            _increaseButton.MouseWheel -= HandleChildMouseWheel;
            _decreaseButton.MouseWheel -= HandleChildMouseWheel;
        }

        base.Dispose(disposing);
    }

    private void LayoutChildren()
    {
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        var border = ScaleLogicalPixels(1);
        _increaseButton.Visible = _decreaseButton.Visible = !LightweightAppearance;
        var buttonWidth = LightweightAppearance ? 0 : Math.Min(ClientSize.Width, ScaleLogicalPixels(LogicalStepperWidth));
        // Keep child HWND painting inside the outer stroke and rounded corners.
        var stepperInset = ScaleLogicalPixels(4);
        var buttonLeft = Math.Max(border, ClientSize.Width - buttonWidth - stepperInset);
        var suffixWidth = ShowSuffix && !string.IsNullOrEmpty(Suffix)
            ? TextRenderer.MeasureText(Suffix, Font, Size.Empty, TextFormatFlags.NoPadding).Width + ScaleLogicalPixels(3)
            : 0;
        _suffixBounds = suffixWidth > 0
            ? new Rectangle(buttonLeft - suffixWidth, border, suffixWidth, ClientSize.Height - border * 2)
            : Rectangle.Empty;
        var availableHeight = Math.Max(2, ClientSize.Height - stepperInset * 2);
        var increaseHeight = Math.Max(1, availableHeight / 2);
        var editorHeight = Math.Max(1, TextRenderer.MeasureText("0", Font).Height);
        var textRight = buttonLeft - suffixWidth;
        var textLeft = Math.Min(ScaleLogicalPixels(GroupedAppearance ? 4 : 8), Math.Max(border, textRight / 6));
        _editor.SetBounds(
            textLeft,
            Math.Max(border, (ClientSize.Height - editorHeight) / 2),
            Math.Max(1, textRight - textLeft - (suffixWidth > 0 ? ScaleLogicalPixels(3) : 0)),
            editorHeight);
        _increaseButton.SetBounds(buttonLeft, stepperInset, buttonWidth, increaseHeight);
        _decreaseButton.SetBounds(buttonLeft, stepperInset + increaseHeight, buttonWidth, Math.Max(1, availableHeight - increaseHeight));
    }

    private void HandleEditorMouseDown(object? sender, MouseEventArgs e)
    {
        if (!Enabled || e.Button != MouseButtons.Left) return;
        var characterIndex = HitTestEditorCharacter(e.Location);
        _scrubIncrement = ResolveWheelPlaceValue(
            _editor.Text,
            characterIndex,
            CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator,
            Increment);
        _editor.SelectionStart = _editor.TextLength;
        _editor.SelectionLength = 0;
        _pointerPending = true;
        _pressScreenX = Control.MousePosition.X;
        _pressScreenY = Control.MousePosition.Y;
        _lastScreenX = _pressScreenX;
        _pixelRemainder = 0;
    }

    private void HandleEditorMouseMove(object? sender, MouseEventArgs e)
    {
        var leftButtonDown = (e.Button & MouseButtons.Left) != 0 || (MouseButtons & MouseButtons.Left) != 0;
        if (!leftButtonDown)
        {
            if (IsScrubbing) EndInteraction(canceled: false);
            else _pointerPending = false;
            return;
        }

        if (!_pointerPending && !IsScrubbing) return;
        var pointer = Control.MousePosition;
        if (!IsScrubbing)
        {
            var dx = pointer.X - _pressScreenX;
            var dy = pointer.Y - _pressScreenY;
            var deadZone = ScaleLogicalPixels(LogicalDeadZonePixels);
            if (Math.Abs(dx) < deadZone || Math.Abs(dx) < Math.Abs(dy)) return;
            BeginInteraction();
        }

        if (IsScrubbing) ApplyPointerMovement(pointer.X);
    }

    private void HandleEditorMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (IsScrubbing)
        {
            ApplyPointerMovement(Control.MousePosition.X);
            EndInteraction(canceled: false);
        }
        else
        {
            _pointerPending = false;
            _editor.SelectAll();
        }
    }

    private void HandleEditorCaptureChanged(object? sender, EventArgs e)
    {
        if (_endingInteraction || _editor.Capture) return;
        if (IsScrubbing) EndInteraction(canceled: false, releaseCapture: false);
        else if ((MouseButtons & MouseButtons.Left) == 0) _pointerPending = false;
    }

    private void HandleEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape && !IsScrubbing && !_stepperInteracting)
        {
            RestoreKeyboardDraft();
            e.Handled = e.SuppressKeyPress = true;
            return;
        }
        if (e.KeyCode == Keys.Escape && IsScrubbing)
        {
            EndInteraction(canceled: true);
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (e.KeyCode == Keys.Enter)
        {
            CommitEditorText();
            e.Handled = true;
            e.SuppressKeyPress = true;
            return;
        }

        if (e.KeyCode is not (Keys.Up or Keys.Down)) return;
        CommitEditorText();
        BeginStepperInteraction();
        StepValue(e.KeyCode == Keys.Up ? 1 : -1);
        EndStepperInteraction(canceled: false);
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    private void HandleChildMouseWheel(object? sender, MouseEventArgs e)
    {
        decimal? incrementOverride = null;
        if (WheelAdjustsHoveredDigit && ReferenceEquals(sender, _editor))
        {
            var characterIndex = HitTestEditorCharacter(e.Location);
            incrementOverride = ResolveWheelPlaceValue(
                _editor.Text,
                characterIndex,
                CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator,
                Increment);
        }

        TryAdjustFromMouseWheel(e, incrementOverride);
    }

    private ThemedScrollPanel? FindScrollHost()
    {
        for (var parent = Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is ThemedScrollPanel scroll) return scroll;
        }

        return null;
    }

    private void FocusFromPointer(Control target)
    {
        if (FindScrollHost() is { } scroll) scroll.FocusContentFromPointer(target);
        else target.Focus();
    }

    private bool TryAdjustFromMouseWheel(MouseEventArgs e, decimal? incrementOverride)
    {
        if (e is HandledMouseEventArgs { Handled: true }) return true;
        if (!MouseWheelChangesValue)
        {
            // Child text editors consume wheel input, so forward it explicitly to the
            // surrounding inspector instead of relying on WinForms event bubbling.
            if (FindScrollHost() is not { } scroll) return false;
            scroll.ScrollWheel(e.Delta);
            if (e is HandledMouseEventArgs handledScroll) handledScroll.Handled = true;
            return true;
        }
        if (!Enabled || e.Delta == 0 || IsScrubbing || _stepperInteracting) return false;

        _wheelDelta += e.Delta;
        var wheelStep = Math.Max(1, SystemInformation.MouseWheelScrollDelta);
        var increments = _wheelDelta / wheelStep;
        _wheelDelta %= wheelStep;
        if (increments != 0)
        {
            BeginStepperInteraction();
            StepValue(increments, incrementOverride);
            EndStepperInteraction(canceled: false);
        }

        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        return true;
    }

    internal static decimal ResolveWheelPlaceValue(
        string formattedText,
        int characterIndex,
        string decimalSeparator,
        decimal fallbackIncrement)
    {
        var fallback = Math.Max(0.0000000000000000000000000001m, fallbackIncrement);
        if (string.IsNullOrEmpty(formattedText)
            || characterIndex < 0
            || characterIndex >= formattedText.Length
            || !char.IsDigit(formattedText[characterIndex]))
        {
            return fallback;
        }

        var separatorIndex = string.IsNullOrEmpty(decimalSeparator)
            ? -1
            : formattedText.IndexOf(decimalSeparator, StringComparison.CurrentCulture);
        var exponent = 0;
        if (separatorIndex < 0 || characterIndex < separatorIndex)
        {
            var integerEnd = separatorIndex < 0 ? formattedText.Length : separatorIndex;
            for (var index = characterIndex + 1; index < integerEnd; index++)
            {
                if (char.IsDigit(formattedText[index])) exponent++;
            }
        }
        else
        {
            var fractionStart = separatorIndex + decimalSeparator.Length;
            for (var index = fractionStart; index <= characterIndex; index++)
            {
                if (char.IsDigit(formattedText[index])) exponent--;
            }
        }

        var placeValue = 1m;
        while (exponent > 0)
        {
            placeValue *= 10m;
            exponent--;
        }
        while (exponent < 0)
        {
            placeValue /= 10m;
            exponent++;
        }
        return placeValue;
    }

    private void BeginInteraction()
    {
        if (IsScrubbing || _stepperInteracting) return;
        if (!CommitEditorText()) return;
        _mixedValue = false;
        _pointerPending = false;
        _interactionStartValue = Value;
        _rawScrubValue = Value;
        _interactionChanged = false;
        _lastScreenX = _pressScreenX;
        _pixelRemainder = 0;
        IsScrubbing = true;
        _editor.Capture = true;
        HideScrubCursor();
        RetargetVisual();
        InteractionStarted?.Invoke(this, new NumericInteractionEventArgs(Value, Value, changed: false));
    }

    private void ApplyPointerMovement(int screenX)
    {
        if (!IsScrubbing) return;
        var pixelDelta = screenX - _lastScreenX;
        if (pixelDelta != 0)
        {
            _pixelRemainder += pixelDelta;
            var wholeIncrements = _pixelRemainder / ScaleLogicalPixels(LogicalPixelsPerIncrement);
            if (wholeIncrements != 0)
            {
                _pixelRemainder -= wholeIncrements * ScaleLogicalPixels(LogicalPixelsPerIncrement);
                try
                {
                    _rawScrubValue += wholeIncrements * EffectiveIncrement(_scrubIncrement);
                }
                catch (OverflowException)
                {
                    _rawScrubValue = wholeIncrements > 0 ? Maximum : Minimum;
                }

                var next = QuantizeAndClamp(_rawScrubValue);
                if (next != Value)
                {
                    Value = next;
                    _interactionChanged = true;
                }
            }
        }

        RecenterScrubCursor();
    }

    private void EndInteraction(bool canceled, bool releaseCapture = true)
    {
        if (!IsScrubbing)
        {
            RestoreScrubCursor();
            return;
        }
        _endingInteraction = true;
        var initialValue = _interactionStartValue;
        var changed = _interactionChanged;
        IsScrubbing = false;
        _pointerPending = false;
        _pixelRemainder = 0;
        try
        {
            if (releaseCapture && _editor.Capture) _editor.Capture = false;
            RestoreScrubCursor();
            if (canceled && Value != initialValue) Value = initialValue;
        }
        finally
        {
            _endingInteraction = false;
            RestoreScrubCursor();
        }

        var finalValue = Value;
        RetargetVisual();

        var args = new NumericInteractionEventArgs(initialValue, finalValue, canceled ? changed : finalValue != initialValue);
        if (canceled) InteractionCanceled?.Invoke(this, args);
        else InteractionCompleted?.Invoke(this, args);
    }

    private void BeginStepperInteraction()
    {
        if (_stepperInteracting || IsScrubbing) return;
        if (!CommitEditorText()) return;
        _mixedValue = false;
        _stepperInteracting = true;
        _stepperStartValue = Value;
        _stepperInteractionChanged = false;
        RetargetVisual();
        InteractionStarted?.Invoke(this, new NumericInteractionEventArgs(Value, Value, changed: false));
    }

    private void StepValue(int increments, decimal? incrementOverride = null)
    {
        if (!_stepperInteracting) BeginStepperInteraction();
        if (!_stepperInteracting || increments == 0) return;
        decimal next;
        try
        {
            next = Value + (incrementOverride ?? EffectiveIncrement()) * increments;
        }
        catch (OverflowException)
        {
            next = increments > 0 ? Maximum : Minimum;
        }

        next = QuantizeAndClamp(next);
        if (next == Value) return;
        Value = next;
        _stepperInteractionChanged = true;
    }

    private void EndStepperInteraction(bool canceled)
    {
        if (!_stepperInteracting) return;
        var initialValue = _stepperStartValue;
        var changed = _stepperInteractionChanged;
        if (canceled && Value != initialValue) Value = initialValue;
        var finalValue = Value;
        _stepperInteracting = false;
        _stepperInteractionChanged = false;
        RetargetVisual();

        var args = new NumericInteractionEventArgs(initialValue, finalValue, canceled ? changed : finalValue != initialValue);
        if (canceled) InteractionCanceled?.Invoke(this, args);
        else InteractionCompleted?.Invoke(this, args);
    }

    internal bool TryCommitInput() => CommitEditorText();

    private void SetInputError(string message)
    {
        if (string.Equals(_inputError, message, StringComparison.Ordinal)) return;
        _inputError = message;
        if (message.Length > 0 && _validation is null)
        {
            _validation = new ErrorProvider(this) { BlinkStyle = ErrorBlinkStyle.NeverBlink };
            _inputHelp = new ToolTip();
            Theme.StyleToolTip(_inputHelp);
        }
        _validation?.SetError(_editor, message);
        _inputHelp?.SetToolTip(_editor, message);
        _inputHelp?.SetToolTip(this, message);
        if (message.Length > 0) _editor.AccessibleDescription = message;
        else UpdateEditorAccessibility();
        Invalidate();
    }

    private bool CommitEditorText()
    {
        if (_updatingEditorText || _applyingKeyboardValue) return true;
        if (_mixedValue && string.IsNullOrWhiteSpace(_editor.Text)) return true;
        if (!decimal.TryParse(_editor.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var parsed))
        {
            SetInputError(UiLocalization.T("Enter a valid number. Press Esc to restore the previous value."));
            return false;
        }
        if (parsed < Minimum || parsed > Maximum)
        {
            SetInputError(string.Format(UiLocalization.T("Enter a value from {0} to {1}."), Minimum, Maximum));
            return false;
        }
        ApplyKeyboardValue(QuantizeAndClamp(parsed), recordLocalHistory: true);
        return true;
    }

    private void ApplyKeyboardValue(decimal next, bool recordLocalHistory)
    {
        var initialValue = Value;
        var initialMixed = _draftStartedMixed || MixedValue;
        _draftStartedMixed = false;
        SetInputError("");
        if (next == initialValue && !initialMixed)
        {
            UpdateEditorText();
            return;
        }

        // A bound panel may record a document edit during the interaction callbacks.
        // Keep a field-local entry only when those callbacks didn't record one.
        var host = FindHistoryOwner();
        var sequence = host?.NumericEditHistorySequence;
        _applyingKeyboardValue = true;
        try
        {
            InteractionStarted?.Invoke(this, new NumericInteractionEventArgs(initialValue, initialValue, changed: false));
            _mixedValue = false;
            Value = next;
            UpdateEditorText();
            if (next == initialValue) ValueChanged?.Invoke(this, EventArgs.Empty);
            InteractionCompleted?.Invoke(this, new NumericInteractionEventArgs(initialValue, Value, changed: true));
        }
        finally
        {
            _applyingKeyboardValue = false;
        }

        if (sequence != host?.NumericEditHistorySequence || _localHistorySequence != sequence) ClearLocalHistory();
        if (recordLocalHistory && sequence == host?.NumericEditHistorySequence && !initialMixed)
        {
            _localHistorySequence = sequence;
            _localRedo.Clear();
            if (_localUndo.Count == MaxLocalUndoEntries) _localUndo.RemoveAt(0);
            _localUndo.Add(initialValue);
        }
    }

    private void RestoreKeyboardDraft()
    {
        SetInputError("");
        _mixedValue |= _draftStartedMixed;
        _draftStartedMixed = false;
        UpdateEditorText();
    }

    private string FormattedValue() => _mixedValue ? "" : Value.ToString(TrimTrailingZeros
        ? DecimalPlaces == 0 ? "0" : "0." + new string('#', DecimalPlaces)
        : $"F{DecimalPlaces}", CultureInfo.CurrentCulture);

    private void UpdateEditorText()
    {
        if (_editor.IsDisposed) return;
        _editor.PlaceholderText = _mixedValue ? UiLocalization.T("Mixed") : "";
        _editor.Invalidate();
        var text = FormattedValue();
        if (string.Equals(_editor.Text, text, StringComparison.Ordinal)) return;
        _updatingEditorText = true;
        try
        {
            _editor.Text = text;
        }
        finally
        {
            _updatingEditorText = false;
        }
    }

    private decimal EffectiveIncrement(decimal? baseIncrement = null)
    {
        var modifiers = ModifierKeys;
        var shift = (modifiers & Keys.Shift) != 0;
        var control = (modifiers & Keys.Control) != 0;
        var multiplier = shift && control ? 0.01m : shift ? 0.1m : control ? 10m : 1m;
        return (baseIncrement ?? Increment) * multiplier;
    }

    private int HitTestEditorCharacter(Point location)
    {
        if (_editor.TextLength == 0) return -1;
        var characterIndex = _editor.GetCharIndexFromPosition(location);
        if (characterIndex < 0 || characterIndex >= _editor.TextLength) return -1;

        var characterStart = _editor.GetPositionFromCharIndex(characterIndex).X;
        var characterEnd = _editor.GetPositionFromCharIndex(characterIndex + 1).X;
        if (characterEnd <= characterStart)
        {
            characterEnd = characterStart + TextRenderer.MeasureText(
                _editor.Text[characterIndex].ToString(),
                _editor.Font,
                Size.Empty,
                TextFormatFlags.NoPadding).Width;
        }

        return location.X >= characterStart && location.X < characterEnd ? characterIndex : -1;
    }

    private void HideScrubCursor()
    {
        if (_scrubCursorHidden) return;
        Cursor.Hide();
        _scrubCursorHidden = true;
    }

    private void RecenterScrubCursor()
    {
        if (!IsScrubbing) return;
        var anchor = new Point(_pressScreenX, _pressScreenY);
        if (Cursor.Position != anchor) Cursor.Position = anchor;
        _lastScreenX = _pressScreenX;
    }

    private void RestoreScrubCursor()
    {
        if (!_scrubCursorHidden) return;
        try
        {
            var anchor = new Point(_pressScreenX, _pressScreenY);
            if (Cursor.Position != anchor) Cursor.Position = anchor;
        }
        finally
        {
            Cursor.Show();
            _scrubCursorHidden = false;
        }
    }

    private decimal QuantizeAndClamp(decimal value)
    {
        var rounded = decimal.Round(value, DecimalPlaces, MidpointRounding.AwayFromZero);
        return Math.Clamp(rounded, Minimum, Maximum);
    }

    private void UpdateHoverState()
    {
        if (!IsHandleCreated || IsDisposed) return;
        SetHovered(ClientRectangle.Contains(PointToClient(Control.MousePosition)));
    }

    private void SetHovered(bool hovered)
    {
        if (_hovered == hovered) return;
        _hovered = hovered;
        RetargetVisual();
    }

    private bool IsLightweightIdle => LightweightAppearance && !ContainsFocus && !_hovered
        && !IsScrubbing && !_stepperInteracting && _inputError.Length == 0;

    private Color ResolveVisualColor()
    {
        if (SystemInformation.HighContrast) return Enabled ? SystemColors.Window : SystemColors.Control;
        if (IsLightweightIdle)
            return Parent is null ? Theme.Panel : Theme.GetCornerBackground(this);
        if (!Enabled) return Theme.DisabledSurface;
        if (IsScrubbing || _stepperInteracting) return Theme.Mix(Theme.Field, Theme.AccentSurface, 0.72f);
        if (ContainsFocus) return Theme.Mix(Theme.Field, Theme.AccentSurface, 0.42f);
        if (_hovered) return Theme.Mix(Theme.Field, Theme.PanelHover, 0.28f);
        return Theme.Field;
    }

    private void RetargetVisual()
    {
        var background = ResolveVisualColor();
        if (BackColor != background) BackColor = background;
        var preferredText = UseSecondaryText ? Theme.SecondaryText : Theme.Text;
        var foreground = SystemInformation.HighContrast
            ? Enabled ? SystemColors.WindowText : SystemColors.GrayText
            : Enabled && UseAccentText ? Theme.Accent
            : Theme.ReadableText(background, Enabled ? preferredText : Theme.DisabledText);
        if (ForeColor != foreground) ForeColor = foreground;
        if (_editor.BackColor != background) _editor.BackColor = background;
        if (_editor.ForeColor != foreground) _editor.ForeColor = foreground;
        var cursor = Enabled ? Cursors.SizeWE : Cursors.Default;
        if (Cursor != cursor) Cursor = cursor;
        if (_editor.Cursor != cursor) _editor.Cursor = cursor;
        _increaseButton.Invalidate();
        _decreaseButton.Invalidate();
        Invalidate();
    }

    internal void RefreshTheme()
    {
        RetargetVisual();
    }

    private void UpdateEditorAccessibility()
    {
        var description = AccessibleDescription;
        if (!string.IsNullOrEmpty(_suffix))
        {
            var unitDescription = $"Unit: {_suffix}";
            description = string.IsNullOrWhiteSpace(description) ? unitDescription : $"{description}. {unitDescription}";
        }

        _editor.AccessibleName = AccessibleName;
        _editor.AccessibleDescription = description;
    }

    private int ScaleLogicalPixels(int logicalPixels)
    {
        var dpi = IsHandleCreated ? DeviceDpi : 96;
        return Math.Max(1, (int)Math.Round(logicalPixels * dpi / 96f));
    }

    private sealed class NumericEditorTextBox : TextBox
    {
        private const int WmMouseMove = 0x0200;
        private const int WmLeftButtonDown = 0x0201;
        private const int WmLeftButtonUp = 0x0202;
        private const int WmLeftButtonDoubleClick = 0x0203;

        public event EventHandler<MouseEventArgs>? PointerMouseDown;
        public event EventHandler<MouseEventArgs>? PointerMouseMove;
        public event EventHandler<MouseEventArgs>? PointerMouseUp;

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            return Parent is ModernNumericUpDown owner && owner.HandleEditorHistoryKey(keyData)
                || base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message message)
        {
            if (Enabled && message.Msg is WmLeftButtonDown or WmLeftButtonDoubleClick)
            {
                if (Parent is ModernNumericUpDown owner) owner.FocusFromPointer(this);
                else Focus();
                Capture = true;
                PointerMouseDown?.Invoke(this, MouseEvent(message, MouseButtons.Left));
                return;
            }

            if (Enabled && message.Msg == WmMouseMove && Capture)
            {
                PointerMouseMove?.Invoke(this, MouseEvent(message, MouseButtons.Left));
                return;
            }

            if (Enabled && message.Msg == WmLeftButtonUp && Capture)
            {
                PointerMouseUp?.Invoke(this, MouseEvent(message, MouseButtons.Left));
                if (Capture) Capture = false;
                return;
            }

            base.WndProc(ref message);
            if (message.Msg is 0x000F or 0x0317 or 0x0318
                && Parent is ModernNumericUpDown { MixedValue: true } && TextLength == 0 && IsHandleCreated)
            {
                using var graphics = message.Msg != 0x000F && message.WParam != IntPtr.Zero
                    ? Graphics.FromHdc(message.WParam) : CreateGraphics();
                graphics.Clear(BackColor);
                TextRenderer.DrawText(graphics, UiLocalization.T("Mixed"), Font, ClientRectangle,
                    Theme.ReadableText(BackColor, Theme.Muted),
                    TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }

        private static MouseEventArgs MouseEvent(Message message, MouseButtons button)
        {
            var packed = message.LParam.ToInt64();
            var x = unchecked((short)(packed & 0xffff));
            var y = unchecked((short)((packed >> 16) & 0xffff));
            return new MouseEventArgs(button, 1, x, y, 0);
        }
    }

    private sealed class NumericStepButton : Control
    {
        private readonly System.Windows.Forms.Timer _repeatTimer = new() { Interval = 360 };
        private bool _hovered;
        private bool _pressed;
        private bool _repeatArmed;

        public NumericStepButton(int direction)
        {
            Direction = Math.Sign(direction);
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint,
                true);
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.PushButton;
            TabStop = false;
            _repeatTimer.Tick += HandleRepeatTick;
        }

        public int Direction { get; }
        public event EventHandler? PressStarted;
        public event EventHandler? StepRequested;
        public event EventHandler? PressEnded;

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hovered = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled || e.Button != MouseButtons.Left) return;
            if (Parent is ModernNumericUpDown owner) owner.FocusFromPointer(owner);
            Capture = true;
            _pressed = true;
            _repeatArmed = false;
            _repeatTimer.Interval = 360;
            _repeatTimer.Start();
            PressStarted?.Invoke(this, EventArgs.Empty);
            StepRequested?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) FinishPress();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) FinishPress();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if (!Enabled) FinishPress();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var highContrast = SystemInformation.HighContrast;
            var background = highContrast
                ? !Enabled
                    ? SystemColors.Control
                    : _pressed || _hovered ? SystemColors.Highlight : SystemColors.Control
                : Parent is ModernNumericUpDown owner
                    ? !Enabled ? owner.ResolveVisualColor()
                        : _pressed ? Theme.Mix(owner.ResolveVisualColor(), Theme.AccentSurface, 0.65f)
                        : _hovered ? Theme.Mix(owner.ResolveVisualColor(), Theme.PanelHover, 0.55f)
                        : owner.ResolveVisualColor()
                    : Theme.Field;
            using var fill = new SolidBrush(background);
            e.Graphics.FillRectangle(fill, ClientRectangle);
            var centerX = ClientSize.Width * 0.5f;
            var centerY = ClientSize.Height * 0.5f;
            var size = Math.Min(3f * DeviceDpi / 96f, Math.Min(ClientSize.Width, ClientSize.Height) * 0.24f);
            var sign = Direction > 0 ? 1f : -1f;
            var foreground = highContrast
                ? Enabled ? _pressed || _hovered ? SystemColors.HighlightText : SystemColors.ControlText : SystemColors.GrayText
                : Theme.ReadableText(background, !Enabled ? Theme.DisabledText
                    : _hovered || _pressed ? Theme.AccentLabel : Theme.Muted);
            using var chevron = new Pen(foreground, Math.Max(1f, DeviceDpi / 96f))
            {
                LineJoin = LineJoin.Round,
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.DrawLines(chevron,
            [
                new PointF(centerX - size, centerY + size * sign),
                new PointF(centerX, centerY - size * sign),
                new PointF(centerX + size, centerY + size * sign)
            ]);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _repeatTimer.Stop();
                _repeatTimer.Tick -= HandleRepeatTick;
                _repeatTimer.Dispose();
            }

            base.Dispose(disposing);
        }

        private void HandleRepeatTick(object? sender, EventArgs e)
        {
            if (!_pressed || !Enabled)
            {
                FinishPress();
                return;
            }

            if (!_repeatArmed)
            {
                _repeatArmed = true;
                _repeatTimer.Interval = 70;
            }

            StepRequested?.Invoke(this, EventArgs.Empty);
        }

        private void FinishPress()
        {
            if (!_pressed) return;
            _pressed = false;
            _repeatTimer.Stop();
            if (Capture) Capture = false;
            PressEnded?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }
    }
}
