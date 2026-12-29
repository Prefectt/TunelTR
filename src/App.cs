// TunelTR ayarlari, Windows proxy yonetimi ve program girisi.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TunelTR
{
    public class Settings
    {
        public static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TunelTR");
        static string FilePath { get { return Path.Combine(Folder, "ayarlar.txt"); } }

        public int Mode;
        public bool SitesToo = true;
        public bool AutoConnect;
        public List<string> Apps = new List<string> { "Discord.exe" };
        public List<string> Domains = new List<string> {
            "discord.com", "discord.gg", "discordapp.com", "discordapp.net", "discord.media",
            "discordcdn.com", "discordstatus.com", "discord.new", "discord.gift", "discord.gifts",
            "discord.co", "discord.dev", "dis.gd", "discordactivities.com", "discordsays.com"
        };

        public static Settings Load()
        {
            var s = new Settings();
            if (!File.Exists(FilePath)) return s;
            var apps = new List<string>(); var domains = new List<string>();
            foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
            {
                int i = line.IndexOf('=');
                if (i < 0) continue;
                string k = line.Substring(0, i), v = line.Substring(i + 1);
                if (k == "mod") { int md; if (int.TryParse(v, out md) && md >= 0 && md <= 2) s.Mode = md; }
                else if (k == "siteler") s.SitesToo = v == "1";
                else if (k == "otomatik") s.AutoConnect = v == "1";
                else if (k == "app") apps.Add(v);
                else if (k == "alan") domains.Add(v);
            }
            s.Apps = apps; s.Domains = domains;
            return s;
        }

        public void Save()
        {
            Directory.CreateDirectory(Folder);
            var lines = new List<string> { "mod=" + Mode, "siteler=" + (SitesToo ? "1" : "0"), "otomatik=" + (AutoConnect ? "1" : "0") };
            lines.AddRange(Apps.Select(a => "app=" + a));
            lines.AddRange(Domains.Select(d => "alan=" + d));
            File.WriteAllLines(FilePath, lines.ToArray(), Encoding.UTF8);
        }

        public Rules ToRules()
        {
            return new Rules { Mode = Mode, SitesToo = SitesToo, Apps = new List<string>(Apps), Domains = new List<string>(Domains) };
        }
    }

    public static class SystemProxy
    {
        public static string Key = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        public static string RunOnce = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
        static string Backup { get { return Path.Combine(Settings.Folder, "proxy-yedek.txt"); } }

        [DllImport("wininet.dll")]
        static extern bool InternetSetOption(IntPtr h, int option, IntPtr buffer, int len);

        static void Refresh()
        {
            InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
            InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
        }

        public static void Enable(int port)
        {
            Directory.CreateDirectory(Settings.Folder);
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                if (!File.Exists(Backup))
                {
                    var lines = new List<string>();
                    lines.Add("ProxyEnable=" + Convert.ToInt32(k.GetValue("ProxyEnable", 0)));
                    foreach (var n in new[] { "ProxyServer", "ProxyOverride", "AutoConfigURL" })
                    {
                        var v = k.GetValue(n) as string;
                        if (v != null) lines.Add(n + "=" + v);
                    }
                    File.WriteAllLines(Backup, lines.ToArray(), Encoding.UTF8);
                }
                k.SetValue("ProxyServer", "127.0.0.1:" + port, RegistryValueKind.String);
                k.SetValue("ProxyOverride", "localhost;127.*;10.*;192.168.*;<local>", RegistryValueKind.String);
                k.DeleteValue("AutoConfigURL", false);
                k.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
            }
            // Bilgisayar tunel acikken kapanirsa, sonraki oturumda proxy geri alinsin
            using (var r = Registry.CurrentUser.CreateSubKey(RunOnce))
                r.SetValue("TunelTRGeriAl", "\"" + Application.ExecutablePath + "\" --geri-al");
            Refresh();
        }

        public static void Restore()
        {
            if (!File.Exists(Backup)) return;
            var map = new Dictionary<string, string>();
            foreach (var line in File.ReadAllLines(Backup, Encoding.UTF8))
            {
                int i = line.IndexOf('=');
                if (i > 0) map[line.Substring(0, i)] = line.Substring(i + 1);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(Key))
            {
                int en = 0;
                if (map.ContainsKey("ProxyEnable")) int.TryParse(map["ProxyEnable"], out en);
                k.SetValue("ProxyEnable", en, RegistryValueKind.DWord);
                foreach (var n in new[] { "ProxyServer", "ProxyOverride", "AutoConfigURL" })
                {
                    if (map.ContainsKey(n)) k.SetValue(n, map[n], RegistryValueKind.String);
                    else k.DeleteValue(n, false);
                }
            }
            using (var r = Registry.CurrentUser.OpenSubKey(RunOnce, true))
                if (r != null) r.DeleteValue("TunelTRGeriAl", false);
            File.Delete(Backup);
            Refresh();
        }
    }

    static partial class Program
    {
        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();
        [DllImport("psapi.dll")]
        static extern bool EmptyWorkingSet(IntPtr process);

        public static void FocusWindow() { PostMessage((IntPtr)0xFFFF, ShowMessage, IntPtr.Zero, IntPtr.Zero); }

        // Bosta bekleyen surecin kullanmadigi bellek sayfalarini Windows'a geri verir
        public static void Trim()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            EmptyWorkingSet(GetCurrentProcess());
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")]
        static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        public static int ShowMessage = RegisterWindowMessage("TunelTR.Goster");

        static string MutexName = "TunelTR.TekOrnek";

        static bool Acquire(Mutex m, int ms)
        {
            try { return m.WaitOne(ms); }
            catch (AbandonedMutexException) { return true; }
        }

        // Ana program gorev yoneticisinden bile kapatilsa internet ayari geri alinsin
        public static void StartWatchdog()
        {
            Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--bekci " + Process.GetCurrentProcess().Id)
                { UseShellExecute = false, CreateNoWindow = true });
        }

        static void Watch(Mutex mutex, int pid)
        {
            try
            {
                var parent = Process.GetProcessById(pid);
                Trim();
                parent.WaitForExit();
            }
            catch (ArgumentException) { }
            if (!Acquire(mutex, 0)) return;    // yeni bir ornek calisiyor, ayar onun
            try { SystemProxy.Restore(); }
            finally { mutex.ReleaseMutex(); }
        }

        static void RunEngine(bool hidden, bool connectNow)
        {
            Application.EnableVisualStyles();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                SystemProxy.Restore();
                MessageBox.Show("Beklenmeyen hata: " + e.Exception.Message, "TunelTR");
                Environment.Exit(1);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate { SystemProxy.Restore(); };
            Application.Run(new Engine(hidden, connectNow));
        }

        [STAThread]
        static void Main(string[] args)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 64;
