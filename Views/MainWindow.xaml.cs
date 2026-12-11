using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using VirtuaSwitcher.Models;
using VirtuaSwitcher.ViewModels;

namespace VirtuaSwitcher.Views;

public partial class MainWindow : Window
{
    private bool _recordingHotkey;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HotkeyHandleReady?.Invoke(this, new WindowInteropHelper(this).Handle);
    }

    public event EventHandler<IntPtr>? HotkeyHandleReady;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // Save current preset before hiding, in case the user edited the name without blurring
        SaveCurrent();
        e.Cancel = true;
        Hide();
    }

    // -------------------------------------------------------------------------
    // Auto-save helpers
    // -------------------------------------------------------------------------

    private void SaveCurrent()
    {
        if (DataContext is MainViewModel vm && vm.SelectedPreset is { } preset)
            vm.SavePreset(preset);
    }

    private void NameBox_LostFocus(object sender, RoutedEventArgs e) => SaveCurrent();

    private void Save_Click(object sender, RoutedEventArgs e) => SaveCurrent();

    // -------------------------------------------------------------------------
    // Drag to reorder presets
    // -------------------------------------------------------------------------

    private const double PlaceholderOpacity = 0.3;
    private static readonly Duration SlideDuration = new(TimeSpan.FromMilliseconds(160));

    private System.Windows.Point _dragStart;
    private double _grabOffsetY;
    private PresetViewModel? _dragCandidate;
    private PresetViewModel? _dragged;
    private DragGhostAdorner? _ghost;
    private bool _orderChanged;

    private void PresetList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(PresetList);
        _dragCandidate = null;

        // Don't start a drag from the row's delete button.
        var source = e.OriginalSource as DependencyObject;
        if (FindAncestor<System.Windows.Controls.Button>(source) is not null) return;

        var row = FindAncestor<System.Windows.Controls.ListBoxItem>(source);
        if (row?.DataContext is not PresetViewModel preset) return;

        _dragCandidate = preset;
        _grabOffsetY = e.GetPosition(row).Y;
    }

    private void PresetList_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_dragCandidate is null || e.LeftButton != MouseButtonState.Pressed) return;

        var delta = _dragStart - e.GetPosition(PresetList);
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var dragged = _dragCandidate;
        _dragCandidate = null;
        if (RowFor(dragged) is not { } row) return;

        _dragged = dragged;
        _orderChanged = false;

        // Lift the row: a ghost follows the pointer and the row's slot fades to show where it lands.
        var layer = AdornerLayer.GetAdornerLayer(PresetList);
        if (layer is not null)
        {
            _ghost = new DragGhostAdorner(PresetList, row);
            layer.Add(_ghost);
            MoveGhost(e.GetPosition(PresetList).Y);
        }
        row.Opacity = PlaceholderOpacity;

        try
        {
            System.Windows.DragDrop.DoDragDrop(PresetList,
                new System.Windows.DataObject(typeof(PresetViewModel), dragged),
                System.Windows.DragDropEffects.Move);
        }
        finally
        {
            if (_ghost is not null) layer?.Remove(_ghost);
            _ghost = null;
            _dragged = null;
            foreach (var item in PresetList.Items)
                if (PresetList.ItemContainerGenerator.ContainerFromItem(item) is UIElement container)
                    container.Opacity = 1;
        }

        // Save once the drag ends, whether it was dropped on the list or released elsewhere.
        if (_orderChanged && DataContext is MainViewModel vm)
            vm.CommitPresetOrder();
        PresetList.SelectedItem = dragged;
    }

    private void PresetList_GiveFeedback(object sender, System.Windows.GiveFeedbackEventArgs e)
    {
        // The ghost is the feedback; keep a plain move cursor instead of the OS drag icon.
        e.UseDefaultCursors = false;
        Mouse.SetCursor(System.Windows.Input.Cursors.SizeAll);
        e.Handled = true;
    }

    private void PresetList_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = System.Windows.DragDropEffects.None;
        if (_dragged is null || DataContext is not MainViewModel vm) return;

        e.Effects = System.Windows.DragDropEffects.Move;
        e.Handled = true;

        double pointerY = e.GetPosition(PresetList).Y;
        MoveGhost(pointerY);

        // Swap only once the pointer is past the middle of the neighbouring row, so the list
        // doesn't flicker back and forth while the pointer sits on a boundary.
        var target = PresetAt(e.OriginalSource as DependencyObject);
        if (target is null || ReferenceEquals(target, _dragged) || RowFor(target) is not { } targetRow) return;

        int from = vm.Presets.IndexOf(_dragged);
        int to = vm.Presets.IndexOf(target);
        double targetMid = targetRow.TranslatePoint(new System.Windows.Point(0, targetRow.ActualHeight / 2), PresetList).Y;
        if (to > from ? pointerY < targetMid : pointerY > targetMid) return;

        var before = RowPositions();
        vm.MovePreset(_dragged, to);
        _orderChanged = true;
        PresetList.UpdateLayout();
        SlideRowsFrom(before);

        if (RowFor(_dragged) is { } row) row.Opacity = PlaceholderOpacity;
    }

    private void PresetList_Drop(object sender, System.Windows.DragEventArgs e) => e.Handled = true;

    private void MoveGhost(double pointerY)
    {
        if (_ghost is null) return;
        double top = Math.Clamp(pointerY - _grabOffsetY, 0, Math.Max(0, PresetList.ActualHeight - 24));
        _ghost.MoveTo(0, top);
    }

    private System.Windows.Controls.ListBoxItem? RowFor(PresetViewModel preset) =>
        PresetList.ItemContainerGenerator.ContainerFromItem(preset) as System.Windows.Controls.ListBoxItem;

    private Dictionary<object, double> RowPositions()
    {
        var positions = new Dictionary<object, double>();
        foreach (var item in PresetList.Items)
            if (PresetList.ItemContainerGenerator.ContainerFromItem(item) is UIElement row)
                positions[item] = row.TranslatePoint(new System.Windows.Point(0, 0), PresetList).Y;
        return positions;
    }

    /// <summary>Animates rows from where they were to where the reorder put them, instead of jumping.</summary>
    private void SlideRowsFrom(Dictionary<object, double> before)
    {
        foreach (var item in PresetList.Items)
        {
            if (!before.TryGetValue(item, out double oldY) ||
                PresetList.ItemContainerGenerator.ContainerFromItem(item) is not UIElement row)
                continue;

            double offset = oldY - row.TranslatePoint(new System.Windows.Point(0, 0), PresetList).Y;
            if (Math.Abs(offset) < 0.5) continue;

            var shift = new TranslateTransform(0, offset);
            row.RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(0, SlideDuration)
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
            });
        }
    }

    private static PresetViewModel? PresetAt(DependencyObject? source) =>
        FindAncestor<System.Windows.Controls.ListBoxItem>(source)?.DataContext as PresetViewModel;

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match) return match;
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    // -------------------------------------------------------------------------
    // Hotkey recorder
    // -------------------------------------------------------------------------

    private void HotkeyBox_GotFocus(object sender, RoutedEventArgs e)
    {
        _recordingHotkey = true;
        // Highlight the box to show it's in recording mode — do NOT set .Text
        // (setting Text breaks the OneWay binding permanently)
        if (sender is System.Windows.Controls.TextBox tb)
            tb.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(232, 240, 254));
    }

    private void HotkeyBox_LostFocus(object sender, RoutedEventArgs e)
    {
        _recordingHotkey = false;
        if (sender is System.Windows.Controls.TextBox tb)
            tb.Background = System.Windows.Media.Brushes.White;
    }

    private void HotkeyBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_recordingHotkey) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl
                or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift
                or Key.LWin or Key.RWin
                or Key.Tab or Key.Escape)
            return;

        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None) return;

        var binding = new HotkeyBinding { Modifiers = modifiers, Key = key };

        if (DataContext is MainViewModel mainVm && mainVm.SelectedPreset is { } preset)
        {
            preset.Hotkey = binding; // PropertyChanged fires → OneWay binding updates TextBox
            mainVm.SavePreset(preset);
        }

        _recordingHotkey = false;
        if (sender is System.Windows.Controls.TextBox box)
            box.Background = System.Windows.Media.Brushes.White;
    }

    private void ClearHotkey_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel mainVm && mainVm.SelectedPreset is { } preset)
        {
            preset.Hotkey = null;
            mainVm.SavePreset(preset);
        }
    }

    // -------------------------------------------------------------------------
    // Reset Windows display memory
    // -------------------------------------------------------------------------

    private async void ResetDisplayMemory_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel mainVm) return;

        var confirm = System.Windows.MessageBox.Show(
            this,
            "This clears the display layouts Windows remembers for each combination of " +
            "monitors, so it stops reverting to old ones.\n\n" +
            "A backup of the registry key is saved first, then Windows will ask for admin " +
            "permission. Your VirtuaSwitcher presets are not affected.\n\n" +
            "After restarting, apply your preset once so Windows saves it again.\n\n" +
            "Continue?",
            "Reset Windows Display Memory",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        bool success = await mainVm.ResetWindowsDisplayMemoryAsync();
        if (!success) return;

        var restart = System.Windows.MessageBox.Show(
            this,
            "Windows display memory was cleared. A restart is needed to finish.\n\n" +
            "Restart now? Save any open work first.",
            "Reset Windows Display Memory",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (restart == MessageBoxResult.Yes)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "shutdown.exe",
                Arguments = "/r /t 0",
                UseShellExecute = false,
                CreateNoWindow = true
            });
    }

    private void AudioCombo_DropDownOpened(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel mainVm && mainVm.SelectedPreset is { } preset)
            preset.RefreshAudioDevices();
    }

    private void ClearAudio_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel mainVm && mainVm.SelectedPreset is { } preset)
            preset.ClearAudioDevice();
    }
}
