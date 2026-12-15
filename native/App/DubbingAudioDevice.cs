using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace VectorAnimationEngine;

internal sealed class DubbingAudioPlayer : IDisposable
{
    private DubbingAudioDevice? _device;
    private bool _disposed;

    internal void Play(byte[] pcm, int byteOffset = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)byteOffset > pcm.Length || ((pcm.Length | byteOffset) & 1) != 0)
            throw new ArgumentException("Incomplete PCM sample.", nameof(pcm));
        Stop();
        if (pcm.Length != byteOffset) _device = DubbingAudioDevice.Start(pcm, recording: false, byteOffset);
    }

    internal void Stop()
    {
        _device?.Dispose();
        _device = null;
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}

internal sealed class DubbingAudioRecorder : IDisposable
{
    private DubbingAudioDevice? _device;
    private bool _disposed;

    internal void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_device is not null) throw new InvalidOperationException("Recording already started.");
        _device = DubbingAudioDevice.Start(new byte[DubbingAudioFile.MaxBytes], recording: true);
    }

    internal byte[] Stop()
    {
        using var device = _device;
        _device = null;
        return device?.EndRecording() ?? [];
    }

    internal void Discard()
    {
        _device?.Dispose();
        _device = null;
    }

    public void Dispose()
    {
        _disposed = true;
        Discard();
    }
}

// One bounded buffer per take/mix. CALLBACK_NULL avoids callbacks into disposed forms.
internal sealed class DubbingAudioDevice(bool recording) : SafeHandleZeroOrMinusOneIsInvalid(true)
{
    private const uint WaveMapper = uint.MaxValue;
    private static readonly uint HeaderSize = (uint)Marshal.SizeOf<WaveHeader>();
    private GCHandle _samples;
    private GCHandle _header;
    private bool _prepared;

    internal static DubbingAudioDevice Start(byte[] pcm, bool recording, int byteOffset = 0)
    {
        var device = new DubbingAudioDevice(recording);
        try
        {
            device.Open(pcm, byteOffset);
            return device;
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    private void Open(byte[] pcm, int byteOffset)
    {
        var format = new WaveFormat
        {
            Tag = 1, Channels = 1, SampleRate = DubbingAudioFile.SampleRate,
            BytesPerSecond = DubbingAudioFile.SampleRate * 2, BlockAlign = 2, BitsPerSample = 16
        };
        nint device;
        Check(recording
            ? waveInOpen(out device, WaveMapper, ref format, 0, 0, 0)
            : waveOutOpen(out device, WaveMapper, ref format, 0, 0, 0));
        SetHandle(device);

        // Both pointers must stay stable until reset and unprepare complete.
        _samples = GCHandle.Alloc(pcm, GCHandleType.Pinned);
        _header = GCHandle.Alloc(new WaveHeader
        {
            Data = _samples.AddrOfPinnedObject() + byteOffset, Length = (uint)(pcm.Length - byteOffset)
        }, GCHandleType.Pinned);
        var header = _header.AddrOfPinnedObject();
        Check(recording
            ? waveInPrepareHeader(handle, header, HeaderSize)
            : waveOutPrepareHeader(handle, header, HeaderSize));
        _prepared = true;
        if (recording)
        {
            Check(waveInAddBuffer(handle, header, HeaderSize));
            Check(waveInStart(handle));
        }
        else Check(waveOutWrite(handle, header, HeaderSize));
    }

    internal byte[] EndRecording()
    {
        Check(waveInStop(handle));
        var count = Marshal.PtrToStructure<WaveHeader>(_header.AddrOfPinnedObject()).BytesRecorded;
        var pcm = (byte[])_samples.Target!;
        if (count > pcm.Length || (count & 1) != 0)
            throw new IOException(UiLocalization.T("Could not access the microphone."));
        return pcm.AsSpan(0, (int)count).ToArray();
    }

    private void Check(uint result)
    {
        if (result == 0) return;
        var message = recording ? UiLocalization.T("Could not access the microphone.")
            : UiLocalization.T("Could not play audio.");
        throw new IOException($"{message} (WinMM {result})");
    }

    protected override bool ReleaseHandle()
    {
        if (_prepared)
        {
            var header = _header.AddrOfPinnedObject();
            if (recording)
            {
                waveInReset(handle);
                _prepared = waveInUnprepareHeader(handle, header, HeaderSize) != 0;
            }
            else
            {
                waveOutReset(handle);
                _prepared = waveOutUnprepareHeader(handle, header, HeaderSize) != 0;
            }
        }
        var closed = (recording ? waveInClose(handle) : waveOutClose(handle)) == 0;
        // A failing driver may still own a queued header. Never move it out from under the driver.
        if (_prepared && !closed) return false;
        if (_header.IsAllocated) _header.Free();
        if (_samples.IsAllocated) _samples.Free();
        return closed;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SampleRate, BytesPerSecond;
        public ushort BlockAlign, BitsPerSample, ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public nint Data;
        public uint Length, BytesRecorded;
        public nuint User;
        public uint Flags, Loops;
        public nint Next;
        public nuint Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern uint waveInOpen(out nint device, uint id, ref WaveFormat format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")]
    private static extern uint waveInPrepareHeader(nint device, nint header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveInAddBuffer(nint device, nint header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveInStart(nint device);
    [DllImport("winmm.dll")]
    private static extern uint waveInStop(nint device);
    [DllImport("winmm.dll")]
    private static extern uint waveInReset(nint device);
    [DllImport("winmm.dll")]
    private static extern uint waveInUnprepareHeader(nint device, nint header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveInClose(nint device);
    [DllImport("winmm.dll")]
    private static extern uint waveOutOpen(out nint device, uint id, ref WaveFormat format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")]
    private static extern uint waveOutPrepareHeader(nint device, nint header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveOutWrite(nint device, nint header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveOutReset(nint device);
    [DllImport("winmm.dll")]
    private static extern uint waveOutUnprepareHeader(nint device, nint header, uint size);
    [DllImport("winmm.dll")]
    private static extern uint waveOutClose(nint device);
}
