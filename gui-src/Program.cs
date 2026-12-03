// sing-box 图形界面（WPF / .NET Framework 4.8，C# 5 语法，用系统自带 csc 编译）
// 只通过 Clash API 读写运行时状态，不修改 config.json。
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Interop;
using System.Windows.Input;
using System.Net.NetworkInformation;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;
using ShapePath = System.Windows.Shapes.Path;

[assembly: AssemblyTitle("sing-box GUI")]
[assembly: AssemblyProduct("sing-box GUI")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace SingBoxGui
{
    static class Program
    {
        const string CoreName = "sing-box";

        [STAThread]
        static int Main(string[] args)
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            string dir = FindClientDir(Path.GetDirectoryName(exe));

            if (args.Length >= 2 && args[0] == "--ctl") return Ctl(dir, args[1]);
            if (args.Length >= 3 && args[0] == "--rule-test") return ConfigEdit.Test(dir, args);

            string shot = null, shotPage = "home", cliMode = null, cliLight = null, cliDark = null, cliSub = null;
            int cliFs = -1;
            bool demoChart = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--shot" && i + 1 < args.Length)
                {
                    shot = args[++i];
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) shotPage = args[++i];
                }
                else if (args[i] == "--mode" && i + 1 < args.Length) cliMode = args[++i];
                else if (args[i] == "--light" && i + 1 < args.Length) cliLight = args[++i];
                else if (args[i] == "--dark" && i + 1 < args.Length) cliDark = args[++i];
                else if (args[i] == "--sub" && i + 1 < args.Length) cliSub = args[++i];
                else if (args[i] == "--fs" && i + 1 < args.Length) int.TryParse(args[++i], out cliFs);
                else if (args[i] == "--dir" && i + 1 < args.Length) dir = args[++i];
                else if (args[i] == "--demo-chart") demoChart = true;
            }

            Mutex mutex = null;
            EventWaitHandle showEvent = null;
            if (shot == null)
            {
                bool created;
                mutex = new Mutex(true, "SingBoxGui.Single", out created);
                showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "SingBoxGui.Show");
                if (!created) { showEvent.Set(); return 0; }
            }

            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            WF.Application.EnableVisualStyles();

            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var ui = new MainUi(dir, exe, shot, shotPage, cliMode, cliLight, cliDark, cliSub, cliFs, demoChart);
            ui.StartHidden = args.Contains("--tray");
            ui.StartCore = args.Contains("--start-core");
            app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
            {
                e.Handled = true;
                ui.Toast("出错: " + e.Exception.Message);
            };
            if (showEvent != null)
            {
                var t = new Thread(delegate()
                {
                    while (true)
                    {
                        showEvent.WaitOne();
                        app.Dispatcher.BeginInvoke(new Action(ui.ShowWindow));
                    }
                });
                t.IsBackground = true;
                t.Start();
            }
            ui.Start();
            app.Run();
            GC.KeepAlive(mutex);
            return 0;
        }

        static string FindClientDir(string exeDir)
        {
            if (File.Exists(Path.Combine(exeDir, CoreName + ".exe"))) return exeDir;
            string parent = Path.GetDirectoryName(exeDir);
            if (parent != null && File.Exists(Path.Combine(parent, CoreName + ".exe"))) return parent;
            return exeDir;
        }

        // 以管理员身份被自身重新拉起时执行：start / stop / restart
        static int Ctl(string dir, string action)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(CoreName))
                {
                    try { p.Kill(); p.WaitForExit(5000); } catch { }
                }
                if (action == "stop") return 0;
                Thread.Sleep(800);
                var psi = new ProcessStartInfo(Path.Combine(dir, CoreName + ".exe"), "run -c config.json");
                psi.WorkingDirectory = dir;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
                return 0;
            }
            catch { return 1; }
        }
    }

    static class J
    {
        public static object Get(object o, string k)
        {
            var d = o as Dictionary<string, object>;
            object v;
            if (d != null && d.TryGetValue(k, out v)) return v;
            return null;
        }
        public static string Str(object o, string k)
        {
            object v = Get(o, k);
            return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture);
        }
        public static long Long(object o, string k)
        {
            object v = Get(o, k);
            if (v == null) return 0;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); } catch { return 0; }
        }
        public static List<object> Arr(object o, string k)
        {
            object v = Get(o, k);
            var e = v as System.Collections.IEnumerable;
            if (e == null || v is string) return new List<object>();
            return e.Cast<object>().ToList();
        }
    }

    static class Fmt
    {
        static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };
        public static string Bytes(double v)
        {
            int i = 0;
            while (v >= 1024 && i < Units.Length - 1) { v /= 1024; i++; }
            string f = i == 0 ? "F0" : (v >= 100 ? "F0" : (v >= 10 ? "F1" : "F2"));
            return v.ToString(f, CultureInfo.InvariantCulture) + " " + Units[i];
        }
        public static string Speed(double v) { return Bytes(v) + "/s"; }
        public static string Dur(TimeSpan t)
        {
            if (t.TotalSeconds < 0) t = TimeSpan.Zero;
            if (t.TotalHours >= 1) return (int)t.TotalHours + "h " + t.Minutes.ToString("00") + "m";
            if (t.TotalMinutes >= 1) return t.Minutes + "m " + t.Seconds.ToString("00") + "s";
            return t.Seconds + "s";
        }
    }

    static class C
    {
        public static bool IsDark = false;
        public static Brush Text = B("#18181B");
        public static Brush Muted = B("#71717A");
        public static Brush Accent = B("#2563EB");
        public static Brush AccentSoft = B("#1D4ED8");
        public static Brush Green = B("#16A34A");
        public static Brush Amber = B("#D97706");
        public static Brush Red = B("#DC2626");
        public static Brush Dim = B("#A1A1AA");
        public static Brush Claude = B("#7C3AED");

        public static Brush PillBlueBg = B("#EFF6FF");
        public static Brush PillBlueBorder = B("#BFDBFE");
        public static Brush PillGreenBg = B("#ECFDF5");
        public static Brush PillGreenBorder = B("#A7F3D0");
        public static Brush PillAmberBg = B("#FEF3C7");
        public static Brush PillAmberBorder = B("#FDE68A");
        public static Brush PillRedBg = B("#FEF2F2");
        public static Brush PillRedBorder = B("#FECACA");
        public static Brush PillClaudeBg = B("#F5F3FF");
        public static Brush PillClaudeBorder = B("#DDD6FE");
        public static Brush PillDimBg = B("#F4F3F0");
        public static Brush PillDimBorder = B("#E6E4DF");

        public static Brush NodeBg = B("#F8F7F4");
        public static Brush NodeBorder = B("#EAE7E1");
        public static Brush NodeActiveBlueBg = B("#EFF6FF");
        public static Brush NodeActiveBlueBorder = B("#3B82F6");
        public static Brush NodeActivePurpleBg = B("#F5F3FF");
        public static Brush NodeActivePurpleBorder = B("#8B5CF6");
        public static Brush NodeIconBg = B("#EEEDE9");
        public static Brush NodeIconFg = B("#52525B");
        public static Brush NodeIconBlueBg = B("#DBEAFE");
        public static Brush NodeIconBlueFg = B("#1D4ED8");
        public static Brush NodeIconPurpleBg = B("#EDE9FE");
        public static Brush NodeIconPurpleFg = B("#6D28D9");
        public static Brush SigOff = B("#DFDDD7");

        public static Brush B(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
        public static Brush Grad(string c1, string c2, double x1, double y1, double x2, double y2)
        {
            var g = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(c1),
                (Color)ColorConverter.ConvertFromString(c2),
                new Point(x1, y1), new Point(x2, y2));
            g.Freeze();
            return g;
        }
        public static Brush Radial(string c1, string c2)
        {
            var g = new RadialGradientBrush(
                (Color)ColorConverter.ConvertFromString(c1),
                (Color)ColorConverter.ConvertFromString(c2));
            g.Freeze();
            return g;
        }
    }

    static class Dwm
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        public static void Apply(Window w, bool isDark)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
                int dark = isDark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
            }
            catch { }
        }
    }

    class ThemeSwatchItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string ShortName { get; set; }
        public string Desc { get; set; }
        public bool IsDark { get; set; }
        public Brush SwatchBg { get; set; }
        public Brush SwatchBorder { get; set; }
        public Brush SwatchCard { get; set; }
        public Brush SwatchAccent { get; set; }
        public Brush SwatchDot { get; set; }
        public bool IsSelected { get; set; }
        public Visibility CheckVis { get { return IsSelected ? Visibility.Visible : Visibility.Collapsed; } }
        public Brush CardBg { get { return IsSelected ? C.PillBlueBg : C.NodeBg; } }
        public Brush CardBorder { get { return IsSelected ? C.Accent : C.NodeBorder; } }
    }

    static class Themes
    {
        public static readonly string[] LightIds = { "pure-milk", "pearl-mist", "warm-blush", "ice-glass" };
        public static readonly string[] DarkIds = { "obsidian", "midnight-blue", "warm-charcoal", "aurora" };

        public static string ShortLabel(string id)
        {
            switch (id)
            {
                case "pure-milk": return "牛奶白";
                case "pearl-mist": return "暖珠白";
                case "warm-blush": return "晨杏白";
                case "ice-glass": return "云母白";
                case "obsidian": return "曜夜深";
                case "midnight-blue": return "午夜蓝";
                case "warm-charcoal": return "暖黑咖";
                case "aurora": return "霓虹紫";
                default: return "浅色";
            }
        }

        public static string FullName(string id)
        {
            switch (id)
            {
                case "pure-milk": return "纯净牛奶白";
                case "pearl-mist": return "柔雾暖珠白";
                case "warm-blush": return "微暖晨杏白";
                case "ice-glass": return "清透云母白";
                case "obsidian": return "曜夜深炭";
                case "midnight-blue": return "深海午夜蓝";
                case "warm-charcoal": return "暖炭黑咖";
                case "aurora": return "暗黑霓虹紫";
                default: return id;
            }
        }

        public static List<ThemeSwatchItem> BuildSwatches(bool dark, string selectedId)
        {
            var list = new List<ThemeSwatchItem>();
            if (!dark)
            {
                list.Add(MakeSwatch("pure-milk", "纯净牛奶白", "洁净透亮，微微带暖不发黄", false, "#F9F8F6", "#E5E3DE", "#FFFFFF", "#2563EB", "#16A34A", selectedId));
                list.Add(MakeSwatch("pearl-mist", "柔雾暖珠白", "丝滑珍珠暖灰，沉静高级", false, "#F3F2F0", "#DFDDD9", "#FFFFFF", "#27272A", "#15803D", selectedId));
                list.Add(MakeSwatch("warm-blush", "微暖晨杏白", "淡粉晨光奶白，温柔治愈", false, "#FBF7F5", "#EFE4DF", "#FFFFFF", "#DF5A64", "#16A34A", selectedId));
                list.Add(MakeSwatch("ice-glass", "清透云母白", "Win11 清爽冰蓝云母质感", false, "#EEF4FA", "#D4E1F1", "#FAFCFF", "#0067C0", "#0D9488", selectedId));
            }
            else
            {
                list.Add(MakeSwatch("obsidian", "曜夜深炭", "经典深炭蓝，耐看护眼", true, "#090C14", "#232D42", "#141A28", "#3B82F6", "#4ADE80", selectedId));
                list.Add(MakeSwatch("midnight-blue", "深海午夜蓝", "沉静深海蓝与冰青微光", true, "#07111F", "#1B3252", "#0E1C31", "#0EA5E9", "#2DD4BF", selectedId));
                list.Add(MakeSwatch("warm-charcoal", "暖炭黑咖", "护眼暖黑灰与琥珀金点缀", true, "#121110", "#302C28", "#1C1A18", "#E08E45", "#4ADE80", selectedId));
                list.Add(MakeSwatch("aurora", "暗黑霓虹紫", "午夜星云与紫青流光", true, "#090915", "#2B2752", "#141329", "#8B5CF6", "#22D3EE", selectedId));
            }
            return list;
        }

        static ThemeSwatchItem MakeSwatch(string id, string name, string desc, bool dark, string bg, string bd, string card, string acc, string dot, string sel)
        {
            var it = new ThemeSwatchItem();
            it.Id = id; it.Name = name; it.ShortName = ShortLabel(id); it.Desc = desc; it.IsDark = dark;
            it.SwatchBg = C.B(bg); it.SwatchBorder = C.B(bd); it.SwatchCard = C.B(card);
            it.SwatchAccent = C.B(acc); it.SwatchDot = C.B(dot);
            it.IsSelected = id == sel;
            return it;
        }

        static DropShadowEffect Shadow(double blur, double depth, double opacity, string hex)
        {
            var e = new DropShadowEffect();
            e.BlurRadius = blur;
            e.ShadowDepth = depth;
            e.Direction = 270;
            e.Opacity = opacity;
            e.Color = (Color)ColorConverter.ConvertFromString(hex);
            e.Freeze();
            return e;
        }

        public static void ApplyFontScale(Window w, int level)
        {
            if (level < 0) level = 0;
            if (level > 3) level = 3;
            double[][] tbl = {
                new double[] { 11.5, 12.5, 13.5, 15.0, 16.5, 22.0, 23.0, 33.0 }, // 0: 标准
                new double[] { 12.5, 13.5, 14.5, 16.0, 17.5, 23.0, 24.0, 35.0 }, // 1: 舒适（默认）
                new double[] { 13.5, 14.5, 15.5, 17.0, 19.0, 25.0, 26.0, 37.0 }, // 2: 大字
                new double[] { 14.5, 15.5, 16.5, 18.5, 20.5, 26.5, 28.0, 39.0 }  // 3: 特大
            };
            double[] s = tbl[level];
            var r = w.Resources;
            r["FsXs"] = s[0]; r["FsSm"] = s[1]; r["FsBase"] = s[2]; r["FsMd"] = s[3];
            r["FsLg"] = s[4]; r["FsTitle"] = s[5]; r["FsStat"] = s[6]; r["FsBig"] = s[7];
        }

        public static void Apply(Window w, string id)
        {
            bool dark = Array.IndexOf(DarkIds, id) >= 0;
            C.IsDark = dark;
            var r = w.Resources;

            if (id == "midnight-blue")
            {
                r["WinBg"] = C.B("#07111F");
                r["GlowTopLeft"] = C.Radial("#2E0EA5E9", "#000EA5E9");
                r["GlowTopRight"] = C.Radial("#1C2DD4BF", "#002DD4BF");
                r["GlowBottomRight"] = C.Radial("#246366F1", "#006366F1");
                r["CardBg"] = C.Grad("#0F1E34", "#0B1628", 0, 0, 0, 1);
                r["HeroCardBg"] = C.Grad("#11233D", "#0C182B", 0, 0, 0, 1);
                r["CardHoverBg"] = C.B("#152946"); r["SubtleBg"] = C.B("#12233C");
                r["InputBg"] = C.B("#0A1526"); r["LogBg"] = C.B("#081120");
                r["TopoBg"] = C.B("#091425"); r["TopoNodeBg"] = C.B("#102038");
                r["TopoNodeHiBg"] = C.B("#0F2D4A"); r["TopoNodeHiBorder"] = C.B("#1D6E9E");
                r["NavPillBg"] = C.B("#0D1B30"); r["NavPillBorder"] = C.B("#1C3454");
                r["NavActiveBg"] = C.B("#0F3454"); r["NavActiveBorder"] = C.B("#0EA5E9"); r["NavActiveFg"] = C.B("#FFFFFF");
                r["NavHoverBg"] = C.B("#142845");
                r["OrbCoreBg"] = C.Radial("#162D4C", "#0A172B"); r["OrbCoreBorder"] = C.B("#23436E");
                r["Line"] = C.B("#1A2F4E"); r["LineStrong"] = C.B("#294773"); r["ChartGridBrush"] = C.B("#152845");
                r["Text"] = C.B("#F0F7FF"); r["TextSub"] = C.B("#C7DBEF"); r["Muted"] = C.B("#7F9EC0"); r["Faint"] = C.B("#516E91");
                r["Accent"] = C.B("#0EA5E9"); r["AccentBg"] = C.B("#0E2D47"); r["AccentBorder"] = C.B("#1C5D8A"); r["AccentText"] = C.B("#38BDF8");
                r["LogoBg"] = C.Grad("#38BDF8", "#0284C7", 0, 0, 1, 1);
                r["DownColor"] = C.B("#38BDF8"); r["UpColor"] = C.B("#2DD4BF");
                r["DownFillBrush"] = C.Grad("#4838BDF8", "#0238BDF8", 0, 0, 0, 1); r["UpFillBrush"] = C.Grad("#302DD4BF", "#022DD4BF", 0, 0, 0, 1);
                r["ProxyBarBrush"] = C.Grad("#0EA5E9", "#38BDF8", 0, 0, 1, 0); r["DirectBarBrush"] = C.Grad("#14B8A6", "#2DD4BF", 0, 0, 1, 0);
                r["BarTrackBg"] = C.B("#152845"); r["BtnBg"] = C.B("#12233C"); r["BtnBorder"] = C.B("#213B61"); r["WinBtnBg"] = C.B("#112138");
                r["RowHoverBg"] = C.B("#142642"); r["RowSelectedBg"] = C.B("#183459"); r["ScrollBrush"] = C.B("#2B4870");
                r["ToastBg"] = C.B("#102542"); r["ToastBorder"] = C.B("#255080"); r["ToastText"] = C.B("#F0F7FF"); r["CustomTagBg"] = C.B("#103050");
                r["CardShadow"] = Shadow(24, 5, 0.34, "#02060D"); r["NavShadow"] = Shadow(18, 4, 0.32, "#02060D");
                SetDarkCodeColors("#F0F7FF", "#7F9EC0", "#516E91", "#0EA5E9", "#38BDF8", "#2DD4BF", "#FBBF24", "#FB7185", "#A78BFA", "#0E2D47", "#1C5D8A", "#0C2D2B", "#1A5E58", "#221A42", "#4E3894", "#102038", "#1D3557", "#123254", "#0EA5E9", "#241B47", "#8B5CF6", "#162A47", "#C7DBEF", "#143D66", "#7DD3FC", "#312363", "#DDD6FE", "#22395C");
            }
            else if (id == "warm-charcoal")
            {
                r["WinBg"] = C.B("#121110");
                r["GlowTopLeft"] = C.Radial("#26E08E45", "#00E08E45");
                r["GlowTopRight"] = C.Radial("#164ADE80", "#004ADE80");
                r["GlowBottomRight"] = C.Radial("#1EC084FC", "#00C084FC");
                r["CardBg"] = C.Grad("#1C1A18", "#171513", 0, 0, 0, 1);
                r["HeroCardBg"] = C.Grad("#1F1C19", "#171513", 0, 0, 0, 1);
                r["CardHoverBg"] = C.B("#24211E"); r["SubtleBg"] = C.B("#211E1B");
                r["InputBg"] = C.B("#151311"); r["LogBg"] = C.B("#141210");
                r["TopoBg"] = C.B("#161412"); r["TopoNodeBg"] = C.B("#201D1A");
                r["TopoNodeHiBg"] = C.B("#2E2318"); r["TopoNodeHiBorder"] = C.B("#755029");
                r["NavPillBg"] = C.B("#1B1917"); r["NavPillBorder"] = C.B("#2F2B27");
                r["NavActiveBg"] = C.B("#38281A"); r["NavActiveBorder"] = C.B("#E08E45"); r["NavActiveFg"] = C.B("#FFF8F0");
                r["NavHoverBg"] = C.B("#25221F");
                r["OrbCoreBg"] = C.Radial("#282420", "#171513"); r["OrbCoreBorder"] = C.B("#3B352F");
                r["Line"] = C.B("#2B2723"); r["LineStrong"] = C.B("#403A34"); r["ChartGridBrush"] = C.B("#24211D");
                r["Text"] = C.B("#F5F2EE"); r["TextSub"] = C.B("#D4CCC3"); r["Muted"] = C.B("#968C82"); r["Faint"] = C.B("#696057");
                r["Accent"] = C.B("#E08E45"); r["AccentBg"] = C.B("#2E2217"); r["AccentBorder"] = C.B("#6E4B28"); r["AccentText"] = C.B("#F3A966");
                r["LogoBg"] = C.Grad("#F0A35C", "#C7722A", 0, 0, 1, 1);
                r["DownColor"] = C.B("#F0A35C"); r["UpColor"] = C.B("#4ADE80");
                r["DownFillBrush"] = C.Grad("#44F0A35C", "#02F0A35C", 0, 0, 0, 1); r["UpFillBrush"] = C.Grad("#2C4ADE80", "#024ADE80", 0, 0, 0, 1);
                r["ProxyBarBrush"] = C.Grad("#E08E45", "#F5B87A", 0, 0, 1, 0); r["DirectBarBrush"] = C.Grad("#22C55E", "#4ADE80", 0, 0, 1, 0);
                r["BarTrackBg"] = C.B("#26231F"); r["BtnBg"] = C.B("#211E1B"); r["BtnBorder"] = C.B("#35302B"); r["WinBtnBg"] = C.B("#201D1A");
                r["RowHoverBg"] = C.B("#24201D"); r["RowSelectedBg"] = C.B("#33271C"); r["ScrollBrush"] = C.B("#453E38");
                r["ToastBg"] = C.B("#28231E"); r["ToastBorder"] = C.B("#4D4238"); r["ToastText"] = C.B("#F5F2EE"); r["CustomTagBg"] = C.B("#332519");
                r["CardShadow"] = Shadow(24, 5, 0.34, "#000000"); r["NavShadow"] = Shadow(18, 4, 0.30, "#000000");
                SetDarkCodeColors("#F5F2EE", "#968C82", "#696057", "#E08E45", "#F3A966", "#4ADE80", "#FBBF24", "#F87171", "#C084FC", "#2E2217", "#6E4B28", "#122B1E", "#235C3E", "#281D3A", "#573B85", "#1E1B18", "#2F2A26", "#2E2318", "#E08E45", "#271C3A", "#A855F7", "#292521", "#D4CCC3", "#402F1F", "#F5B87A", "#352552", "#E9D5FF", "#38332E");
            }
            else if (id == "aurora")
            {
                r["WinBg"] = C.B("#090915");
                r["GlowTopLeft"] = C.Radial("#308B5CF6", "#008B5CF6");
                r["GlowTopRight"] = C.Radial("#2022D3EE", "#0022D3EE");
                r["GlowBottomRight"] = C.Radial("#24F472B6", "#00F472B6");
                r["CardBg"] = C.Grad("#15142B", "#100F22", 0, 0, 0, 1);
                r["HeroCardBg"] = C.Grad("#181534", "#101024", 0, 0, 0, 1);
                r["CardHoverBg"] = C.B("#1C1A3A"); r["SubtleBg"] = C.B("#1A1836");
                r["InputBg"] = C.B("#0E0E20"); r["LogBg"] = C.B("#0C0C1A");
                r["TopoBg"] = C.B("#0D0C1D"); r["TopoNodeBg"] = C.B("#161530");
                r["TopoNodeHiBg"] = C.B("#221A4A"); r["TopoNodeHiBorder"] = C.B("#6B42C7");
                r["NavPillBg"] = C.B("#14132B"); r["NavPillBorder"] = C.B("#2A2652");
                r["NavActiveBg"] = C.B("#291E57"); r["NavActiveBorder"] = C.B("#8B5CF6"); r["NavActiveFg"] = C.B("#FFFFFF");
                r["NavHoverBg"] = C.B("#1D1B3D");
                r["OrbCoreBg"] = C.Radial("#201C42", "#0F0E22"); r["OrbCoreBorder"] = C.B("#3A336E");
                r["Line"] = C.B("#27244A"); r["LineStrong"] = C.B("#3F3A73"); r["ChartGridBrush"] = C.B("#1F1C3D");
                r["Text"] = C.B("#F5F3FF"); r["TextSub"] = C.B("#D4D1F0"); r["Muted"] = C.B("#938FBA"); r["Faint"] = C.B("#64608C");
                r["Accent"] = C.B("#8B5CF6"); r["AccentBg"] = C.B("#221947"); r["AccentBorder"] = C.B("#5B3BB5"); r["AccentText"] = C.B("#C4B5FD");
                r["LogoBg"] = C.Grad("#A855F7", "#06B6D4", 0, 0, 1, 1);
                r["DownColor"] = C.B("#22D3EE"); r["UpColor"] = C.B("#F472B6");
                r["DownFillBrush"] = C.Grad("#4822D3EE", "#0222D3EE", 0, 0, 0, 1); r["UpFillBrush"] = C.Grad("#34F472B6", "#02F472B6", 0, 0, 0, 1);
                r["ProxyBarBrush"] = C.Grad("#8B5CF6", "#22D3EE", 0, 0, 1, 0); r["DirectBarBrush"] = C.Grad("#EC4899", "#F472B6", 0, 0, 1, 0);
                r["BarTrackBg"] = C.B("#1F1D3D"); r["BtnBg"] = C.B("#191736"); r["BtnBorder"] = C.B("#332F61"); r["WinBtnBg"] = C.B("#181633");
                r["RowHoverBg"] = C.B("#1C1A3B"); r["RowSelectedBg"] = C.B("#292054"); r["ScrollBrush"] = C.B("#443E78");
                r["ToastBg"] = C.B("#1F1B4A"); r["ToastBorder"] = C.B("#6D28D9"); r["ToastText"] = C.B("#F5F3FF"); r["CustomTagBg"] = C.B("#271D4F");
                r["CardShadow"] = Shadow(24, 5, 0.36, "#04030D"); r["NavShadow"] = Shadow(18, 4, 0.34, "#04030D");
                SetDarkCodeColors("#F5F3FF", "#938FBA", "#64608C", "#8B5CF6", "#22D3EE", "#34D399", "#FBBF24", "#FB7185", "#C4B5FD", "#112C3D", "#1E5D75", "#0E2E27", "#1F6354", "#26194A", "#6839B8", "#161530", "#2A264F", "#142B3E", "#22D3EE", "#281A4D", "#A855F7", "#211E42", "#D4D1F0", "#173D54", "#67E8F9", "#37236B", "#DDD6FE", "#2E2A54");
            }
            else if (id == "obsidian")
            {
                r["WinBg"] = C.B("#090C14");
                r["GlowTopLeft"] = C.Radial("#2B3B82F6", "#003B82F6");
                r["GlowTopRight"] = C.Radial("#1A10B981", "#0010B981");
                r["GlowBottomRight"] = C.Radial("#268B5CF6", "#008B5CF6");
                r["CardBg"] = C.Grad("#141926", "#10141F", 0, 0, 0, 1);
                r["HeroCardBg"] = C.Grad("#151C2B", "#0F1420", 0, 0, 0, 1);
                r["CardHoverBg"] = C.B("#1A2234"); r["SubtleBg"] = C.B("#171E2E");
                r["InputBg"] = C.B("#0E131E"); r["LogBg"] = C.B("#0C1019");
                r["TopoBg"] = C.B("#0B0F19"); r["TopoNodeBg"] = C.B("#141B2B");
                r["TopoNodeHiBg"] = C.B("#152745"); r["TopoNodeHiBorder"] = C.B("#2D5699");
                r["NavPillBg"] = C.B("#131826"); r["NavPillBorder"] = C.B("#232C42");
                r["NavActiveBg"] = C.B("#1A2D52"); r["NavActiveBorder"] = C.B("#3B82F6"); r["NavActiveFg"] = C.B("#FFFFFF");
                r["NavHoverBg"] = C.B("#1B2336");
                r["OrbCoreBg"] = C.Radial("#1D2A3B", "#0E1624"); r["OrbCoreBorder"] = C.B("#2B394F");
                r["Line"] = C.B("#212A3E"); r["LineStrong"] = C.B("#33415C"); r["ChartGridBrush"] = C.B("#1B2336");
                r["Text"] = C.B("#F1F5F9"); r["TextSub"] = C.B("#CBD5E1"); r["Muted"] = C.B("#8A99B2"); r["Faint"] = C.B("#5B6982");
                r["Accent"] = C.B("#3B82F6"); r["AccentBg"] = C.B("#162847"); r["AccentBorder"] = C.B("#2D5494"); r["AccentText"] = C.B("#60A5FA");
                r["LogoBg"] = C.Grad("#60A5FA", "#2563EB", 0, 0, 1, 1);
                r["DownColor"] = C.B("#38BDF8"); r["UpColor"] = C.B("#34D399");
                r["DownFillBrush"] = C.Grad("#4838BDF8", "#0238BDF8", 0, 0, 0, 1); r["UpFillBrush"] = C.Grad("#3034D399", "#0234D399", 0, 0, 0, 1);
                r["ProxyBarBrush"] = C.Grad("#3B82F6", "#38BDF8", 0, 0, 1, 0); r["DirectBarBrush"] = C.Grad("#8B5CF6", "#A78BFA", 0, 0, 1, 0);
                r["BarTrackBg"] = C.B("#1B2336"); r["BtnBg"] = C.B("#171F30"); r["BtnBorder"] = C.B("#27334A"); r["WinBtnBg"] = C.B("#161D2C");
                r["RowHoverBg"] = C.B("#182032"); r["RowSelectedBg"] = C.B("#1E2E4D"); r["ScrollBrush"] = C.B("#334155");
                r["ToastBg"] = C.B("#1E293B"); r["ToastBorder"] = C.B("#334155"); r["ToastText"] = C.B("#F8FAFC"); r["CustomTagBg"] = C.B("#1B2945");
                r["CardShadow"] = Shadow(24, 5, 0.32, "#000000"); r["NavShadow"] = Shadow(18, 4, 0.30, "#000000");
                SetDarkCodeColors("#F1F5F9", "#8A99B2", "#5B6982", "#3B82F6", "#60A5FA", "#4ADE80", "#FBBF24", "#F87171", "#C4B5FD", "#152745", "#2C5394", "#0F2B1E", "#1F5E40", "#231942", "#4E3591", "#151C2B", "#242E44", "#172A4A", "#3B82F6", "#241B45", "#8B5CF6", "#1D263A", "#CBD5E1", "#1F3B6E", "#93C5FD", "#322261", "#DDD6FE", "#2A344B");
            }
            else if (id == "pearl-mist")
            {
                // 浅色 2：柔雾暖珠白（丝滑珍珠微暖浅灰，零发黄，精致克制）
                r["WinBg"] = C.B("#F3F2F0");
                r["GlowTopLeft"] = C.Radial("#166366F1", "#006366F1");
                r["GlowTopRight"] = C.Radial("#1210B981", "#0010B981");
                r["GlowBottomRight"] = C.Radial("#148B5CF6", "#008B5CF6");
                r["CardBg"] = C.B("#FFFFFF"); r["HeroCardBg"] = C.Grad("#FFFFFF", "#FAF9F8", 0, 0, 0, 1);
                r["CardHoverBg"] = C.B("#FAF9F7"); r["SubtleBg"] = C.B("#EFEEEC");
                r["InputBg"] = C.B("#FFFFFF"); r["LogBg"] = C.B("#F8F7F5");
                r["TopoBg"] = C.B("#F4F3F1"); r["TopoNodeBg"] = C.B("#FFFFFF");
                r["TopoNodeHiBg"] = C.B("#EEF2FF"); r["TopoNodeHiBorder"] = C.B("#A5B4FC");
                r["NavPillBg"] = C.B("#FFFFFF"); r["NavPillBorder"] = C.B("#E4E2DE");
                r["NavActiveBg"] = C.B("#27272A"); r["NavActiveBorder"] = C.B("#27272A"); r["NavActiveFg"] = C.B("#FFFFFF");
                r["NavHoverBg"] = C.B("#EFECE8");
                r["OrbCoreBg"] = C.Radial("#FFFFFF", "#F6F5F3"); r["OrbCoreBorder"] = C.B("#E2E0DC");
                r["Line"] = C.B("#E6E4E0"); r["LineStrong"] = C.B("#D1CEC8"); r["ChartGridBrush"] = C.B("#EEEDE9");
                r["Text"] = C.B("#18181B"); r["TextSub"] = C.B("#3F3F46"); r["Muted"] = C.B("#71717A"); r["Faint"] = C.B("#A1A1AA");
                r["Accent"] = C.B("#3B5BDB"); r["AccentBg"] = C.B("#EEF2FF"); r["AccentBorder"] = C.B("#C7D2FE"); r["AccentText"] = C.B("#3451C6");
                r["LogoBg"] = C.Grad("#4C6EF5", "#364FC7", 0, 0, 1, 1);
                r["DownColor"] = C.B("#3B5BDB"); r["UpColor"] = C.B("#15803D");
                r["DownFillBrush"] = C.Grad("#303B5BDB", "#023B5BDB", 0, 0, 0, 1); r["UpFillBrush"] = C.Grad("#2215803D", "#0215803D", 0, 0, 0, 1);
                r["ProxyBarBrush"] = C.Grad("#3B5BDB", "#5C7CFA", 0, 0, 1, 0); r["DirectBarBrush"] = C.Grad("#16A34A", "#34D399", 0, 0, 1, 0);
                r["BarTrackBg"] = C.B("#E8E6E2"); r["BtnBg"] = C.B("#FFFFFF"); r["BtnBorder"] = C.B("#DCD9D4"); r["WinBtnBg"] = C.B("#EAE8E4");
                r["RowHoverBg"] = C.B("#F4F3F0"); r["RowSelectedBg"] = C.B("#EAEFFC"); r["ScrollBrush"] = C.B("#CCC9C2");
                r["ToastBg"] = C.B("#18181B"); r["ToastBorder"] = C.B("#3F3F46"); r["ToastText"] = C.B("#FFFFFF"); r["CustomTagBg"] = C.B("#EEF2FF");
                r["CardShadow"] = Shadow(20, 4, 0.06, "#18181B"); r["NavShadow"] = Shadow(16, 3, 0.06, "#18181B");
                SetLightCodeColors("#18181B", "#71717A", "#A1A1AA", "#3B5BDB", "#3451C6", "#15803D", "#C77700", "#DC2626", "#7048E8", "#EEF2FF", "#C7D2FE", "#ECFDF5", "#A7F3D0", "#F3F0FF", "#D0BFFF", "#F7F6F4", "#E6E4E0", "#EEF2FF", "#4C6EF5", "#F3F0FF", "#7950F2", "#ECEAE6", "#52525B", "#DBE4FF", "#3451C6", "#E5DBFF", "#6741D9", "#DCDAD5");
            }
            else if (id == "warm-blush")
            {
                // 浅色 3：微暖晨杏白（干净柔桃奶白，绝不发黄）
                r["WinBg"] = C.B("#FBF7F5");
                r["GlowTopLeft"] = C.Radial("#20F472B6", "#00F472B6");
                r["GlowTopRight"] = C.Radial("#1634D399", "#0034D399");
                r["GlowBottomRight"] = C.Radial("#1DFB923C", "#00FB923C");
                r["CardBg"] = C.B("#FFFFFF"); r["HeroCardBg"] = C.Grad("#FFFFFF", "#FDF9F8", 0, 0, 0, 1);
                r["CardHoverBg"] = C.B("#FCF8F6"); r["SubtleBg"] = C.B("#F7EFEA");
                r["InputBg"] = C.B("#FFFFFF"); r["LogBg"] = C.B("#FBF7F5");
                r["TopoBg"] = C.B("#F8F1ED"); r["TopoNodeBg"] = C.B("#FFFFFF");
                r["TopoNodeHiBg"] = C.B("#FEF1F2"); r["TopoNodeHiBorder"] = C.B("#FBC2C7");
                r["NavPillBg"] = C.B("#FFFFFF"); r["NavPillBorder"] = C.B("#EFE4DF");
                r["NavActiveBg"] = C.B("#DF5A64"); r["NavActiveBorder"] = C.B("#DF5A64"); r["NavActiveFg"] = C.B("#FFFFFF");
                r["NavHoverBg"] = C.B("#F7ECE8");
                r["OrbCoreBg"] = C.Radial("#FFFFFF", "#FBF5F2"); r["OrbCoreBorder"] = C.B("#EEDFD9");
                r["Line"] = C.B("#F0E6E2"); r["LineStrong"] = C.B("#DFD0CA"); r["ChartGridBrush"] = C.B("#F5ECE8");
                r["Text"] = C.B("#231C1B"); r["TextSub"] = C.B("#524542"); r["Muted"] = C.B("#82716D"); r["Faint"] = C.B("#AE9E9A");
                r["Accent"] = C.B("#D9535F"); r["AccentBg"] = C.B("#FEF1F2"); r["AccentBorder"] = C.B("#F9C6CA"); r["AccentText"] = C.B("#C6424E");
                r["LogoBg"] = C.Grad("#F0727C", "#D44854", 0, 0, 1, 1);
                r["DownColor"] = C.B("#D9535F"); r["UpColor"] = C.B("#16A34A");
                r["DownFillBrush"] = C.Grad("#30D9535F", "#02D9535F", 0, 0, 0, 1); r["UpFillBrush"] = C.Grad("#2216A34A", "#0216A34A", 0, 0, 0, 1);
                r["ProxyBarBrush"] = C.Grad("#DF5A64", "#F4858D", 0, 0, 1, 0); r["DirectBarBrush"] = C.Grad("#16A34A", "#34D399", 0, 0, 1, 0);
                r["BarTrackBg"] = C.B("#F1E7E3"); r["BtnBg"] = C.B("#FFFFFF"); r["BtnBorder"] = C.B("#E8DBD6"); r["WinBtnBg"] = C.B("#F4EAE5");
                r["RowHoverBg"] = C.B("#FAF2EE"); r["RowSelectedBg"] = C.B("#FDECEE"); r["ScrollBrush"] = C.B("#DECFC9");
                r["ToastBg"] = C.B("#2B2120"); r["ToastBorder"] = C.B("#4D3B39"); r["ToastText"] = C.B("#FFF9F8"); r["CustomTagBg"] = C.B("#FEF1F2");
                r["CardShadow"] = Shadow(22, 4, 0.06, "#5C3A33"); r["NavShadow"] = Shadow(16, 3, 0.06, "#5C3A33");
                SetLightCodeColors("#231C1B", "#82716D", "#AE9E9A", "#D9535F", "#C6424E", "#16A34A", "#D97706", "#DC2626", "#7C3AED", "#FEF1F2", "#F9C6CA", "#ECFDF5", "#A7F3D0", "#F5F3FF", "#DDD6FE", "#FAF5F2", "#EFE4DF", "#FEF1F2", "#E2616B", "#F5F3FF", "#8B5CF6", "#F4EAE5", "#5C4D4A", "#FDE0E3", "#C6424E", "#EDE9FE", "#6D28D9", "#E6D8D3");
            }
            else if (id == "ice-glass")
            {
                // 浅色 4：清透云母白（Win11 清爽冰蓝云母）
                r["WinBg"] = C.B("#EFF4FA");
                r["GlowTopLeft"] = C.Radial("#243B82F6", "#003B82F6");
                r["GlowTopRight"] = C.Radial("#1A06B6D4", "#0006B6D4");
                r["GlowBottomRight"] = C.Radial("#1E6366F1", "#006366F1");
                r["CardBg"] = C.B("#FAFCFF"); r["HeroCardBg"] = C.Grad("#FFFFFF", "#F4F8FE", 0, 0, 0, 1);
                r["CardHoverBg"] = C.B("#F5F9FF"); r["SubtleBg"] = C.B("#E8F0FA");
                r["InputBg"] = C.B("#FFFFFF"); r["LogBg"] = C.B("#F5F8FD");
                r["TopoBg"] = C.B("#EDF3FB"); r["TopoNodeBg"] = C.B("#FFFFFF");
                r["TopoNodeHiBg"] = C.B("#E3F0FC"); r["TopoNodeHiBorder"] = C.B("#93C5FD");
                r["NavPillBg"] = C.B("#FAFCFF"); r["NavPillBorder"] = C.B("#D4E1F2");
                r["NavActiveBg"] = C.B("#0067C0"); r["NavActiveBorder"] = C.B("#0067C0"); r["NavActiveFg"] = C.B("#FFFFFF");
                r["NavHoverBg"] = C.B("#E5EFFA");
                r["OrbCoreBg"] = C.Radial("#FFFFFF", "#F0F6FD"); r["OrbCoreBorder"] = C.B("#D4E2F2");
                r["Line"] = C.B("#DAE4F2"); r["LineStrong"] = C.B("#BDD0E6"); r["ChartGridBrush"] = C.B("#E6EEF8");
                r["Text"] = C.B("#0F1B2D"); r["TextSub"] = C.B("#324763"); r["Muted"] = C.B("#5E7491"); r["Faint"] = C.B("#8FA3BD");
                r["Accent"] = C.B("#0067C0"); r["AccentBg"] = C.B("#E6F2FC"); r["AccentBorder"] = C.B("#A9D1F5"); r["AccentText"] = C.B("#005AA8");
                r["LogoBg"] = C.Grad("#2B90F5", "#005FB8", 0, 0, 1, 1);
                r["DownColor"] = C.B("#0284C7"); r["UpColor"] = C.B("#0D9488");
                r["DownFillBrush"] = C.Grad("#340284C7", "#020284C7", 0, 0, 0, 1); r["UpFillBrush"] = C.Grad("#240D9488", "#020D9488", 0, 0, 0, 1);
                r["ProxyBarBrush"] = C.Grad("#0067C0", "#38BDF8", 0, 0, 1, 0); r["DirectBarBrush"] = C.Grad("#0D9488", "#2DD4BF", 0, 0, 1, 0);
                r["BarTrackBg"] = C.B("#E0EAF6"); r["BtnBg"] = C.B("#FFFFFF"); r["BtnBorder"] = C.B("#CDDCEF"); r["WinBtnBg"] = C.B("#E3ECF7");
                r["RowHoverBg"] = C.B("#EDF4FC"); r["RowSelectedBg"] = C.B("#DFEEFC"); r["ScrollBrush"] = C.B("#BACCE0");
                r["ToastBg"] = C.B("#102036"); r["ToastBorder"] = C.B("#294466"); r["ToastText"] = C.B("#FFFFFF"); r["CustomTagBg"] = C.B("#E6F2FC");
                r["CardShadow"] = Shadow(22, 4, 0.07, "#163052"); r["NavShadow"] = Shadow(16, 3, 0.07, "#163052");
                SetLightCodeColors("#0F1B2D", "#5E7491", "#8FA3BD", "#0067C0", "#005AA8", "#0F7A48", "#C47000", "#C42B1C", "#6D41C6", "#E6F2FC", "#A9D1F5", "#E6F7EF", "#A5DEC2", "#EFEBFD", "#CEC2F7", "#F3F7FC", "#DAE4F2", "#E6F2FC", "#0078D4", "#EFEBFD", "#7C52D6", "#E5EEF8", "#425B7A", "#D3E8FA", "#005AA8", "#E3DCFA", "#5F37B5", "#CEDCED");
            }
            else
            {
                // 浅色 1（默认）：纯净牛奶白（极轻柔暖牛奶底，干净透亮，绝不发黄）
                r["WinBg"] = C.B("#F9F8F6");
                r["GlowTopLeft"] = C.Radial("#1660A5FA", "#0060A5FA");
                r["GlowTopRight"] = C.Radial("#1234D399", "#0034D399");
                r["GlowBottomRight"] = C.Radial("#14A78BFA", "#00A78BFA");
                r["CardBg"] = C.B("#FFFFFF"); r["HeroCardBg"] = C.Grad("#FFFFFF", "#FCFBF9", 0, 0, 0, 1);
                r["CardHoverBg"] = C.B("#FAF9F7"); r["SubtleBg"] = C.B("#F4F3F0");
                r["InputBg"] = C.B("#FFFFFF"); r["LogBg"] = C.B("#FAF9F7");
                r["TopoBg"] = C.B("#F5F4F1"); r["TopoNodeBg"] = C.B("#FFFFFF");
                r["TopoNodeHiBg"] = C.B("#EFF6FF"); r["TopoNodeHiBorder"] = C.B("#93C5FD");
                r["NavPillBg"] = C.B("#FFFFFF"); r["NavPillBorder"] = C.B("#E8E6E1");
                r["NavActiveBg"] = C.B("#2563EB"); r["NavActiveBorder"] = C.B("#2563EB"); r["NavActiveFg"] = C.B("#FFFFFF");
                r["NavHoverBg"] = C.B("#F2F1EE");
                r["OrbCoreBg"] = C.Radial("#FFFFFF", "#F8F7F4"); r["OrbCoreBorder"] = C.B("#E7E5E0");
                r["Line"] = C.B("#ECEAE5"); r["LineStrong"] = C.B("#D7D4CD"); r["ChartGridBrush"] = C.B("#F0EEEA");
                r["Text"] = C.B("#18181B"); r["TextSub"] = C.B("#3F3F46"); r["Muted"] = C.B("#71717A"); r["Faint"] = C.B("#9E9EA7");
                r["Accent"] = C.B("#2563EB"); r["AccentBg"] = C.B("#EFF6FF"); r["AccentBorder"] = C.B("#BFDBFE"); r["AccentText"] = C.B("#1D4ED8");
                r["LogoBg"] = C.Grad("#3B82F6", "#1D4ED8", 0, 0, 1, 1);
                r["DownColor"] = C.B("#0284C7"); r["UpColor"] = C.B("#16A34A");
                r["DownFillBrush"] = C.Grad("#300284C7", "#020284C7", 0, 0, 0, 1); r["UpFillBrush"] = C.Grad("#2216A34A", "#0216A34A", 0, 0, 0, 1);
                r["ProxyBarBrush"] = C.Grad("#2563EB", "#38BDF8", 0, 0, 1, 0); r["DirectBarBrush"] = C.Grad("#16A34A", "#34D399", 0, 0, 1, 0);
                r["BarTrackBg"] = C.B("#ECEAE5"); r["BtnBg"] = C.B("#FFFFFF"); r["BtnBorder"] = C.B("#E2DFD9"); r["WinBtnBg"] = C.B("#F0EEEA");
                r["RowHoverBg"] = C.B("#F5F4F0"); r["RowSelectedBg"] = C.B("#EBF3FF"); r["ScrollBrush"] = C.B("#D0CDC6");
                r["ToastBg"] = C.B("#18181B"); r["ToastBorder"] = C.B("#3F3F46"); r["ToastText"] = C.B("#FFFFFF"); r["CustomTagBg"] = C.B("#EFF6FF");
                r["CardShadow"] = Shadow(22, 4, 0.055, "#18181B"); r["NavShadow"] = Shadow(16, 3, 0.06, "#18181B");
                SetLightCodeColors("#18181B", "#71717A", "#9E9EA7", "#2563EB", "#1D4ED8", "#16A34A", "#D97706", "#DC2626", "#7C3AED", "#EFF6FF", "#BFDBFE", "#ECFDF5", "#A7F3D0", "#F5F3FF", "#DDD6FE", "#F8F7F4", "#EAE8E3", "#EFF6FF", "#3B82F6", "#F5F3FF", "#8B5CF6", "#F0EEEA", "#52525B", "#DBEAFE", "#1D4ED8", "#EDE9FE", "#6D28D9", "#E2DFD9");
            }

            Dwm.Apply(w, dark);
        }

        static void SetLightCodeColors(string text, string muted, string dim, string acc, string accSoft, string grn, string amb, string red, string cld,
            string pbBg, string pbBd, string pgBg, string pgBd, string pcBg, string pcBd,
            string nBg, string nBd, string nabBg, string nabBd, string napBg, string napBd,
            string niBg, string niFg, string nibBg, string nibFg, string nipBg, string nipFg, string sigOff)
        {
            C.Text = C.B(text); C.Muted = C.B(muted); C.Dim = C.B(dim);
            C.Accent = C.B(acc); C.AccentSoft = C.B(accSoft);
            C.Green = C.B(grn); C.Amber = C.B(amb); C.Red = C.B(red); C.Claude = C.B(cld);
            C.PillBlueBg = C.B(pbBg); C.PillBlueBorder = C.B(pbBd);
            C.PillGreenBg = C.B(pgBg); C.PillGreenBorder = C.B(pgBd);
            C.PillAmberBg = C.B("#FEF3C7"); C.PillAmberBorder = C.B("#FDE68A");
            C.PillRedBg = C.B("#FEF2F2"); C.PillRedBorder = C.B("#FECACA");
            C.PillClaudeBg = C.B(pcBg); C.PillClaudeBorder = C.B(pcBd);
            C.PillDimBg = C.B("#F3F2EF"); C.PillDimBorder = C.B("#E4E2DD");
            C.NodeBg = C.B(nBg); C.NodeBorder = C.B(nBd);
            C.NodeActiveBlueBg = C.Grad(nabBg, "#FFFFFF", 0, 0, 1, 1); C.NodeActiveBlueBorder = C.B(nabBd);
            C.NodeActivePurpleBg = C.Grad(napBg, "#FFFFFF", 0, 0, 1, 1); C.NodeActivePurpleBorder = C.B(napBd);
            C.NodeIconBg = C.B(niBg); C.NodeIconFg = C.B(niFg);
            C.NodeIconBlueBg = C.B(nibBg); C.NodeIconBlueFg = C.B(nibFg);
            C.NodeIconPurpleBg = C.B(nipBg); C.NodeIconPurpleFg = C.B(nipFg);
            C.SigOff = C.B(sigOff);
        }

        static void SetDarkCodeColors(string text, string muted, string dim, string acc, string accSoft, string grn, string amb, string red, string cld,
            string pbBg, string pbBd, string pgBg, string pgBd, string pcBg, string pcBd,
            string nBg, string nBd, string nabBg, string nabBd, string napBg, string napBd,
            string niBg, string niFg, string nibBg, string nibFg, string nipBg, string nipFg, string sigOff)
        {
            C.Text = C.B(text); C.Muted = C.B(muted); C.Dim = C.B(dim);
            C.Accent = C.B(acc); C.AccentSoft = C.B(accSoft);
            C.Green = C.B(grn); C.Amber = C.B(amb); C.Red = C.B(red); C.Claude = C.B(cld);
            C.PillBlueBg = C.B(pbBg); C.PillBlueBorder = C.B(pbBd);
            C.PillGreenBg = C.B(pgBg); C.PillGreenBorder = C.B(pgBd);
            C.PillAmberBg = C.B("#2D2110"); C.PillAmberBorder = C.B("#664A1B");
            C.PillRedBg = C.B("#2E141B"); C.PillRedBorder = C.B("#662634");
            C.PillClaudeBg = C.B(pcBg); C.PillClaudeBorder = C.B(pcBd);
            C.PillDimBg = C.B("#1A2232"); C.PillDimBorder = C.B("#2B364C");
            C.NodeBg = C.B(nBg); C.NodeBorder = C.B(nBd);
            C.NodeActiveBlueBg = C.Grad(nabBg, nBg, 0, 0, 1, 1); C.NodeActiveBlueBorder = C.B(nabBd);
            C.NodeActivePurpleBg = C.Grad(napBg, nBg, 0, 0, 1, 1); C.NodeActivePurpleBorder = C.B(napBd);
            C.NodeIconBg = C.B(niBg); C.NodeIconFg = C.B(niFg);
            C.NodeIconBlueBg = C.B(nibBg); C.NodeIconBlueFg = C.B(nibFg);
            C.NodeIconPurpleBg = C.B(nipBg); C.NodeIconPurpleFg = C.B(nipFg);
            C.SigOff = C.B(sigOff);
        }

        public static void ApplyOrbState(Window w, int state, bool pending)
        {
            var r = w.Resources;
            bool dark = C.IsDark;
            if (pending || state == 1)
            {
                r["OrbRingGrad"] = C.Grad("#F59E0B", "#FB923C", 0, 0, 1, 1);
                r["OrbDashedBrush"] = C.B(dark ? "#55F59E0B" : "#66D97706");
                r["OrbHaloBrush"] = C.Radial(dark ? "#30F59E0B" : "#22F59E0B", "#00F59E0B");
                r["OrbShadow"] = Shadow(26, 2, dark ? 0.34 : 0.20, "#D97706");
            }
            else if (state == 2)
            {
                r["OrbRingGrad"] = C.Grad(dark ? "#22C55E" : "#16A34A", dark ? "#38BDF8" : "#2563EB", 0, 0, 1, 1);
                r["OrbDashedBrush"] = C.B(dark ? "#484ADE80" : "#5016A34A");
                r["OrbHaloBrush"] = C.Radial(dark ? "#2E22C55E" : "#2216A34A", "#0022C55E");
                r["OrbShadow"] = Shadow(28, 3, dark ? 0.36 : 0.18, "#16A34A");
            }
            else
            {
                r["OrbRingGrad"] = C.B(dark ? "#334155" : "#CBD5E1");
                r["OrbDashedBrush"] = C.B(dark ? "#40475569" : "#6094A3B8");
                r["OrbHaloBrush"] = C.Radial(dark ? "#1664748B" : "#1494A3B8", "#0064748B");
                r["OrbShadow"] = Shadow(18, 2, dark ? 0.25 : 0.08, "#18181B");
            }
        }
    }

    class Api
    {
        readonly HttpClient http;
        readonly string baseUrl;
        public Api(string baseUrl, string secret, int timeoutSec)
        {
            var h = new HttpClientHandler();
            h.UseProxy = false;
            http = new HttpClient(h);
            http.Timeout = TimeSpan.FromSeconds(timeoutSec);
            if (!string.IsNullOrEmpty(secret))
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            this.baseUrl = baseUrl;
        }
        public async Task<object> Get(string path)
        {
            string s = await http.GetStringAsync(baseUrl + path).ConfigureAwait(false);
            var js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            return js.DeserializeObject(s);
        }
        public async Task<bool> Put(string path, string json)
        {
            var r = await http.PutAsync(baseUrl + path, new StringContent(json, Encoding.UTF8, "application/json")).ConfigureAwait(false);
            return r.IsSuccessStatusCode;
        }
        public async Task<bool> Delete(string path)
        {
            var r = await http.DeleteAsync(baseUrl + path).ConfigureAwait(false);
            return r.IsSuccessStatusCode;
        }
    }

    // 把配置写回成带缩进的 JSON（UTF-8 无 BOM 由调用方保证），保留键的原有顺序
    static class JsonOut
    {
        public static string Write(object o)
        {
            var sb = new StringBuilder();
            W(sb, o, 0);
            sb.Append("\n");
            return sb.ToString();
        }

        static bool IsScalar(object x)
        {
            return x == null || x is string || x is bool || x is decimal || x.GetType().IsPrimitive;
        }

        static void W(StringBuilder sb, object o, int ind)
        {
            if (o == null) { sb.Append("null"); return; }
            var d = o as Dictionary<string, object>;
            if (d != null)
            {
                if (d.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                int i = 0;
                foreach (var kv in d)
                {
                    sb.Append(' ', (ind + 1) * 2);
                    Str(sb, kv.Key);
                    sb.Append(": ");
                    W(sb, kv.Value, ind + 1);
                    if (++i < d.Count) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append(' ', ind * 2);
                sb.Append("}");
                return;
            }
            if (o is string) { Str(sb, (string)o); return; }
            if (o is bool) { sb.Append((bool)o ? "true" : "false"); return; }
            var e = o as System.Collections.IEnumerable;
            if (e != null)
            {
                var list = e.Cast<object>().ToList();
                if (list.Count == 0) { sb.Append("[]"); return; }
                if (list.All(IsScalar))
                {
                    sb.Append("[");
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        W(sb, list[i], ind);
                    }
                    sb.Append("]");
                    return;
                }
                sb.Append("[\n");
                for (int i = 0; i < list.Count; i++)
                {
                    sb.Append(' ', (ind + 1) * 2);
                    W(sb, list[i], ind + 1);
                    if (i < list.Count - 1) sb.Append(",");
                    sb.Append("\n");
                }
                sb.Append(' ', ind * 2);
                sb.Append("]");
                return;
            }
            sb.Append(Convert.ToString(o, CultureInfo.InvariantCulture));
        }

        static void Str(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }

    // 对 route.rules 的三种修改：改去向、添加自定义规则、删除自定义规则。出错返回提示文字，成功返回 null。
    static class ConfigEdit
    {
        static readonly string[] CustomKeys = { "domain", "domain_suffix", "domain_keyword", "domain_regex", "ip_cidr", "process_name" };

        public static object Read(string path)
        {
            var js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            return js.DeserializeObject(File.ReadAllText(path, Encoding.UTF8));
        }

        public static bool IsCustom(object rule)
        {
            var d = rule as Dictionary<string, object>;
            if (d == null) return false;
            int conds = 0;
            foreach (var kv in d)
            {
                if (kv.Key == "action" || kv.Key == "outbound") continue;
                if (Array.IndexOf(CustomKeys, kv.Key) < 0) return false;
                conds++;
            }
            return conds > 0;
        }

        static void Tags(object cfg, out string direct, out string proxy)
        {
            direct = null; proxy = null;
            foreach (object ob in J.Arr(cfg, "outbounds"))
            {
                string t = J.Str(ob, "type"), tag = J.Str(ob, "tag");
                if (direct == null && t == "direct") direct = tag;
                if (proxy == null && (t == "selector" || t == "urltest")) proxy = tag;
            }
            if (proxy == null) proxy = J.Str(J.Get(cfg, "route"), "final");
        }

        static string Apply(Dictionary<string, object> rule, string kind, string direct, string proxy)
        {
            if (kind == "block")
            {
                rule.Remove("outbound");
                rule["action"] = "reject";
                return null;
            }
            string tag = kind == "direct" ? direct : proxy;
            if (string.IsNullOrEmpty(tag)) return kind == "direct" ? "配置里没有直连出站" : "配置里没有代理出站";
            if (J.Str(rule, "action") == "reject")
            {
                rule.Remove("action");
                rule.Remove("method");
                rule.Remove("no_drop");
            }
            rule["outbound"] = tag;
            return null;
        }

        // index < 0 表示兜底规则 route.final
        public static string SetRule(object cfg, int index, string kind)
        {
            var route = J.Get(cfg, "route") as Dictionary<string, object>;
            if (route == null) return "配置里没有 route 段";
            string direct, proxy;
            Tags(cfg, out direct, out proxy);
            if (index < 0)
            {
                if (kind == "block") return "兜底规则不能设为拦截";
                string tag = kind == "direct" ? direct : proxy;
                if (string.IsNullOrEmpty(tag)) return "找不到对应的出站";
                route["final"] = tag;
                return null;
            }
            var rules = J.Arr(route, "rules");
            if (index >= rules.Count) return "配置已变化，请重试";
            var rule = rules[index] as Dictionary<string, object>;
            if (rule == null) return "配置已变化，请重试";
            return Apply(rule, kind, direct, proxy);
        }

        // 把用户输入（域名 / 网址 / IP / IP 段）变成规则条件
        public static string Parse(string input, out string key, out string value)
        {
            key = null; value = null;
            string s = (input ?? "").Trim();
            if (s.Length == 0) return "先输入域名或 IP，例如 example.com";
            if (s.Length > 4 && s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && s.IndexOfAny(new[] { '/', '\\', ':' }) < 0)
            {
                key = "process_name"; value = s;
                return null;
            }
            if (s.Contains("://"))
            {
                Uri u;
                if (!Uri.TryCreate(s, UriKind.Absolute, out u)) return "看不懂这个网址";
                s = u.Host;
            }
            IPAddress ip;
            int slash = s.IndexOf('/');
            if (slash > 0 && IPAddress.TryParse(s.Substring(0, slash), out ip))
            {
                int bits;
                if (!int.TryParse(s.Substring(slash + 1), out bits) || bits < 0 || bits > (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128))
                    return "IP 段的掩码不对";
                key = "ip_cidr"; value = ip + "/" + bits;
                return null;
            }
            if (slash > 0) s = s.Substring(0, slash);
            if (IPAddress.TryParse(s.Trim('[', ']'), out ip))
            {
                key = "ip_cidr";
                value = ip + (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? "/32" : "/128");
                return null;
            }
            int colon = s.LastIndexOf(':');
            if (colon > 0) s = s.Substring(0, colon);
            s = s.TrimStart('*', '.').TrimEnd('.').ToLowerInvariant();
            // 从网址栏粘来的 www.xxx.com 按整站 xxx.com 处理
            if (s.StartsWith("www.") && s.Split('.').Length > 2) s = s.Substring(4);
            try { s = new System.Globalization.IdnMapping().GetAscii(s); } catch { return "域名格式不对"; }
            if (!Regex.IsMatch(s, @"^[a-z0-9_-]+(\.[a-z0-9_-]+)+$")) return "域名格式不对，例如 example.com";
            key = "domain_suffix"; value = s;
            return null;
        }

        public static string AddRule(object cfg, string input, string kind)
        {
            var route = J.Get(cfg, "route") as Dictionary<string, object>;
            if (route == null) return "配置里没有 route 段";
            string key, value;
            string err = Parse(input, out key, out value);
            if (err != null) return err;
            string direct, proxy;
            Tags(cfg, out direct, out proxy);
            var rules = J.Arr(route, "rules");

            // 已经有同一条自定义规则：直接改它的去向
            foreach (object r in rules)
            {
                var d = r as Dictionary<string, object>;
                if (d == null || !IsCustom(d) || !d.ContainsKey(key)) continue;
                var vals = J.Arr(d, key);
                if (vals.Count == 1 && Convert.ToString(vals[0]) == value) return Apply(d, kind, direct, proxy);
            }

            var rule = new Dictionary<string, object>();
            rule[key] = new List<object> { value };
            err = Apply(rule, kind, direct, proxy);
            if (err != null) return err;

            // 插在开头的 sniff / DNS 劫持 / 私有地址 以及已有自定义规则之后，其余规则之前
            int pos = 0;
            for (int i = 0; i < rules.Count; i++)
            {
                var d = rules[i] as Dictionary<string, object>;
                string a = J.Str(d, "action");
                bool lead = a == "sniff" || a == "hijack-dns" || a == "resolve" || (d != null && d.ContainsKey("ip_is_private")) || IsCustom(d);
                if (!lead) break;
                pos = i + 1;
            }
            rules.Insert(pos, rule);
            route["rules"] = rules;
            return null;
        }

        public static string RemoveRule(object cfg, int index)
        {
            var route = J.Get(cfg, "route") as Dictionary<string, object>;
            if (route == null) return "配置里没有 route 段";
            var rules = J.Arr(route, "rules");
            if (index < 0 || index >= rules.Count || !IsCustom(rules[index])) return "只能删除自己添加的规则";
            rules.RemoveAt(index);
            route["rules"] = rules;
            return null;
        }

        // 自检：--rule-test <输出文件> same | set <序号> <kind> | add <输入> <kind> | del <序号>
        public static int Test(string dir, string[] a)
        {
            try
            {
                object cfg = Read(Path.Combine(dir, "config.json"));
                string err = null;
                if (a[2] == "set") err = SetRule(cfg, int.Parse(a[3]), a[4]);
                else if (a[2] == "add") err = AddRule(cfg, a[3], a[4]);
                else if (a[2] == "del") err = RemoveRule(cfg, int.Parse(a[3]));
                File.WriteAllText(a[1], err != null ? "ERROR: " + err : JsonOut.Write(cfg), new UTF8Encoding(false));
                return err != null ? 2 : 0;
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(a[1], "EXCEPTION: " + ex); } catch { }
                return 1;
            }
        }
    }

    class ProcInfo
    {
        public string Name = "";    // 如 steam.exe
        public string Path = "";
        public string Desc = "";    // 文件说明 / 产品名，如 “英雄联盟”
        public bool Matches(string kw)
        {
            return Name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                || Desc.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                || Path.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    // 用系统的连接表把“本地端口”对应到进程，从而知道每条连接是哪个程序发起的（不需要管理员权限）
    static class ProcMap
    {
        [DllImport("iphlpapi.dll")]
        static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool order, int af, int cls, uint reserved);
        [DllImport("iphlpapi.dll")]
        static extern uint GetExtendedUdpTable(IntPtr table, ref int size, bool order, int af, int cls, uint reserved);
        [DllImport("kernel32.dll")]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        static readonly Dictionary<int, ProcInfo> cache = new Dictionary<int, ProcInfo>();

        // 键形如 "t4:51234"（tcp/udp + IPv4/IPv6 + 本地端口），值为进程号
        public static Dictionary<string, int> Snapshot()
        {
            var map = new Dictionary<string, int>();
            Read(true, 2, 24, 8, 20, "t4:", map);
            Read(true, 23, 56, 20, 52, "t6:", map);
            Read(false, 2, 12, 4, 8, "u4:", map);
            Read(false, 23, 28, 20, 24, "u6:", map);
            return map;
        }

        static void Read(bool tcp, int af, int rowSize, int portOff, int pidOff, string prefix, Dictionary<string, int> map)
        {
            IntPtr buf = IntPtr.Zero;
            try
            {
                int size = 0;
                if (tcp) GetExtendedTcpTable(IntPtr.Zero, ref size, false, af, 5, 0);
                else GetExtendedUdpTable(IntPtr.Zero, ref size, false, af, 1, 0);
                if (size <= 0) return;
                size += 8192;
                buf = Marshal.AllocHGlobal(size);
                uint ret = tcp ? GetExtendedTcpTable(buf, ref size, false, af, 5, 0) : GetExtendedUdpTable(buf, ref size, false, af, 1, 0);
                if (ret != 0) return;
                int n = Marshal.ReadInt32(buf);
                for (int i = 0; i < n; i++)
                {
                    int row = 4 + i * rowSize;
                    int port = (Marshal.ReadByte(buf, row + portOff) << 8) | Marshal.ReadByte(buf, row + portOff + 1);
                    map[prefix + port] = Marshal.ReadInt32(buf, row + pidOff);
                }
            }
            catch { }
            finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); }
        }

        public static ProcInfo Find(Dictionary<string, int> snap, object metadata)
        {
            string port = J.Str(metadata, "sourcePort");
            if (port == "" || snap == null) return null;
            string p = J.Str(metadata, "network") == "udp" ? "u" : "t";
            bool v6 = J.Str(metadata, "sourceIP").Contains(":");
            int pid;
            if (!snap.TryGetValue(p + (v6 ? "6:" : "4:") + port, out pid) && !snap.TryGetValue(p + (v6 ? "4:" : "6:") + port, out pid)) return null;
            return Info(pid);
        }

        static ProcInfo Info(int pid)
        {
            ProcInfo pi;
            if (cache.TryGetValue(pid, out pi)) return pi;
            pi = new ProcInfo();
            if (pid == 0 || pid == 4) pi.Name = "System";
            else
            {
                IntPtr h = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
                if (h != IntPtr.Zero)
                {
                    try
                    {
                        var sb = new StringBuilder(1024);
                        int len = sb.Capacity;
                        if (QueryFullProcessImageName(h, 0, sb, ref len)) pi.Path = sb.ToString();
                    }
                    finally { CloseHandle(h); }
                }
                if (pi.Path != "")
                {
                    pi.Name = System.IO.Path.GetFileName(pi.Path);
                    try
                    {
                        var v = FileVersionInfo.GetVersionInfo(pi.Path);
                        pi.Desc = ((v.FileDescription ?? "") + " " + (v.ProductName ?? "")).Trim();
                    }
                    catch { }
                }
                else
                {
                    try { using (var p = Process.GetProcessById(pid)) pi.Name = p.ProcessName + ".exe"; } catch { }
                }
            }
            if (pi.Name == "") return null;   // 进程已退出，先不缓存
            if (cache.Count > 2000) cache.Clear();
            cache[pid] = pi;
            return pi;
        }
    }

    class Notify : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Raise(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    class LineItem : Notify
    {
        public string Group { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
        public string RawType { get; set; }
        public bool IsClaudeGroup { get; set; }
        public string ProtoShort { get; set; }
        public string ProtoDetail { get; set; }
        public string RoleHint { get; set; }
        public int DelayMs { get; set; }
        bool tested;

        string speedText = "";
        public string SpeedText { get { return speedText; } set { speedText = value; Raise("SpeedText"); } }
        bool isCurrent;
        public bool IsCurrent
        {
            get { return isCurrent; }
            set { if (isCurrent != value) { isCurrent = value; Raise("IsCurrent"); RefreshStyle(); } }
        }
        string delayText = "未测速";
        public string DelayText { get { return delayText; } set { delayText = value; Raise("DelayText"); } }
        Brush delayBrush = C.Dim;
        public Brush DelayBrush { get { return delayBrush; } set { delayBrush = value; Raise("DelayBrush"); } }

        public Brush CardBg { get { return isCurrent ? (IsClaudeGroup ? C.NodeActivePurpleBg : C.NodeActiveBlueBg) : C.NodeBg; } }
        public Brush CardBorder { get { return isCurrent ? (IsClaudeGroup ? C.NodeActivePurpleBorder : C.NodeActiveBlueBorder) : C.NodeBorder; } }
        public Brush IconBg { get { return isCurrent ? (IsClaudeGroup ? C.NodeIconPurpleBg : C.NodeIconBlueBg) : C.NodeIconBg; } }
        public Brush IconFg { get { return isCurrent ? (IsClaudeGroup ? C.NodeIconPurpleFg : C.NodeIconBlueFg) : C.NodeIconFg; } }
        public Visibility CurBadgeVis { get { return isCurrent ? Visibility.Visible : Visibility.Collapsed; } }
        public string CurBadgeText { get { return IsClaudeGroup ? "已锁定" : "使用中"; } }
        public Brush CurBadgeBg { get { return C.PillGreenBg; } }
        public Brush CurBadgeFg { get { return C.Green; } }

        Brush sig1 = C.SigOff, sig2 = C.SigOff, sig3 = C.SigOff, sig4 = C.SigOff;
        public Brush Sig1 { get { return sig1; } }
        public Brush Sig2 { get { return sig2; } }
        public Brush Sig3 { get { return sig3; } }
        public Brush Sig4 { get { return sig4; } }

        public void RefreshStyle()
        {
            UpdateSignals();
            Raise("CardBg"); Raise("CardBorder"); Raise("IconBg"); Raise("IconFg");
            Raise("CurBadgeVis"); Raise("CurBadgeText"); Raise("CurBadgeBg"); Raise("CurBadgeFg");
            if (!tested) { DelayBrush = C.Dim; }
            else if (DelayMs <= 0) { DelayBrush = C.Red; }
            else { DelayBrush = DelayMs < 400 ? C.Green : (DelayMs < 900 ? C.Amber : C.Red); }
        }

        void UpdateSignals()
        {
            if (!tested)
            {
                Brush b = isCurrent ? (IsClaudeGroup ? C.Claude : C.Accent) : C.SigOff;
                sig1 = b; sig2 = b; sig3 = isCurrent ? b : C.SigOff; sig4 = C.SigOff;
            }
            else if (DelayMs <= 0) { sig1 = C.Red; sig2 = C.SigOff; sig3 = C.SigOff; sig4 = C.SigOff; }
            else if (DelayMs < 240) { sig1 = C.Green; sig2 = C.Green; sig3 = C.Green; sig4 = C.Green; }
            else if (DelayMs < 450) { sig1 = C.Green; sig2 = C.Green; sig3 = C.Green; sig4 = C.SigOff; }
            else if (DelayMs < 900) { sig1 = C.Amber; sig2 = C.Amber; sig3 = C.SigOff; sig4 = C.SigOff; }
            else { sig1 = C.Red; sig2 = C.SigOff; sig3 = C.SigOff; sig4 = C.SigOff; }
            Raise("Sig1"); Raise("Sig2"); Raise("Sig3"); Raise("Sig4");
        }

        public void SetDelay(int ms)
        {
            tested = true;
            DelayMs = ms;
            if (ms <= 0) { DelayText = "超时"; DelayBrush = C.Red; }
            else { DelayText = ms + " ms"; DelayBrush = ms < 400 ? C.Green : (ms < 900 ? C.Amber : C.Red); }
            UpdateSignals();
        }
    }

    class GroupItem
    {
        public string Name { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string BadgeIcon { get; set; }
        public Brush BadgeBg { get; set; }
        public Brush BadgeBorder { get; set; }
        public Brush BadgeFg { get; set; }
        public string Now { get; set; }
        public Visibility TitleVisibility { get; set; }
        public ObservableCollection<LineItem> Items { get; private set; }
        public GroupItem() { Items = new ObservableCollection<LineItem>(); }
    }

    class ConnItem : Notify
    {
        public string Id { get; set; }
        public string Target { get; set; }
        public string RawHost { get; set; }
        public string Net { get; set; }
        public string Chain { get; set; }
        public Brush ChainBrush { get; set; }
        public Brush ChainBg { get; set; }
        public bool IsDirect { get; set; }
        public bool IsClaude { get; set; }
        public bool IsBlock { get; set; }
        public long DownBytes { get; set; }
        public long UpBytes { get; set; }
        public string Rule { get; set; }
        public string RuleText { get; set; }
        public string Search { get; set; }
        public string Proc { get; set; }
        public string ProcTip { get; set; }
        public DateTimeOffset Started { get; set; }
        public bool Shown { get; set; }
        string down = "", up = "", dur = "";
        public string Down { get { return down; } set { if (down != value) { down = value; Raise("Down"); } } }
        public string Up { get { return up; } set { if (up != value) { up = value; Raise("Up"); } } }
        public string Dur { get { return dur; } set { if (dur != value) { dur = value; Raise("Dur"); } } }
    }

    class RuleRow
    {
        public string No { get; set; }
        public string Cond { get; set; }
        public string Detail { get; set; }
        public string Action { get; set; }
        public Brush ActionBrush { get; set; }
        public Brush ActionBg { get; set; }
        public int Index { get; set; }      // 在 route.rules 里的下标；-1 = 兜底规则
        public string Kind { get; set; }    // proxy / direct / block / other
        public string Sig { get; set; }
        public bool Custom { get; set; }
        public Visibility CustomVis { get { return Custom ? Visibility.Visible : Visibility.Collapsed; } }
    }

    class LogLine
    {
        public string Time { get; set; }
        public string Level { get; set; }
        public string Text { get; set; }
        public Brush LevelBrush { get; set; }
        public Brush LevelBg { get; set; }
        public int Rank { get; set; }   // 0 调试/信息, 1 警告, 2 错误
    }

    class DailyUsageItem
    {
        public string DateLabel { get; set; }
        public double Gb { get; set; }
        public string GbText { get; set; }
        public bool IsToday { get; set; }
        public bool OverAllow { get; set; }
        public Visibility TodayVis { get { return IsToday ? Visibility.Visible : Visibility.Collapsed; } }
        public double BarWidth { get; set; }
        public Brush BarBrush { get; set; }
        public Brush LabelBrush { get; set; }
        public FontWeight LabelWeight { get { return IsToday ? FontWeights.SemiBold : FontWeights.Normal; } }
    }

    class TrafficSnapshot
    {
        public double UsedGb, TotalGb, LeftGb, Pct, TodayGb, YestGb, DaysLeft, DailyAvg, DailyAllow;
        public DateTime? ResetDate;
        public DateTimeOffset? StatsAsOf;
        public string Datacenter, Ips;
        public bool Suspended;
        public List<KeyValuePair<string, double>> Last7 = new List<KeyValuePair<string, double>>();
        public string TodayKey;
    }

    class MainUi
    {
        const string TestUrl = "https://www.gstatic.com/generate_204";
        const int Samples = 90;

        static readonly string[] SpeedUrls = { "https://cachefly.cachefly.net/100mb.test", "https://speed.cloudflare.com/__down?bytes=25000000" };
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public bool StartHidden, StartCore;
        System.Drawing.Icon iconOn, iconOff;
        HttpClient dlHttp;
        bool speedTesting, rulesBusy, cfgBusy, rulesDirty, coreOk, queryBusy;
        TextBox ruleInput;
        TextBlock ruleHint, ruleResult;
        Button btnRulesApply;
        ListBox ruleList;
        TextBlock ruleInfo, linesHint;
        Button btnRulesUpd;
        ToggleButton autoStart;

        readonly string dir, exe, shot, shotPage, cliMode, cliLight, cliDark, cliSub;
        readonly int cliFs;
        readonly bool demoChart;
        const string PrefKey = @"Software\SingBoxGui";

        string themeMode = "light";
        string lightThemeId = "pure-milk";
        string darkThemeId = "obsidian";
        int fontSizeLevel = 1; // 默认「舒适」
        bool syncGroups = true, autoPing = true, closeToTray = true, autoPingDone = false;
        string settingsSub = "appearance";
        string connTypeFilter = "all", connSortMode = "new";
        bool logPaused = false, healthBusy = false;

        int lastProxyCnt, lastDirectCnt;
        HttpClient kvHttp;
        bool trafficBusy;
        DateTime lastTrafficAt = DateTime.MinValue;
        TrafficSnapshot lastTraffic;
        readonly ObservableCollection<DailyUsageItem> trafficDays = new ObservableCollection<DailyUsageItem>();
        string cfgPath, logPath, apiBase, secret;
        string profAppTitle = "sing-box", profHeroTitle = "代理已连接", profHeroSub = "实时分流保护中 · 点击节点即时切换", profLocation = "远端节点";
        string profIsoLabel = "独立隔离口（可选）", profExtraLabel = "扩展端口（可选）";
        int proxyPort = 10800, isolatedPort = 0, extraDirectPort = 0, apiPort = 9090;
        TextBlock appBrandTitle, topoLocLabel, infoProxyPort, infoIsoLabel, infoIsoPort, infoExtraLabel, infoExtraPort, hcProxyTitle, hcClaudeTitle;
        Api api, apiSlow;
        HttpClient ipHttp;
        Window w;
        WF.NotifyIcon tray;
        WF.ContextMenuStrip menu;
        DispatcherTimer timer, toastTimer;
        bool exiting, trayHinted, polling, coreBusy, testing;
        string page = "home";

        // 0 未运行, 1 进程在但 API 不通, 2 正常
        int state = -1;
        string pending, pendingAction;
        DateTime pendingSince;
        string version = "";

        long prevDown, prevUp;
        bool havePrev;
        readonly Stopwatch clock = new Stopwatch();
        readonly double[] downs = new double[Samples];
        readonly double[] ups = new double[Samples];
        int tick, ipSeq;

        readonly ObservableCollection<GroupItem> groups = new ObservableCollection<GroupItem>();
        string groupSig;

        List<object> lastConns = new List<object>();
        readonly Dictionary<string, ConnItem> connMap = new Dictionary<string, ConnItem>();
        readonly ObservableCollection<ConnItem> connView = new ObservableCollection<ConnItem>();
        string connFilter = "";

        long logPos = -1;
        byte[] logRem = new byte[0];
        readonly List<LogLine> logAll = new List<LogLine>();
        ObservableCollection<LogLine> logView = new ObservableCollection<LogLine>();
        string logFilter = "";
        int logRank;
        static readonly Regex LogRx = new Regex(@"^(?:[+-]\d{4} )?\d{4}-\d\d-\d\d (\d\d:\d\d:\d\d) ([A-Z]+) (.*)$", RegexOptions.Compiled);
        static readonly Regex AnsiRx = new Regex(@"\x1b\[[0-9;]*m", RegexOptions.Compiled);

        // 控件
        Border root, toast, statusPill, barProxy, barDirect, trPctPill, trBarFill, trSrvPill;
        StackPanel ipBox;
        TextBlock heroTitle, heroSub, sideStatus, sideVersion, toastText, themeLabel, themeIcon, btnTestText;
        TextBlock orbPowerIcon, orbPowerState, orbPowerHint, topoLatency, topoLine, topoExitShort, homeQuotaText, btnHealthQuickText;
        TextBlock tDown, tDownSub, tUp, tUpSub, tConn, tConnSub, tProxyCnt, tDirectCnt, tIp, chartMax, connCount, linesEmpty;
        TextBlock infoVersion, infoDir, infoCfg, infoApi, connSearchHint, logSearchHint, lblCurLight, lblCurDark;
        TextBlock btnTrafficRefreshText, trStatusBadge, trPctText, trUsedText, trTotalText, trLeftText, trResetDate, trDailyAvg, trDailyAllow, trResetRemain;
        TextBlock trDcText, trIpText, trSrvState, trAsOfText, trTodayText, trYestText, trWeekTotal, trDailyEmpty;
        TextBlock port10800, port10801, port9090, port10810, hcCn, hcCnSub, hcProxy, hcProxySub, hcClaude, hcClaudeSub, hcDelay, hcDelaySub;
        ItemsControl trDailyList, lightThemeList, darkThemeList;
        System.Windows.Shapes.Ellipse sideDot, heroDot;
        readonly Dictionary<string, RadioButton> navs = new Dictionary<string, RadioButton>();
        readonly Dictionary<string, FrameworkElement> setPages = new Dictionary<string, FrameworkElement>();
        readonly Dictionary<string, RadioButton> setTabs = new Dictionary<string, RadioButton>();
        Button btnPower, btnRestart, btnMax, btnTest, btnTrafficRefresh, btnHealthQuick, btnHealthDiag;
        ToggleButton btnSyncGroups, prefSyncGroups, prefAutoPing, prefCloseTray, logPause;
        TextBox connSearchBox, logSearchBox;
        Canvas chartHost;
        ShapePath chartGrid, chartDown, chartDownFill, chartUp, chartUpFill;
        ListBox connList, logList;
        ToggleButton logAuto;
        TextBox toolOut;
        readonly Dictionary<string, FrameworkElement> pages = new Dictionary<string, FrameworkElement>();

        public MainUi(string dir, string exe, string shot, string shotPage, string cliMode, string cliLight, string cliDark, string cliSub, int cliFs, bool demoChart)
        {
            this.dir = dir; this.exe = exe; this.shot = shot; this.shotPage = shotPage;
            this.cliMode = cliMode; this.cliLight = cliLight; this.cliDark = cliDark;
            this.cliSub = cliSub; this.cliFs = cliFs; this.demoChart = demoChart;
        }

        T F<T>(string name) where T : class { return w.FindName(name) as T; }

        public void Start()
        {
            LoadConfig();
            api = new Api(apiBase, secret, 3);
            apiSlow = new Api(apiBase, secret, 12);
            var h = new HttpClientHandler();
            h.UseProxy = false;
            ipHttp = new HttpClient(h);
            ipHttp.Timeout = TimeSpan.FromSeconds(8);
            ipHttp.DefaultRequestHeaders.UserAgent.ParseAdd("curl/8.0");
            var h2 = new HttpClientHandler();
            h2.UseProxy = false;
            dlHttp = new HttpClient(h2);
            dlHttp.Timeout = TimeSpan.FromSeconds(30);
            dlHttp.DefaultRequestHeaders.UserAgent.ParseAdd("sing-box-gui/1.0");

            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
                w = (Window)XamlReader.Load(s);

            var h3 = new HttpClientHandler();
            h3.UseProxy = false;
            kvHttp = new HttpClient(h3);
            kvHttp.Timeout = TimeSpan.FromSeconds(22);
            kvHttp.DefaultRequestHeaders.UserAgent.ParseAdd("sing-box-gui/3.0");

            root = F<Border>("root"); toast = F<Border>("toast"); ipBox = F<StackPanel>("ipBox");
            statusPill = F<Border>("statusPill"); barProxy = F<Border>("barProxy"); barDirect = F<Border>("barDirect");
            trPctPill = F<Border>("trPctPill"); trBarFill = F<Border>("trBarFill"); trSrvPill = F<Border>("trSrvPill");
            heroTitle = F<TextBlock>("heroTitle"); heroSub = F<TextBlock>("heroSub");
            sideStatus = F<TextBlock>("sideStatus"); sideVersion = F<TextBlock>("sideVersion"); toastText = F<TextBlock>("toastText");
            themeLabel = F<TextBlock>("themeLabel"); themeIcon = F<TextBlock>("themeIcon"); btnTestText = F<TextBlock>("btnTestText");
            orbPowerIcon = F<TextBlock>("orbPowerIcon"); orbPowerState = F<TextBlock>("orbPowerState"); orbPowerHint = F<TextBlock>("orbPowerHint");
            topoLatency = F<TextBlock>("topoLatency"); topoLine = F<TextBlock>("topoLine"); topoExitShort = F<TextBlock>("topoExitShort");
            homeQuotaText = F<TextBlock>("homeQuotaText"); btnHealthQuickText = F<TextBlock>("btnHealthQuickText");
            tDown = F<TextBlock>("tDown"); tDownSub = F<TextBlock>("tDownSub"); tUp = F<TextBlock>("tUp"); tUpSub = F<TextBlock>("tUpSub");
            tConn = F<TextBlock>("tConn"); tConnSub = F<TextBlock>("tConnSub"); tProxyCnt = F<TextBlock>("tProxyCnt"); tDirectCnt = F<TextBlock>("tDirectCnt");
            tIp = F<TextBlock>("tIp"); chartMax = F<TextBlock>("chartMax"); connCount = F<TextBlock>("connCount"); linesEmpty = F<TextBlock>("linesEmpty");
            infoVersion = F<TextBlock>("infoVersion"); infoDir = F<TextBlock>("infoDir"); infoCfg = F<TextBlock>("infoCfg"); infoApi = F<TextBlock>("infoApi");
            connSearchHint = F<TextBlock>("connSearchHint"); logSearchHint = F<TextBlock>("logSearchHint");
            lblCurLight = F<TextBlock>("lblCurLight"); lblCurDark = F<TextBlock>("lblCurDark");
            btnTrafficRefresh = F<Button>("btnTrafficRefresh"); btnTrafficRefreshText = F<TextBlock>("btnTrafficRefreshText");
            btnHealthQuick = F<Button>("btnHealthQuick"); btnHealthDiag = F<Button>("btnHealthDiag");
            trStatusBadge = F<TextBlock>("trStatusBadge"); trPctText = F<TextBlock>("trPctText");
            trUsedText = F<TextBlock>("trUsedText"); trTotalText = F<TextBlock>("trTotalText");
            trLeftText = F<TextBlock>("trLeftText"); trResetDate = F<TextBlock>("trResetDate");
            trDailyAvg = F<TextBlock>("trDailyAvg"); trDailyAllow = F<TextBlock>("trDailyAllow"); trResetRemain = F<TextBlock>("trResetRemain");
            trDcText = F<TextBlock>("trDcText"); trIpText = F<TextBlock>("trIpText"); trSrvState = F<TextBlock>("trSrvState");
            trAsOfText = F<TextBlock>("trAsOfText"); trTodayText = F<TextBlock>("trTodayText"); trYestText = F<TextBlock>("trYestText");
            trWeekTotal = F<TextBlock>("trWeekTotal"); trDailyEmpty = F<TextBlock>("trDailyEmpty");
            port10800 = F<TextBlock>("port10800"); port10801 = F<TextBlock>("port10801"); port9090 = F<TextBlock>("port9090"); port10810 = F<TextBlock>("port10810");
            appBrandTitle = F<TextBlock>("appBrandTitle"); topoLocLabel = F<TextBlock>("topoLocLabel");
            infoProxyPort = F<TextBlock>("infoProxyPort"); infoIsoLabel = F<TextBlock>("infoIsoLabel"); infoIsoPort = F<TextBlock>("infoIsoPort");
            infoExtraLabel = F<TextBlock>("infoExtraLabel"); infoExtraPort = F<TextBlock>("infoExtraPort");
            hcProxyTitle = F<TextBlock>("hcProxyTitle"); hcClaudeTitle = F<TextBlock>("hcClaudeTitle");
            hcCn = F<TextBlock>("hcCn"); hcCnSub = F<TextBlock>("hcCnSub"); hcProxy = F<TextBlock>("hcProxy"); hcProxySub = F<TextBlock>("hcProxySub");
            hcClaude = F<TextBlock>("hcClaude"); hcClaudeSub = F<TextBlock>("hcClaudeSub"); hcDelay = F<TextBlock>("hcDelay"); hcDelaySub = F<TextBlock>("hcDelaySub");
            trDailyList = F<ItemsControl>("trDailyList"); if (trDailyList != null) trDailyList.ItemsSource = trafficDays;
            lightThemeList = F<ItemsControl>("lightThemeList"); darkThemeList = F<ItemsControl>("darkThemeList");
            btnSyncGroups = F<ToggleButton>("btnSyncGroups"); prefSyncGroups = F<ToggleButton>("prefSyncGroups");
            prefAutoPing = F<ToggleButton>("prefAutoPing"); prefCloseTray = F<ToggleButton>("prefCloseTray");
            logPause = F<ToggleButton>("logPause");
            connSearchBox = F<TextBox>("connSearch"); logSearchBox = F<TextBox>("logSearch");
            sideDot = F<System.Windows.Shapes.Ellipse>("sideDot"); heroDot = F<System.Windows.Shapes.Ellipse>("heroDot");
            btnPower = F<Button>("btnPower"); btnRestart = F<Button>("btnRestart"); btnMax = F<Button>("btnMax"); btnTest = F<Button>("btnTest");
            chartHost = F<Canvas>("chartHost");
            chartGrid = F<ShapePath>("chartGrid"); chartDown = F<ShapePath>("chartDown");
            chartDownFill = F<ShapePath>("chartDownFill"); chartUp = F<ShapePath>("chartUp"); chartUpFill = F<ShapePath>("chartUpFill");
            connList = F<ListBox>("connList"); logList = F<ListBox>("logList");
            logAuto = F<ToggleButton>("logAuto"); toolOut = F<TextBox>("toolOut");

            setPages["appearance"] = F<FrameworkElement>("setPageAppearance");
            setPages["general"] = F<FrameworkElement>("setPageGeneral");
            setPages["diag"] = F<FrameworkElement>("setPageDiag");
            setTabs["appearance"] = F<RadioButton>("subAppearance");
            setTabs["general"] = F<RadioButton>("subGeneral");
            setTabs["diag"] = F<RadioButton>("subDiag");

            LoadPrefs();
            if (!string.IsNullOrEmpty(cliMode)) themeMode = cliMode;
            if (!string.IsNullOrEmpty(cliLight)) lightThemeId = cliLight;
            if (!string.IsNullOrEmpty(cliDark)) darkThemeId = cliDark;
            if (cliFs >= 0 && cliFs <= 3) fontSizeLevel = cliFs;

            ApplyFontSize(fontSizeLevel, false);
            ApplyTheme(false);
            SyncPrefControls();
            if (shot == null) RestoreWindowBounds();
            w.SourceInitialized += delegate { Dwm.Apply(w, themeMode == "dark"); };
            w.PreviewKeyDown += OnGlobalKeyDown;
            if (demoChart) SeedDemoChart();
            ruleList = F<ListBox>("ruleList"); ruleInfo = F<TextBlock>("ruleInfo"); linesHint = F<TextBlock>("linesHint");
            btnRulesUpd = F<Button>("btnRulesUpd"); autoStart = F<ToggleButton>("autoStart");
            ruleInput = F<TextBox>("ruleInput"); ruleHint = F<TextBlock>("ruleHint"); btnRulesApply = F<Button>("btnRulesApply");
            ruleResult = F<TextBlock>("ruleResult");
            ruleInput.KeyDown += async delegate(object ks, System.Windows.Input.KeyEventArgs ke)
            {
                if (ke.Key == System.Windows.Input.Key.Enter) { try { await QueryRule(); } catch { } }
            };
            try { autoStart.IsChecked = AutoStartOn(); } catch { }
            foreach (string p in new[] { "Home", "Traffic", "Conns", "Rules", "Logs", "Tools" })
            {
                pages[p.ToLowerInvariant()] = F<FrameworkElement>("page" + p);
                navs[p.ToLowerInvariant()] = F<RadioButton>("nav" + p);
            }

            F<ItemsControl>("groupsList").ItemsSource = groups;
            connList.ItemsSource = connView;
            logList.ItemsSource = logView;

            infoDir.Text = dir;
            infoCfg.Text = cfgPath;
            infoApi.Text = apiBase.Replace("http://", "");
            w.Title = profAppTitle;
            if (appBrandTitle != null) appBrandTitle.Text = profAppTitle;
            if (topoLocLabel != null) topoLocLabel.Text = profLocation;
            if (infoProxyPort != null) infoProxyPort.Text = proxyPort > 0 ? ("127.0.0.1:" + proxyPort) : "未配置";
            if (infoIsoLabel != null) infoIsoLabel.Text = profIsoLabel;
            if (infoIsoPort != null) infoIsoPort.Text = isolatedPort > 0 ? ("127.0.0.1:" + isolatedPort) : "未配置";
            if (infoExtraLabel != null) infoExtraLabel.Text = profExtraLabel;
            if (infoExtraPort != null) infoExtraPort.Text = extraDirectPort > 0 ? ("127.0.0.1:" + extraDirectPort) : "未配置";
            if (hcProxyTitle != null) hcProxyTitle.Text = proxyPort > 0 ? ("② 主代理 " + proxyPort) : "② 主代理端口";
            if (hcClaudeTitle != null) hcClaudeTitle.Text = isolatedPort > 0 ? ("③ " + profIsoLabel.Replace("（可选）", "") + " " + isolatedPort) : "③ 独立隔离口（可选）";
            if (!File.Exists(Path.Combine(dir, "使用说明.md"))) F<Button>("btnDoc").Visibility = Visibility.Collapsed;

            BitmapImage logoBmp = LoadLogoBitmap();
            var logoImg = F<Image>("appLogoImg");
            if (logoImg != null && logoBmp != null) logoImg.Source = logoBmp;
            if (logoBmp != null)
            {
                try { w.Icon = logoBmp; } catch { }
            }
            else
            {
                string ico = Path.Combine(dir, "icons", "app.ico");
                if (File.Exists(ico))
                {
                    try { w.Icon = BitmapFrame.Create(new Uri(ico)); } catch { }
                }
            }

            w.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClick));
            w.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(OnText));
            w.Closing += OnClosing;
            w.StateChanged += delegate
            {
                bool max = w.WindowState == WindowState.Maximized;
                root.Margin = max ? new Thickness(7) : new Thickness(0);
                btnMax.Content = max ? "\uE923" : "\uE922";
            };
            chartHost.SizeChanged += delegate { DrawChart(); UpdateConnBars(); };
            w.SizeChanged += delegate { if (page == "traffic") RenderTraffic(); };
            connList.MouseDoubleClick += delegate { CloseSelectedConn(); };
            connList.MouseRightButtonUp += OnConnRightClick;
            logList.MouseDoubleClick += delegate
            {
                var l = logList.SelectedItem as LogLine;
                if (l != null) CopyText((l.Time + " " + l.Level + " " + l.Text).Trim(), "已复制该条日志");
            };

            toastTimer = new DispatcherTimer();
            toastTimer.Interval = TimeSpan.FromSeconds(3.5);
            toastTimer.Tick += delegate { toastTimer.Stop(); toast.Visibility = Visibility.Collapsed; };

            if (shot == null) InitTray();

            if (!File.Exists(Path.Combine(dir, "sing-box.exe")))
                Toast("没有在程序目录找到 sing-box.exe，请把本程序放到 sing-box 同目录");

            RenderState();
            if (!StartHidden || tray == null) w.Show();

            timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += OnTick;
            timer.Start();
            w.Dispatcher.BeginInvoke(new Action(delegate { OnTick(null, null); }));
            w.Dispatcher.BeginInvoke(new Action(async delegate { await Task.Delay(500); await RefreshTraffic(false); }));

            if (StartCore && shot == null)
            {
                // 开机自启：等一会儿再看，避免和别的启动项抢着拉起内核
                var ct = new DispatcherTimer();
                ct.Interval = TimeSpan.FromSeconds(20);
                ct.Tick += async delegate { ct.Stop(); if (state == 0 && !coreBusy) await Core("start"); };
                ct.Start();
            }

            if (shot != null)
            {
                ShowPage(shotPage);
                if (!string.IsNullOrEmpty(cliSub)) ShowSettingsSub(cliSub);
                // 自检用：--shot <png> <page> [rules|measure] 顺带跑一次对应功能再截图
                string[] argv = Environment.GetCommandLineArgs();
                string act = argv.Length > 4 ? argv[4] : "";
                if (act == "rules") w.Dispatcher.BeginInvoke(new Action(async delegate { await UpdateRuleSets(); }));
                if (act == "measure") w.Dispatcher.BeginInvoke(new Action(async delegate
                {
                    double m = await Task.Run(delegate { return MeasureDown(); });
                    linesHint.Text = "self-test: " + m.ToString("F1", CultureInfo.InvariantCulture) + " Mbps";
                }));
                if (act.StartsWith("q="))
                {
                    string q = act.Substring(2);
                    var qt = new DispatcherTimer();
                    qt.Interval = TimeSpan.FromSeconds(2.5);
                    qt.Tick += async delegate { qt.Stop(); ruleInput.Text = q; await QueryRule(); };
                    qt.Start();
                }
                var st = new DispatcherTimer();
                st.Interval = TimeSpan.FromSeconds(act == "" ? 6 : (act.StartsWith("q=") ? 9 : 16));
                st.Tick += delegate { st.Stop(); SaveShot(); Application.Current.Shutdown(); };
                st.Start();
            }
        }

        void LoadConfig()
        {
            cfgPath = Path.Combine(dir, "config.json");
            logPath = Path.Combine(dir, "sing-box.log");
            apiBase = "http://127.0.0.1:9090";
            secret = "";
            try
            {
                var js = new JavaScriptSerializer();
                js.MaxJsonLength = int.MaxValue;
                object o = js.DeserializeObject(File.ReadAllText(cfgPath, Encoding.UTF8));
                object ca = J.Get(J.Get(o, "experimental"), "clash_api");
                string ec = J.Str(ca, "external_controller");
                if (ec != "")
                {
                    if (ec.StartsWith(":")) ec = "127.0.0.1" + ec;
                    apiBase = "http://" + ec.Replace("0.0.0.0", "127.0.0.1");
                }
                secret = J.Str(ca, "secret");
                string lo = J.Str(J.Get(o, "log"), "output");
                if (lo != "") logPath = Path.IsPathRooted(lo) ? lo : Path.Combine(dir, lo);
            }
            catch { }
            if (secret == "")
            {
                try { secret = File.ReadAllText(Path.Combine(dir, ".clash-secret")).Trim(); } catch { }
            }
            try { apiPort = new Uri(apiBase).Port; } catch { apiPort = 9090; }
            DetectPortsAndProfile();
        }

        void DetectPortsAndProfile()
        {
            proxyPort = 0; isolatedPort = 0; extraDirectPort = 0;
            try
            {
                if (File.Exists(cfgPath))
                {
                    var js = new JavaScriptSerializer(); js.MaxJsonLength = int.MaxValue;
                    object o = js.DeserializeObject(File.ReadAllText(cfgPath, Encoding.UTF8));
                    foreach (object ib in J.Arr(o, "inbounds"))
                    {
                        string tp = J.Str(ib, "type").ToLowerInvariant();
                        if (tp != "mixed" && tp != "http" && tp != "socks") continue;
                        int lp = (int)J.Long(ib, "listen_port");
                        if (lp <= 0) continue;
                        string tag = J.Str(ib, "tag").ToLowerInvariant();
                        if (tag.Contains("claude") || tag.Contains("lock") || tag.Contains("iso"))
                        {
                            isolatedPort = lp;
                            if (tag.Contains("claude")) profIsoLabel = "Claude 隔离口";
                        }
                        else if (tag.Contains("direct") || tag.Contains("media"))
                        {
                            extraDirectPort = lp;
                        }
                        else if (proxyPort == 0)
                        {
                            proxyPort = lp;
                        }
                        else if (isolatedPort == 0)
                        {
                            isolatedPort = lp;
                        }
                    }
                }
            }
            catch { }
            if (proxyPort == 0) proxyPort = 10800;
            try
            {
                string pp = Path.Combine(dir, "gui-profile.json");
                if (File.Exists(pp))
                {
                    var js = new JavaScriptSerializer();
                    object pf = js.DeserializeObject(File.ReadAllText(pp, Encoding.UTF8));
                    string s;
                    s = J.Str(pf, "appTitle"); if (s != "") profAppTitle = s;
                    s = J.Str(pf, "heroTitle"); if (s != "") profHeroTitle = s;
                    s = J.Str(pf, "heroSubtitle"); if (s != "") profHeroSub = s;
                    s = J.Str(pf, "vpsLocation"); if (s != "") profLocation = s;
                    s = J.Str(pf, "isolatedLabel"); if (s != "") profIsoLabel = s;
                    s = J.Str(pf, "extraDirectLabel"); if (s != "") profExtraLabel = s;
                    long v;
                    v = J.Long(pf, "proxyPort"); if (v > 0) proxyPort = (int)v;
                    v = J.Long(pf, "isolatedPort"); if (v > 0) isolatedPort = (int)v;
                    v = J.Long(pf, "extraDirectPort"); if (v > 0) extraDirectPort = (int)v;
                }
            }
            catch { }
        }

        // ---------- 窗口 / 托盘 ----------
        void InitTray()
        {
            tray = new WF.NotifyIcon();
            iconOn = LoadIcon("app.ico");
            iconOff = File.Exists(Path.Combine(dir, "icons", "app-off.ico")) ? LoadIcon("app-off.ico") : iconOn;
            tray.Icon = iconOff;
            tray.Text = "sing-box";
            tray.Visible = true;
            tray.MouseClick += delegate(object s, WF.MouseEventArgs e) { if (e.Button == WF.MouseButtons.Left) ShowWindow(); };
            menu = new WF.ContextMenuStrip();
            menu.Opening += BuildTrayMenu;
            tray.ContextMenuStrip = menu;
        }

        BitmapImage LoadLogoBitmap()
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.png"))
                {
                    if (s != null)
                    {
                        var bi = new BitmapImage();
                        bi.BeginInit();
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.StreamSource = s;
                        bi.EndInit();
                        bi.Freeze();
                        return bi;
                    }
                }
            }
            catch { }
            try
            {
                string p = Path.Combine(dir, "icons", "app.png");
                if (File.Exists(p))
                {
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.UriSource = new Uri(p);
                    bi.EndInit();
                    bi.Freeze();
                    return bi;
                }
            }
            catch { }
            return null;
        }

        System.Drawing.Icon LoadIcon(string name)
        {
            try { return new System.Drawing.Icon(Path.Combine(dir, "icons", name), WF.SystemInformation.SmallIconSize); }
            catch
            {
                try { return System.Drawing.Icon.ExtractAssociatedIcon(exe); }
                catch { return System.Drawing.SystemIcons.Application; }
            }
        }

        void BuildTrayMenu(object sender, CancelEventArgs e)
        {
            menu.Items.Clear();
            string hdr = state == 2 ? ("运行中 · " + CurrentLine()) : "sing-box 未运行";
            if (lastTraffic != null)
                hdr += " · 今日 " + lastTraffic.TodayGb.ToString("F1", CultureInfo.InvariantCulture) + "G";
            var infoItem = new WF.ToolStripMenuItem(hdr);
            infoItem.Enabled = false;
            menu.Items.Add(infoItem);
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("显示主窗口", null, delegate { ShowWindow(); });
            menu.Items.Add(themeMode == "dark" ? "切换到浅色主题" : "切换到深色主题", null, delegate
            {
                w.Dispatcher.BeginInvoke(new Action(async delegate
                {
                    themeMode = themeMode == "dark" ? "light" : "dark";
                    ApplyTheme(true);
                    await RefreshGroups();
                }));
            });
            if (groups.Count > 0)
            {
                menu.Items.Add(new WF.ToolStripSeparator());
                var g0 = groups[0];
                foreach (var it in g0.Items)
                {
                    var item = it;
                    var mi = new WF.ToolStripMenuItem((syncGroups ? "同步切换 → " : "切换主组 → ") + item.Name);
                    mi.Checked = item.IsCurrent;
                    mi.Click += async delegate { await SwitchLine(item); };
                    menu.Items.Add(mi);
                }
            }
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("重启 sing-box 内核", null, async delegate { await Core("restart"); });
            menu.Items.Add("退出界面（不停止 sing-box）", null, delegate { Exit(); });
            e.Cancel = false;
        }

        public void ShowWindow()
        {
            w.Show();
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
        }

        void OnClosing(object sender, CancelEventArgs e)
        {
            SaveWindowBounds();
            if (exiting || tray == null) return;
            if (!closeToTray)
            {
                Exit();
                return;
            }
            e.Cancel = true;
            w.Hide();
            if (!trayHinted)
            {
                trayHinted = true;
                tray.ShowBalloonTip(3000, "sing-box 仍在托盘", "点托盘图标可重新打开；右键可切换线路或退出。", WF.ToolTipIcon.Info);
            }
        }

        void Exit()
        {
            exiting = true;
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            Application.Current.Shutdown();
        }

        public void Toast(string msg)
        {
            if (toast == null) return;
            toastText.Text = msg;
            toast.Visibility = Visibility.Visible;
            toastTimer.Stop();
            toastTimer.Start();
        }

        string ActiveThemeId() { return themeMode == "dark" ? darkThemeId : lightThemeId; }

        void CopyText(string text, string okToast)
        {
            try
            {
                Clipboard.SetText(text);
                Toast(okToast);
            }
            catch { Toast("复制失败"); }
        }

        void LoadPrefs()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(PrefKey))
                {
                    if (k == null) return;
                    string m = k.GetValue("ThemeMode") as string;
                    if (m == "light" || m == "dark") themeMode = m;
                    string lt = k.GetValue("LightTheme") as string;
                    if (!string.IsNullOrEmpty(lt) && Array.IndexOf(Themes.LightIds, lt) >= 0) lightThemeId = lt;
                    string dt = k.GetValue("DarkTheme") as string;
                    if (!string.IsNullOrEmpty(dt) && Array.IndexOf(Themes.DarkIds, dt) >= 0) darkThemeId = dt;
                    object fs = k.GetValue("FontSizeLevel");
                    if (fs != null) { int v; if (int.TryParse(Convert.ToString(fs), out v) && v >= 0 && v <= 3) fontSizeLevel = v; }
                    object sg = k.GetValue("SyncGroups"); if (sg != null) syncGroups = Convert.ToString(sg) != "0";
                    object ap = k.GetValue("AutoPing"); if (ap != null) autoPing = Convert.ToString(ap) != "0";
                    object ct = k.GetValue("CloseToTray"); if (ct != null) closeToTray = Convert.ToString(ct) != "0";
                }
            }
            catch { }
        }

        void SavePref(string name, object val)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(PrefKey)) k.SetValue(name, val);
            }
            catch { }
        }

        void RestoreWindowBounds()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(PrefKey))
                {
                    if (k == null) return;
                    double l = Convert.ToDouble(k.GetValue("WinLeft") ?? double.NaN, CultureInfo.InvariantCulture);
                    double t = Convert.ToDouble(k.GetValue("WinTop") ?? double.NaN, CultureInfo.InvariantCulture);
                    double ww = Convert.ToDouble(k.GetValue("WinWidth") ?? double.NaN, CultureInfo.InvariantCulture);
                    double wh = Convert.ToDouble(k.GetValue("WinHeight") ?? double.NaN, CultureInfo.InvariantCulture);
                    if (!double.IsNaN(ww) && ww >= w.MinWidth && ww <= SystemParameters.VirtualScreenWidth) w.Width = ww;
                    if (!double.IsNaN(wh) && wh >= w.MinHeight && wh <= SystemParameters.VirtualScreenHeight) w.Height = wh;
                    if (!double.IsNaN(l) && !double.IsNaN(t)
                        && l >= SystemParameters.VirtualScreenLeft - 50 && l < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 150
                        && t >= SystemParameters.VirtualScreenTop - 20 && t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
                    {
                        w.WindowStartupLocation = WindowStartupLocation.Manual;
                        w.Left = l; w.Top = t;
                    }
                }
            }
            catch { }
        }

        void SaveWindowBounds()
        {
            if (shot != null || w == null || w.WindowState != WindowState.Normal) return;
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(PrefKey))
                {
                    k.SetValue("WinLeft", w.Left.ToString("F0", CultureInfo.InvariantCulture));
                    k.SetValue("WinTop", w.Top.ToString("F0", CultureInfo.InvariantCulture));
                    k.SetValue("WinWidth", w.Width.ToString("F0", CultureInfo.InvariantCulture));
                    k.SetValue("WinHeight", w.Height.ToString("F0", CultureInfo.InvariantCulture));
                }
            }
            catch { }
        }

        void SyncPrefControls()
        {
            if (btnSyncGroups != null) btnSyncGroups.IsChecked = syncGroups;
            if (prefSyncGroups != null) prefSyncGroups.IsChecked = syncGroups;
            if (prefAutoPing != null) prefAutoPing.IsChecked = autoPing;
            if (prefCloseTray != null) prefCloseTray.IsChecked = closeToTray;
            var fsBtns = new[] { F<RadioButton>("fsStd"), F<RadioButton>("fsComf"), F<RadioButton>("fsLarge"), F<RadioButton>("fsXL") };
            for (int i = 0; i < fsBtns.Length; i++) if (fsBtns[i] != null) fsBtns[i].IsChecked = (i == fontSizeLevel);
        }

        void ApplyFontSize(int level, bool save)
        {
            fontSizeLevel = Math.Max(0, Math.Min(3, level));
            Themes.ApplyFontScale(w, fontSizeLevel);
            if (save) SavePref("FontSizeLevel", fontSizeLevel);
            SyncPrefControls();
            if (page == "traffic") w.Dispatcher.BeginInvoke(new Action(RenderTraffic), DispatcherPriority.Loaded);
        }

        void ApplyTheme(bool save)
        {
            string active = ActiveThemeId();
            Themes.Apply(w, active);
            if (themeLabel != null) themeLabel.Text = Themes.ShortLabel(active);
            if (themeIcon != null) themeIcon.Text = themeMode == "dark" ? "" : "";
            if (lblCurLight != null) lblCurLight.Text = "当前已选：" + Themes.FullName(lightThemeId);
            if (lblCurDark != null) lblCurDark.Text = "当前已选：" + Themes.FullName(darkThemeId);
            if (lightThemeList != null) lightThemeList.ItemsSource = Themes.BuildSwatches(false, lightThemeId);
            if (darkThemeList != null) darkThemeList.ItemsSource = Themes.BuildSwatches(true, darkThemeId);
            if (save)
            {
                SavePref("ThemeMode", themeMode);
                SavePref("LightTheme", lightThemeId);
                SavePref("DarkTheme", darkThemeId);
            }
            foreach (var g in groups)
            {
                bool isClaude = g.Name.IndexOf("claude", StringComparison.OrdinalIgnoreCase) >= 0;
                g.BadgeBg = isClaude ? C.PillClaudeBg : C.PillBlueBg;
                g.BadgeBorder = isClaude ? C.PillClaudeBorder : C.PillBlueBorder;
                g.BadgeFg = isClaude ? C.Claude : C.AccentSoft;
                foreach (var it in g.Items) it.RefreshStyle();
            }
            groupSig = null;
            connMap.Clear();
            connView.Clear();
            if (logAll.Count > 0)
            {
                foreach (var l in logAll) StyleLogLine(l);
                RebuildLogView();
            }
            if (page == "rules") LoadRules();
            if (page == "conns") ApplyConns();
            if (page == "home") DrawChart();
            RenderTraffic();
            RenderState();
        }

        void ShowSettingsSub(string sub)
        {
            if (!setPages.ContainsKey(sub)) return;
            settingsSub = sub;
            if (setTabs[sub].IsChecked != true) setTabs[sub].IsChecked = true;
            foreach (var kv in setPages) kv.Value.Visibility = kv.Key == sub ? Visibility.Visible : Visibility.Collapsed;
            if (sub == "general") RefreshPorts();
        }

        void OnGlobalKeyDown(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            if (ctrl)
            {
                if (e.Key == Key.D1) { ShowPage("home"); e.Handled = true; return; }
                if (e.Key == Key.D2) { ShowPage("traffic"); e.Handled = true; return; }
                if (e.Key == Key.D3) { ShowPage("conns"); e.Handled = true; return; }
                if (e.Key == Key.D4) { ShowPage("rules"); e.Handled = true; return; }
                if (e.Key == Key.D5) { ShowPage("logs"); e.Handled = true; return; }
                if (e.Key == Key.D6) { ShowPage("tools"); e.Handled = true; return; }
                if (e.Key == Key.F)
                {
                    if (page == "conns" && connSearchBox != null) { connSearchBox.Focus(); connSearchBox.SelectAll(); e.Handled = true; }
                    else if (page == "rules" && ruleInput != null) { ruleInput.Focus(); ruleInput.SelectAll(); e.Handled = true; }
                    else if (page == "logs" && logSearchBox != null) { logSearchBox.Focus(); logSearchBox.SelectAll(); e.Handled = true; }
                    return;
                }
            }
            if (e.Key == Key.F5)
            {
                e.Handled = true;
                if (page == "home") { var _ = TestDelays(); }
                else if (page == "traffic") { var _ = RefreshTraffic(true); }
                else if (page == "conns") ApplyConns();
                else if (page == "rules") LoadRules();
                else if (page == "logs") AppendLogs();
                else if (page == "tools") RefreshPorts();
            }
            else if (e.Key == Key.Escape)
            {
                if (page == "conns" && connSearchBox != null && connSearchBox.Text.Length > 0) { connSearchBox.Text = ""; e.Handled = true; }
                else if (page == "logs" && logSearchBox != null && logSearchBox.Text.Length > 0) { logSearchBox.Text = ""; e.Handled = true; }
                else if (page == "rules" && ruleInput != null && ruleInput.Text.Length > 0) { ruleInput.Text = ""; e.Handled = true; }
            }
        }

        void RefreshPorts()
        {
            try
            {
                var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                var set = new HashSet<int>(listeners.Select(ep => ep.Port));
                SetPortLabel(port10800, proxyPort > 0 && set.Contains(proxyPort), proxyPort > 0);
                if (isolatedPort > 0) SetPortLabel(port10801, set.Contains(isolatedPort), false);
                else if (port10801 != null) { port10801.Text = "○ 未配置"; port10801.Foreground = C.Dim; }
                SetPortLabel(port9090, apiPort > 0 && set.Contains(apiPort), true);
                if (extraDirectPort > 0) SetPortLabel(port10810, set.Contains(extraDirectPort), false);
                else if (port10810 != null) { port10810.Text = "○ 未配置"; port10810.Foreground = C.Dim; }
            }
            catch { }
        }

        void SetPortLabel(TextBlock tb, bool on, bool required)
        {
            if (tb == null) return;
            tb.Text = on ? "● 监听正常" : (required ? "○ 未监听" : "○ 未启用");
            tb.Foreground = on ? C.Green : (required ? C.Amber : C.Dim);
        }

        async Task RunHealthCheck()
        {
            if (healthBusy) return;
            healthBusy = true;
            ShowPage("tools");
            ShowSettingsSub("diag");
            if (btnHealthQuick != null) btnHealthQuick.IsEnabled = false;
            if (btnHealthDiag != null) btnHealthDiag.IsEnabled = false;
            if (btnHealthQuickText != null) btnHealthQuickText.Text = "体检中…";
            hcCn.Text = "检测中…"; hcCn.Foreground = C.Muted; hcCnSub.Text = "探测国内直连";
            hcProxy.Text = "检测中…"; hcProxy.Foreground = C.Muted; hcProxySub.Text = "经 " + proxyPort + " 查询出口";
            hcClaude.Text = isolatedPort > 0 ? "检测中…" : "未配置"; hcClaude.Foreground = C.Muted; hcClaudeSub.Text = isolatedPort > 0 ? ("经 " + isolatedPort + " 核验") : "可选隔离端口";
            hcDelay.Text = "检测中…"; hcDelay.Foreground = C.Muted; hcDelaySub.Text = "测试节点延迟";
            toolOut.Foreground = C.Muted;
            toolOut.Text = "正在执行全链路只读健康体检（极小探针，几乎不耗流量）…";

            try
            {
                int pMain = proxyPort > 0 ? proxyPort : 10800;
                var t1 = Task.Run(delegate { return ProbeHttp("https://www.baidu.com", null, true); });
                var t2 = Task.Run(delegate { return ProbeHttp("https://api-ipv4.ip.sb/ip", "http://127.0.0.1:" + pMain, false); });
                var t3 = isolatedPort > 0
                    ? Task.Run(delegate { return ProbeHttp("https://api-ipv4.ip.sb/ip", "http://127.0.0.1:" + isolatedPort, false); })
                    : Task.FromResult(new KeyValuePair<bool, string>(true, "未配置（已跳过）"));
                string curLine = CurrentLine();
                var t4 = curLine != "" && state == 2 ? TestOne(curLine) : Task.FromResult(new KeyValuePair<string, int>(curLine, -1));

                await Task.WhenAll(t1, t2, t3, t4);
                var r1 = t1.Result; var r2 = t2.Result; var r3 = t3.Result; var r4 = t4.Result;

                bool ok1 = r1.Key;
                hcCn.Text = ok1 ? "✓ 正常 (" + r1.Value + ")" : "✗ 异常";
                hcCn.Foreground = ok1 ? C.Green : C.Red;
                hcCnSub.Text = ok1 ? "国内直连可达" : r1.Value;

                bool ok2 = r2.Key;
                hcProxy.Text = ok2 ? "✓ " + r2.Value : "✗ 失败";
                hcProxy.Foreground = ok2 ? C.Green : C.Red;
                hcProxySub.Text = ok2 ? ("端口 " + pMain + " 出口正常") : r2.Value;

                bool ok3 = isolatedPort <= 0 || r3.Key;
                if (isolatedPort <= 0)
                {
                    hcClaude.Text = "— 未启用"; hcClaude.Foreground = C.Dim; hcClaudeSub.Text = "未配置独立隔离端口（可选）";
                }
                else
                {
                    hcClaude.Text = r3.Key ? "✓ " + r3.Value : "✗ 失败";
                    hcClaude.Foreground = r3.Key ? C.Green : C.Red;
                    hcClaudeSub.Text = r3.Key ? ("端口 " + isolatedPort + " 出口正常") : r3.Value;
                }

                bool ok4 = r4.Value > 0;
                hcDelay.Text = ok4 ? (r4.Value + " ms") : (state == 2 ? "超时" : "未运行");
                hcDelay.Foreground = ok4 ? (r4.Value < 400 ? C.Green : C.Amber) : C.Red;
                hcDelaySub.Text = (curLine == "" ? "无选中节点" : "当前 " + curLine);

                string wdNote = "未启用外部看门狗（可选）";
                string wdPath = Path.Combine(dir, "watchdog.log");
                if (File.Exists(wdPath))
                {
                    try
                    {
                        var wdLines = File.ReadAllLines(wdPath, Encoding.UTF8);
                        if (wdLines.Length > 0) wdNote = wdLines[wdLines.Length - 1];
                    }
                    catch { }
                }

                var sb = new StringBuilder();
                sb.AppendLine("═══ 全链路健康体检报告 (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ") ═══");
                sb.AppendLine("1. 国内直连 (baidu.com)        : " + (ok1 ? "通过 · " + r1.Value : "失败 · " + r1.Value));
                sb.AppendLine("2. 主代理端口 (127.0.0.1:" + pMain + ") : " + (ok2 ? "通过 · 出口 " + r2.Value : "失败 · " + r2.Value));
                sb.AppendLine("3. 独立隔离口                  : " + (isolatedPort <= 0 ? "未配置（可选，已跳过）" : ("127.0.0.1:" + isolatedPort + " · " + (r3.Key ? "通过 · 出口 " + r3.Value : "失败 · " + r3.Value))));
                sb.AppendLine("4. 当前节点延迟                : " + (curLine == "" ? "—" : curLine) + " · " + (ok4 ? r4.Value + " ms" : "超时/未运行"));
                sb.AppendLine("5. 当前分组选择                : " + (groups.Count > 0 ? string.Join(" | ", groups.Select(g => g.Name + " → " + g.Now)) : "—"));
                sb.AppendLine("6. 守护日志                    : " + wdNote);
                toolOut.Foreground = (ok1 && ok2 && ok3 && ok4) ? C.Green : C.Amber;
                toolOut.Text = sb.ToString();
                Toast((ok1 && ok2 && ok3 && ok4) ? "全链路健康体检全部通过" : "体检完成，部分项有异常，请查看详情");
            }
            catch (Exception ex)
            {
                toolOut.Foreground = C.Red;
                toolOut.Text = "体检异常: " + ex.Message;
            }
            finally
            {
                healthBusy = false;
                if (btnHealthQuick != null) btnHealthQuick.IsEnabled = true;
                if (btnHealthDiag != null) btnHealthDiag.IsEnabled = true;
                if (btnHealthQuickText != null) btnHealthQuickText.Text = "全链路健康体检";
            }
        }

        static KeyValuePair<bool, string> ProbeHttp(string url, string proxyUrl, bool headOnly)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = headOnly ? "HEAD" : "GET";
                req.Timeout = 7000;
                req.ReadWriteTimeout = 7000;
                req.UserAgent = "curl/8.0";
                req.Proxy = proxyUrl == null ? null : new WebProxy(proxyUrl);
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    sw.Stop();
                    if (headOnly) return new KeyValuePair<bool, string>(true, sw.ElapsedMilliseconds + " ms");
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string body = sr.ReadToEnd().Trim();
                        return new KeyValuePair<bool, string>(body.Length > 0 && body.Length <= 45, body + " (" + sw.ElapsedMilliseconds + "ms)");
                    }
                }
            }
            catch (Exception ex)
            {
                return new KeyValuePair<bool, string>(false, ex.Message);
            }
        }

        void OnConnRightClick(object sender, MouseButtonEventArgs e)
        {
            var dep = e.OriginalSource as DependencyObject;
            while (dep != null && !(dep is ListBoxItem)) dep = VisualTreeHelper.GetParent(dep);
            var lbi = dep as ListBoxItem;
            if (lbi == null) return;
            lbi.IsSelected = true;
            var it = lbi.DataContext as ConnItem;
            if (it == null) return;

            var m = new ContextMenu();
            var mCopyT = new MenuItem { Header = "复制目标地址：" + it.Target };
            mCopyT.Click += delegate { CopyText(it.Target, "已复制目标地址"); };
            m.Items.Add(mCopyT);

            if (!string.IsNullOrEmpty(it.Proc))
            {
                var mCopyP = new MenuItem { Header = "复制进程名：" + it.Proc };
                mCopyP.Click += delegate { CopyText(it.Proc, "已复制进程名 " + it.Proc); };
                m.Items.Add(mCopyP);
            }

            var mClose = new MenuItem { Header = "断开这条连接" };
            mClose.Click += delegate { CloseSelectedConn(); };
            m.Items.Add(mClose);

            m.Items.Add(new Separator());
            string host = it.RawHost;
            if (!string.IsNullOrEmpty(host))
            {
                foreach (string k in new[] { "direct", "proxy", "block" })
                {
                    string kind = k;
                    var mi = new MenuItem { Header = "加入分流：" + host + "  →  " + KindName(kind) };
                    mi.Click += async delegate
                    {
                        await EditConfig(delegate(object cfg) { return ConfigEdit.AddRule(cfg, host, kind); },
                            "已添加 " + host + " → " + KindName(kind) + "，重启后生效");
                    };
                    m.Items.Add(mi);
                }
            }
            if (!string.IsNullOrEmpty(it.Proc) && it.Proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                m.Items.Add(new Separator());
                foreach (string k in new[] { "direct", "proxy" })
                {
                    string kind = k;
                    var mi = new MenuItem { Header = "按进程分流：" + it.Proc + "  →  " + KindName(kind) };
                    mi.Click += async delegate
                    {
                        await EditConfig(delegate(object cfg) { return ConfigEdit.AddRule(cfg, it.Proc, kind); },
                            "已添加进程 " + it.Proc + " → " + KindName(kind) + "，重启后生效");
                    };
                    m.Items.Add(mi);
                }
            }
            m.IsOpen = true;
        }

        static double JDouble(object o, string k)
        {
            object v = J.Get(o, k);
            if (v == null) return 0;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return 0; }
        }

        async Task RefreshTraffic(bool showToast)
        {
            if (trafficBusy) return;
            trafficBusy = true;
            if (btnTrafficRefresh != null) btnTrafficRefresh.IsEnabled = false;
            if (btnTrafficRefreshText != null) btnTrafficRefreshText.Text = "查询中…";
            try
            {
                string credPath = Path.Combine(dir, "tools", ".kiwivm-cred.json");
                if (!File.Exists(credPath))
                {
                    if (homeQuotaText != null) { homeQuotaText.Text = "可选模块"; homeQuotaText.Foreground = C.Muted; }
                    if (trStatusBadge != null) trStatusBadge.Text = "KiwiVM API · 未配置（可选）";
                    if (trResetRemain != null) trResetRemain.Text = "未检测到 tools/.kiwivm-cred.json（仅 KiwiVM 面板 VPS 需配置，普通 VPS 或机场可忽略）";
                    if (trDailyEmpty != null) { trDailyEmpty.Text = "如需开启本页，请参考 tools/.kiwivm-cred.example.json 填写您自己的 VEID 与 API Key。"; trDailyEmpty.Visibility = Visibility.Visible; }
                    return;
                }
                var js = new JavaScriptSerializer();
                js.MaxJsonLength = int.MaxValue;
                object cred = js.DeserializeObject(File.ReadAllText(credPath, Encoding.UTF8));
                string veid = J.Str(cred, "veid");
                string apiKey = J.Str(cred, "api_key");
                if (veid == "" || apiKey == "") { if (homeQuotaText != null) homeQuotaText.Text = "凭据不完整"; return; }
                string qs = "?veid=" + Uri.EscapeDataString(veid) + "&api_key=" + Uri.EscapeDataString(apiKey);
                Task<string> liveTask = kvHttp.GetStringAsync("https://api.64clouds.com/v1/getLiveServiceInfo" + qs);
                Task<string> rawTask = kvHttp.GetStringAsync("https://api.64clouds.com/v1/getRawUsageStats" + qs);

                object live = js.DeserializeObject(await liveTask);
                if (J.Long(live, "error") != 0)
                {
                    string em = J.Str(live, "message");
                    if (showToast) Toast("流量查询失败: " + em);
                    if (trResetRemain != null) trResetRemain.Text = "KiwiVM API 报错: " + em;
                    return;
                }

                const double GB = 1073741824.0;
                var snap = new TrafficSnapshot();
                snap.UsedGb = JDouble(live, "data_counter") / GB;
                snap.TotalGb = JDouble(live, "plan_monthly_data") / GB;
                snap.LeftGb = Math.Max(0, snap.TotalGb - snap.UsedGb);
                snap.Pct = snap.TotalGb > 0 ? snap.UsedGb / snap.TotalGb * 100.0 : 0;
                snap.Datacenter = J.Str(live, "node_datacenter");
                snap.Ips = string.Join(", ", J.Arr(live, "ip_addresses").Select(x => Convert.ToString(x)));
                object susp = J.Get(live, "suspended");
                snap.Suspended = susp is bool && (bool)susp;

                double nextReset = JDouble(live, "data_next_reset");
                if (nextReset > 0)
                {
                    DateTime utc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(nextReset);
                    snap.ResetDate = utc.ToLocalTime();
                    snap.DaysLeft = (snap.ResetDate.Value - DateTime.Now).TotalDays;
                    double elapsed = 30.0 - snap.DaysLeft;
                    snap.DailyAvg = elapsed > 0.05 ? snap.UsedGb / elapsed : 0;
                    snap.DailyAllow = snap.DaysLeft > 0.05 ? snap.LeftGb / snap.DaysLeft : 0;
                }

                var bj = TimeSpan.FromHours(8);
                DateTimeOffset bjNow = DateTimeOffset.UtcNow.ToOffset(bj);
                snap.TodayKey = bjNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                string yestKey = bjNow.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

                try
                {
                    object raw = js.DeserializeObject(await rawTask);
                    var daily = new Dictionary<string, double>();
                    DateTimeOffset? maxTs = null;
                    foreach (object pt in J.Arr(raw, "data"))
                    {
                        long ts = J.Long(pt, "timestamp");
                        if (ts <= 0) continue;
                        DateTimeOffset t = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(ts).ToOffset(bj);
                        string dk = t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        double bytes = JDouble(pt, "network_in_bytes") + JDouble(pt, "network_out_bytes");
                        double cur;
                        daily.TryGetValue(dk, out cur);
                        daily[dk] = cur + bytes;
                        if (maxTs == null || t > maxTs.Value) maxTs = t;
                    }
                    snap.StatsAsOf = maxTs;
                    double tv, yv;
                    daily.TryGetValue(snap.TodayKey, out tv);
                    daily.TryGetValue(yestKey, out yv);
                    snap.TodayGb = tv / GB;
                    snap.YestGb = yv / GB;
                    for (int off = 6; off >= 0; off--)
                    {
                        DateTimeOffset d = bjNow.AddDays(-off);
                        string dk = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        double bv;
                        daily.TryGetValue(dk, out bv);
                        snap.Last7.Add(new KeyValuePair<string, double>(dk, bv / GB));
                    }
                }
                catch { }

                lastTraffic = snap;
                lastTrafficAt = DateTime.Now;
                RenderTraffic();
                RenderState();
                if (showToast) Toast("VPS 流量数据已刷新");
            }
            catch (Exception ex)
            {
                if (homeQuotaText != null && lastTraffic == null) homeQuotaText.Text = "查询失败";
                if (trResetRemain != null && lastTraffic == null) trResetRemain.Text = "API 请求失败: " + ex.Message;
                if (showToast) Toast("流量刷新失败: " + ex.Message);
            }
            finally
            {
                trafficBusy = false;
                if (btnTrafficRefresh != null) btnTrafficRefresh.IsEnabled = true;
                if (btnTrafficRefreshText != null) btnTrafficRefreshText.Text = "刷新流量";
            }
        }

        void RenderTraffic()
        {
            if (lastTraffic == null) return;
            var s = lastTraffic;
            bool warn = s.Pct >= 80 || (s.DailyAllow > 0 && s.TodayGb > s.DailyAllow);
            if (homeQuotaText != null)
            {
                homeQuotaText.Text = s.UsedGb.ToString("F0", CultureInfo.InvariantCulture) + " / " + s.TotalGb.ToString("F0", CultureInfo.InvariantCulture) + " GB";
                homeQuotaText.Foreground = s.Pct >= 85 ? C.Red : (warn ? C.Amber : C.AccentSoft);
            }

            if (trUsedText == null) return;
            trUsedText.Text = s.UsedGb.ToString("F2", CultureInfo.InvariantCulture) + " GB";
            trTotalText.Text = " / " + s.TotalGb.ToString("F0", CultureInfo.InvariantCulture) + " GB";
            trLeftText.Text = s.LeftGb.ToString("F2", CultureInfo.InvariantCulture) + " GB";
            trPctText.Text = s.Pct.ToString("F1", CultureInfo.InvariantCulture) + "%";

            Brush pctFg = s.Pct < 50 ? C.Green : (s.Pct < 80 ? C.Amber : C.Red);
            Brush pctBg = s.Pct < 50 ? C.PillGreenBg : (s.Pct < 80 ? C.PillAmberBg : C.PillRedBg);
            Brush pctBd = s.Pct < 50 ? C.PillGreenBorder : (s.Pct < 80 ? C.PillAmberBorder : C.PillRedBorder);
            trPctText.Foreground = pctFg;
            trLeftText.Foreground = pctFg;
            if (trPctPill != null) { trPctPill.Background = pctBg; trPctPill.BorderBrush = pctBd; }
            if (trBarFill != null)
            {
                trBarFill.Background = pctFg;
                var p = trBarFill.Parent as FrameworkElement;
                double wBar = p != null && p.ActualWidth > 20 ? p.ActualWidth : 560;
                trBarFill.Width = Math.Max(6, wBar * Math.Min(100.0, Math.Max(0.0, s.Pct)) / 100.0);
            }

            if (s.ResetDate.HasValue)
            {
                trResetDate.Text = s.ResetDate.Value.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
                trResetRemain.Text = "距离下次流量重置还有 " + Math.Max(0, s.DaysLeft).ToString("F1", CultureInfo.InvariantCulture) + " 天（" + s.ResetDate.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "）";
                trDailyAvg.Text = s.DailyAvg > 0 ? s.DailyAvg.ToString("F2", CultureInfo.InvariantCulture) + " GB/天" : "周期刚开始";
                trDailyAllow.Text = s.DailyAllow > 0 ? s.DailyAllow.ToString("F2", CultureInfo.InvariantCulture) + " GB/天" : "—";
                trDailyAllow.Foreground = s.DailyAllow > 5 ? C.Green : C.Amber;
            }
            else
            {
                trResetDate.Text = "—"; trResetRemain.Text = ""; trDailyAvg.Text = "—"; trDailyAllow.Text = "—";
            }

            trDcText.Text = "机房 · " + (string.IsNullOrEmpty(s.Datacenter) ? "—" : s.Datacenter);
            trIpText.Text = string.IsNullOrEmpty(s.Ips) ? "IP —" : s.Ips;
            trSrvState.Text = s.Suspended ? "已暂停" : "运行正常";
            trSrvState.Foreground = s.Suspended ? C.Red : C.Green;
            if (trSrvPill != null) trSrvPill.Background = s.Suspended ? C.PillRedBg : C.PillGreenBg;
            if (trStatusBadge != null) trStatusBadge.Text = "KiwiVM API · 更新于 " + lastTrafficAt.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

            if (s.StatsAsOf.HasValue)
            {
                bool over = s.DailyAllow > 0 && s.TodayGb > s.DailyAllow;
                trTodayText.Text = s.TodayGb.ToString("F2", CultureInfo.InvariantCulture) + " GB";
                trTodayText.Foreground = over ? C.Amber : C.Text;
                trYestText.Text = s.YestGb.ToString("F2", CultureInfo.InvariantCulture) + " GB";
                trAsOfText.Text = "截至 " + s.StatsAsOf.Value.ToString("HH:mm", CultureInfo.InvariantCulture);

                trafficDays.Clear();
                double maxG = 0.01, sum7 = 0;
                foreach (var kv in s.Last7) { maxG = Math.Max(maxG, kv.Value); sum7 += kv.Value; }
                if (trWeekTotal != null) trWeekTotal.Text = "7 天合计 " + sum7.ToString("F2", CultureInfo.InvariantCulture) + " GB";
                double trackW = trDailyList != null && trDailyList.ActualWidth > 260 ? trDailyList.ActualWidth - 224 : 830;
                foreach (var kv in s.Last7)
                {
                    bool isToday = kv.Key == s.TodayKey;
                    bool ov = isToday && over;
                    var item = new DailyUsageItem();
                    item.DateLabel = kv.Key.Length >= 10 ? kv.Key.Substring(5) : kv.Key;
                    item.Gb = kv.Value;
                    item.GbText = kv.Value.ToString("F2", CultureInfo.InvariantCulture) + " GB";
                    item.IsToday = isToday;
                    item.OverAllow = ov;
                    item.BarWidth = kv.Value <= 0 ? 4 : Math.Max(6, trackW * kv.Value / maxG);
                    item.BarBrush = ov ? C.Amber : (isToday ? C.Accent : C.AccentSoft);
                    item.LabelBrush = ov ? C.Amber : (isToday ? C.Text : C.Muted);
                    trafficDays.Add(item);
                }
                if (trDailyEmpty != null) trDailyEmpty.Visibility = Visibility.Collapsed;
            }
            else
            {
                trTodayText.Text = "暂不可用"; trYestText.Text = "—"; trAsOfText.Text = "";
                if (trDailyEmpty != null) { trDailyEmpty.Text = "明细接口暂时取不到，请稍后刷新"; trDailyEmpty.Visibility = Visibility.Visible; }
            }
        }

        void UpdateConnBars()
        {
            if (barProxy == null || barDirect == null) return;
            var pParent = barProxy.Parent as FrameworkElement;
            double totalW = pParent == null ? 0 : pParent.ActualWidth;
            if (totalW < 10) return;
            int tot = lastProxyCnt + lastDirectCnt;
            if (tot <= 0) { barProxy.Width = 0; barDirect.Width = 0; return; }
            barProxy.Width = Math.Max(lastProxyCnt > 0 ? 6 : 0, totalW * lastProxyCnt / tot);
            barDirect.Width = Math.Max(lastDirectCnt > 0 ? 6 : 0, totalW * lastDirectCnt / tot);
        }

        void SeedDemoChart()
        {
            double[] dSample = {
                18,24,32,48,74,108,132,124,102,84,72,88,122,164,198,218,195,160,136,118,
                104,112,146,188,236,274,258,216,174,142,118,108,126,162,208,242,226,184,148,120,
                102,94,114,148,192,232,256,230,186,150,124,106,98,118,154,198,238,264,234,190,
                152,126,110,122,158,202,240,228,186,148,120,104,96,116,150,192,228,248,218,176,
                142,118,104,96,112,138,166,184,174,186
            };
            double[] uSample = {
                6,8,10,14,20,28,34,32,26,22,18,22,30,42,50,56,48,38,32,28,
                24,26,34,46,58,68,62,50,40,34,28,26,30,38,50,60,54,44,36,30,
                26,24,28,36,46,56,62,54,44,36,30,26,24,28,36,46,58,64,56,44,
                36,30,26,28,36,48,58,54,44,36,30,26,24,28,36,46,54,60,52,42,
                34,28,24,22,26,32,38,42,40,43
            };
            for (int i = 0; i < Samples; i++)
            {
                downs[i] = dSample[i] * 1024.0;
                ups[i] = uSample[i] * 1024.0;
            }
        }

        void SaveShot()
        {
            try
            {
                root.UpdateLayout();
                UpdateConnBars();
                RenderTraffic();
                root.UpdateLayout();
                var rtb = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(root);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var fs = File.Create(shot)) enc.Save(fs);
            }
            catch { }
        }

        // ---------- 事件分发 ----------
        async void OnClick(object sender, RoutedEventArgs e)
        {
            var b = e.OriginalSource as ButtonBase;
            if (b == null) return;
            string tag = b.Tag as string;
            if (tag == null) return;
            try
            {
                if (tag.StartsWith("nav:")) { ShowPage(tag.Substring(4)); return; }
                if (tag.StartsWith("sub:")) { ShowSettingsSub(tag.Substring(4)); return; }
                if (tag.StartsWith("fs:"))
                {
                    int lv;
                    if (int.TryParse(tag.Substring(3), out lv)) { ApplyFontSize(lv, true); Toast("字体大小已更新"); }
                    return;
                }
                if (tag.StartsWith("conntype:")) { connTypeFilter = tag.Substring(9); ApplyConns(); return; }
                if (tag.StartsWith("connsort:")) { connSortMode = tag.Substring(9); ApplyConns(); return; }
                switch (tag)
                {
                    case "win:min": w.WindowState = WindowState.Minimized; break;
                    case "win:max": w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; break;
                    case "win:close": w.Close(); break;
                    case "ui:theme":
                        themeMode = themeMode == "dark" ? "light" : "dark";
                        ApplyTheme(true);
                        await RefreshGroups();
                        Toast("已切换到" + (themeMode == "dark" ? "深色" : "浅色") + "：" + Themes.FullName(ActiveThemeId()));
                        break;
                    case "theme:picklight":
                    {
                        var sw = b.DataContext as ThemeSwatchItem;
                        if (sw != null)
                        {
                            lightThemeId = sw.Id;
                            themeMode = "light";
                            ApplyTheme(true);
                            await RefreshGroups();
                            Toast("已选择浅色皮肤：" + sw.Name);
                        }
                        break;
                    }
                    case "theme:pickdark":
                    {
                        var sw = b.DataContext as ThemeSwatchItem;
                        if (sw != null)
                        {
                            darkThemeId = sw.Id;
                            themeMode = "dark";
                            ApplyTheme(true);
                            await RefreshGroups();
                            Toast("已选择深色皮肤：" + sw.Name);
                        }
                        break;
                    }
                    case "traffic:refresh": await RefreshTraffic(true); break;
                    case "ip:copy":
                        if (!string.IsNullOrEmpty(tIp.Text) && tIp.Text != "—" && tIp.Text != "检测中…" && tIp.Text != "检测失败")
                            CopyText(tIp.Text, "已复制公网 IP：" + tIp.Text);
                        break;
                    case "health:run": await RunHealthCheck(); break;
                    case "pref:sync":
                    case "pref:sync2":
                        syncGroups = ((ToggleButton)b).IsChecked == true;
                        SavePref("SyncGroups", syncGroups ? "1" : "0");
                        SyncPrefControls();
                        Toast(syncGroups ? "已开启双组联动切线" : "已改为两组独立切线");
                        break;
                    case "pref:autoping":
                        autoPing = ((ToggleButton)b).IsChecked == true;
                        SavePref("AutoPing", autoPing ? "1" : "0");
                        Toast(autoPing ? "已开启启动自动测延迟" : "已关闭启动自动测延迟");
                        break;
                    case "pref:closetray":
                        closeToTray = ((ToggleButton)b).IsChecked == true;
                        SavePref("CloseToTray", closeToTray ? "1" : "0");
                        Toast(closeToTray ? "关闭窗口将收起到托盘" : "关闭窗口将直接退出界面");
                        break;
                    case "port:refresh": RefreshPorts(); Toast("已刷新本机端口监听状态"); break;
                    case "port:copyps":
                        CopyText("$env:HTTP_PROXY='http://127.0.0.1:" + proxyPort + "'; $env:HTTPS_PROXY='http://127.0.0.1:" + proxyPort + "'", "已复制 PowerShell 代理命令 (端口 " + proxyPort + ")");
                        break;
                    case "log:pause":
                        logPaused = logPause != null && logPause.IsChecked == true;
                        if (!logPaused) AppendLogs();
                        break;
                    case "log:clear":
                        logAll.Clear();
                        logView.Clear();
                        Toast("已清空当前日志视图");
                        break;
                    case "core:toggle": await Core(state == 0 ? "start" : "stop"); break;
                    case "core:restart": await Core("restart"); break;
                    case "ip:refresh": RefreshIp(); break;
                    case "line": await SwitchLine(b.DataContext as LineItem); break;
                    case "lines:test": await TestDelays(); break;
                    case "line:test": await TestLine(b.DataContext as LineItem); break;
                    case "conns:close": CloseSelectedConn(); break;
                    case "conns:closeall":
                        if (state == 2) { await api.Delete("/connections"); Toast("已断开全部连接"); }
                        break;
                    case "log:all": logRank = 0; RebuildLogView(); break;
                    case "log:warn": logRank = 1; RebuildLogView(); break;
                    case "log:error": logRank = 2; RebuildLogView(); break;
                    case "tool:check": await CheckConfig(); break;
                    case "tool:edit": Process.Start("notepad.exe", "\"" + cfgPath + "\""); break;
                    case "tool:dir": Process.Start("explorer.exe", "\"" + dir + "\""); break;
                    case "tool:log": Process.Start("notepad.exe", "\"" + logPath + "\""); break;
                    case "rules:update": await UpdateRuleSets(); break;
                    case "rules:apply": await ApplyRules(); break;
                    case "rules:add": OpenAddMenu(b); break;
                    case "rules:query": await QueryRule(); break;
                    case "rule:edit": OpenRuleMenu(b); break;
                    case "tool:core": await CheckCoreUpdate(); break;
                    case "tool:autostart": ToggleAutoStart(); break;
                    case "tool:doc": Process.Start(Path.Combine(dir, "使用说明.md")); break;
                }
            }
            catch (Exception ex) { Toast("操作失败: " + ex.Message); }
        }

        void OnText(object sender, TextChangedEventArgs e)
        {
            var tb = e.OriginalSource as TextBox;
            if (tb == null) return;
            if (tb.Name == "connSearch") { connFilter = tb.Text.Trim(); if (connSearchHint != null) connSearchHint.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; ApplyConns(); }
            else if (tb.Name == "logSearch") { logFilter = tb.Text.Trim(); if (logSearchHint != null) logSearchHint.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; RebuildLogView(); }
            else if (tb.Name == "ruleInput") ruleHint.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ShowPage(string name)
        {
            if (!pages.ContainsKey(name)) return;
            page = name;
            if (navs[name].IsChecked != true) navs[name].IsChecked = true;
            foreach (var kv in pages) kv.Value.Visibility = kv.Key == name ? Visibility.Visible : Visibility.Collapsed;
            if (name == "conns") ApplyConns();
            if (name == "logs") AppendLogs();
            if (name == "rules") LoadRules();
            if (name == "tools" && settingsSub == "general") RefreshPorts();
            if (name == "traffic")
            {
                w.Dispatcher.BeginInvoke(new Action(delegate { RenderTraffic(); }), DispatcherPriority.Loaded);
                if (lastTraffic == null || (DateTime.Now - lastTrafficAt).TotalMinutes >= 5)
                    w.Dispatcher.BeginInvoke(new Action(async delegate { await RefreshTraffic(false); }));
            }
            if (name == "home") w.Dispatcher.BeginInvoke(new Action(DrawChart), DispatcherPriority.Loaded);
        }

        // ---------- 轮询 ----------
        async void OnTick(object sender, EventArgs e)
        {
            if (polling) return;
            polling = true;
            try { await Poll(); }
            catch { }
            finally { polling = false; }
        }

        async Task Poll()
        {
            tick++;
            object data = null;
            try { data = await api.Get("/connections"); } catch { }

            bool proc = false;
            try
            {
                var ps = Process.GetProcessesByName("sing-box");
                proc = ps.Length > 0;
                foreach (var p in ps) p.Dispose();
            }
            catch { }

            int ns = data != null ? 2 : (proc ? 1 : 0);
            bool cameUp = ns == 2 && state != 2;
            state = ns;

            if (pending != null)
            {
                double waited = (DateTime.Now - pendingSince).TotalSeconds;
                bool done = pendingAction == "stop" ? state == 0 : (state == 2 && (pendingAction != "restart" || waited > 4));
                if (done || waited > 25) pending = null;
            }

            if (state == 2)
            {
                long d = J.Long(data, "downloadTotal"), u = J.Long(data, "uploadTotal");
                double sec = clock.Elapsed.TotalSeconds;
                clock.Restart();
                double ds = 0, us = 0;
                if (havePrev && sec > 0.2 && d >= prevDown && u >= prevUp)
                {
                    ds = (d - prevDown) / sec;
                    us = (u - prevUp) / sec;
                }
                prevDown = d; prevUp = u; havePrev = true;
                if (!demoChart) Push(ds, us);

                lastConns = J.Arr(data, "connections");
                int pc = 0, dc = 0;
                foreach (object cn in lastConns)
                {
                    var chs = J.Arr(cn, "chains");
                    string fin = chs.Count > 0 ? Convert.ToString(chs[0]) : "";
                    if (fin == "direct") dc++; else pc++;
                }
                lastProxyCnt = pc; lastDirectCnt = dc;
                tDown.Text = Fmt.Speed(ds); tDownSub.Text = "累计 " + Fmt.Bytes(d);
                tUp.Text = Fmt.Speed(us); tUpSub.Text = "累计 " + Fmt.Bytes(u);
                tConn.Text = lastConns.Count.ToString();
                tConnSub.Text = Fmt.Bytes(J.Long(data, "memory"));
                if (tProxyCnt != null) tProxyCnt.Text = pc + " 条";
                if (tDirectCnt != null) tDirectCnt.Text = dc + " 条";
                UpdateConnBars();

                if (cameUp) await LoadVersion();
                if (version == "" && tick % 5 == 0) await LoadVersion();
                if (!speedTesting && (cameUp || tick % 3 == 0)) await RefreshGroups();
                if (cameUp) RefreshIp();
                if (autoPing && !autoPingDone && groups.Count > 0 && !testing)
                {
                    autoPingDone = true;
                    var _ = TestDelays();
                }
            }
            else
            {
                havePrev = false;
                Push(0, 0);
                lastConns = new List<object>();
                tDown.Text = "—"; tDownSub.Text = " ";
                tUp.Text = "—"; tUpSub.Text = " ";
                tConn.Text = "—"; tConnSub.Text = "—";
                lastProxyCnt = 0; lastDirectCnt = 0;
                if (tProxyCnt != null) tProxyCnt.Text = "0 条";
                if (tDirectCnt != null) tDirectCnt.Text = "0 条";
                UpdateConnBars();
                tIp.Text = "—";
                if (topoExitShort != null) topoExitShort.Text = "VPS";
                ipSeq++;
                if (groups.Count > 0) { groups.Clear(); groupSig = null; }
                linesEmpty.Visibility = Visibility.Visible;
            }

            if (page == "conns") ApplyConns();
            if (page == "logs" && !logPaused) AppendLogs();
            if (page == "home") DrawChart();
            RenderState();
        }

        async Task LoadVersion()
        {
            try
            {
                object v = await api.Get("/version");
                version = J.Str(v, "version").Replace("sing-box ", "");
                infoVersion.Text = "sing-box " + version;
                sideVersion.Text = "v" + version;
            }
            catch { }
        }

        string CurrentLine()
        {
            return groups.Count > 0 ? groups[0].Now : "";
        }

        void RenderState()
        {
            string title, sub, side, orbState, orbHint;
            Brush color, pillBg, pillBorder;
            string line = CurrentLine();
            if (pending != null)
            {
                title = pending; sub = "正在操作内核，请稍候…"; side = pending;
                orbState = pending.Replace("…", ""); orbHint = "请稍候";
                color = C.Amber; pillBg = C.PillAmberBg; pillBorder = C.PillAmberBorder;
            }
            else if (state == 2)
            {
                title = profHeroTitle;
                sub = profHeroSub;
                side = "TUN 全局接管中";
                orbState = "已连接"; orbHint = "点击断开";
                color = C.Green; pillBg = C.PillGreenBg; pillBorder = C.PillGreenBorder;
            }
            else if (state == 1)
            {
                title = "接口无响应";
                sub = "连不上 " + apiBase.Replace("http://", "") + "，可能正在启动";
                side = "接口无响应";
                orbState = "启动中"; orbHint = "点击停止";
                color = C.Amber; pillBg = C.PillAmberBg; pillBorder = C.PillAmberBorder;
            }
            else if (state == 0)
            {
                title = "代理未运行";
                sub = "点击上方电源核心启动 sing-box（需要管理员授权）";
                side = "未运行";
                orbState = "未连接"; orbHint = "点击启动";
                color = C.Muted; pillBg = C.PillDimBg; pillBorder = C.PillDimBorder;
            }
            else
            {
                title = "检测中…"; sub = "正在查询本机内核状态"; side = "检测中…";
                orbState = "检测中"; orbHint = "请稍候";
                color = C.Muted; pillBg = C.PillDimBg; pillBorder = C.PillDimBorder;
            }

            heroTitle.Text = title;
            heroSub.Text = sub;
            sideStatus.Text = side;
            sideStatus.Foreground = color;
            if (statusPill != null) { statusPill.Background = pillBg; statusPill.BorderBrush = pillBorder; }
            sideDot.Fill = color;
            heroDot.Fill = color;
            if (orbPowerIcon != null) orbPowerIcon.Foreground = color;
            if (orbPowerState != null) { orbPowerState.Text = orbState; orbPowerState.Foreground = state == 2 ? color : C.Text; }
            if (orbPowerHint != null) orbPowerHint.Text = orbHint;
            if (topoLine != null) topoLine.Text = state == 2 && line != "" ? line : "未连接";
            UpdateTopoLatency();
            Themes.ApplyOrbState(w, state, pending != null);

            bool running = state == 1 || state == 2;
            btnPower.IsEnabled = !coreBusy && state >= 0;
            btnRestart.IsEnabled = !coreBusy && running;
            if (tray != null)
            {
                var want = state == 2 ? iconOn : iconOff;
                if (!object.ReferenceEquals(tray.Icon, want)) tray.Icon = want;
                string tip = state == 2 ? ("sing-box · " + line) : ("sing-box · " + side);
                if (lastTraffic != null)
                    tip += "\n今日 " + lastTraffic.TodayGb.ToString("F1", CultureInfo.InvariantCulture) + "G / 本月 " + lastTraffic.Pct.ToString("F0", CultureInfo.InvariantCulture) + "%";
                tray.Text = tip.Length > 62 ? tip.Substring(0, 62) : tip;
            }
        }

        // ---------- 启动 / 停止 ----------
        async Task Core(string action)
        {
            if (coreBusy) return;
            coreBusy = true;
            if (action != "stop" && Process.GetProcessesByName("v2rayN").Length > 0)
                Toast("注意：v2rayN 正在运行，它的 TUN 会和 sing-box 抢路由");
            pendingAction = action;
            pending = action == "stop" ? "正在停止…" : (action == "restart" ? "正在重启…" : "正在启动…");
            pendingSince = DateTime.Now;
            RenderState();
            coreOk = true;
            try
            {
                var psi = new ProcessStartInfo(exe, "--ctl " + action);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                var p = Process.Start(psi);
                await Task.Run(delegate { p.WaitForExit(30000); });
            }
            catch (Win32Exception)
            {
                coreOk = false;
                pending = null;
                Toast("已取消：启动 / 停止需要管理员授权");
            }
            catch (Exception ex)
            {
                coreOk = false;
                pending = null;
                Toast("操作失败: " + ex.Message);
            }
            coreBusy = false;
            RenderState();
        }

        // ---------- 流量图 ----------
        void Push(double d, double u)
        {
            Array.Copy(downs, 1, downs, 0, Samples - 1);
            Array.Copy(ups, 1, ups, 0, Samples - 1);
            downs[Samples - 1] = d;
            ups[Samples - 1] = u;
        }

        void DrawChart()
        {
            double W = chartHost.ActualWidth, H = chartHost.ActualHeight;
            if (W < 20 || H < 20) return;
            double max = 64 * 1024;
            for (int i = 0; i < Samples; i++) max = Math.Max(max, Math.Max(downs[i], ups[i]));
            max *= 1.18;
            chartMax.Text = "峰值 " + Fmt.Speed(max);

            var grid = new StreamGeometry();
            using (var c = grid.Open())
            {
                for (int k = 1; k <= 3; k++)
                {
                    double y = Math.Round(H * k / 4) + 0.5;
                    c.BeginFigure(new Point(0, y), false, false);
                    c.LineTo(new Point(W, y), true, false);
                }
            }
            grid.Freeze();
            chartGrid.Data = grid;
            chartDownFill.Data = Curve(downs, W, H, max, true);
            chartDown.Data = Curve(downs, W, H, max, false);
            if (chartUpFill != null) chartUpFill.Data = Curve(ups, W, H, max, true);
            chartUp.Data = Curve(ups, W, H, max, false);
        }

        static Geometry Curve(double[] a, double W, double H, double max, bool fill)
        {
            double step = W / (Samples - 1);
            var pts = new Point[Samples];
            double padTop = 8, padBot = 2;
            double usable = Math.Max(4, H - padTop - padBot);
            for (int i = 0; i < Samples; i++)
            {
                double v = Math.Max(0, Math.Min(max, a[i]));
                pts[i] = new Point(i * step, H - padBot - (v / max) * usable);
            }
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                if (fill) { c.BeginFigure(new Point(0, H), true, true); c.LineTo(pts[0], false, false); }
                else { c.BeginFigure(pts[0], false, false); }
                for (int i = 0; i < Samples - 1; i++)
                {
                    Point p0 = i > 0 ? pts[i - 1] : pts[i];
                    Point p1 = pts[i];
                    Point p2 = pts[i + 1];
                    Point p3 = i + 2 < Samples ? pts[i + 2] : pts[i + 1];
                    double c1x = p1.X + (p2.X - p0.X) / 6.0;
                    double c1y = Math.Max(padTop, Math.Min(H - padBot, p1.Y + (p2.Y - p0.Y) / 6.0));
                    double c2x = p2.X - (p3.X - p1.X) / 6.0;
                    double c2y = Math.Max(padTop, Math.Min(H - padBot, p2.Y - (p3.Y - p1.Y) / 6.0));
                    c.BezierTo(new Point(c1x, c1y), new Point(c2x, c2y), p2, true, true);
                }
                if (fill) c.LineTo(new Point(W, H), false, false);
            }
            g.Freeze();
            return g;
        }

        void UpdateTopoLatency()
        {
            if (topoLatency == null) return;
            if (state != 2) { topoLatency.Text = "● 离线"; topoLatency.Foreground = C.Dim; return; }
            LineItem cur = groups.Count > 0 ? groups[0].Items.FirstOrDefault(x => x.IsCurrent) : null;
            if (cur != null && cur.DelayMs > 0) { topoLatency.Text = "● " + cur.DelayMs + " ms"; topoLatency.Foreground = cur.DelayBrush; }
            else { topoLatency.Text = "● 在线"; topoLatency.Foreground = C.Green; }
        }

        // ---------- 出口 IP ----------
        async void RefreshIp()
        {
            if (state != 2) return;
            int my = ++ipSeq;
            tIp.Text = "检测中…";
            ipBox.Visibility = Visibility.Visible;
            string ip = null;
            try
            {
                await Task.Delay(600);
                ip = (await ipHttp.GetStringAsync("https://api-ipv4.ip.sb/ip")).Trim();
            }
            catch { }
            if (my != ipSeq) return;
            if (string.IsNullOrEmpty(ip) || ip.Length > 45)
            {
                tIp.Text = "检测失败";
                if (topoExitShort != null) topoExitShort.Text = "VPS";
            }
            else
            {
                tIp.Text = ip;
                if (topoExitShort != null)
                {
                    string[] parts = ip.Split('.');
                    topoExitShort.Text = parts.Length == 4 ? parts[2] + "." + parts[3] : ip;
                }
            }
        }

        // ---------- 线路 ----------
        static string TypeLabel(string t)
        {
            if (t == "Direct") return "直连，不走代理";
            if (t == "Reject") return "拦截";
            return t;
        }

        async Task RefreshGroups()
        {
            object data;
            try { data = await api.Get("/proxies"); } catch { return; }
            var px = J.Get(data, "proxies") as Dictionary<string, object>;
            if (px == null) return;

            var sel = px.Where(kv => J.Str(kv.Value, "type") == "Selector").ToList();
            string sig = string.Join("|", sel.Select(kv => kv.Key + ":" + string.Join(",", J.Arr(kv.Value, "all").Select(x => Convert.ToString(x)))));
            if (sig != groupSig)
            {
                groups.Clear();
                foreach (var kv in sel)
                {
                    var g = new GroupItem();
                    g.Name = kv.Key;
                    bool isClaude = kv.Key.IndexOf("claude", StringComparison.OrdinalIgnoreCase) >= 0 || kv.Key.IndexOf("lock", StringComparison.OrdinalIgnoreCase) >= 0;
                    g.Title = isClaude ? ("独立保护通道 · " + kv.Key) : ("代理分组 · " + kv.Key);
                    g.Subtitle = isClaude ? (isolatedPort > 0 ? ("独立端口 " + isolatedPort + " 保护通道") : "独立锁定分组") : "默认代理出口分组";
                    g.BadgeIcon = isClaude ? "" : "";
                    g.BadgeBg = isClaude ? C.PillClaudeBg : C.PillBlueBg;
                    g.BadgeBorder = isClaude ? C.PillClaudeBorder : C.PillBlueBorder;
                    g.BadgeFg = isClaude ? C.Claude : C.AccentSoft;
                    g.TitleVisibility = sel.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                    foreach (object m in J.Arr(kv.Value, "all"))
                    {
                        string n = Convert.ToString(m);
                        var it = new LineItem();
                        it.Group = kv.Key;
                        it.Name = n;
                        it.IsClaudeGroup = isClaude;
                        object pv;
                        it.RawType = px.TryGetValue(n, out pv) ? J.Str(pv, "type") : "";
                        it.Type = TypeLabel(it.RawType);
                        string rl = it.RawType.ToLowerInvariant();
                        if (rl.Contains("vless") || n.IndexOf("REALITY", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            it.ProtoShort = "VL"; it.ProtoDetail = "VLESS / REALITY"; it.RoleHint = "TCP 隧道";
                        }
                        else if (rl.Contains("hysteria") || n.IndexOf("HY2", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            it.ProtoShort = "HY"; it.ProtoDetail = "Hysteria2 / QUIC"; it.RoleHint = "UDP 加速";
                        }
                        else if (rl.Contains("trojan"))
                        {
                            it.ProtoShort = "TJ"; it.ProtoDetail = "Trojan / TLS"; it.RoleHint = "TLS 隧道";
                        }
                        else if (rl.Contains("shadowsocks") || rl == "ss")
                        {
                            it.ProtoShort = "SS"; it.ProtoDetail = "Shadowsocks"; it.RoleHint = "轻量代理";
                        }
                        else if (rl.Contains("vmess"))
                        {
                            it.ProtoShort = "VM"; it.ProtoDetail = "VMess"; it.RoleHint = "通用节点";
                        }
                        else if (rl.Contains("tuic"))
                        {
                            it.ProtoShort = "TU"; it.ProtoDetail = "TUIC / QUIC"; it.RoleHint = "UDP 加速";
                        }
                        else if (rl.Contains("anytls"))
                        {
                            it.ProtoShort = "AT"; it.ProtoDetail = "AnyTLS"; it.RoleHint = "TLS 隧道";
                        }
                        else if (rl.Contains("wireguard"))
                        {
                            it.ProtoShort = "WG"; it.ProtoDetail = "WireGuard"; it.RoleHint = "内核隧道";
                        }
                        else if (rl.Contains("urltest"))
                        {
                            it.ProtoShort = "AU"; it.ProtoDetail = "URLTest 自动选优"; it.RoleHint = "自动测速";
                        }
                        else if (rl == "direct")
                        {
                            it.ProtoShort = "DR"; it.ProtoDetail = "直连出口"; it.RoleHint = "不走代理";
                        }
                        else
                        {
                            it.ProtoShort = it.RawType.Length >= 2 ? it.RawType.Substring(0, 2).ToUpperInvariant() : "ND";
                            it.ProtoDetail = it.Type; it.RoleHint = "";
                        }
                        it.RefreshStyle();
                        g.Items.Add(it);
                    }
                    groups.Add(g);
                }
                groupSig = sig;
                if (btnSyncGroups != null) btnSyncGroups.Visibility = groups.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            }
            foreach (var g in groups)
            {
                object gv;
                if (!px.TryGetValue(g.Name, out gv)) continue;
                g.Now = J.Str(gv, "now");
                foreach (var it in g.Items) it.IsCurrent = it.Name == g.Now;
            }
            linesEmpty.Visibility = groups.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        async Task SwitchLine(LineItem it)
        {
            if (it == null) return;
            if (state != 2) { Toast("sing-box 未运行"); return; }
            if (testing) { Toast("正在测速，请稍候"); return; }
            bool syncedAny = false;
            if (!it.IsCurrent)
            {
                if (!await SelectLine(it.Group, it.Name)) { Toast("切换失败"); return; }
            }
            if (syncGroups && groups.Count > 1)
            {
                foreach (var g in groups)
                {
                    if (g.Name == it.Group) continue;
                    if (g.Items.Any(x => x.Name == it.Name) && g.Now != it.Name)
                    {
                        if (await SelectLine(g.Name, it.Name)) syncedAny = true;
                    }
                }
            }
            else if (it.IsCurrent) return;
            await RefreshGroups();
            RenderState();
            Toast(syncedAny ? ("已同步切换全部代理组至 " + it.Name) : ("已切换到 " + it.Name));
            RefreshIp();
        }

        async Task<bool> SelectLine(string group, string name)
        {
            try
            {
                var js = new JavaScriptSerializer();
                string body = js.Serialize(new Dictionary<string, object> { { "name", name } });
                return await api.Put("/proxies/" + Uri.EscapeDataString(group), body);
            }
            catch { return false; }
        }

        // 「测延迟」：所有线路的延迟，走 Clash API，不切换线路、不耗流量
        async Task TestDelays()
        {
            if (testing) return;
            if (state != 2) { Toast("sing-box 未运行"); return; }
            testing = true;
            btnTest.IsEnabled = false;
            if (btnTestText != null) btnTestText.Text = "测试中…";
            try
            {
                var items = groups.SelectMany(g => g.Items).ToList();
                foreach (var it in items) { it.DelayText = "测试中"; it.DelayBrush = C.Dim; it.DelayMs = 0; }
                var names = items.Select(i => i.Name).Distinct().ToList();
                var results = await Task.WhenAll(names.Select(n => TestOne(n)));
                foreach (var r in results)
                    foreach (var it in items.Where(i => i.Name == r.Key)) it.SetDelay(r.Value);
                UpdateTopoLatency();
            }
            finally
            {
                testing = false;
                btnTest.IsEnabled = true;
                if (btnTestText != null) btnTestText.Text = "测延迟";
            }
        }

        // 单条线路测速：延迟 + 下载速度。下载速度只能临时切到这条线路实测，测完切回原线路。
        async Task TestLine(LineItem it)
        {
            if (it == null) return;
            if (testing) { Toast("正在测试，请稍候"); return; }
            if (state != 2) { Toast("sing-box 未运行"); return; }
            testing = true;
            btnTest.IsEnabled = false;
            bool switched = false;
            string orig = "";
            try
            {
                it.DelayText = "测试中"; it.DelayBrush = C.Dim; it.SpeedText = ""; it.DelayMs = 0;
                var r = await TestOne(it.Name);
                it.SetDelay(r.Value);
                if (it.DelayMs <= 0 || it.RawType == "Reject") return;

                var g = groups.FirstOrDefault(x => x.Name == it.Group);
                orig = g == null ? "" : g.Now;
                speedTesting = true;
                it.SpeedText = "测速中";
                if (it.Name != orig)
                {
                    linesHint.Text = "正在测 " + it.Name + " 的下载速度，会短暂切到它，测完自动切回…";
                    if (!await SelectLine(it.Group, it.Name)) { it.SpeedText = "测速失败"; return; }
                    switched = true;
                    await Task.Delay(300);
                }
                else linesHint.Text = "正在测 " + it.Name + " 的下载速度…";
                double mbps = await Task.Run(delegate { return MeasureDown(); });
                it.SpeedText = mbps > 0 ? mbps.ToString(mbps >= 100 ? "F0" : "F1", CultureInfo.InvariantCulture) + " Mbps" : "测速失败";
            }
            catch { it.SpeedText = "测速失败"; }
            finally
            {
                speedTesting = false;
                testing = false;
                btnTest.IsEnabled = true;
                linesHint.Text = "点击切换，立即生效";
            }
            if (switched && orig != "") await SelectLine(it.Group, orig);
            await RefreshGroups();
        }

        // 下载约 4 秒（最多 100 MB），返回 Mbps；每次新建连接，确保走的是刚选中的线路
        static double MeasureDown()
        {
            foreach (string url in SpeedUrls)
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Proxy = null;
                    req.KeepAlive = false;
                    req.UserAgent = "Mozilla/5.0";
                    req.Timeout = 8000;
                    req.ReadWriteTimeout = 5000;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var st = resp.GetResponseStream())
                    {
                        var buf = new byte[262144];
                        long total = 0;
                        var sw = Stopwatch.StartNew();
                        while (sw.ElapsedMilliseconds < 4000)
                        {
                            int n = st.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            total += n;
                        }
                        double sec = sw.Elapsed.TotalSeconds;
                        req.Abort();
                        if (total > 200000 && sec > 0.05) return total * 8 / 1e6 / sec;
                    }
                }
                catch { }
            }
            return 0;
        }

        async Task<KeyValuePair<string, int>> TestOne(string name)
        {
            try
            {
                object o = await apiSlow.Get("/proxies/" + Uri.EscapeDataString(name) + "/delay?timeout=5000&url=" + Uri.EscapeDataString(TestUrl));
                return new KeyValuePair<string, int>(name, (int)J.Long(o, "delay"));
            }
            catch { return new KeyValuePair<string, int>(name, -1); }
        }

        // ---------- 连接 ----------
        ConnItem MakeConn(object c, string id, Dictionary<string, int> snap)
        {
            object m = J.Get(c, "metadata");
            string host = J.Str(m, "host"), ip = J.Str(m, "destinationIP"), port = J.Str(m, "destinationPort");
            if (host == "") host = ip.Contains(":") ? "[" + ip + "]" : ip;
            var chains = J.Arr(c, "chains").Select(x => Convert.ToString(x)).ToList();
            string final = chains.Count > 0 ? chains[0] : "";
            chains.Reverse();

            var it = new ConnItem();
            it.Id = id;
            it.RawHost = host;
            it.Target = host + (port == "" ? "" : ":" + port);
            it.Net = J.Str(m, "network").ToUpperInvariant();
            it.Chain = string.Join(" → ", chains);
            it.IsDirect = final == "direct";
            it.IsBlock = final == "block";
            it.IsClaude = chains.Any(ch => ch.IndexOf("claude", StringComparison.OrdinalIgnoreCase) >= 0);
            if (it.IsDirect) { it.ChainBrush = C.Green; it.ChainBg = C.PillGreenBg; }
            else if (it.IsBlock) { it.ChainBrush = C.Red; it.ChainBg = C.PillRedBg; }
            else if (it.IsClaude) { it.ChainBrush = C.Claude; it.ChainBg = C.PillClaudeBg; }
            else { it.ChainBrush = C.AccentSoft; it.ChainBg = C.PillBlueBg; }
            string rule = J.Str(c, "rule");
            string payload = J.Str(c, "rulePayload");
            it.Rule = payload == "" ? rule : rule + " (" + payload + ")";
            it.RuleText = RuleLabel(rule);
            if (it.Net == "UDP") it.Target += "  (UDP)";
            var pi = ProcMap.Find(snap, m);
            it.Proc = pi == null ? "" : pi.Name;
            it.ProcTip = pi == null ? null : (pi.Desc == "" ? pi.Path : pi.Desc + "\n" + pi.Path);
            it.Search = it.Target + " " + it.Chain + " " + it.Rule + " " + it.RuleText + " " + it.Net + (pi == null ? "" : " " + pi.Name + " " + pi.Desc);
            DateTimeOffset st;
            it.Started = DateTimeOffset.TryParse(J.Str(c, "start"), CultureInfo.InvariantCulture, DateTimeStyles.None, out st) ? st : DateTimeOffset.Now;
            return it;
        }

        bool ConnTypeMatch(ConnItem it)
        {
            if (connTypeFilter == "direct") return it.IsDirect;
            if (connTypeFilter == "claude") return it.IsClaude;
            if (connTypeFilter == "proxy") return !it.IsDirect && !it.IsBlock;
            return true;
        }

        void ApplyConns()
        {
            var live = new HashSet<string>();
            var matched = new List<ConnItem>();
            var now = DateTimeOffset.Now;
            Dictionary<string, int> snap = null;
            foreach (object c in lastConns)
            {
                string id = J.Str(c, "id");
                if (id == "") continue;
                live.Add(id);
                ConnItem it;
                if (!connMap.TryGetValue(id, out it))
                {
                    if (snap == null) snap = ProcMap.Snapshot();
                    it = MakeConn(c, id, snap);
                    connMap[id] = it;
                }
                it.DownBytes = J.Long(c, "download");
                it.UpBytes = J.Long(c, "upload");
                it.Down = Fmt.Bytes(it.DownBytes);
                it.Up = Fmt.Bytes(it.UpBytes);
                it.Dur = Fmt.Dur(now - it.Started);
                if (ConnTypeMatch(it) && (connFilter.Length == 0 || it.Search.IndexOf(connFilter, StringComparison.OrdinalIgnoreCase) >= 0))
                    matched.Add(it);
            }
            foreach (string k in connMap.Keys.Where(k => !live.Contains(k)).ToList()) connMap.Remove(k);

            if (connSortMode == "down") matched = matched.OrderByDescending(x => x.DownBytes).ToList();
            else if (connSortMode == "up") matched = matched.OrderByDescending(x => x.UpBytes).ToList();
            else if (connSortMode == "dur") matched = matched.OrderBy(x => x.Started).ToList();
            else matched = matched.OrderByDescending(x => x.Started).ToList();

            var selId = connList.SelectedItem is ConnItem ? ((ConnItem)connList.SelectedItem).Id : null;
            connView.Clear();
            foreach (var it in matched) { it.Shown = true; connView.Add(it); }
            if (selId != null)
            {
                var found = matched.FirstOrDefault(x => x.Id == selId);
                if (found != null) connList.SelectedItem = found;
            }

            if (state != 2) connCount.Text = "sing-box 未运行";
            else if (connFilter.Length > 0 || connTypeFilter != "all") connCount.Text = "显示 " + connView.Count + " / 共 " + lastConns.Count + " 条";
            else connCount.Text = lastConns.Count + " 条 · 双击断开 · 右键操作";
        }

        async void CloseSelectedConn()
        {
            var it = connList.SelectedItem as ConnItem;
            if (it == null) { Toast("先在列表里选中一条连接"); return; }
            try { await api.Delete("/connections/" + Uri.EscapeDataString(it.Id)); Toast("已断开 " + it.Target); }
            catch { Toast("断开失败"); }
        }

        // ---------- 日志 ----------
        List<LogLine> ReadLog()
        {
            var res = new List<LogLine>();
            if (!File.Exists(logPath)) return res;
            byte[] buf;
            bool skipFirst = false;
            using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long len = fs.Length;
                if (logPos < 0 || len < logPos)
                {
                    logPos = Math.Max(0, len - 256 * 1024);
                    logRem = new byte[0];
                    skipFirst = logPos > 0;
                }
                if (len == logPos) return res;
                int n = (int)Math.Min(len - logPos, 4 * 1024 * 1024);
                buf = new byte[logRem.Length + n];
                Buffer.BlockCopy(logRem, 0, buf, 0, logRem.Length);
                fs.Seek(logPos, SeekOrigin.Begin);
                int read = 0;
                while (read < n)
                {
                    int r = fs.Read(buf, logRem.Length + read, n - read);
                    if (r <= 0) break;
                    read += r;
                }
                logPos += read;
                if (read < n) Array.Resize(ref buf, logRem.Length + read);
            }
            int last = Array.LastIndexOf(buf, (byte)'\n');
            if (last < 0) { logRem = buf; return res; }
            logRem = new byte[buf.Length - last - 1];
            Buffer.BlockCopy(buf, last + 1, logRem, 0, logRem.Length);
            string[] lines = Encoding.UTF8.GetString(buf, 0, last).Split('\n');
            for (int i = skipFirst ? 1 : 0; i < lines.Length; i++)
            {
                string s = AnsiRx.Replace(lines[i].TrimEnd('\r'), "");
                if (s.Length == 0) continue;
                res.Add(ParseLog(s));
            }
            return res;
        }

        static LogLine ParseLog(string s)
        {
            var l = new LogLine();
            var m = LogRx.Match(s);
            if (m.Success)
            {
                l.Time = m.Groups[1].Value;
                l.Level = m.Groups[2].Value;
                l.Text = m.Groups[3].Value;
            }
            else { l.Time = ""; l.Level = ""; l.Text = s; }
            StyleLogLine(l);
            return l;
        }

        static void StyleLogLine(LogLine l)
        {
            switch (l.Level)
            {
                case "WARN": l.Rank = 1; l.LevelBrush = C.Amber; l.LevelBg = C.PillAmberBg; break;
                case "ERROR": case "FATAL": case "PANIC": l.Rank = 2; l.LevelBrush = C.Red; l.LevelBg = C.PillRedBg; break;
                case "INFO": l.Rank = 0; l.LevelBrush = C.AccentSoft; l.LevelBg = C.PillBlueBg; break;
                default: l.Rank = 0; l.LevelBrush = C.Dim; l.LevelBg = C.PillDimBg; break;
            }
        }

        bool LogMatch(LogLine l)
        {
            if (l.Rank < logRank) return false;
            if (logFilter.Length == 0) return true;
            return l.Text.IndexOf(logFilter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void AppendLogs()
        {
            List<LogLine> fresh;
            try { fresh = ReadLog(); } catch { return; }
            if (fresh.Count == 0) return;
            logAll.AddRange(fresh);
            if (logAll.Count > 4000 || fresh.Count > 300)
            {
                if (logAll.Count > 3000) logAll.RemoveRange(0, logAll.Count - 3000);
                RebuildLogView();
                return;
            }
            foreach (var l in fresh) if (LogMatch(l)) logView.Add(l);
            ScrollLogs();
        }

        void RebuildLogView()
        {
            logView = new ObservableCollection<LogLine>(logAll.Where(LogMatch));
            logList.ItemsSource = logView;
            ScrollLogs();
        }

        void ScrollLogs()
        {
            if (logAuto.IsChecked == true && logView.Count > 0)
                logList.ScrollIntoView(logView[logView.Count - 1]);
        }

        // ---------- 工具 ----------
        async Task<KeyValuePair<int, string>> RunCheck(string fileName)
        {
            return await Task.Run(delegate
            {
                try
                {
                    var psi = new ProcessStartInfo(Path.Combine(dir, "sing-box.exe"), "check -c \"" + fileName + "\"");
                    psi.WorkingDirectory = dir;
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    psi.StandardOutputEncoding = Encoding.UTF8;
                    psi.StandardErrorEncoding = Encoding.UTF8;
                    using (var p = Process.Start(psi))
                    {
                        var errTask = p.StandardError.ReadToEndAsync();
                        string o = p.StandardOutput.ReadToEnd();
                        p.WaitForExit(20000);
                        return new KeyValuePair<int, string>(p.ExitCode, AnsiRx.Replace(o + errTask.Result, "").Trim());
                    }
                }
                catch (Exception ex) { return new KeyValuePair<int, string>(-1, "无法运行 sing-box check: " + ex.Message); }
            });
        }

        async Task CheckConfig()
        {
            toolOut.Foreground = C.Muted;
            toolOut.Text = "检查中…";
            var res = await RunCheck("config.json");
            if (res.Key == 0)
            {
                toolOut.Foreground = C.Green;
                toolOut.Text = "✓ 配置检查通过" + (res.Value == "" ? "" : "\r\n\r\n" + res.Value);
            }
            else
            {
                toolOut.Foreground = C.Red;
                toolOut.Text = "✗ 配置有问题\r\n\r\n" + res.Value;
            }
        }

        // 改 config.json 的统一入口：改 → 写到临时文件 → sing-box check 通过才替换，替换前备份
        async Task<bool> EditConfig(Func<object, string> edit, string okMsg)
        {
            if (cfgBusy) return false;
            cfgBusy = true;
            try
            {
                object cfg = ReadConfig();
                string err = edit(cfg);
                if (err != null) { Toast(err); LoadRules(); return false; }
                string tmpName = "config.gui-new.json";
                string tmp = Path.Combine(dir, tmpName);
                File.WriteAllText(tmp, JsonOut.Write(cfg), new UTF8Encoding(false));
                var res = await RunCheck(tmpName);
                if (res.Key != 0)
                {
                    try { File.Delete(tmp); } catch { }
                    Toast("改动没通过 sing-box 配置检查，已放弃，原配置未动");
                    return false;
                }
                File.Copy(cfgPath, cfgPath + ".gui-backup", true);
                File.Copy(tmp, cfgPath, true);
                File.Delete(tmp);
                rulesDirty = true;
                LoadRules();
                Toast(okMsg);
                return true;
            }
            finally { cfgBusy = false; }
        }

        static string KindName(string kind)
        {
            return kind == "direct" ? "直连" : (kind == "block" ? "拦截" : "代理");
        }

        // 规则在读取之后被别处改过的话，序号可能对不上，这里核对一下
        string GuardRow(object cfg, RuleRow row)
        {
            if (row.Index < 0) return null;
            var rules = J.Arr(J.Get(cfg, "route"), "rules");
            if (row.Index >= rules.Count || JsonOut.Write(rules[row.Index]) != row.Sig) return "配置已变化，列表已刷新，请再点一次";
            return null;
        }

        void OpenRuleMenu(ButtonBase b)
        {
            var row = b.DataContext as RuleRow;
            if (row == null || row.No == "!") return;
            var m = new ContextMenu();
            foreach (string k in new[] { "proxy", "direct", "block" })
            {
                if (row.Index < 0 && k == "block") continue;
                string kind = k;
                var mi = new MenuItem();
                mi.Header = KindName(kind);
                mi.IsChecked = row.Kind == kind;
                mi.Click += async delegate
                {
                    if (row.Kind == kind) return;
                    try
                    {
                        await EditConfig(delegate(object cfg) { return GuardRow(cfg, row) ?? ConfigEdit.SetRule(cfg, row.Index, kind); },
                            "「" + row.Cond + "」已改为" + KindName(kind) + "，重启后生效");
                    }
                    catch (Exception ex) { Toast("修改失败: " + ex.Message); }
                };
                m.Items.Add(mi);
            }
            if (row.Custom)
            {
                m.Items.Add(new Separator());
                var del = new MenuItem();
                del.Header = "删除这条规则";
                del.Click += async delegate
                {
                    try
                    {
                        await EditConfig(delegate(object cfg) { return GuardRow(cfg, row) ?? ConfigEdit.RemoveRule(cfg, row.Index); },
                            "已删除「" + row.Cond + "」，重启后生效");
                    }
                    catch (Exception ex) { Toast("删除失败: " + ex.Message); }
                };
                m.Items.Add(del);
            }
            m.PlacementTarget = b;
            m.Placement = PlacementMode.Bottom;
            m.IsOpen = true;
        }

        // ---------- 按程序查询 ----------
        static string RuleLabel(string rule)
        {
            string left = rule;
            int i = rule.IndexOf("=>");
            if (i >= 0) left = rule.Substring(0, i).Trim();
            if (left == "" || left == "final") return "其余所有流量";
            var m = Regex.Match(left, @"rule_set=\[?([^\]]+)\]?");
            if (m.Success)
                return string.Join("、", m.Groups[1].Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(RuleSetName));
            if (left.StartsWith("ip_is_private")) return "局域网 / 私有地址";
            return left;
        }

        // 名字（或文件说明、路径）里含关键字、且此刻有连接的程序 → 连接数
        Dictionary<string, int> AppNames(string keyword, Dictionary<string, int> snap)
        {
            string kw = keyword.Trim();
            if (kw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) kw = kw.Substring(0, kw.Length - 4);
            var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (kw.Length == 0) return names;

            // 中文名通常只出现在窗口标题里（抖音 → douyin.exe），所以窗口标题也算
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string title = p.MainWindowTitle;
                    if (!string.IsNullOrEmpty(title) && title.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                        names[p.ProcessName + ".exe"] = 0;
                }
                catch { }
                finally { p.Dispose(); }
            }
            names.Remove("SingBoxGUI.exe");

            foreach (object c in lastConns)
            {
                var pi = ProcMap.Find(snap, J.Get(c, "metadata"));
                if (pi == null || !(names.ContainsKey(pi.Name) || pi.Matches(kw))) continue;
                int n;
                names.TryGetValue(pi.Name, out n);
                names[pi.Name] = n + 1;
            }
            return names;
        }

        // 规则库名字的中文别名（输入“微软”也能找到 Microsoft 那条）
        static readonly Dictionary<string, string> RuleAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "微软", "microsoft" }, { "苹果", "apple" }, { "谷歌", "google" }, { "推特", "twitter" }, { "电报", "telegram" },
            { "奈飞", "netflix" }, { "网飞", "netflix" }, { "油管", "youtube" }, { "chatgpt", "openai" }, { "ins", "instagram" },
            { "声田", "spotify" }, { "蒸汽", "steam" }
        };
        // 规则库里没有同名规则的常见程序 → 用它的主域名去判断
        static readonly Dictionary<string, string> AppDomains = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "英雄联盟", "lol.qq.com" }, { "lol", "lol.qq.com" }, { "league of legends", "lol.qq.com" }, { "wegame", "wegame.com.cn" },
            { "无畏契约", "val.qq.com" }, { "valorant", "playvalorant.com" }, { "原神", "mihoyo.com" }, { "米哈游", "mihoyo.com" },
            { "epic", "epicgames.com" }, { "暴雪", "blizzard.com" }, { "战网", "battlenet.com.cn" }, { "twitch", "twitch.tv" },
            { "微信", "weixin.qq.com" }, { "wechat", "weixin.qq.com" }, { "qq", "qq.com" }, { "抖音", "douyin.com" }, { "douyin", "douyin.com" },
            { "tiktok", "tiktok.com" }, { "哔哩哔哩", "bilibili.com" }, { "b站", "bilibili.com" }, { "bilibili", "bilibili.com" },
            { "淘宝", "taobao.com" }, { "京东", "jd.com" }, { "微博", "weibo.com" }, { "知乎", "zhihu.com" }, { "百度", "baidu.com" },
            { "网易云", "music.163.com" }, { "网易云音乐", "music.163.com" }, { "reddit", "reddit.com" }, { "whatsapp", "whatsapp.com" },
            { "claude", "claude.ai" }, { "gemini", "gemini.google.com" }, { "onedrive", "onedrive.live.com" }, { "office", "office.com" },
            { "icloud", "icloud.com" }, { "豆包", "doubao.com" }, { "钉钉", "dingtalk.com" }, { "飞书", "feishu.cn" }
        };

        // 输入的是名字（不是域名 / IP）时：先查规则库，再查常见程序的主域名，最后看正在运行的程序
        async Task QueryApp(string input)
        {
            if (queryBusy) return;
            queryBusy = true;
            ruleResult.Visibility = Visibility.Visible;
            ruleResult.Foreground = C.Muted;
            ruleResult.Text = "查询中…";
            try
            {
                string kw = input.Trim();
                if (kw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) kw = kw.Substring(0, kw.Length - 4);
                var lines = new List<string>();
                Brush color = C.Text;
                RuleRow hitRow = null;

                // 1) 规则库里有没有叫这个名字的规则
                LoadRules();
                var rows = ruleList.ItemsSource as List<RuleRow> ?? new List<RuleRow>();
                string alias;
                if (!RuleAliases.TryGetValue(kw, out alias)) alias = kw;
                if (kw.Length >= 2)
                {
                    hitRow = rows.FirstOrDefault(r => r.Index >= 0 && r.Detail != null && r.Detail.StartsWith("rule_set")
                        && (r.Cond.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0
                            || r.Detail.IndexOf("-" + alias, StringComparison.OrdinalIgnoreCase) >= 0));
                }
                if (hitRow != null)
                {
                    lines.Add("规则库里有「" + hitRow.Cond + "」：第 " + hitRow.No + " 条  →  " + hitRow.Action);
                    color = hitRow.ActionBrush;
                }
                else
                {
                    // 2) 常见程序：按它的主域名判断
                    string domain;
                    if (AppDomains.TryGetValue(kw, out domain))
                    {
                        var ips = new List<string>();
                        try { ips.AddRange((await Dns.GetHostAddressesAsync(domain)).Take(2).Select(a => a.ToString())); } catch { }
                        object cfg = ReadConfig();
                        int idx = await Task.Run(delegate { return FindRule(cfg, domain, ips); });
                        hitRow = rows.FirstOrDefault(r => r.Index == idx);
                        if (hitRow != null)
                        {
                            lines.Add("按它的主域名 " + domain + " 判断：" + hitRow.Action + "，命中第 " + hitRow.No + " 条「" + hitRow.Cond + "」");
                            color = hitRow.ActionBrush;
                        }
                    }
                }
                if (hitRow != null)
                {
                    ruleList.SelectedItem = hitRow;
                    ruleList.ScrollIntoView(hitRow);
                }

                // 3) 正在运行的同名程序此刻的真实连接
                if (state == 2)
                {
                    var snap = ProcMap.Snapshot();
                    var names = AppNames(kw, snap);
                    if (names.Count > 0)
                    {
                        var outTypes = new Dictionary<string, string>();
                        foreach (object ob in J.Arr(ReadConfig(), "outbounds")) outTypes[J.Str(ob, "tag")] = J.Str(ob, "type");
                        var kinds = new Dictionary<string, Dictionary<string, int>>();
                        int total = 0;
                        foreach (object c in lastConns)
                        {
                            var pi = ProcMap.Find(snap, J.Get(c, "metadata"));
                            if (pi == null || !names.ContainsKey(pi.Name)) continue;
                            total++;
                            var chains = J.Arr(c, "chains");
                            string t;
                            if (chains.Count == 0 || !outTypes.TryGetValue(Convert.ToString(chains[0]), out t)) t = "";
                            string kind = t == "direct" ? "直连" : (t == "block" ? "拦截" : "代理");
                            Dictionary<string, int> byRule;
                            if (!kinds.TryGetValue(kind, out byRule)) { byRule = new Dictionary<string, int>(); kinds[kind] = byRule; }
                            string label = RuleLabel(J.Str(c, "rule"));
                            int n;
                            byRule.TryGetValue(label, out n);
                            byRule[label] = n + 1;
                        }
                        var ordered = names.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();
                        string who = ordered[0] + (ordered.Count > 1 ? " 等 " + ordered.Count + " 个程序" : "");
                        if (total == 0) lines.Add("正在运行：" + who + "，此刻没有连接");
                        else
                        {
                            var parts = new List<string>();
                            foreach (var k in kinds.OrderByDescending(kv => kv.Value.Values.Sum()))
                            {
                                var top = k.Value.OrderByDescending(kv => kv.Value).ToList();
                                parts.Add(k.Key + " " + k.Value.Values.Sum() + " 条（"
                                    + string.Join("、", top.Take(3).Select(kv => kv.Key + " ×" + kv.Value)) + (top.Count > 3 ? " 等" : "") + "）");
                            }
                            lines.Add("正在运行：" + who + "，此刻 " + total + " 条连接：" + string.Join("；", parts));
                        }
                    }
                }

                if (lines.Count == 0)
                {
                    ruleResult.Foreground = C.Muted;
                    ruleResult.Text = "规则库里没有叫「" + input.Trim() + "」的规则，也没找到正在联网的同名程序。可以输入它的网址来查；"
                        + "或者先打开这个程序再查；想直接指定去向，输入进程名（如 steam.exe）后点「添加规则」。";
                    return;
                }
                ruleResult.Foreground = color;
                ruleResult.Text = string.Join("\n", lines);
            }
            catch (Exception ex)
            {
                ruleResult.Foreground = C.Red;
                ruleResult.Text = "查询失败: " + ex.Message;
            }
            finally { queryBusy = false; }
        }

        void OpenAddMenu(ButtonBase b)
        {
            string input = ruleInput.Text.Trim();
            if (input.Length == 0) { Toast("先输入域名、IP 或程序名"); ruleInput.Focus(); return; }

            // 每个目标：传给 AddRule 的文本 + 显示用的名字
            var targets = new List<KeyValuePair<string, string>>();
            string key, value;
            if (ConfigEdit.Parse(input, out key, out value) == null) targets.Add(new KeyValuePair<string, string>(input, value));
            else
            {
                foreach (var kv in AppNames(input, ProcMap.Snapshot()).OrderByDescending(x => x.Value).Take(3))
                    targets.Add(new KeyValuePair<string, string>(kv.Key, kv.Key));
            }
            if (targets.Count == 0)
            {
                Toast("没认出来：请输入域名、IP，或正在联网的程序名（如 steam），也可以写完整进程名 steam.exe");
                ruleInput.Focus();
                return;
            }

            var m = new ContextMenu();
            foreach (var t in targets)
            {
                if (m.Items.Count > 0) m.Items.Add(new Separator());
                foreach (string k in new[] { "proxy", "direct", "block" })
                {
                    string kind = k, arg = t.Key, label = t.Value;
                    var mi = new MenuItem();
                    mi.Header = label + "  →  " + KindName(kind);
                    mi.Click += async delegate
                    {
                        try
                        {
                            bool ok = await EditConfig(delegate(object cfg) { return ConfigEdit.AddRule(cfg, arg, kind); },
                                "已添加 " + label + " → " + KindName(kind) + "，重启后生效");
                            if (ok) ruleInput.Text = "";
                        }
                        catch (Exception ex) { Toast("添加失败: " + ex.Message); }
                    };
                    m.Items.Add(mi);
                }
            }
            m.PlacementTarget = b;
            m.Placement = PlacementMode.Bottom;
            m.IsOpen = true;
        }

        // ---------- 查询：某个域名 / IP 会命中哪条规则 ----------
        bool MatchSet(string relPath, string format, string value)
        {
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(dir, "sing-box.exe"),
                    "rule-set match -f " + format + " \"" + relPath + "\" \"" + value + "\"");
                psi.WorkingDirectory = dir;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (var p = Process.Start(psi))
                {
                    var errTask = p.StandardError.ReadToEndAsync();
                    string o = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(8000);
                    return (o + errTask.Result).Contains("match rules");
                }
            }
            catch { return false; }
        }

        static bool IsPrivateIp(string s)
        {
            IPAddress ip;
            if (!IPAddress.TryParse(s, out ip)) return false;
            if (IPAddress.IsLoopback(ip)) return true;
            byte[] b = ip.GetAddressBytes();
            if (b.Length == 4)
                return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)
                    || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
            return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (b[0] & 0xFE) == 0xFC;
        }

        static bool InCidr(string ipText, string cidr)
        {
            IPAddress ip, net;
            string[] parts = cidr.Split('/');
            if (!IPAddress.TryParse(ipText, out ip) || !IPAddress.TryParse(parts[0], out net)) return false;
            byte[] a = ip.GetAddressBytes(), n = net.GetAddressBytes();
            if (a.Length != n.Length) return false;
            int bits = a.Length * 8;
            if (parts.Length > 1 && !int.TryParse(parts[1], out bits)) return false;
            for (int i = 0; i < a.Length && bits > 0; i++, bits -= 8)
            {
                int mask = bits >= 8 ? 0xFF : (0xFF << (8 - bits)) & 0xFF;
                if ((a[i] & mask) != (n[i] & mask)) return false;
            }
            return true;
        }

        // 按配置里的顺序逐条判断，返回命中规则在 route.rules 里的下标；都不中返回 -1（兜底）
        int FindRule(object cfg, string domain, List<string> ips)
        {
            object route = J.Get(cfg, "route");
            var sets = new Dictionary<string, string[]>();
            foreach (object rs in J.Arr(route, "rule_set"))
            {
                string p = J.Str(rs, "initial_path");
                if (p == "") p = J.Str(rs, "path");
                string f = J.Str(rs, "format");
                if (f == "") f = p.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? "source" : "binary";
                if (p != "") sets[J.Str(rs, "tag")] = new[] { p, f };
            }
            var cache = new Dictionary<string, bool>();
            Func<string, bool> setHit = delegate(string tag)
            {
                bool hit;
                if (cache.TryGetValue(tag, out hit)) return hit;
                string[] info;
                hit = false;
                if (sets.TryGetValue(tag, out info))
                {
                    var probe = new List<string>();
                    if (domain != null && !tag.StartsWith("geoip")) probe.Add(domain);
                    if (!tag.StartsWith("geosite")) probe.AddRange(ips);
                    hit = probe.Any(v => MatchSet(info[0], info[1], v));
                }
                cache[tag] = hit;
                return hit;
            };

            var rules = J.Arr(route, "rules");
            for (int i = 0; i < rules.Count; i++)
            {
                var d = rules[i] as Dictionary<string, object>;
                if (d == null) continue;
                string action = J.Str(d, "action");
                if (action == "sniff" || action == "hijack-dns" || action == "resolve") continue;
                bool any = false, all = true;
                foreach (var kv in d)
                {
                    if (kv.Key == "action" || kv.Key == "outbound") continue;
                    any = true;
                    var vals = ValList(kv.Value);
                    bool m;
                    switch (kv.Key)
                    {
                        case "rule_set": m = vals.Any(setHit); break;
                        case "ip_is_private": m = ips.Any(IsPrivateIp); break;
                        case "domain": m = domain != null && vals.Contains(domain); break;
                        case "domain_suffix":
                            m = domain != null && vals.Any(v => domain == v.TrimStart('.') || domain.EndsWith("." + v.TrimStart('.')));
                            break;
                        case "domain_keyword": m = domain != null && vals.Any(v => domain.Contains(v)); break;
                        case "domain_regex": m = domain != null && vals.Any(v => Regex.IsMatch(domain, v)); break;
                        case "ip_cidr": m = ips.Any(ip => vals.Any(c => InCidr(ip, c))); break;
                        default: m = false; break;   // 进程名、端口等条件单凭地址判断不了
                    }
                    if (!m) { all = false; break; }
                }
                if (any && all) return i;
            }
            return -1;
        }

        async Task QueryRule()
        {
            if (queryBusy) return;
            string key, value;
            if (ruleInput.Text.Trim().Length == 0) { Toast("先输入域名、IP 或程序名"); ruleInput.Focus(); return; }
            string err = ConfigEdit.Parse(ruleInput.Text, out key, out value);
            if (err != null || key == "process_name") { await QueryApp(ruleInput.Text); return; }
            queryBusy = true;
            ruleResult.Visibility = Visibility.Visible;
            ruleResult.Foreground = C.Muted;
            ruleResult.Text = "查询中…";
            try
            {
                string domain = key == "domain_suffix" ? value : null;
                var ips = new List<string>();
                if (domain == null) ips.Add(value.Split('/')[0]);
                else
                {
                    try
                    {
                        var addrs = await Dns.GetHostAddressesAsync(domain);
                        ips.AddRange(addrs.Take(2).Select(a => a.ToString()));
                    }
                    catch { }
                }
                object cfg = ReadConfig();
                int hit = await Task.Run(delegate { return FindRule(cfg, domain, ips); });
                LoadRules();
                var rows = ruleList.ItemsSource as List<RuleRow>;
                RuleRow row = rows == null ? null : rows.FirstOrDefault(r => r.Index == hit);
                if (row == null) { ruleResult.Text = "没有找到对应规则"; return; }
                ruleList.SelectedItem = row;
                ruleList.ScrollIntoView(row);
                string note = domain == null ? "" : (ips.Count > 0 ? "（解析到 " + ips[0] + "）" : "（域名没解析出来，只按域名匹配）");
                ruleResult.Foreground = row.ActionBrush;
                ruleResult.Text = (domain ?? ips[0]) + "  →  " + row.Action + "，命中第 " + row.No + " 条「" + row.Cond + "」" + note;
            }
            catch (Exception ex)
            {
                ruleResult.Foreground = C.Red;
                ruleResult.Text = "查询失败: " + ex.Message;
            }
            finally { queryBusy = false; }
        }

        async Task ApplyRules()
        {
            await Core(state == 0 ? "start" : "restart");
            if (coreOk)
            {
                rulesDirty = false;
                btnRulesApply.Visibility = Visibility.Collapsed;
            }
        }

        async Task CheckCoreUpdate()
        {
            toolOut.Foreground = C.Muted;
            toolOut.Text = "正在查询 GitHub 上的最新版本…";
            try
            {
                string body = await dlHttp.GetStringAsync("https://api.github.com/repos/SagerNet/sing-box/releases/latest");
                object o = new JavaScriptSerializer().DeserializeObject(body);
                string latest = J.Str(o, "tag_name").TrimStart('v');
                Version a, b;
                bool cmp = Version.TryParse(latest.Split('-')[0], out a) & Version.TryParse(version.Split('-')[0], out b);
                if (!cmp)
                {
                    toolOut.Text = "最新正式版: " + latest + "\r\n当前内核: " + (version == "" ? "未知（sing-box 未运行）" : version);
                }
                else if (a > b)
                {
                    toolOut.Foreground = C.Amber;
                    toolOut.Text = "发现新版本 " + latest + "（当前 " + version + "）\r\n\r\n下载页: " + J.Str(o, "html_url")
                        + "\r\n更新方法：先停止 sing-box，再用新版的 sing-box.exe 覆盖本目录下的同名文件。";
                }
                else
                {
                    toolOut.Foreground = C.Green;
                    toolOut.Text = "✓ 内核已是最新版本（" + version + "）";
                }
            }
            catch (Exception ex)
            {
                toolOut.Foreground = C.Red;
                toolOut.Text = "查询失败: " + ex.Message;
            }
        }

        bool AutoStartOn()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue("SingBoxGUI") != null;
        }

        void ToggleAutoStart()
        {
            bool on = autoStart.IsChecked == true;
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue("SingBoxGUI", "\"" + exe + "\" --tray --start-core");
                else k.DeleteValue("SingBoxGUI", false);
            }
            Toast(on ? "已开启开机自启" : "已关闭开机自启");
        }

        // ---------- 分流 ----------
        static readonly Dictionary<string, string> RuleNames = new Dictionary<string, string>
        {
            { "geosite-category-ads-all", "广告" }, { "geosite-cn", "国内域名" }, { "geosite-geolocation-cn", "国内站点" },
            { "geoip-cn", "国内 IP" }, { "geosite-category-ai-chat-!cn", "AI 聊天" }, { "geosite-category-ai-!cn", "AI 服务" },
            { "geosite-category-social-media-!cn", "海外社交媒体" }, { "geosite-openai", "OpenAI" }, { "geosite-github", "GitHub" },
            { "geosite-youtube", "YouTube" }, { "geosite-twitter", "Twitter / X" }
        };
        static readonly Dictionary<string, string> CondNames = new Dictionary<string, string>
        {
            { "domain", "域名" }, { "domain_suffix", "域名后缀" }, { "domain_keyword", "域名关键字" }, { "domain_regex", "域名正则" },
            { "ip_cidr", "IP 段" }, { "process_name", "程序" }, { "port", "端口" }, { "protocol", "协议" }, { "network", "网络" }
        };

        static string RuleSetName(string tag)
        {
            string v;
            if (RuleNames.TryGetValue(tag, out v)) return v;
            if (tag.EndsWith("@cn")) return RuleSetName(tag.Substring(0, tag.Length - 3)) + " 国内部分";
            string s = tag;
            if (s.StartsWith("geosite-")) s = s.Substring(8);
            else if (s.StartsWith("geoip-")) s = s.Substring(6) + " IP";
            return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s.Substring(1) : s;
        }

        static List<string> ValList(object v)
        {
            var e = v as System.Collections.IEnumerable;
            if (e != null && !(v is string)) return e.Cast<object>().Select(x => Convert.ToString(x, CultureInfo.InvariantCulture)).ToList();
            return new List<string> { Convert.ToString(v, CultureInfo.InvariantCulture) };
        }

        object ReadConfig()
        {
            var js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue;
            return js.DeserializeObject(File.ReadAllText(cfgPath, Encoding.UTF8));
        }

        static RuleRow MakeRule(int no, string cond, string detail, string action, string outbound, Dictionary<string, string> outTypes)
        {
            var r = new RuleRow();
            r.No = no.ToString();
            r.Cond = cond;
            r.Detail = detail;
            string t;
            if (!outTypes.TryGetValue(outbound, out t)) t = "";
            if (action == "reject" || t == "block") { r.Kind = "block"; r.Action = "拦截"; r.ActionBrush = C.Red; r.ActionBg = C.PillRedBg; }
            else if (t == "direct") { r.Kind = "direct"; r.Action = "直连"; r.ActionBrush = C.Green; r.ActionBg = C.PillGreenBg; }
            else if (outbound.IndexOf("claude", StringComparison.OrdinalIgnoreCase) >= 0) { r.Kind = "proxy"; r.Action = "Claude 锁"; r.ActionBrush = C.Claude; r.ActionBg = C.PillClaudeBg; }
            else if (t == "selector" || t == "urltest") { r.Kind = "proxy"; r.Action = "代理"; r.ActionBrush = C.AccentSoft; r.ActionBg = C.PillBlueBg; }
            else { r.Kind = "other"; r.Action = outbound == "" ? action : outbound; r.ActionBrush = C.AccentSoft; r.ActionBg = C.PillBlueBg; }
            return r;
        }

        static string FormatRuleCond(Dictionary<string, object> d, List<string> rawOut)
        {
            var conds = new List<string>();
            string rType = J.Str(d, "type");
            if (rType == "logical")
            {
                string mode = J.Str(d, "mode").ToUpperInvariant();
                if (mode == "") mode = "OR";
                var subConds = new List<string>();
                foreach (object sr in J.Arr(d, "rules"))
                {
                    var sd = sr as Dictionary<string, object>;
                    if (sd != null) subConds.Add(FormatRuleCond(sd, rawOut));
                }
                if (rawOut != null) rawOut.Insert(0, "logical (" + mode + ")");
                return "组合 (" + mode + "): " + string.Join(" / ", subConds);
            }
            foreach (var kv in d)
            {
                if (kv.Key == "action" || kv.Key == "outbound" || kv.Key == "type" || kv.Key == "mode") continue;
                var vals = ValList(kv.Value);
                if (rawOut != null) rawOut.Add(kv.Key + " = " + string.Join(", ", vals));
                string label;
                if (kv.Key == "rule_set") conds.Add(string.Join("、", vals.Select(RuleSetName)));
                else if (kv.Key == "ip_is_private") conds.Add("局域网 / 私有地址");
                else if (kv.Key == "ip_version") conds.Add("IPv" + string.Join("、", vals));
                else if (kv.Key == "inbound") conds.Add("入站 " + string.Join("、", vals));
                else conds.Add((CondNames.TryGetValue(kv.Key, out label) ? label : kv.Key) + " " + string.Join("、", vals));
            }
            return string.Join(" + ", conds);
        }

        void LoadRules()
        {
            var rows = new List<RuleRow>();
            int sets = 0;
            DateTime newest = DateTime.MinValue;
            try
            {
                object cfg = ReadConfig();
                object route = J.Get(cfg, "route");
                var outTypes = new Dictionary<string, string>();
                foreach (object ob in J.Arr(cfg, "outbounds")) outTypes[J.Str(ob, "tag")] = J.Str(ob, "type");

                int no = 0, ri = -1;
                foreach (object r in J.Arr(route, "rules"))
                {
                    ri++;
                    var d = r as Dictionary<string, object>;
                    if (d == null) continue;
                    string action = J.Str(r, "action"), outbound = J.Str(r, "outbound");
                    if (action == "sniff" || action == "hijack-dns" || action == "resolve") continue;
                    var raw = new List<string>();
                    string condText = FormatRuleCond(d, raw);
                    var row = MakeRule(++no, condText, string.Join("\n", raw), action, outbound, outTypes);
                    row.Index = ri;
                    row.Sig = JsonOut.Write(r);
                    row.Custom = ConfigEdit.IsCustom(r);
                    rows.Add(row);
                }
                string fin = J.Str(route, "final");
                var last = MakeRule(++no, "其余所有流量", "final = " + fin, "", fin, outTypes);
                last.Index = -1;
                rows.Add(last);

                foreach (object rs in J.Arr(route, "rule_set"))
                {
                    sets++;
                    string p = J.Str(rs, "initial_path");
                    if (p == "") p = J.Str(rs, "path");
                    if (p == "") continue;
                    if (!Path.IsPathRooted(p)) p = Path.Combine(dir, p);
                    if (File.Exists(p)) { var t = File.GetLastWriteTime(p); if (t > newest) newest = t; }
                }
            }
            catch (Exception ex)
            {
                rows.Clear();
                var r = new RuleRow();
                r.No = "!"; r.Cond = "读取 config.json 失败: " + ex.Message; r.Action = "错误"; r.ActionBrush = C.Red; r.ActionBg = C.B("#FEF2F2");
                rows.Add(r);
            }
            ruleList.ItemsSource = rows;
            ruleInfo.Text = rows.Count + " 条规则 · " + sets + " 个规则集"
                + (newest > DateTime.MinValue ? " · 规则集更新于 " + newest.ToString("MM-dd HH:mm") : "");
            btnRulesApply.Visibility = rulesDirty ? Visibility.Visible : Visibility.Collapsed;
        }

        async Task<bool> DownloadRuleSet(string url, string path)
        {
            try
            {
                byte[] data = await dlHttp.GetByteArrayAsync(url);
                if (data.Length < 16) return false;
                // 二进制规则集以 "SRS" 开头；不是的话多半下到了报错页面
                if (path.EndsWith(".srs", StringComparison.OrdinalIgnoreCase) && !(data[0] == 0x53 && data[1] == 0x52 && data[2] == 0x53)) return false;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".new";
                File.WriteAllBytes(tmp, data);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                return true;
            }
            catch { return false; }
        }

        async Task UpdateRuleSets()
        {
            if (rulesBusy) return;
            rulesBusy = true;
            btnRulesUpd.IsEnabled = false;
            int ok = 0, fail = 0, total = 0;
            try
            {
                var queue = new Queue<KeyValuePair<string, string>>();
                object route = J.Get(ReadConfig(), "route");
                foreach (object rs in J.Arr(route, "rule_set"))
                {
                    string url = J.Str(rs, "url"), p = J.Str(rs, "initial_path");
                    if (p == "") p = J.Str(rs, "path");
                    if (J.Str(rs, "type") != "remote" || p == "" || !url.StartsWith("https://")) continue;
                    queue.Enqueue(new KeyValuePair<string, string>(url, Path.IsPathRooted(p) ? p : Path.Combine(dir, p)));
                }
                total = queue.Count;
                if (total > 0)
                {
                    int done = 0;
                    btnRulesUpd.Content = "更新中 0/" + total;
                    Func<Task> worker = async delegate
                    {
                        while (queue.Count > 0)
                        {
                            var job = queue.Dequeue();
                            if (await DownloadRuleSet(job.Key, job.Value)) ok++; else fail++;
                            done++;
                            btnRulesUpd.Content = "更新中 " + done + "/" + total;
                        }
                    };
                    await Task.WhenAll(worker(), worker(), worker(), worker());
                }
            }
            catch (Exception ex) { Toast("更新失败: " + ex.Message); }
            finally
            {
                rulesBusy = false;
                btnRulesUpd.IsEnabled = true;
                btnRulesUpd.Content = "更新规则集";
            }
            if (total == 0) Toast("配置里没有可更新的远程规则集");
            else Toast(fail == 0 ? "已更新 " + ok + " 个规则集" : "成功 " + ok + " 个，失败 " + fail + " 个，可稍后重试");
            LoadRules();
        }
    }
}
