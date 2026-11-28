
using HidSharp;
using HidSharp.Reports;
using SimHub.Plugins;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.TrackBar;
//using HidLibrary;

namespace DiyFfbPedal
{

    public partial class DIY_FFB_Pedal : IPlugin, IDataPlugin, IWPFSettingsV2
    {

        public class HidDeviceController : IDisposable
        {

            private const int ReportLength = 64;
            private const byte ReportId_INPUT = 0x02;
            private const byte ReportId_OUTPUT = 0x03;
            private const byte PKT_TYPE_START = 0x01;
            private const byte PKT_TYPE_CONT = 0x02;
            private const byte PKT_TYPE_END = 0x03;
            private const int HeaderOffset = 4;
            private const int PayloadSize = ReportLength - HeaderOffset; // 64 - 3 = 60 bytes data
            private HidDevice _device;
            private HidStream _stream;
            private CancellationTokenSource _cancelSource;
            private int _vid;
            private int _pid;
            private ushort _targetUsagePage;
            public event Action<byte[], int> OnDataReceived;
            #pragma warning disable CS0067
            public event Action OnDeviceDisconnected;
#pragma warning restore CS0067

            public volatile bool IsConnected;
            public volatile bool IsDeviceAttached;
            // Serializes Connect/Disconnect: DeviceList.Changed fires on a HidSharp thread for
            // every USB change on the PC, concurrently with the UI calling in.
            private readonly object _connectionLock = new object();
            private const int ReadErrorBackoffMs = 50;
            private const int MaxConsecutiveReadErrors = 20;
            private long _rxReportCount;
            private long _txReportCount;
            private int _lastWriteTimeoutMs = -1;

            public void TakeIoCounts(out long rxCount, out long txCount)
            {
                rxCount = Interlocked.Exchange(ref _rxReportCount, 0);
                txCount = Interlocked.Exchange(ref _txReportCount, 0);
            }
            public HidDeviceController(int VID, int PID, ushort targetUsagePage)
            {
                _vid = VID;
                _pid = PID;
                _targetUsagePage = targetUsagePage;
                //_uiContext = SynchronizationContext.Current;
                DeviceList.Local.Changed += OnDeviceListChanged;
                _targetUsagePage = targetUsagePage;
                Connect(_vid, _pid, _targetUsagePage);
            }
            public static HidDevice GetVendorPageDevice(int vid, int pid, ushort targetUsagePage)
            {
                var candidates = DeviceList.Local.GetHidDevices(vid, pid);
                return candidates.FirstOrDefault(device =>
                {
                    try
                    {
                        ReportDescriptor desc = device.GetReportDescriptor();
                        foreach (var item in desc.DeviceItems)
                        {
                            foreach (uint usage in item.Usages.GetAllValues())
                            {
                                uint page = (usage >> 16) & 0xFFFF;

                                if (page == targetUsagePage)
                                {
                                    return true;
                                }
                            }
                        }
                    }
                    catch
                    {
                    }

                    return false;
                });
            }
            private void OnDeviceListChanged(object sender, DeviceListChangedEventArgs e)
            {
                // Fires for any USB change on the PC, not just the bridge. Only (re)connect when the
                // bridge's vendor interface is present; Connect() is a no-op if already connected.
                bool exists = GetVendorPageDevice(_vid, _pid, _targetUsagePage) != null;
                IsDeviceAttached = exists;
                if (exists)
                {
                    Connect(_vid, _pid, _targetUsagePage);
                }
                else
                {
                    Disconnect();
                }
            }

            public bool Connect(int vid, int pid, ushort targetUsagePage)
            {
                lock (_connectionLock)
                {
                    // Previously every DeviceList.Changed event opened another stream and started
                    // another ReadLoop without stopping the old one. The piled-up loops contended on
                    // the same stream and burned several CPU cores.
                    if (IsConnected && _stream != null) return true;

                    CloseStream();

                    var device = GetVendorPageDevice(vid, pid, targetUsagePage);
                    if (device == null) return false;

                    if (!device.TryOpen(out HidStream stream)) return false;

                    var cancelSource = new CancellationTokenSource();
                    _device = device;
                    _stream = stream;
                    _cancelSource = cancelSource;
                    IsConnected = true;

                    int maxInputReportLength = device.GetMaxInputReportLength();
                    var readThread = new Thread(() => ReadLoop(stream, maxInputReportLength, cancelSource.Token))
                    {
                        IsBackground = true,
                        Priority = ThreadPriority.AboveNormal,
                        Name = "BridgeHidReadLoop"
                    };
                    readThread.Start();

                    return true;
                }
            }

