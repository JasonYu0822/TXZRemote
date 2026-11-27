using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;

namespace TXZRemote.App.Pages;

public partial class LogsPageViewModel : ObservableObject, IDisposable
{
    private AppSession? session;
    private bool captureLogcatOnLog;

    public ObservableCollection<LogRowViewModel> Rows { get; } = [];

    public bool CaptureLogcatOnLog
    {
        get => captureLogcatOnLog;
        set
        {
            if (!SetProperty(ref captureLogcatOnLog, value))
            {
                return;
            }

            session?.SetCaptureLogcatOnLog(value);
        }
    }

    public int Count => Rows.Count;

    public string CountText => $"{Count} 条";

    public bool HasRows => Rows.Count > 0;

    public void Attach(AppSession appSession)
    {
        if (ReferenceEquals(session, appSession))
        {
            return;
        }

        Detach();
        session = appSession;
        session.PropertyChanged += Session_PropertyChanged;
        session.Logs.CollectionChanged += Logs_CollectionChanged;
        captureLogcatOnLog = session.CaptureLogcatOnLog;
        OnPropertyChanged(nameof(CaptureLogcatOnLog));
        RebuildRows();
    }

    public void Detach()
    {
        if (session is not null)
        {
            session.PropertyChanged -= Session_PropertyChanged;
            session.Logs.CollectionChanged -= Logs_CollectionChanged;
        }

        session = null;
        Rows.Clear();
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasRows));
    }

    public void ClearLogs()
    {
        session?.ClearLogs();
    }

    public string BuildExportText()
    {
        if (session is null)
        {
            return "";
        }

        var builder = new StringBuilder();
        foreach (var entry in session.Logs.OrderByDescending(item => item.Date))
        {
            builder
                .Append('[')
                .Append(FormatTime(entry.Date))
                .Append("] ")
                .Append(LevelSymbol(entry.Level))
                .Append(' ')
                .Append(entry.Text)
                .AppendLine();
            if (string.IsNullOrEmpty(entry.Detail))
            {
                continue;
            }

            foreach (var line in entry.Detail.Split('\n'))
            {
                builder.Append("    ").AppendLine(line);
            }
        }

        return builder.ToString();
    }

    public void Dispose()
    {
        Detach();
    }

    private void Session_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (session is null)
        {
            return;
        }

        if (e.PropertyName == nameof(AppSession.CaptureLogcatOnLog))
        {
            if (captureLogcatOnLog != session.CaptureLogcatOnLog)
            {
                captureLogcatOnLog = session.CaptureLogcatOnLog;
                OnPropertyChanged(nameof(CaptureLogcatOnLog));
            }
            return;
        }

        if (e.PropertyName == nameof(AppSession.Logs))
        {
            RebuildRows();
        }
    }

    private void Logs_CollectionChanged(
        object? sender,
        NotifyCollectionChangedEventArgs e)
    {
        RebuildRows();
    }

    private void RebuildRows()
    {
        Rows.Clear();
        if (session is not null)
        {
            foreach (var entry in session.Logs.OrderByDescending(item => item.Date))
            {
                Rows.Add(new LogRowViewModel(entry));
            }
        }

        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasRows));
    }

    private static string FormatTime(DateTimeOffset value)
    {
        return value.ToLocalTime().ToString(
            "HH:mm:ss",
            CultureInfo.InvariantCulture);
    }

    private static string LevelSymbol(LogLevel level)
    {
        return level switch
        {
            LogLevel.Success => "✓",
            LogLevel.Warning => "!",
            LogLevel.Error => "✕",
            _ => "›"
        };
    }
}

public sealed class LogRowViewModel
{
    public LogRowViewModel(LogEntry entry)
    {
        Text = entry.Text;
        TimeText = entry.Date
            .ToLocalTime()
            .ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        Detail = entry.Detail ?? "";
        HasDetail = Detail.Length > 0;
        IsError = entry.Level == LogLevel.Error;
        TextWeight = IsError
            ? Microsoft.UI.Text.FontWeights.SemiBold
            : Microsoft.UI.Text.FontWeights.Normal;
        LevelBrush = levelBrush(entry.Level);
    }

    public string Text { get; }

    public string TimeText { get; }

    public string Detail { get; }

    public bool HasDetail { get; }

    public bool IsError { get; }

    public Windows.UI.Text.FontWeight TextWeight { get; }

    public Brush LevelBrush { get; }

    private static Brush levelBrush(LogLevel level)
    {
        var key = level switch
        {
            LogLevel.Success => "SuccessBrush",
            LogLevel.Warning => "WarningBrush",
            LogLevel.Error => "DangerBrush",
            _ => "MutedBrush"
        };
        return (Brush)Application.Current.Resources[key];
    }
}
