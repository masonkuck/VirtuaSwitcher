using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using VirtuaSwitcher.Models;
using VirtuaSwitcher.ViewModels;

namespace VirtuaSwitcher.Views;

/// <summary>The Presets page: the reorderable list on the left and the selected preset's details.</summary>
public partial class PresetsView : System.Windows.Controls.UserControl
{
    public PresetsView()
    {
        InitializeComponent();
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private void NameBox_LostFocus(object sender, RoutedEventArgs e) => ViewModel?.FlushPendingSave();

    private void AudioCombo_DropDownOpened(object? sender, EventArgs e) => ViewModel?.SelectedPreset?.RefreshAudioDevices();

    /// <summary>
    /// Clears the preset's audio device when the user picks "No change". Only a pick made in the
    /// open list or with the keyboard counts: when the presets switch, the ComboBox can push
    /// "No change" on its own, and that must never erase a saved device.
    /// </summary>
    private void AudioCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo || !(combo.IsDropDownOpen || combo.IsKeyboardFocusWithin)) return;
        if (e.AddedItems is [AudioDeviceOption { IsNoChange: true }] && ViewModel?.SelectedPreset is { HasAudioDevice: true } preset)
            preset.ClearAudioDevice();
    }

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

        // Don't start a drag from a button inside a row.
        var source = e.OriginalSource as DependencyObject;
        if (FindAncestor<System.Windows.Controls.Button>(source) is not null) return;

        var row = FindAncestor<ListBoxItem>(source);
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
        if (_orderChanged)
            ViewModel?.CommitPresetOrder();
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
        if (_dragged is null || ViewModel is not { } vm) return;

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

    private ListBoxItem? RowFor(PresetViewModel preset) =>
        PresetList.ItemContainerGenerator.ContainerFromItem(preset) as ListBoxItem;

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
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, SlideDuration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }
    }

    private static PresetViewModel? PresetAt(DependencyObject? source) =>
        FindAncestor<ListBoxItem>(source)?.DataContext as PresetViewModel;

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
    // Hotkey recorder: click the box, then press the keys
    // -------------------------------------------------------------------------

    private void HotkeyBox_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        HotkeyBox.Focus();
        Keyboard.Focus(HotkeyBox);
        e.Handled = true;
    }

    private void HotkeyBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => ShowRecording(true);

    private void HotkeyBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => ShowRecording(false);

    private void ShowRecording(bool recording)
    {
        HotkeyOutline.SetResourceReference(Shape.StrokeProperty, recording ? "AccentBrush" : "BorderBrush");
        HotkeyOutline.StrokeThickness = recording ? 2 : 1;
        HotkeyOutline.StrokeDashArray = recording ? null : new DoubleCollection { 4, 3 };
        HotkeyKeysPanel.Visibility = recording ? Visibility.Collapsed : Visibility.Visible;
        HotkeyPrompt.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HotkeyBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Tab moves on, Escape gives up; neither is recorded.
        if (key == Key.Tab) return;
        e.Handled = true;
        if (key == Key.Escape)
        {
            Keyboard.ClearFocus();
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl
                or Key.LeftAlt or Key.RightAlt
                or Key.LeftShift or Key.RightShift
                or Key.LWin or Key.RWin)
            return;

        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None) return;

        ViewModel?.SetHotkey(new HotkeyBinding { Modifiers = modifiers, Key = key });
        Keyboard.ClearFocus();
    }
}
