using System.Buffers.Binary;
using System.Text;

namespace TXZRemote.Core.Protocol;

public enum TouchAction
{
    Down = 0,
    Up = 1,
    Move = 2
}

public enum KeyAction
{
    Down = 0,
    Up = 1
}

public readonly record struct TouchInput(
    TouchAction Action,
    ulong PointerId,
    double X,
    double Y,
    int VideoWidth,
    int VideoHeight);

public readonly record struct ScrollInput(
    double X,
    double Y,
    int VideoWidth,
    int VideoHeight,
    double Horizontal,
    double Vertical);

public readonly record struct KeycodeInput(
    KeyAction Action,
    int Keycode,
    int RepeatCount = 0,
    int MetaState = 0);

public static class ScrcpyControlProtocol
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static byte[] TouchMessage(TouchInput input)
    {
        var data = new byte[32];
        data[0] = 2;
        data[1] = (byte)input.Action;
        BinaryPrimitives.WriteUInt64BigEndian(data.AsSpan(2, 8), input.PointerId);
        WriteInt32BigEndian(data.AsSpan(10, 4), input.X);
        WriteInt32BigEndian(data.AsSpan(14, 4), input.Y);
        BinaryPrimitives.WriteUInt16BigEndian(
            data.AsSpan(18, 2),
            unchecked((ushort)input.VideoWidth));
        BinaryPrimitives.WriteUInt16BigEndian(
            data.AsSpan(20, 2),
            unchecked((ushort)input.VideoHeight));
        BinaryPrimitives.WriteUInt16BigEndian(
            data.AsSpan(22, 2),
            input.Action == TouchAction.Up ? (ushort)0 : (ushort)0xffff);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(24, 4), 1);
        BinaryPrimitives.WriteInt32BigEndian(
            data.AsSpan(28, 4),
            input.Action == TouchAction.Up ? 0 : 1);
        return data;
    }

    public static byte[] TouchMessage(
        TouchAction action,
        ulong pointerId,
        double x,
        double y,
        int videoWidth,
        int videoHeight)
    {
        return TouchMessage(
            new TouchInput(action, pointerId, x, y, videoWidth, videoHeight));
    }

    public static byte[] ScrollMessage(ScrollInput input)
    {
        var data = new byte[21];
        data[0] = 3;
        WriteInt32BigEndian(data.AsSpan(1, 4), input.X);
        WriteInt32BigEndian(data.AsSpan(5, 4), input.Y);
        BinaryPrimitives.WriteUInt16BigEndian(
            data.AsSpan(9, 2),
            unchecked((ushort)input.VideoWidth));
        BinaryPrimitives.WriteUInt16BigEndian(
            data.AsSpan(11, 2),
            unchecked((ushort)input.VideoHeight));
        BinaryPrimitives.WriteInt16BigEndian(
            data.AsSpan(13, 2),
            FixedPointScrollToInt16(input.Horizontal));
        BinaryPrimitives.WriteInt16BigEndian(
            data.AsSpan(15, 2),
            FixedPointScrollToInt16(input.Vertical));
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(17, 4), 0);
        return data;
    }

    public static byte[] ScrollMessage(
        double x,
        double y,
        int videoWidth,
        int videoHeight,
        double horizontal,
        double vertical)
    {
        return ScrollMessage(
            new ScrollInput(x, y, videoWidth, videoHeight, horizontal, vertical));
    }

    public static byte[] KeycodeMessage(KeycodeInput input)
    {
        var data = new byte[14];
        data[0] = 0;
        data[1] = (byte)input.Action;
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(2, 4), input.Keycode);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(6, 4), input.RepeatCount);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(10, 4), input.MetaState);
        return data;
    }

    public static byte[] KeycodeMessage(
        KeyAction action,
        int keycode,
        int repeatCount = 0,
        int metaState = 0)
    {
        return KeycodeMessage(
            new KeycodeInput(action, keycode, repeatCount, metaState));
    }

    public static byte[] TextMessage(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > 300)
        {
            var length = 300;
            while (length > 0 && !IsValidUtf8(bytes.AsSpan(0, length)))
            {
                length--;
            }

            bytes = bytes.AsSpan(0, length).ToArray();
        }

        var data = new byte[5 + bytes.Length];
        data[0] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(
            data.AsSpan(1, 4),
            (uint)bytes.Length);
        bytes.CopyTo(data, 5);
        return data;
    }

    public static byte[] BackMessage(KeyAction action)
    {
        return [4, action == KeyAction.Up ? (byte)1 : (byte)0];
    }

    private static bool IsValidUtf8(ReadOnlySpan<byte> bytes)
    {
        try
        {
            StrictUtf8.GetCharCount(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static short FixedPointScrollToInt16(double value)
    {
        var clamped = Math.Min(16.0, Math.Max(-16.0, value));
        var scaled = Math.Floor((clamped * 2048.0) + 0.5);
        return ClampToInt16(scaled);
    }

    private static void WriteInt32BigEndian(Span<byte> destination, double value)
    {
        BinaryPrimitives.WriteInt32BigEndian(destination, ClampToInt32(value));
    }

    private static int ClampToInt32(double value)
    {
        if (double.IsNaN(value))
        {
            return 0;
        }

        var truncated = Math.Truncate(value);
        if (truncated <= int.MinValue)
        {
            return int.MinValue;
        }

        if (truncated >= int.MaxValue)
        {
            return int.MaxValue;
        }

        return (int)truncated;
    }

    private static short ClampToInt16(double value)
    {
        if (double.IsNaN(value))
        {
            return 0;
        }

        var truncated = Math.Truncate(value);
        if (truncated <= short.MinValue)
        {
            return short.MinValue;
        }

        if (truncated >= short.MaxValue)
        {
            return short.MaxValue;
        }

        return (short)truncated;
    }
}
