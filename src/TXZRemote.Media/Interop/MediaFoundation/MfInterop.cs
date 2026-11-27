using System.Runtime.InteropServices;

namespace TXZRemote.Media.Interop.MediaFoundation;

internal static class MfGuids
{
    public static readonly Guid Cmsh264DecoderMft = new(
        "62CE7E72-4C71-4D20-B15D-452831A87D9D");

    public static readonly Guid VideoFormat = new(
        "73646976-0000-0010-8000-00AA00389B71");

    public static readonly Guid H264 = new(
        "34363248-0000-0010-8000-00AA00389B71");

    public static readonly Guid Nv12 = new(
        "3231564E-0000-0010-8000-00AA00389B71");

    public static readonly Guid MfVideoFormatH264 = H264;

    public static readonly Guid MfVideoFormatNv12 = Nv12;

    public static readonly Guid MfMtMajorType = new(
        "48CBEE8A-9C8A-11D1-AC17-00C04FB6E6C4");

    public static readonly Guid MfMtSubtype = new(
        "48CBEE85-9C8A-11D1-AC17-00C04FB6E6C4");

    public static readonly Guid MfMtFrameSize = new(
        "48CBEE89-9C8A-11D1-AC17-00C04FB6E6C4");

    public static readonly Guid MfMtFrameRate = new(
        "48CBEE86-9C8A-11D1-AC17-00C04FB6E6C4");

    public static readonly Guid MfMtFixedSizeSamples = new(
        "48CBEE87-9C8A-11D1-AC17-00C04FB6E6C4");

    public static readonly Guid MfMtTemporalCompression = new(
        "48CBEE88-9C8A-11D1-AC17-00C04FB6E6C4");

    public static readonly Guid MfMtSampleSize = new(
        "48CBEE8B-9C8A-11D1-AC17-00C04FB6E6C4");

    public static readonly Guid MfMtMpeg2Profile = new(
        "48CBEE8C-9C8A-11D1-AC17-00C04FB6E6C4");

    public static readonly Guid MfMtMpeg2Level = new(
        "48CBEE8D-9C8A-11D1-AC17-00C04FB6E6C4");

    public static readonly Guid MfMtAllSamplesIndependent = new(
        "48CBEE8E-9C8A-11D1-AC17-00C04FB6E6C4");

    public static readonly Guid MfMtMpegSequenceHeader = new(
        "05589F81-C356-11CE-BF01-00AA0055595A");

    public static readonly Guid MfMtInterlaceMode = new(
        "E2724BB8-E676-4806-B4B2-A8D6EFB44CCD");

    public static readonly Guid MfMtDefaultStride = new(
        "644B4E48-1E02-4516-B0EB-C01CA9D49AC6");
}

