using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.TextInput;
using Avalonia.Layout;
using Avalonia.Media;

namespace StichIT.App;

/// <summary>Schieberegler mit Zahlenfeld. Der Regler deckt den üblichen Bereich ab, im Feld geht alles bis
/// <see cref="Maximum"/>.</summary>
public sealed class NumberSlider : UserControl
{
    private readonly TextBlock _label = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly NumericUpDown _field = new()
    {
        Width = 76, MinHeight = 44, ShowButtonSpinner = false, TextAlignment = TextAlignment.Center, FontSize = 16, FontWeight = FontWeight.SemiBold, FormatString = "0", Increment = 1, ClipValueToMinMax = true, VerticalContentAlignment = VerticalAlignment.Center,
    };
    private readonly Slider _slider = new() { TickFrequency = 1, IsSnapToTickEnabled = true };
    private int _value = 1, _min = 1, _max = 100, _sliderMax = 100;
    private bool _sync;

    public event Action<int>? ValueChanged;

    public NumberSlider()
    {
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(_field, 1);
        head.Children.AddRange([_label, _field]);
        Content = new StackPanel { Children = { head, _slider } };
        _slider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty && !_sync) Set((int)Math.Round(_slider.Value)); };
        _field.ValueChanged += (_, e) => { if (!_sync && e.NewValue is { } v) Set((int)v); };
        // Leeres Feld beim Verlassen wieder füllen
        _field.LostFocus += (_, _) => { if (_field.Value == null) Update(); };
    }

    public string Label { get => _label.Text ?? ""; set => _label.Text = value; }
    public int Minimum { get => _min; set
        {
            _min = value;
            // Die reine Zifferntastatur auf Android hat kein Minus
            TextInputOptions.SetContentType(_field, value < 0 ? TextInputContentType.Number : TextInputContentType.Digits);
            Update();
        } }
    /// <summary>Größter Wert im Zahlenfeld.</summary>
    public int Maximum { get => _max; set { _max = value; _value = Math.Clamp(_value, _min, _max); Update(); } }
    /// <summary>Rechtes Ende des Reglers.</summary>
    public int SliderMaximum { get => _sliderMax; set { _sliderMax = value; Update(); } }
    public int Value { get => _value; set => Set(value); }

    private void Set(int v)
    {
        v = Math.Clamp(v, _min, _max);
        if (v == _value) return;
        _value = v;
        Update();
        ValueChanged?.Invoke(v);
    }

    private void Update()
    {
        _sync = true;
        try
        {
            _slider.Minimum = _min; _slider.Maximum = Math.Min(_sliderMax, _max);
            _slider.Value = Math.Min(_value, _slider.Maximum);
            _field.Minimum = _min; _field.Maximum = _max; _field.Value = _value;
        }
        finally { _sync = false; }
    }
}
