using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using TXZRemote.App.Services;
using TXZRemote.Core.Commands;
using TXZRemote.Core.Domain;

namespace TXZRemote.App.Pages;

public partial class ApplicationsPageViewModel : ObservableObject
{
    private readonly ObservableCollection<ProcessInfo> filtered = [];
    private readonly DispatcherQueueTimer refreshTimer;
    private AppSession? session;
    private string filter = "txz";
    private bool autoRefresh;
    private bool processLoading;
    private bool busy;
    private bool hasTarget;
    private ProcessInfo? selectedProcess;

    public ApplicationsPageViewModel()
    {
        refreshTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        refreshTimer.Interval = TimeSpan.FromSeconds(5);
        refreshTimer.Tick += async (_, _) =>
        {
            if (session is not null && !session.IsBusy && session.TargetSerial is not null)
            {
                await RefreshAsync(force: true);
            }
        };
    }

    public ObservableCollection<ProcessInfo> FilteredProcesses => filtered;

    public string Filter
    {
        get => filter;
        set
        {
            if (SetProperty(ref filter, value))
            {
                RebuildFiltered();
            }
        }
    }

    public bool AutoRefresh
    {
        get => autoRefresh;
        set
        {
            if (!SetProperty(ref autoRefresh, value))
            {
                return;
            }

            if (value)
            {
                refreshTimer.Start();
            }
            else
            {
                refreshTimer.Stop();
            }
        }
    }

    public bool ProcessLoading
    {
        get => processLoading;
        private set
        {
            if (SetProperty(ref processLoading, value))
            {
                OnPropertyChanged(nameof(CanRefresh));
                OnPropertyChanged(nameof(EmptyTitle));
            }
        }
    }

    public bool Busy
    {
        get => busy;
        private set
        {
            if (SetProperty(ref busy, value))
            {
                NotifyActionStates();
            }
        }
    }

    public bool HasTarget
    {
        get => hasTarget;
        private set
        {
            if (SetProperty(ref hasTarget, value))
            {
                NotifyActionStates();
            }
        }
    }

    public ProcessInfo? SelectedProcess
    {
        get => selectedProcess;
        set
        {
            if (SetProperty(ref selectedProcess, value))
            {
                NotifyActionStates();
                OnPropertyChanged(nameof(SelectedSummary));
                OnPropertyChanged(nameof(HasSelection));
            }
        }
    }

    public bool HasSelection => SelectedProcess is not null;

    public bool SelectedIsApplication =>
        SelectedProcess is not null &&
        ProcessListParser.IsApplicationProcess(SelectedProcess);

    public bool CanRefresh => !Busy && HasTarget && !ProcessLoading;

    public bool CanOperate => !Busy && HasTarget;

    public bool CanOperateSelected => CanOperate && HasSelection;

    public bool CanOperateApplication => CanOperateSelected && SelectedIsApplication;

    public bool HasNoProcesses => FilteredProcesses.Count == 0;

    public string EmptyTitle => ProcessLoading ? "正在加载进程" : "没有符合条件的进程";

    public string SelectedSummary => SelectedProcess is null
        ? "选择进程以执行操作"
        : $"{SelectedProcess.Name}\nPID {SelectedProcess.Pid}";

    public string SelectedPackage => SelectedProcess is null
        ? ""
        : ProcessListParser.ApplicationPackage(SelectedProcess.Name);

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
        ProcessLoading = session.ProcessLoading;
        Busy = session.IsBusy;
        HasTarget = session.TargetSerial is not null;
        RebuildFiltered();
    }

    public void Detach()
    {
        refreshTimer.Stop();
        if (session is not null)
        {
            session.PropertyChanged -= Session_PropertyChanged;
        }

        session = null;
    }

    public async Task RefreshAsync(bool force)
    {
        if (session is null || !HasTarget || Busy)
        {
            return;
        }

        SelectedProcess = null;
        await session.LoadProcessesAsync(force);
        RebuildFiltered();
    }

    public async Task KillAsync()
    {
        if (session is null || SelectedProcess is null)
        {
            return;
        }

        await session.KillProcessAsync(SelectedProcess.Pid);
        await RefreshAsync(force: true);
    }

    public async Task ForceStopAsync()
    {
        if (session is null || SelectedProcess is null)
        {
            return;
        }

        await session.ForceStopProcessAsync(SelectedProcess.Pid);
        await RefreshAsync(force: true);
    }

    public async Task ClearDataAsync()
    {
        if (session is null || SelectedProcess is null)
        {
            return;
        }

        await session.ClearAppDataAsync(SelectedProcess.Pid);
        await RefreshAsync(force: true);
    }

    public async Task UninstallAsync()
    {
        if (session is null || SelectedProcess is null)
        {
            return;
        }

        await session.UninstallAppAsync(SelectedProcess.Pid);
        await RefreshAsync(force: true);
    }

    public async Task InstallApkAsync(string path)
    {
        if (session is null)
        {
            return;
        }

        await session.InstallApkAsync(path);
        await RefreshAsync(force: true);
    }

    private void Session_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (session is null)
        {
            return;
        }

        if (e.PropertyName is nameof(AppSession.Processes)
            or nameof(AppSession.ProcessLoading)
            or nameof(AppSession.IsBusy)
            or nameof(AppSession.TargetSerial))
        {
            ProcessLoading = session.ProcessLoading;
            Busy = session.IsBusy;
            HasTarget = session.TargetSerial is not null;
            RebuildFiltered();
        }

        if (e.PropertyName == nameof(AppSession.TargetSerial))
        {
            _ = RefreshAsync(force: false);
        }
    }

    private void RebuildFiltered()
    {
        if (session is null)
        {
            filtered.Clear();
            NotifyFilteredState();
            return;
        }

        var query = Filter.Trim().ToLowerInvariant();
        var matches = session.Processes
            .Where(process =>
                query.Length == 0 ||
                process.Name.ToLowerInvariant().Contains(query) ||
                process.Pid.ToLowerInvariant().Contains(query))
            .Take(300)
            .ToArray();

        filtered.Clear();
        foreach (var process in matches)
        {
            filtered.Add(process);
        }

        if (SelectedProcess is not null &&
            !matches.Any(process => process.Pid == SelectedProcess.Pid))
        {
            SelectedProcess = null;
        }

        NotifyFilteredState();
    }

    private void NotifyFilteredState()
    {
        OnPropertyChanged(nameof(FilteredProcesses));
        OnPropertyChanged(nameof(HasNoProcesses));
        OnPropertyChanged(nameof(EmptyTitle));
    }

    private void NotifyActionStates()
    {
        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(CanOperate));
        OnPropertyChanged(nameof(CanOperateSelected));
        OnPropertyChanged(nameof(CanOperateApplication));
        OnPropertyChanged(nameof(SelectedIsApplication));
        OnPropertyChanged(nameof(SelectedPackage));
        OnPropertyChanged(nameof(SelectedSummary));
    }
}
