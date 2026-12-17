using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FxePet.UI.Controls;

public partial class NumericStepper : UserControl
{
    private static readonly SolidColorBrush NormalBorderBrush = CreateFrozenBrush(Color.FromRgb(54, 54, 70));
    private static readonly SolidColorBrush FocusedBorderBrush = CreateFrozenBrush(Color.FromRgb(217, 107, 140));

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(
            nameof(Value),
            typeof(double),
            typeof(NumericStepper),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValuePropertyChanged));

    public static readonly DependencyProperty MinimumProperty =
        DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(NumericStepper), new PropertyMetadata(0.0));

    public static readonly DependencyProperty MaximumProperty =
        DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(NumericStepper), new PropertyMetadata(100.0));

    public static readonly DependencyProperty StepProperty =
        DependencyProperty.Register(nameof(Step), typeof(double), typeof(NumericStepper), new PropertyMetadata(10.0));

    public static readonly DependencyProperty DecimalsProperty =
        DependencyProperty.Register(nameof(Decimals), typeof(int), typeof(NumericStepper), new PropertyMetadata(0, OnVisualPropChanged));

    public static readonly DependencyProperty SuffixProperty =
        DependencyProperty.Register(nameof(Suffix), typeof(string), typeof(NumericStepper), new PropertyMetadata(string.Empty, OnVisualPropChanged));

    public static readonly DependencyProperty DisplayOverrideProperty =
        DependencyProperty.Register(nameof(DisplayOverride), typeof(string), typeof(NumericStepper), new PropertyMetadata(null, OnVisualPropChanged));

    public event EventHandler<double>? ValueChanged;

    private bool _suppressEvent;

    public NumericStepper()
    {
        InitializeComponent();
        Loaded += (_, _) => RefreshDisplay();
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => (double)GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public double Step
    {
        get => (double)GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    public int Decimals
    {
        get => (int)GetValue(DecimalsProperty);
        set => SetValue(DecimalsProperty, value);
    }

    public string Suffix
    {
        get => (string)GetValue(SuffixProperty);
        set => SetValue(SuffixProperty, value);
    }

    public string? DisplayOverride
    {
        get => (string?)GetValue(DisplayOverrideProperty);
        set => SetValue(DisplayOverrideProperty, value);
    }

    public void SetValueSilently(double value, bool forceUpdateFocused = false)
    {
        double clamped = Normalize(value);
        _suppressEvent = true;
        try
        {
            if (Math.Abs(Value - clamped) > 1e-6)
                Value = clamped;
            RefreshDisplay(forceUpdateFocused);
        }
        finally
        {
            _suppressEvent = false;
        }
    }

    public void CommitPendingEdit()
    {
        if (InputBox != null && InputBox.IsKeyboardFocused && !InputBox.IsReadOnly)
        {
            CommitText();
        }
    }

    private static void OnValuePropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not NumericStepper ctrl) return;
        ctrl.RefreshDisplay(forceUpdateFocused: !ctrl._suppressEvent);
        if (!ctrl._suppressEvent)
        {
            ctrl.ValueChanged?.Invoke(ctrl, (double)e.NewValue);
        }
    }

    private static void OnVisualPropChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NumericStepper ctrl)
            ctrl.RefreshDisplay(forceUpdateFocused: false);
    }

    private double Normalize(double raw)
    {
        double clamped = Math.Clamp(raw, Minimum, Maximum);
        return Math.Round(clamped, Math.Clamp(Decimals, 0, 3), MidpointRounding.AwayFromZero);
    }

    private void RefreshDisplay(bool forceUpdateFocused = false)
    {
        if (InputBox == null || SuffixText == null) return;

        bool hasOverride = !string.IsNullOrEmpty(DisplayOverride);
        if (hasOverride)
        {
            InputBox.Text = DisplayOverride!;
            SuffixText.Visibility = Visibility.Collapsed;
            DecBtn.IsEnabled = false;
            IncBtn.IsEnabled = false;
            InputBox.IsReadOnly = true;
            return;
        }

        InputBox.IsReadOnly = false;
        DecBtn.IsEnabled = IsEnabled && Value > Minimum + 1e-6;
        IncBtn.IsEnabled = IsEnabled && Value < Maximum - 1e-6;

        string fmt = Decimals > 0 ? $"F{Decimals}" : "0";
        string formatted = Value.ToString(fmt, CultureInfo.InvariantCulture);
        if (forceUpdateFocused || !InputBox.IsKeyboardFocused)
        {
            InputBox.Text = formatted;
        }

        if (string.IsNullOrEmpty(Suffix))
        {
            SuffixText.Visibility = Visibility.Collapsed;
        }
        else
        {
            SuffixText.Text = Suffix;
            SuffixText.Visibility = Visibility.Visible;
        }
    }

    private void StepBy(int direction)
    {
        if (!string.IsNullOrEmpty(DisplayOverride)) return;
        double step = Step > 1e-6 ? Step : 1.0;
        double current = Value;
        double next = direction > 0
            ? Math.Floor(current / step + 1e-6) * step + step
            : Math.Ceiling(current / step - 1e-6) * step - step;

        double clamped = Normalize(next);
        if (Math.Abs(clamped - Value) > 1e-6)
        {
            Value = clamped;
        }
        else
        {
            RefreshDisplay(forceUpdateFocused: true);
        }
    }

    private void CommitText()
    {
        if (!string.IsNullOrEmpty(DisplayOverride)) return;
        string raw = (InputBox.Text ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(Suffix) && raw.EndsWith(Suffix.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            raw = raw[..^Suffix.Trim().Length].Trim();
        }
        raw = raw.TrimEnd('%');

        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ||
            double.TryParse(raw, NumberStyles.Float, CultureInfo.CurrentCulture, out parsed))
        {
            double clamped = Normalize(parsed);
            if (Math.Abs(clamped - Value) > 1e-6)
                Value = clamped;
            else
                RefreshDisplay(forceUpdateFocused: true);
        }
        else
        {
            RefreshDisplay(forceUpdateFocused: true);
        }
    }

    private void OnDecrementClick(object sender, RoutedEventArgs e) => StepBy(-1);

    private void OnIncrementClick(object sender, RoutedEventArgs e) => StepBy(1);

    private void OnInputPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!InputBox.IsKeyboardFocusWithin && !InputBox.IsReadOnly)
        {
            e.Handled = true;
            InputBox.Focus();
        }
    }

    private void OnInputGotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!InputBox.IsReadOnly)
        {
            PillBorder.BorderBrush = FocusedBorderBrush;
            InputBox.SelectAll();
        }
    }

    private void OnInputLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        PillBorder.BorderBrush = NormalBorderBrush;
        CommitText();
    }

    private void OnInputPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (InputBox.IsReadOnly) return;

        if (e.Key == Key.Enter)
        {
            CommitText();
            InputBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            RefreshDisplay(forceUpdateFocused: true);
            InputBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Up)
        {
            StepBy(1);
            InputBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            StepBy(-1);
            InputBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnInputMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!InputBox.IsKeyboardFocusWithin || InputBox.IsReadOnly) return;
        StepBy(e.Delta > 0 ? 1 : -1);
        InputBox.SelectAll();
        e.Handled = true;
    }

    private static SolidColorBrush CreateFrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
