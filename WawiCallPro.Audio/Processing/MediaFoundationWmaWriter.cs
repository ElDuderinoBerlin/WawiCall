using System.Runtime.InteropServices;
using CSCore;
using CSCore.MediaFoundation;

namespace WawiCallPro.Audio;

internal static class MediaFoundationWmaWriter
{
    private static readonly Guid ByteStreamOriginName = new("fc358288-3cb6-460c-a424-b6681260375a");
    private static readonly Guid TranscodeContainerType = new("150ff23f-4abc-478b-ac4f-e1916fba1cca");

    internal static void Encode(IWaveSource source, Stream destination, MFMediaType input, MFMediaType output, CancellationToken token)
    {
        // The IStream byte-stream adapter can overwrite ASF packets with stale padding. Give the sink a native file instead.
        const int readWrite = 3;
        const int createNew = 1;
        Marshal.ThrowExceptionForHR(MFCreateTempFile(readWrite, createNew, 0, out var pointer));
        using var encoded = new TemporaryByteStream(pointer);
        using var streamAttributes = encoded.QueryInterface<MFAttributes>();
        var path = streamAttributes.GetString(ByteStreamOriginName);
        // Finalize closes the native stream. Keep a read handle to its delete-on-close file until publication can continue.
        using var readback = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var attributes = new MFAttributes(1);
        attributes.SetGuid(TranscodeContainerType, TranscodeContainerTypes.MFTranscodeContainerType_ASF);

        var format = source.WaveFormat;
        var blockSize = format.BytesPerSecond / 10;
        var buffer = new byte[blockSize - blockSize % format.BlockAlign];
        using (var writer = new MFSinkWriter(encoded, attributes))
        {
            var stream = writer.AddStream(output);
            writer.SetInputMediaType(stream, input, null);
            writer.BeginWriting();
            WriteSamples(source, writer, stream, buffer, token);
            token.ThrowIfCancellationRequested();
            writer.FinalizeWriting();
        }

        int read;
        while ((read = readback.Read(buffer, 0, buffer.Length)) != 0)
        {
            token.ThrowIfCancellationRequested();
            destination.Write(buffer, 0, read);
        }
    }

    private static void WriteSamples(IWaveSource source, MFSinkWriter writer, int stream, byte[] buffer, CancellationToken token)
    {
        var bytesPerSecond = source.WaveFormat.BytesPerSecond;
        long bytesWritten = 0;
        long time = 0;
        int count;
        while ((count = source.Read(buffer, 0, buffer.Length)) != 0)
        {
            token.ThrowIfCancellationRequested();
            using var media = new MFMediaBuffer(count);
            var data = media.Lock(out _, out _);
            try { Marshal.Copy(buffer, 0, data, count); }
            finally { media.Unlock(); }
            media.SetCurrentLength(count);

            using var sample = new MFSample();
            sample.AddBuffer(media);
            bytesWritten += count;
            var endTime = bytesWritten * TimeSpan.TicksPerSecond / bytesPerSecond;
            sample.SetSampleTime(time);
            sample.SetSampleDuration(endTime - time);
            writer.WriteSample(stream, sample);
            time = endTime;
        }
    }

    private sealed class TemporaryByteStream(IntPtr pointer) : MFByteStream(pointer)
    {
        protected override void Dispose(bool disposing)
        {
            // MFCreateTempFile owns deletion when its native references are released. The sink may already have closed it.
            if (BasePtr == IntPtr.Zero) return;
            Marshal.Release(BasePtr);
            BasePtr = IntPtr.Zero;
        }
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFCreateTempFile(int accessMode, int openMode, int flags, out IntPtr byteStream);
}
