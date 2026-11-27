namespace TXZRemote.Core.Domain;

public enum MicMuteMode
{
    App,
    Device
}

public enum RemoteKeyId
{
    Back,
    Home,
    Power,
    VolumeUp,
    VolumeDown,
    Menu,
    Search,
    DpadUp,
    DpadDown,
    DpadLeft,
    DpadRight,
    DpadCenter,
    MediaPrevious,
    MediaPlayPause,
    MediaNext,
    MediaStop
}

public enum QuickActionId
{
    EnterReverse,
    QuitReverse,
    OpenDebugPage,
    EnableTxzLog,
    EnableSaveVoice,
    EnableYzsLog,
    ClearVoice
}

public enum CallEventKind
{
    Incoming,
    MakeCall,
    Offhook,
    Idle
}
