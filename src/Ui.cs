// TunelTR arayuzu (WPF). Gorunum Ui.xaml icinde, davranis burada.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace TunelTR
{
    static partial class Program
    {
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        static void RunWindow()
        {
            bool first;
            using (var only = new Mutex(true, MutexName + ".Arayuz", out first))
            {
                if (!first && !Acquire(only, 500))
                {
                    PostMessage((IntPtr)0xFFFF, ShowMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                // Yazilim cizimi: ekran karti yuzeyi acilmadigi icin daha az bellek
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                var main = new MainWindow();
                app.Run(main.Window);
            }
        }
    }

    public class MainWindow
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public readonly Window Window;
        readonly Settings settings = Settings.Load();
        int state = -1;
        long lastLog;
        bool loading = true, polling;
        List<AppInfo> appCache = new List<AppInfo>();
        Action dialogOk;


        class AppInfo { public string Name, Path; public bool Running, HasWindow; }

        T F<T>(string name) where T : class { return (T)Window.FindName(name); }
        static Brush Res(FrameworkElement e, string key) { return (Brush)e.FindResource(key); }

        public MainWindow()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Ui.xaml"))
                Window = (Window)XamlReader.Load(s);
            Window.Icon = Imaging.CreateBitmapSourceFromHIcon(Engine.MakeIcon(Drawing.Color.FromArgb(124, 92, 255)).Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());

            // Baslik cubugu
            MouseButtonEventHandler drag = delegate(object o, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) Window.DragMove(); };
            F<Border>("TitleBar").MouseLeftButtonDown += drag;
            F<Border>("Side").MouseLeftButtonDown += drag;
            F<Button>("MinButton").Click += delegate { Window.WindowState = WindowState.Minimized; };
            F<Button>("CloseButton").Click += delegate { Window.Close(); };
            Window.SourceInitialized += delegate
            {
                var handle = new WindowInteropHelper(Window).Handle;
                int round = 2;   // Windows 11 yuvarlak koseleri; eski surumlerde etkisiz
                Program.DwmSetWindowAttribute(handle, 33, ref round, 4);
                HwndSource.FromHwnd(handle).AddHook(delegate(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
                {
                    if (msg == Program.ShowMessage) Show();
                    return IntPtr.Zero;
                });
            };

            // Sayfalar
            foreach (var pair in new[] { "Home", "Split", "Sites", "Log" })
            {
                string page = pair;
                F<RadioButton>("Nav" + page).Checked += delegate { ShowPage(page); };
            }

            // Ana sayfa
            F<Button>("PowerButton").Click += delegate { Command("DEGISTIR"); };
            F<Button>("DiscordButton").Click += delegate { RestartDiscord(); };
            var autoStart = F<CheckBox>("AutoStart");
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                autoStart.IsChecked = k != null && k.GetValue("TunelTR") != null;
            autoStart.Click += delegate
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (autoStart.IsChecked == true) k.SetValue("TunelTR", "\"" + Forms.Application.ExecutablePath + "\" --tepsi");
                    else k.DeleteValue("TunelTR", false);
                }
            };
            var autoConnect = F<CheckBox>("AutoConnect");
            autoConnect.IsChecked = settings.AutoConnect;
            autoConnect.Click += delegate { settings.AutoConnect = autoConnect.IsChecked == true; settings.Save(); };

            // Uygulamalar
            var modes = new[] { F<RadioButton>("ModeOnly"), F<RadioButton>("ModeExcept"), F<RadioButton>("ModeAll") };
            modes[settings.Mode].IsChecked = true;
            for (int i = 0; i < modes.Length; i++)
            {
                int mode = i;
                modes[i].Checked += delegate { settings.Mode = mode; Apply(); RenderApps(); };
            }
            F<TextBox>("SearchBox").TextChanged += delegate { RenderApps(); };
            F<Button>("RefreshButton").Click += delegate { RefreshApps(); };
            F<Button>("AddExeButton").Click += delegate { AddExe(); };

            // Siteler
            var sitesToo = F<CheckBox>("SitesToo");
            sitesToo.IsChecked = settings.SitesToo;
            sitesToo.Click += delegate { settings.SitesToo = sitesToo.IsChecked == true; Apply(); };
            F<Button>("AddSiteButton").Click += delegate { AddSite(); };
            F<TextBox>("SiteBox").KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter) AddSite(); };
            RenderSites();

            // Guncelleme ve iletisim kutusu
            F<TextBlock>("VersionText").Text = "Sürüm " + Yayin.Surum;
            F<Button>("UpdateButton").Click += delegate { CheckUpdate(); };
            F<Button>("DialogCancel").Click += delegate { F<Grid>("Overlay").Visibility = Visibility.Collapsed; };
            F<Button>("DialogOk").Click += delegate
            {
                F<Grid>("Overlay").Visibility = Visibility.Collapsed;
                var action = dialogOk; dialogOk = null;
                if (action != null) action();
            };

            SetState(0);
            loading = false;

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            timer.Tick += delegate { if (Window.WindowState != WindowState.Minimized) Poll(); };
            timer.Start();
            Poll();
        }

        void Show() { Window.WindowState = WindowState.Normal; Window.Activate(); }

        public void ShowPage(string name)
        {
            foreach (var p in new[] { "Home", "Split", "Sites", "Log" })
                F<FrameworkElement>("Page" + p).Visibility = p == name ? Visibility.Visible : Visibility.Collapsed;
            if (name == "Split") RefreshApps();
        }

        // ---------- Arka plan sureciyle iletisim ----------

        void Command(string command)
        {
            Background(() => Pipe.Send(command), (result, error) =>
            {
                if (result == null) Window.Close();   // arka plan sureci kapanmis
                else Poll();
            });
        }

        void Poll()
        {
            if (polling) return;
            polling = true;
            long after = lastLog;
            Background(() => Pipe.Send("DURUM " + after), (result, error) =>
            {
                polling = false;
                var lines = (List<string>)result;
                if (lines == null) { Window.Close(); return; }
                Show(lines);
            });
        }

        public void Show(List<string> lines)
        {
            var values = new Dictionary<string, string>();
            var added = new StringBuilder();
            foreach (var line in lines)
            {
                int i = line.IndexOf('=');
                if (i < 0) continue;
                string key = line.Substring(0, i), value = line.Substring(i + 1);
                if (key == "log")
                {
                    int bar = value.IndexOf('|');
                    lastLog = long.Parse(value.Substring(0, bar));
                    added.Append(value.Substring(bar + 1)).Append("\r\n");
                }
                else values[key] = value;
            }
            if (added.Length > 0)
            {
                var box = F<TextBox>("LogBox");
                if (box.Text.Length > 30000) box.Text = box.Text.Substring(15000);
                box.AppendText(added.ToString());
                box.ScrollToEnd();
            }
            if (!values.ContainsKey("durum")) return;
            int next = int.Parse(values["durum"]);
            if (next != state) SetState(next);
            F<TextBlock>("DetailText").Text = values["detay"].Length > 0 ? values["detay"]
                : next == Engine.On ? "Tünel açık. Discord açıksa yeniden başlatın." : "Bağlanmak için düğmeye basın.";
            F<TextBlock>("StatTunnel").Text = values["tunel"];
            F<TextBlock>("StatDirect").Text = values["dogrudan"];
            F<TextBlock>("StatTime").Text = TimeSpan.FromSeconds(long.Parse(values["sure"])).ToString(@"hh\:mm\:ss");
            if (values.ContainsKey("hata")) Dialog("Bağlanılamadı", values["hata"], null);
        }

        // Surekli animasyon yok: yalnizca birkac saniyelik aramada donen halka calisir
        void SetState(int next)
        {
            state = next;
            bool on = next == Engine.On, busy = next == Engine.Searching;
            F<TextBlock>("StatusText").Text = on ? "Bağlı" : busy ? "Hazırlanıyor" : "Bağlı değil";
            F<TextBlock>("PowerText").Text = on ? "KES" : busy ? "İPTAL" : "BAĞLAN";
            F<TextBlock>("PowerGlyph").Foreground = on ? new SolidColorBrush(Color.FromRgb(0x3D, 0xF0, 0xA0)) : Brushes.White;

            var glow = F<System.Windows.Shapes.Ellipse>("Glow");
            ((RadialGradientBrush)glow.Fill).GradientStops[0].Color = on ? Color.FromRgb(0x22, 0xD3, 0x8A) : Color.FromRgb(0x7C, 0x5C, 0xFF);
            glow.Opacity = on ? 0.6 : 0.3;

            var spinner = F<System.Windows.Shapes.Path>("Spinner");
            spinner.Visibility = busy ? Visibility.Visible : Visibility.Hidden;
            var turn = busy ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever } : null;
            if (turn != null) Timeline.SetDesiredFrameRate(turn, 30);
            ((RotateTransform)spinner.RenderTransform).BeginAnimation(RotateTransform.AngleProperty, turn);
        }

        // ---------- Bolunmus tunelleme ----------

        void Apply()
        {
            if (loading) return;
            settings.Save();
            Command("UYGULA");
        }

        void RefreshApps()
        {
            var found = new Dictionary<string, AppInfo>(StringComparer.OrdinalIgnoreCase);
            var me = Process.GetCurrentProcess();
            foreach (var proc in Process.GetProcesses())
            {
                using (proc)
                {
                    try
                    {
                        if (proc.SessionId != me.SessionId || proc.Id == me.Id) continue;
                        string name = proc.ProcessName + ".exe";
                        AppInfo a;
                        if (!found.TryGetValue(name, out a)) found[name] = a = new AppInfo { Name = name, Running = true };
                        a.HasWindow |= proc.MainWindowHandle != IntPtr.Zero;
                        if (a.Path == null) a.Path = ProcessLookup.PathOfPid(proc.Id);
                    }
                    catch (InvalidOperationException) { }
                }
            }
            // Windows'un kendi arka plan surecleri listeyi kalabaliklastirmasin
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
            var list = found.Values.Where(a => a.Path == null ? a.HasWindow
                : !a.Path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var chosen in settings.Apps)
                if (!list.Any(a => a.Name.Equals(chosen, StringComparison.OrdinalIgnoreCase)))
                    list.Add(new AppInfo { Name = chosen, Path = chosen.IndexOf('\\') >= 0 ? chosen : null });
            appCache = list.OrderByDescending(a => IsChosen(a.Name)).ThenByDescending(a => a.HasWindow).ThenBy(a => a.Name).ToList();
            RenderApps();
        }

        bool IsChosen(string name) { return settings.Apps.Contains(name, StringComparer.OrdinalIgnoreCase); }

        void RenderApps()
        {
            var panel = F<StackPanel>("AppList");
            panel.Children.Clear();
            string filter = F<TextBox>("SearchBox").Text.Trim();
            bool enabled = settings.Mode != Rules.All;
            foreach (var info in appCache)
            {
                var a = info;
                if (filter.Length > 0 && a.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;

                var row = new DockPanel();
                var icon = new Image { Width = 28, Height = 28, Source = IconOf(a.Path), Margin = new Thickness(0, 0, 12, 0) };
                row.Children.Add(icon);
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock { Text = System.IO.Path.GetFileNameWithoutExtension(a.Name), FontWeight = FontWeights.SemiBold,
                    Foreground = Res(Window, "Fg") });
                text.Children.Add(new TextBlock { Text = !a.Running ? "Kapalı" : a.HasWindow ? "Açık" : "Arka planda", FontSize = 11,
                    Foreground = Res(Window, "Dim") });
                row.Children.Add(text);

                var toggle = new CheckBox { Style = (Style)Window.FindResource("Switch"), Content = row, IsChecked = IsChosen(a.Name), IsEnabled = enabled };
                toggle.Click += delegate
                {
                    settings.Apps.RemoveAll(x => x.Equals(a.Name, StringComparison.OrdinalIgnoreCase));
                    if (toggle.IsChecked == true) settings.Apps.Add(a.Name);
                    Apply();
                };
                panel.Children.Add(new Border { Background = Res(Window, "Card"), CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 0, 6), Child = toggle });
            }
        }

        static ImageSource IconOf(string path)
        {
            try
            {
                using (var icon = path != null && File.Exists(path) ? Drawing.Icon.ExtractAssociatedIcon(path) : null)
                {
                    var use = icon ?? Drawing.SystemIcons.Application;
                    var image = Imaging.CreateBitmapSourceFromHIcon(use.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    image.Freeze();
                    return image;
                }
            }
            catch (ArgumentException) { return null; }
            catch (IOException) { return null; }
        }

        void AddExe()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Program (*.exe)|*.exe" };
            if (d.ShowDialog(Window) != true) return;
            if (!IsChosen(d.FileName)) settings.Apps.Add(d.FileName);
            Apply();
            RefreshApps();
        }

        // ---------- Siteler ----------

        static string CleanDomain(string s)
        {
            s = s.Trim().ToLowerInvariant();
            int i = s.IndexOf("://");
            if (i >= 0) s = s.Substring(i + 3);
            i = s.IndexOf('/');
            if (i >= 0) s = s.Substring(0, i);
            return s.TrimStart('*').Trim('.');
        }

        void AddSite()
        {
            var box = F<TextBox>("SiteBox");
            string d = CleanDomain(box.Text);
            if (d.Length == 0 || d.IndexOf('.') < 0 || d.IndexOf(' ') >= 0) return;
            if (!settings.Domains.Contains(d)) settings.Domains.Insert(0, d);
            box.Text = "";
            Apply();
            RenderSites();
        }

        void RenderSites()
        {
            var panel = F<WrapPanel>("SiteList");
            panel.Children.Clear();
            foreach (var domain in settings.Domains)
            {
                string d = domain;
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new TextBlock { Text = d, Foreground = Res(Window, "Fg"), VerticalAlignment = VerticalAlignment.Center });
                var remove = new Button { Style = (Style)Window.FindResource("WinBtn"), Content = "\uE8BB", Width = 24, Height = 24,
                    FontSize = 8, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Kaldır" };
                remove.Click += delegate { settings.Domains.Remove(d); Apply(); RenderSites(); };
                row.Children.Add(remove);
                panel.Children.Add(new Border { Background = Res(Window, "Card"), BorderBrush = Res(Window, "Line"), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(18), Padding = new Thickness(14, 4, 6, 4), Margin = new Thickness(0, 0, 8, 8), Child = row });
            }
        }

        // ---------- Discord, guncelleme, yardimcilar ----------

        void RestartDiscord()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string update = System.IO.Path.Combine(local, "Discord", "Update.exe");
            if (!File.Exists(update))
            {
                Dialog("Discord bulunamadı", "Açıksa kapatıp kendiniz yeniden açın.", null);
                return;
            }
            foreach (var proc in Process.GetProcessesByName("Discord"))
            {
                try { proc.Kill(); proc.WaitForExit(3000); }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            }
            Process.Start(update, "--processStart Discord.exe");
        }

        void Dialog(string title, string text, Action ok)
        {
            F<TextBlock>("DialogTitle").Text = title;
            F<TextBlock>("DialogText").Text = text;
            F<Button>("DialogCancel").Visibility = ok == null ? Visibility.Collapsed : Visibility.Visible;
            dialogOk = ok;
            F<Grid>("Overlay").Visibility = Visibility.Visible;
        }

        void CheckUpdate()
        {
            if (!Updater.Configured)
            {
                Dialog("Güncelleme", "Bu derlemede güncelleme kaynağı ayarlı değil. (Geliştirici: yayinla.ps1 ile derleyin.)", null);
                return;
            }
            var button = F<Button>("UpdateButton");
            button.IsEnabled = false;
            button.Content = "Denetleniyor...";
            Background(() => Updater.Check(), (result, error) =>
            {
                ResetUpdateButton();
                if (error != null) { Dialog("Güncelleme denetlenemedi", error, null); return; }
                var release = (Release)result;
                if (release == null) { Dialog("Güncelleme", "En güncel sürümü kullanıyorsunuz.", null); return; }
                Dialog("Yeni sürüm " + release.Version, "İndirilip imzası doğrulandıktan sonra kurulacak.", () => Install(release));
            });
        }

        void Install(Release release)
        {
            var button = F<Button>("UpdateButton");
            button.IsEnabled = false;
            button.Content = "İndiriliyor...";
            string exe = Forms.Application.ExecutablePath;
            Background(() => { Updater.Install(release, exe); return null; }, (result, error) =>
            {
                ResetUpdateButton();
                if (error != null) { Dialog("Güncelleme kurulamadı", error, null); return; }
                // Arka plan sureci yeni surumle bastan baslar, o da pencereyi yeniden acar
                Background(() => Pipe.Send("YENIDEN"), (r, e) => Window.Close());
            });
        }

        void ResetUpdateButton()
        {
            var button = F<Button>("UpdateButton");
            button.IsEnabled = true;
            button.Content = "Güncellemeleri denetle";
        }

        void Post(Action action) { Window.Dispatcher.BeginInvoke(action); }

        void Background(Func<object> work, Action<object, string> done)
        {
            var t = new Thread(() =>
            {
                object result = null; string error = null;
                try { result = work(); }
                catch (Exception ex) { error = ex.Message; }   // hata kullaniciya gosterilir
                Post(() => done(result, error));
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