[StructLayout(LayoutKind.Sequential)]
internal struct MfAttributes
{
    public ulong Value;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MfMediaType
{
    public ulong Value;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MfSample
{
    public ulong Value;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MfBuffer
{
    public ulong Value;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MfOutputDataBuffer
{
    public nint Buffer;
    public uint Status;
    public nint Events;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MfTransformOutputInfo
{
    public uint Flags;
    public uint Alignment;
    public uint MinLatency;
    public uint MaxLatency;
}

[ComImport]
[Guid("2CD2D921-C447-44A7-A13C-4ADABFC247E3")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFAttributes
{
    void GetItem(ref Guid key, nint value);

    void GetItemType(ref Guid key, out uint type);

    void CompareItem(
        ref Guid key,
        nint value,
        out bool result);

    void Compare(
        IMFAttributes withAttributes,
        uint compareFlags,
        out uint matchType);

    void GetUINT32(ref Guid key, out uint value);

    void GetUINT64(ref Guid key, out ulong value);

    void GetDouble(ref Guid key, out double value);

    void GetGUID(ref Guid key, out Guid value);

    void GetStringLength(ref Guid key, out uint length);

    void GetString(ref Guid key, nint value, uint length);

    void GetAllocatedString(
        ref Guid key,
        out nint value,
        out uint length);

    void GetBlobSize(ref Guid key, out uint size);

    void GetBlob(ref Guid key, nint value, uint size);

    void GetAllocatedBlob(
        ref Guid key,
        out nint value,
        out uint size);

    void GetUnknown(
        ref Guid key,
        ref Guid type,
        out nint value);

    void SetItem(ref Guid key, nint value);

    void DeleteItem(ref Guid key);

    void DeleteAllItems();

    void SetUINT32(ref Guid key, uint value);

    void SetUINT64(ref Guid key, ulong value);

    void SetDouble(ref Guid key, double value);

    void SetGUID(ref Guid key, ref Guid value);

    void SetString(ref Guid key, [MarshalAs(UnmanagedType.LPWStr)] string value);

    void SetBlob(ref Guid key, nint value, uint size);

    void SetUnknown(ref Guid key, nint value);

    void LockStore();

    void UnlockStore();

    void GetCount(out uint count);

    void GetItemByIndex(uint index, out Guid key, nint value);

    void CopyAllItems(IMFAttributes destination, bool clear);
}

[ComImport]
[Guid("44AE0FA8-EA31-4109-8D2E-4CAE4997C555")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaType
{
    void GetItem(ref Guid key, nint value);

    void GetItemType(ref Guid key, out uint type);

    void CompareItem(ref Guid key, nint value, out bool result);

    void Compare(
        IMFAttributes withAttributes,
        uint compareFlags,
        out uint matchType);

    void GetUINT32(ref Guid key, out uint value);

    void GetUINT64(ref Guid key, out ulong value);

    void GetDouble(ref Guid key, out double value);

    void GetGUID(ref Guid key, out Guid value);

    void GetStringLength(ref Guid key, out uint length);

    void GetString(ref Guid key, nint value, uint length);

    void GetAllocatedString(ref Guid key, out nint value, out uint length);

    void GetBlobSize(ref Guid key, out uint size);

    void GetBlob(ref Guid key, nint value, uint size);

    void GetAllocatedBlob(ref Guid key, out nint value, out uint size);

    void GetUnknown(ref Guid key, ref Guid type, out nint value);

    void SetItem(ref Guid key, nint value);

    void DeleteItem(ref Guid key);

    void DeleteAllItems();

    void SetUINT32(ref Guid key, uint value);

    void SetUINT64(ref Guid key, ulong value);

    void SetDouble(ref Guid key, double value);

    void SetGUID(ref Guid key, ref Guid value);

    void SetString(ref Guid key, [MarshalAs(UnmanagedType.LPWStr)] string value);

    void SetBlob(ref Guid key, nint value, uint size);

    void SetUnknown(ref Guid key, nint value);

    void LockStore();

    void UnlockStore();

    void GetCount(out uint count);

    void GetItemByIndex(uint index, out Guid key, nint value);

    void CopyAllItems(IMFAttributes destination, bool clear);

    void GetMajorType(out Guid value);

    void IsCompressedFormat(out bool compressed);

    void IsEqual(IMFMediaType other, out uint flags);

    void GetRepresentation(
        Guid representation,
        out nint value);

    void FreeRepresentation(Guid representation, nint value);
}

[ComImport]
[Guid("045FA593-8799-42B8-BC8D-8968C6453507")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaBuffer
{
    void Lock(out nint buffer, out uint maxLength, out uint currentLength);

    void Unlock();

    void GetCurrentLength(out uint length);

    void SetCurrentLength(uint length);

    void GetMaxLength(out uint length);
}

[ComImport]
[Guid("C40A00F2-B93D-40D0-AE14-8CFA2CA7A88C")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSample
{
    void GetItem(ref Guid key, nint value);

    void GetItemType(ref Guid key, out uint type);

    void CompareItem(ref Guid key, nint value, out bool result);

    void Compare(
        IMFAttributes withAttributes,
        uint compareFlags,
        out uint matchType);

    void GetUINT32(ref Guid key, out uint value);

    void GetUINT64(ref Guid key, out ulong value);

    void GetDouble(ref Guid key, out double value);

    void GetGUID(ref Guid key, out Guid value);

    void GetStringLength(ref Guid key, out uint length);

    void GetString(ref Guid key, nint value, uint length);

    void GetAllocatedString(ref Guid key, out nint value, out uint length);

    void GetBlobSize(ref Guid key, out uint size);

    void GetBlob(ref Guid key, nint value, uint size);

    void GetAllocatedBlob(ref Guid key, out nint value, out uint size);

    void GetUnknown(ref Guid key, ref Guid type, out nint value);

    void SetItem(ref Guid key, nint value);

    void DeleteItem(ref Guid key);

    void DeleteAllItems();

    void SetUINT32(ref Guid key, uint value);

    void SetUINT64(ref Guid key, ulong value);

    void SetDouble(ref Guid key, double value);

    void SetGUID(ref Guid key, ref Guid value);

    void SetString(ref Guid key, [MarshalAs(UnmanagedType.LPWStr)] string value);

    void SetBlob(ref Guid key, nint value, uint size);

    void SetUnknown(ref Guid key, nint value);

    void LockStore();

    void UnlockStore();

    void GetCount(out uint count);

    void GetItemByIndex(uint index, out Guid key, nint value);

    void CopyAllItems(IMFAttributes destination, bool clear);

    void GetSampleFlags(out uint flags);

    void SetSampleFlags(uint flags);

    void GetSampleTime(out long time);

    void SetSampleTime(long time);

    void GetSampleDuration(out long duration);

    void SetSampleDuration(long duration);

    void GetBufferCount(out uint count);

    void GetBufferByIndex(uint index, out IMFMediaBuffer value);

    void ConvertToContiguousBuffer(out IMFMediaBuffer value);

    void AddBuffer(IMFMediaBuffer value);

    void RemoveBufferByIndex(uint index);

    void RemoveAllBuffers();

    void GetTotalLength(out uint length);
}

[ComImport]
[Guid("bf94c121-5b05-4e6f-8000-ba598961414d")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFTransform
{
    void GetStreamLimits(
        out uint inputMinimum,
        out uint inputMaximum,
        out uint outputMinimum,
        out uint outputMaximum);

    void GetStreamCount(
        out uint inputStreams,
        out uint outputStreams);

    void GetStreamIDs(
        uint inputIdArraySize,
        nint inputIds,
        uint outputIdArraySize,
        nint outputIds);

    void GetInputStreamInfo(
        uint inputStreamId,
        out MfTransformInputStreamInfo streamInfo);

    void GetOutputStreamInfo(
        uint outputStreamId,
        out MfTransformOutputStreamInfo streamInfo);

    void GetAttributes(out nint attributes);

    void GetInputStreamAttributes(
        uint inputStreamId,
        out nint attributes);

    void GetOutputStreamAttributes(
        uint outputStreamId,
        out nint attributes);

    void DeleteInputStream(uint streamId);

    void AddInputStreams(
        uint streamCount,
        nint streamIds);

    void GetInputAvailableType(
        uint inputStreamId,
        uint typeIndex,
        out IMFMediaType mediaType);

    void GetOutputAvailableType(
        uint outputStreamId,
        uint typeIndex,
        out IMFMediaType mediaType);

    void SetInputType(
        uint inputStreamId,
        IMFMediaType mediaType,
        uint flags);

    void SetOutputType(
        uint outputStreamId,
        IMFMediaType mediaType,
        uint flags);

    void GetInputCurrentType(
        uint inputStreamId,
        out IMFMediaType mediaType);

    void GetOutputCurrentType(
        uint outputStreamId,
        out IMFMediaType mediaType);

    void GetInputStatus(
        uint inputStreamId,
        out uint flags);

    void GetOutputStatus(out uint flags);

    void SetOutputBounds(long lowerBound, long upperBound);

    void ProcessEvent(
        uint inputStreamId,
        nint @event);

    void ProcessMessage(
        MfTransformMessageType messageType,
        nint message);

    void ProcessInput(
        uint inputStreamId,
        IMFSample sample,
        uint flags);

    void ProcessOutput(
        uint flags,
        uint outputBufferCount,
        nint outputBuffers,
        out uint status);
}

[StructLayout(LayoutKind.Sequential)]
internal struct MfTransformInputStreamInfo
{
    public uint Flags;
    public uint MaxLookahead;
    public uint Alignment;
    public uint MinLatency;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MfTransformOutputStreamInfo
{
    public uint Flags;
    public uint Size;
    public uint Alignment;
}

internal enum MfTransformMessageType
{
    CommandFlush = 0,
    CommandDrain = 1
}
