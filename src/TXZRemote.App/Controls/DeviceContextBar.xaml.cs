using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TXZRemote.App.Services;

namespace TXZRemote.App.Controls;

public sealed partial class DeviceContextBar : UserControl
{
    private AppSession? session;

    public DeviceContextBar()
    {
        InitializeComponent();
    }

    public void Attach(AppSession appSession)
    {
        if (ReferenceEquals(session, appSession))
        {
            return;
        }

        if (session is not null)
        {
            session.PropertyChanged -= Session_PropertyChanged;
        }

        session = appSession;
        session.PropertyChanged += Session_PropertyChanged;
        UpdateText();
    }

    private void Session_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSession.TargetDevice)
            or nameof(AppSession.TargetSerial)
            or nameof(AppSession.Nicknames)
            or nameof(AppSession.IsBusy))
        {
            UpdateText();
        }
    }

    private void UpdateText()
    {
        if (session is null)
        {
            TargetText.Text = "尚未连接设备";
            BusyText.Visibility = Visibility.Collapsed;
            return;
        }

        TargetText.Text = session.TargetDevice is { } device
            ? session.DisplayName(device)
            : "尚未连接设备";
        BusyText.Visibility = session.IsBusy ? Visibility.Visible : Visibility.Collapsed;
    }
}