#if TEST
            // Yalnizca test derlemesi: gercek ayarlara ve calisan programa dokunmaz
            var testDir = Environment.GetEnvironmentVariable("TUNELTR_TEST");
            if (testDir == null) return;
            Settings.Folder = testDir;
            SystemProxy.Key = @"Software\TunelTRTest\Internet";
            SystemProxy.RunOnce = @"Software\TunelTRTest\RunOnce";
            MutexName += ".test";
            Pipe.Name += ".test";
            ShowMessage = RegisterWindowMessage("TunelTR.Goster.test");
#endif

            // Test modu: sistem ayarlarina dokunmadan yontemleri dener, sonucu dosyaya yazar
            if (args.Length == 2 && args[0] == "--test")
            {
                var sb = new StringBuilder();
                int best = Tester.FindBest(s => sb.AppendLine(s));
                sb.AppendLine("en iyi = " + best);
                File.WriteAllText(args[1], sb.ToString(), Encoding.UTF8);
                return;
            }
            // Test modu: yalnizca yerel proxy (sistem proxy'sine dokunmaz)
            if (args.Length == 2 && args[0] == "--yalniz-proxy")
            {
                var server = new ProxyServer { Rules = new Settings().ToRules() };
                server.Start(int.Parse(args[1]));
                Thread.Sleep(60000);
                server.Stop();
                return;
            }

            if (args.Length == 1 && args[0] == "--arayuz")
            {
                RunWindow();
                return;
            }
            var mutex = new Mutex(false, MutexName);
            if (args.Length == 2 && args[0] == "--bekci")
            {
                Watch(mutex, int.Parse(args[1]));
                return;
            }
            // Guncellemeden sonra eski surumun kapanmasini bekle
            if (!Acquire(mutex, args.Contains("--guncellendi") ? 15000 : 1500))
            {
                // Arka planda zaten calisiyor: yalnizca pencereyi ac
                if (!args.Contains("--geri-al") && !args.Contains("--tepsi"))
                    Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--arayuz") { UseShellExecute = false });
                return;
            }
            try
            {
                SystemProxy.Restore();   // onceki calisma duzgun kapanmadiysa
                if (args.Contains("--geri-al")) return;
                Updater.Cleanup(Application.ExecutablePath);
                RunEngine(args.Contains("--tepsi"), args.Contains("--baglan"));
            }
            finally { mutex.ReleaseMutex(); }
        }
    }
}
