// Arka plan sureci: tunel + sag alttaki simge. Burada WPF YUKLENMEZ; arayuz ayri surecte acilir
// ve kapaninca bellegi tamamen geri verir. Ikisi adlandirilmis boru (pipe) ile konusur.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Drawing = System.Drawing;

namespace TunelTR
{
    public static class Pipe
    {
        public static string Name = "TunelTR." + Environment.UserName + "." + Process.GetCurrentProcess().SessionId;

        // Komutu gonderir, yanit satirlarini doner; arka plan sureci yoksa null
        public static List<string> Send(string command)
        {
            try
            {
                using (var p = new NamedPipeClientStream(".", Name, PipeDirection.InOut))
                {
                    p.Connect(1000);
                    var w = new StreamWriter(p) { AutoFlush = true };
                    w.WriteLine(command);
                    var r = new StreamReader(p);
                    var lines = new List<string>();
                    string line;
                    while ((line = r.ReadLine()) != null && line != ".") lines.Add(line);
                    return lines;
                }
            }
            catch (TimeoutException) { return null; }
            catch (IOException) { return null; }
        }
    }

    public class Engine : ApplicationContext
    {
        public const int Off = 0, Searching = 1, On = 2;

        readonly Control ui = new Control();   // ana is parcacigina donmek icin
        readonly NotifyIcon tray;
        readonly ToolStripMenuItem toggleItem;
        readonly Drawing.Icon iconOff = MakeIcon(Drawing.Color.FromArgb(105, 113, 140)), iconOn = MakeIcon(Drawing.Color.FromArgb(35, 190, 120));
        readonly List<KeyValuePair<long, string>> log = new List<KeyValuePair<long, string>>();
        long logSeq;

        Settings settings = Settings.Load();
        ProxyServer proxy;
        volatile int attempt;
        int state = Off;
        string detail = "", error;
        DateTime connectedAt;
        Process window;
        bool balloonShown;
        readonly System.Windows.Forms.Timer trim = new System.Windows.Forms.Timer { Interval = 8000 };

        public Engine(bool hidden, bool connectNow)
        {
            var handle = ui.Handle;
            var menu = new ContextMenuStrip();
            menu.Items.Add("Aç", null, delegate { OpenWindow(); });
            toggleItem = new ToolStripMenuItem("Bağlan", null, delegate { Toggle(); });
            menu.Items.Add(toggleItem);
            menu.Items.Add("Çıkış", null, delegate { Quit(true); });
            tray = new NotifyIcon { Icon = iconOff, Text = "TunelTR - kapalı", ContextMenuStrip = menu, Visible = true };
            tray.DoubleClick += delegate { OpenWindow(); };
            Dns.Log = AddLog;
            SystemEvents.SessionEnding += delegate { SystemProxy.Restore(); };

            // Baslangic ve baglanma islerinden sonra bellegi bir kez kirp
            trim.Tick += delegate { trim.Stop(); Program.Trim(); };
            trim.Start();

            var server = new Thread(Serve);
            server.IsBackground = true;
            server.Start();

            if (!hidden) OpenWindow();
            if (settings.AutoConnect || connectNow) Connect(true);
        }

        void OpenWindow()
        {
            if (window != null && !window.HasExited)
            {
                Program.FocusWindow();
                return;
            }
            var p = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--arayuz") { UseShellExecute = false });
            window = p;
            p.EnableRaisingEvents = true;
            p.Exited += delegate
            {
                Post(() =>
                {
                    trim.Stop();
                    trim.Start();
                    if (balloonShown) return;
                    balloonShown = true;
                    tray.ShowBalloonTip(2000, "TunelTR", "Arka planda çalışıyor. Kapatmak için simgeye sağ tıklayıp Çıkış deyin.", ToolTipIcon.Info);
                });
            };
        }

        void Post(Action action)
        {
            if (!ui.IsDisposed) ui.BeginInvoke(action);
        }

        public void Toggle()
        {
            if (state == Off) Connect(false);
            else
            {
                attempt++;          // suren arama varsa iptal
                Disconnect();
            }
        }

