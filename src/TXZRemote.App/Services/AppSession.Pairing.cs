using TXZRemote.Core.Domain;
using TXZRemote.Infrastructure.Pairing;

namespace TXZRemote.App.Services;

public partial class AppSession
{
    private CancellationTokenSource? qrPairingCancellation;

    public string PairBlockingReason =>
        IsBusy
            ? "等待当前操作完成"
            : Pairing.PairBlockingReason;

    public string ConnectBlockingReason =>
        IsBusy
            ? "等待当前操作完成"
            : Pairing.ConnectBlockingReason;

    public bool CanPair => PairBlockingReason.Length == 0;

    public bool CanConnect => ConnectBlockingReason.Length == 0;

    public void SetPairField(PairingField field, string value)
    {
        pairingService.SetField(field, value);
        Pairing = pairingService.Snapshot();
        OnPropertyChanged(nameof(PairBlockingReason));
        OnPropertyChanged(nameof(ConnectBlockingReason));
        OnPropertyChanged(nameof(CanPair));
        OnPropertyChanged(nameof(CanConnect));
    }

    public async Task PairAsync(CancellationToken cancellationToken = default)
    {
        var result = await pairingService.PairAsync(cancellationToken);
        Log(
            result.Succeeded ? LogLevel.Success : LogLevel.Error,
            result.Message,
            result.Detail);
        Pairing = pairingService.Snapshot();
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        var result = await pairingService.ConnectAsync(cancellationToken);
        Log(
            result.Succeeded ? LogLevel.Success : LogLevel.Error,
            result.Message,
            result.Detail);
        Pairing = pairingService.Snapshot();
    }

    public void StartQrPairing()
    {
        var request = pairingService.StartQrPairing();
        Pairing = pairingService.Snapshot();
        if (request is null)
        {
            Log(
                LogLevel.Warning,
                "无法开始二维码配对",
                Pairing.QrState.Message ?? Pairing.PairBlockingReason);
            return;
        }

        Log(LogLevel.Info, "二维码已生成", "等待设备扫码，二维码载荷不写入操作记录");
        qrPairingCancellation?.Cancel();
        qrPairingCancellation?.Dispose();
        qrPairingCancellation = new CancellationTokenSource();
        _ = RunQrPairingAsync(request, qrPairingCancellation.Token);
    }

    public void CancelQrPairing()
    {
        qrPairingCancellation?.Cancel();
        qrPairingCancellation?.Dispose();
        qrPairingCancellation = null;
        pairingService.CancelQrPairing();
        Pairing = pairingService.Snapshot();
    }

    private async Task RunQrPairingAsync(
        QrPairingRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            await pairingService.RunQrPairingAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            Log(LogLevel.Error, "二维码配对出错", error.Message);
        }
        finally
        {
            Pairing = pairingService.Snapshot();
            switch (Pairing.QrState.Phase)
            {
                case QrPairingPhase.Connected:
                    Log(
                        LogLevel.Success,
                        "二维码配对已连接",
                        Pairing.QrState.Address);
                    break;
                case QrPairingPhase.Failed:
                    Log(
                        LogLevel.Error,
                        "二维码配对失败",
                        Pairing.QrState.Message);
                    break;
            }
        }
    }
}
