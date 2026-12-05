using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DiyFfbPedal
{
    /// <summary>
    /// Minimal zero-dependency RFC 6762 mDNS responder that advertises
    /// "pedal.local" (and _http._tcp.local) on the LAN so phones and tablets
    /// can open http://pedal.local:8085/ without looking up IP addresses.
    /// </summary>
    public sealed class MdnsResponder : IDisposable
    {
        private static readonly IPAddress MdnsMulticastIp = IPAddress.Parse("224.0.0.251");
        private const int MdnsPort = 5353;

        private readonly string _hostName;      // e.g. "pedal.local"
        private readonly string _serviceName;   // e.g. "Pedal Control Panel._http._tcp.local"
        private readonly int _httpPort;

        private UdpClient _udp;
        private CancellationTokenSource _cts;
        private Task _listenTask;
        private bool _disposed;

        public MdnsResponder(string hostName, int httpPort)
        {
            _hostName = string.IsNullOrWhiteSpace(hostName) ? "pedal.local" : hostName.Trim().TrimEnd('.');
            _serviceName = "Pedal Control Panel._http._tcp.local";
            _httpPort = httpPort;
        }

        public void Start()
        {
            if (_disposed || _udp != null) return;

            try
            {
                UdpClient udp = new UdpClient(AddressFamily.InterNetwork);
                udp.ExclusiveAddressUse = false;
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, MdnsPort));
                udp.MulticastLoopback = true;

                foreach (IPAddress localIp in GetCandidateIPv4Addresses())
                {
                    try
                    {
                        udp.JoinMulticastGroup(MdnsMulticastIp, localIp);
                    }
                    catch { }
                }

                try
                {
                    udp.JoinMulticastGroup(MdnsMulticastIp);
                }
                catch { }

                _udp = udp;
                _cts = new CancellationTokenSource();
                _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token));

                SendAnnouncement();
                SimHub.Logging.Current.Info(string.Format("DIY FFB Pedal mDNS responder started for http://{0}:{1}/", _hostName, _httpPort));
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn("DIY FFB Pedal mDNS responder failed to start: " + ex.Message);
                Stop();
            }
        }

        public void Stop()
        {
            try { _cts?.Cancel(); } catch { }
            try { _udp?.Close(); } catch { }
            _udp = null;
            try { _cts?.Dispose(); } catch { }
            _cts = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
        }

        private async Task ListenLoopAsync(CancellationToken ct)
        {
            IPEndPoint multicastEp = new IPEndPoint(MdnsMulticastIp, MdnsPort);
            while (!ct.IsCancellationRequested && _udp != null)
            {
                UdpReceiveResult res;
                try
                {
                    res = await _udp.ReceiveAsync().ConfigureAwait(false);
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
                catch
                {
                    continue;
                }

                try
                {
                    HandlePacket(res.Buffer, res.RemoteEndPoint, multicastEp);
                }
                catch { }
            }
        }

        private void HandlePacket(byte[] data, IPEndPoint remoteEp, IPEndPoint multicastEp)
        {
            if (data == null || data.Length < 12) return;

            ushort flags = ReadUInt16(data, 2);
            if ((flags & 0x8000) != 0) return; // Ignore responses, only handle queries

            ushort qdCount = ReadUInt16(data, 4);
            if (qdCount == 0) return;

            int offset = 12;
            bool wantA = false;
            bool wantPtr = false;
            bool wantSrv = false;
            bool unicastReply = false;

            for (int q = 0; q < qdCount && offset < data.Length; q++)
            {
                string qname;
                if (!TryReadName(data, ref offset, out qname)) return;
                if (offset + 4 > data.Length) return;

                ushort qtype = ReadUInt16(data, offset);
                ushort qclass = ReadUInt16(data, offset + 2);
                offset += 4;

                bool qu = (qclass & 0x8000) != 0;
                if (string.Equals(qname, _hostName, StringComparison.OrdinalIgnoreCase))
                {
                    if (qtype == 1 || qtype == 255)
                    {
                        wantA = true;
                        if (qu) unicastReply = true;
                    }
                }
                else if (string.Equals(qname, "_http._tcp.local", StringComparison.OrdinalIgnoreCase))
                {
                    if (qtype == 12 || qtype == 255)
                    {
                        wantPtr = true;
                        if (qu) unicastReply = true;
                    }
                }
                else if (string.Equals(qname, _serviceName, StringComparison.OrdinalIgnoreCase))
                {
                    if (qtype == 33 || qtype == 16 || qtype == 255)
                    {
                        wantSrv = true;
                        if (qu) unicastReply = true;
                    }
                }
            }

            if (!wantA && !wantPtr && !wantSrv) return;

            IPAddress localIp = GetPrimaryIPv4();
            if (localIp == null) return;

            byte[] response = BuildResponsePacket(localIp, wantA || wantSrv || wantPtr, wantPtr, wantSrv || wantPtr);
            if (_udp == null) return;

            if (unicastReply && remoteEp != null)
            {
                _udp.Send(response, response.Length, remoteEp);
            }
            else
            {
                _udp.Send(response, response.Length, multicastEp);
            }
        }

        private void SendAnnouncement()
        {
            try
            {
                IPAddress localIp = GetPrimaryIPv4();
                if (localIp == null || _udp == null) return;
                byte[] pkt = BuildResponsePacket(localIp, true, true, true);
                _udp.Send(pkt, pkt.Length, new IPEndPoint(MdnsMulticastIp, MdnsPort));
            }
            catch { }
        }

        private byte[] BuildResponsePacket(IPAddress ip, bool includeA, bool includePtr, bool includeSrv)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                ushort answerCount = 0;
                if (includeA) answerCount++;
                if (includePtr) answerCount++;
                if (includeSrv) answerCount += 2; // SRV + TXT

                WriteUInt16(ms, 0);          // Transaction ID = 0 for mDNS
                WriteUInt16(ms, 0x8400);     // Standard query response, Authoritative
                WriteUInt16(ms, 0);          // QDCOUNT
                WriteUInt16(ms, answerCount);// ANCOUNT
                WriteUInt16(ms, 0);          // NSCOUNT
                WriteUInt16(ms, 0);          // ARCOUNT

                if (includeA)
                {
                    WriteName(ms, _hostName);
                    WriteUInt16(ms, 1);      // Type A
                    WriteUInt16(ms, 0x8001); // Class IN + Cache Flush
                    WriteUInt32(ms, 120);    // TTL 120s
                    WriteUInt16(ms, 4);      // RDLENGTH
                    byte[] ipBytes = ip.GetAddressBytes();
                    ms.Write(ipBytes, 0, 4);
                }

                if (includePtr)
                {
                    byte[] svcBytes = EncodeName(_serviceName);
                    WriteName(ms, "_http._tcp.local");
                    WriteUInt16(ms, 12);     // Type PTR
                    WriteUInt16(ms, 0x0001); // Class IN
                    WriteUInt32(ms, 120);
                    WriteUInt16(ms, (ushort)svcBytes.Length);
                    ms.Write(svcBytes, 0, svcBytes.Length);
                }

                if (includeSrv)
                {
                    byte[] targetBytes = EncodeName(_hostName);
                    WriteName(ms, _serviceName);
                    WriteUInt16(ms, 33);     // Type SRV
                    WriteUInt16(ms, 0x8001); // Class IN + Cache Flush
                    WriteUInt32(ms, 120);
                    WriteUInt16(ms, (ushort)(6 + targetBytes.Length));
                    WriteUInt16(ms, 0);      // Priority
                    WriteUInt16(ms, 0);      // Weight
                    WriteUInt16(ms, (ushort)_httpPort);
                    ms.Write(targetBytes, 0, targetBytes.Length);

                    byte[] txt = Encoding.ASCII.GetBytes("path=/");
                    WriteName(ms, _serviceName);
                    WriteUInt16(ms, 16);     // Type TXT
                    WriteUInt16(ms, 0x8001); // Class IN + Cache Flush
                    WriteUInt32(ms, 120);
                    WriteUInt16(ms, (ushort)(1 + txt.Length));
                    ms.WriteByte((byte)txt.Length);
                    ms.Write(txt, 0, txt.Length);
                }

                return ms.ToArray();
            }
        }

        private static IPAddress GetPrimaryIPv4()
        {
            List<IPAddress> list = GetCandidateIPv4Addresses();
            return list.Count > 0 ? list[0] : null;
        }

        private static List<IPAddress> GetCandidateIPv4Addresses()
        {
            var withGateway = new List<IPAddress>();
            var fallback = new List<IPAddress>();

            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    IPInterfaceProperties props = ni.GetIPProperties();
                    bool hasGw = props.GatewayAddresses != null &&
                                 props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                                                 !IPAddress.Any.Equals(g.Address));

                    foreach (UnicastIPAddressInformation ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (IPAddress.IsLoopback(ua.Address)) continue;

                        if (hasGw) withGateway.Add(ua.Address);
                        else fallback.Add(ua.Address);
                    }
                }
            }
            catch { }

            withGateway.AddRange(fallback);
            return withGateway;
        }

        private static bool TryReadName(byte[] data, ref int offset, out string name)
        {
            var sb = new StringBuilder();
            int pos = offset;
            bool jumped = false;
            int guard = 0;

            while (pos < data.Length && guard++ < 64)
            {
                byte len = data[pos];
                if (len == 0)
                {
                    pos++;
                    if (!jumped) offset = pos;
                    name = sb.ToString();
                    return true;
                }
                if ((len & 0xC0) == 0xC0)
                {
                    if (pos + 1 >= data.Length) { name = null; return false; }
                    int ptr = ((len & 0x3F) << 8) | data[pos + 1];
                    if (!jumped) offset = pos + 2;
                    jumped = true;
                    pos = ptr;
                    continue;
                }

                pos++;
                if (pos + len > data.Length) { name = null; return false; }
                if (sb.Length > 0) sb.Append('.');
                sb.Append(Encoding.ASCII.GetString(data, pos, len));
                pos += len;
            }

            name = null;
            return false;
        }

        private static byte[] EncodeName(string name)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                WriteName(ms, name);
                return ms.ToArray();
            }
        }

        private static void WriteName(Stream s, string name)
        {
            foreach (string label in name.Split('.'))
            {
                if (string.IsNullOrEmpty(label)) continue;
                byte[] bytes = Encoding.ASCII.GetBytes(label);
                int len = Math.Min(63, bytes.Length);
                s.WriteByte((byte)len);
                s.Write(bytes, 0, len);
            }
            s.WriteByte(0);
        }

        private static ushort ReadUInt16(byte[] buf, int offset)
        {
            return (ushort)((buf[offset] << 8) | buf[offset + 1]);
        }

        private static void WriteUInt16(Stream s, ushort val)
        {
            s.WriteByte((byte)((val >> 8) & 0xFF));
            s.WriteByte((byte)(val & 0xFF));
        }

        private static void WriteUInt32(Stream s, uint val)
        {
            s.WriteByte((byte)((val >> 24) & 0xFF));
            s.WriteByte((byte)((val >> 16) & 0xFF));
            s.WriteByte((byte)((val >> 8) & 0xFF));
            s.WriteByte((byte)(val & 0xFF));
        }
    }
}
