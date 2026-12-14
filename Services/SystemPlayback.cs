using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wasapi.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace Coworker.Services;

/// Record playback from other processes, including when a call is routed to a
/// headset rather than the default speakers. Exclude Coworker's own process tree.
internal sealed class SystemPlayback : IWaveIn
{
    internal static bool Supported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348);
    private readonly WaveFormat _format = new(44100, 16, 2);
    public WaveFormat WaveFormat { get => _format; set => throw new NotSupportedException(); }
    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;

    private readonly ManualResetEvent _stop = new(false);
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _capture;

    [DllImport("Mmdevapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(string path, in Guid iid, IntPtr parameters,
        IActivateAudioInterfaceCompletionHandler callback, out IActivateAudioInterfaceAsyncOperation operation);

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Completion : IActivateAudioInterfaceCompletionHandler
    {
        internal readonly TaskCompletionSource<IAudioClient> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            try
            {
                operation.GetActivateResult(out var hr, out object instance);
                Marshal.ThrowExceptionForHR(hr);
                Result.TrySetResult((IAudioClient)instance);
            }
            catch (Exception ex) { Result.TrySetException(ex); }
        }
    }

    private static AudioClient Open()
    {
        // VT_BLOB PROPVARIANT followed by AUDIOCLIENT_ACTIVATION_PARAMS. Hold
        // both until Windows copies them, and keep the callback alive until completion.
        var callback = new Completion();
        var iid = typeof(IAudioClient).GUID;
        var block = Marshal.AllocCoTaskMem(36);
        try
        {
            Marshal.Copy(new byte[36], 0, block, 36);
            Marshal.WriteInt16(block, 0, 65); // VT_BLOB
            Marshal.WriteInt32(block, 8, 12);
            Marshal.WriteIntPtr(block, IntPtr.Size == 8 ? 16 : 12, block + 24);
            Marshal.WriteInt32(block, 24, 1); // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            Marshal.WriteInt32(block, 28, Environment.ProcessId);
            Marshal.WriteInt32(block, 32, 1); // PROCESS_LOOPBACK_MODE_EXCLUDE_TARGET_PROCESS_TREE
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", in iid,
                block, callback, out var operation));
            try
            {
                var client = callback.Result.Task.WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
                return new AudioClient(client);
            }
            finally { GC.KeepAlive(operation); GC.KeepAlive(callback); }
        }
        finally { Marshal.FreeCoTaskMem(block); }
    }

    public void StartRecording()
    {
        _capture = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try { _started.Task.GetAwaiter().GetResult(); }
        catch (Exception ex) { throw new InvalidOperationException("System playback unavailable.", ex); }
    }

    private void Run()
    {
        Exception? error = null;
        try
        {
            using var signal = new AutoResetEvent(false);
            using var client = Open();
            client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback |
                AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm,
                0, 0, _format, Guid.Empty);
            client.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle());
            var reader = client.AudioCaptureClient;
            WaitHandle[] handles = [_stop, signal];
            var bytes = new byte[16384];
            client.Start();
            try
            {
                _started.TrySetResult();
                while (WaitHandle.WaitAny(handles) == 1)
                {
                    while (!_stop.WaitOne(0) && reader.GetNextPacketSize() > 0)
                    {
                        IntPtr packet = reader.GetBuffer(out var frames, out var flags);
                        int length = frames * _format.BlockAlign;
                        try
                        {
                            if (length > bytes.Length) bytes = new byte[length];
                            if ((flags & AudioClientBufferFlags.Silent) != 0 || packet == IntPtr.Zero)
                                Array.Clear(bytes, 0, length);
                            else Marshal.Copy(packet, bytes, 0, length);
                        }
                        finally { reader.ReleaseBuffer(frames); }
                        if (length > 0) DataAvailable?.Invoke(this, new WaveInEventArgs(bytes, length));
                    }
                }
            }
            finally { client.Stop(); }
        }
        catch (Exception ex)
        {
            error = ex;
            _started.TrySetException(ex);
        }
        if (_started.Task.IsCompletedSuccessfully) RecordingStopped?.Invoke(this, new StoppedEventArgs(error));
    }

    public void StopRecording() => _stop.Set();
    public void Dispose()
    {
        StopRecording();
        _capture?.GetAwaiter().GetResult();
        _stop.Dispose();
    }
}
