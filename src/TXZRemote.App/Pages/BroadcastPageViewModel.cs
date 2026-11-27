using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using TXZRemote.App.Services;
using TXZRemote.Core.Domain;

namespace TXZRemote.App.Pages;

public partial class BroadcastPageViewModel : ObservableObject, IDisposable
{
    private AppSession? session;
    private string voiceText = "";
    private string broadcastAction = AppSession.DefaultBroadcastAction;
    private string uriTemplate = AppSession.DefaultUriTemplate;
    private string broadcastExtraArgs = "";
    private string dataUri = "";
    private string broadcastPreview = "";
    private string blockingReason = "";
    private bool busy;
    private IReadOnlyList<BroadcastHistoryItem> favorites = [];
    private IReadOnlyList<BroadcastHistoryItem> recent = [];

    public string VoiceText
    {
        get => voiceText;
        set
        {
            if (!SetProperty(ref voiceText, value))
            {
                return;
            }

            session?.SetVoiceText(value);
            OnPropertyChanged(nameof(CanFavorite));
            OnPropertyChanged(nameof(FavoriteButtonText));
        }
    }

    public string BroadcastAction
    {
        get => broadcastAction;
        set
        {
            if (SetProperty(ref broadcastAction, value))
            {
                session?.SetBroadcastAction(value);
            }
        }
    }

    public string UriTemplate
    {
        get => uriTemplate;
        set
        {
            if (SetProperty(ref uriTemplate, value))
            {
                session?.SetUriTemplate(value);
            }
        }
    }

    public string BroadcastExtraArgs
    {
        get => broadcastExtraArgs;
        set
        {
            if (SetProperty(ref broadcastExtraArgs, value))
            {
                session?.SetBroadcastExtraArgs(value);
            }
        }
    }

    public string DataUri
    {
        get => dataUri;
        private set => SetProperty(ref dataUri, value);
    }

    public string BroadcastPreview
    {
        get => broadcastPreview;
        private set => SetProperty(ref broadcastPreview, value);
    }

    public string BlockingReason
    {
        get => blockingReason;
        private set
        {
            if (SetProperty(ref blockingReason, value))
            {
                OnPropertyChanged(nameof(HasBlockingReason));
                OnPropertyChanged(nameof(CanSend));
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
                OnPropertyChanged(nameof(CanSend));
            }
        }
    }

    public IReadOnlyList<BroadcastHistoryItem> Favorites
    {
        get => favorites;
        private set
        {
            if (SetProperty(ref favorites, value))
            {
                OnPropertyChanged(nameof(HasFavorites));
                OnPropertyChanged(nameof(HasHistory));
            }
        }
    }

    public IReadOnlyList<BroadcastHistoryItem> Recent
    {
        get => recent;
        private set
        {
            if (SetProperty(ref recent, value))
            {
                OnPropertyChanged(nameof(HasRecent));
                OnPropertyChanged(nameof(HasHistory));
            }
        }
    }

    public bool HasFavorites => Favorites.Count > 0;

    public bool HasRecent => Recent.Count > 0;

    public bool HasHistory => HasFavorites || HasRecent;

    public bool HasBlockingReason => BlockingReason.Length > 0;

    public bool CanSend =>
        !Busy &&
        session?.CanSendBroadcast == true;

    public bool CanFavorite => VoiceText.Trim().Length > 0;

    public bool IsFavorite =>
        Favorites.Any(entry =>
            string.Equals(
                entry.Text,
                VoiceText.Trim(),
                StringComparison.Ordinal));

    public string FavoriteButtonText => IsFavorite ? "取消收藏" : "收藏指令";

    public void Attach(AppSession appSession)
    {
        if (ReferenceEquals(session, appSession))
        {
            return;
        }

        Detach();
        session = appSession;
        session.PropertyChanged += Session_PropertyChanged;
        session.VoiceHistory.CollectionChanged += VoiceHistory_CollectionChanged;
        UpdateFromSession();
    }

