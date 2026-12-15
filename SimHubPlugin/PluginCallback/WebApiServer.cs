using DiyFfbPedal.UIFunction;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DiyFfbPedal
{
    /// <summary>
    /// Built-in lightweight HTTP + WebSocket server over TcpListener that exposes
    /// a browser-based control UI, SimHub Dash JSON endpoints, and script pipeline
    /// outputs without requiring Windows http.sys URL ACLs or admin rights.
    /// </summary>
    public sealed class WebApiServer : IDisposable
    {
        private static readonly string[] PedalNames = new string[3] { "Clutch", "Brake", "Throttle" };
        private const string WsMagicGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
        private const int MaxHeaderBytes = 32768;
        private const int MaxBodyBytes = 16777216;

        private readonly object _otaJobLock = new object();
        private bool _otaRunning = false;
        private bool? _otaSuccess = null;
        private readonly StringBuilder _otaLog = new StringBuilder();

        private readonly object _usbJobLock = new object();
        private bool _usbRunning = false;
        private bool? _usbSuccess = null;
        private readonly StringBuilder _usbLog = new StringBuilder();

        private readonly DIY_FFB_Pedal _plugin;
        private readonly ConcurrentDictionary<Guid, WsClient> _wsClients = new ConcurrentDictionary<Guid, WsClient>();
        private TcpListener _listener;
        private MdnsResponder _mdns;
        private CancellationTokenSource _cts;
        private Task _acceptTask;
        private Task _broadcastTask;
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
            if (settings != null && !settings.WebServerEnabled)
            {
                SimHub.Logging.Current.Info("DIY FFB Pedal WebApiServer is disabled in settings.");
                return;
            }

            int port = (settings != null && settings.WebServerPort >= 1024 && settings.WebServerPort <= 65535)
                ? settings.WebServerPort
                : 8085;
            bool allowLan = settings == null || !settings.WebServerLocalhostOnly;
            Port = port;

            if (!TryStartListener(port, allowLan))
            {
                return;
            }

            _cts = new CancellationTokenSource();
            IsRunning = true;
            _acceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
            _broadcastTask = Task.Run(() => BroadcastLoopAsync(_cts.Token));

            if (allowLan)
            {
                string mdnsHost = settings != null && !string.IsNullOrWhiteSpace(settings.WebServerMdnsHost)
                    ? settings.WebServerMdnsHost
                    : "pedal.local";
                _mdns = new MdnsResponder(mdnsHost, port);
                _mdns.Start();
            }
        }

        private bool TryStartListener(int port, bool allowLan)
        {
            IPAddress primaryIp = allowLan ? IPAddress.Any : IPAddress.Loopback;
            if (TryBind(primaryIp, port))
            {
                SimHub.Logging.Current.Info(string.Format("DIY FFB Pedal WebApiServer listening on {0}:{1}", primaryIp, port));
                return true;
            }

            if (allowLan && TryBind(IPAddress.Loopback, port))
            {
                SimHub.Logging.Current.Warn(string.Format("DIY FFB Pedal WebApiServer fell back to {0}:{1}", IPAddress.Loopback, port));
                return true;
            }

            return false;
        }

        private bool TryBind(IPAddress ip, int port)
        {
            TcpListener listener = null;
            try
            {
                listener = new TcpListener(ip, port);
                listener.Start();
                _listener = listener;
                return true;
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn(string.Format("DIY FFB Pedal WebApiServer bind failed for {0}:{1}: {2}", ip, port, ex.Message));
                try { listener?.Stop(); } catch { }
                return false;
            }
        }

        public void Stop()
        {
            if (!IsRunning) return;
            IsRunning = false;

            try { _cts?.Cancel(); } catch { }

            foreach (KeyValuePair<Guid, WsClient> kv in _wsClients.ToArray())
            {
                WsClient removed;
                if (_wsClients.TryRemove(kv.Key, out removed))
                {
                    removed.CloseQuietly();
                }
            }

            try { _mdns?.Dispose(); } catch { }
            _mdns = null;

            try { _listener?.Stop(); } catch { }
            _listener = null;

            try { _cts?.Dispose(); } catch { }
            _cts = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener != null)
            {
                TcpClient client = null;
                try
                {
                    client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (ct.IsCancellationRequested) break;
                    continue;
                }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested)
                    {
                        SimHub.Logging.Current.Warn("WebApiServer accept error: " + ex.Message);
                    }
                    continue;
                }

                if (client != null)
                {
                    _ = Task.Run(() => HandleClientAsync(client, ct), ct);
                }
            }
        }

        private async Task HandleClientAsync(TcpClient tcpClient, CancellationToken ct)
        {
            bool keepClientOpenForWs = false;
            try
            {
                tcpClient.NoDelay = true;
                NetworkStream stream = tcpClient.GetStream();

                HttpReq req = await ReadHttpRequestAsync(stream, ct).ConfigureAwait(false);
                if (req == null)
                {
                    return;
                }

                string upgrade;
                string wsKey;
                if (string.Equals(req.Path, "/ws", StringComparison.OrdinalIgnoreCase) &&
                    req.Headers.TryGetValue("Upgrade", out upgrade) &&
                    string.Equals(upgrade, "websocket", StringComparison.OrdinalIgnoreCase) &&
                    req.Headers.TryGetValue("Sec-WebSocket-Key", out wsKey) &&
                    !string.IsNullOrWhiteSpace(wsKey))
                {
                    keepClientOpenForWs = true;
                    await HandleWebSocketAsync(tcpClient, stream, wsKey.Trim(), ct).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(req.Method, "OPTIONS", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteHttpResponseAsync(stream, 204, "No Content", "text/plain", new byte[0]).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(req.Method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    if (req.Path == "/" || string.Equals(req.Path, "/index.html", StringComparison.OrdinalIgnoreCase))
                    {
                        byte[] htmlBytes = Encoding.UTF8.GetBytes(LoadIndexHtml());
                        await WriteHttpResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", htmlBytes).ConfigureAwait(false);
                        return;
                    }
                    if (req.Path != null && req.Path.StartsWith("/assets/cards/", StringComparison.OrdinalIgnoreCase))
                    {
                        string cardFile = req.Path.Substring("/assets/cards/".Length);
                        byte[] imgBytes = LoadDashboardCardImage(cardFile);
                        if (imgBytes != null)
                        {
                            await WriteHttpResponseAsync(stream, 200, "OK", "image/png", imgBytes).ConfigureAwait(false);
                        }
                        else
                        {
                            await WriteHttpResponseAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Not Found")).ConfigureAwait(false);
                        }
                        return;
                    }
                    if (string.Equals(req.Path, "/manifest.webmanifest", StringComparison.OrdinalIgnoreCase))
                    {
                        byte[] manifestBytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new
                        {
                            name = "Pedal Control Panel",
                            short_name = "Pedal Control Panel",
                            start_url = "/",
                            display = "standalone",
                            background_color = "#252525",
                            theme_color = "#1e1e1e"
                        }));
                        await WriteHttpResponseAsync(stream, 200, "OK", "application/manifest+json; charset=utf-8", manifestBytes).ConfigureAwait(false);
                        return;
                    }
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
                    if (string.Equals(req.Path, "/api/profiles", StringComparison.OrdinalIgnoreCase))
                    {
                        await WriteJsonResponseAsync(stream, 200, "OK", BuildProfilesPayload()).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/configs", StringComparison.OrdinalIgnoreCase))
                    {
                        await WriteJsonResponseAsync(stream, 200, "OK", BuildConfigsPayload()).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/scripts/outputs", StringComparison.OrdinalIgnoreCase))
                    {
                        await WriteJsonResponseAsync(stream, 200, "OK", BuildScriptsPayload()).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/scripts/library", StringComparison.OrdinalIgnoreCase))
                    {
                        await WriteJsonResponseAsync(stream, 200, "OK", BuildScriptLibraryPayload()).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/system", StringComparison.OrdinalIgnoreCase))
                    {
                        await WriteJsonResponseAsync(stream, 200, "OK", BuildSystemPayload()).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/profiles/detail", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleGetProfileDetailAsync(stream, req).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/shortcuts", StringComparison.OrdinalIgnoreCase))
                    {
                        await WriteJsonResponseAsync(stream, 200, "OK", BuildShortcutsPayload()).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/wireless", StringComparison.OrdinalIgnoreCase))
                    {
                        await WriteJsonResponseAsync(stream, 200, "OK", BuildWirelessPayload()).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/rudder", StringComparison.OrdinalIgnoreCase))
                    {
                        await WriteJsonResponseAsync(stream, 200, "OK", BuildRudderPayload()).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/bridge/log", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleGetBridgeLogAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/wireless/telemetry", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleGetWirelessTelemetryAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/wireless/spectrum", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleGetWifiSpectrumAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/pedal/serial-log", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleGetPedalSerialLogAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/firmware/manifest", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleGetFirmwareManifestAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/firmware/ports", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleGetFirmwarePortsAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/firmware/ota/status", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleGetOtaStatusAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/firmware/usb/status", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleGetUsbFlashStatusAsync(stream).ConfigureAwait(false);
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
                    if (string.Equals(req.Path, "/api/profiles/apply", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleApplyProfileAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/configs/apply", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleApplyConfigFileAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/configs/save", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleSaveConfigFileAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/configs/startup", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleSetStartupConfigAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/scripts/toggle", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleToggleScriptAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/scripts/mount", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleMountScriptAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/scripts/unmount", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleUnmountScriptAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/scripts/update", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleUpdateScriptAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/scripts/test", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleTestScriptAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/pedal/restart", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleRestartPedalAsync(stream, req).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/pedal/connect", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandlePedalConnectAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/bridge/connect", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleBridgeConnectAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/pedal/info", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandlePrintPedalInfoAsync(stream, req).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/pedal/bootloader", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandlePedalBootloaderAsync(stream, req).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/pedal/serial-log/clear", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleClearPedalSerialLogAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/pedal/serial-log/active", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleSetPedalSerialLogActiveAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/pedal/serial-log/settings", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleSetPedalSerialLogSettingsAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/firmware/ota/start", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleStartOtaAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/firmware/usb/flash", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleStartUsbFlashAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/firmware/usb/erase", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleStartUsbEraseAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/pedal/settings", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandlePostPedalSettingsAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/pedal/register", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandlePedalRegisterAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/pedal/unregister", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandlePedalUnregisterAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/system/settings", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandlePostSystemSettingsAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/bridge/restart", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleRestartBridgeAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/bridge/debug", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleBridgeDebugAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/bridge/log/clear", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleClearBridgeLogAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/profiles/save", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleSaveProfileAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/profiles/create", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleCreateProfileAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/profiles/rename", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleRenameProfileAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/profiles/delete", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleDeleteProfileAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/shortcuts", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandlePostShortcutsAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/wireless/autodetect", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleWirelessAutoDetectAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/wireless/sync", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleWirelessSyncAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/wireless/clear", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleWirelessClearAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/wireless/beep", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleWirelessBeepAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/wireless/scan", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleScanWifiSpectrumAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/rudder", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandlePostRudderAsync(stream, req.Body).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/rudder/toggle", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleRudderToggleAsync(stream).ConfigureAwait(false);
                        return;
                    }
                    if (string.Equals(req.Path, "/api/rudder/toebrake", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleRudderToeBrakeAsync(stream).ConfigureAwait(false);
                        return;
                    }
                }

                await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Not found", path = req.Path }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (!keepClientOpenForWs)
                {
                    try
                    {
                        NetworkStream stream = tcpClient.GetStream();
                        await WriteJsonResponseAsync(stream, 500, "Internal Server Error", new { error = ex.Message }).ConfigureAwait(false);
                    }
                    catch { }
                }
            }
            finally
            {
                if (!keepClientOpenForWs)
                {
                    try { tcpClient.Close(); } catch { }
                }
            }
        }

        private async Task HandleWebSocketAsync(TcpClient tcpClient, NetworkStream stream, string wsKey, CancellationToken ct)
        {
            string accept;
            using (SHA1 sha1 = SHA1.Create())
            {
                byte[] hash = sha1.ComputeHash(Encoding.ASCII.GetBytes(wsKey + WsMagicGuid));
                accept = Convert.ToBase64String(hash);
            }

            string handshake =
                "HTTP/1.1 101 Switching Protocols\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Accept: " + accept + "\r\n\r\n";
            byte[] handshakeBytes = Encoding.ASCII.GetBytes(handshake);
            await stream.WriteAsync(handshakeBytes, 0, handshakeBytes.Length, ct).ConfigureAwait(false);

            Guid id = Guid.NewGuid();
            WsClient client = new WsClient(tcpClient, stream);
            _wsClients[id] = client;

            try
            {
                byte[] header2 = new byte[2];
                while (!ct.IsCancellationRequested && client.IsOpen)
                {
                    if (!await ReadExactAsync(stream, header2, 0, 2, ct).ConfigureAwait(false))
                        break;

                    byte opcode = (byte)(header2[0] & 0x0F);
                    bool masked = (header2[1] & 0x80) != 0;
                    long payloadLen = header2[1] & 0x7F;

                    if (payloadLen == 126)
                    {
                        byte[] ext = new byte[2];
                        if (!await ReadExactAsync(stream, ext, 0, 2, ct).ConfigureAwait(false)) break;
                        payloadLen = (ext[0] << 8) | ext[1];
                    }
                    else if (payloadLen == 127)
                    {
                        byte[] ext = new byte[8];
                        if (!await ReadExactAsync(stream, ext, 0, 8, ct).ConfigureAwait(false)) break;
                        payloadLen = 0;
                        for (int i = 0; i < 8; i++) payloadLen = (payloadLen << 8) | ext[i];
                    }

                    if (payloadLen < 0 || payloadLen > 65536) break;

                    byte[] mask = null;
                    if (masked)
                    {
                        mask = new byte[4];
                        if (!await ReadExactAsync(stream, mask, 0, 4, ct).ConfigureAwait(false)) break;
                    }

                    byte[] payload = new byte[payloadLen];
                    if (payloadLen > 0)
                    {
                        if (!await ReadExactAsync(stream, payload, 0, (int)payloadLen, ct).ConfigureAwait(false)) break;
                        if (masked)
                        {
                            for (int i = 0; i < payload.Length; i++)
                            {
                                payload[i] = (byte)(payload[i] ^ mask[i % 4]);
                            }
                        }
                    }

                    if (opcode == 0x8) // Close
                    {
                        await client.SendFrameAsync(0x8, new byte[0], CancellationToken.None).ConfigureAwait(false);
                        break;
                    }
                    if (opcode == 0x9) // Ping -> Pong
                    {
                        await client.SendFrameAsync(0xA, payload, ct).ConfigureAwait(false);
                    }
                }
            }
            catch { }
            finally
            {
                WsClient removed;
                if (_wsClients.TryRemove(id, out removed))
                {
                    removed.CloseQuietly();
                }
            }
        }

        private async Task BroadcastLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(40, ct).ConfigureAwait(false);
                    if (_wsClients.IsEmpty) continue;

                    string json = JsonConvert.SerializeObject(BuildStatePayload());
                    byte[] bytes = Encoding.UTF8.GetBytes(json);

                    foreach (KeyValuePair<Guid, WsClient> kv in _wsClients.ToArray())
                    {
                        WsClient client = kv.Value;
                        if (!client.IsOpen)
                        {
                            WsClient stale;
                            if (_wsClients.TryRemove(kv.Key, out stale)) stale.CloseQuietly();
                            continue;
                        }

                        bool sent = await client.SendFrameAsync(0x1, bytes, ct).ConfigureAwait(false);
                        if (!sent)
                        {
                            WsClient broken;
                            if (_wsClients.TryRemove(kv.Key, out broken)) broken.CloseQuietly();
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch { }
            }
        }

        private string _cachedAccentHex = "#3b82f6";

        private string GetThemeAccentHex()
        {
            try
            {
                object res = System.Windows.Application.Current?.TryFindResource("AccentColor");
                if (res is System.Windows.Media.Color c)
                {
                    _cachedAccentHex = string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
                }
                else
                {
                    object brushRes = System.Windows.Application.Current?.TryFindResource("AccentColorBrush");
                    if (brushRes is System.Windows.Media.SolidColorBrush b)
                    {
                        System.Windows.Media.Color bc = b.Color;
                        _cachedAccentHex = string.Format("#{0:X2}{1:X2}{2:X2}", bc.R, bc.G, bc.B);
                    }
                }
            }
            catch
            {
                // Keep cached fallback if called off-thread or resource lookup fails
            }
            return _cachedAccentHex;
        }

        private object BuildStatePayload()
        {
            PedalStatus status = _plugin.PedalStatusInstance;
            CalculationVariables calc = _plugin._calculations;
            DIYFFBPedalSettings settings = _plugin.Settings;
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;

            if (settings != null && !settings.PedalRegistered_migrated)
            {
                if (settings.PedalRegistered == null || settings.PedalRegistered.Length < 3)
                {
                    settings.PedalRegistered = new bool[3];
                }
                for (int k = 0; k < 3; k++)
                {
                    bool hasWl = settings.Pedal_ESPNow_Sync_flag != null && settings.Pedal_ESPNow_Sync_flag.Length > k && settings.Pedal_ESPNow_Sync_flag[k];
                    bool hasSer = settings.connect_status != null && settings.connect_status.Length > k && settings.connect_status[k] == 1;
                    bool hasAuto = settings.auto_connect_flag != null && settings.auto_connect_flag.Length > k && settings.auto_connect_flag[k] == 1;
                    bool hasMac = settings.AssignedPedalMac != null && settings.AssignedPedalMac.Length > k && !string.IsNullOrEmpty(settings.AssignedPedalMac[k]);
                    if (hasWl || hasSer || hasAuto || hasMac)
                    {
                        settings.PedalRegistered[k] = true;
                    }
                }
                settings.PedalRegistered_migrated = true;
                _plugin.SavePluginSettings();
            }

            var pedals = new List<object>(3);
            for (int i = 0; i < 3; i++)
            {
                bool absEnabled = settings?.ABS_enable_flag != null && settings.ABS_enable_flag.Length > i && settings.ABS_enable_flag[i] != 0;
                bool bitePointEnabled = false;
                if (_plugin.dap_config_st != null && _plugin.dap_config_st.Length > i)
                {
                    bitePointEnabled = _plugin.dap_config_st[i].payloadPedalConfig_.BP_trigger != 0;
                }

                bool isWirelessReady = calc?.pedalWirelessStatus != null && calc.pedalWirelessStatus.Length > i &&
                                       calc.pedalWirelessStatus[i] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY;
                bool isSerialReady = calc?.pedalSerialStatus != null && calc.pedalSerialStatus.Length > i &&
                                     calc.pedalSerialStatus[i] == ConnectStateEnum.PEDAL_IS_READY;
                bool isConnecting = !isWirelessReady && !isSerialReady && calc != null &&
                    ((calc.pedalWirelessStatus != null && calc.pedalWirelessStatus.Length > i && calc.pedalWirelessStatus[i] != WirelessConnectStateEnum.PEDAL_DISCONNECT) ||
                     (calc.pedalSerialStatus != null && calc.pedalSerialStatus.Length > i && calc.pedalSerialStatus[i] != ConnectStateEnum.PEDAL_DISCONNECT));

                bool isConnected = isWirelessReady || isSerialReady;
                string connText = isWirelessReady
                    ? "Connected (Wireless)"
                    : (isSerialReady ? "Connected (USB)" : (isConnecting ? "Connecting..." : "Disconnected"));

                string pedalVersion = "No data";
                if (calc?.PedalFirmwareVersion != null && calc.PedalFirmwareVersion[i, 2] != 0)
                {
                    pedalVersion = string.Format("{0}.{1}.{2:D2}",
                        calc.PedalFirmwareVersion[i, 0],
                        calc.PedalFirmwareVersion[i, 1],
                        calc.PedalFirmwareVersion[i, 2]);
                }

                ServoLedIndicator.State servoLed = ServoLedIndicator.GetState(calc, i, isConnected);
                string servoState = ServoLedIndicator.GetText(calc, i, isConnected, servoLed);
                string servoLevel = servoLed == ServoLedIndicator.State.Ok
                    ? "ok"
                    : (servoLed == ServoLedIndicator.State.Error ? "error" : "off");

                pedals.Add(new
                {
                    id = i,
                    name = PedalNames[i],
                    connected = isConnected,
                    connectionStatus = connText,
                    servoState = servoState,
                    servoLevel = servoLevel,
                    dapProtocol = Constants.pedalConfigPayload_version,
                    pedalVersion = pedalVersion,
                    outdated = FirmwareVersionCheck.IsPedalOutdated(calc, i, out _),
                    nothingSaved = PedalSaveStatus.NothingSaved(settings, i),
                    pluginVersion = Constants.pluginVersion,
                    forcePercent = status?.PedalForceInPercent != null && status.PedalForceInPercent.Length > i ? status.PedalForceInPercent[i] : 0.0,
                    forceKg = status?.PedalForceInKg != null && status.PedalForceInKg.Length > i ? status.PedalForceInKg[i] : 0.0,
                    minForce = status?.PedalMinForce != null && status.PedalMinForce.Length > i ? status.PedalMinForce[i] : 0.0,
                    maxForce = status?.PedalMaxForce != null && status.PedalMaxForce.Length > i ? status.PedalMaxForce[i] : 0.0,
                    travelPercent = status?.PedalTravelInPercent != null && status.PedalTravelInPercent.Length > i ? status.PedalTravelInPercent[i] : 0.0,
                    joystickPercent = _plugin.rawGameOutput != null && _plugin.rawGameOutput.Length > i ? (_plugin.rawGameOutput[i] * 100.0 / UInt16.MaxValue) : 0.0,
                    angleDeg = status?.PedalAngleDeg != null && status.PedalAngleDeg.Length > i ? status.PedalAngleDeg[i] : 0.0,
                    registered = settings?.PedalRegistered != null && settings.PedalRegistered.Length > i && settings.PedalRegistered[i],
                    hardwareLocked = settings?.HardwareLocked != null && settings.HardwareLocked.Length > i && settings.HardwareLocked[i],
                    absEnabled = absEnabled,
                    bitePointEnabled = bitePointEnabled,
                    configEditing = calc?.ConfigEditing != null && calc.ConfigEditing.Length > i ? calc.ConfigEditing[i] : "",
                    defaultConfig = settings?.DefaultConfig != null && settings.DefaultConfig.Length > i ? settings.DefaultConfig[i] : "",
                    modified = calc?.IsModifiedConfigNotSave != null && calc.IsModifiedConfigNotSave.Length > i && calc.IsModifiedConfigNotSave[i],
                    effectUpdateRate = settings?.Pedal_action_fps != null && settings.Pedal_action_fps.Length > i ? (int)settings.Pedal_action_fps[i] : 30,
                    debugFlags = (_plugin.dap_config_st != null && _plugin.dap_config_st.Length > i) ? (int)_plugin.dap_config_st[i].payloadPedalConfig_.debug_flags_0 : 0,
                    autoConnect = settings?.auto_connect_flag != null && settings.auto_connect_flag.Length > i && settings.auto_connect_flag[i] != 0,
                    wirelessComm = settings?.Pedal_ESPNow_Sync_flag != null && settings.Pedal_ESPNow_Sync_flag.Length > i && settings.Pedal_ESPNow_Sync_flag[i],
                    recordTrace = calc?.dumpPedalToResponseFile != null && calc.dumpPedalToResponseFile.Length > i && calc.dumpPedalToResponseFile[i],
                    comPort = settings?.selectedComPortNames != null && settings.selectedComPortNames.Length > i ? (settings.selectedComPortNames[i] ?? "") : "",
                    serialOpen = _plugin._serialPort != null && _plugin._serialPort.Length > i && _plugin._serialPort[i] != null && _plugin._serialPort[i].IsOpen
                });
            }

            string bridgeConnText = "Disconnected";
            bool bridgeConnected = false;
            if (calc != null)
            {
                int bIdx = (int)calc.bridgeConnectionStatus;
                bridgeConnected = calc.bridgeConnectionStatus == BridgeConnectStateEnum.BRIDGE_IS_READY;
                if (PedalConstStrings.BridgeConnectState != null && bIdx >= 0 && bIdx < PedalConstStrings.BridgeConnectState.Length)
                {
                    bridgeConnText = PedalConstStrings.BridgeConnectState[bIdx];
                }
            }

            string bridgeVersion = "No data";
            if (calc?.BridgeFirmwareVersion != null && calc.BridgeFirmwareVersion.Length >= 3 && calc.BridgeFirmwareVersion[2] != 0)
            {
                bridgeVersion = string.Format("{0}.{1}.{2:D2}",
                    calc.BridgeFirmwareVersion[0],
                    calc.BridgeFirmwareVersion[1],
                    calc.BridgeFirmwareVersion[2]);
            }

            string newPluginVersion = "";
            if (calc != null && calc.versionCheck_b && calc.pluginVersionReading != null && calc.pluginVersionReading.Length > 0)
            {
                if (Version.TryParse(calc.pluginVersionReading[0], out Version latestVer) &&
                    Version.TryParse(Constants.pluginVersion, out Version curVer) &&
                    latestVer > curVer)
                {
                    newPluginVersion = calc.pluginVersionReading[0];
                }
            }

            bool wirelessBridgeOpen = (_plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen) ||
                                      (_plugin.BridgeHidService != null && _plugin.BridgeHidService.IsConnected);
            bool rudderAvailable = wirelessBridgeOpen && wpf != null &&
                wpf.IsAnyRudderPedalPairAvailable;

            return new
            {
                timestampUtc = DateTime.UtcNow,
                wpfReady = true,
                wpfOpened = wpf != null,
                currentProfile = calc?.ProfileSelected ?? "",
                accentColor = GetThemeAccentHex(),
                selectedPedal = settings != null ? (int)settings.table_selected : 1,
                rudderMode = _plugin.Rudder_status,
                rudderAvailable = rudderAvailable,
                newPluginVersion = newPluginVersion,
                hideDashboardCardImages = settings != null && settings.HideDashboardCardImages,
                bridge = new
                {
                    registered = settings != null && settings.BridgeRegistered,
                    connected = bridgeConnected,
                    connectionStatus = bridgeConnText,
                    dapProtocol = Constants.pedalConfigPayload_version,
                    pluginVersion = Constants.pluginVersion,
                    bridgeVersion = bridgeVersion,
                    outdated = FirmwareVersionCheck.IsBridgeOutdated(calc, out _),
                    hidRxRateHz = calc != null ? calc.HidRxRateHz : 0,
                    hidTxRateHz = calc != null ? calc.HidTxRateHz : 0,
                    isFanatecAndPicoSupport = settings != null && settings.IsFanatecAndPicoSupport,
                    isBridgeAutoConnect = settings != null && settings.IsBridgeAutoConnect,
                    port = settings?.ESPNow_port ?? "",
                    serialOpen = _plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen,
                    activeWifiChannel = settings != null ? (int)settings.ActiveWifiChannel : 11
                },
                pedals = pedals,
                scripts = BuildScriptsList()
            };
        }

        private object BuildScriptsPayload()
        {
            return new
            {
                timestampUtc = DateTime.UtcNow,
                pedals = BuildScriptsList()
            };
        }

        private List<object> BuildScriptsList()
        {
            var result = new List<object>(3);
            EffectPipelineEngine engine = _plugin.EffectPipelines;
            for (int pedal = 0; pedal < 3; pedal++)
            {
                var slotsOut = new List<object>();
                if (engine != null)
                {
                    List<PipelineScriptSlot> slots = engine.GetSlots(pedal);
                    for (int idx = 0; idx < slots.Count; idx++)
                    {
                        PipelineScriptSlot s = slots[idx];
                        slotsOut.Add(new
                        {
                            index = idx,
                            name = string.IsNullOrWhiteSpace(s.Name) ? ("Script " + (idx + 1)) : s.Name,
                            scriptFile = s.ScriptFile ?? "",
                            enabled = s.Enabled,
                            offsetType = s.OffsetType,
                            gain = double.IsNaN(s.Gain) || double.IsInfinity(s.Gain) ? 0.0 : s.Gain,
                            language = s.Language.ToString(),
                            script = s.Script ?? "",
                            freqScript = s.FreqScript ?? "",
                            error = engine.GetError(s) ?? "",
                            lastOutput = SanitizeDouble(engine.GetLastOutput(s))
                        });
                    }
                }
                result.Add(new
                {
                    pedal = pedal,
                    pedalName = PedalNames[pedal],
                    slots = slotsOut
                });
            }
            return result;
        }

        private object BuildProfilesPayload()
        {
            var profiles = new List<object>();
            DIY_FFB_Pedal.ProfileService ps = _plugin.ProfileServicePlugin;
            if (ps != null && ps.ProfileList != null)
            {
                foreach (ProfileListItem item in ps.ProfileList.ToArray())
                {
                    profiles.Add(new
                    {
                        name = item.FileName,
                        listName = item.ListName,
                        fullPath = item.FullPath,
                        isCurrent = item.IsCurrent,
                        isDefault = item.IsDefault
                    });
                }
            }

            return new
            {
                currentProfile = _plugin._calculations?.ProfileSelected ?? "",
                profiles = profiles
            };
        }

        private object BuildConfigsPayload()
        {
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

            return new
            {
                configs = configs
            };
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

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : -1;
            if (pedal < 0 || pedal > 2)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return;
            }

            string name = payload["name"] != null ? payload["name"].Value<string>() : null;
            string fullPath = payload["fullPath"] != null ? payload["fullPath"].Value<string>() : null;

            DIY_FFB_Pedal.ConfigListService cs = _plugin.ConfigService;
            if (cs == null || cs.ConfigList == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "ConfigService not ready" }).ConfigureAwait(false);
                return;
            }

            ConfigListItem matched = cs.ConfigList.FirstOrDefault(item =>
                (!string.IsNullOrEmpty(fullPath) && string.Equals(item.FullPath, fullPath, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(name) && string.Equals(item.FileName, name, StringComparison.OrdinalIgnoreCase)));

            if (matched == null || !File.Exists(matched.FullPath))
            {
                await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Config not found" }).ConfigureAwait(false);
                return;
            }

            Action applyAction = () =>
            {
                DAP_config_st cfg = cs.ReadConfig(matched.FullPath);
                if (_plugin.HardwareGuard != null)
                {
                    cfg = _plugin.HardwareGuard.Protect(pedal, cfg, notify: false);
                }
                _plugin.dap_config_st[pedal] = cfg;
                _plugin.SendConfigWithoutSaveToEEPROM(cfg, (byte)pedal);
                if (_plugin._calculations != null)
                {
                    _plugin._calculations.ConfigEditing[pedal] = matched.FileName;
                    _plugin._calculations.IsModifiedConfigNotSave[pedal] = false;
                }
                _plugin.ConfigLiveService?.BeginApplyConfig();
                cs.UpdateConfigLabelDefaultAndEditing();

                DIYFFBPedalControlUI wpfUi = _plugin.wpfHandle;
                if (wpfUi != null && _plugin.Settings != null && _plugin.Settings.table_selected == (uint)pedal)
                {
                    wpfUi.updateTheGuiFromConfig();
                }
            };

            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { applyAction(); tcs.TrySetResult(true); }
                    catch (Exception ex) { tcs.TrySetException(ex); }
                }));
                await tcs.Task.ConfigureAwait(false);
            }
            else
            {
                lock (_plugin.dap_config_st)
                {
                    applyAction();
                }
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal, applied = matched.FileName }).ConfigureAwait(false);
        }

        private async Task<T> RunPluginMutationAsync<T>(Func<T> action)
        {
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                TaskCompletionSource<T> tcs = new TaskCompletionSource<T>();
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

        private async Task HandleSaveConfigFileAsync(NetworkStream stream, string body)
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

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : -1;
            if (pedal < 0 || pedal > 2)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return;
            }

            DIY_FFB_Pedal.ConfigListService cs = _plugin.ConfigService;
            if (cs == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "ConfigService not ready" }).ConfigureAwait(false);
                return;
            }

            string requestedName = payload["fileName"] != null ? payload["fileName"].Value<string>() : null;
            if (string.IsNullOrWhiteSpace(requestedName))
            {
                requestedName = _plugin._calculations?.ConfigEditing != null && _plugin._calculations.ConfigEditing.Length > pedal
                    ? _plugin._calculations.ConfigEditing[pedal]
                    : null;
            }

            if (string.IsNullOrWhiteSpace(requestedName))
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "No config file name specified. Use Save As to create one." }).ConfigureAwait(false);
                return;
            }

            string savedFileName;
            try
            {
                savedFileName = await RunPluginMutationAsync(() =>
                {
                    DAP_config_st cfg = _plugin.dap_config_st[pedal];
                    if (_plugin.HardwareGuard != null)
                    {
                        cfg = _plugin.HardwareGuard.Protect(pedal, cfg, notify: false);
                    }

                    string saved = cs.SaveConfigFile(cfg, requestedName, (byte)pedal);
                    cfg.payloadPedalConfig_.configHash_u32 = cs.ConfigHashMap.Fnv1aHash(saved);
                    cfg.payloadHeader_.PedalTag = (byte)pedal;
                    cfg.payloadHeader_.storeToEeprom = 0;
                    cfg.payloadPedalConfig_.pedal_type = (byte)pedal;

                    _plugin.dap_config_st[pedal] = cfg;
                    _plugin.SendConfigWithoutSaveToEEPROM(cfg, (byte)pedal);

                    if (_plugin._calculations != null)
                    {
                        _plugin._calculations.ConfigEditing[pedal] = saved;
                        _plugin._calculations.IsModifiedConfigNotSave[pedal] = false;
                    }
                    cs.UpdateConfigLabelDefaultAndEditing();

                    DIYFFBPedalControlUI wpfUi = _plugin.wpfHandle;
                    if (wpfUi != null && _plugin.Settings != null && _plugin.Settings.table_selected == (uint)pedal)
                    {
                        wpfUi.updateTheGuiFromConfig();
                    }

                    return saved;
                }).ConfigureAwait(false);
            }
            catch (ArgumentException ex)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = ex.Message }).ConfigureAwait(false);
                return;
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal, saved = savedFileName }).ConfigureAwait(false);
        }

        private async Task HandleSetStartupConfigAsync(NetworkStream stream, string body)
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

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : -1;
            if (pedal < 0 || pedal > 2)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return;
            }

            DIY_FFB_Pedal.ConfigListService cs = _plugin.ConfigService;
            if (cs == null || cs.ConfigList == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "ConfigService not ready" }).ConfigureAwait(false);
                return;
            }

            string targetName = payload["fileName"] != null ? payload["fileName"].Value<string>() : null;
            if (string.IsNullOrWhiteSpace(targetName))
            {
                targetName = _plugin._calculations?.ConfigEditing != null && _plugin._calculations.ConfigEditing.Length > pedal
                    ? _plugin._calculations.ConfigEditing[pedal]
                    : null;
            }

            if (string.IsNullOrWhiteSpace(targetName))
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "No config file selected to save to the pedal." }).ConfigureAwait(false);
                return;
            }

            if (_plugin._calculations?.IsModifiedConfigNotSave != null &&
                _plugin._calculations.IsModifiedConfigNotSave.Length > pedal &&
                _plugin._calculations.IsModifiedConfigNotSave[pedal])
            {
                await WriteJsonResponseAsync(stream, 409, "Conflict", new { error = "Unsaved changes detected. Please overwrite current config or Save As before saving to the pedal." }).ConfigureAwait(false);
                return;
            }

            bool saveBeforeStartup = payload["saveFirst"] != null && payload["saveFirst"].Value<bool>();

            string startupFileName;
            try
            {
                startupFileName = await RunPluginMutationAsync(() =>
                {
                    DAP_config_st cfg = _plugin.dap_config_st[pedal];
                    if (_plugin.HardwareGuard != null)
                    {
                        cfg = _plugin.HardwareGuard.Protect(pedal, cfg, notify: false);
                    }

                    string resolvedName;
                    if (saveBeforeStartup)
                    {
                        resolvedName = cs.SaveConfigFile(cfg, targetName, (byte)pedal);
                        if (_plugin._calculations != null)
                        {
                            _plugin._calculations.ConfigEditing[pedal] = resolvedName;
                            _plugin._calculations.IsModifiedConfigNotSave[pedal] = false;
                        }
                    }
                    else
                    {
                        ConfigListItem matched = cs.ConfigList.FirstOrDefault(item =>
                            string.Equals(item.FileName, targetName, StringComparison.OrdinalIgnoreCase));
                        if (matched == null || !File.Exists(matched.FullPath))
                        {
                            throw new FileNotFoundException("Config file not found: " + targetName);
                        }
                        cfg = cs.ReadConfig(matched.FullPath);
                        if (_plugin.HardwareGuard != null)
                        {
                            cfg = _plugin.HardwareGuard.Protect(pedal, cfg, notify: false);
                        }
                        resolvedName = matched.FileName;
                    }

                    if (_plugin.Settings?.DefaultConfig != null && _plugin.Settings.DefaultConfig.Length > pedal)
                    {
                        _plugin.Settings.DefaultConfig[pedal] = resolvedName;
                    }

                    cfg.payloadHeader_.PedalTag = (byte)pedal;
                    cfg.payloadHeader_.storeToEeprom = 1;
                    cfg.payloadPedalConfig_.pedal_type = (byte)pedal;
                    cfg.payloadPedalConfig_.configHash_u32 = cs.ConfigHashMap.Fnv1aHash(resolvedName);
                    ApplyConfigChecksum(ref cfg);

                    _plugin.dap_config_st[pedal] = cfg;
                    _plugin.SendConfig(cfg, (byte)pedal);
                    cs.UpdateConfigLabelDefaultAndEditing();

                    DIYFFBPedalControlUI wpfUi = _plugin.wpfHandle;
                    if (wpfUi != null && _plugin.Settings != null && _plugin.Settings.table_selected == (uint)pedal)
                    {
                        wpfUi.updateTheGuiFromConfig();
                    }

                    return resolvedName;
                }).ConfigureAwait(false);
            }
            catch (FileNotFoundException ex)
            {
                await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = ex.Message }).ConfigureAwait(false);
                return;
            }
            catch (ArgumentException ex)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = ex.Message }).ConfigureAwait(false);
                return;
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal, startup = startupFileName }).ConfigureAwait(false);
        }

        private unsafe void ApplyConfigChecksum(ref DAP_config_st cfg)
        {
            cfg.payloadHeader_.startOfFrame0_u8 = _plugin.STARTOFFRAMCHAR[0];
            cfg.payloadHeader_.startOfFrame1_u8 = _plugin.STARTOFFRAMCHAR[1];
            cfg.payloadFooter_.enfOfFrame0_u8 = _plugin.ENDOFFRAMCHAR[0];
            cfg.payloadFooter_.enfOfFrame1_u8 = _plugin.ENDOFFRAMCHAR[1];
            cfg.payloadHeader_.payloadType = (byte)Constants.pedalConfigPayload_type;
            cfg.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            fixed (DAP_config_st* v = &cfg)
            {
                byte* p = (byte*)v;
                cfg.payloadFooter_.checkSum = _plugin.checksumCalc(p, sizeof(payloadHeader) + sizeof(payloadPedalConfig));
            }
        }

        private async Task HandleGetConfigAsync(NetworkStream stream, HttpReq req)
        {
            int pedal;
            if (!TryParsePedalParam(req, out pedal))
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return;
            }

            DAP_config_st cfg = _plugin.dap_config_st[pedal];
            await WriteJsonResponseAsync(stream, 200, "OK", ConfigToDto(pedal, cfg)).ConfigureAwait(false);
        }

        private async Task HandlePostConfigAsync(NetworkStream stream, HttpReq req)
        {
            int pedal;
            if (!TryParsePedalParam(req, out pedal))
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return;
            }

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

            Func<object> applyConfig = () =>
            {
                DAP_config_st cfg = _plugin.dap_config_st[pedal];
                bool kinematicsModified;
                ApplyDtoToConfig(pedal, payload, ref cfg, out kinematicsModified);

                if (kinematicsModified && _plugin.HardwareGuard != null)
                {
                    _plugin.HardwareGuard.Capture(pedal, cfg);
                }
                else if (_plugin.HardwareGuard != null)
                {
                    cfg = _plugin.HardwareGuard.Protect(pedal, cfg, notify: false);
                }

                _plugin.dap_config_st[pedal] = cfg;

                bool saveToEeprom = payload["saveToEeprom"] != null && payload["saveToEeprom"].Value<bool>();
                if (saveToEeprom)
                {
                    _plugin.SendConfig(cfg, (byte)pedal);
                    if (_plugin._calculations != null) _plugin._calculations.IsModifiedConfigNotSave[pedal] = false;
                }
                else
                {
                    _plugin.ConfigLiveService?.QueueDirect((byte)pedal, cfg);
                    if (_plugin._calculations != null) _plugin._calculations.IsModifiedConfigNotSave[pedal] = true;
                }

                DIYFFBPedalControlUI wpfUi = _plugin.wpfHandle;
                if (wpfUi != null && _plugin.Settings != null && _plugin.Settings.table_selected == (uint)pedal)
                {
                    wpfUi.updateTheGuiFromConfig();
                }

                return ConfigToDto(pedal, cfg);
            };

            object result;
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                TaskCompletionSource<object> tcs = new TaskCompletionSource<object>();
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { tcs.TrySetResult(applyConfig()); }
                    catch (Exception ex) { tcs.TrySetException(ex); }
                }));
                result = await tcs.Task.ConfigureAwait(false);
            }
            else
            {
                lock (_plugin.dap_config_st)
                {
                    result = applyConfig();
                }
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, config = result }).ConfigureAwait(false);
        }

        private async Task HandleApplyProfileAsync(NetworkStream stream, string body)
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

            string name = payload["name"] != null ? payload["name"].Value<string>() : null;
            string fullPath = payload["fullPath"] != null ? payload["fullPath"].Value<string>() : null;

            DIY_FFB_Pedal.ProfileService ps = _plugin.ProfileServicePlugin;
            if (ps == null || ps.ProfileList == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "ProfileService not ready" }).ConfigureAwait(false);
                return;
            }

            ProfileListItem matched = ps.ProfileList.FirstOrDefault(item =>
                (!string.IsNullOrEmpty(fullPath) && string.Equals(item.FullPath, fullPath, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(name) && string.Equals(item.FileName, name, StringComparison.OrdinalIgnoreCase)));

            if (matched == null)
            {
                await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Profile not found" }).ConfigureAwait(false);
                return;
            }

            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        ps.ApplyProfile(matched.FullPath);
                        if (_plugin._calculations != null)
                        {
                            _plugin._calculations.ProfileSelected = matched.FileName;
                            _plugin._calculations.ProfileEditing = matched.FileName;
                        }
                        wpf.SystemProfile_TabNew?.ApplyProfileOnUiWithPath(matched.FullPath);
                        wpf.updateTheGuiFromConfig();
                        tcs.TrySetResult(true);
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                    }
                }));
                await tcs.Task.ConfigureAwait(false);
            }
            else
            {
                ps.ApplyProfile(matched.FullPath);
                if (_plugin._calculations != null)
                {
                    _plugin._calculations.ProfileSelected = matched.FileName;
                    _plugin._calculations.ProfileEditing = matched.FileName;
                }
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, applied = matched.FileName }).ConfigureAwait(false);
        }

        private async Task HandleToggleScriptAsync(NetworkStream stream, string body)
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

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : -1;
            int index = payload["index"] != null ? payload["index"].Value<int>() : -1;
            if (pedal < 0 || pedal > 2 || index < 0)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal or slot index" }).ConfigureAwait(false);
                return;
            }

            EffectPipelineEngine engine = _plugin.EffectPipelines;
            if (engine == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "EffectPipelineEngine not ready" }).ConfigureAwait(false);
                return;
            }

            List<PipelineScriptSlot> slots = engine.GetSlots(pedal);
            if (index >= slots.Count)
            {
                await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Script slot not found" }).ConfigureAwait(false);
                return;
            }

            PipelineScriptSlot slot = slots[index];
            if (payload["enabled"] != null) slot.Enabled = payload["enabled"].Value<bool>();
            if (payload["gain"] != null) slot.Gain = Math.Max(0.0, Math.Min(10.0, payload["gain"].Value<double>()));

            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (_plugin.Settings != null && _plugin.Settings.table_selected == (uint)pedal)
                        {
                            wpf.updateTheGuiFromConfig();
                        }
                    }
                    catch { }
                }));
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new
            {
                ok = true,
                pedal = pedal,
                index = index,
                enabled = slot.Enabled,
                gain = slot.Gain
            }).ConfigureAwait(false);
        }

        private object BuildScriptLibraryPayload()
        {
            List<string> errors;
            List<EffectPreset> presets = EffectPresetFiles.Load(out errors);
            var list = new List<object>();
            if (presets != null)
            {
                foreach (EffectPreset p in presets)
                {
                    list.Add(new
                    {
                        fileName = EffectPresetFiles.FileName(p),
                        name = p.Name ?? "",
                        category = p.Category ?? "",
                        description = p.Description ?? "",
                        suggestedPedal = p.SuggestedPedal,
                        offsetType = (byte)p.OffsetType,
                        language = p.Language.ToString()
                    });
                }
            }
            return new { presets = list };
        }

        private void NotifyWpfScriptChanged(int pedal)
        {
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (_plugin.Settings != null && _plugin.Settings.table_selected == (uint)pedal)
                        {
                            wpf.updateTheGuiFromConfig();
                        }
                    }
                    catch { }
                }));
            }
        }

        private async Task HandleMountScriptAsync(NetworkStream stream, string body)
        {
            JObject payload;
            try { payload = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body); }
            catch (Exception ex)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid JSON: " + ex.Message }).ConfigureAwait(false);
                return;
            }

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : -1;
            if (pedal < 0 || pedal > 2)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter" }).ConfigureAwait(false);
                return;
            }

            EffectPipelineEngine engine = _plugin.EffectPipelines;
            if (engine == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "EffectPipelineEngine not ready" }).ConfigureAwait(false);
                return;
            }

            var template = new PipelineScriptSlot { Pedal = pedal, Enabled = true, Gain = 1.0 };
            string fileName = payload["fileName"] != null ? payload["fileName"].Value<string>() : null;
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                EffectPreset preset = EffectPresetFiles.FindByFileName(fileName);
                if (preset == null)
                {
                    await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Script preset not found: " + fileName }).ConfigureAwait(false);
                    return;
                }
                template.ApplyFromPreset(preset);
            }
            else
            {
                template.Name = payload["name"] != null ? payload["name"].Value<string>() : "Custom Script";
                template.Language = PipelineScriptLanguage.JavaScript;
                template.OffsetType = (byte)EffectPipelineOffsetType.Angle_deg;
                template.Script = "return 0;";
            }

            if (payload["enabled"] != null) template.Enabled = payload["enabled"].Value<bool>();

            PipelineScriptSlot added = await RunPluginMutationAsync(() =>
            {
                PipelineScriptSlot s = engine.AddSlot(pedal, template);
                return s;
            }).ConfigureAwait(false);

            NotifyWpfScriptChanged(pedal);
            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal, name = added?.Name ?? "" }).ConfigureAwait(false);
        }

        private async Task HandleUnmountScriptAsync(NetworkStream stream, string body)
        {
            JObject payload;
            try { payload = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body); }
            catch (Exception ex)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid JSON: " + ex.Message }).ConfigureAwait(false);
                return;
            }

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : -1;
            int index = payload["index"] != null ? payload["index"].Value<int>() : -1;
            if (pedal < 0 || pedal > 2 || index < 0)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal or slot index" }).ConfigureAwait(false);
                return;
            }

            EffectPipelineEngine engine = _plugin.EffectPipelines;
            if (engine == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "EffectPipelineEngine not ready" }).ConfigureAwait(false);
                return;
            }

            bool removed = await RunPluginMutationAsync(() =>
            {
                List<PipelineScriptSlot> slots = engine.GetSlots(pedal);
                if (index < 0 || index >= slots.Count) return false;
                engine.RemoveSlot(slots[index]);
                return true;
            }).ConfigureAwait(false);

            if (!removed)
            {
                await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Script slot not found" }).ConfigureAwait(false);
                return;
            }

            NotifyWpfScriptChanged(pedal);
            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal, index = index }).ConfigureAwait(false);
        }

        private async Task HandleUpdateScriptAsync(NetworkStream stream, string body)
        {
            JObject payload;
            try { payload = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body); }
            catch (Exception ex)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid JSON: " + ex.Message }).ConfigureAwait(false);
                return;
            }

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : -1;
            int index = payload["index"] != null ? payload["index"].Value<int>() : -1;
            if (pedal < 0 || pedal > 2 || index < 0)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal or slot index" }).ConfigureAwait(false);
                return;
            }

            EffectPipelineEngine engine = _plugin.EffectPipelines;
            if (engine == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "EffectPipelineEngine not ready" }).ConfigureAwait(false);
                return;
            }

            bool saveToFile = payload["saveToFile"] != null && payload["saveToFile"].Value<bool>();

            string savedFileName = null;
            bool found = await RunPluginMutationAsync(() =>
            {
                List<PipelineScriptSlot> slots = engine.GetSlots(pedal);
                if (index < 0 || index >= slots.Count) return false;
                PipelineScriptSlot slot = slots[index];

                if (payload["name"] != null) slot.Name = payload["name"].Value<string>() ?? "";
                if (payload["enabled"] != null) slot.Enabled = payload["enabled"].Value<bool>();
                if (payload["gain"] != null) slot.Gain = Math.Max(0.0, Math.Min(10.0, payload["gain"].Value<double>()));
                if (payload["offsetType"] != null) slot.OffsetType = ClampByte(payload["offsetType"].Value<int>(), 0, 3);
                if (payload["language"] != null)
                {
                    string langStr = payload["language"].Value<string>();
                    PipelineScriptLanguage parsedLang;
                    if (Enum.TryParse(langStr, true, out parsedLang)) slot.Language = parsedLang;
                }
                if (payload["script"] != null) slot.Script = payload["script"].Value<string>() ?? "";
                if (payload["freqScript"] != null) slot.FreqScript = payload["freqScript"].Value<string>() ?? "";

                if (saveToFile)
                {
                    var preset = new EffectPreset
                    {
                        Category = "Custom",
                        Name = string.IsNullOrWhiteSpace(slot.Name) ? "CustomScript" : slot.Name.Trim(),
                        SuggestedPedal = pedal,
                        OffsetType = (EffectPipelineOffsetType)slot.OffsetType,
                        Language = slot.Language,
                        Script = slot.Script ?? "",
                        FreqScript = slot.FreqScript ?? ""
                    };
                    savedFileName = EffectPresetFiles.SaveUserPreset(preset, string.IsNullOrWhiteSpace(slot.ScriptFile) ? null : slot.ScriptFile);
                    slot.ScriptFile = savedFileName;
                    engine.ReloadFromPresetFile(savedFileName, preset);
                }

                return true;
            }).ConfigureAwait(false);

            if (!found)
            {
                await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Script slot not found" }).ConfigureAwait(false);
                return;
            }

            NotifyWpfScriptChanged(pedal);
            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal, index = index, scriptFile = savedFileName ?? "" }).ConfigureAwait(false);
        }

        private async Task HandleTestScriptAsync(NetworkStream stream, string body)
        {
            JObject payload;
            try { payload = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body); }
            catch (Exception ex)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid JSON: " + ex.Message }).ConfigureAwait(false);
                return;
            }

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : 1;
            if (pedal < 0 || pedal > 2) pedal = 1;

            EffectPipelineEngine engine = _plugin.EffectPipelines;
            if (engine == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "EffectPipelineEngine not ready" }).ConfigureAwait(false);
                return;
            }

            var testSlot = new PipelineScriptSlot
            {
                Pedal = pedal,
                Enabled = true,
                Gain = payload["gain"] != null ? Math.Max(0.0, Math.Min(10.0, payload["gain"].Value<double>())) : 1.0,
                OffsetType = payload["offsetType"] != null ? ClampByte(payload["offsetType"].Value<int>(), 0, 3) : (byte)EffectPipelineOffsetType.Angle_deg,
                Script = payload["script"] != null ? (payload["script"].Value<string>() ?? "") : "",
                FreqScript = payload["freqScript"] != null ? (payload["freqScript"].Value<string>() ?? "") : ""
            };
            if (payload["language"] != null)
            {
                PipelineScriptLanguage parsedLang;
                if (Enum.TryParse(payload["language"].Value<string>(), true, out parsedLang))
                {
                    testSlot.Language = parsedLang;
                }
            }

            string result = engine.TestScript(testSlot, _plugin.PluginManager);
            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, output = result ?? "" }).ConfigureAwait(false);
        }

        private async Task<int> ParsePedalIndexOrSendErrorAsync(NetworkStream stream, HttpReq req)
        {
            int pedal = -1;
            if (!string.IsNullOrWhiteSpace(req.Body))
            {
                try
                {
                    JObject payload = JObject.Parse(req.Body);
                    if (payload["pedal"] != null) pedal = payload["pedal"].Value<int>();
                }
                catch (Exception ex)
                {
                    await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid JSON: " + ex.Message }).ConfigureAwait(false);
                    return -1;
                }
            }
            if (pedal < 0 && !TryParsePedalParam(req, out pedal))
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return -1;
            }
            if (pedal < 0 || pedal > 2)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return -1;
            }
            return pedal;
        }

        private async Task HandleRestartPedalAsync(NetworkStream stream, HttpReq req)
        {
            int pedal = await ParsePedalIndexOrSendErrorAsync(stream, req).ConfigureAwait(false);
            if (pedal < 0) return;

            DAP_action_st tmp = default(DAP_action_st);
            tmp.payloadPedalAction_.system_action_u8 = (byte)PedalSystemAction.PEDAL_RESTART;
            _plugin.SendPedalAction(tmp, (byte)pedal);

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal, pedalName = PedalNames[pedal] }).ConfigureAwait(false);
        }

        private async Task HandlePrintPedalInfoAsync(NetworkStream stream, HttpReq req)
        {
            int pedal = await ParsePedalIndexOrSendErrorAsync(stream, req).ConfigureAwait(false);
            if (pedal < 0) return;

            if (_plugin._calculations != null)
            {
                _plugin._calculations.WebSerialLogEnabled = true;
            }

            DAP_action_st tmp = default(DAP_action_st);
            tmp.payloadPedalAction_.system_action_u8 = (byte)PedalSystemAction.PRINT_PEDAL_INFO;
            bool sent = _plugin.SendPedalAction(tmp, (byte)pedal);
            if (!sent)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { ok = false, error = PedalNames[pedal] + " pedal is not connected" }).ConfigureAwait(false);
                return;
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal, pedalName = PedalNames[pedal] }).ConfigureAwait(false);
        }

        private async Task HandlePedalBootloaderAsync(NetworkStream stream, HttpReq req)
        {
            int pedal = await ParsePedalIndexOrSendErrorAsync(stream, req).ConfigureAwait(false);
            if (pedal < 0) return;

            DAP_action_ota_st tmp = default(DAP_action_ota_st);
            tmp.payloadOtaInfo_.SSID_Length = 1;
            tmp.payloadOtaInfo_.PASS_Length = 1;
            tmp.payloadOtaInfo_.device_ID = (byte)pedal;
            tmp.payloadHeader_.payloadType = (byte)Constants.OtaPayloadType;
            tmp.payloadHeader_.startOfFrame0_u8 = _plugin.STARTOFFRAMCHAR[0];
            tmp.payloadHeader_.startOfFrame1_u8 = _plugin.STARTOFFRAMCHAR[1];
            tmp.payloadFooter_.enfOfFrame0_u8 = _plugin.ENDOFFRAMCHAR[0];
            tmp.payloadFooter_.enfOfFrame1_u8 = _plugin.ENDOFFRAMCHAR[1];
            tmp.payloadOtaInfo_.ota_action = (byte)otaAction.OTA_ACTION_ESP_BOOT_INTO_DOWNLOAD_MODE;

            _plugin.SendOTAActionPedal(tmp, (byte)pedal);

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal, pedalName = PedalNames[pedal] }).ConfigureAwait(false);
        }

        private async Task HandleGetPedalSerialLogAsync(NetworkStream stream)
        {
            bool autoClear = _plugin.Settings != null && _plugin.Settings.Serial_auto_clean;
            string text = "";
            if (_plugin._calculations != null)
            {
                _plugin._calculations.WebSerialLogEnabled = true;
                text = _plugin._calculations.GetPedalSerialLog();
            }
            await WriteJsonResponseAsync(stream, 200, "OK", new { autoClear = autoClear, text = text }).ConfigureAwait(false);
        }

        private async Task HandleClearPedalSerialLogAsync(NetworkStream stream)
        {
            _plugin._calculations?.ClearPedalSerialLog();
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null && wpf._serial_monitor_window != null)
            {
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { wpf._serial_monitor_window?.TextBox_SerialMonitor?.Clear(); } catch { }
                }));
            }
            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true }).ConfigureAwait(false);
        }

        private async Task HandleSetPedalSerialLogActiveAsync(NetworkStream stream, string body)
        {
            bool active = false;
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    JObject payload = JObject.Parse(body);
                    if (payload["active"] != null) active = payload["active"].Value<bool>();
                }
                catch { }
            }
            if (_plugin._calculations != null) _plugin._calculations.WebSerialLogEnabled = active;
            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, active = active }).ConfigureAwait(false);
        }

        private async Task HandleSetPedalSerialLogSettingsAsync(NetworkStream stream, string body)
        {
            try
            {
                JObject payload = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body);
                if (payload["autoClear"] != null && _plugin.Settings != null)
                {
                    _plugin.Settings.Serial_auto_clean = payload["autoClear"].Value<bool>();
                }
                await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, autoClear = _plugin.Settings != null && _plugin.Settings.Serial_auto_clean }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = ex.Message }).ConfigureAwait(false);
            }
        }

        private async Task HandleGetFirmwareManifestAsync(NetworkStream stream)
        {
            var boards = new List<object>();
            try
            {
                Assembly assembly = Assembly.GetExecutingAssembly();
                using (Stream res = assembly.GetManifestResourceStream("DiyFfbPedal.Resources.Firmware.manifest.txt"))
                {
                    if (res != null)
                    {
                        using (StreamReader reader = new StreamReader(res))
                        {
                            string line;
                            while ((line = reader.ReadLine()) != null)
                            {
                                line = line.Trim();
                                if (!string.IsNullOrEmpty(line))
                                {
                                    boards.Add(new { id = line, label = line.Replace("_", " ") });
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            string ssid = _plugin.Settings?.SSID_string ?? "";
            string pass = _plugin.Settings?.PASS_string ?? "";
            await WriteJsonResponseAsync(stream, 200, "OK", new { boards = boards, ssid = ssid, pass = pass }).ConfigureAwait(false);
        }

        private async Task HandleGetFirmwarePortsAsync(NetworkStream stream)
        {
            var ports = ComPortHelper.GetPresentPorts(forceRefresh: true)
                .Select(p => new { port = p.ComPortName, displayName = ComPortHelper.DisplayName(p) })
                .ToList();
            await WriteJsonResponseAsync(stream, 200, "OK", new { ports = ports }).ConfigureAwait(false);
        }

        private void AppendOtaLog(string line)
        {
            lock (_otaJobLock)
            {
                _otaLog.AppendLine(line);
            }
        }

        private void AppendUsbLog(string line)
        {
            lock (_usbJobLock)
            {
                _usbLog.AppendLine(line);
            }
        }

        private static string ExtractEmbeddedFirmwareFile(string tempRootName, string boardFolder, string fileName)
        {
            string resourceName = $"DiyFfbPedal.Resources.Firmware.{boardFolder}.{fileName}";
            string tempDir = Path.Combine(Path.GetTempPath(), tempRootName, boardFolder);
            Directory.CreateDirectory(tempDir);
            string outPath = Path.Combine(tempDir, fileName);

            Assembly assembly = Assembly.GetExecutingAssembly();
            using (Stream stream = assembly.GetManifestResourceStream(resourceName))
            {
                if (stream == null) throw new FileNotFoundException($"Resource {resourceName} not found.");
                using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
                {
                    stream.CopyTo(fs);
                }
            }
            return outPath;
        }

        private static string ExtractEspotaExe()
        {
            string outPath = Path.Combine(Path.GetTempPath(), "espota_simhub.exe");
            if (!File.Exists(outPath))
            {
                Assembly assembly = Assembly.GetExecutingAssembly();
                using (Stream stream = assembly.GetManifestResourceStream("DiyFfbPedal.Resources.espota.exe"))
                {
                    if (stream == null) throw new FileNotFoundException("espota.exe not found in resources.");
                    using (FileStream fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
                    {
                        stream.CopyTo(fs);
                    }
                }
            }
            return outPath;
        }

        private static async Task<string> ResolveMdnsIpv4ForOtaAsync(string hostname)
        {
            try
            {
                List<byte> query = new List<byte> { 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
                foreach (string part in hostname.Split('.'))
                {
                    query.Add((byte)part.Length);
                    query.AddRange(Encoding.ASCII.GetBytes(part));
                }
                query.Add(0x00);
                query.AddRange(new byte[] { 0x00, 0x01, 0x00, 0x01 });
                byte[] req = query.ToArray();
                IPEndPoint mcastEp = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);

                var udpClients = new List<UdpClient>();
                foreach (NetworkInterface iface in NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
                {
                    IPInterfaceProperties props = iface.GetIPProperties();
                    if (props.GetIPv4Properties() == null) continue;
                    foreach (UnicastIPAddressInformation ip in props.UnicastAddresses)
                    {
                        if (ip.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            try
                            {
                                var udp = new UdpClient();
                                udp.Client.Bind(new IPEndPoint(ip.Address, 0));
                                udp.JoinMulticastGroup(IPAddress.Parse("224.0.0.251"), ip.Address);
                                udpClients.Add(udp);
                            }
                            catch { }
                        }
                    }
                }
                if (udpClients.Count == 0)
                {
                    var udp = new UdpClient();
                    udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
                    udpClients.Add(udp);
                }

                DateTime start = DateTime.UtcNow;
                while ((DateTime.UtcNow - start).TotalMilliseconds < 15000)
                {
                    var receiveTasks = new List<Task<UdpReceiveResult>>();
                    foreach (UdpClient udp in udpClients)
                    {
                        try
                        {
                            udp.Send(req, req.Length, mcastEp);
                            receiveTasks.Add(udp.ReceiveAsync());
                        }
                        catch { }
                    }
                    if (receiveTasks.Count > 0)
                    {
                        Task completed = await Task.WhenAny(Task.WhenAny(receiveTasks), Task.Delay(2000)).ConfigureAwait(false);
                        if (completed is Task<Task<UdpReceiveResult>> wrapped)
                        {
                            UdpReceiveResult result = await wrapped.Result.ConfigureAwait(false);
                            byte[] res = result.Buffer;
                            for (int i = 0; i < res.Length - 13; i++)
                            {
                                if (res[i] == 0x00 && res[i + 1] == 0x01 &&
                                    (res[i + 2] == 0x00 || res[i + 2] == 0x80) && res[i + 3] == 0x01 &&
                                    res[i + 8] == 0x00 && res[i + 9] == 0x04)
                                {
                                    foreach (UdpClient c in udpClients) { try { c.Close(); } catch { } }
                                    return $"{res[i + 10]}.{res[i + 11]}.{res[i + 12]}.{res[i + 13]}";
                                }
                            }
                        }
                    }
                }
                foreach (UdpClient c in udpClients) { try { c.Close(); } catch { } }
            }
            catch { }

            try
            {
                IPHostEntry hostEntry = await Dns.GetHostEntryAsync(hostname).ConfigureAwait(false);
                IPAddress ip = hostEntry.AddressList.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (ip != null) return ip.ToString();
            }
            catch { }
            return null;
        }

        private async Task HandleStartOtaAsync(NetworkStream stream, string body)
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

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : -1;
            if (pedal < 0 || pedal > 2)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return;
            }

            string board = payload["board"] != null ? payload["board"].Value<string>() : "";
            string hostname = payload["hostname"] != null ? payload["hostname"].Value<string>().Trim() : "";
            string ssid = payload["ssid"] != null ? payload["ssid"].Value<string>() : "";
            string pass = payload["pass"] != null ? payload["pass"].Value<string>() : "";
            string customBinBase64 = payload["firmwareBase64"] != null ? payload["firmwareBase64"].Value<string>() : null;

            if (string.IsNullOrWhiteSpace(board))
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Firmware selection is required." }).ConfigureAwait(false);
                return;
            }
            if (ssid.Length > 64 || pass.Length > 64)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "SSID and password must be at most 64 characters." }).ConfigureAwait(false);
                return;
            }
            if (board == "CUSTOM_LOCAL" && string.IsNullOrEmpty(customBinBase64))
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Custom firmware .bin file is required." }).ConfigureAwait(false);
                return;
            }

            lock (_otaJobLock)
            {
                if (_otaRunning)
                {
                    // Return busy synchronously after releasing lock
                    goto Busy;
                }
                _otaRunning = true;
                _otaSuccess = null;
                _otaLog.Clear();
            }

            if (_plugin.Settings != null)
            {
                _plugin.Settings.SSID_string = ssid;
                _plugin.Settings.PASS_string = pass;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    bool isPioMode = board == "PLATFORMIO_OTA";
                    AppendOtaLog("Sending OTA Wake-Up command incl. WiFi data to the pedal...");
                    unsafe
                    {
                        DAP_action_ota_st tmp = default(DAP_action_ota_st);
                        tmp.payloadOtaInfo_.ota_action = isPioMode
                            ? (byte)otaAction.OTA_ACTION_FLASH_FROM_PIO
                            : (byte)otaAction.OTA_ACTION_FLASH_FROM_PLUGIN_OTA;
                        tmp.payloadOtaInfo_.mode_select = 1;
                        tmp.payloadOtaInfo_.SSID_Length = (byte)ssid.Length;
                        tmp.payloadOtaInfo_.PASS_Length = (byte)pass.Length;
                        tmp.payloadOtaInfo_.device_ID = (byte)pedal;
                        tmp.payloadHeader_.payloadType = (byte)Constants.OtaPayloadType;
                        tmp.payloadHeader_.startOfFrame0_u8 = _plugin.STARTOFFRAMCHAR[0];
                        tmp.payloadHeader_.startOfFrame1_u8 = _plugin.STARTOFFRAMCHAR[1];
                        tmp.payloadFooter_.enfOfFrame0_u8 = _plugin.ENDOFFRAMCHAR[0];
                        tmp.payloadFooter_.enfOfFrame1_u8 = _plugin.ENDOFFRAMCHAR[1];

                        byte[] arrSsid = Encoding.ASCII.GetBytes(ssid);
                        for (int i = 0; i < arrSsid.Length; i++) tmp.payloadOtaInfo_.WIFI_SSID[i] = arrSsid[i];
                        byte[] arrPass = Encoding.ASCII.GetBytes(pass);
                        for (int i = 0; i < arrPass.Length; i++) tmp.payloadOtaInfo_.WIFI_PASS[i] = arrPass[i];

                        _plugin.SendOTAActionPedal(tmp, (byte)pedal);
                    }

                    if (isPioMode)
                    {
                        AppendOtaLog("Pedal instructed to enter PlatformIO OTA mode.");
                        AppendOtaLog("mDNS Hostname: pedal_ota.local");
                        AppendOtaLog("You can now run 'pio run -t upload' in PlatformIO / VSCode!");
                        lock (_otaJobLock) { _otaSuccess = true; }
                        return;
                    }

                    AppendOtaLog("Waiting for WiFi connection and initialization of OTA mode on ESP32 (5 seconds)...");
                    await Task.Delay(5000).ConfigureAwait(false);

                    string firmwarePath;
                    if (board == "CUSTOM_LOCAL")
                    {
                        string tempDir = Path.Combine(Path.GetTempPath(), "SimHub_DIY_Pedal_OTA_Flasher", "WebCustom");
                        Directory.CreateDirectory(tempDir);
                        firmwarePath = Path.Combine(tempDir, "firmware.bin");
                        File.WriteAllBytes(firmwarePath, Convert.FromBase64String(customBinBase64));
                    }
                    else
                    {
                        AppendOtaLog($"Extracting {board} firmware.bin...");
                        firmwarePath = ExtractEmbeddedFirmwareFile("SimHub_DIY_Pedal_OTA_Flasher", board, "firmware.bin");
                    }

                    string espotaPath = ExtractEspotaExe();
                    AppendOtaLog($"Starting upload via WiFi to {hostname}...");
                    string resolvedIp = hostname;
                    if (hostname.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
                    {
                        AppendOtaLog($"Sending mDNS request to 224.0.0.251:5353 for {hostname}...");
                        string foundIp = await ResolveMdnsIpv4ForOtaAsync(hostname).ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(foundIp))
                        {
                            resolvedIp = foundIp;
                            AppendOtaLog($"Successfully resolved to IP: {resolvedIp}");
                        }
                        else
                        {
                            AppendOtaLog("Warning: Could not resolve .local name. ESP32 not found on network.");
                        }
                    }

                    var psi = new ProcessStartInfo
                    {
                        FileName = espotaPath,
                        Arguments = $"-i {resolvedIp} -p 3232 -f \"{firmwarePath}\"",
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (var process = new Process { StartInfo = psi })
                    {
                        process.OutputDataReceived += (s, ev) => { if (ev.Data != null) AppendOtaLog(ev.Data); };
                        process.ErrorDataReceived += (s, ev) => { if (ev.Data != null) AppendOtaLog(ev.Data); };
                        process.Start();
                        process.BeginOutputReadLine();
                        process.BeginErrorReadLine();
                        await Task.Run(() => process.WaitForExit()).ConfigureAwait(false);

                        bool ok = process.ExitCode == 0;
                        AppendOtaLog(ok ? "WiFi Update successful!" : $"OTA Update failed (exit code {process.ExitCode}).");
                        lock (_otaJobLock) { _otaSuccess = ok; }
                    }
                }
                catch (Exception ex)
                {
                    AppendOtaLog("ERROR: " + ex.Message);
                    lock (_otaJobLock) { _otaSuccess = false; }
                }
                finally
                {
                    lock (_otaJobLock) { _otaRunning = false; }
                }
            });

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true }).ConfigureAwait(false);
            return;

        Busy:
            await WriteJsonResponseAsync(stream, 409, "Conflict", new { error = "An OTA update is already in progress." }).ConfigureAwait(false);
        }

        private async Task HandleGetOtaStatusAsync(NetworkStream stream)
        {
            bool running;
            bool? success;
            string log;
            lock (_otaJobLock)
            {
                running = _otaRunning;
                success = _otaSuccess;
                log = _otaLog.ToString();
            }
            await WriteJsonResponseAsync(stream, 200, "OK", new { running = running, success = success, log = log }).ConfigureAwait(false);
        }

        private void ForceDisconnectSerialPort(string targetPort)
        {
            for (int i = 0; i < 3; i++)
            {
                if (_plugin._serialPort != null && _plugin._serialPort[i] != null &&
                    _plugin._serialPort[i].IsOpen &&
                    string.Equals(_plugin._serialPort[i].PortName, targetPort, StringComparison.OrdinalIgnoreCase))
                {
                    try { _plugin.wpfHandle?.closeSerialAndStopReadCallback((uint)i); } catch { }
                    try { _plugin._serialPort[i].Close(); } catch { }
                }
            }
            if (_plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen &&
                string.Equals(_plugin.ESPsync_serialPort.PortName, targetPort, StringComparison.OrdinalIgnoreCase))
            {
                try { _plugin.ESPsync_serialPort.Close(); } catch { }
            }
        }

        private async Task HandleStartUsbFlashAsync(NetworkStream stream, string body)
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

            string port = payload["port"] != null ? payload["port"].Value<string>().Trim() : "";
            string board = payload["board"] != null ? payload["board"].Value<string>().Trim() : "";
            if (string.IsNullOrEmpty(port) || string.IsNullOrEmpty(board) || board == "CUSTOM_LOCAL")
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "COM port and built-in firmware selection are required." }).ConfigureAwait(false);
                return;
            }

            lock (_usbJobLock)
            {
                if (_usbRunning) goto Busy;
                _usbRunning = true;
                _usbSuccess = null;
                _usbLog.Clear();
            }

            ForceDisconnectSerialPort(port);

            _ = Task.Run(async () =>
            {
                try
                {
                    AppendUsbLog($"Preparing to flash {board}...");
                    string bootloaderPath = ExtractEmbeddedFirmwareFile("SimHub_DIY_Pedal_Flasher", board, "bootloader.bin");
                    string partitionsPath = ExtractEmbeddedFirmwareFile("SimHub_DIY_Pedal_Flasher", board, "partitions.bin");
                    string bootAppPath = ExtractEmbeddedFirmwareFile("SimHub_DIY_Pedal_Flasher", board, "boot_app0.bin");
                    string firmwarePath = ExtractEmbeddedFirmwareFile("SimHub_DIY_Pedal_Flasher", board, "firmware.bin");

                    var flasher = new EspFlasher();
                    flasher.OnOutputReceived += (s, msg) => AppendUsbLog(msg);
                    bool ok = await flasher.FlashFirmwareAsync(port, bootloaderPath, partitionsPath, bootAppPath, firmwarePath).ConfigureAwait(false);
                    AppendUsbLog(ok ? "Firmware updated successfully!" : "Flashing Failed. Check the log for details.");
                    lock (_usbJobLock) { _usbSuccess = ok; }
                }
                catch (Exception ex)
                {
                    AppendUsbLog("ERROR: " + ex.Message);
                    lock (_usbJobLock) { _usbSuccess = false; }
                }
                finally
                {
                    lock (_usbJobLock) { _usbRunning = false; }
                }
            });

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true }).ConfigureAwait(false);
            return;

        Busy:
            await WriteJsonResponseAsync(stream, 409, "Conflict", new { error = "A USB flash/erase operation is already in progress." }).ConfigureAwait(false);
        }

        private async Task HandleStartUsbEraseAsync(NetworkStream stream, string body)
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

            string port = payload["port"] != null ? payload["port"].Value<string>().Trim() : "";
            if (string.IsNullOrEmpty(port))
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "COM port is required." }).ConfigureAwait(false);
                return;
            }

            lock (_usbJobLock)
            {
                if (_usbRunning) goto Busy;
                _usbRunning = true;
                _usbSuccess = null;
                _usbLog.Clear();
            }

            ForceDisconnectSerialPort(port);

            _ = Task.Run(async () =>
            {
                try
                {
                    AppendUsbLog($"Starting EEPROM / NVS reset on {port}...");
                    var flasher = new EspFlasher();
                    flasher.OnOutputReceived += (s, msg) => AppendUsbLog(msg);
                    bool ok = await flasher.EraseEepromAsync(port).ConfigureAwait(false);
                    AppendUsbLog(ok ? "EEPROM / NVS reset successfully!" : "EEPROM Reset Failed. Check the log for details.");
                    lock (_usbJobLock) { _usbSuccess = ok; }
                }
                catch (Exception ex)
                {
                    AppendUsbLog("ERROR: " + ex.Message);
                    lock (_usbJobLock) { _usbSuccess = false; }
                }
                finally
                {
                    lock (_usbJobLock) { _usbRunning = false; }
                }
            });

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true }).ConfigureAwait(false);
            return;

        Busy:
            await WriteJsonResponseAsync(stream, 409, "Conflict", new { error = "A USB flash/erase operation is already in progress." }).ConfigureAwait(false);
        }

        private async Task HandleGetUsbFlashStatusAsync(NetworkStream stream)
        {
            bool running;
            bool? success;
            string log;
            lock (_usbJobLock)
            {
                running = _usbRunning;
                success = _usbSuccess;
                log = _usbLog.ToString();
            }
            await WriteJsonResponseAsync(stream, 200, "OK", new { running = running, success = success, log = log }).ConfigureAwait(false);
        }

        private async Task HandlePostPedalSettingsAsync(NetworkStream stream, string body)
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

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : -1;
            if (pedal < 0 || pedal > 2)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return;
            }

            DIYFFBPedalSettings s = _plugin.Settings;
            CalculationVariables calc = _plugin._calculations;

            if (payload["effectUpdateRate"] != null && s?.Pedal_action_fps != null && s.Pedal_action_fps.Length > pedal)
            {
                int rate = Math.Max(15, Math.Min(60, payload["effectUpdateRate"].Value<int>()));
                s.Pedal_action_fps[pedal] = (byte)rate;
            }
            if (payload["autoConnect"] != null && s?.auto_connect_flag != null && s.auto_connect_flag.Length > pedal)
            {
                s.auto_connect_flag[pedal] = (byte)(payload["autoConnect"].Value<bool>() ? 1 : 0);
            }
            if (payload["wirelessComm"] != null && s?.Pedal_ESPNow_Sync_flag != null && s.Pedal_ESPNow_Sync_flag.Length > pedal)
            {
                s.Pedal_ESPNow_Sync_flag[pedal] = payload["wirelessComm"].Value<bool>();
            }
            if (payload["hardwareLocked"] != null && s?.HardwareLocked != null && s.HardwareLocked.Length > pedal)
            {
                bool locked = payload["hardwareLocked"].Value<bool>();
                s.HardwareLocked[pedal] = locked;
                if (locked && _plugin.dap_config_st != null && _plugin.dap_config_st.Length > pedal)
                {
                    _plugin.HardwareGuard?.Capture(pedal, _plugin.dap_config_st[pedal]);
                }
            }
            if (payload["recordTrace"] != null && calc?.dumpPedalToResponseFile != null && calc.dumpPedalToResponseFile.Length > pedal)
            {
                calc.dumpPedalToResponseFile[pedal] = payload["recordTrace"].Value<bool>();
            }
            if (payload["debugFlags"] != null && _plugin.dap_config_st != null && _plugin.dap_config_st.Length > pedal)
            {
                byte df = (byte)Math.Max(0, Math.Min(255, payload["debugFlags"].Value<int>()));
                _plugin.dap_config_st[pedal].payloadPedalConfig_.debug_flags_0 = df;
                _plugin.SendConfigWithoutSaveToEEPROM(_plugin.dap_config_st[pedal], (byte)pedal);
            }

            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { wpf.updateTheGuiFromConfig(); } catch { }
                }));
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal }).ConfigureAwait(false);
        }

        private async Task HandlePedalRegisterAsync(NetworkStream stream, string body)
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

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : -1;
            if (pedal < 0 || pedal > 2)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return;
            }

            string mode = (payload["mode"] != null ? payload["mode"].Value<string>() : "usb") ?? "usb";
            string port = (payload["port"] != null ? payload["port"].Value<string>() : "") ?? "";
            bool autoConnect = payload["autoConnect"] == null || payload["autoConnect"].Value<bool>();

            DIYFFBPedalSettings s = _plugin.Settings;
            if (s != null)
            {
                if (s.PedalRegistered == null || s.PedalRegistered.Length < 3) s.PedalRegistered = new bool[3];
                s.PedalRegistered[pedal] = true;
                s.PedalRegistered_migrated = true;

                if (string.Equals(mode, "wireless", StringComparison.OrdinalIgnoreCase))
                {
                    s.Pedal_ESPNow_Sync_flag[pedal] = true;
                    _plugin.SavePluginSettings();
                    _plugin.SendBridgeWirelessSyncConfig();
                }
                else
                {
                    s.Pedal_ESPNow_Sync_flag[pedal] = false;
                    s.auto_connect_flag[pedal] = (byte)(autoConnect ? 1 : 0);
                    if (!string.IsNullOrWhiteSpace(port)) s.selectedComPortNames[pedal] = port.Trim();
                    _plugin.SavePluginSettings();
                }
            }

            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                var tcs = new TaskCompletionSource<bool>();
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (!string.Equals(mode, "wireless", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(port))
                        {
                            wpf.ConnectPedalSerial(pedal, port.Trim());
                        }
                        wpf.HomeDashboardSection?.RefreshAllCards();
                        tcs.TrySetResult(true);
                    }
                    catch { tcs.TrySetResult(false); }
                }));
                await tcs.Task.ConfigureAwait(false);
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal }).ConfigureAwait(false);
        }

        private async Task HandlePedalUnregisterAsync(NetworkStream stream, string body)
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

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : -1;
            if (pedal < 0 || pedal > 2)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return;
            }

            DIYFFBPedalSettings s = _plugin.Settings;
            if (s != null)
            {
                if (s.PedalRegistered == null || s.PedalRegistered.Length < 3) s.PedalRegistered = new bool[3];
                s.PedalRegistered[pedal] = false;
                s.PedalRegistered_migrated = true;
                s.Pedal_ESPNow_Sync_flag[pedal] = false;
                s.auto_connect_flag[pedal] = 0;
                _plugin.SavePluginSettings();
                _plugin.SendBridgeWirelessSyncConfig();
            }

            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                var tcs = new TaskCompletionSource<bool>();
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (_plugin._serialPort != null && _plugin._serialPort.Length > pedal && _plugin._serialPort[pedal] != null && _plugin._serialPort[pedal].IsOpen)
                        {
                            wpf.DisconnectPedalSerial(pedal);
                        }
                        wpf.HomeDashboardSection?.RefreshAllCards();
                        tcs.TrySetResult(true);
                    }
                    catch { tcs.TrySetResult(false); }
                }));
                await tcs.Task.ConfigureAwait(false);
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal }).ConfigureAwait(false);
        }

        private async Task HandlePedalConnectAsync(NetworkStream stream, string body)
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

            int pedal = payload["pedal"] != null ? payload["pedal"].Value<int>() : -1;
            if (pedal < 0 || pedal > 2)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid pedal parameter (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return;
            }
            bool connect = payload["connect"] != null && payload["connect"].Value<bool>();
            string port = payload["port"] != null ? payload["port"].Value<string>().Trim() : "";

            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf == null)
            {
                await WriteJsonResponseAsync(stream, 409, "Conflict", new { error = "Please open the DIY FFB Pedal tab in SimHub once to initialize serial handlers." }).ConfigureAwait(false);
                return;
            }

            var tcs = new TaskCompletionSource<bool>();
            _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (connect)
                    {
                        if (string.IsNullOrEmpty(port) || port == "NA")
                        {
                            tcs.TrySetException(new InvalidOperationException("Please select a COM port."));
                            return;
                        }
                        wpf.ConnectPedalSerial(pedal, port);
                    }
                    else
                    {
                        wpf.DisconnectPedalSerial(pedal);
                    }
                    tcs.TrySetResult(_plugin._serialPort != null && _plugin._serialPort[pedal] != null && _plugin._serialPort[pedal].IsOpen);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            }));

            try
            {
                bool isOpen = await tcs.Task.ConfigureAwait(false);
                await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, pedal = pedal, serialOpen = isOpen }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = ex.Message }).ConfigureAwait(false);
            }
        }

        private async Task HandleBridgeConnectAsync(NetworkStream stream, string body)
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

            bool connect = payload["connect"] != null && payload["connect"].Value<bool>();
            string port = payload["port"] != null ? payload["port"].Value<string>().Trim() : "";

            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf == null)
            {
                await WriteJsonResponseAsync(stream, 409, "Conflict", new { error = "Please open the DIY FFB Pedal tab in SimHub once to initialize serial handlers." }).ConfigureAwait(false);
                return;
            }

            var tcs = new TaskCompletionSource<bool>();
            _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (connect)
                    {
                        if (string.IsNullOrEmpty(port) || port == "NA")
                        {
                            tcs.TrySetException(new InvalidOperationException("Please select a COM port."));
                            return;
                        }
                        wpf.ConnectBridgeSerial(port);
                    }
                    else
                    {
                        wpf.DisconnectBridgeSerial();
                    }
                    tcs.TrySetResult(_plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            }));

            try
            {
                bool isOpen = await tcs.Task.ConfigureAwait(false);
                await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, bridgeSerialOpen = isOpen }).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = ex.Message }).ConfigureAwait(false);
            }
        }

        private object BuildSystemPayload()
        {
            DIYFFBPedalSettings s = _plugin.Settings;
            CalculationVariables calc = _plugin._calculations;

            string bridgeConnText = "Disconnected";
            bool bridgeConnected = false;
            if (calc != null)
            {
                int bIdx = (int)calc.bridgeConnectionStatus;
                bridgeConnected = calc.bridgeConnectionStatus == BridgeConnectStateEnum.BRIDGE_IS_READY;
                if (PedalConstStrings.BridgeConnectState != null && bIdx >= 0 && bIdx < PedalConstStrings.BridgeConnectState.Length)
                {
                    bridgeConnText = PedalConstStrings.BridgeConnectState[bIdx];
                }
            }

            string bridgeVersion = "No data";
            if (calc?.BridgeFirmwareVersion != null && calc.BridgeFirmwareVersion.Length >= 3 && calc.BridgeFirmwareVersion[2] != 0)
            {
                bridgeVersion = string.Format("{0}.{1}.{2:D2}",
                    calc.BridgeFirmwareVersion[0],
                    calc.BridgeFirmwareVersion[1],
                    calc.BridgeFirmwareVersion[2]);
            }

            return new
            {
                settings = new
                {
                    isFanatecAndPicoSupport = s != null && s.IsFanatecAndPicoSupport,
                    isBridgeAutoConnect = s != null && s.IsBridgeAutoConnect,
                    profileAutoChange = s != null && s.profileAutoChange,
                    vjoyOutput = s != null && s.vjoy_output_flag != 0,
                    vjoyOrder = s != null ? (int)s.vjoy_order : 1,
                    activeWifiChannel = s != null ? (int)s.ActiveWifiChannel : 11,
                    hideDashboardCardImages = s != null && s.HideDashboardCardImages
                },
                info = new
                {
                    pluginVersion = Constants.pluginVersion,
                    dapProtocol = Constants.pedalConfigPayload_version,
                    bridgeVersion = bridgeVersion,
                    bridgeConnected = bridgeConnected,
                    bridgeConnectionStatus = bridgeConnText,
                    bridgePort = s?.ESPNow_port ?? "",
                    bridgeSerialOpen = _plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen,
                    hidRxRateHz = calc != null ? calc.HidRxRateHz : 0,
                    hidTxRateHz = calc != null ? calc.HidTxRateHz : 0,
                    currentGame = _plugin.Current_Game ?? "",
                    currentCar = _plugin.Current_Car ?? ""
                }
            };
        }

        private async Task HandlePostSystemSettingsAsync(NetworkStream stream, string body)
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

            DIYFFBPedalSettings s = _plugin.Settings;
            if (s == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "Settings not ready" }).ConfigureAwait(false);
                return;
            }

            if (payload["isFanatecAndPicoSupport"] != null)
            {
                s.IsFanatecAndPicoSupport = payload["isFanatecAndPicoSupport"].Value<bool>();
                if (!s.IsFanatecAndPicoSupport) s.IsBridgeAutoConnect = false;
            }
            if (payload["isBridgeAutoConnect"] != null)
            {
                s.IsBridgeAutoConnect = s.IsFanatecAndPicoSupport && payload["isBridgeAutoConnect"].Value<bool>();
            }
            if (payload["profileAutoChange"] != null)
            {
                s.profileAutoChange = payload["profileAutoChange"].Value<bool>();
            }
            if (payload["vjoyOrder"] != null)
            {
                int order = Math.Max(1, Math.Min(16, payload["vjoyOrder"].Value<int>()));
                s.vjoy_order = (uint)order;
            }
            if (payload["vjoyOutput"] != null)
            {
                s.vjoy_output_flag = payload["vjoyOutput"].Value<bool>() ? 1 : 0;
            }
            if (payload["serialAutoCleanBridge"] != null)
            {
                s.Serial_auto_clean_bridge = payload["serialAutoCleanBridge"].Value<bool>();
            }
            if (payload["bridgeRegistered"] != null)
            {
                s.BridgeRegistered = payload["bridgeRegistered"].Value<bool>();
                s.BridgeRegistered_migrated = true;
                if (!s.BridgeRegistered)
                {
                    s.IsBridgeAutoConnect = false;
                    try { if (_plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen) _plugin.ESPsync_serialPort.Close(); } catch { }
                }
            }
            if (payload["bridgePort"] != null)
            {
                s.ESPNow_port = payload["bridgePort"].Value<string>() ?? "";
            }
            if (payload["hideDashboardCardImages"] != null)
            {
                s.HideDashboardCardImages = payload["hideDashboardCardImages"].Value<bool>();
                _plugin.SavePluginSettings();
            }

            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (wpf.SystemSetting_Section != null)
                        {
                            wpf.SystemSetting_Section.Settings = s;
                        }
                        wpf.HomeDashboardSection?.UpdateCardVisibility();
                        wpf.updateTheGuiFromConfig();
                    }
                    catch { }
                }));
            }

            await WriteJsonResponseAsync(stream, 200, "OK", BuildSystemPayload()).ConfigureAwait(false);
        }

        private async Task HandleRestartBridgeAsync(NetworkStream stream)
        {
            DAP_bridge_state_st cmd = default(DAP_bridge_state_st);
            cmd.payloadBridgeState_.Bridge_action = (byte)bridgeAction.BRIDGE_ACTION_RESTART;
            _plugin.SendBridgeAction(cmd);
            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true }).ConfigureAwait(false);
        }

        private async Task HandleBridgeDebugAsync(NetworkStream stream)
        {
            DAP_bridge_state_st cmd = default(DAP_bridge_state_st);
            cmd.payloadBridgeState_.Bridge_action = (byte)bridgeAction.BRIDGE_ACTION_DEBUG;
            _plugin.SendBridgeAction(cmd);
            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true }).ConfigureAwait(false);
        }

        private async Task HandleGetBridgeLogAsync(NetworkStream stream)
        {
            bool autoClear = _plugin.Settings != null && _plugin.Settings.Serial_auto_clean_bridge;
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf == null)
            {
                await WriteJsonResponseAsync(stream, 200, "OK", new { wpfOpened = false, autoClear = autoClear, text = "" }).ConfigureAwait(false);
                return;
            }

            TaskCompletionSource<string> tcs = new TaskCompletionSource<string>();
            _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    tcs.TrySetResult(wpf.TextBox_serialMonitor_bridge != null ? (wpf.TextBox_serialMonitor_bridge.Text ?? "") : "");
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            }));
            string text = await tcs.Task.ConfigureAwait(false);
            await WriteJsonResponseAsync(stream, 200, "OK", new { wpfOpened = true, autoClear = autoClear, text = text }).ConfigureAwait(false);
        }

        private async Task HandleClearBridgeLogAsync(NetworkStream stream)
        {
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        wpf.TextBox_serialMonitor_bridge?.Clear();
                        tcs.TrySetResult(true);
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                    }
                }));
                await tcs.Task.ConfigureAwait(false);
            }
            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true }).ConfigureAwait(false);
        }

        private ProfileListItem FindProfileByNameOrPath(string name, string fullPath)
        {
            DIY_FFB_Pedal.ProfileService ps = _plugin.ProfileServicePlugin;
            if (ps == null || ps.ProfileList == null) return null;
            return ps.ProfileList.FirstOrDefault(item =>
                (!string.IsNullOrEmpty(fullPath) && string.Equals(item.FullPath, fullPath, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(name) && string.Equals(item.FileName, name, StringComparison.OrdinalIgnoreCase)));
        }

        private static void WriteProfileJsonToFile(string filePath, DAP_system_profile_cls profile)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, true, true, "  "))
                {
                    var serializer = new DataContractJsonSerializer(typeof(DAP_system_profile_cls));
                    serializer.WriteObject(writer, profile);
                    writer.Flush();
                }
                ms.Position = 0;
                using (StreamReader sr = new StreamReader(ms, Encoding.UTF8))
                {
                    string jsonString = sr.ReadToEnd();
                    File.WriteAllText(filePath, jsonString, Encoding.UTF8);
                }
            }
        }

        private async Task HandleGetProfileDetailAsync(NetworkStream stream, HttpReq req)
        {
            string name = null;
            req.Query.TryGetValue("name", out name);
            if (string.IsNullOrWhiteSpace(name))
            {
                name = _plugin._calculations?.ProfileSelected;
            }
            ProfileListItem item = FindProfileByNameOrPath(name, null);
            if (item == null)
            {
                await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Profile not found" }).ConfigureAwait(false);
                return;
            }

            DAP_system_profile_cls prof = _plugin.ProfileServicePlugin.LoadProfileFromJsonFile(item.FullPath) ?? new DAP_system_profile_cls();
            await WriteJsonResponseAsync(stream, 200, "OK", new
            {
                name = item.FileName,
                listName = item.ListNameOrig ?? item.ListName,
                fullPath = item.FullPath,
                isCurrent = item.IsCurrent,
                isDefault = item.IsDefault,
                bindGameOrCar = prof.BindGameOrCar ?? "",
                configPath = prof.ConfigPath ?? new string[3] { "", "", "" },
                effects = prof.Effects ?? new bool[3][] { new bool[10], new bool[10], new bool[10] },
                hasScriptBindings = prof.HasScriptBindings,
                scriptCount = prof.ScriptBindings != null ? prof.ScriptBindings.Count : 0,
                scriptBindings = (prof.ScriptBindings ?? new List<ProfileScriptBinding>())
                    .Where(b => b != null)
                    .Select(b => new
                    {
                        pedal = b.Pedal,
                        scriptFile = b.ScriptFile ?? "",
                        enabled = b.Enabled,
                        gain = b.Gain
                    })
                    .ToList(),
                currentGame = _plugin.Current_Game ?? "",
                currentCar = _plugin.Current_Car ?? ""
            }).ConfigureAwait(false);
        }

        private async Task HandleSaveProfileAsync(NetworkStream stream, string body)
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

            DIY_FFB_Pedal.ProfileService ps = _plugin.ProfileServicePlugin;
            if (ps == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "ProfileService not ready" }).ConfigureAwait(false);
                return;
            }

            string name = payload["name"] != null ? payload["name"].Value<string>() : null;
            string newName = payload["newName"] != null ? payload["newName"].Value<string>() : null;
            ProfileListItem existing = !string.IsNullOrWhiteSpace(name) ? FindProfileByNameOrPath(name, null) : null;

            string targetPath;
            string targetFileName;
            if (!string.IsNullOrWhiteSpace(newName))
            {
                string clean = Path.GetFileNameWithoutExtension(newName.Trim());
                if (string.IsNullOrWhiteSpace(clean) || clean.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid profile name" }).ConfigureAwait(false);
                    return;
                }
                targetFileName = clean + ".json";
                targetPath = Path.Combine(_plugin.profileFolderPath, targetFileName);
            }
            else if (existing != null)
            {
                targetFileName = existing.FileName;
                targetPath = existing.FullPath;
            }
            else
            {
                await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Target profile not found" }).ConfigureAwait(false);
                return;
            }

            DAP_system_profile_cls prof = existing != null
                ? (ps.LoadProfileFromJsonFile(existing.FullPath) ?? new DAP_system_profile_cls())
                : new DAP_system_profile_cls();

            if (payload["bindGameOrCar"] != null)
            {
                prof.BindGameOrCar = payload["bindGameOrCar"].Value<string>() ?? "";
            }
            JArray cfgArr = payload["configPath"] as JArray;
            if (cfgArr != null)
            {
                for (int i = 0; i < 3 && i < cfgArr.Count; i++)
                {
                    prof.ConfigPath[i] = cfgArr[i] != null ? (cfgArr[i].Value<string>() ?? "") : "";
                }
            }
            JArray effArr = payload["effects"] as JArray;
            if (effArr != null)
            {
                for (int i = 0; i < 3 && i < effArr.Count; i++)
                {
                    JArray row = effArr[i] as JArray;
                    if (row != null)
                    {
                        for (int j = 0; j < 10 && j < row.Count; j++)
                        {
                            prof.Effects[i][j] = row[j] != null && row[j].Value<bool>();
                        }
                    }
                }
            }

            JArray sbArr = payload["scriptBindings"] as JArray;
            if (sbArr != null)
            {
                var nextBindings = new List<ProfileScriptBinding>();
                foreach (JToken tok in sbArr)
                {
                    if (tok == null) continue;
                    int pIdx = tok["pedal"] != null ? tok["pedal"].Value<int>() : -1;
                    string sf = tok["scriptFile"] != null ? (tok["scriptFile"].Value<string>() ?? "").Trim() : "";
                    if (pIdx < 0 || pIdx > 2 || string.IsNullOrEmpty(sf)) continue;
                    nextBindings.Add(new ProfileScriptBinding
                    {
                        Pedal = pIdx,
                        ScriptFile = sf,
                        Enabled = tok["enabled"] == null || tok["enabled"].Value<bool>(),
                        Gain = tok["gain"] != null ? Math.Max(0.0, Math.Min(10.0, tok["gain"].Value<double>())) : 1.0
                    });
                }
                prof.ScriptBindings = nextBindings;
                prof.HasScriptBindings = true;
            }

            WriteProfileJsonToFile(targetPath, prof);
            RefreshProfileListSafe(targetFileName);

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, name = targetFileName }).ConfigureAwait(false);
        }

        private async Task HandleCreateProfileAsync(NetworkStream stream, string body)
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

            string rawName = payload["name"] != null ? payload["name"].Value<string>() : "";
            string clean = Path.GetFileNameWithoutExtension((rawName ?? "").Trim());
            if (string.IsNullOrWhiteSpace(clean) || clean.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid profile name" }).ConfigureAwait(false);
                return;
            }

            string fileName = clean + ".json";
            string fullPath = Path.Combine(_plugin.profileFolderPath, fileName);
            if (File.Exists(fullPath))
            {
                await WriteJsonResponseAsync(stream, 409, "Conflict", new { error = "Profile already exists" }).ConfigureAwait(false);
                return;
            }

            DAP_system_profile_cls prof = new DAP_system_profile_cls();
            WriteProfileJsonToFile(fullPath, prof);
            RefreshProfileListSafe(fileName);

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, name = fileName }).ConfigureAwait(false);
        }

        private async Task HandleRenameProfileAsync(NetworkStream stream, string body)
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

            string name = payload["name"] != null ? payload["name"].Value<string>() : "";
            string newName = payload["newName"] != null ? payload["newName"].Value<string>() : "";
            string cleanNew = Path.GetFileNameWithoutExtension((newName ?? "").Trim());
            if (string.IsNullOrWhiteSpace(cleanNew) || cleanNew.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid new profile name" }).ConfigureAwait(false);
                return;
            }

            ProfileListItem existing = FindProfileByNameOrPath(name, null);
            if (existing == null || !File.Exists(existing.FullPath))
            {
                await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Profile not found" }).ConfigureAwait(false);
                return;
            }

            string newFileName = cleanNew + ".json";
            string newPath = Path.Combine(Path.GetDirectoryName(existing.FullPath), newFileName);
            if (File.Exists(newPath) && !string.Equals(existing.FullPath, newPath, StringComparison.OrdinalIgnoreCase))
            {
                await WriteJsonResponseAsync(stream, 409, "Conflict", new { error = "Target profile name already exists" }).ConfigureAwait(false);
                return;
            }

            File.Move(existing.FullPath, newPath);
            if (_plugin._calculations != null)
            {
                if (string.Equals(_plugin._calculations.ProfileSelected, existing.FileName, StringComparison.OrdinalIgnoreCase))
                    _plugin._calculations.ProfileSelected = newFileName;
                if (string.Equals(_plugin._calculations.ProfileEditing, existing.FileName, StringComparison.OrdinalIgnoreCase))
                    _plugin._calculations.ProfileEditing = newFileName;
            }
            RefreshProfileListSafe(newFileName);

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, name = newFileName }).ConfigureAwait(false);
        }

        private async Task HandleDeleteProfileAsync(NetworkStream stream, string body)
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

            string name = payload["name"] != null ? payload["name"].Value<string>() : "";
            ProfileListItem existing = FindProfileByNameOrPath(name, null);
            if (existing == null || !File.Exists(existing.FullPath))
            {
                await WriteJsonResponseAsync(stream, 404, "Not Found", new { error = "Profile not found" }).ConfigureAwait(false);
                return;
            }

            File.Delete(existing.FullPath);
            RefreshProfileListSafe(null);

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, deleted = existing.FileName }).ConfigureAwait(false);
        }

        private void RefreshProfileListSafe(string editingName)
        {
            DIY_FFB_Pedal.ProfileService ps = _plugin.ProfileServicePlugin;
            if (ps == null) return;
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(editingName) && _plugin._calculations != null)
                        {
                            _plugin._calculations.ProfileEditing = editingName;
                        }
                        ps.RefreshProfileList();
                        ps.UpdateProfileLabelDefaultAndEditing();
                    }
                    catch { }
                }));
            }
            else
            {
                if (!string.IsNullOrEmpty(editingName) && _plugin._calculations != null)
                {
                    _plugin._calculations.ProfileEditing = editingName;
                }
                ps.RefreshProfileList();
            }
        }

        private object BuildShortcutsPayload()
        {
            DIYFFBPedalSettings s = _plugin.Settings;
            var slots = new List<object>(6);
            for (int i = 0; i < 6; i++)
            {
                string name = (s?.ProfileShortcutName != null && s.ProfileShortcutName.Length > i) ? (s.ProfileShortcutName[i] ?? "") : "";
                string prof = (s?.ProfileShortcut != null && s.ProfileShortcut.Length > i) ? (s.ProfileShortcut[i] ?? "") : "";
                slots.Add(new { index = i, name = name, profile = prof });
            }
            return new { slots = slots };
        }

        private async Task HandlePostShortcutsAsync(NetworkStream stream, string body)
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

            DIYFFBPedalSettings s = _plugin.Settings;
            if (s == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "Settings not ready" }).ConfigureAwait(false);
                return;
            }
            if (s.ProfileShortcut == null || s.ProfileShortcut.Length < 6) s.ProfileShortcut = new string[6] { "", "", "", "", "", "" };
            if (s.ProfileShortcutName == null || s.ProfileShortcutName.Length < 6) s.ProfileShortcutName = new string[6] { "", "", "", "", "", "" };

            JArray slots = payload["slots"] as JArray;
            if (slots != null)
            {
                foreach (JToken tok in slots)
                {
                    int idx = tok["index"] != null ? tok["index"].Value<int>() : -1;
                    if (idx >= 0 && idx < 6)
                    {
                        if (tok["name"] != null) s.ProfileShortcutName[idx] = tok["name"].Value<string>() ?? "";
                        if (tok["profile"] != null) s.ProfileShortcut[idx] = tok["profile"].Value<string>() ?? "";
                    }
                }
            }
            else if (payload["index"] != null)
            {
                int idx = payload["index"].Value<int>();
                if (idx >= 0 && idx < 6)
                {
                    if (payload["name"] != null) s.ProfileShortcutName[idx] = payload["name"].Value<string>() ?? "";
                    if (payload["profile"] != null) s.ProfileShortcut[idx] = payload["profile"].Value<string>() ?? "";
                }
            }

            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf?.SystemShortcut_Tab != null)
            {
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        var st = wpf.SystemShortcut_Tab;
                        st.ShortcutProfile0 = s.ProfileShortcut[0];
                        st.ShortcutProfile1 = s.ProfileShortcut[1];
                        st.ShortcutProfile2 = s.ProfileShortcut[2];
                        st.ShortcutProfile3 = s.ProfileShortcut[3];
                        st.ShortcutProfile4 = s.ProfileShortcut[4];
                        st.ShortcutProfile5 = s.ProfileShortcut[5];
                        st.Textbox_ShortcutName0.Text = s.ProfileShortcutName[0];
                        st.Textbox_ShortcutName1.Text = s.ProfileShortcutName[1];
                        st.Textbox_ShortcutName2.Text = s.ProfileShortcutName[2];
                        st.Textbox_ShortcutName3.Text = s.ProfileShortcutName[3];
                        st.Textbox_ShortcutName4.Text = s.ProfileShortcutName[4];
                        st.Textbox_ShortcutName5.Text = s.ProfileShortcutName[5];
                    }
                    catch { }
                }));
            }

            await WriteJsonResponseAsync(stream, 200, "OK", BuildShortcutsPayload()).ConfigureAwait(false);
        }

        private object BuildWirelessPayload()
        {
            DIYFFBPedalSettings s = _plugin.Settings;
            CalculationVariables calc = _plugin._calculations;
            byte activeCh = (s != null && s.ActiveWifiChannel >= 1 && s.ActiveWifiChannel <= 14) ? s.ActiveWifiChannel : (byte)11;

            int[] order = new int[] { 3, 0, 1, 2 };
            string[] roleNames = new string[] { "CLUTCH", "BRAKE", "THROTTLE", "BRIDGE" };
            var nodes = new List<object>(4);

            foreach (int idx in order)
            {
                string mac = (s?.AssignedPedalMac != null && s.AssignedPedalMac.Length > idx && !string.IsNullOrWhiteSpace(s.AssignedPedalMac[idx]))
                    ? s.AssignedPedalMac[idx]
                    : "--";
                if (mac == "00:00:00:00:00:00") mac = "--";

                bool hasMac = mac != "--";
                bool usbConnected = false;
                string usbStatusText = "Disconnected";
                int rssi = 0;
                int wirelessState = 0;
                string wirelessStatusText = "Disconnected";

                if (idx == 3)
                {
                    bool isHid = _plugin.BridgeHidService != null && _plugin.BridgeHidService.IsConnected;
                    bool isSerial = _plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen;
                    usbConnected = isHid || isSerial;
                    usbStatusText = isHid ? "USB-HID Online" : (isSerial ? (_plugin.ESPsync_serialPort.PortName + " Online") : "Disconnected");
                    wirelessStatusText = "MASTER";
                }
                else
                {
                    bool isCom = _plugin._serialPort != null && _plugin._serialPort.Length > idx &&
                                 _plugin._serialPort[idx] != null && _plugin._serialPort[idx].IsOpen;
                    usbConnected = isCom;
                    usbStatusText = isCom ? (_plugin._serialPort[idx].PortName + " Online") : "No USB COM";

                    if (calc?.rssi != null && calc.rssi.Length > idx) rssi = calc.rssi[idx];
                    if (calc?.pedalWirelessStatus != null && calc.pedalWirelessStatus.Length > idx)
                    {
                        wirelessState = (int)calc.pedalWirelessStatus[idx];
                        wirelessStatusText = calc.pedalWirelessStatus[idx] == WirelessConnectStateEnum.PEDAL_WIRELESS_IS_READY
                            ? (rssi != 0 ? $"{rssi} dBm" : "Connected")
                            : (calc.pedalWirelessStatus[idx] == WirelessConnectStateEnum.PEDAL_DISCONNECT ? "Offline" : "Connecting...");
                    }
                }

                nodes.Add(new
                {
                    nodeIndex = idx,
                    roleName = roleNames[idx],
                    usbConnected = usbConnected,
                    usbStatusText = usbStatusText,
                    macAddress = mac,
                    channel = (hasMac || usbConnected) ? (int)activeCh : 0,
                    rssi = rssi,
                    wirelessState = wirelessState,
                    wirelessStatusText = wirelessStatusText,
                    canBeep = idx < 3
                });
            }

            return new
            {
                activeChannel = (int)activeCh,
                nodes = nodes
            };
        }

        private async Task HandleWirelessAutoDetectAsync(NetworkStream stream)
        {
            DAP_mac_addresses_st queryPacket = new DAP_mac_addresses_st();
            queryPacket.payloadHeader_.startOfFrame0_u8 = 0xAA;
            queryPacket.payloadHeader_.startOfFrame1_u8 = 0x55;
            queryPacket.payloadHeader_.payloadType = (byte)Constants.macAddressesPayload_type;
            queryPacket.payloadHeader_.version = (byte)Constants.macAddressesPayload_version;
            queryPacket.payloadHeader_.storeToEeprom = 0;
            queryPacket.payloadFooter_.enfOfFrame0_u8 = 0xAA;
            queryPacket.payloadFooter_.enfOfFrame1_u8 = 0x56;

            byte[] queryBytes;
            unsafe
            {
                DAP_mac_addresses_st* pStruct = &queryPacket;
                byte* pBytes = (byte*)pStruct;
                queryPacket.payloadFooter_.checkSum = _plugin.checksumCalc(pBytes, sizeof(payloadHeader) + sizeof(payloadMacAddresses));
                queryBytes = _plugin.getBytes_MacAddresses(queryPacket);
            }

            if (_plugin.BridgeHidService != null && _plugin.BridgeHidService.IsConnected)
            {
                try { await Task.Run(() => _plugin.BridgeHidService.SendLargeDataAsync(queryBytes)).ConfigureAwait(false); } catch { }
            }
            if (_plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen)
            {
                try
                {
                    _plugin.ESPsync_serialPort.DiscardInBuffer();
                    _plugin.ESPsync_serialPort.Write(queryBytes, 0, queryBytes.Length);
                }
                catch { }
            }
            for (int p = 0; p < 3; p++)
            {
                if (_plugin._serialPort != null && _plugin._serialPort.Length > p && _plugin._serialPort[p] != null && _plugin._serialPort[p].IsOpen)
                {
                    try
                    {
                        _plugin._serialPort[p].DiscardInBuffer();
                        _plugin._serialPort[p].Write(queryBytes, 0, queryBytes.Length);
                    }
                    catch { }
                }
            }

            await Task.Delay(300).ConfigureAwait(false);
            await WriteJsonResponseAsync(stream, 200, "OK", BuildWirelessPayload()).ConfigureAwait(false);
        }

        private async Task HandleWirelessSyncAsync(NetworkStream stream, string body)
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

            byte targetChannel = 11;
            if (payload["channel"] != null)
            {
                targetChannel = (byte)Math.Max(1, Math.Min(13, payload["channel"].Value<int>()));
            }

            string[] macs = new string[4] { "", "", "", "" };
            JObject macsObj = payload["macs"] as JObject;
            for (int i = 0; i < 4; i++)
            {
                string key = i.ToString();
                if (macsObj != null && macsObj[key] != null)
                {
                    macs[i] = (macsObj[key].Value<string>() ?? "").Trim();
                }
                else if (_plugin.Settings?.AssignedPedalMac != null && _plugin.Settings.AssignedPedalMac.Length > i)
                {
                    macs[i] = _plugin.Settings.AssignedPedalMac[i] ?? "";
                }
            }

            DAP_mac_addresses_st packet = new DAP_mac_addresses_st();
            packet.payloadHeader_.startOfFrame0_u8 = 0xAA;
            packet.payloadHeader_.startOfFrame1_u8 = 0x55;
            packet.payloadHeader_.payloadType = (byte)Constants.macAddressesPayload_type;
            packet.payloadHeader_.version = (byte)Constants.macAddressesPayload_version;
            packet.payloadHeader_.storeToEeprom = 1;
            packet.payloadHeader_.PedalTag = 0;

            packet.payloadMacAddresses_.Initialize();
            packet.payloadMacAddresses_.wifiChannel_u8 = targetChannel;

            unsafe
            {
                for (int idx = 0; idx < 4; idx++)
                {
                    bool valid = packet.payloadMacAddresses_.SetMacAddressFromString(idx, macs[idx]);
                    packet.payloadMacAddresses_.assignmentState_au8[idx] = (byte)(valid ? 1 : 0);
                }
            }

            packet.payloadFooter_.enfOfFrame0_u8 = 0xAA;
            packet.payloadFooter_.enfOfFrame1_u8 = 0x56;

            byte[] rawPacket;
            unsafe
            {
                DAP_mac_addresses_st* pStruct = &packet;
                byte* pBytes = (byte*)pStruct;
                packet.payloadFooter_.checkSum = _plugin.checksumCalc(pBytes, sizeof(payloadHeader) + sizeof(payloadMacAddresses));
                rawPacket = _plugin.getBytes_MacAddresses(packet);
            }

            int successDevices = 0;
            if (_plugin.BridgeHidService != null && _plugin.BridgeHidService.IsConnected)
            {
                try
                {
                    await Task.Run(() => _plugin.BridgeHidService.SendLargeDataAsync(rawPacket)).ConfigureAwait(false);
                    successDevices++;
                }
                catch { }
            }
            else if (_plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen)
            {
                try
                {
                    _plugin.ESPsync_serialPort.DiscardInBuffer();
                    _plugin.ESPsync_serialPort.Write(rawPacket, 0, rawPacket.Length);
                    successDevices++;
                }
                catch { }
            }

            for (int p = 0; p < 3; p++)
            {
                if (_plugin._serialPort != null && _plugin._serialPort.Length > p && _plugin._serialPort[p] != null && _plugin._serialPort[p].IsOpen)
                {
                    try
                    {
                        _plugin._serialPort[p].DiscardInBuffer();
                        _plugin._serialPort[p].Write(rawPacket, 0, rawPacket.Length);
                        successDevices++;
                    }
                    catch { }
                }
            }

            if (_plugin.Settings != null)
            {
                _plugin.Settings.ActiveWifiChannel = targetChannel;
                if (_plugin.Settings.AssignedPedalMac == null || _plugin.Settings.AssignedPedalMac.Length < 4)
                {
                    _plugin.Settings.AssignedPedalMac = new string[4];
                }
                for (int i = 0; i < 4; i++)
                {
                    if (!string.IsNullOrWhiteSpace(macs[i]) && macs[i] != "--")
                    {
                        _plugin.Settings.AssignedPedalMac[i] = macs[i];
                    }
                }
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, syncedDevices = successDevices, channel = (int)targetChannel, wireless = BuildWirelessPayload() }).ConfigureAwait(false);
        }

        private async Task HandleWirelessClearAsync(NetworkStream stream, string body)
        {
            byte keepChannel = 11;
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    JObject payload = JObject.Parse(body);
                    if (payload["channel"] != null) keepChannel = (byte)Math.Max(1, Math.Min(13, payload["channel"].Value<int>()));
                }
                catch { }
            }

            DAP_mac_addresses_st packet = new DAP_mac_addresses_st();
            packet.payloadHeader_.startOfFrame0_u8 = 0xAA;
            packet.payloadHeader_.startOfFrame1_u8 = 0x55;
            packet.payloadHeader_.payloadType = (byte)Constants.macAddressesPayload_type;
            packet.payloadHeader_.version = (byte)Constants.macAddressesPayload_version;
            packet.payloadHeader_.storeToEeprom = 1;
            packet.payloadHeader_.PedalTag = 0;
            packet.payloadMacAddresses_.Initialize();
            packet.payloadMacAddresses_.wifiChannel_u8 = keepChannel;
            packet.payloadFooter_.enfOfFrame0_u8 = 0xAA;
            packet.payloadFooter_.enfOfFrame1_u8 = 0x56;

            byte[] rawPacket;
            unsafe
            {
                DAP_mac_addresses_st* pStruct = &packet;
                byte* pBytes = (byte*)pStruct;
                packet.payloadFooter_.checkSum = _plugin.checksumCalc(pBytes, sizeof(payloadHeader) + sizeof(payloadMacAddresses));
                rawPacket = _plugin.getBytes_MacAddresses(packet);
            }

            int clearedDevices = 0;
            if (_plugin.BridgeHidService != null && _plugin.BridgeHidService.IsConnected)
            {
                try
                {
                    await Task.Run(() => _plugin.BridgeHidService.SendLargeDataAsync(rawPacket)).ConfigureAwait(false);
                    clearedDevices++;
                }
                catch { }
            }
            else if (_plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen)
            {
                try
                {
                    _plugin.ESPsync_serialPort.DiscardInBuffer();
                    _plugin.ESPsync_serialPort.Write(rawPacket, 0, rawPacket.Length);
                    clearedDevices++;
                }
                catch { }
            }

            for (int p = 0; p < 3; p++)
            {
                if (_plugin._serialPort != null && _plugin._serialPort.Length > p && _plugin._serialPort[p] != null && _plugin._serialPort[p].IsOpen)
                {
                    try
                    {
                        _plugin._serialPort[p].DiscardInBuffer();
                        _plugin._serialPort[p].Write(rawPacket, 0, rawPacket.Length);
                        clearedDevices++;
                    }
                    catch { }
                }
            }

            if (_plugin.Settings != null)
            {
                _plugin.Settings.AssignedPedalMac = new string[4] { "", "", "", "" };
            }

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, clearedDevices = clearedDevices, wireless = BuildWirelessPayload() }).ConfigureAwait(false);
        }

        private async Task HandleWirelessBeepAsync(NetworkStream stream, string body)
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

            int nodeIdx = payload["nodeIndex"] != null ? payload["nodeIndex"].Value<int>() : -1;
            if (nodeIdx < 0 || nodeIdx > 2)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Invalid nodeIndex (expected 0, 1, or 2)" }).ConfigureAwait(false);
                return;
            }

            DAP_action_st action = default(DAP_action_st);
            action.payloadHeader_.version = (byte)Constants.pedalConfigPayload_version;
            action.payloadHeader_.payloadType = (byte)Constants.pedalActionPayload_type;
            action.payloadPedalAction_.system_action_u8 = (byte)PedalSystemAction.ASSIGNMENT_CHECK_BEEP;
            _plugin.SendPedalAction(action, (byte)nodeIdx);

            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, nodeIndex = nodeIdx }).ConfigureAwait(false);
        }

        private async Task HandleGetWirelessTelemetryAsync(NetworkStream stream)
        {
            double delayMs = 0, rateHz = 0, jitterMs = 0;
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                wpf.GetWirelessTelemetrySnapshot(out delayMs, out rateHz, out jitterMs);
            }
            int[] rssi = _plugin._calculations?.rssi ?? new int[3];
            await WriteJsonResponseAsync(stream, 200, "OK", new
            {
                delayMs = delayMs,
                rateHz = rateHz,
                jitterMs = jitterMs,
                rssi = new int[3] { rssi.Length > 0 ? rssi[0] : 0, rssi.Length > 1 ? rssi[1] : 0, rssi.Length > 2 ? rssi[2] : 0 }
            }).ConfigureAwait(false);
        }

        private async Task HandleGetWifiSpectrumAsync(NetworkStream stream)
        {
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf == null)
            {
                byte activeCh = _plugin.Settings != null ? _plugin.Settings.ActiveWifiChannel : (byte)11;
                await WriteJsonResponseAsync(stream, 200, "OK", new
                {
                    wpfOpened = false,
                    currentChannel = (int)activeCh,
                    recommendedChannel = 0,
                    statusText = "Open DIY FFB Pedal in SimHub once to enable Wi-Fi spectrum scan.",
                    bars = new object[0]
                }).ConfigureAwait(false);
                return;
            }

            TaskCompletionSource<object> tcs = new TaskCompletionSource<object>();
            _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
            {
                try { tcs.TrySetResult(wpf.GetWifiSpectrumSnapshot()); }
                catch (Exception ex) { tcs.TrySetException(ex); }
            }));
            object snap = await tcs.Task.ConfigureAwait(false);
            await WriteJsonResponseAsync(stream, 200, "OK", snap).ConfigureAwait(false);
        }

        private async Task HandleScanWifiSpectrumAsync(NetworkStream stream)
        {
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "Open DIY FFB Pedal in SimHub once to enable spectrum scan." }).ConfigureAwait(false);
                return;
            }
            bool bridgeConnected = (_plugin.BridgeHidService != null && _plugin.BridgeHidService.IsConnected)
                || (_plugin.ESPsync_serialPort != null && _plugin.ESPsync_serialPort.IsOpen);
            if (!bridgeConnected)
            {
                await WriteJsonResponseAsync(stream, 400, "Bad Request", new { error = "Bridge is not connected (HID or Serial)." }).ConfigureAwait(false);
                return;
            }

            TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
            _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (wpf.tb_wifi_scan_status != null)
                    {
                        wpf.tb_wifi_scan_status.Text = "Scanning all 2.4 GHz channels (1-13)... please wait (~1s)...";
                    }
                    wpf.SendWifiChannelCommand(Constants.WIFI_CH_CMD_SCAN_REQ);
                    tcs.TrySetResult(true);
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            }));
            await tcs.Task.ConfigureAwait(false);
            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true }).ConfigureAwait(false);
        }

        private static int[] ToIntArray(byte[] src, int len)
        {
            int[] dst = new int[len];
            if (src != null)
            {
                for (int i = 0; i < len && i < src.Length; i++) dst[i] = src[i];
            }
            return dst;
        }

        private object BuildRudderPayload()
        {
            DIYFFBPedalSettings s = _plugin.Settings;
            CalculationVariables calc = _plugin._calculations;
            return new
            {
                rudderActive = _plugin.Rudder_status,
                toeBrakeActive = _plugin.Rudder_brake_status,
                rudderMode = s != null ? (int)s.rudderMode : 0,
                forceCurve = new
                {
                    minForce = s != null ? s.rudderMinForce : 0f,
                    maxForce = s != null ? s.rudderMaxForce : 10f,
                    minTravel = s != null ? (int)s.rudderMinTravel : 5,
                    maxTravel = s != null ? (int)s.rudderMaxTravel : 95,
                    count = s != null ? (int)s.rudderControlQuantity : 6,
                    travel = ToIntArray(s?.rudderTravel, 11),
                    force = ToIntArray(s?.rudderForce, 11)
                },
                joystick = new
                {
                    count = s != null ? (int)s.rudderNumOfJoystickMapControl : 6,
                    orig = ToIntArray(s?.rudderJoystickMapOrig, 11),
                    mapped = ToIntArray(s?.rudderJoystickMapMapped, 11),
                    yawCount = s != null ? (int)s.rudderYawNumOfJoystickMapControl : 6,
                    yawOrig = ToIntArray(s?.rudderYawJoystickMapOrig, 11),
                    yawMapped = ToIntArray(s?.rudderYawJoystickMapMapped, 11),
                    toeCount = s != null ? (int)s.rudderToeNumOfJoystickMapControl : 6,
                    toeOrig = ToIntArray(s?.rudderToeJoystickMapOrig, 11),
                    toeMapped = ToIntArray(s?.rudderToeJoystickMapMapped, 11)
                },
                dynamics = new
                {
                    mass = s != null ? (int)s.rudderVirtualPedalMass : 100,
                    friction = s != null ? (int)s.rudderCoulombFriction : 30,
                    damping = s != null ? (int)s.rudderVirtualDamping : 100,
                    dampingProgression = s != null ? (int)s.rudderDampingProgression : 0,
                    endstopRange = s != null ? (int)s.rudderEndstopTravelRange : 0,
                    endstopStiffness = s != null ? (int)s.rudderEndstopStiffness : 10,
                    centeringForce = s != null ? s.rudderCenteringForce : 10.0f,
                    centeringProfile = s != null ? (int)s.rudderCenteringProfile : 0,
                    deadzone = s != null ? s.rudderDeadzone : 0.0f,
                    trimOffset = s != null ? s.rudderTrimOffset : 0.0f,
                    aeroQScaling = s != null && s.rudderAeroQScaling,
                    aeroQGain = s != null ? (int)s.rudderAeroQGain : 50,
                    heliFriction = s != null ? s.rudderHeliFriction : 3.0f,
                    heliDamping = s != null ? (int)s.rudderHeliDamping : 45,
                    bilateralSyncForce = s != null ? s.rudderBilateralSyncForce : 80.0f
                },
                effects = new
                {
                    rpmEnabled = s != null && s.Rudder_RPM_effect_b,
                    rpmAmp = s != null ? (int)s.rudderRPMAmp : 1,
                    rpmMinFreq = s != null ? (int)s.rudderRPMMinFrequency : 15,
                    rpmMaxFreq = s != null ? (int)s.rudderRPMMaxFrequency : 40,
                    accEnabled = s != null && s.Rudder_ACC_effect_b,
                    accWindForce = s != null && s.Rudder_ACC_WindForce
                },
                rssi = calc?.rssi ?? new int[3]
            };
        }

        private static void CopyIntArrayToBytes(JArray arr, byte[] target, int maxLen)
        {
            if (arr == null || target == null) return;
            for (int i = 0; i < maxLen && i < arr.Count && i < target.Length; i++)
            {
                int v = arr[i] != null ? arr[i].Value<int>() : 0;
                target[i] = (byte)Math.Max(0, Math.Min(100, v));
            }
        }

        private async Task HandlePostRudderAsync(NetworkStream stream, string body)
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

            DIYFFBPedalSettings s = _plugin.Settings;
            if (s == null)
            {
                await WriteJsonResponseAsync(stream, 503, "Service Unavailable", new { error = "Settings not ready" }).ConfigureAwait(false);
                return;
            }

            if (payload["rudderMode"] != null)
            {
                uint mode = (uint)Math.Max(0, Math.Min(3, payload["rudderMode"].Value<int>()));
                s.rudderMode = mode;
                _plugin.Rudder_brake_status = (mode == 3);
            }

            JObject fc = payload["forceCurve"] as JObject;
            if (fc != null)
            {
                if (fc["minForce"] != null) s.rudderMinForce = fc["minForce"].Value<float>();
                if (fc["maxForce"] != null) s.rudderMaxForce = fc["maxForce"].Value<float>();
                if (fc["minTravel"] != null) s.rudderMinTravel = (byte)Math.Max(0, Math.Min(100, fc["minTravel"].Value<int>()));
                if (fc["maxTravel"] != null) s.rudderMaxTravel = (byte)Math.Max(0, Math.Min(100, fc["maxTravel"].Value<int>()));
                if (fc["count"] != null) s.rudderControlQuantity = (byte)Math.Max(2, Math.Min(11, fc["count"].Value<int>()));
                CopyIntArrayToBytes(fc["travel"] as JArray, s.rudderTravel, 11);
                CopyIntArrayToBytes(fc["force"] as JArray, s.rudderForce, 11);
            }

            JObject joy = payload["joystick"] as JObject;
            if (joy != null)
            {
                if (joy["count"] != null) s.rudderNumOfJoystickMapControl = (byte)Math.Max(2, Math.Min(11, joy["count"].Value<int>()));
                CopyIntArrayToBytes(joy["orig"] as JArray, s.rudderJoystickMapOrig, 11);
                CopyIntArrayToBytes(joy["mapped"] as JArray, s.rudderJoystickMapMapped, 11);
                if (joy["yawCount"] != null) s.rudderYawNumOfJoystickMapControl = (byte)Math.Max(2, Math.Min(11, joy["yawCount"].Value<int>()));
                CopyIntArrayToBytes(joy["yawOrig"] as JArray, s.rudderYawJoystickMapOrig, 11);
                CopyIntArrayToBytes(joy["yawMapped"] as JArray, s.rudderYawJoystickMapMapped, 11);
                if (joy["toeCount"] != null) s.rudderToeNumOfJoystickMapControl = (byte)Math.Max(2, Math.Min(11, joy["toeCount"].Value<int>()));
                CopyIntArrayToBytes(joy["toeOrig"] as JArray, s.rudderToeJoystickMapOrig, 11);
                CopyIntArrayToBytes(joy["toeMapped"] as JArray, s.rudderToeJoystickMapMapped, 11);
            }

            JObject dyn = payload["dynamics"] as JObject;
            if (dyn != null)
            {
                if (dyn["mass"] != null) s.rudderVirtualPedalMass = (byte)Math.Max(1, Math.Min(255, dyn["mass"].Value<int>()));
                if (dyn["friction"] != null) s.rudderCoulombFriction = (byte)Math.Max(0, Math.Min(255, dyn["friction"].Value<int>()));
                if (dyn["damping"] != null) s.rudderVirtualDamping = (byte)Math.Max(0, Math.Min(255, dyn["damping"].Value<int>()));
                if (dyn["dampingProgression"] != null) s.rudderDampingProgression = (byte)Math.Max(0, Math.Min(100, dyn["dampingProgression"].Value<int>()));
                if (dyn["endstopRange"] != null) s.rudderEndstopTravelRange = (byte)Math.Max(0, Math.Min(50, dyn["endstopRange"].Value<int>()));
                if (dyn["endstopStiffness"] != null) s.rudderEndstopStiffness = (byte)Math.Max(0, Math.Min(100, dyn["endstopStiffness"].Value<int>()));
                if (dyn["centeringForce"] != null) s.rudderCenteringForce = dyn["centeringForce"].Value<float>();
                if (dyn["centeringProfile"] != null) s.rudderCenteringProfile = (uint)Math.Max(0, Math.Min(2, dyn["centeringProfile"].Value<int>()));
                if (dyn["deadzone"] != null) s.rudderDeadzone = dyn["deadzone"].Value<float>();
                if (dyn["trimOffset"] != null) s.rudderTrimOffset = dyn["trimOffset"].Value<float>();
                if (dyn["aeroQScaling"] != null) s.rudderAeroQScaling = dyn["aeroQScaling"].Value<bool>();
                if (dyn["aeroQGain"] != null) s.rudderAeroQGain = (byte)Math.Max(0, Math.Min(100, dyn["aeroQGain"].Value<int>()));
                if (dyn["heliFriction"] != null) s.rudderHeliFriction = dyn["heliFriction"].Value<float>();
                if (dyn["heliDamping"] != null) s.rudderHeliDamping = (byte)Math.Max(0, Math.Min(100, dyn["heliDamping"].Value<int>()));
                if (dyn["bilateralSyncForce"] != null) s.rudderBilateralSyncForce = dyn["bilateralSyncForce"].Value<float>();
            }

            JObject eff = payload["effects"] as JObject;
            if (eff != null)
            {
                if (eff["rpmEnabled"] != null) s.Rudder_RPM_effect_b = eff["rpmEnabled"].Value<bool>();
                if (eff["rpmAmp"] != null) s.rudderRPMAmp = (byte)Math.Max(0, Math.Min(255, eff["rpmAmp"].Value<int>()));
                if (eff["rpmMinFreq"] != null) s.rudderRPMMinFrequency = (byte)Math.Max(1, Math.Min(255, eff["rpmMinFreq"].Value<int>()));
                if (eff["rpmMaxFreq"] != null) s.rudderRPMMaxFrequency = (byte)Math.Max(1, Math.Min(255, eff["rpmMaxFreq"].Value<int>()));
                if (eff["accEnabled"] != null) s.Rudder_ACC_effect_b = eff["accEnabled"].Value<bool>();
                if (eff["accWindForce"] != null) s.Rudder_ACC_WindForce = eff["accWindForce"].Value<bool>();
            }

            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { wpf.updateTheGuiFromConfig(); } catch { }
                }));
            }

            await WriteJsonResponseAsync(stream, 200, "OK", BuildRudderPayload()).ConfigureAwait(false);
        }

        private async Task HandleRudderToggleAsync(NetworkStream stream)
        {
            DIYFFBPedalControlUI wpf = _plugin.wpfHandle;
            if (wpf != null)
            {
                TaskCompletionSource<bool> tcs = new TaskCompletionSource<bool>();
                _ = wpf.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        wpf.RudderActions();
                        tcs.TrySetResult(true);
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                    }
                }));
                await tcs.Task.ConfigureAwait(false);
                await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, rudderActive = _plugin.Rudder_status }).ConfigureAwait(false);
            }
            else
            {
                _plugin.Rudder_enable_flag = true;
                await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, note = "WPF UI not opened; flagged Rudder toggle" }).ConfigureAwait(false);
            }
        }

        private async Task HandleRudderToeBrakeAsync(NetworkStream stream)
        {
            _plugin.Rudder_brake_enable_flag = true;
            await WriteJsonResponseAsync(stream, 200, "OK", new { ok = true, toeBrakeActive = _plugin.Rudder_brake_status }).ConfigureAwait(false);
        }

        private object ConfigToDto(int pedal, DAP_config_st cfg)
        {
            payloadPedalConfig p = cfg.payloadPedalConfig_;
            bool absEnabled = _plugin.Settings?.ABS_enable_flag != null &&
                              _plugin.Settings.ABS_enable_flag.Length > pedal &&
                              _plugin.Settings.ABS_enable_flag[pedal] != 0;

            return new
            {
                pedal = pedal,
                pedalName = PedalNames[pedal],
                pedalStartPosition = p.pedalStartPosition,
                pedalEndPosition = p.pedalEndPosition,
                maxForce = p.maxForce,
                preloadForce = p.preloadForce,
                virtualPedalDamping = p.virtualPedalDamping_u8,
                dampingProgression = p.dampingProgression_u8,
                coulombFriction = p.coulombFrictionIn0p1N_u8,
                virtualPedalMass = p.virtualPedalMass_u8,
                curve = new
                {
                    count = p.quantityOfControl,
                    travel = new int[11]
                    {
                        p.relativeTravel00, p.relativeTravel01, p.relativeTravel02, p.relativeTravel03,
                        p.relativeTravel04, p.relativeTravel05, p.relativeTravel06, p.relativeTravel07,
                        p.relativeTravel08, p.relativeTravel09, p.relativeTravel10
                    },
                    force = new int[11]
                    {
                        p.relativeForce00, p.relativeForce01, p.relativeForce02, p.relativeForce03,
                        p.relativeForce04, p.relativeForce05, p.relativeForce06, p.relativeForce07,
                        p.relativeForce08, p.relativeForce09, p.relativeForce10
                    }
                },
                abs = new
                {
                    enabled = absEnabled,
                    frequency = p.absFrequency,
                    amplitude = p.absAmplitude,
                    pattern = p.absPattern,
                    forceOrTravel = p.absForceOrTarvelBit
                },
                bitePoint = new
                {
                    enabled = p.BP_trigger != 0,
                    triggerValue = p.BP_trigger_value,
                    amplitude = p.BP_amp,
                    frequency = p.BP_freq
                },
                joystickMapping = new
                {
                    travelAsOutput = p.travelAsJoystickOutput_u8 != 0,
                    maxGameOutput = p.maxGameOutput,
                    count = p.numOfJoystickMapControl,
                    orig = new int[11]
                    {
                        p.joystickMapOrig00, p.joystickMapOrig01, p.joystickMapOrig02, p.joystickMapOrig03,
                        p.joystickMapOrig04, p.joystickMapOrig05, p.joystickMapOrig06, p.joystickMapOrig07,
                        p.joystickMapOrig08, p.joystickMapOrig09, p.joystickMapOrig10
                    },
                    mapped = new int[11]
                    {
                        p.joystickMapMapped00, p.joystickMapMapped01, p.joystickMapMapped02, p.joystickMapMapped03,
                        p.joystickMapMapped04, p.joystickMapMapped05, p.joystickMapMapped06, p.joystickMapMapped07,
                        p.joystickMapMapped08, p.joystickMapMapped09, p.joystickMapMapped10
                    }
                },
                kinematics = new
                {
                    locked = _plugin.Settings?.HardwareLocked != null && _plugin.Settings.HardwareLocked.Length > pedal && _plugin.Settings.HardwareLocked[pedal],
                    a = p.lengthPedal_a,
                    b = p.lengthPedal_b,
                    cHorizontal = p.lengthPedal_c_horizontal,
                    cVertical = p.lengthPedal_c_vertical,
                    d = p.lengthPedal_d,
                    travel = p.lengthPedal_travel
                },
                hardware = new
                {
                    loadcellCapacity = (int)p.loadcell_rating * 2,
                    spindlePitch = p.spindlePitch_mmPerRev_u8 == 0 ? 5 : (int)p.spindlePitch_mmPerRev_u8,
                    invertLoadcell = p.invertLoadcellReading_u8 != 0,
                    invertMotor = p.invertMotorDirection_u8 != 0,
                    brakeResistorMode = Math.Min((int)p.enableBrakeResistor_u8, 2),
                    brakeResistorResistance = p.brakeResistorResistance_Ohm_u8 == 0 ? 10 : (int)p.brakeResistorResistance_Ohm_u8,
                    stepLossRecovery = ((p.stepLossFunctionFlags_u8 >> 0) & 1) != 0,
                    crashDetection = ((p.stepLossFunctionFlags_u8 >> 1) & 1) != 0,
                    wakeOnPluginOnly = p.wakeOnPluginOnly_u8 != 0
                },
                servo = new
                {
                    endstopDetectionThreshold = p.endstopDetectionThreshold,
                    idleTimeout = p.servoIdleTimeout
                },
                loadCellFilter = new
                {
                    filterOrder = p.kf_modelOrder > 3 ? 0 : p.kf_modelOrder, // 4 = removed IMM filter
                    filterSpeed = p.kf_modelNoise,
                    joystickDenoise = p.kf_Joystick_u8 != 0,
                    joystickSmoothing = p.kf_modelNoise_joystick
                },
                globalEffects = new
                {
                    minForceForEffects = p.minForceForEffects
                }
            };
        }

        private void ApplyDtoToConfig(int pedal, JObject dto, ref DAP_config_st cfg, out bool kinematicsModified)
        {
            kinematicsModified = false;
            payloadPedalConfig p = cfg.payloadPedalConfig_;

            if (dto["pedalStartPosition"] != null) p.pedalStartPosition = ClampByte(dto["pedalStartPosition"].Value<int>(), 0, 99);
            if (dto["pedalEndPosition"] != null) p.pedalEndPosition = ClampByte(dto["pedalEndPosition"].Value<int>(), 1, 100);
            if (p.pedalEndPosition <= p.pedalStartPosition)
            {
                p.pedalEndPosition = (byte)Math.Min(100, p.pedalStartPosition + 1);
            }

            if (dto["maxForce"] != null) p.maxForce = Math.Max(1.0f, Math.Min(250.0f, dto["maxForce"].Value<float>()));
            if (dto["preloadForce"] != null) p.preloadForce = Math.Max(0.0f, Math.Min(p.maxForce, dto["preloadForce"].Value<float>()));

            if (dto["virtualPedalDamping"] != null) p.virtualPedalDamping_u8 = ClampByte(dto["virtualPedalDamping"].Value<int>(), 0, 255);
            if (dto["dampingProgression"] != null) p.dampingProgression_u8 = ClampByte(dto["dampingProgression"].Value<int>(), 0, 255);
            if (dto["coulombFriction"] != null) p.coulombFrictionIn0p1N_u8 = ClampByte(dto["coulombFriction"].Value<int>(), 0, 255);
            if (dto["virtualPedalMass"] != null) p.virtualPedalMass_u8 = ClampByte(dto["virtualPedalMass"].Value<int>(), 0, 255);

            JObject curve = dto["curve"] as JObject;
            if (curve != null)
            {
                if (curve["count"] != null) p.quantityOfControl = ClampByte(curve["count"].Value<int>(), 2, 11);
                JArray travel = curve["travel"] as JArray;
                if (travel != null) ApplyCurveArray(travel, ref p, true);
                JArray force = curve["force"] as JArray;
                if (force != null) ApplyCurveArray(force, ref p, false);
            }

            JObject abs = dto["abs"] as JObject;
            if (abs != null)
            {
                if (abs["enabled"] != null && _plugin.Settings?.ABS_enable_flag != null && _plugin.Settings.ABS_enable_flag.Length > pedal)
                {
                    _plugin.Settings.ABS_enable_flag[pedal] = abs["enabled"].Value<bool>() ? 1 : 0;
                }
                if (abs["frequency"] != null) p.absFrequency = ClampByte(abs["frequency"].Value<int>(), 0, 255);
                if (abs["amplitude"] != null) p.absAmplitude = ClampByte(abs["amplitude"].Value<int>(), 0, 255);
                if (abs["pattern"] != null) p.absPattern = ClampByte(abs["pattern"].Value<int>(), 0, 1);
                if (abs["forceOrTravel"] != null) p.absForceOrTarvelBit = ClampByte(abs["forceOrTravel"].Value<int>(), 0, 1);
            }

            JObject bp = dto["bitePoint"] as JObject;
            if (bp != null)
            {
                if (bp["enabled"] != null) p.BP_trigger = (byte)(bp["enabled"].Value<bool>() ? 1 : 0);
                if (bp["triggerValue"] != null) p.BP_trigger_value = ClampByte(bp["triggerValue"].Value<int>(), 0, 100);
                if (bp["amplitude"] != null) p.BP_amp = ClampByte(bp["amplitude"].Value<int>(), 0, 255);
                if (bp["frequency"] != null) p.BP_freq = ClampByte(bp["frequency"].Value<int>(), 0, 255);
            }

            JObject jm = dto["joystickMapping"] as JObject;
            if (jm != null)
            {
                if (jm["travelAsOutput"] != null) p.travelAsJoystickOutput_u8 = (byte)(jm["travelAsOutput"].Value<bool>() ? 1 : 0);
                if (jm["maxGameOutput"] != null) p.maxGameOutput = ClampByte(jm["maxGameOutput"].Value<int>(), 1, 100);
                if (jm["count"] != null) p.numOfJoystickMapControl = ClampByte(jm["count"].Value<int>(), 2, 11);
                JArray orig = jm["orig"] as JArray;
                if (orig != null) ApplyJoystickArray(orig, ref p, true);
                JArray mapped = jm["mapped"] as JArray;
                if (mapped != null) ApplyJoystickArray(mapped, ref p, false);
            }

            JObject kin = dto["kinematics"] as JObject;
            if (kin != null)
            {
                if (kin["locked"] != null && _plugin.Settings?.HardwareLocked != null && _plugin.Settings.HardwareLocked.Length > pedal)
                {
                    bool lockedVal = kin["locked"].Value<bool>();
                    _plugin.Settings.HardwareLocked[pedal] = lockedVal;
                    if (lockedVal) kinematicsModified = true;
                }

                bool isLocked = _plugin.Settings?.HardwareLocked != null && _plugin.Settings.HardwareLocked.Length > pedal && _plugin.Settings.HardwareLocked[pedal];
                if (!isLocked)
                {
                    if (kin["a"] != null) { p.lengthPedal_a = ClampShort(kin["a"].Value<int>(), 1, 500); kinematicsModified = true; }
                    if (kin["b"] != null) { p.lengthPedal_b = ClampShort(kin["b"].Value<int>(), 1, 500); kinematicsModified = true; }
                    if (kin["cHorizontal"] != null) { p.lengthPedal_c_horizontal = ClampShort(kin["cHorizontal"].Value<int>(), -300, 500); kinematicsModified = true; }
                    if (kin["cVertical"] != null) { p.lengthPedal_c_vertical = ClampShort(kin["cVertical"].Value<int>(), -300, 500); kinematicsModified = true; }
                    if (kin["d"] != null) { p.lengthPedal_d = ClampShort(kin["d"].Value<int>(), 0, 500); kinematicsModified = true; }
                    if (kin["travel"] != null) { p.lengthPedal_travel = ClampShort(kin["travel"].Value<int>(), 1, 500); kinematicsModified = true; }
                }
            }

            JObject hw = dto["hardware"] as JObject;
            if (hw != null)
            {
                bool isLocked = _plugin.Settings?.HardwareLocked != null && _plugin.Settings.HardwareLocked.Length > pedal && _plugin.Settings.HardwareLocked[pedal];
                if (!isLocked)
                {
                    if (hw["loadcellCapacity"] != null)
                    {
                        int capKg = Math.Max(2, Math.Min(510, hw["loadcellCapacity"].Value<int>()));
                        p.loadcell_rating = (byte)Math.Min(255, (capKg + 1) / 2);
                        kinematicsModified = true;
                    }
                    if (hw["spindlePitch"] != null)
                    {
                        p.spindlePitch_mmPerRev_u8 = ClampByte(hw["spindlePitch"].Value<int>(), 1, 10);
                        kinematicsModified = true;
                    }
                    if (hw["invertLoadcell"] != null)
                    {
                        p.invertLoadcellReading_u8 = (byte)(hw["invertLoadcell"].Value<bool>() ? 1 : 0);
                        kinematicsModified = true;
                    }
                    if (hw["invertMotor"] != null)
                    {
                        p.invertMotorDirection_u8 = (byte)(hw["invertMotor"].Value<bool>() ? 1 : 0);
                        kinematicsModified = true;
                    }
                    if (hw["brakeResistorMode"] != null)
                    {
                        p.enableBrakeResistor_u8 = ClampByte(hw["brakeResistorMode"].Value<int>(), 0, 2);
                        kinematicsModified = true;
                    }
                    if (hw["brakeResistorResistance"] != null)
                    {
                        p.brakeResistorResistance_Ohm_u8 = ClampByte(hw["brakeResistorResistance"].Value<int>(), 1, 255);
                        kinematicsModified = true;
                    }
                    if (hw["stepLossRecovery"] != null)
                    {
                        if (hw["stepLossRecovery"].Value<bool>())
                            p.stepLossFunctionFlags_u8 |= (1 << 0);
                        else
                            p.stepLossFunctionFlags_u8 = (byte)(p.stepLossFunctionFlags_u8 & ~(1 << 0));
                        kinematicsModified = true;
                    }
                    if (hw["crashDetection"] != null)
                    {
                        if (hw["crashDetection"].Value<bool>())
                            p.stepLossFunctionFlags_u8 |= (1 << 1);
                        else
                            p.stepLossFunctionFlags_u8 = (byte)(p.stepLossFunctionFlags_u8 & ~(1 << 1));
                        kinematicsModified = true;
                    }
                    if (hw["wakeOnPluginOnly"] != null)
                    {
                        p.wakeOnPluginOnly_u8 = (byte)(hw["wakeOnPluginOnly"].Value<bool>() ? 1 : 0);
                        kinematicsModified = true;
                    }
                }
            }

            JObject servo = dto["servo"] as JObject;
            if (servo != null)
            {
                if (servo["endstopDetectionThreshold"] != null) { p.endstopDetectionThreshold = ClampByte(servo["endstopDetectionThreshold"].Value<int>(), 10, 50); kinematicsModified = true; }
                if (servo["idleTimeout"] != null) { p.servoIdleTimeout = ClampByte(servo["idleTimeout"].Value<int>(), 0, 50); kinematicsModified = true; }
            }

            JObject lcf = dto["loadCellFilter"] as JObject;
            if (lcf != null)
            {
                if (lcf["filterOrder"] != null) p.kf_modelOrder = ClampByte(lcf["filterOrder"].Value<int>(), 0, 3);
                if (lcf["filterSpeed"] != null) p.kf_modelNoise = ClampByte(lcf["filterSpeed"].Value<int>(), 1, 255);
                if (lcf["joystickDenoise"] != null) p.kf_Joystick_u8 = (byte)(lcf["joystickDenoise"].Value<bool>() ? 1 : 0);
                if (lcf["joystickSmoothing"] != null) p.kf_modelNoise_joystick = ClampByte(lcf["joystickSmoothing"].Value<int>(), 1, 255);
            }

            JObject ge = dto["globalEffects"] as JObject;
            if (ge != null)
            {
                if (ge["minForceForEffects"] != null) p.minForceForEffects = ClampByte(ge["minForceForEffects"].Value<int>(), 0, 10);
            }

            cfg.payloadPedalConfig_ = p;
        }

        private static void ApplyJoystickArray(JArray arr, ref payloadPedalConfig p, bool isOrig)
        {
            byte[] vals = new byte[11];
            vals[0] = isOrig ? p.joystickMapOrig00 : p.joystickMapMapped00;
            vals[1] = isOrig ? p.joystickMapOrig01 : p.joystickMapMapped01;
            vals[2] = isOrig ? p.joystickMapOrig02 : p.joystickMapMapped02;
            vals[3] = isOrig ? p.joystickMapOrig03 : p.joystickMapMapped03;
            vals[4] = isOrig ? p.joystickMapOrig04 : p.joystickMapMapped04;
            vals[5] = isOrig ? p.joystickMapOrig05 : p.joystickMapMapped05;
            vals[6] = isOrig ? p.joystickMapOrig06 : p.joystickMapMapped06;
            vals[7] = isOrig ? p.joystickMapOrig07 : p.joystickMapMapped07;
            vals[8] = isOrig ? p.joystickMapOrig08 : p.joystickMapMapped08;
            vals[9] = isOrig ? p.joystickMapOrig09 : p.joystickMapMapped09;
            vals[10] = isOrig ? p.joystickMapOrig10 : p.joystickMapMapped10;

            int count = Math.Min(11, arr.Count);
            for (int i = 0; i < count; i++)
            {
                vals[i] = ClampByte(arr[i].Value<int>(), 0, 100);
            }

            if (isOrig)
            {
                p.joystickMapOrig00 = vals[0]; p.joystickMapOrig01 = vals[1]; p.joystickMapOrig02 = vals[2];
                p.joystickMapOrig03 = vals[3]; p.joystickMapOrig04 = vals[4]; p.joystickMapOrig05 = vals[5];
                p.joystickMapOrig06 = vals[6]; p.joystickMapOrig07 = vals[7]; p.joystickMapOrig08 = vals[8];
                p.joystickMapOrig09 = vals[9]; p.joystickMapOrig10 = vals[10];
            }
            else
            {
                p.joystickMapMapped00 = vals[0]; p.joystickMapMapped01 = vals[1]; p.joystickMapMapped02 = vals[2];
                p.joystickMapMapped03 = vals[3]; p.joystickMapMapped04 = vals[4]; p.joystickMapMapped05 = vals[5];
                p.joystickMapMapped06 = vals[6]; p.joystickMapMapped07 = vals[7]; p.joystickMapMapped08 = vals[8];
                p.joystickMapMapped09 = vals[9]; p.joystickMapMapped10 = vals[10];
            }
        }

        private static short ClampShort(int v, int min, int max)
        {
            if (v < min) return (short)min;
            if (v > max) return (short)max;
            return (short)v;
        }

        private static void ApplyCurveArray(JArray arr, ref payloadPedalConfig p, bool isTravel)
        {
            byte[] vals = new byte[11];
            vals[0] = isTravel ? p.relativeTravel00 : p.relativeForce00;
            vals[1] = isTravel ? p.relativeTravel01 : p.relativeForce01;
            vals[2] = isTravel ? p.relativeTravel02 : p.relativeForce02;
            vals[3] = isTravel ? p.relativeTravel03 : p.relativeForce03;
            vals[4] = isTravel ? p.relativeTravel04 : p.relativeForce04;
            vals[5] = isTravel ? p.relativeTravel05 : p.relativeForce05;
            vals[6] = isTravel ? p.relativeTravel06 : p.relativeForce06;
            vals[7] = isTravel ? p.relativeTravel07 : p.relativeForce07;
            vals[8] = isTravel ? p.relativeTravel08 : p.relativeForce08;
            vals[9] = isTravel ? p.relativeTravel09 : p.relativeForce09;
            vals[10] = isTravel ? p.relativeTravel10 : p.relativeForce10;

            int count = Math.Min(11, arr.Count);
            for (int i = 0; i < count; i++)
            {
                vals[i] = ClampByte(arr[i].Value<int>(), 0, 100);
            }

            if (isTravel)
            {
                p.relativeTravel00 = vals[0]; p.relativeTravel01 = vals[1]; p.relativeTravel02 = vals[2];
                p.relativeTravel03 = vals[3]; p.relativeTravel04 = vals[4]; p.relativeTravel05 = vals[5];
                p.relativeTravel06 = vals[6]; p.relativeTravel07 = vals[7]; p.relativeTravel08 = vals[8];
                p.relativeTravel09 = vals[9]; p.relativeTravel10 = vals[10];
            }
            else
            {
                p.relativeForce00 = vals[0]; p.relativeForce01 = vals[1]; p.relativeForce02 = vals[2];
                p.relativeForce03 = vals[3]; p.relativeForce04 = vals[4]; p.relativeForce05 = vals[5];
                p.relativeForce06 = vals[6]; p.relativeForce07 = vals[7]; p.relativeForce08 = vals[8];
                p.relativeForce09 = vals[9]; p.relativeForce10 = vals[10];
            }
        }

        private static double SanitizeDouble(double v)
        {
            return double.IsNaN(v) || double.IsInfinity(v) ? 0.0 : v;
        }

        private static byte ClampByte(int v, int min, int max)
        {
            if (v < min) return (byte)min;
            if (v > max) return (byte)max;
            return (byte)v;
        }

        private static bool TryParsePedalParam(HttpReq req, out int pedal)
        {
            pedal = 1;
            string raw;
            if (!req.Query.TryGetValue("pedal", out raw) || string.IsNullOrEmpty(raw)) return true;
            if (!int.TryParse(raw, out pedal)) return false;
            return pedal >= 0 && pedal <= 2;
        }

        private static readonly ConcurrentDictionary<string, byte[]> DashboardCardImageCache =
            new ConcurrentDictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> AllowedCardImages = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "card_bridge_on.png",
            "card_bridge_off.png",
            "card_clutch_on.png",
            "card_brake_on.png",
            "card_throttle_on.png",
            "card_pedal_off.png"
        };

        private static byte[] LoadDashboardCardImage(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName) || !AllowedCardImages.Contains(fileName))
                return null;

            return DashboardCardImageCache.GetOrAdd(fileName, name =>
            {
                try
                {
                    string asmDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                    if (!string.IsNullOrEmpty(asmDir))
                    {
                        string diskPath = Path.Combine(asmDir, "Images", "DashboardCards", name);
                        if (File.Exists(diskPath))
                            return File.ReadAllBytes(diskPath);
                    }
                }
                catch { }

                try
                {
                    Assembly asm = Assembly.GetExecutingAssembly();
                    string gResName = asm.GetManifestResourceNames()
                        .FirstOrDefault(n => n.EndsWith(".g.resources", StringComparison.OrdinalIgnoreCase));
                    if (!string.IsNullOrEmpty(gResName))
                    {
                        string targetKey = "images/dashboardcards/" + name.ToLowerInvariant();
                        using (Stream s = asm.GetManifestResourceStream(gResName))
                        {
                            if (s != null)
                            {
                                using (var rs = new System.Resources.ResourceSet(s))
                                {
                                    foreach (System.Collections.DictionaryEntry entry in rs)
                                    {
                                        if (string.Equals(entry.Key as string, targetKey, StringComparison.OrdinalIgnoreCase))
                                        {
                                            if (entry.Value is Stream resStream)
                                            {
                                                using (resStream)
                                                using (var ms = new MemoryStream())
                                                {
                                                    resStream.CopyTo(ms);
                                                    return ms.ToArray();
                                                }
                                            }
                                            if (entry.Value is byte[] rawBytes)
                                                return rawBytes;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }

                return null;
            });
        }

        private static string LoadIndexHtml()
        {
            try
            {
                string asmDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
                if (!string.IsNullOrEmpty(asmDir))
                {
                    string diskPath = Path.Combine(asmDir, "Web", "index.html");
                    if (File.Exists(diskPath))
                    {
                        return File.ReadAllText(diskPath, Encoding.UTF8);
                    }
                }
            }
            catch { }

            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                string resName = asm.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith("Web.index.html", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(resName))
                {
                    using (Stream stream = asm.GetManifestResourceStream(resName))
                    {
                        if (stream != null)
                        {
                            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                            {
                                return reader.ReadToEnd();
                            }
                        }
                    }
                }
            }
            catch { }

            return "<html><body><h2>DIY FFB Pedal Web UI resource not found.</h2></body></html>";
        }

        private static async Task<HttpReq> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
        {
            byte[] buf = new byte[4096];
            using (MemoryStream ms = new MemoryStream())
            {
                int headerEnd = -1;
                while (headerEnd < 0)
                {
                    int read = await stream.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false);
                    if (read <= 0) return null;
                    ms.Write(buf, 0, read);
                    if (ms.Length > MaxHeaderBytes) return null;

                    byte[] current = ms.GetBuffer();
                    int len = (int)ms.Length;
                    headerEnd = FindHeaderEnd(current, len);
                }

                byte[] all = ms.GetBuffer();
                int totalLen = (int)ms.Length;
                string headerText = Encoding.ASCII.GetString(all, 0, headerEnd);
                string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                if (lines.Length == 0) return null;

                string[] reqLine = lines[0].Split(' ');
                if (reqLine.Length < 2) return null;

                string method = reqLine[0].Trim();
                string target = reqLine[1].Trim();
                string path = target;
                var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                int qIdx = target.IndexOf('?');
                if (qIdx >= 0)
                {
                    path = target.Substring(0, qIdx);
                    string qs = target.Substring(qIdx + 1);
                    foreach (string part in qs.Split('&'))
                    {
                        if (string.IsNullOrEmpty(part)) continue;
                        int eq = part.IndexOf('=');
                        if (eq >= 0)
                        {
                            string k = Uri.UnescapeDataString(part.Substring(0, eq).Replace('+', ' '));
                            string v = Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' '));
                            query[k] = v;
                        }
                        else
                        {
                            query[Uri.UnescapeDataString(part.Replace('+', ' '))] = "";
                        }
                    }
                }

                path = path.TrimEnd('/');
                if (string.IsNullOrEmpty(path)) path = "/";

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 1; i < lines.Length; i++)
                {
                    int colon = lines[i].IndexOf(':');
                    if (colon > 0)
                    {
                        string hk = lines[i].Substring(0, colon).Trim();
                        string hv = lines[i].Substring(colon + 1).Trim();
                        headers[hk] = hv;
                    }
                }

                int bodyOffset = headerEnd + 4;
                int leftoverLen = totalLen - bodyOffset;
                string body = string.Empty;

                string clStr;
                int contentLen;
                if (headers.TryGetValue("Content-Length", out clStr) && int.TryParse(clStr, out contentLen) && contentLen > 0)
                {
                    if (contentLen > MaxBodyBytes) return null;
                    byte[] bodyBytes = new byte[contentLen];
                    int copied = Math.Min(leftoverLen, contentLen);
                    if (copied > 0)
                    {
                        Buffer.BlockCopy(all, bodyOffset, bodyBytes, 0, copied);
                    }
                    if (copied < contentLen)
                    {
                        if (!await ReadExactAsync(stream, bodyBytes, copied, contentLen - copied, ct).ConfigureAwait(false))
                        {
                            return null;
                        }
                    }
                    body = Encoding.UTF8.GetString(bodyBytes);
                }

                return new HttpReq
                {
                    Method = method,
                    Path = path,
                    Query = query,
                    Headers = headers,
                    Body = body
                };
            }
        }

        private static int FindHeaderEnd(byte[] buf, int len)
        {
            for (int i = 0; i <= len - 4; i++)
            {
                if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10)
                {
                    return i;
                }
            }
            return -1;
        }

        private static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buf, int offset, int count, CancellationToken ct)
        {
            int total = 0;
            while (total < count)
            {
                int n = await stream.ReadAsync(buf, offset + total, count - total, ct).ConfigureAwait(false);
                if (n <= 0) return false;
                total += n;
            }
            return true;
        }

        private static Task WriteJsonResponseAsync(NetworkStream stream, int code, string reason, object data)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(data));
            return WriteHttpResponseAsync(stream, code, reason, "application/json; charset=utf-8", bytes);
        }

        private static async Task WriteHttpResponseAsync(NetworkStream stream, int code, string reason, string contentType, byte[] body)
        {
            string headers =
                "HTTP/1.1 " + code + " " + reason + "\r\n" +
                "Content-Type: " + contentType + "\r\n" +
                "Content-Length: " + body.Length + "\r\n" +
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
            await stream.FlushAsync().ConfigureAwait(false);
        }

        private sealed class HttpReq
        {
            public string Method;
            public string Path;
            public Dictionary<string, string> Query;
            public Dictionary<string, string> Headers;
            public string Body;
        }

        private sealed class WsClient
        {
            private readonly TcpClient _tcp;
            private readonly NetworkStream _stream;
            private readonly SemaphoreSlim _writeLock = new SemaphoreSlim(1, 1);
            private volatile bool _closed;

            public WsClient(TcpClient tcp, NetworkStream stream)
            {
                _tcp = tcp;
                _stream = stream;
            }

            public bool IsOpen { get { return !_closed && _tcp.Connected; } }

            public async Task<bool> SendFrameAsync(byte opcode, byte[] payload, CancellationToken ct)
            {
                if (_closed) return false;
                byte[] frame = EncodeWsFrame(opcode, payload);
                try
                {
                    await _writeLock.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        if (_closed) return false;
                        await _stream.WriteAsync(frame, 0, frame.Length, ct).ConfigureAwait(false);
                        return true;
                    }
                    finally
                    {
                        _writeLock.Release();
                    }
                }
                catch
                {
                    _closed = true;
                    return false;
                }
            }

            public void CloseQuietly()
            {
                _closed = true;
                try { _tcp.Close(); } catch { }
                try { _writeLock.Dispose(); } catch { }
            }

            private static byte[] EncodeWsFrame(byte opcode, byte[] payload)
            {
                int len = payload != null ? payload.Length : 0;
                int headerLen = len < 126 ? 2 : (len <= 65535 ? 4 : 10);
                byte[] frame = new byte[headerLen + len];
                frame[0] = (byte)(0x80 | (opcode & 0x0F));
                if (len < 126)
                {
                    frame[1] = (byte)len;
                }
                else if (len <= 65535)
                {
                    frame[1] = 126;
                    frame[2] = (byte)((len >> 8) & 0xFF);
                    frame[3] = (byte)(len & 0xFF);
                }
                else
                {
                    frame[1] = 127;
                    ulong ulen = (ulong)len;
                    for (int i = 0; i < 8; i++)
                    {
                        frame[9 - i] = (byte)(ulen & 0xFF);
                        ulen >>= 8;
                    }
                }
                if (len > 0)
                {
                    Buffer.BlockCopy(payload, 0, frame, headerLen, len);
                }
                return frame;
            }
        }
    }
}
