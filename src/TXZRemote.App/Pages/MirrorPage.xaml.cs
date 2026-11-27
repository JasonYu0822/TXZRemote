using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using TXZRemote.App.Media;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;
using TXZRemote.Core.Protocol;
using TXZRemote.Media.Interop;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace TXZRemote.App.Pages;

public sealed partial class MirrorPage : Page
{
    private uint pointerId;
    private bool pointerActive;
    private double lastPointX;
    private double lastPointY;

    public MirrorPage()
    {
        InitializeComponent();
        var backend = new D3D11SwapChainNv12Backend(MirrorSurface);
        ViewModel.SetPresenter(new Nv12FramePresenter(backend));
    }

    public MirrorPageViewModel ViewModel { get; } = new();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is PageNavigationContext context)
        {
            ViewModel.Attach(context.Session);
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        ReleasePointer();
        ViewModel.Detach();
        base.OnNavigatedFrom(e);
    }

    private async void Start_Click(
        object sender,
        RoutedEventArgs e)
    {
        await ViewModel.StartAsync();
    }

    private async void Stop_Click(
        object sender,
        RoutedEventArgs e)
    {
        await ViewModel.StopAsync();
    }

    private async void ControlToggle_Toggled(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggle &&
            toggle.IsOn != ViewModel.ControlEnabled)
        {
            await ViewModel.SetControlEnabledAsync(toggle.IsOn);
        }
    }

    private async void RemoteKey_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        if (button.Tag is RemoteKeyId key)
        {
            await ViewModel.PressRemoteKeyAsync(key);
            return;
        }

        if (Enum.TryParse<RemoteKeyId>(
                button.Tag?.ToString(),
                ignoreCase: true,
                out key))
        {
            await ViewModel.PressRemoteKeyAsync(key);
        }
    }

    private void OpenMonitor_Click(
        object sender,
        RoutedEventArgs e)
    {
        App.Instance.TryOpenMonitorWindow();
    }

    private void DismissNotice_Click(
        object sender,
        RoutedEventArgs e)
    {
        ViewModel.DismissLocalNotice();
    }

    private void SessionInfoGrid_SizeChanged(
        object sender,
        SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < 680;
        if (narrow)
        {
            Grid.SetRow(ControlStack, 1);
            Grid.SetColumn(ControlStack, 0);
            SessionInfoGrid.ColumnDefinitions[1].Width =
                new GridLength(0);
        }
        else
        {
            Grid.SetRow(ControlStack, 0);
            Grid.SetColumn(ControlStack, 1);
            SessionInfoGrid.ColumnDefinitions[1].Width =
                GridLength.Auto;
        }
    }

    private void MirrorSurface_PointerPressed(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (!ViewModel.CanInteract)
        {
            return;
        }

        MirrorInputHost.Focus(FocusState.Pointer);
        var point = e.GetCurrentPoint(MirrorSurface);
        pointerActive = ViewModel.SendTouch(
            TouchAction.Down,
            e.Pointer.PointerId,
            point.Position.X,
            point.Position.Y,
            MirrorSurface.ActualWidth,
            MirrorSurface.ActualHeight);
        if (!pointerActive)
        {
            return;
        }

        pointerId = e.Pointer.PointerId;
        lastPointX = point.Position.X;
        lastPointY = point.Position.Y;
        MirrorSurface.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private async void MirrorInputHost_KeyDown(
        object sender,
        KeyRoutedEventArgs e)
    {
        if (!ViewModel.CanInteract)
        {
            return;
        }

        var control = MirrorKeyboard.IsControlDown();
        var alt = MirrorKeyboard.IsAltDown();
        var windows = MirrorKeyboard.IsWindowsDown();
        if (control && e.Key == VirtualKey.V)
        {
            e.Handled = true;
            await PasteClipboardAsync();
            return;
        }

        if (control || alt || windows)
        {
            return;
        }

        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            ViewModel.SendBack(KeyAction.Down);
            ViewModel.SendBack(KeyAction.Up);
            return;
        }

        if (MirrorKeyboard.TryMapKey(e.Key, out var keycode))
        {
            e.Handled = true;
            if (e.KeyStatus.RepeatCount == 0)
            {
                ViewModel.SendKey(KeyAction.Down, keycode);
            }
        }
    }

    private void MirrorInputHost_KeyUp(
        object sender,
        KeyRoutedEventArgs e)
    {
        if (!ViewModel.CanInteract ||
            !MirrorKeyboard.TryMapKey(e.Key, out var keycode))
        {
            return;
        }

        e.Handled = true;
        ViewModel.SendKey(KeyAction.Up, keycode);
    }

    private void MirrorInputHost_CharacterReceived(
        UIElement sender,
        CharacterReceivedRoutedEventArgs e)
    {
        if (!ViewModel.CanInteract ||
            e.Character < 0x20 ||
            e.Character == 0x7f ||
            char.IsSurrogate((char)e.Character) ||
            MirrorKeyboard.IsControlDown() ||
            MirrorKeyboard.IsAltDown())
        {
            return;
        }

        e.Handled = ViewModel.SendText(
            char.ConvertFromUtf32(e.Character));
    }

    private async Task PasteClipboardAsync()
    {
        try
        {
            var content = Clipboard.GetContent();
            if (!content.Contains(StandardDataFormats.Text))
            {
                return;
            }

            var text = await content.GetTextAsync();
            ViewModel.SendText(text);
        }
        catch
        {
        }
    }

    private void MirrorSurface_PointerMoved(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (!pointerActive || e.Pointer.PointerId != pointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(MirrorSurface);
        lastPointX = point.Position.X;
        lastPointY = point.Position.Y;
        ViewModel.SendTouch(
            TouchAction.Move,
            pointerId,
            lastPointX,
            lastPointY,
            MirrorSurface.ActualWidth,
            MirrorSurface.ActualHeight);
        e.Handled = true;
    }

    private void MirrorSurface_PointerReleased(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (!pointerActive || e.Pointer.PointerId != pointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(MirrorSurface);
        lastPointX = point.Position.X;
        lastPointY = point.Position.Y;
        ViewModel.SendTouch(
            TouchAction.Up,
            pointerId,
            lastPointX,
            lastPointY,
            MirrorSurface.ActualWidth,
            MirrorSurface.ActualHeight);
        ReleasePointer();
        e.Handled = true;
    }

    private void MirrorSurface_PointerCanceled(
        object sender,
        PointerRoutedEventArgs e)
    {
        CancelPointer();
    }

    private void MirrorSurface_PointerCaptureLost(
        object sender,
        PointerRoutedEventArgs e)
    {
        CancelPointer();
    }

    private void MirrorSurface_PointerWheelChanged(
        object sender,
        PointerRoutedEventArgs e)
    {
        if (!ViewModel.CanInteract)
        {
            return;
        }

        var point = e.GetCurrentPoint(MirrorSurface);
        var amount = point.Properties.MouseWheelDelta / 40.0;
        ViewModel.SendScroll(
            point.Position.X,
            point.Position.Y,
            MirrorSurface.ActualWidth,
            MirrorSurface.ActualHeight,
            point.Properties.IsHorizontalMouseWheel ? amount : 0,
            point.Properties.IsHorizontalMouseWheel ? 0 : amount);
        e.Handled = true;
    }

    private void CancelPointer()
    {
        if (!pointerActive)
        {
            return;
        }

        ViewModel.SendTouch(
            TouchAction.Up,
            pointerId,
            lastPointX,
            lastPointY,
            MirrorSurface.ActualWidth,
            MirrorSurface.ActualHeight);
        pointerActive = false;
    }

    private void ReleasePointer()
    {
        if (!pointerActive)
        {
            return;
        }

        pointerActive = false;
        MirrorSurface.ReleasePointerCaptures();
    }
}