    public void Detach()
    {
        if (session is not null)
        {
            session.PropertyChanged -= Session_PropertyChanged;
            session.VoiceHistory.CollectionChanged -= VoiceHistory_CollectionChanged;
        }

        session = null;
        Favorites = [];
        Recent = [];
        BlockingReason = "尚未连接会话";
        DataUri = "";
        BroadcastPreview = "";
        Busy = false;
    }

    public async Task SendAsync()
    {
        if (session is null || !CanSend)
        {
            return;
        }

        await session.SendBroadcastAsync();
        UpdateFromSession();
    }

    public void ToggleFavorite()
    {
        if (session is null || !CanFavorite)
        {
            return;
        }

        session.ToggleVoiceFavorite(VoiceText.Trim());
    }

    public void SelectHistory(string text)
    {
        VoiceText = text;
    }

    public void Dispose()
    {
        Detach();
    }

    private void Session_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSession.VoiceText)
            or nameof(AppSession.BroadcastAction)
            or nameof(AppSession.UriTemplate)
            or nameof(AppSession.BroadcastExtraArgs)
            or nameof(AppSession.DataUri)
            or nameof(AppSession.BroadcastPreview)
            or nameof(AppSession.BroadcastBlockingReason)
            or nameof(AppSession.CanSendBroadcast)
            or nameof(AppSession.IsBusy)
            or nameof(AppSession.VoiceHistory)
            or nameof(AppSession.TargetSerial)
            or nameof(AppSession.TargetDevice)
            or nameof(AppSession.Nicknames))
        {
            UpdateFromSession();
        }
    }

    private void VoiceHistory_CollectionChanged(
        object? sender,
        NotifyCollectionChangedEventArgs e)
    {
        RebuildHistory();
    }

    private void UpdateFromSession()
    {
        if (session is null)
        {
            BlockingReason = "尚未连接会话";
            return;
        }

        if (voiceText != session.VoiceText)
        {
            voiceText = session.VoiceText;
            OnPropertyChanged(nameof(VoiceText));
        }

        if (broadcastAction != session.BroadcastAction)
        {
            broadcastAction = session.BroadcastAction;
            OnPropertyChanged(nameof(BroadcastAction));
        }

        if (uriTemplate != session.UriTemplate)
        {
            uriTemplate = session.UriTemplate;
            OnPropertyChanged(nameof(UriTemplate));
        }

        if (broadcastExtraArgs != session.BroadcastExtraArgs)
        {
            broadcastExtraArgs = session.BroadcastExtraArgs;
            OnPropertyChanged(nameof(BroadcastExtraArgs));
        }

        DataUri = session.DataUri;
        BroadcastPreview = session.BroadcastPreview;
        BlockingReason = session.BroadcastBlockingReason;
        Busy = session.IsBusy;
        RebuildHistory();
        OnPropertyChanged(nameof(CanSend));
        OnPropertyChanged(nameof(CanFavorite));
        OnPropertyChanged(nameof(FavoriteButtonText));
    }

    private void RebuildHistory()
    {
        if (session is null)
        {
            Favorites = [];
            Recent = [];
            return;
        }

        Favorites = session.VoiceHistory
            .Where(entry => entry.IsFavorite)
            .Select(entry => new BroadcastHistoryItem(entry.Text, entry.UseCount))
            .ToArray();
        Recent = session.VoiceHistory
            .Where(entry => !entry.IsFavorite)
            .Select(entry => new BroadcastHistoryItem(entry.Text, entry.UseCount))
            .Take(20)
            .ToArray();
        OnPropertyChanged(nameof(IsFavorite));
        OnPropertyChanged(nameof(FavoriteButtonText));
    }
}

public sealed record BroadcastHistoryItem(
    string Text,
    int UseCount)
{
    public string DisplayText => $"{Text}（{UseCount} 次）";
}