        // Baglanmadan once en iyi yontem her seferinde aranir; bulunamazsa baglanilmaz.
        // automatic: acilista ag henuz hazir olmayabilir, bir sure tekrar denenir.
        void Connect(bool automatic)
        {
            int mine = ++attempt;
            error = null;
            SetState(Searching, "Operatörünüz için en iyi yöntem aranıyor...");
            var t = new Thread(() =>
            {
                int best = -1;
                for (int round = 0; round < (automatic ? 12 : 1) && best < 0 && mine == attempt; round++)
                {
                    if (round > 0) Thread.Sleep(5000);
                    best = Tester.FindBest(AddLog,
                        m => Post(() => { if (mine == attempt) detail = "En iyi yöntem aranıyor... (" + (m + 1) + "/" + Methods.Names.Length + ")"; }),
                        () => mine != attempt);
                }
                Post(() =>
                {
                    if (mine != attempt) return;
                    if (best < 0) Fail("Hiçbir yöntem Discord'a ulaşamadı. İnternet bağlantınızı kontrol edin, başka VPN/proxy programlarını kapatın ve " +
                        "antivirüsün TunelTR'yi engellemediğinden emin olun. Ayrıntılar Günlük sayfasında.");
                    else Open(best);
                    GC.Collect();   // arama sirasinda olusan gecici nesneleri hemen birak
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        void Fail(string message)
        {
            Disconnect();
            error = message;
            if (window == null || window.HasExited) tray.ShowBalloonTip(3000, "TunelTR", "Bağlanılamadı.", ToolTipIcon.Warning);
        }

        void Open(int method)
        {
            try
            {
                proxy = new ProxyServer { Rules = settings.ToRules(), Method = method, Log = AddLog };
                proxy.Start(18443);
                SystemProxy.Enable(proxy.Port);
                Program.StartWatchdog();
                connectedAt = DateTime.UtcNow;
                SetState(On, "");
                AddLog("Bağlandı (127.0.0.1:" + proxy.Port + "), yöntem: " + Methods.Names[method]);
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        void Disconnect()
        {
            SystemProxy.Restore();
            if (proxy != null) proxy.Stop();
            proxy = null;
            SetState(Off, "");
        }

        void SetState(int next, string text)
        {
            state = next;
            detail = text;
            bool on = next == On;
            toggleItem.Text = on ? "Bağlantıyı kes" : next == Searching ? "İptal" : "Bağlan";
            tray.Text = on ? "TunelTR - bağlı" : "TunelTR - kapalı";
            tray.Icon = on ? iconOn : iconOff;
            trim.Stop();
            if (next != Searching) trim.Start();
        }

        void Quit(bool closeWindow)
        {
            attempt++;
            Disconnect();
            tray.Visible = false;
            if (closeWindow && window != null && !window.HasExited) window.CloseMainWindow();
            ExitThread();
        }

        void AddLog(string line)
        {
            lock (log)
            {
                log.Add(new KeyValuePair<long, string>(++logSeq, DateTime.Now.ToString("HH:mm:ss") + "  " + line));
                if (log.Count > 200) log.RemoveRange(0, 50);
            }
        }

        // ---------- Arayuz ile iletisim ----------

        void Serve()
        {
            while (true)
            {
                try
                {
                    using (var p = new NamedPipeServerStream(Pipe.Name, PipeDirection.InOut, 1))
                    {
                        p.WaitForConnection();
                        var r = new StreamReader(p);
                        string command = r.ReadLine();
                        if (command == null) continue;
                        var reply = new List<string>();
                        bool restart = false;
                        ui.Invoke((Action)(() => restart = Run(command, reply)));
                        var w = new StreamWriter(p);
                        foreach (var line in reply) w.WriteLine(line);
                        w.WriteLine(".");
                        w.Flush();
                        p.WaitForPipeDrain();
                        if (restart) Post(Restart);
                    }
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { return; }
                catch (InvalidOperationException) { return; }
            }
        }

        bool Run(string command, List<string> reply)
        {
            string[] c = command.Split(' ');
            if (c[0] == "DEGISTIR") Toggle();
            else if (c[0] == "UYGULA")
            {
                settings = Settings.Load();
                if (proxy != null)
                {
                    proxy.Rules = settings.ToRules();
                    proxy.DropAll();
                }
            }
            else if (c[0] == "YENIDEN") return true;
            else if (c[0] == "DURUM")
            {
                long after = 0;
                if (c.Length > 1) long.TryParse(c[1], out after);
                reply.Add("durum=" + state);
                reply.Add("detay=" + detail);
                reply.Add("tunel=" + (proxy == null ? 0 : proxy.Tunneled));
                reply.Add("dogrudan=" + (proxy == null ? 0 : proxy.Direct));
                reply.Add("sure=" + (state == On ? (long)(DateTime.UtcNow - connectedAt).TotalSeconds : 0));
                if (error != null) { reply.Add("hata=" + error); error = null; }
                lock (log)
                    foreach (var entry in log)
                        if (entry.Key > after) reply.Add("log=" + entry.Key + "|" + entry.Value);
            }
            return false;
        }

        // Guncellemeden sonra yeni exe ile bastan basla
        void Restart()
        {
            bool reconnect = state != Off;
            string exe = Application.ExecutablePath;
            Quit(false);
            Process.Start(exe, "--guncellendi" + (reconnect ? " --baglan" : ""));
        }

        public static Drawing.Icon MakeIcon(Drawing.Color color)
        {
            using (var bmp = new Drawing.Bitmap(32, 32))
            using (var g = Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var b = new Drawing.SolidBrush(color)) g.FillEllipse(b, 1, 1, 30, 30);
                using (var p = new Drawing.Pen(Drawing.Color.White, 3.5f))
                {
                    g.DrawArc(p, 8, 8, 16, 18, 180, 180);
                    g.DrawLine(p, 8, 17, 8, 25);
                    g.DrawLine(p, 24, 17, 24, 25);
                }
                return Drawing.Icon.FromHandle(bmp.GetHicon());
            }
        }
    }
}
