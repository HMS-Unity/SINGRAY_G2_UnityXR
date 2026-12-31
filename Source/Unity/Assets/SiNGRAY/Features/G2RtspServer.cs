using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Singray.G2
{
    // One encoder and one latest frame, independent of the speed of each pull client.
    internal sealed class G2RtspServer : IDisposable
    {
        internal const string Path = "/stream/0";
        const string Track = Path + "/trackID=0";
        const string Methods = "OPTIONS, DESCRIBE, SETUP, PLAY, PAUSE, GET_PARAMETER, TEARDOWN";
        const int MaxClients = 4, Chunk = 1200;
        readonly object gate = new object();
        readonly TcpListener listener;
        readonly List<TcpClient> clients = new List<TcpClient>(MaxClients);
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly int port;
        volatile bool stopped;
        volatile string host;
        volatile string fault;
        int receivers;
        long sentFrames;
        Frame raw, latest;
        bool encoding;

        sealed class Frame
        {
            internal byte[] Data;
            internal int Width, Height, Quality;
            internal uint Timestamp;
        }

        internal int BoundPort => stopped ? 0 : port;
        internal string Url => "rtsp://" + host + ":" + port + Path;
        internal int ReceiverCount => Volatile.Read(ref receivers);
        internal long SentFrames => Interlocked.Read(ref sentFrames);
        internal bool IsRunning => !stopped;
        internal string Error => fault;
        internal bool ReadyForFrame
        {
            get { lock (gate) return !stopped && receivers != 0 && raw == null && !encoding; }
        }

        internal static G2RtspServer Bind(IPAddress address, int preferred, bool allowFallback)
        {
            if (preferred < 1 || preferred > 65535)
                throw new ArgumentOutOfRangeException(nameof(preferred), "Choose a port from 1 to 65535.");
            int last = allowFallback ? Math.Min(65535, preferred + 9) : preferred;
            // Try the actual listener, so no other process can take the port between a probe and a bind.
            for (int candidate = preferred; ; ++candidate)
            {
                try { return new G2RtspServer(address, candidate); }
                catch (SocketException error) when (error.SocketErrorCode == SocketError.AddressAlreadyInUse ||
                                                     error.NativeErrorCode == 98)
                {
                    if (candidate < last) continue;
                    string reason = preferred == last ? "Port " + preferred + " is busy."
                        : "Ports " + preferred + "-" + last + " are busy.";
                    throw new InvalidOperationException(reason + " Choose another TCP port.", error);
                }
            }
        }

        internal G2RtspServer(IPAddress address, int port)
        {
            if (address == null || address.AddressFamily != AddressFamily.InterNetwork || port < 1 || port > 65535)
                throw new ArgumentException("Choose an IPv4 bind address and a port from 1 to 65535.");
            this.port = port;
            host = address.Equals(IPAddress.Any) ? "<device-ip>" : address.ToString();
            listener = new TcpListener(address, port);
            try
            {
                listener.Start(MaxClients);
                Background(Encode, "G2 JPEG encoding");
                Background(() => Accept(address), "G2 RTSP listen");
            }
            catch { Dispose(); throw; }
        }

        static void Background(ThreadStart action, string name)
        {
            var thread = new Thread(action) { IsBackground = true, Name = name };
            thread.Start();
        }

        // Ownership of the pixel array passes to the encoder. Never enqueue more than one item.
        internal void Submit(byte[] pixels, int width, int height, int quality)
        {
            if (pixels == null || width < 16 || height < 16 || width > 2040 || height > 2040 ||
                ((width | height) & 15) != 0 || pixels.Length != width * height * 3 || quality < 1 || quality > 99)
                throw new ArgumentException("Expected RGB24 pixels in 16-pixel MCU units.");
            lock (gate)
            {
                if (stopped || receivers == 0 || raw != null || encoding) return;
                raw = new Frame { Data = pixels, Width = width, Height = height, Quality = quality,
                    Timestamp = (uint)(clock.Elapsed.TotalSeconds * 90000.0) };
                Monitor.PulseAll(gate);
            }
        }

        void Encode()
        {
            try
            {
                var jpeg = new G2RtpJpeg();
                while (true)
                {
                    Frame frame;
                    lock (gate)
                    {
                        while (!stopped && raw == null) Monitor.Wait(gate);
                        if (stopped) return;
                        frame = raw;
                        raw = null;
                        encoding = true;
                    }
                    frame.Data = jpeg.Encode(frame.Data, frame.Width, frame.Height, frame.Quality);
                    lock (gate)
                    {
                        if (stopped) return;
                        latest = frame;
                        encoding = false;
                    }
                }
            }
            catch (Exception e) { Fail(e); }
        }

        void Fail(Exception error)
        {
            if (stopped) return;
            fault = error.GetType().Name + ": " + error.Message;
            Dispose();
        }

        void Accept(IPAddress address)
        {
            try
            {
                if (address.Equals(IPAddress.Any))
                {
                    // No DNS lookup: discover an IPv4 endpoint without opening another connection.
                    try
                    {
                        string best = null;
                        int rank = 0;
                        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                        {
                            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                                nic.OperationalStatus == OperationalStatus.Down) continue;
                            int score = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                                nic.Name.StartsWith("wlan", StringComparison.OrdinalIgnoreCase) ? 3 :
                                nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 2 : 1;
                            if (score <= rank) continue;
                            foreach (var local in nic.GetIPProperties().UnicastAddresses)
                            {
                                var ip = local.Address;
                                if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any)) continue;
                                var bytes = ip.GetAddressBytes();
                                if (bytes[0] == 169 && bytes[1] == 254) continue;
                                best = ip.ToString();
                                rank = score;
                                break;
                            }
                        }
                        if (best != null) host = best;
                    }
                    catch (Exception) { /* The accepted socket also supplies the reachable address. */ }
                }
                while (!stopped)
                {
                    var client = listener.AcceptTcpClient();
                    lock (gate)
                    {
                        if (stopped || clients.Count >= MaxClients) { client.Close(); continue; }
                        clients.Add(client);
                    }
                    var endpoint = (IPEndPoint)client.Client.LocalEndPoint;
                    if (address.Equals(IPAddress.Any) && !IPAddress.IsLoopback(endpoint.Address))
                        host = endpoint.Address.ToString();
                    Background(() => Serve(client, endpoint), "G2 RTSP client");
                }
            }
            catch (Exception e) { if (!stopped) Fail(e); }
        }

        sealed class Request
        {
            internal string Method, Target;
            internal readonly Dictionary<string,string> Headers = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            internal string Header(string name) => Headers.TryGetValue(name, out string value) ? value : "";
        }

        static Request Read(NetworkStream stream)
        {
            int first = stream.ReadByte();
            if (first < 0) throw new EndOfStreamException();
            if (first == '$')
            {
                int channel = stream.ReadByte(), high = stream.ReadByte(), low = stream.ReadByte();
                if (channel < 0 || high < 0 || low < 0) throw new EndOfStreamException();
                Skip(stream, (high << 8) | low);
                return null; // Interleaved receiver report.
            }
            var bytes = new byte[8192];
            bytes[0] = (byte)first;
            int n = 1;
            for (;;)
            {
                int b = stream.ReadByte();
                if (b < 0) throw new EndOfStreamException();
                if (n == bytes.Length) throw new InvalidDataException("RTSP header is too long.");
                bytes[n++] = (byte)b;
                if (n >= 4 && b == 10 && bytes[n-2] == 13 && bytes[n-3] == 10 && bytes[n-4] == 13) break;
            }
            var lines = Encoding.ASCII.GetString(bytes, 0, n-4).Split(new[] {"\r\n"}, StringSplitOptions.None);
            var line = lines[0].Split(' ');
            if (line.Length != 3 || line[2] != "RTSP/1.0") throw new InvalidDataException("Expected RTSP/1.0.");
            var request = new Request { Method = line[0], Target = line[1] };
            for (int i = 1; i < lines.Length; ++i)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) throw new InvalidDataException("Invalid RTSP header.");
                request.Headers[lines[i].Substring(0,colon).Trim()] = lines[i].Substring(colon+1).Trim();
            }
            if (request.Headers.ContainsKey("Content-Length"))
            {
                if (!int.TryParse(request.Header("Content-Length"), out int length) || length < 0 || length > 8192)
                    throw new InvalidDataException("Invalid RTSP content length.");
                Skip(stream, length);
            }
            return request;
        }

        static void Skip(NetworkStream stream, int length)
        {
            var buffer = new byte[Math.Min(length, 1024)];
            while (length > 0)
            {
                int read = stream.Read(buffer, 0, Math.Min(length,buffer.Length));
                if (read <= 0) throw new EndOfStreamException();
                length -= read;
            }
        }

        static void Reply(NetworkStream stream, int cseq, string code, string headers = "", string body = "")
        {
            string reply = "RTSP/1.0 " + code + "\r\nCSeq: " + cseq + "\r\nServer: SiNGRAY-G2\r\n" +
                headers + (body.Length == 0 ? "" : "Content-Length: " + Encoding.ASCII.GetByteCount(body) + "\r\n") + "\r\n" + body;
            byte[] bytes = Encoding.ASCII.GetBytes(reply);
            stream.Write(bytes,0,bytes.Length);
        }

        static bool TryChannels(string transport, out byte channel)
        {
            channel = 0;
            foreach (string choice in transport.Split(','))
            {
                var parts = choice.Trim().Split(';');
                if (!parts[0].Trim().Equals("RTP/AVP/TCP", StringComparison.OrdinalIgnoreCase)) continue;
                bool compatible = true;
                foreach (string piece in parts)
                {
                    string p = piece.Trim();
                    if (p.Equals("multicast", StringComparison.OrdinalIgnoreCase)) { compatible = false; break; }
                    if (!p.StartsWith("interleaved=", StringComparison.OrdinalIgnoreCase)) continue;
                    var pair = p.Substring(12).Split('-');
                    compatible = pair.Length == 2 && byte.TryParse(pair[0], out channel) &&
                        byte.TryParse(pair[1], out byte rtcp) && rtcp == channel + 1;
                    if (!compatible) break;
                }
                if (compatible) return true;
            }
            return false;
        }

        void Serve(TcpClient client, IPEndPoint endpoint)
        {
            bool setup = false, playing = false;
            try
            {
                client.NoDelay = true;
                client.ReceiveTimeout = client.SendTimeout = 1800;
                var stream = client.GetStream();
                string id = Guid.NewGuid().ToString("N").Substring(0,16);
                string session = "Session: " + id + ";timeout=60\r\n";
                string url = "rtsp://" + endpoint + Path;
                var random = Guid.NewGuid().ToByteArray();
                uint ssrc = BitConverter.ToUInt32(random, 0);
                ushort seq = BitConverter.ToUInt16(random, 4);
                uint packets = 0, octets = 0;
                byte channel = 0;
                var packet = new byte[4 + 12 + 8 + Chunk];
                double reportAt = 0, heard = clock.Elapsed.TotalSeconds;
                Frame last = null;
                while (!stopped)
                {
                    if (client.Client.Poll(0, SelectMode.SelectRead))
                    {
                        if (client.Available == 0) return;
                        var req = Read(stream);
                        heard = clock.Elapsed.TotalSeconds;
                        if (req == null) continue;
                        if (!int.TryParse(req.Header("CSeq"), out int cseq) || cseq < 0) { Reply(stream, 0, "400 Bad Request"); return; }
                        string path = req.Target;
                        if (Uri.TryCreate(req.Target, UriKind.Absolute, out var uri) && uri.Scheme == "rtsp") path = uri.PathAndQuery;
                        bool star = path == "*" && req.Method == "OPTIONS";
                        bool aggregate = path == Path || path == Path + "/";
                        if (!star && !aggregate && path != Track) { Reply(stream, cseq, "404 Not Found"); continue; }
                        string requestedId = req.Header("Session").Split(';')[0];
                        if (requestedId.Length != 0 && requestedId != id) { Reply(stream,cseq,"454 Session Not Found"); continue; }
                        switch (req.Method)
                        {
                            case "OPTIONS": Reply(stream, cseq, "200 OK", "Public: " + Methods + "\r\n"); break;
                            case "DESCRIBE":
                                if (!aggregate) { Reply(stream,cseq,"404 Not Found"); break; }
                                string sdp = "v=0\r\no=- 1 1 IN IP4 " + endpoint.Address + "\r\ns=G2 video\r\n" +
                                    "c=IN IP4 0.0.0.0\r\nt=0 0\r\na=control:*\r\nm=video 0 RTP/AVP 26\r\n" +
                                    "a=rtpmap:26 JPEG/90000\r\na=control:trackID=0\r\na=sendonly\r\n";
                                Reply(stream,cseq,"200 OK","Content-Base: " + url + "/\r\nContent-Type: application/sdp\r\n",sdp);
                                break;
                            case "SETUP":
                                if (path != Track) { Reply(stream,cseq,"459 Aggregate Operation Not Allowed"); break; }
                                if (playing) { Reply(stream,cseq,"455 Method Not Valid in This State"); break; }
                                if (!TryChannels(req.Header("Transport"),out channel)) { Reply(stream,cseq,"461 Unsupported Transport"); break; }
                                setup = true;
                                Reply(stream,cseq,"200 OK", session + "Transport: RTP/AVP/TCP;unicast;interleaved=" +
                                    channel + "-" + (channel+1) + ";ssrc=" + ssrc.ToString("X8",CultureInfo.InvariantCulture) + "\r\n");
                                break;
                            case "PLAY":
                            case "PAUSE":
                            case "TEARDOWN":
                                if (!setup || requestedId != id) { Reply(stream,cseq,"454 Session Not Found"); break; }
                                Reply(stream,cseq,"200 OK",session);
                                if (req.Method == "TEARDOWN") return;
                                bool next = req.Method == "PLAY";
                                if (playing != next)
                                {
                                    playing = next;
                                    lock (gate) last = latest;
                                    Interlocked.Add(ref receivers, next ? 1 : -1);
                                }
                                break;
                            case "GET_PARAMETER": Reply(stream,cseq,"200 OK",setup ? session : ""); break;
                            default: Reply(stream,cseq,"405 Method Not Allowed","Allow: " + Methods + "\r\n"); break;
                        }
                    }
                    if (playing)
                    {
                        Frame frame;
                        lock (gate) frame = latest;
                        if (frame != null && frame != last)
                        {
                            SendFrame(stream,packet,frame,channel,ssrc,ref seq,ref packets,ref octets);
                            last = frame;
                            Interlocked.Increment(ref sentFrames);
                            if (clock.Elapsed.TotalSeconds >= reportAt)
                            {
                                Report(stream, channel, ssrc, frame.Timestamp, packets, octets);
                                reportAt = clock.Elapsed.TotalSeconds + 2;
                            }
                        }
                    }
                    if (clock.Elapsed.TotalSeconds - heard > 60) return;
                    Thread.Sleep(5);
                }
            }
            catch (InvalidDataException) { }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            catch (Exception) when (stopped) { }
            finally
            {
                if (playing) Interlocked.Decrement(ref receivers);
                lock (gate) clients.Remove(client);
                client.Close();
            }
        }

        static void U16(byte[] p, int at, int n) { p[at]=(byte)(n>>8); p[at+1]=(byte)n; }
        static void U32(byte[] p, int at, uint n) { U16(p,at,(int)(n>>16)); U16(p,at+2,(int)n); }

        static void SendFrame(NetworkStream stream, byte[] p, Frame f, byte channel, uint ssrc,
            ref ushort seq, ref uint packets, ref uint octets)
        {
            p[0] = (byte)'$'; p[1] = channel; p[4] = 0x80;
            U32(p,8,f.Timestamp); U32(p,12,ssrc);
            p[16]=0; p[20]=1; p[21]=(byte)f.Quality; p[22]=(byte)(f.Width/8); p[23]=(byte)(f.Height/8);
            for (int at = 0; at < f.Data.Length; at += Chunk)
            {
                int n = Math.Min(Chunk,f.Data.Length-at);
                p[5] = (byte)(26 | (at+n == f.Data.Length ? 0x80 : 0));
                U16(p,2,n+20); U16(p,6,seq++); p[17]=(byte)(at>>16); U16(p,18,at);
                Buffer.BlockCopy(f.Data,at,p,24,n);
                stream.Write(p,0,n+24);
                packets++; octets += (uint)(n+8);
            }
        }

        static void Report(NetworkStream stream, byte channel, uint ssrc, uint stamp, uint packets, uint octets)
        {
            // Compound RTCP sender report and SDES CNAME "G2".
            var p = new byte[48];
            p[0]=(byte)'$'; p[1]=(byte)(channel+1); U16(p,2,44);
            p[4]=0x80; p[5]=200; U16(p,6,6); U32(p,8,ssrc);
            long ticks = DateTime.UtcNow.Ticks - 599266080000000000L;
            U32(p,12,(uint)(ticks / TimeSpan.TicksPerSecond));
            U32(p,16,(uint)((ticks % TimeSpan.TicksPerSecond) * 4294967296L / TimeSpan.TicksPerSecond));
            U32(p,20,stamp); U32(p,24,packets); U32(p,28,octets);
            p[32]=0x81; p[33]=202; U16(p,34,3); U32(p,36,ssrc); p[40]=1; p[41]=2; p[42]=71; p[43]=50;
            stream.Write(p,0,p.Length);
        }

        public void Dispose()
        {
            TcpClient[] active;
            lock (gate)
            {
                if (stopped) return;
                stopped = true;
                raw = latest = null;
                active = clients.ToArray();
                Monitor.PulseAll(gate);
            }
            listener.Stop();
            foreach (var c in active) c.Close();
        }
    }
}
