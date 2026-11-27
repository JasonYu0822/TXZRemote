using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using TXZRemote.App.Services;
using TXZRemote.Core.Abstractions;
using TXZRemote.Infrastructure.Adb;
using TXZRemote.Infrastructure.Devices;
using TXZRemote.Infrastructure.Pairing;
using TXZRemote.Infrastructure.Settings;
using TXZRemote.Infrastructure.Tts;
using TXZRemote.Platform.SingleInstance;
using TXZRemote.Platform.Resources;
using TXZRemote.Media.VirtualMic;

namespace TXZRemote.App;

public partial class App : Application
{
    private readonly ServiceProvider services;
    private readonly SingleInstanceGuard instanceGuard;
    private Window? mainWindow;
    private DispatcherQueue? uiDispatcher;

    public static App Instance => (App)Current;

    public Window? MainWindow => mainWindow;

    public bool TryOpenMonitorWindow()
    {
        return mainWindow is MainWindow window &&
            window.OpenMonitorWindow();
    }

    public App()
    {
        UnhandledException += App_UnhandledException;
        InitializeComponent();
        var collection = new ServiceCollection();
        collection.AddSingleton(new SettingsStore(SettingsStore.DefaultPath));
        collection.AddSingleton<AdbRunner>();
        collection.AddSingleton<IAdbRunner>(provider => provider.GetRequiredService<AdbRunner>());
        collection.AddSingleton<RuntimeResourceService>();
        collection.AddSingleton<DeviceRefreshService>();
        collection.AddSingleton<PairingService>();
        collection.AddSingleton<EdgeTtsClient>();
        collection.AddSingleton<EdgeTtsSpeechService>();
        collection.AddSingleton(new HttpClient());
        collection.AddSingleton(provider => new TXZRemote.Infrastructure.Location.GeocodeService(
            provider.GetRequiredService<HttpClient>()));
        collection.AddSingleton<Core.Abstractions.IPcmSpeechSynthesizer>(
            provider => provider.GetRequiredService<EdgeTtsSpeechService>());
        services = collection.BuildServiceProvider();
        instanceGuard = SingleInstanceGuard.Acquire();
        instanceGuard.ActivationRequested += OnActivationRequested;
    }

    private static void App_UnhandledException(
        object sender,
        Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        try
        {
            File.WriteAllText(
                Path.Combine(Path.GetTempPath(), "txz-winui-crash.log"),
                e.Exception.ToString());
        }
        catch
        {
        }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (!instanceGuard.IsPrimary)
        {
            Exit();
            return;
        }

        uiDispatcher = DispatcherQueue.GetForCurrentThread();
        var window = new MainWindow();
        mainWindow = window;
        window.Activate();
        _ = InitializeRuntimeAsync(window);
    }

    private async Task InitializeRuntimeAsync(MainWindow window)
    {
        try
        {
            var resources = services.GetRequiredService<RuntimeResourceService>();
            var paths = await resources.PrepareAsync(CancellationToken.None);
            window.SetApplicationIcon(paths.AppIconPath);

            var adb = services.GetRequiredService<AdbRunner>();
            adb.ConfigureBundledPath(paths.AdbPath);
            var settings = services.GetRequiredService<SettingsStore>().Current;
            adb.Configure(settings.AdbMode, settings.AdbCustomPath);

            var version = await adb.ReadVersionAsync(CancellationToken.None);
            var session = new AppSession(
                adb,
                adb,
                services.GetRequiredService<SettingsStore>(),
                services.GetRequiredService<DeviceRefreshService>(),
                services.GetRequiredService<PairingService>(),
                DispatcherQueue.GetForCurrentThread(),
                services.GetRequiredService<Core.Abstractions.IPcmSpeechSynthesizer>(),
                services.GetRequiredService<TXZRemote.Infrastructure.Location.GeocodeService>(),
                paths);
            window.AttachSession(session);
            await session.BootstrapAsync(CancellationToken.None);
            try
            {
                await session.RestorePendingVirtualMicIsolationAsync(
                    CancellationToken.None);
            }
            catch
            {
            }
            window.SetRuntimeStatus(
                string.IsNullOrEmpty(version)
                    ? $"运行时资源已校验\nADB {paths.AdbPath}"
                    : $"运行时资源已校验\n{version}");
        }
        catch (Exception error)
        {
            window.SetRuntimeStatus($"运行时资源准备失败\n{error.Message}");
        }
    }

    private void OnActivationRequested(object? sender, EventArgs e)
    {
        uiDispatcher?.TryEnqueue(() =>
        {
            if (mainWindow is not null)
            {
                mainWindow.Activate();
            }
        });
    }
}
