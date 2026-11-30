using System;
using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;

namespace LatigoCursor.UI;

public partial class MainWindow : Window
{
    private readonly App _app;
    private bool _isInitialized;

    public MainWindow(App app)
    {
        _app = app;
        InitializeComponent();
        _isInitialized = true;
        RefreshStatusUi();
    }

    public void RefreshStatusUi()
    {
        if (!_isInitialized) return;

        bool active = _app.IsMasterEnabled;
        StatusText.Text = active ? "ACTIVO" : "PAUSADO";
        StatusText.Foreground = new SolidColorBrush(active
            ? Color.FromRgb(74, 222, 128)
            : Color.FromRgb(248, 113, 113));
        StatusBadge.Background = new SolidColorBrush(active
            ? Color.FromRgb(20, 83, 45)
            : Color.FromRgb(127, 29, 29));

        ToggleButton.Content = active ? "Desactivar Látigo" : "Activar Látigo";
        ToggleButton.Background = new SolidColorBrush(active
            ? Color.FromRgb(217, 119, 6)
            : Color.FromRgb(22, 163, 74));
    }

    public void UpdateCounter(int count)
    {
        CounterText.Text = $"Latigazos dados: {count}";
    }

    private void ToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _app.SetMasterEnabled(!_app.IsMasterEnabled);
        RefreshStatusUi();
    }

    private void OptionChanged(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized) return;

        _app.SetTriggerOptions(
            onClick: ClickTriggerCheck.IsChecked == true,
            onFlick: FlickTriggerCheck.IsChecked == true,
            showVisual: VisualAnimCheck.IsChecked == true);
    }

    private void CursorOptionChanged(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized) return;

        _app.SetReplaceCursor(ReplaceCursorCheck.IsChecked == true);
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isInitialized) return;

        int pct = (int)Math.Round(VolumeSlider.Value);
        VolumeLabel.Text = $"{pct}%";
        _app.SetVolume(pct / 100.0);
    }

    private void SensitivitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_isInitialized) return;

        double val = SensitivitySlider.Value / 100.0;
        SensitivityLabel.Text = val switch
        {
            < 0.35 => "Baja",
            < 0.72 => "Media",
            _ => "Alta"
        };
        _app.SetFlickSensitivity(val);
    }

    private void TestWhipButton_Click(object sender, RoutedEventArgs e)
    {
        _app.TriggerTestWhip();
    }

    private void MinimizeTrayButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _app.ShowTrayBalloon("Látigo Cursor sigue activo", "Haz doble clic en el ícono de la bandeja para abrir el panel.");
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _app.ExitCleanly();
    }
}
