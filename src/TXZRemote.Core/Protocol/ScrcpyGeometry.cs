using TXZRemote.Core.Domain;

namespace TXZRemote.Core.Protocol;

public readonly record struct ScrcpyPoint(double X, double Y);

public readonly record struct VideoRectangle(
    double X,
    double Y,
    double Width,
    double Height);

public readonly record struct DevicePointInput(
    ScrcpyPoint Point,
    VideoSize ViewSize,
    VideoSize VideoSize,
    bool ClampingToVideo = false);

public static class ScrcpyGeometry
{
    public static VideoRectangle? VideoRect(VideoSize viewSize, VideoSize videoSize)
    {
        if (viewSize.Width <= 0 ||
            viewSize.Height <= 0 ||
            videoSize.Width <= 0 ||
            videoSize.Height <= 0)
        {
            return null;
        }

        var scale = Math.Min(
            viewSize.Width / (double)videoSize.Width,
            viewSize.Height / (double)videoSize.Height);
        var width = videoSize.Width * scale;
        var height = videoSize.Height * scale;
        return new VideoRectangle(
            (viewSize.Width - width) / 2.0,
            (viewSize.Height - height) / 2.0,
            width,
            height);
    }

    public static ScrcpyPoint? DevicePoint(DevicePointInput input)
    {
        var rectValue = VideoRect(input.ViewSize, input.VideoSize);
        if (rectValue is null)
        {
            return null;
        }

        var rect = rectValue.Value;
        var inside =
            input.Point.X >= rect.X &&
            input.Point.X <= rect.X + rect.Width &&
            input.Point.Y >= rect.Y &&
            input.Point.Y <= rect.Y + rect.Height;
        if (!inside && !input.ClampingToVideo)
        {
            return null;
        }

        var x = Math.Min(
            Math.Max(input.Point.X, rect.X),
            rect.X + rect.Width);
        var y = Math.Min(
            Math.Max(input.Point.Y, rect.Y),
            rect.Y + rect.Height);

        return new ScrcpyPoint(
            Math.Min(
                Math.Max(
                    ((x - rect.X) / rect.Width) * input.VideoSize.Width,
                    0),
                input.VideoSize.Width - 1),
            Math.Min(
                Math.Max(
                    ((y - rect.Y) / rect.Height) * input.VideoSize.Height,
                    0),
                input.VideoSize.Height - 1));
    }

    public static ScrcpyPoint? DevicePoint(
        ScrcpyPoint point,
        VideoSize viewSize,
        VideoSize videoSize,
        bool clampingToVideo = false)
    {
        return DevicePoint(
            new DevicePointInput(point, viewSize, videoSize, clampingToVideo));
    }
}
