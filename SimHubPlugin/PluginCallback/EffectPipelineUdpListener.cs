using Newtonsoft.Json.Linq;
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DiyFfbPedal
{
    /// <summary>
    /// Lightweight localhost-only JSON UDP listener that feeds external
    /// high-rate pedal offset values or 500 Hz sample arrays directly into
    /// EffectPipelineEngine (overriding scripts for the same pedal and offsetType).
    ///
    /// JSON payload examples (UTF-8):
    ///   Single value: {"pedal": 1, "type": "angle", "value": 0.5}
    ///   Sample array: {"pedal": "brake", "type": "force", "samples": [0.1, 0.5, 1.2]}
    ///
    /// Accepted fields:
    ///   pedal: 0/1/2 or "clutch"/"brake"/"throttle" (case-insensitive)
    ///   type (or offsetType): 1/"force"/"force_n", 2/"angle"/"angle_deg", 3/"rel"/"relative"/"forcerelative"
    ///   value: float (single-value mode)
    ///   samples: float[1..21] (sample-array mode)
    /// </summary>
    public sealed class EffectPipelineUdpListener : IDisposable
    {
        private readonly DIY_FFB_Pedal _plugin;
        private UdpClient _udp;
        private CancellationTokenSource _cts;
        private Task _receiveTask;
        private bool _disposed;

        public int Port { get; private set; }
        public bool IsRunning { get; private set; }

        public EffectPipelineUdpListener(DIY_FFB_Pedal plugin)
        {
            _plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
        }

        public void Start()
        {
            if (_disposed || IsRunning) return;

            DIYFFBPedalSettings settings = _plugin.Settings;
            if (settings != null && !settings.EffectUdpEnabled)
            {
                SimHub.Logging.Current.Info("DIY FFB Pedal EffectPipelineUdpListener is disabled in settings.");
                return;
            }

            int port = (settings != null && settings.EffectUdpPort >= 1024 && settings.EffectUdpPort <= 65535)
                ? settings.EffectUdpPort
                : 8086;

            try
            {
                // Localhost-only binding by design
                IPEndPoint endpoint = new IPEndPoint(IPAddress.Loopback, port);
                _udp = new UdpClient(endpoint);
                _udp.Client.ReceiveBufferSize = 65536;
                Port = port;
                IsRunning = true;
                _cts = new CancellationTokenSource();
                _receiveTask = Task.Run(() => ReceiveLoopAsync(_cts.Token));
                SimHub.Logging.Current.Info($"DIY FFB Pedal EffectPipelineUdpListener listening on udp://127.0.0.1:{port} (JSON)");
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn($"Failed to start EffectPipelineUdpListener on port {port}: {ex.Message}");
                Stop();
            }
        }

        public void Stop()
        {
            IsRunning = false;
            try { _cts?.Cancel(); } catch { }
            try { _udp?.Close(); } catch { }
            try { _udp?.Dispose(); } catch { }
            _udp = null;
            try { _cts?.Dispose(); } catch { }
            _cts = null;
            _receiveTask = null;
        }

        private async Task ReceiveLoopAsync(CancellationToken ct)
        {
            float[] sampleScratch = new float[Constants.effectPipelineSamplesPerPacket];

            while (!ct.IsCancellationRequested)
            {
                UdpClient client = _udp;
                if (client == null) break;

                try
                {
                    UdpReceiveResult result = await client.ReceiveAsync().ConfigureAwait(false);
                    HandlePacket(result.Buffer, sampleScratch);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (ct.IsCancellationRequested) break;
                }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested)
                    {
                        SimHub.Logging.Current.Warn("EffectPipelineUdpListener error: " + ex.Message);
                    }
                }
            }
        }

        private void HandlePacket(byte[] data, float[] sampleScratch)
        {
            if (data == null || data.Length == 0) return;

            EffectPipelineEngine engine = _plugin.EffectPipelines;
            if (engine == null) return;

            JObject obj;
            try
            {
                string json = Encoding.UTF8.GetString(data);
                obj = JObject.Parse(json);
            }
            catch
            {
                return;
            }

            int pedal;
            if (!TryParsePedal(obj["pedal"], out pedal)) return;

            EffectPipelineOffsetType offsetType;
            JToken typeToken = obj["type"] ?? obj["offsetType"];
            if (!TryParseOffsetType(typeToken, out offsetType)) return;

            JArray samplesArr = obj["samples"] as JArray;
            if (samplesArr != null)
            {
                int count = samplesArr.Count;
                if (count < 1 || count > Constants.effectPipelineSamplesPerPacket) return;

                for (int i = 0; i < count; i++)
                {
                    sampleScratch[i] = samplesArr[i].Value<float>();
                }
                engine.PushExternalSamples(pedal, offsetType, sampleScratch, count);
                return;
            }

            JToken valueToken = obj["value"];
            if (valueToken != null && valueToken.Type != JTokenType.Null)
            {
                engine.SetExternalOffset(pedal, offsetType, valueToken.Value<double>());
            }
        }

        private static bool TryParsePedal(JToken token, out int pedal)
        {
            pedal = -1;
            if (token == null || token.Type == JTokenType.Null) return false;
            string s = token.ToString().Trim().ToLowerInvariant();
            if (s == "0" || s == "clutch") { pedal = 0; return true; }
            if (s == "1" || s == "brake") { pedal = 1; return true; }
            if (s == "2" || s == "throttle") { pedal = 2; return true; }
            return false;
        }

        private static bool TryParseOffsetType(JToken token, out EffectPipelineOffsetType offsetType)
        {
            offsetType = EffectPipelineOffsetType.Off;
            if (token == null || token.Type == JTokenType.Null) return false;
            string s = token.ToString().Trim().ToLowerInvariant();
            if (s == "1" || s == "force" || s == "force_n") { offsetType = EffectPipelineOffsetType.Force_N; return true; }
            if (s == "2" || s == "angle" || s == "angle_deg") { offsetType = EffectPipelineOffsetType.Angle_deg; return true; }
            if (s == "3" || s == "rel" || s == "relative" || s == "forcerelative") { offsetType = EffectPipelineOffsetType.ForceRelative; return true; }
            return false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }
    }
}
