using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace TXZRemote.App.Controls;

public static class AppIconSource
{
    public static async Task<BitmapImage> LoadAsync()
    {
        var assembly = typeof(AppIconSource).Assembly;
        using var source = assembly.GetManifestResourceStream(
                "TXZRemote.App.Assets.app-titlebar.png")
            ?? throw new InvalidOperationException(
                "缺少应用图标资源 TXZRemote.App.Assets.app-titlebar.png");
        using var memory = new MemoryStream();
        await source.CopyToAsync(memory);
        using var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(memory.ToArray());
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }

        stream.Seek(0);
        var result = new BitmapImage();
        await result.SetSourceAsync(stream);
        return result;
    }
}
