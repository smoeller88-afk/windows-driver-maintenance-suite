using System.Windows;
using System.Windows.Controls;

namespace DriverSuite.App;

/// <summary>
/// Behebt einen bekannten WPF-Fehler: Ein DataGrid, das beim ersten Befüllen ausgeblendet ist
/// (z. B. auf einer noch nicht geöffneten Seite), berechnet seine Spaltenbreiten mit Breite 0
/// und zeigt danach alle Spalten in Mindestbreite (ca. 20 px) an. Beim Sichtbarwerden werden die
/// Breiten deshalb neu gesetzt, damit WPF sie neu berechnet.
/// </summary>
public static class DataGridColumnFix
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(DataGridColumnFix), new PropertyMetadata(false, OnChanged));

    public static bool GetIsEnabled(DependencyObject o) => (bool)o.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject o, bool value) => o.SetValue(IsEnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid) return;
        grid.IsVisibleChanged -= OnVisibleChanged;
        grid.SizeChanged -= OnSizeChanged;
        if ((bool)e.NewValue)
        {
            grid.IsVisibleChanged += OnVisibleChanged;
            grid.SizeChanged += OnSizeChanged;
        }
    }

    private static void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is DataGrid grid && grid.IsVisible) ScheduleReset(grid);
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Erste echte Breite nach dem Einblenden: jetzt können die Spalten korrekt verteilt werden.
        if (sender is DataGrid grid && e.WidthChanged && e.PreviousSize.Width < 1 && e.NewSize.Width > 0) ScheduleReset(grid);
    }

    private static void ScheduleReset(DataGrid grid)
    {
        // Erst ausführen, wenn Layout und Rendering durch sind und die tatsächliche Breite feststeht.
        grid.Dispatcher.BeginInvoke(() =>
        {
            if (!grid.IsVisible || grid.ActualWidth < 1) return;
            foreach (var column in grid.Columns)
            {
                var width = column.Width;
                column.Width = 0;
                column.Width = width;
            }
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }
}
