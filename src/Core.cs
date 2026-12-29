// TunelTR cekirdek: yerel proxy, DPI asma (parcalama), sifreli DNS, bolunmus tunelleme kurallari.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace TunelTR
{
    public static class Methods
    {
        public static readonly string[] Names = {
            "1 - TLS kayıt bölme + TCP bölme (önerilen)",
            "2 - TLS kayıt bölme",
            "3 - TCP bölme (SNI ortasından)",
            "4 - Küçük parçalar"
        };

        // TLS ClientHello icindeki sunucu adinin (SNI) orta noktasi; bulunamazsa -1.
        static int FindSniMiddle(byte[] d)
        {
            try
            {
                if (d.Length < 44 || d[0] != 0x16 || d[5] != 0x01) return -1;
                int p = 5 + 4 + 2 + 32;
                p += 1 + d[p];
                p += 2 + ((d[p] << 8) | d[p + 1]);
                p += 1 + d[p];
                int end = p + 2 + ((d[p] << 8) | d[p + 1]);
                p += 2;
                while (p + 4 <= end && p + 4 <= d.Length)
                {
                    int type = (d[p] << 8) | d[p + 1];
                    int len = (d[p + 2] << 8) | d[p + 3];
                    if (type == 0)
                    {
                        int nameLen = (d[p + 7] << 8) | d[p + 8];
                        int mid = p + 9 + nameLen / 2;
                        return mid < d.Length ? mid : -1;
                    }
                    p += 4 + len;
                }
            }
            catch (IndexOutOfRangeException) { }
            return -1;
        }

        static byte[] SplitRecords(byte[] d, int cut)
        {
            int recLen = (d[3] << 8) | d[4];
            int total = 5 + recLen;
            if (total > d.Length || cut <= 5 || cut >= total) return d;
            var ms = new MemoryStream();
            int a = cut - 5, b = total - cut;
            ms.Write(new byte[] { d[0], d[1], d[2], (byte)(a >> 8), (byte)a }, 0, 5);
            ms.Write(d, 5, a);
            ms.Write(new byte[] { d[0], d[1], d[2], (byte)(b >> 8), (byte)b }, 0, 5);
            ms.Write(d, cut, b);
            ms.Write(d, total, d.Length - total);
            return ms.ToArray();
        }

        static void Piece(Stream s, byte[] d, int from, int to)
        {
            if (to <= from) return;
            s.Write(d, from, to - from);
            s.Flush();
            Thread.Sleep(15);
        }

        public static void SendFirst(Stream s, byte[] d, int method)
        {
            bool tls = d.Length > 6 && d[0] == 0x16 && d[1] == 0x03;
            if (!tls)
            {
                // Duz HTTP: istegin basini parcalara ayir
                int c = Math.Min(4, d.Length);
                Piece(s, d, 0, c);
                Piece(s, d, c, d.Length);
                return;
            }
            int mid = FindSniMiddle(d);
            if (mid < 0) mid = Math.Min(d.Length - 1, 40);
            if (method == 1)
            {
                byte[] r = SplitRecords(d, mid);
                s.Write(r, 0, r.Length);
            }
            else if (method == 2)
            {
                Piece(s, d, 0, 1);
                Piece(s, d, 1, mid);
                Piece(s, d, mid, d.Length);
            }
            else if (method == 3)
            {
                int limit = Math.Min(d.Length, mid + 24);
                for (int i = 0; i < limit; i += 8) Piece(s, d, i, Math.Min(i + 8, limit));
                Piece(s, d, limit, d.Length);
            }
            else
            {
                byte[] r = SplitRecords(d, mid);
                int c = Math.Min(r.Length, mid + 3);
                Piece(s, r, 0, 1);
                Piece(s, r, 1, c);
                Piece(s, r, c, r.Length);
            }
            s.Flush();
        }
    }

    public static class Dns
    {
        class Entry { public IPAddress[] Ips; public DateTime Until; }
        static readonly ConcurrentDictionary<string, Entry> Cache = new ConcurrentDictionary<string, Entry>();
        static readonly string[] Servers = {
            "https://1.1.1.1/dns-query", "https://8.8.8.8/resolve",
            "https://1.0.0.1/dns-query", "https://8.8.4.4/resolve"
        };
        static readonly Regex ARecord = new Regex("\"type\"\\s*:\\s*1\\s*,[^}]*?\"data\"\\s*:\\s*\"([0-9.]+)\"");
        public static Action<string> Log = delegate { };

        public static IPAddress[] Resolve(string host)
        {
            IPAddress literal;
            if (IPAddress.TryParse(host, out literal)) return new[] { literal };
            Entry e;
            if (Cache.TryGetValue(host, out e) && e.Until > DateTime.UtcNow) return e.Ips;
            foreach (string server in Servers)
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(server + "?name=" + Uri.EscapeDataString(host) + "&type=A");
                    req.Proxy = null;
                    req.Accept = "application/dns-json";
                    req.Timeout = 3500;
                    req.ReadWriteTimeout = 3500;
                    string json;
                    using (var res = req.GetResponse())
                    using (var sr = new StreamReader(res.GetResponseStream()))
                        json = sr.ReadToEnd();
                    var list = new List<IPAddress>();
                    foreach (Match m in ARecord.Matches(json)) list.Add(IPAddress.Parse(m.Groups[1].Value));
                    if (list.Count > 0)
                    {
                        Cache[host] = new Entry { Ips = list.ToArray(), Until = DateTime.UtcNow.AddMinutes(5) };
                        return list.ToArray();
                    }
                }
                catch (WebException) { }
                catch (IOException) { }
            }
            Log("Şifreli DNS yanıt vermedi, sistem DNS kullanılıyor: " + host);
            return System.Net.Dns.GetHostAddresses(host);
        }
    }

    public class Rules
    {
        public const int Selected = 0, Except = 1, All = 2;
        public int Mode;                  // yalnizca secilenler / secilenler haric / sistem geneli
        public bool SitesToo = true;      // site listesi de kurala dahil mi
        public List<string> Apps = new List<string>();
        public List<string> Domains = new List<string>();

        public bool Matches(string exePath, string host)
        {
            string name = exePath == null ? "" : Path.GetFileName(exePath);
            foreach (string a in Apps)
            {
                if (a.IndexOf('\\') >= 0)
                {
                    if (string.Equals(a, exePath, StringComparison.OrdinalIgnoreCase)) return true;
                }
                else if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
                // Discord'un guncelleyicisi ayri bir exe: Discord secildiyse klasorundeki her sey dahil
                if (exePath != null && a.Equals("Discord.exe", StringComparison.OrdinalIgnoreCase)
                    && exePath.IndexOf("\\Discord\\", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            if (!SitesToo) return false;
            string h = host.ToLowerInvariant().TrimEnd('.');
            foreach (string d in Domains)
                if (h == d || h.EndsWith("." + d)) return true;
            return false;
        }

        public bool UseTunnel(string exePath, string host)
        {
            if (IsLocal(host)) return false;
            if (Mode == All) return true;
            return Matches(exePath, host) != (Mode == Except);
        }

        static bool IsLocal(string host)
        {
            if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
            IPAddress ip;
            if (!IPAddress.TryParse(host, out ip)) return false;
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = ip.GetAddressBytes();
            return b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 169 && b[1] == 254);
        }
    }

    public static class ProcessLookup
    {
        [DllImport("iphlpapi.dll")]
        static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int tableClass, uint reserved);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        static int Port(int raw) { return ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF); }

        public static string PathOfClient(int clientPort, int proxyPort)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, 2, 5, 0);
            size += 4096;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buf, ref size, false, 2, 5, 0) != 0) return null;
                int count = Marshal.ReadInt32(buf);
                for (int i = 0; i < count; i++)
                {
                    int off = 4 + i * 24;
                    if (Port(Marshal.ReadInt32(buf, off + 8)) != clientPort) continue;
                    if (Port(Marshal.ReadInt32(buf, off + 16)) != proxyPort) continue;
                    return PathOfPid(Marshal.ReadInt32(buf, off + 20));
                }
                return null;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public static string PathOfPid(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int n = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }
    }

    public class ProxyServer
    {
        TcpListener listener;
        readonly ConcurrentDictionary<TcpClient, bool> open = new ConcurrentDictionary<TcpClient, bool>();
        volatile bool running;
        int active;

        public volatile Rules Rules;
        public volatile int Method;
        public int Port { get; private set; }
        public int Active { get { return active; } }
        public long Tunneled;
        public long Direct;
        public Action<string> Log = delegate { };

        public void Start(int preferredPort)
        {
            ThreadPool.SetMinThreads(8, 8);
            for (int p = preferredPort; p < preferredPort + 20; p++)
            {
                try
                {
                    var l = new TcpListener(IPAddress.Loopback, p);
                    l.ExclusiveAddressUse = true;
                    l.Start(200);
                    listener = l;
                    Port = p;
                    break;
                }
                catch (SocketException) { }
            }
            if (listener == null) throw new InvalidOperationException("Boş port bulunamadı.");
            running = true;
            var t = new Thread(AcceptLoop);
            t.IsBackground = true;
            t.Start();
        }

        // Kural degisince acik baglantilar kapatilir; uygulamalar yeni kuralla yeniden baglanir
        public void DropAll()
        {
            foreach (var c in open.Keys) c.Close();
        }

        public void Stop()
        {
            running = false;
            if (listener != null) listener.Stop();
            listener = null;
            foreach (var c in open.Keys) c.Close();
            open.Clear();
        }

        void AcceptLoop()
        {
            var l = listener;
            while (running)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); }
                catch (SocketException) { break; }
                catch (ObjectDisposedException) { break; }
                open[c] = true;
                Task.Run(() => Handle(c));
            }
        }

        // Basligin tamamini okur; basliktan sonra gelmis veri varsa ikinci parcaya konur
        static async Task<Tuple<byte[], byte[]>> ReadHeader(Stream s)
        {
            var buf = new byte[4096];
            int n = 0;
            while (true)
            {
                if (n == buf.Length)
                {
                    if (n >= 65536) return null;
                    Array.Resize(ref buf, n * 2);
                }
                int m = await s.ReadAsync(buf, n, buf.Length - n);
                if (m <= 0) return null;
                n += m;
                for (int i = 3; i < n; i++)
                {
                    if (buf[i] != '\n' || buf[i - 1] != '\r' || buf[i - 2] != '\n' || buf[i - 3] != '\r') continue;
                    var head = new byte[i + 1];
                    var rest = new byte[n - i - 1];
                    Array.Copy(buf, head, head.Length);
                    Array.Copy(buf, i + 1, rest, 0, rest.Length);
                    return Tuple.Create(head, rest);
                }
            }
        }

        static bool SplitHostPort(string s, int def, out string host, out int port)
        {
            host = s; port = def;
            int i = s.LastIndexOf(':');
            if (i > 0 && s.IndexOf(']', i) < 0)
            {
                host = s.Substring(0, i);
                if (!int.TryParse(s.Substring(i + 1), out port)) return false;
            }
            host = host.Trim('[', ']');
            return host.Length > 0 && port > 0 && port < 65536;
        }

        TcpClient Connect(string host, int port, bool tunnel)
        {
            IPAddress[] ips = tunnel ? Dns.Resolve(host) : System.Net.Dns.GetHostAddresses(host);
            Exception last = null;
            foreach (var ip in ips)
            {
                var c = new TcpClient(ip.AddressFamily);
                try
                {
                    var ar = c.BeginConnect(ip, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(8000)) throw new SocketException((int)SocketError.TimedOut);
                    c.EndConnect(ar);
                    c.NoDelay = true;
                    return c;
                }
                catch (SocketException ex) { last = ex; c.Close(); }
            }
            throw last ?? new SocketException((int)SocketError.HostNotFound);
        }

        static async Task<byte[]> ReadFirst(Stream s)
        {
            var buf = new byte[17000];
            int n = await s.ReadAsync(buf, 0, buf.Length);
            if (n <= 0) return null;
            if (buf[0] == 0x16)
            {
                while (n < 5 || n < Math.Min(buf.Length, 5 + ((buf[3] << 8) | buf[4])))
                {
                    int m = await s.ReadAsync(buf, n, buf.Length - n);
                    if (m <= 0) break;
                    n += m;
                }
            }
            var res = new byte[n];
            Array.Copy(buf, res, n);
            return res;
        }

        static async Task Pump(TcpClient from, TcpClient to)
        {
            try
            {
                var source = from.GetStream();
                var sink = to.GetStream();
                var buf = new byte[16384];
                int n;
                while ((n = await source.ReadAsync(buf, 0, buf.Length)) > 0) await sink.WriteAsync(buf, 0, n);
                to.Client.Shutdown(SocketShutdown.Send);
            }
            catch (IOException) { from.Close(); to.Close(); }
            catch (SocketException) { from.Close(); to.Close(); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            catch (NullReferenceException) { }   // kapatilmis soket uzerinde bekleyen okuma
        }

        async Task Handle(TcpClient client)
        {
            TcpClient server = null;
            Interlocked.Increment(ref active);
            string target = "?";
            try
            {
                client.NoDelay = true;
                if (active > 800) return;
                var cs = client.GetStream();
                Tuple<byte[], byte[]> request;
                using (new Timer(o => client.Close(), null, 30000, Timeout.Infinite))
                    request = await ReadHeader(cs);
                if (request == null) return;
                byte[] head = request.Item1, rest = request.Item2;
                string text = Encoding.GetEncoding(28591).GetString(head);
                string[] lines = text.Split(new[] { "\r\n" }, StringSplitOptions.None);
                string[] first = lines[0].Split(' ');
                if (first.Length < 3) return;

                string host; int port;
                bool connect = first[0] == "CONNECT";
                Uri uri = null;
                if (connect)
                {
                    if (!SplitHostPort(first[1], 443, out host, out port)) return;
                }
                else
                {
                    if (!Uri.TryCreate(first[1], UriKind.Absolute, out uri) || uri.Scheme != "http") return;
                    host = uri.DnsSafeHost; port = uri.Port;
                }
                target = host + ":" + port;
                if (port == Port && (host == "127.0.0.1" || host == "localhost")) return;

                var rules = Rules;
                string exe = ProcessLookup.PathOfClient(((IPEndPoint)client.Client.RemoteEndPoint).Port, Port);
                bool tunnel = rules.UseTunnel(exe, host);
                if (tunnel) Interlocked.Increment(ref Tunneled); else Interlocked.Increment(ref Direct);

                server = Connect(host, port, tunnel);
                open[server] = true;
                var ss = server.GetStream();
                if (tunnel) Log("TÜNEL  " + (exe == null ? "?" : Path.GetFileName(exe)) + " -> " + target);

                if (connect)
                {
                    byte[] ok = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                    cs.Write(ok, 0, ok.Length);
                }
                else
                {
                    // Duz HTTP: istegi sunucu bicimine cevir, baglanti basina tek istek
                    var sb = new StringBuilder();
                    sb.Append(first[0]).Append(' ').Append(uri.PathAndQuery).Append(' ').Append(first[2]).Append("\r\n");
                    bool upgrade = text.IndexOf("\r\nUpgrade:", StringComparison.OrdinalIgnoreCase) >= 0;
                    for (int i = 1; i < lines.Length; i++)
                    {
                        if (lines[i].Length == 0) continue;
                        if (lines[i].StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!upgrade && lines[i].StartsWith("Connection:", StringComparison.OrdinalIgnoreCase)) continue;
                        sb.Append(lines[i]).Append("\r\n");
                    }
                    if (!upgrade) sb.Append("Connection: close\r\n");
                    sb.Append("\r\n");
                    byte[] req = Encoding.GetEncoding(28591).GetBytes(sb.ToString());
                    if (tunnel) Methods.SendFirst(ss, req, Method); else ss.Write(req, 0, req.Length);
                    if (rest.Length > 0) ss.Write(rest, 0, rest.Length);
                }

                var down = Pump(server, client);

                if (connect)
                {
                    if (rest.Length > 0) ss.Write(rest, 0, rest.Length);
                    else if (tunnel)
                    {
                        byte[] hello = await ReadFirst(cs);
                        if (hello != null) Methods.SendFirst(ss, hello, Method);
                    }
                }
                await Pump(client, server);
                await down;
            }
            catch (SocketException ex) { Log("Bağlantı hatası " + target + ": " + ex.SocketErrorCode); }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
            catch (NullReferenceException) { }
            finally
            {
                bool x;
                client.Close(); open.TryRemove(client, out x);
                if (server != null) { server.Close(); open.TryRemove(server, out x); }
                Interlocked.Decrement(ref active);
            }
        }
    }

    // Ilk yazmayi (ClientHello) parcalayan akis - yontem testi icin
    class FragmentStream : Stream
    {
        readonly Stream inner; readonly int method; bool sent;
        public FragmentStream(Stream inner, int method) { this.inner = inner; this.method = method; }
        public override void Write(byte[] b, int o, int c)
        {
            if (sent) { inner.Write(b, o, c); return; }
            sent = true;
            var d = new byte[c];
            Array.Copy(b, o, d, 0, c);
            if (method < 0) inner.Write(d, 0, d.Length); else Methods.SendFirst(inner, d, method);
        }
        public override int Read(byte[] b, int o, int c) { return inner.Read(b, o, c); }
        public override void Flush() { inner.Flush(); }
        public override bool CanRead { get { return true; } }
        public override bool CanWrite { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
        public override long Seek(long o, SeekOrigin s) { throw new NotSupportedException(); }
        public override void SetLength(long v) { throw new NotSupportedException(); }
    }

    public static class Tester
    {
        public static readonly string[] Hosts = { "discord.com", "gateway.discord.gg", "cdn.discordapp.com", "updates.discord.com" };

        // method = -1 : hicbir sey yapmadan dogrudan (sistem DNS ile)
        public static bool Try(string host, int method, out int ms, out string error)
        {
            var sw = Stopwatch.StartNew();
            error = null;
            try
            {
                IPAddress[] ips = method < 0 ? System.Net.Dns.GetHostAddresses(host) : Dns.Resolve(host);
                using (var c = new TcpClient(ips[0].AddressFamily))
                {
                    var ar = c.BeginConnect(ips[0], 443, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(6000)) throw new TimeoutException("bağlantı zaman aşımı");
                    c.EndConnect(ar);
                    c.NoDelay = true;
                    c.ReceiveTimeout = 6000;
                    c.SendTimeout = 6000;
                    using (var ssl = new SslStream(new FragmentStream(c.GetStream(), method)))
                    {
                        ssl.AuthenticateAsClient(host, null, System.Security.Authentication.SslProtocols.Tls12, false);
                        var req = Encoding.ASCII.GetBytes("HEAD / HTTP/1.1\r\nHost: " + host + "\r\nConnection: close\r\n\r\n");
                        ssl.Write(req);
                        var buf = new byte[64];
                        if (ssl.Read(buf, 0, buf.Length) <= 0) throw new IOException("yanıt yok");
                    }
                }
                ms = (int)sw.ElapsedMilliseconds;
                return true;
            }
            catch (Exception ex)
            {
                // Test: her turlu hata "bu yontem calismadi" demektir
                ms = (int)sw.ElapsedMilliseconds;
                error = ex.GetBaseException().Message;
                return false;
            }
        }

        // En cok sunucuya ulasan (esitlikte en hizli) yontemi doner; hicbiri calismazsa -1.
        // Her yontemde sunucular ayni anda denenir, boylece arama birkac saniye surer.
        public static int FindBest(Action<string> log, Action<int> step = null, Func<bool> cancelled = null)
        {
            int best = -1, bestOk = 0; long bestMs = long.MaxValue;
            for (int m = 0; m < Methods.Names.Length; m++)
            {
                if (cancelled != null && cancelled()) return -1;
                if (step != null) step(m);
                var times = new int[Hosts.Length];
                var tasks = new Task[Hosts.Length];
                for (int h = 0; h < Hosts.Length; h++)
                {
                    int index = h, method = m;
                    tasks[h] = Task.Factory.StartNew(() =>
                    {
                        int ms; string err;
                        if (Try(Hosts[index], method, out ms, out err)) times[index] = Math.Max(1, ms);
                        else log("   " + Hosts[index] + ": " + err);
                    }, TaskCreationOptions.LongRunning);
                }
                Task.WaitAll(tasks);
                int ok = 0; long total = 0;
                foreach (int t in times) if (t > 0) { ok++; total += t; }
                log(Methods.Names[m] + ": " + ok + "/" + Hosts.Length + (ok > 0 ? ", ortalama " + total / ok + " ms" : ""));
                if (ok > 0 && (ok > bestOk || (ok == bestOk && total / ok < bestMs))) { best = m; bestOk = ok; bestMs = total / ok; }
            }
            return best;
        }
    }
}
