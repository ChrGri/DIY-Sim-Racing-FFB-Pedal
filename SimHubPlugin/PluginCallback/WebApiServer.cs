using DiyFfbPedal.UIFunction;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DiyFfbPedal
{
    /// <summary>
    /// Minimal embedded HTTP JSON API server (TcpListener, no admin rights or http.sys ACLs).
    /// Exposes pedal state, explicit per-pedal config read/write/apply/save, and
    /// EffectPipeline output/external-UDP status.
    /// </summary>
    public sealed class WebApiServer : IDisposable
    {
        private static readonly string[] PedalNames = new string[3] { "Clutch", "Brake", "Throttle" };
        private static readonly string[] OffsetTypeNames = new string[3] { "Force_N", "Angle_deg", "ForceRelative" };
        private const int MaxHeaderBytes = 32768;
        private const int MaxBodyBytes = 1048576; // 1 MB

        private readonly DIY_FFB_Pedal _plugin;
        private TcpListener _listener;
        private CancellationTokenSource _cts;
        private Task _acceptTask;
        private bool _disposed;

        public int Port { get; private set; }
        public bool IsRunning { get; private set; }

        public WebApiServer(DIY_FFB_Pedal plugin)
        {
            _plugin = plugin ?? throw new ArgumentNullException(nameof(plugin));
        }

        public void Start()
        {
            if (_disposed || IsRunning) return;

            DIYFFBPedalSettings settings = _plugin.Settings;
            if (settings != null && !settings.ApiServerEnabled)
            {
                SimHub.Logging.Current.Info("DIY FFB Pedal WebApiServer is disabled in settings.");
                return;
            }

            int port = (settings != null && settings.ApiServerPort >= 1024 && settings.ApiServerPort <= 65535)
                ? settings.ApiServerPort
                : 8085;
            bool localhostOnly = settings == null || settings.ApiServerLocalhostOnly;
            IPAddress bindIp = localhostOnly ? IPAddress.Loopback : IPAddress.Any;

            try
            {
                _listener = new TcpListener(bindIp, port);
                _listener.Start();
                Port = port;
                IsRunning = true;
                _cts = new CancellationTokenSource();
                _acceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
                SimHub.Logging.Current.Info($"DIY FFB Pedal WebApiServer listening on http://{bindIp}:{port}");
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn($"Failed to start WebApiServer on {bindIp}:{port}: {ex.Message}");
                Stop();
            }
        }

        public void Stop()
        {
            IsRunning = false;
            try { _cts?.Cancel(); } catch { }
            try { _listener?.Stop(); } catch { }
            _listener = null;
            try { _cts?.Dispose(); } catch { }
            _cts = null;
            _acceptTask = null;
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpListener listener = _listener;
                if (listener == null) break;

                try
                {
                    TcpClient client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    _ = Task.Run(() => HandleClientAsync(client));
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
                        SimHub.Logging.Current.Warn("WebApiServer accept error: " + ex.Message);
                    }
                }
            }
        }

        private async Task HandleClientAsync(TcpClient client)
        {
            using (client)
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                NetworkStream stream = client.GetStream();

                try
                {
                    HttpReq req = await ReadHttpRequestAsync(stream).ConfigureAwait(false);
                    if (req == null) return;

                    if (string.Equals(req.Method, "OPTIONS", StringComparison.OrdinalIgnoreCase))
                    {
                        await WriteHttpResponseAsync(stream, 204, "No Content", "text/plain; charset=utf-8", new byte[0]).ConfigureAwait(false);
                        return;
                    }

                    if (string.Equals(req.Method, "GET", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(req.Path, "/api/state", StringComparison.OrdinalIgnoreCase))
                        {
                            await WriteJsonResponseAsync(stream, 200, "OK", BuildStatePayload()).ConfigureAwait(false);
                            return;
                        }
                        if (string.Equals(req.Path, "/api/config", StringComparison.OrdinalIgnoreCase))
                        {
                            await HandleGetConfigAsync(stream, req).ConfigureAwait(false);
                            return;
                        }
                        if (string.Equals(req.Path, "/api/configs", StringComparison.OrdinalIgnoreCase))
                        {
                            await HandleGetConfigsAsync(stream, req).ConfigureAwait(false);
                            return;
                        }
                        if (string.Equals(req.Path, "/api/scripts/outputs", StringComparison.OrdinalIgnoreCase))
                        {
                            await WriteJsonResponseAsync(stream, 200, "OK", BuildScriptsOutputsPayload()).ConfigureAwait(false);
                            return;
                        }
                    }
                    else if (string.Equals(req.Method, "POST", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(req.Path, "/api/config", StringComparison.OrdinalIgnoreCase))
                        {
                            await HandlePostConfigAsync(stream, req).ConfigureAwait(false);
                            return;
                        }
                        if (string.Equals(req.Path, "/api/configs/apply", StringComparison.OrdinalIgnoreCase))
                        {
                            await HandleApplyConfigFileAsync(stream, req.Body).ConfigureAwait(false);
                            return;
                        }
                    }

                    await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Not found", path = req.Path }).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    try
                    {
                        await WriteJsonResponseAsync(stream, 500, "Internal Server Error", new { error = ex.Message }).ConfigureAwait(false);
                    }
                    catch { }
                }
            }
        }

        // ---- payloads ----

        private object BuildStatePayload()
        {
            PedalStatus status = _plugin.PedalStatusInstance;
            CalculationVariables calc = _plugin._calculations;
            DIYFFBPedalSettings settings = _plugin.Settings;

            var pedals = new List<object>(3);
            for (int i = 0; i < 3; i++)
            {
                bool isWirelessReady = calc?.pedalWirelessStatus != null && calc.pedalWirelessStatus.Length > i &&
                                       calc.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY;
                bool isSerialReady = calc?.pedalSerialStatus != null && calc.pedalSerialStatus.Length > i &&
                                     calc.pedalSerialStatus[i] == ConnectStateEnum.PEDAL_IS_READY;
                bool isConnected = isWirelessReady || isSerialReady;

                string activeConfig = calc?.ConfigEditing != null && calc.ConfigEditing.Length > i ? calc.ConfigEditing[i] : "";
                bool modified = calc?.IsModifiedConfigNotSave != null && calc.IsModifiedConfigNotSave.Length > i && calc.IsModifiedConfigNotSave[i];

                pedals.Add(new
                {
                    pedal = i,
                    name = PedalNames[i],
                    connected = isConnected,
                    connectionType = isWirelessReady ? "wireless" : (isSerialReady ? "serial" : "disconnected"),
                    activeConfig = activeConfig ?? "",
                    modified = modified,
                    forcePercent = status?.PedalForceInPercent != null && status.PedalForceInPercent.Length > i ? status.PedalForceInPercent[i] : 0.0,
                    forceKg = status?.PedalForceInKg != null && status.PedalForceInKg.Length > i ? status.PedalForceInKg[i] : 0.0,
                    travelPercent = status?.PedalTravelInPercent != null && status.PedalTravelInPercent.Length > i ? status.PedalTravelInPercent[i] : 0.0,
                    angleDeg = status?.PedalAngleDeg != null && status.PedalAngleDeg.Length > i ? status.PedalAngleDeg[i] : 0.0
                });
            }

            return new
            {
                protocolVersion = Constants.pedalConfigPayload_version,
                httpPort = Port,
                udpEnabled = settings != null && settings.EffectUdpEnabled,
                udpPort = _plugin.EffectUdpListener != null && _plugin.EffectUdpListener.IsRunning ? _plugin.EffectUdpListener.Port : (settings != null ? settings.EffectUdpPort : 8086),
                pipelineWarningAck = settings != null && settings.Pipeline_warning_ack,
                pedals = pedals
            };
        }

        private object BuildScriptsOutputsPayload()
        {
            EffectPipelineEngine engine = _plugin.EffectPipelines;
            var pedals = new List<object>(3);

            for (int p = 0; p < 3; p++)
            {
                var externalChannels = new List<object>(3);
                var scriptSlots = new List<object>();

                if (engine != null)
                {
                    for (int t = 0; t < EffectPipelineEngine.OutputTypes; t++)
                    {
                        EffectPipelineOffsetType type = EffectPipelineEngine.TypeFromIndex(t);
                        bool active, isSampleMode;
                        double lastOutput, ageMs;
                        uint packetsReceived;
                        engine.GetExternalStatus(p, type, out active, out isSampleMode, out lastOutput, out packetsReceived, out ageMs);

                        externalChannels.Add(new
                        {
                            offsetType = (byte)type,
                            typeName = OffsetTypeNames[t],
                            active = active,
                            mode = isSampleMode ? "sampleArray" : "singleValue",
                            lastOutput = lastOutput,
                            packetsReceived = packetsReceived,
                            ageMs = ageMs
                        });
                    }

                    foreach (PipelineScriptSlot slot in engine.GetSlots(p))
                    {
                        scriptSlots.Add(new
                        {
                            name = slot.Name ?? "",
                            enabled = slot.Enabled,
                            offsetType = slot.OffsetType,
                            gain = slot.Gain,
                            lastOutput = engine.GetLastOutput(slot),
                            error = engine.GetError(slot)
                        });
                    }
                }

                pedals.Add(new
                {
                    pedal = p,
                    name = PedalNames[p],
                    externalChannels = externalChannels,
                    scriptSlots = scriptSlots
                });
            }

            return new
            {
                protocolVersion = Constants.pedalConfigPayload_version,
                externalTimeoutMs = EffectPipelineEngine.ExternalTimeout_s * 1000.0,
                pipelineWarningAck = _plugin.Settings != null && _plugin.Settings.Pipeline_warning_ack,
                pedals = pedals
            };
        }

        // ---- config endpoints ----

        private async Task HandleGetConfigAsync(NetworkStream stream, HttpReq req)
        {
            int pedal;
            string error;
            if (!TryRequirePedalFromQuery(req, out pedal, out error))
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = error }).ConfigureAwait(false);
                return;
            }

            DAP_config_st cfg = _plugin.dap_config_st[pedal];
            await WriteJsonResponseAsync(stream, 200, "OK", new
            {
                protocolVersion = Constants.pedalConfigPayload_version,
                pedal = pedal,
                pedalName = PedalNames[pedal],
                config = cfg.payloadPedalConfig_
            }).ConfigureAwait(false);
        }

        private async Task HandleGetConfigsAsync(NetworkStream stream, HttpReq req)
        {
            int? pedalFilter = null;
            string rawPedal;
            if (req.Query.TryGetValue("pedal", out rawPedal) && !string.IsNullOrEmpty(rawPedal))
            {
                int parsed;
                if (!TryParsePedal(rawPedal, out parsed))
                {
                    await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, 2, clutch, brake, or throttle)" }).ConfigureAwait(false);
                    return;
                }
                pedalFilter = parsed;
            }

            var configs = new List<object>();
            DIY_FFB_Pedal.ConfigListService cs = _plugin.ConfigService;
            if (cs != null && cs.ConfigList != null)
            {
                foreach (ConfigListItem item in cs.ConfigList.ToArray())
                {
                    configs.Add(new
                    {
                        name = item.FileName,
                        listName = item.ListNameOrig ?? item.ListName,
                        fullPath = item.FullPath
                    });
                }
            }

            string activeConfig = null;
            if (pedalFilter.HasValue && _plugin._calculations?.ConfigEditing != null && _plugin._calculations.ConfigEditing.Length > pedalFilter.Value)
            {
                activeConfig = _plugin._calculations.ConfigEditing[pedalFilter.Value];
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new
            {
                protocolVersion = Constants.pedalConfigPayload_version,
                pedal = pedalFilter,
                activeConfig = activeConfig,
                configs = configs
            }).ConfigureAwait(false);
        }

        private async Task HandlePostConfigAsync(NetworkStream stream, HttpReq req)
        {
            JObject payload;
            try
            {
                payload = string.IsNullOrWhiteSpace(req.Body) ? new JObject() : JObject.Parse(req.Body);
            }
            catch (Exception ex)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid JSON: " + ex.Message }).ConfigureAwait(false);
                return;
            }

            int pedal;
            string error;
            if (!TryRequirePedal(req, payload, out pedal, out error))
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = error }).ConfigureAwait(false);
                return;
            }

            Func<object> applyConfig = () =>
            {
                DAP_config_st cfg = _plugin.dap_config_st[pedal];
                payloadPedalConfig p = cfg.payloadPedalConfig_;

                // Apply partial JSON patch directly onto payloadPedalConfig_
                JObject patch = payload["config"] is JObject nested ? (JObject)nested.DeepClone() : (JObject)payload.DeepClone();
                patch.Remove("pedal");
                object boxed = p;
                JsonConvert.PopulateObject(patch.ToString(Formatting.None), boxed, new JsonSerializerSettings
                {
                    MissingMemberHandling = MissingMemberHandling.Ignore,
                    NullValueHandling = NullValueHandling.Ignore
                });
                p = (payloadPedalConfig)boxed;

                // Basic safety invariants
                if (p.pedalEndPosition <= p.pedalStartPosition)
                {
                    p.pedalEndPosition = (byte)Math.Min(100, p.pedalStartPosition + 1);
                }
                if (p.maxForce < 1.0f) p.maxForce = 1.0f;
                if (p.maxForce > 250.0f) p.maxForce = 250.0f;
                if (p.preloadForce < 0.0f) p.preloadForce = 0.0f;
                if (p.preloadForce > p.maxForce) p.preloadForce = p.maxForce;

                p.pedal_type = (byte)pedal;
                cfg.payloadPedalConfig_ = p;
                cfg.payloadHeader_.PedalTag = (byte)pedal;

                if (_plugin.HardwareGuard != null)
                {
                    cfg = _plugin.HardwareGuard.Protect(pedal, cfg, notify: false);
                }

                _plugin.dap_config_st[pedal] = cfg;

                _plugin.ConfigLiveService?.QueueDirect((byte)pedal, cfg);
                if (_plugin._calculations != null) _plugin._calculations.IsModifiedConfigNotSave[pedal] = true;

                DIYFFBPedalControlUI wpfUi = _plugin.wpfHandle;
                if (wpfUi != null && wpfUi.indexOfSelectedPedal_u == (uint)pedal)
                {
                    _plugin.ConfigLiveService?.BeginApplyConfig();
                    wpfUi.updateTheGuiFromConfig();
                }

                return cfg.payloadPedalConfig_;
            };

            object result = await RunOnUiOrLockAsync(applyConfig).ConfigureAwait(false);
            await WriteJsonResponseAsync(stream, 200, "OK", new
            {
                ok = true,
                protocolVersion = Constants.pedalConfigPayload_version,
                pedal = pedal,
                pedalName = PedalNames[pedal],
                config = result
            }).ConfigureAwait(false);
        }

        private async Task HandleApplyConfigFileAsync(NetworkStream stream, string body)
        {
            JObject payload;
            try
            {
                payload = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body);
            }
            catch (Exception ex)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid JSON: " + ex.Message }).ConfigureAwait(false);
                return;
            }

            int pedal;
            string error;
            if (!TryRequirePedalFromToken(payload["pedal"], out pedal, out error))
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = error }).ConfigureAwait(false);
                return;
            }

            string fileName = payload["fileName"]?.Value<string>() ?? payload["name"]?.Value<string>();
            string fullPath = payload["fullPath"]?.Value<string>();
            if (string.IsNullOrWhiteSpace(fileName) && string.IsNullOrWhiteSpace(fullPath))
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Missing fileName or fullPath" }).ConfigureAwait(false);
                return;
            }

            DIY_FFB_Pedal.ConfigListService cs = _plugin.ConfigService;
            if (cs == null || cs.ConfigList == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "ConfigService not ready" }).ConfigureAwait(false);
                return;
            }

            ConfigListItem matched = cs.ConfigList.FirstOrDefault(item =>
                (!string.IsNullOrEmpty(fullPath) && string.Equals(item.FullPath, fullPath, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(fileName) && string.Equals(item.FileName, fileName, StringComparison.OrdinalIgnoreCase)));

            if (matched == null || !File.Exists(matched.FullPath))
            {
                await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Config not found" }).ConfigureAwait(false);
                return;
            }

            Func<object> applyAction = () =>
            {
                DAP_config_st cfg = cs.ReadConfig(matched.FullPath);
                if (_plugin.HardwareGuard != null)
                {
                    cfg = _plugin.HardwareGuard.Protect(pedal, cfg, notify: false);
                }
                cfg.payloadPedalConfig_.pedal_type = (byte)pedal;
                cfg.payloadHeader_.PedalTag = (byte)pedal;
                _plugin.dap_config_st[pedal] = cfg;

                if (_plugin._calculations != null)
                {
                    _plugin._calculations.ConfigEditing[pedal] = matched.FileName;
                    _plugin._calculations.IsModifiedConfigNotSave[pedal] = false;
                }

                _plugin.ConfigLiveService?.QueueDirect((byte)pedal, cfg);

                DIYFFBPedalControlUI wpfUi = _plugin.wpfHandle;
                if (wpfUi != null && wpfUi.indexOfSelectedPedal_u == (uint)pedal)
                {
                    _plugin.ConfigLiveService?.BeginApplyConfig();
                    wpfUi.updateTheGuiFromConfig();
                }

                cs.UpdateConfigLabelDefaultAndEditing();
                return cfg.payloadPedalConfig_;
            };

            object result = await RunOnUiOrLockAsync(applyAction).ConfigureAwait(false);
            await WriteJsonResponseAsync(stream, 200, "OK", new
            {
                ok = true,
                protocolVersion = Constants.pedalConfigPayload_version,
                pedal = pedal,
                pedalName = PedalNames[pedal],
                applied = matched.FileName,
                config = result
            }).ConfigureAwait(false);
        }

        private async Task<object> RunOnUiOrLockAsync(Func<object> action)
        {
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                TaskCompletionSource<object> tcs = new TaskCompletionSource<object>();
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { tcs.TrySetResult(action()); }
                    catch (Exception ex) { tcs.TrySetException(ex); }
                }));
                return await tcs.Task.ConfigureAwait(false);
            }

            lock (_plugin.dap_config_st)
            {
                return action();
            }
        }

        // ---- parameter parsing helpers ----

        private static bool TryRequirePedalFromQuery(HttpReq req, out int pedal, out string error)
        {
            pedal = -1;
            error = null;
            string raw;
            if (!req.Query.TryGetValue("pedal", out raw) || string.IsNullOrWhiteSpace(raw))
            {
                error = "Missing required 'pedal' query parameter (0=clutch, 1=brake, 2=throttle)";
                return false;
            }
            if (!TryParsePedal(raw, out pedal))
            {
                error = "Invalid 'pedal' parameter (expected 0, 1, 2, clutch, brake, or throttle)";
                return false;
            }
            return true;
        }

        private static bool TryRequirePedal(HttpReq req, JObject body, out int pedal, out string error)
        {
            string raw;
            if (req.Query.TryGetValue("pedal", out raw) && !string.IsNullOrWhiteSpace(raw))
            {
                if (!TryParsePedal(raw, out pedal))
                {
                    error = "Invalid 'pedal' query parameter (expected 0, 1, 2, clutch, brake, or throttle)";
                    return false;
                }
                error = null;
                return true;
            }
            return TryRequirePedalFromToken(body["pedal"], out pedal, out error);
        }

        private static bool TryRequirePedalFromToken(JToken token, out int pedal, out string error)
        {
            pedal = -1;
            error = null;
            if (token == null || token.Type == JTokenType.Null)
            {
                error = "Missing required 'pedal' parameter (0=clutch, 1=brake, 2=throttle)";
                return false;
            }
            if (!TryParsePedal(token.ToString(), out pedal))
            {
                error = "Invalid 'pedal' parameter (expected 0, 1, 2, clutch, brake, or throttle)";
                return false;
            }
            return true;
        }

        private static bool TryParsePedal(string raw, out int pedal)
        {
            pedal = -1;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim().ToLowerInvariant();
            if (s == "0" || s == "clutch") { pedal = 0; return true; }
            if (s == "1" || s == "brake") { pedal = 1; return true; }
            if (s == "2" || s == "throttle") { pedal = 2; return true; }
            return false;
        }

        // ---- lightweight HTTP parser/writer ----

        private class HttpReq
        {
            public string Method;
            public string Path;
            public Dictionary<string, string> Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public string Body = "";
        }

        private static async Task<HttpReq> ReadHttpRequestAsync(NetworkStream stream)
        {
            byte[] buf = new byte[4096];
            MemoryStream ms = new MemoryStream();
            int headerEnd = -1;

            while (headerEnd < 0)
            {
                int read = await stream.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false);
                if (read <= 0) return null;
                ms.Write(buf, 0, read);
                if (ms.Length > MaxHeaderBytes) throw new InvalidOperationException("HTTP header too large");

                byte[] arr = ms.ToArray();
                headerEnd = IndexOfHeaderEnd(arr);
            }

            byte[] all = ms.ToArray();
            string headerText = Encoding.ASCII.GetString(all, 0, headerEnd);
            string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0) return null;

            string[] reqLine = lines[0].Split(' ');
            if (reqLine.Length < 2) return null;

            var req = new HttpReq { Method = reqLine[0] };
            string target = reqLine[1];
            int qIdx = target.IndexOf('?');
            if (qIdx >= 0)
            {
                req.Path = target.Substring(0, qIdx);
                string qs = target.Substring(qIdx + 1);
                foreach (string pair in qs.Split('&'))
                {
                    if (string.IsNullOrEmpty(pair)) continue;
                    int eq = pair.IndexOf('=');
                    if (eq >= 0)
                    {
                        string k = Uri.UnescapeDataString(pair.Substring(0, eq).Replace('+', ' '));
                        string v = Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
                        req.Query[k] = v;
                    }
                    else
                    {
                        req.Query[Uri.UnescapeDataString(pair)] = "";
                    }
                }
            }
            else
            {
                req.Path = target;
            }

            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon > 0)
                {
                    req.Headers[lines[i].Substring(0, colon).Trim()] = lines[i].Substring(colon + 1).Trim();
                }
            }

            int contentLength = 0;
            string clRaw;
            if (req.Headers.TryGetValue("Content-Length", out clRaw))
            {
                int.TryParse(clRaw, out contentLength);
            }
            if (contentLength < 0 || contentLength > MaxBodyBytes)
            {
                throw new InvalidOperationException("Invalid Content-Length");
            }

            if (contentLength > 0)
            {
                int bodyStart = headerEnd + 4;
                int already = Math.Max(0, all.Length - bodyStart);
                byte[] bodyBytes = new byte[contentLength];
                int copy = Math.Min(already, contentLength);
                if (copy > 0) Array.Copy(all, bodyStart, bodyBytes, 0, copy);

                int offset = copy;
                while (offset < contentLength)
                {
                    int read = await stream.ReadAsync(bodyBytes, offset, contentLength - offset).ConfigureAwait(false);
                    if (read <= 0) break;
                    offset += read;
                }
                req.Body = Encoding.UTF8.GetString(bodyBytes, 0, offset);
            }

            return req;
        }

        private static int IndexOfHeaderEnd(byte[] data)
        {
            for (int i = 0; i <= data.Length - 4; i++)
            {
                if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                {
                    return i;
                }
            }
            return -1;
        }

        private static Task WriteJsonResponseAsync(NetworkStream stream, int statusCode, string reason, object payload)
        {
            string json = JsonConvert.SerializeObject(payload);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            return WriteHttpResponseAsync(stream, statusCode, reason, "application/json; charset=utf-8", bytes);
        }

        private static async Task WriteHttpResponseAsync(NetworkStream stream, int statusCode, string reason, string contentType, byte[] body)
        {
            string headers =
                $"HTTP/1.1 {statusCode} {reason}\r\n" +
                $"Content-Type: {contentType}\r\n" +
                $"Content-Length: {body.Length}\r\n" +
                "Access-Control-Allow-Origin: *\r\n" +
                "Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n" +
                "Access-Control-Allow-Headers: Content-Type\r\n" +
                "Connection: close\r\n\r\n";

            byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
            await stream.WriteAsync(headerBytes, 0, headerBytes.Length).ConfigureAwait(false);
            if (body.Length > 0)
            {
                await stream.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }
    }
}