            // Each loop owns its stream and token, so a replaced or disposed connection always ends
            // its loop instead of leaving it running against whatever _stream currently holds.
            private void ReadLoop(HidStream stream, int maxInputReportLength, CancellationToken token)
            {
                byte[] buffer = new byte[maxInputReportLength];
                int consecutiveErrors = 0;

                while (!token.IsCancellationRequested)
                {
                    int count;
                    try
                    {
                        count = stream.Read(buffer, 0, buffer.Length);
                        consecutiveErrors = 0;
                    }
                    catch (TimeoutException)
                    {
                        // No report within ReadTimeout (idle bridge) - normal, keep waiting.
                        continue;
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                    catch (Exception)
                    {
                        if (token.IsCancellationRequested) break;

                        // Back off instead of spinning; give up on a persistently broken handle so
                        // the next device-list change can open a fresh one.
                        if (++consecutiveErrors >= MaxConsecutiveReadErrors)
                        {
                            lock (_connectionLock)
                            {
                                if (ReferenceEquals(_stream, stream)) CloseStream();
                            }
                            break;
                        }
                        Thread.Sleep(ReadErrorBackoffMs);
                        continue;
                    }

                    if (count > 0)
                    {
                        Interlocked.Increment(ref _rxReportCount);
                        try
                        {
                            OnDataReceived?.Invoke(buffer, count);
                        }
                        catch (Exception ex)
                        {
                            SimHub.Logging.Current.Error($"HID receive handler error: {ex.Message}");
                        }
                    }
                }
            }
            private static readonly System.Threading.SemaphoreSlim _sendLock = new System.Threading.SemaphoreSlim(1, 1);
            // Default write timeout for streamed effect actions: these are resent every frame, so a
            // dropped report is harmless and a short timeout keeps a busy bridge from stalling the pump.
            private const int DefaultWriteTimeoutMs = 3;
            // Reliable transfers (pedal configs) span several reports. A single timed-out chunk makes the
            // bridge discard the whole packet (length/CRC mismatch) without any feedback, so the config
            // silently never reaches the pedal. Use a longer timeout and retry the complete transfer.
            private const int ReliableWriteTimeoutMs = 25;
            private const int ReliableMaxAttempts = 3;

            public async Task<bool> SendLargeDataAsync(byte[] data, bool reliable = false)
            {
                if (!IsConnected) return false;

                int timeoutMs = reliable ? ReliableWriteTimeoutMs : DefaultWriteTimeoutMs;
                int maxAttempts = reliable ? ReliableMaxAttempts : 1;

                await _sendLock.WaitAsync();
                try
                {
                    for (int attempt = 1; attempt <= maxAttempts; attempt++)
                    {
                        if (await SendChunksAsync(data, timeoutMs)) return true;
                        if (!IsConnected) return false;
                        if (attempt < maxAttempts)
                        {
                            SimHub.Logging.Current.Warn($"HID transfer of {data.Length} bytes incomplete, retrying ({attempt}/{maxAttempts})");
                            // give the bridge time to drop the partial packet before restarting with a START chunk
                            await Task.Delay(10);
                        }
                    }
                    if (reliable)
                    {
                        SimHub.Logging.Current.Error($"HID transfer of {data.Length} bytes failed after {maxAttempts} attempts");
                    }
                    return false;
                }
                finally
                {
                    _sendLock.Release();
                }
            }

            // High-resolution sub-millisecond/1ms wait to avoid Windows' default 15.6ms Task.Delay tick.
            private static void PaceMicroseconds(int microseconds)
            {
                long targetTicks = Stopwatch.GetTimestamp() + (long)(microseconds * (Stopwatch.Frequency / 1_000_000.0));
                while (Stopwatch.GetTimestamp() < targetTicks)
                {
                    Thread.SpinWait(20);
                }
            }

            // Sends one complete packet as START + CONT reports. Returns false as soon as a report could
            // not be written, the remaining chunks are pointless because the bridge cannot reassemble them.
            private Task<bool> SendChunksAsync(byte[] data, int timeoutMs)
            {
                int totalLen = data.Length;
                int offset = 0;
                byte[] buffer = new byte[ReportLength];
                while (offset < totalLen)
                {
                    int chunkLen = Math.Min(PayloadSize, totalLen - offset);

                    byte type = (offset == 0) ? PKT_TYPE_START : PKT_TYPE_CONT;

                    buffer[0] = ReportId_OUTPUT;
                    buffer[1] = type;
                    buffer[2] = (byte)totalLen;
                    buffer[3] = (byte)chunkLen;

                    Array.Copy(data, offset, buffer, HeaderOffset, chunkLen);
                    if (HeaderOffset + chunkLen < ReportLength)
                    {
                        Array.Clear(buffer, HeaderOffset + chunkLen, ReportLength - (HeaderOffset + chunkLen));
                    }
                    if (!Write(buffer, timeoutMs)) return Task.FromResult(false);

                    offset += chunkLen;
                    // pace multi-chunk transfers only; a trailing delay just stalls the next send
                    if (offset < totalLen) PaceMicroseconds(1000);
                }
                return Task.FromResult(true);
            }

            public bool Write(byte[] data, int timeoutMs = DefaultWriteTimeoutMs)
            {
                HidStream stream = _stream;
                if (stream == null) return false;
                try
                {
                    if (_lastWriteTimeoutMs != timeoutMs)
                    {
                        stream.WriteTimeout = timeoutMs;
                        _lastWriteTimeoutMs = timeoutMs;
                    }
                    stream.Write(data);
                    Interlocked.Increment(ref _txReportCount);
                    return true;
                }
                catch (Exception ex)
                {
                    SimHub.Logging.Current.Error($"HID error: {ex.Message}");
                    return false;
                }
            }

            public void Disconnect()
            {
                lock (_connectionLock)
                {
                    CloseStream();
                }
            }

            // Caller must hold _connectionLock.
            private void CloseStream()
            {
                IsConnected = false;
                _cancelSource?.Cancel();
                _cancelSource = null;
                try
                {
                    _stream?.Dispose();
                }
                catch (Exception)
                {
                }
                _stream = null;
                _lastWriteTimeoutMs = -1;
            }

            public void Dispose()
            {
                DeviceList.Local.Changed -= OnDeviceListChanged;
                Disconnect();
            }
        }

        
    }
}
