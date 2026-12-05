// ============================================================================
//  ResoStretch —— 真实分辨率拉伸切换器（AMD / Intel / NVIDIA 通用）
//
//  作用：一键把显示器真实切换成 4:3 分辨率（1600x1200 / 1280x960 ...），
//        配合显卡驱动的"全屏缩放"实现真实拉伸（画面铺满，没有黑边）。
//
//  编译：csc /target:winexe（见 build.ps1），只依赖 .NET Framework 4.x，
//        不需要安装任何运行时。
// ============================================================================
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using System.Reflection;

[assembly: AssemblyTitle("ResoStretch 分辨率快捷切换器")]
[assembly: AssemblyDescription("一键切换显示器分辨率（2K / 1600x1200 等 4:3 模式），支持全局热键与托盘菜单")]
[assembly: AssemblyProduct("ResoStretch")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace ResoStretch
{
    // ========================================================================
    //  Win32 互操作
    // ========================================================================
    internal static class Native
    {
        public const int ENUM_CURRENT_SETTINGS = -1;

        // ChangeDisplaySettingsEx 标志
        public const uint CDS_UPDATEREGISTRY = 0x00000001; // 写入注册表（重启后保留）
        public const uint CDS_TEST = 0x00000002;           // 只测试，不改变
        public const uint CDS_FULLSCREEN = 0x00000004;     // 临时模式
        public const uint CDS_GLOBAL = 0x00000008;
        public const uint CDS_RESET = 0x40000000;

        // DEVMODE.dmFields
        public const uint DM_BITSPERPEL = 0x00040000;
        public const uint DM_PELSWIDTH = 0x00080000;
        public const uint DM_PELSHEIGHT = 0x00100000;
        public const uint DM_DISPLAYFREQUENCY = 0x00400000;

        // 窗口消息
        public const int WM_HOTKEY = 0x0312;
        public const int WM_DISPLAYCHANGE = 0x007E;

        // RegisterHotKey 修饰键
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;

        // DISPLAY_DEVICE.StateFlags
        public const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x00000001;
        public const int DISPLAY_DEVICE_PRIMARY_DEVICE = 0x00000004;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public ushort dmSpecVersion;
            public ushort dmDriverVersion;
            public ushort dmSize;
            public ushort dmDriverExtra;
            public uint dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public uint dmDisplayOrientation;
            public uint dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel;
            public uint dmPelsWidth;
            public uint dmPelsHeight;
            public uint dmDisplayFlags;
            public uint dmDisplayFrequency;
            public uint dmICMMethod;
            public uint dmICMIntent;
            public uint dmMediaType;
            public uint dmDitherType;
            public uint dmReserved1;
            public uint dmReserved2;
            public uint dmPanningWidth;
            public uint dmPanningHeight;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int ChangeDisplaySettingsEx(string lpszDeviceName, ref DEVMODE lpDevMode,
                                                         IntPtr hwnd, uint dwflags, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool EnumDisplayDevices(string lpDevice, uint iDevNum,
                                                     ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        public static readonly int DevModeSize = Marshal.SizeOf(typeof(DEVMODE));
        public static readonly int DisplayDeviceSize = Marshal.SizeOf(typeof(DISPLAY_DEVICE));

        public static DEVMODE NewDevMode()
        {
            DEVMODE dm = new DEVMODE();
            dm.dmSize = (ushort)DevModeSize;
            dm.dmBitsPerPel = 32;
            return dm;
        }

        public static void EnableDpiAwareness()
        {
            // 系统级 DPI 感知：字体由系统按 DPI 放大，界面尺寸我们自己按比例缩放
            try { SetProcessDpiAwarenessContext(new IntPtr(-2)); } // SYSTEM_AWARE
            catch (Exception) { }
            try { SetProcessDPIAware(); }
            catch (Exception) { }
        }

        public static string Describe(int code)
        {
            switch (code)
            {
                case 0: return "成功";
                case 1: return "需要重启系统才能完全生效";
                case -1: return "失败：显卡驱动/系统拒绝了这次切换";
                case -2: return "不支持：这块屏的驱动里没有这个分辨率或刷新率";
                case -3: return "设置没有写入成功";
                case -4: return "无效的调用标志";
                case -5: return "无效参数";
                case -6: return "显示器克隆模式下不支持";
                default: return "未知返回码 " + code.ToString();
            }
        }
    }

    // ========================================================================
    //  模式 / 显示器
    // ========================================================================
    internal sealed class ModeInfo
    {
        public uint Width;
        public uint Height;
        public uint Frequency;
        public uint BitsPerPel;
        public Native.DEVMODE Dm;

        public string Resolution
        {
            get { return Width.ToString() + "x" + Height.ToString(); }
        }

        public string Aspect
        {
            get { return ModeInfo.DescribeAspect(Width, Height); }
        }

        public override string ToString()
        {
            return Resolution + "  @ " + Frequency.ToString() + " Hz";
        }

        private static uint Gcd(uint a, uint b)
        {
            while (b != 0) { uint t = a % b; a = b; b = t; }
            return a == 0 ? 1 : a;
        }

        public static string DescribeAspect(uint w, uint h)
        {
            if (h == 0 || w == 0) return "";
            double r = (double)w / (double)h;
            if (Math.Abs(r - 4.0 / 3.0) < 0.012) return "4:3";
            if (Math.Abs(r - 16.0 / 9.0) < 0.012) return "16:9";
            if (Math.Abs(r - 16.0 / 10.0) < 0.012) return "16:10";
            if (Math.Abs(r - 5.0 / 4.0) < 0.012) return "5:4";
            if (Math.Abs(r - 21.0 / 9.0) < 0.02) return "21:9";
            if (Math.Abs(r - 3.0 / 2.0) < 0.012) return "3:2";
            if (Math.Abs(r - 1.0) < 0.01) return "1:1";
            uint g = Gcd(w, h);
            return (w / g).ToString() + ":" + (h / g).ToString();
        }
    }

    internal sealed class DisplayInfo
    {
        public string DeviceName;   // \\.\DISPLAY1
        public string AdapterName;  // AMD Radeon RX 7800 XT
        public string MonitorName;  // Generic PnP Monitor
        public bool Primary;

        public string Label
        {
            get
            {
                return DeviceName + "   " + AdapterName + (Primary ? "   [主屏]" : "");
            }
        }

        public override string ToString()
        {
            return Label;
        }
    }

    internal static class DisplayManager
    {
        public static List<DisplayInfo> GetDisplays()
        {
            List<DisplayInfo> list = new List<DisplayInfo>();
            Native.DISPLAY_DEVICE d = new Native.DISPLAY_DEVICE();
            d.cb = Native.DisplayDeviceSize;
            for (uint i = 0; Native.EnumDisplayDevices(null, i, ref d, 0); i++)
            {
                if ((d.StateFlags & Native.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0)
                {
                    DisplayInfo info = new DisplayInfo();
                    info.DeviceName = d.DeviceName;
                    info.AdapterName = d.DeviceString;
                    info.Primary = (d.StateFlags & Native.DISPLAY_DEVICE_PRIMARY_DEVICE) != 0;

                    Native.DISPLAY_DEVICE m = new Native.DISPLAY_DEVICE();
                    m.cb = Native.DisplayDeviceSize;
                    if (Native.EnumDisplayDevices(d.DeviceName, 0, ref m, 0))
                        info.MonitorName = m.DeviceString;
                    else
                        info.MonitorName = "";
                    list.Add(info);
                }
                d = new Native.DISPLAY_DEVICE();
                d.cb = Native.DisplayDeviceSize;
            }
            return list;
        }

        public static List<ModeInfo> GetModes(string device)
        {
            List<ModeInfo> list = new List<ModeInfo>();
            Dictionary<string, bool> seen = new Dictionary<string, bool>();
            Native.DEVMODE dm = Native.NewDevMode();
            for (int i = 0; Native.EnumDisplaySettings(device, i, ref dm); i++)
            {
                if (dm.dmBitsPerPel < 32) { dm = Native.NewDevMode(); continue; }
                string key = dm.dmPelsWidth.ToString() + "|" + dm.dmPelsHeight.ToString() + "|" + dm.dmDisplayFrequency.ToString();
                if (!seen.ContainsKey(key))
                {
                    seen[key] = true;
                    ModeInfo mi = new ModeInfo();
                    mi.Width = dm.dmPelsWidth;
                    mi.Height = dm.dmPelsHeight;
                    mi.Frequency = dm.dmDisplayFrequency;
                    mi.BitsPerPel = dm.dmBitsPerPel;
                    mi.Dm = dm;
                    list.Add(mi);
                }
                dm = Native.NewDevMode();
            }
            list.Sort(delegate(ModeInfo a, ModeInfo b)
            {
                if (a.Width != b.Width) return b.Width.CompareTo(a.Width);
                if (a.Height != b.Height) return b.Height.CompareTo(a.Height);
                return b.Frequency.CompareTo(a.Frequency);
            });
            return list;
        }

        public static ModeInfo GetCurrent(string device)
        {
            Native.DEVMODE dm = Native.NewDevMode();
            if (!Native.EnumDisplaySettings(device, Native.ENUM_CURRENT_SETTINGS, ref dm)) return null;
            ModeInfo mi = new ModeInfo();
            mi.Width = dm.dmPelsWidth;
            mi.Height = dm.dmPelsHeight;
            mi.Frequency = dm.dmDisplayFrequency;
            mi.BitsPerPel = dm.dmBitsPerPel;
            mi.Dm = dm;
            return mi;
        }

        // 在驱动模式表里找出最合适的模式
        public static ModeInfo Resolve(uint w, uint h, uint hz, string device)
        {
            List<ModeInfo> all = GetModes(device);
            List<ModeInfo> cand = new List<ModeInfo>();
            for (int i = 0; i < all.Count; i++)
                if (all[i].Width == w && all[i].Height == h) cand.Add(all[i]);
            if (cand.Count == 0) return null;

            cand.Sort(delegate(ModeInfo a, ModeInfo b) { return b.Frequency.CompareTo(a.Frequency); });

            if (hz > 0)
            {
                for (int i = 0; i < cand.Count; i++)
                    if (cand[i].Frequency == hz) return cand[i];
                ModeInfo best = cand[0];
                long bestDiff = Math.Abs((long)best.Frequency - (long)hz);
                for (int i = 1; i < cand.Count; i++)
                {
                    long diff = Math.Abs((long)cand[i].Frequency - (long)hz);
                    if (diff < bestDiff) { best = cand[i]; bestDiff = diff; }
                }
                return best;
            }

            // hz == 0：自动 —— 跟随当前刷新率，取不超过当前值的最高档
            ModeInfo cur = GetCurrent(device);
            uint curHz = 60;
            if (cur != null && cur.Frequency > 0) curHz = cur.Frequency;
            for (int i = 0; i < cand.Count; i++)
                if (cand[i].Frequency <= curHz) return cand[i];
            return cand[0];
        }

        // 返回 DISP_CHANGE_* 返回码
        public static int Test(uint w, uint h, uint hz, string device)
        {
            ModeInfo m = Resolve(w, h, hz, device);
            Native.DEVMODE dm;
            if (m != null)
            {
                dm = m.Dm;
            }
            else
            {
                dm = Native.NewDevMode();
                dm.dmPelsWidth = w;
                dm.dmPelsHeight = h;
                dm.dmDisplayFrequency = hz;
                dm.dmFields = Native.DM_PELSWIDTH | Native.DM_PELSHEIGHT | Native.DM_BITSPERPEL;
                if (hz > 0) dm.dmFields |= Native.DM_DISPLAYFREQUENCY;
            }
            dm.dmSize = (ushort)Native.DevModeSize;
            return Native.ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero, Native.CDS_TEST, IntPtr.Zero);
        }

        public static int Apply(uint w, uint h, uint hz, string device, bool persist, out string detail)
        {
            ModeInfo m = Resolve(w, h, hz, device);
            Native.DEVMODE dm;
            if (m != null)
            {
                dm = m.Dm;
                detail = "使用驱动模式 " + m.ToString();
            }
            else
            {
                dm = Native.NewDevMode();
                dm.dmPelsWidth = w;
                dm.dmPelsHeight = h;
                dm.dmDisplayFrequency = hz;
                dm.dmFields = Native.DM_PELSWIDTH | Native.DM_PELSHEIGHT | Native.DM_BITSPERPEL;
                if (hz > 0) dm.dmFields |= Native.DM_DISPLAYFREQUENCY;
                detail = "驱动模式表里没有 " + w.ToString() + "x" + h.ToString() + "，直接按自定义时序尝试";
            }
            dm.dmSize = (ushort)Native.DevModeSize;
            uint flags = persist ? Native.CDS_UPDATEREGISTRY : 0;
            return Native.ChangeDisplaySettingsEx(device, ref dm, IntPtr.Zero, flags, IntPtr.Zero);
        }
    }

    // ========================================================================
    //  热键
    // ========================================================================
    internal struct Hotkey
    {
        public uint Mods;
        public uint Vk;

        public bool IsEmpty
        {
            get { return Vk == 0; }
        }

        public static Hotkey Make(uint mods, uint vk)
        {
            Hotkey k = new Hotkey();
            k.Mods = mods;
            k.Vk = vk;
            return k;
        }

        public string Text
        {
            get { return Describe(Mods, Vk); }
        }

        public static string Describe(uint mods, uint vk)
        {
            if (vk == 0) return "";
            StringBuilder sb = new StringBuilder();
            if ((mods & Native.MOD_CONTROL) != 0) sb.Append("Ctrl+");
            if ((mods & Native.MOD_ALT) != 0) sb.Append("Alt+");
            if ((mods & Native.MOD_SHIFT) != 0) sb.Append("Shift+");
            if ((mods & Native.MOD_WIN) != 0) sb.Append("Win+");
            sb.Append(KeyName(vk));
            return sb.ToString();
        }

        public static string KeyName(uint vk)
        {
            if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();          // 0-9
            if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();          // A-Z
            if (vk >= 0x70 && vk <= 0x87) return "F" + ((int)(vk - 0x70) + 1);   // F1-F24
            if (vk >= 0x60 && vk <= 0x69) return "Num" + ((int)(vk - 0x60));
            switch (vk)
            {
                case 0x20: return "Space";
                case 0x09: return "Tab";
                case 0x0D: return "Enter";
                case 0x1B: return "Esc";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0x24: return "Home";
                case 0x23: return "End";
                case 0x21: return "PageUp";
                case 0x22: return "PageDown";
                case 0x2C: return "PrintScreen";
                case 0x13: return "Pause";
                case 0x91: return "ScrollLock";
                case 0x6A: return "Num*";
                case 0x6B: return "Num+";
                case 0x6D: return "Num-";
                case 0x6E: return "Num.";
                case 0x6F: return "Num/";
            }
            return "0x" + vk.ToString("X2");
        }

        public static uint VkFromName(string s)
        {
            s = s.Trim().ToUpperInvariant();
            if (s.Length == 1)
            {
                char c = s[0];
                if ((c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z')) return (uint)c;
            }
            if (s.Length >= 2 && s[0] == 'F')
            {
                int n;
                if (int.TryParse(s.Substring(1), out n) && n >= 1 && n <= 24) return (uint)(0x70 + n - 1);
            }
            if (s.StartsWith("NUM"))
            {
                string t = s.Substring(3);
                int n;
                if (t.Length == 1 && int.TryParse(t, out n)) return (uint)(0x60 + n);
                if (t == "*" || t == "MUL") return 0x6A;
                if (t == "+" || t == "ADD" || t == "PLUS") return 0x6B;
                if (t == "-" || t == "SUB" || t == "MINUS") return 0x6D;
                if (t == "." || t == "DECIMAL") return 0x6E;
                if (t == "/" || t == "DIV") return 0x6F;
            }
            switch (s)
            {
                case "SPACE": return 0x20;
                case "TAB": return 0x09;
                case "ENTER": return 0x0D;
                case "ESC":
                case "ESCAPE": return 0x1B;
                case "INSERT": return 0x2D;
                case "DELETE": return 0x2E;
                case "HOME": return 0x24;
                case "END": return 0x23;
                case "PAGEUP": return 0x21;
                case "PAGEDOWN": return 0x22;
                case "PRINTSCREEN": return 0x2C;
                case "PAUSE": return 0x13;
                case "SCROLLLOCK": return 0x91;
            }
            return 0;
        }

        public static Hotkey Parse(string text)
        {
            Hotkey k = new Hotkey();
            if (string.IsNullOrEmpty(text)) return k;
            string[] parts = text.Split('+');
            uint mods = 0;
            uint vk = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim().ToUpperInvariant();
                if (t.Length == 0) continue;
                if (t == "CTRL" || t == "CONTROL") mods |= Native.MOD_CONTROL;
                else if (t == "ALT") mods |= Native.MOD_ALT;
                else if (t == "SHIFT") mods |= Native.MOD_SHIFT;
                else if (t == "WIN" || t == "WINDOWS") mods |= Native.MOD_WIN;
                else vk = VkFromName(t);
            }
            k.Mods = mods;
            k.Vk = vk;
            return k;
        }
    }

    // ========================================================================
    //  配置
    // ========================================================================
    internal sealed class Profile
    {
        public string Name = "新配置";
        public uint W = 1600;
        public uint H = 1200;
        public uint Hz = 0;            // 0 = 自动跟随当前刷新率
        public string HotkeyText = "";
        public bool Persist = false;   // 是否写入注册表（重启后保留）

        public Hotkey Key
        {
            get { return Hotkey.Parse(HotkeyText); }
        }

        public string ResText
        {
            get { return W.ToString() + "x" + H.ToString(); }
        }

        public Profile Clone()
        {
            Profile p = new Profile();
            p.Name = Name; p.W = W; p.H = H; p.Hz = Hz;
            p.HotkeyText = HotkeyText; p.Persist = Persist;
            return p;
        }
    }

    internal sealed class Config
    {
        public bool AutoStart = false;
        public bool StartMinimized = false;
        public bool MinimizeAfterApply = true;
        public string DisplayDevice = "";        // "" = 主屏
        public string RestoreHotkeyText = "Ctrl+Alt+0";
        public uint RestoreW = 0;
        public uint RestoreH = 0;
        public uint RestoreHz = 0;
        public List<Profile> Profiles = new List<Profile>();
        public string FilePath = "";

        public Hotkey RestoreKey
        {
            get { return Hotkey.Parse(RestoreHotkeyText); }
        }

        public static string ResolvePath()
        {
            try
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                string probe = Path.Combine(dir, ".write_test");
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return Path.Combine(dir, "ResoStretch.ini");
            }
            catch (Exception) { }
            string appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ResoStretch");
            try { Directory.CreateDirectory(appData); }
            catch (Exception) { }
            return Path.Combine(appData, "ResoStretch.ini");
        }

        public void CreateDefaults()
        {
            ModeInfo cur = DisplayManager.GetCurrent(null);
            uint cw = 2560, ch = 1440, chz = 144;
            if (cur != null)
            {
                cw = cur.Width; ch = cur.Height;
                chz = cur.Frequency > 0 ? cur.Frequency : 60;
                RestoreW = cur.Width; RestoreH = cur.Height; RestoreHz = cur.Frequency;
            }

            Profile p1 = new Profile();
            p1.Name = "桌面 原生";
            p1.W = cw; p1.H = ch; p1.Hz = chz; p1.HotkeyText = "Ctrl+Alt+1";
            Profiles.Add(p1);

            Profile p2 = new Profile();
            p2.Name = "4:3  1600x1200";
            p2.W = 1600; p2.H = 1200; p2.Hz = 0; p2.HotkeyText = "Ctrl+Alt+2";
            Profiles.Add(p2);

            Profile p3 = new Profile();
            p3.Name = "4:3  1280x960";
            p3.W = 1280; p3.H = 960; p3.Hz = 0; p3.HotkeyText = "Ctrl+Alt+3";
            Profiles.Add(p3);

            Profile p4 = new Profile();
            p4.Name = "4:3  1024x768";
            p4.W = 1024; p4.H = 768; p4.Hz = 0; p4.HotkeyText = "Ctrl+Alt+4";
            Profiles.Add(p4);
        }

        public static Config Load()
        {
            Config c = new Config();
            c.FilePath = ResolvePath();
            if (!File.Exists(c.FilePath))
            {
                c.CreateDefaults();
                c.Save();
                return c;
            }

            try
            {
                Dictionary<string, Dictionary<string, string>> ini = Ini.Read(c.FilePath);

                c.AutoStart = Ini.GetBool(ini, "general", "autostart", false);
                c.StartMinimized = Ini.GetBool(ini, "general", "startminimized", false);
                c.MinimizeAfterApply = Ini.GetBool(ini, "general", "minimizeafterapply", true);
                c.DisplayDevice = Ini.Get(ini, "general", "display", "");
                c.RestoreHotkeyText = Ini.Get(ini, "general", "restorehotkey", "Ctrl+Alt+0");
                c.RestoreW = Ini.GetUInt(ini, "general", "restore_w", 0);
                c.RestoreH = Ini.GetUInt(ini, "general", "restore_h", 0);
                c.RestoreHz = Ini.GetUInt(ini, "general", "restore_hz", 0);

                int count = (int)Ini.GetUInt(ini, "profiles", "count", 0);
                for (int i = 0; i < count; i++)
                {
                    string sec = "profile." + i.ToString();
                    if (!ini.ContainsKey(sec)) continue;
                    Profile p = new Profile();
                    p.Name = Ini.Get(ini, sec, "name", "配置 " + (i + 1).ToString());
                    p.W = Ini.GetUInt(ini, sec, "w", 1600);
                    p.H = Ini.GetUInt(ini, sec, "h", 1200);
                    p.Hz = Ini.GetUInt(ini, sec, "hz", 0);
                    p.HotkeyText = Ini.Get(ini, sec, "hotkey", "");
                    p.Persist = Ini.GetBool(ini, sec, "persist", false);
                    c.Profiles.Add(p);
                }
                if (c.Profiles.Count == 0) c.CreateDefaults();
            }
            catch (Exception)
            {
                c = new Config();
                c.FilePath = ResolvePath();
                c.CreateDefaults();
            }
            return c;
        }

        public void Save()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("; ResoStretch 配置文件 —— 可以直接用记事本编辑");
            sb.AppendLine("[general]");
            sb.AppendLine("autostart=" + (AutoStart ? "1" : "0"));
            sb.AppendLine("startminimized=" + (StartMinimized ? "1" : "0"));
            sb.AppendLine("minimizeafterapply=" + (MinimizeAfterApply ? "1" : "0"));
            sb.AppendLine("display=" + DisplayDevice);
            sb.AppendLine("restorehotkey=" + RestoreHotkeyText);
            sb.AppendLine("restore_w=" + RestoreW.ToString());
            sb.AppendLine("restore_h=" + RestoreH.ToString());
            sb.AppendLine("restore_hz=" + RestoreHz.ToString());
            sb.AppendLine();
            sb.AppendLine("[profiles]");
            sb.AppendLine("count=" + Profiles.Count.ToString());
            for (int i = 0; i < Profiles.Count; i++)
            {
                Profile p = Profiles[i];
                sb.AppendLine();
                sb.AppendLine("[profile." + i.ToString() + "]");
                sb.AppendLine("name=" + p.Name);
                sb.AppendLine("w=" + p.W.ToString());
                sb.AppendLine("h=" + p.H.ToString());
                sb.AppendLine("hz=" + p.Hz.ToString());
                sb.AppendLine("hotkey=" + p.HotkeyText);
                sb.AppendLine("persist=" + (p.Persist ? "1" : "0"));
            }
            try { File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false)); }
            catch (Exception) { }
        }
    }

    internal static class Ini
    {
        public static Dictionary<string, Dictionary<string, string>> Read(string path)
        {
            Dictionary<string, Dictionary<string, string>> map =
                new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            string cur = "";
            map[cur] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line[0] == ';' || line[0] == '#') continue;
                if (line[0] == '[' && line[line.Length - 1] == ']')
                {
                    cur = line.Substring(1, line.Length - 2).Trim();
                    if (!map.ContainsKey(cur))
                        map[cur] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim();
                string v = line.Substring(eq + 1).Trim();
                map[cur][k] = v;
            }
            return map;
        }

        public static string Get(Dictionary<string, Dictionary<string, string>> m, string sec, string key, string def)
        {
            Dictionary<string, string> d;
            string v;
            if (m.TryGetValue(sec, out d) && d.TryGetValue(key, out v)) return v;
            return def;
        }

        public static bool GetBool(Dictionary<string, Dictionary<string, string>> m, string sec, string key, bool def)
        {
            string v = Get(m, sec, key, def ? "1" : "0").Trim().ToLowerInvariant();
            return v == "1" || v == "true" || v == "yes" || v == "on";
        }

        public static uint GetUInt(Dictionary<string, Dictionary<string, string>> m, string sec, string key, uint def)
        {
            string v = Get(m, sec, key, def.ToString());
            uint n;
            if (uint.TryParse(v, out n)) return n;
            return def;
        }
    }

    // ========================================================================
    //  控制台输出（winexe 程序挂到父控制台）
    // ========================================================================
    internal static class Con
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode,
                                                 IntPtr lpSecurityAttributes, uint dwCreationDisposition,
                                                 uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        private static bool _ok = false;
        private static bool _tried = false;

        public static bool TryAttach()
        {
            if (_tried) return _ok;
            _tried = true;
            try
            {
                // 输出被重定向（管道/文件）时走标准输出，统一用 UTF-8，不抢控制台
                if (Console.IsOutputRedirected)
                {
                    try
                    {
                        StreamWriter w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
                        w.AutoFlush = true;
                        Console.SetOut(w);
                    }
                    catch (Exception) { }
                    _ok = true;
                    return true;
                }

                if (!AttachConsole(0xFFFFFFFF)) return false;
                IntPtr h = CreateFileW("CONOUT$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                if (h == new IntPtr(-1)) return false;
                FileStream fs = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(h, false), FileAccess.Write);
                StreamWriter sw = new StreamWriter(fs, Encoding.Default);
                sw.AutoFlush = true;
                Console.SetOut(sw);
                _ok = true;
            }
            catch (Exception) { _ok = false; }
            return _ok;
        }

        public static void Write(string s) { Console.Write(s); }
        public static void WriteLine(string s) { Console.WriteLine(s); }
    }

    // ========================================================================
    //  命令行
    // ========================================================================
    internal static class Cli
    {
        public static int Run(string cmd, string[] args)
        {
            Con.TryAttach();
            switch (cmd)
            {
                case "list":
                case "modes":
                    return CmdList(args);
                case "apply":
                    return CmdApply(args);
                case "restore":
                    return CmdRestore();
                case "diag":
                case "report":
                    return CmdDiag();
                case "test":
                    return CmdTest();
                case "selftest":
                    return CmdSelfTest(args);
                case "help":
                case "?":
                    PrintHelp();
                    return 0;
                default:
                    PrintHelp();
                    return 2;
            }
        }

        private static void PrintHelp()
        {
            Con.WriteLine("ResoStretch —— 真实分辨率拉伸切换器");
            Con.WriteLine("");
            Con.WriteLine("用法:");
            Con.WriteLine("  ResoStretch.exe                 打开图形界面（默认）");
            Con.WriteLine("  ResoStretch.exe list            列出所有显示器与可用分辨率");
            Con.WriteLine("  ResoStretch.exe test            检测每个配置能否切换");
            Con.WriteLine("  ResoStretch.exe apply <名字>    切换到指定配置（名字可用序号 0,1,2...）");
            Con.WriteLine("  ResoStretch.exe restore         恢复到原始分辨率");
            Con.WriteLine("  ResoStretch.exe diag            生成诊断报告 diag.txt");
            Con.WriteLine("");
            Con.WriteLine("例: ResoStretch.exe apply 1600x1200");
        }

        private static string PickDevice(Config cfg)
        {
            if (!string.IsNullOrEmpty(cfg.DisplayDevice)) return cfg.DisplayDevice;
            return null;
        }

        private static int CmdList(string[] args)
        {
            Config cfg = Config.Load();
            List<DisplayInfo> displays = DisplayManager.GetDisplays();
            for (int i = 0; i < displays.Count; i++)
            {
                DisplayInfo d = displays[i];
                Con.WriteLine("显示器 " + d.DeviceName + "  " + d.AdapterName + (d.Primary ? "  [主屏]" : ""));
                ModeInfo cur = DisplayManager.GetCurrent(d.DeviceName);
                if (cur != null) Con.WriteLine("  当前: " + cur.ToString());
                List<ModeInfo> modes = DisplayManager.GetModes(d.DeviceName);
                Con.WriteLine("  共 " + modes.Count.ToString() + " 个模式（只列 4:3 / 5:4）:");
                int shown = 0;
                for (int k = 0; k < modes.Count; k++)
                {
                    ModeInfo m = modes[k];
                    if (m.Aspect == "4:3" || m.Aspect == "5:4")
                    {
                        Con.WriteLine("    " + m.ToString());
                        shown++;
                    }
                }
                if (shown == 0) Con.WriteLine("    （没有 4:3 模式，需要自己添加自定义分辨率）");
            }
            Con.WriteLine("");
            Con.WriteLine("配置文件: " + cfg.FilePath);
            for (int i = 0; i < cfg.Profiles.Count; i++)
            {
                Profile p = cfg.Profiles[i];
                Con.WriteLine("  [" + i.ToString() + "] " + p.Name + "  " + p.ResText +
                              (p.Hz > 0 ? (" @" + p.Hz.ToString() + "Hz") : " @自动") +
                              "   热键 " + p.HotkeyText);
            }
            return 0;
        }

        private static int CmdTest()
        {
            Config cfg = Config.Load();
            string dev = PickDevice(cfg);
            int bad = 0;
            for (int i = 0; i < cfg.Profiles.Count; i++)
            {
                Profile p = cfg.Profiles[i];
                int code = DisplayManager.Test(p.W, p.H, p.Hz, dev);
                Con.WriteLine("  " + p.Name.PadRight(18) + p.ResText.PadRight(12) + " -> " +
                              code.ToString().PadLeft(2) + "  " + Native.Describe(code));
                if (code != 0) bad++;
            }
            Con.WriteLine("");
            Con.WriteLine(bad == 0 ? "全部可用。" : (bad.ToString() + " 个配置不可用。"));
            return bad == 0 ? 0 : 1;
        }

        private static int CmdApply(string[] args)
        {
            if (args.Length < 2)
            {
                Con.WriteLine("缺少参数：apply <配置名或序号>");
                return 2;
            }
            Config cfg = Config.Load();
            string what = args[1];
            Profile target = null;
            int idx;
            if (int.TryParse(what, out idx) && idx >= 0 && idx < cfg.Profiles.Count)
                target = cfg.Profiles[idx];
            for (int i = 0; target == null && i < cfg.Profiles.Count; i++)
                if (string.Equals(cfg.Profiles[i].Name, what, StringComparison.OrdinalIgnoreCase))
                    target = cfg.Profiles[i];
            for (int i = 0; target == null && i < cfg.Profiles.Count; i++)
                if (cfg.Profiles[i].ResText == what)
                    target = cfg.Profiles[i];
            if (target == null)
            {
                Con.WriteLine("找不到配置: " + what);
                return 2;
            }
            string detail;
            int code = DisplayManager.Apply(target.W, target.H, target.Hz, PickDevice(cfg), target.Persist, out detail);
            Con.WriteLine(detail);
            Con.WriteLine("结果: " + code.ToString() + "  " + Native.Describe(code));
            return code == 0 ? 0 : 1;
        }

        private static int CmdRestore()
        {
            Config cfg = Config.Load();
            if (cfg.RestoreW == 0)
            {
                Con.WriteLine("还没有记录原始分辨率。");
                return 2;
            }
            string detail;
            int code = DisplayManager.Apply(cfg.RestoreW, cfg.RestoreH, cfg.RestoreHz, PickDevice(cfg), false, out detail);
            Con.WriteLine("恢复 " + cfg.RestoreW.ToString() + "x" + cfg.RestoreH.ToString() + " -> " +
                          code.ToString() + "  " + Native.Describe(code));
            return code == 0 ? 0 : 1;
        }

        private static int CmdDiag()
        {
            Config cfg = Config.Load();
            string text = Diagnostics.Build(cfg);
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "diag.txt");
            File.WriteAllText(path, text, new UTF8Encoding(true));
            Con.WriteLine(text);
            Con.WriteLine("已写入: " + path);
            return 0;
        }

        // 无界面自检：构建主窗口、遍历控件、把每个标签页渲染成 PNG。
        // 用法: ResoStretch.exe selftest [输出目录]
        private static int CmdSelfTest(string[] args)
        {
            string outDir = args.Length > 1 ? args[1]
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "shots");
            try
            {
                outDir = Path.GetFullPath(outDir);
                Directory.CreateDirectory(outDir);
            }
            catch (Exception)
            {
                outDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "shots");
                try { Directory.CreateDirectory(outDir); }
                catch (Exception) { }
            }

            StringBuilder log = new StringBuilder();
            int controlCount = 0;
            int tabPages = 0;
            try
            {
                using (MainForm f = new MainForm())
                {
                    // 移到屏幕外再显示，让 WinForms 完成一次真正的布局，然后离屏渲染
                    f.StartPosition = FormStartPosition.Manual;
                    f.Location = new Point(-20000, -20000);
                    f.ShowInTaskbar = false;
                    f.Show();
                    Application.DoEvents();
                    if (!f.Visible) { f.Show(); Application.DoEvents(); }

                    log.AppendLine("窗体创建成功: " + f.Text);
                    log.AppendLine("尺寸: " + f.Width.ToString() + "x" + f.Height.ToString() +
                                   "  客户区: " + f.ClientSize.Width.ToString() + "x" +
                                   f.ClientSize.Height.ToString());
                    controlCount = WalkControls(f, log, 1);

                    TabControl tabs = FindTab(f) as TabControl;
                    if (tabs == null)
                    {
                        log.AppendLine("!! 没有找到 TabControl");
                    }
                    else
                    {
                        tabPages = tabs.TabPages.Count;
                        log.AppendLine("标签页数: " + tabPages.ToString());
                        log.AppendLine("标签页尺寸: " + tabs.TabPages[0].Width.ToString() + "x" +
                                       tabs.TabPages[0].Height.ToString());
                        for (int i = 0; i < tabs.TabPages.Count; i++)
                        {
                            tabs.SelectedIndex = i;
                            Application.DoEvents();
                            Bitmap bmp = new Bitmap(f.Width, f.Height);
                            using (Graphics g = Graphics.FromImage(bmp)) g.Clear(Color.White);
                            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                            string p = Path.Combine(outDir, "tab" + i.ToString() + ".png");
                            try
                            {
                                bmp.Save(p, System.Drawing.Imaging.ImageFormat.Png);
                                log.AppendLine("渲染: " + tabs.TabPages[i].Text + " -> " + p);
                            }
                            catch (Exception ex)
                            {
                                log.AppendLine("渲染失败 " + p + ": " + ex.Message);
                            }
                            bmp.Dispose();
                        }
                    }
                    f.Hide();

                    // 顺便验证“编辑配置”对话框
                    Profile seed = new Profile();
                    seed.Name = "4:3  1600x1200";
                    seed.W = 1600; seed.H = 1200; seed.Hz = 0;
                    seed.HotkeyText = "Ctrl+Alt+2";
                    using (ProfileDialog dlg = new ProfileDialog(seed, false))
                    {
                        dlg.StartPosition = FormStartPosition.Manual;
                        dlg.Location = new Point(-20000, -20000);
                        dlg.ShowInTaskbar = false;
                        dlg.Show();
                        Application.DoEvents();
                        Bitmap b2 = new Bitmap(dlg.Width, dlg.Height);
                        using (Graphics g = Graphics.FromImage(b2)) g.Clear(Color.White);
                        dlg.DrawToBitmap(b2, new Rectangle(0, 0, dlg.Width, dlg.Height));
                        string p2 = Path.Combine(outDir, "dialog.png");
                        try
                        {
                            b2.Save(p2, System.Drawing.Imaging.ImageFormat.Png);
                            log.AppendLine("渲染: 编辑配置对话框 -> " + p2 +
                                           "  (" + dlg.Width.ToString() + "x" + dlg.Height.ToString() + ")");
                        }
                        catch (Exception ex)
                        {
                            log.AppendLine("渲染对话框失败: " + ex.Message);
                        }
                        b2.Dispose();
                        dlg.Hide();
                    }
                }
                log.AppendLine("控件总数: " + controlCount.ToString());
                log.AppendLine("SELFTEST OK");
            }
            catch (Exception ex)
            {
                log.AppendLine("SELFTEST 失败: " + ex.ToString());
                Con.WriteLine(log.ToString());
                return 1;
            }
            Con.WriteLine(log.ToString());
            try { File.WriteAllText(Path.Combine(outDir, "selftest.log"), log.ToString(), new UTF8Encoding(true)); }
            catch (Exception) { }
            return 0;
        }

        private static Control FindTab(Control root)
        {
            if (root is TabControl) return root;
            for (int i = 0; i < root.Controls.Count; i++)
            {
                Control c = FindTab(root.Controls[i]);
                if (c != null) return c;
            }
            return null;
        }

        private static int WalkControls(Control root, StringBuilder log, int depth)
        {
            int n = 0;
            for (int i = 0; i < root.Controls.Count; i++)
            {
                Control c = root.Controls[i];
                n++;
                string txt;
                try { txt = c.Text; }
                catch (Exception) { txt = ""; }
                if (txt != null && txt.Length > 40) txt = txt.Substring(0, 40) + "...";
                txt = txt == null ? "" : txt.Replace("\r", " ").Replace("\n", " ");
                log.AppendLine(new string(' ', depth * 2) + c.GetType().Name +
                               " [" + c.Left.ToString() + "," + c.Top.ToString() + " " +
                               c.Width.ToString() + "x" + c.Height.ToString() + "] " + txt);
                n += WalkControls(c, log, depth + 1);
            }
            return n;
        }
    }

    // ========================================================================
    //  诊断报告
    // ========================================================================
    internal static class Diagnostics
    {
        public static string OsDescription()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        object n = k.GetValue("ProductName");
                        object d = k.GetValue("DisplayVersion");
                        object b = k.GetValue("CurrentBuild");
                        object u = k.GetValue("UBR");
                        return (n == null ? "Windows" : n.ToString()) +
                               (d == null ? "" : " " + d.ToString()) +
                               "   Build " + (b == null ? "?" : b.ToString()) +
                               "." + (u == null ? "?" : u.ToString());
                    }
                }
            }
            catch (Exception) { }
            return Environment.OSVersion.VersionString;
        }

        public static string Build(Config cfg)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("==== ResoStretch 诊断报告 ====");
            sb.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("系统: " + OsDescription());
            sb.AppendLine("64位系统: " + (Environment.Is64BitOperatingSystem ? "是" : "否"));
            sb.AppendLine("");

            List<DisplayInfo> displays = DisplayManager.GetDisplays();
            sb.AppendLine("---- 显示器 ----");
            for (int i = 0; i < displays.Count; i++)
            {
                DisplayInfo d = displays[i];
                sb.AppendLine("[" + d.DeviceName + "]  适配器: " + d.AdapterName +
                              "  监视器: " + d.MonitorName + (d.Primary ? "  [主屏]" : ""));
                ModeInfo cur = DisplayManager.GetCurrent(d.DeviceName);
                if (cur != null)
                    sb.AppendLine("    当前模式: " + cur.ToString() + "  " + cur.BitsPerPel + "bit  " + cur.Aspect);

                List<ModeInfo> modes = DisplayManager.GetModes(d.DeviceName);
                sb.AppendLine("    模式总数: " + modes.Count.ToString());

                int count43 = 0;
                for (int k = 0; k < modes.Count; k++)
                    if (modes[k].Aspect == "4:3") count43++;
                sb.AppendLine("    其中 4:3 模式: " + count43.ToString());

                sb.AppendLine("    常用 4:3 分辨率检测:");
                uint[] rw = new uint[] { 1600, 1280, 1920, 1400, 1152, 1024, 800, 640 };
                uint[] rh = new uint[] { 1200, 960, 1440, 1050, 864, 768, 600, 480 };
                for (int k = 0; k < rw.Length; k++)
                {
                    int code = DisplayManager.Test(rw[k], rh[k], 0, d.DeviceName);
                    ModeInfo rm = DisplayManager.Resolve(rw[k], rh[k], 0, d.DeviceName);
                    string note;
                    if (rm == null) note = "驱动模式表里没有";
                    else note = "驱动模式: " + rm.Frequency.ToString() + "Hz";
                    sb.AppendLine("      " + rw[k].ToString() + "x" + rh[k].ToString() +
                                  "  -> " + code.ToString().PadLeft(2) + " (" + Native.Describe(code) + ")  " + note);
                }
            }

            sb.AppendLine("");
            sb.AppendLine("---- 配置 ----");
            sb.AppendLine("配置文件: " + cfg.FilePath);
            sb.AppendLine("目标显示器: " + (string.IsNullOrEmpty(cfg.DisplayDevice) ? "(主屏)" : cfg.DisplayDevice));
            sb.AppendLine("还原点: " + cfg.RestoreW.ToString() + "x" + cfg.RestoreH.ToString() +
                          (cfg.RestoreHz > 0 ? ("@" + cfg.RestoreHz.ToString()) : "") +
                          "   还原热键: " + cfg.RestoreHotkeyText);
            for (int i = 0; i < cfg.Profiles.Count; i++)
            {
                Profile p = cfg.Profiles[i];
                int code = DisplayManager.Test(p.W, p.H, p.Hz, string.IsNullOrEmpty(cfg.DisplayDevice) ? null : cfg.DisplayDevice);
                sb.AppendLine("  [" + i.ToString() + "] " + p.Name + "  " + p.ResText +
                              (p.Hz > 0 ? ("@" + p.Hz.ToString() + "Hz") : "@自动") +
                              "  热键 " + p.HotkeyText +
                              "  -> " + code.ToString() + " (" + Native.Describe(code) + ")");
            }
            sb.AppendLine("");
            sb.AppendLine("提示：返回码 0 = 可用；-2/-1 = 驱动没有这个分辨率，需要去显卡驱动里添加自定义分辨率。");
            return sb.ToString();
        }
    }

    // ========================================================================
    //  按屏幕 DPI 等比缩放界面（150% / 200% 缩放时文字不会被裁掉）
    // ========================================================================
    internal static class Ui
    {
        public static float Factor(Control c)
        {
            try
            {
                using (Graphics g = c.CreateGraphics())
                {
                    float k = g.DpiX / 96f;
                    if (k < 0.5f) k = 1f;
                    if (k > 4f) k = 4f;
                    return k;
                }
            }
            catch (Exception) { return 1f; }
        }

        public static void Scale(Form f)
        {
            float k = Factor(f);
            if (k <= 1.02f) return;
            f.SuspendLayout();
            try
            {
                f.ClientSize = new Size(R(f.ClientSize.Width, k), R(f.ClientSize.Height, k));
                if (f.MinimumSize.Width > 0 && f.MinimumSize.Height > 0)
                    f.MinimumSize = new Size(R(f.MinimumSize.Width, k), R(f.MinimumSize.Height, k));
                ScaleChildren(f, k);
            }
            catch (Exception) { }
            f.ResumeLayout(true);
        }

        private static int R(int v, float k)
        {
            return (int)Math.Round(v * k);
        }

        private static void ScaleChildren(Control parent, float k)
        {
            for (int i = 0; i < parent.Controls.Count; i++)
            {
                Control c = parent.Controls[i];
                Label lb = c as Label;
                if (lb != null) lb.AutoSize = false;   // 固定宽度，避免按字体自动收缩后裁字
                if (c is TabPage) { ScaleChildren(c, k); continue; } // 页框由 TabControl 自己排，但页内控件要缩放
                c.SetBounds(R(c.Left, k), R(c.Top, k), R(c.Width, k), R(c.Height, k));

                ListView lv = c as ListView;
                if (lv != null)
                {
                    for (int n = 0; n < lv.Columns.Count; n++)
                        lv.Columns[n].Width = R(lv.Columns[n].Width, k);
                }
                ScaleChildren(c, k);
            }
        }
    }

    // ========================================================================
    //  热键输入框
    // ========================================================================
    internal sealed class HotkeyBox : TextBox
    {
        public uint CapturedMods = 0;
        public uint CapturedVk = 0;

        public HotkeyBox()
        {
            ReadOnly = true;
            ShortcutsEnabled = false;
            Cursor = Cursors.Hand;
            BackColor = Color.White;
        }

        public void SetHotkey(Hotkey k)
        {
            CapturedMods = k.Mods;
            CapturedVk = k.Vk;
            Text = k.IsEmpty ? "" : k.Text;
        }

        public Hotkey GetHotkey()
        {
            return Hotkey.Make(CapturedMods, CapturedVk);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            e.SuppressKeyPress = true;
            e.Handled = true;

            if (e.KeyCode == Keys.Back || e.KeyCode == Keys.Delete)
            {
                CapturedMods = 0;
                CapturedVk = 0;
                Text = "";
                return;
            }
            if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.Menu ||
                e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin)
                return;
            if (e.KeyCode == Keys.Escape)
            {
                return;
            }

            uint mods = 0;
            if (e.Control) mods |= Native.MOD_CONTROL;
            if (e.Alt) mods |= Native.MOD_ALT;
            if (e.Shift) mods |= Native.MOD_SHIFT;

            if (mods == 0)
            {
                // 必须带修饰键，避免和普通按键冲突
                return;
            }

            CapturedMods = mods;
            CapturedVk = (uint)e.KeyValue;
            Text = Hotkey.Describe(mods, CapturedVk);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return true;
        }
    }

    // ========================================================================
    //  配置编辑对话框
    // ========================================================================
    internal sealed class ProfileDialog : Form
    {
        private TextBox txtName;
        private ComboBox cbPreset;
        private NumericUpDown numW;
        private NumericUpDown numH;
        private ComboBox cbHz;
        private HotkeyBox hkBox;
        private CheckBox chkPersist;
        private Button btnOk;
        private Button btnCancel;
        private Profile _result = null;

        private static readonly string[] Presets = new string[]
        {
            "(自定义)",
            "1600 x 1200   4:3",
            "1280 x 960    4:3",
            "1024 x 768    4:3",
            "1920 x 1440   4:3",
            "1400 x 1050   4:3",
            "1152 x 864    4:3",
            "1280 x 1024   5:4",
            "1920 x 1080   16:9",
            "2560 x 1440   16:9",
        };

        public ProfileDialog(Profile src, bool isNew)
        {
            Text = isNew ? "添加配置" : "编辑配置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(430, 330);
            Font = new Font("Microsoft YaHei UI", 9f);

            int y = 16;
            Label l1 = new Label(); l1.Text = "名称"; l1.SetBounds(18, y + 3, 60, 22); Controls.Add(l1);
            txtName = new TextBox(); txtName.SetBounds(90, y, 320, 26); Controls.Add(txtName);
            y += 38;

            Label l2 = new Label(); l2.Text = "常用分辨率"; l2.SetBounds(18, y + 3, 70, 22); Controls.Add(l2);
            cbPreset = new ComboBox(); cbPreset.SetBounds(90, y, 320, 26);
            cbPreset.DropDownStyle = ComboBoxStyle.DropDownList;
            for (int i = 0; i < Presets.Length; i++) cbPreset.Items.Add(Presets[i]);
            cbPreset.SelectedIndex = 0;
            cbPreset.SelectedIndexChanged += OnPresetChanged;
            Controls.Add(cbPreset);
            y += 38;

            Label l3 = new Label(); l3.Text = "宽度"; l3.SetBounds(18, y + 3, 60, 22); Controls.Add(l3);
            numW = new NumericUpDown(); numW.SetBounds(90, y, 110, 26);
            numW.Minimum = 320; numW.Maximum = 16384; numW.Increment = 16; Controls.Add(numW);

            Label l4 = new Label(); l4.Text = "高度"; l4.SetBounds(220, y + 3, 40, 22); Controls.Add(l4);
            numH = new NumericUpDown(); numH.SetBounds(265, y, 110, 26);
            numH.Minimum = 200; numH.Maximum = 16384; numH.Increment = 16; Controls.Add(numH);
            y += 38;

            Label l5 = new Label(); l5.Text = "刷新率"; l5.SetBounds(18, y + 3, 60, 22); Controls.Add(l5);
            cbHz = new ComboBox(); cbHz.SetBounds(90, y, 160, 26);
            cbHz.Items.Add("自动（跟随当前）");
            string[] hzs = new string[] { "60", "75", "100", "120", "144", "165", "180", "240", "360" };
            for (int i = 0; i < hzs.Length; i++) cbHz.Items.Add(hzs[i] + " Hz");
            cbHz.SelectedIndex = 0;
            Controls.Add(cbHz);

            Label l6 = new Label(); l6.Text = "热键"; l6.SetBounds(268, y + 3, 40, 22); Controls.Add(l6);
            hkBox = new HotkeyBox(); hkBox.SetBounds(310, y, 100, 26); Controls.Add(hkBox);
            y += 38;

            chkPersist = new CheckBox();
            chkPersist.Text = "重启后保持（写入注册表，一般不用勾）";
            chkPersist.SetBounds(18, y, 400, 24);
            Controls.Add(chkPersist);
            y += 34;

            Label tip = new Label();
            tip.Text = "热键：先按住 Ctrl/Alt，再按一个键；按 Backspace 清除。\r\n" +
                       "刷新率选“自动”会尽量保持你当前的高刷。";
            tip.SetBounds(18, y, 400, 40);
            tip.ForeColor = Color.FromArgb(110, 110, 110);
            Controls.Add(tip);

            btnOk = new Button(); btnOk.Text = "确定"; btnOk.SetBounds(230, 286, 88, 30);
            btnOk.DialogResult = DialogResult.None;
            btnOk.Click += OnOk;
            Controls.Add(btnOk);
            btnCancel = new Button(); btnCancel.Text = "取消"; btnCancel.SetBounds(326, 286, 88, 30);
            btnCancel.DialogResult = DialogResult.Cancel;
            Controls.Add(btnCancel);

            AcceptButton = btnOk;
            CancelButton = btnCancel;

            // 填充初值
            txtName.Text = src.Name;
            numW.Value = Clamp(src.W, 320, 16384);
            numH.Value = Clamp(src.H, 200, 16384);
            if (src.Hz == 0) cbHz.SelectedIndex = 0;
            else
            {
                int idx = cbHz.Items.IndexOf(src.Hz.ToString() + " Hz");
                if (idx >= 0) cbHz.SelectedIndex = idx;
                else { cbHz.Items.Add(src.Hz.ToString() + " Hz"); cbHz.SelectedIndex = cbHz.Items.Count - 1; }
            }
            hkBox.SetHotkey(src.Key);
            chkPersist.Checked = src.Persist;
            Ui.Scale(this);
        }

        private static decimal Clamp(uint v, int lo, int hi)
        {
            int n = (int)Math.Min((uint)hi, Math.Max((uint)lo, v));
            return (decimal)n;
        }

        private void OnPresetChanged(object sender, EventArgs e)
        {
            string s = cbPreset.SelectedItem as string;
            if (s == null || s.StartsWith("(")) return;
            string[] parts = s.Split(new char[] { 'x' });
            if (parts.Length < 2) return;
            int w, h;
            if (!int.TryParse(parts[0].Trim(), out w)) return;
            string rest = parts[1].Trim();
            int sp = rest.IndexOf(' ');
            if (sp > 0) rest = rest.Substring(0, sp);
            if (!int.TryParse(rest, out h)) return;
            numW.Value = Clamp((uint)w, 320, 16384);
            numH.Value = Clamp((uint)h, 200, 16384);
            if (string.IsNullOrEmpty(txtName.Text) || txtName.Text.StartsWith("新配置") || txtName.Text.StartsWith("配置 "))
                txtName.Text = w.ToString() + "x" + h.ToString();
        }

        private void OnOk(object sender, EventArgs e)
        {
            string name = txtName.Text.Trim();
            if (name.Length == 0)
            {
                MessageBox.Show(this, "请填写名称", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Profile p = new Profile();
            p.Name = name;
            p.W = (uint)numW.Value;
            p.H = (uint)numH.Value;
            p.Hz = (uint)ParseHz();
            p.HotkeyText = hkBox.GetHotkey().Text;
            p.Persist = chkPersist.Checked;
            _result = p;
            DialogResult = DialogResult.OK;
            Close();
        }

        private int ParseHz()
        {
            if (cbHz.SelectedIndex <= 0) return 0;
            string s = cbHz.SelectedItem as string;
            if (s == null) return 0;
            s = s.Replace("Hz", "").Trim();
            int n;
            if (int.TryParse(s, out n)) return n;
            return 0;
        }

        public Profile Result
        {
            get { return _result; }
        }
    }

    // ========================================================================
    //  主窗口
    // ========================================================================
    internal sealed class MainForm : Form
    {
        private Config cfg;

        private TabControl tabs;
        private ListView lv;
        private Label lblStatus;
        private Label lblCurrent;
        private Button btnApply, btnAdd, btnEdit, btnDel, btnUp, btnDown, btnRestore;

        private ComboBox cbDisplay;
        private ListBox lbModes;
        private ListView lvCheck;
        private Button btnScan, btnCheck43, btnOpenPanel, btnReport, btnSetRestore;

        private CheckBox chkAutoStart, chkStartMin, chkMinAfter;
        private HotkeyBox hkRestore;
        private Button btnSaveSettings;

        private NotifyIcon tray;
        private ContextMenuStrip trayMenu;
        private bool reallyExit = false;
        private bool syncingChecks = false;

        public MainForm()
        {
            cfg = Config.Load();

            Text = "ResoStretch  ·  真实分辨率拉伸切换器";
            Font = new Font("Microsoft YaHei UI", 9f);
            ClientSize = new Size(900, 620);
            MinimumSize = new Size(920, 660);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = IconFactory.Create();

            BuildTabs();
            BuildTray();

            lblStatus = new Label();
            lblStatus.SetBounds(14, 578, 872, 30);
            lblStatus.Text = "";
            lblStatus.ForeColor = Color.FromArgb(80, 80, 80);
            Controls.Add(lblStatus);

            LoadDisplays();
            RefreshProfileList();
            LoadSettingsUi();
            RegisterAllHotkeys();
            UpdateCurrentLabel();

            ApplyAutoStart(cfg.AutoStart);
            Ui.Scale(this);
        }

        // ---------------- 界面搭建 ----------------
        private void BuildTabs()
        {
            tabs = new TabControl();
            tabs.SetBounds(10, 10, 880, 560);
            Controls.Add(tabs);

            TabPage p1 = new TabPage("配置");
            TabPage p2 = new TabPage("诊断");
            TabPage p3 = new TabPage("设置");
            TabPage p4 = new TabPage("帮助");
            p1.BackColor = Color.White;
            p2.BackColor = Color.White;
            p3.BackColor = Color.White;
            p4.BackColor = Color.White;
            tabs.TabPages.Add(p1);
            tabs.TabPages.Add(p2);
            tabs.TabPages.Add(p3);
            tabs.TabPages.Add(p4);

            tabs.SelectedIndexChanged += delegate
            {
                if (tabs.SelectedIndex == 1 && lvCheck != null && lvCheck.Items.Count == 0) RunCheck43();
            };

            BuildTabProfiles(p1);
            BuildTabDiag(p2);
            BuildTabSettings(p3);
            BuildTabHelp(p4);
        }

        private void BuildTabProfiles(TabPage p)
        {
            lv = new ListView();
            lv.SetBounds(12, 12, 648, 430);
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.GridLines = true;
            lv.HideSelection = false;
            lv.MultiSelect = false;
            lv.Columns.Add("名称", 150);
            lv.Columns.Add("分辨率", 105);
            lv.Columns.Add("刷新率", 75);
            lv.Columns.Add("比例", 48);
            lv.Columns.Add("热键", 105);
            lv.Columns.Add("状态", 155);
            lv.DoubleClick += delegate { ApplySelected(); };
            lv.KeyDown += OnProfileListKeyDown;
            lv.ShowItemToolTips = true;
            p.Controls.Add(lv);

            int x = 668, w = 192, h = 34, y = 12;
            btnApply = MakeButton(p, "应用当前配置  (Enter)", x, y, w, h); btnApply.Click += delegate { ApplySelected(); }; y += h + 8;
            btnAdd = MakeButton(p, "添加配置", x, y, w, h); btnAdd.Click += OnAdd; y += h + 8;
            btnEdit = MakeButton(p, "编辑配置  (F2)", x, y, w, h); btnEdit.Click += OnEdit; y += h + 8;
            btnDel = MakeButton(p, "删除配置", x, y, w, h); btnDel.Click += OnDelete; y += h + 8;
            btnUp = MakeButton(p, "上移", x, y, 94, h); btnUp.Click += delegate { MoveProfile(-1); };
            btnDown = MakeButton(p, "下移", x + 102, y, 94, h); btnDown.Click += delegate { MoveProfile(1); };
            y += h + 20;
            btnRestore = MakeButton(p, "恢复原始分辨率", x, y, w, h);
            btnRestore.Click += delegate { RestoreOriginal(); };
            y += h + 8;
            MakeButton(p, "全部检测一次", x, y, w, h).Click += delegate { RefreshProfileList(); };

            Label tip = new Label();
            tip.Text = "双击一行 = 立刻切换。切换后画面会被拉伸成 4:3，属正常现象。";
            tip.SetBounds(12, 450, 840, 22);
            tip.ForeColor = Color.FromArgb(110, 110, 110);
            p.Controls.Add(tip);

            Label tip2 = new Label();
            tip2.Text = "想让 4:3 铺满屏幕（真实拉伸）而不是两边留黑边 —— 请看“帮助”页的 A 卡设置。";
            tip2.SetBounds(12, 474, 840, 22);
            tip2.ForeColor = Color.FromArgb(190, 80, 40);
            p.Controls.Add(tip2);
        }

        private Button MakeButton(Control parent, string text, int x, int y, int w, int h)
        {
            Button b = new Button();
            b.Text = text;
            b.SetBounds(x, y, w, h);
            b.UseVisualStyleBackColor = true;
            parent.Controls.Add(b);
            return b;
        }

        private void BuildTabDiag(TabPage p)
        {
            lblCurrent = new Label();
            lblCurrent.SetBounds(14, 10, 830, 24);
            lblCurrent.Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold);
            p.Controls.Add(lblCurrent);

            Label l = new Label(); l.Text = "显示器"; l.SetBounds(14, 44, 56, 22); p.Controls.Add(l);
            cbDisplay = new ComboBox();
            cbDisplay.SetBounds(72, 40, 376, 26);
            cbDisplay.DropDownStyle = ComboBoxStyle.DropDownList;
            cbDisplay.SelectedIndexChanged += delegate { OnDisplayChanged(); };
            p.Controls.Add(cbDisplay);

            btnScan = MakeButton(p, "列出该屏全部模式", 456, 40, 168, 26);
            btnScan.Click += delegate { FillModeList(); };
            btnCheck43 = MakeButton(p, "检测常用 4:3", 630, 40, 140, 26);
            btnCheck43.Click += delegate { RunCheck43(); };

            lbModes = new ListBox();
            lbModes.SetBounds(14, 76, 420, 330);
            lbModes.HorizontalScrollbar = true;
            lbModes.IntegralHeight = false;
            p.Controls.Add(lbModes);

            lvCheck = new ListView();
            lvCheck.SetBounds(446, 76, 404, 330);
            lvCheck.View = View.Details;
            lvCheck.FullRowSelect = true;
            lvCheck.GridLines = true;
            lvCheck.Columns.Add("分辨率", 105);
            lvCheck.Columns.Add("驱动刷新率", 110);
            lvCheck.Columns.Add("能否切换", 170);
            lvCheck.ShowItemToolTips = true;
            p.Controls.Add(lvCheck);

            btnOpenPanel = MakeButton(p, "打开显卡驱动设置", 14, 418, 170, 30);
            btnOpenPanel.Click += delegate { OpenGpuPanel(); };
            btnReport = MakeButton(p, "生成诊断报告", 192, 418, 130, 30);
            btnReport.Click += delegate { WriteReport(); };
            btnSetRestore = MakeButton(p, "把当前分辨率设为还原点", 330, 418, 210, 30);
            btnSetRestore.Click += delegate { SetRestorePoint(); };

            Label tip = new Label();
            tip.Text = "“能否切换”列显示系统的真实测试结果 —— 0 = 可用；-2 / -1 = 驱动里没有这个分辨率，去显卡驱动里加自定义分辨率。";
            tip.SetBounds(14, 456, 840, 40);
            tip.ForeColor = Color.FromArgb(110, 110, 110);
            p.Controls.Add(tip);
        }

        private void BuildTabSettings(TabPage p)
        {
            chkAutoStart = new CheckBox();
            chkAutoStart.Text = "开机自动启动（最小化到托盘）";
            chkAutoStart.SetBounds(18, 18, 400, 24);
            chkAutoStart.CheckedChanged += delegate { if (!syncingChecks) { cfg.AutoStart = chkAutoStart.Checked; ApplyAutoStart(cfg.AutoStart); cfg.Save(); } };
            p.Controls.Add(chkAutoStart);

            chkStartMin = new CheckBox();
            chkStartMin.Text = "启动时直接最小化到托盘";
            chkStartMin.SetBounds(18, 50, 400, 24);
            chkStartMin.CheckedChanged += delegate { if (!syncingChecks) { cfg.StartMinimized = chkStartMin.Checked; cfg.Save(); } };
            p.Controls.Add(chkStartMin);

            chkMinAfter = new CheckBox();
            chkMinAfter.Text = "切换分辨率后自动最小化窗口";
            chkMinAfter.SetBounds(18, 82, 400, 24);
            chkMinAfter.CheckedChanged += delegate { if (!syncingChecks) { cfg.MinimizeAfterApply = chkMinAfter.Checked; cfg.Save(); } };
            p.Controls.Add(chkMinAfter);

            Label l = new Label();
            l.Text = "恢复原始分辨率的热键";
            l.SetBounds(18, 126, 200, 22);
            p.Controls.Add(l);
            hkRestore = new HotkeyBox();
            hkRestore.SetBounds(220, 122, 140, 26);
            p.Controls.Add(hkRestore);
            Button btnSaveHk = MakeButton(p, "保存热键", 370, 122, 100, 26);
            btnSaveHk.Click += delegate
            {
                string t = hkRestore.GetHotkey().Text;
                cfg.RestoreHotkeyText = t;
                cfg.Save();
                RegisterAllHotkeys();
                SetStatus("恢复热键已设为 " + (t.Length == 0 ? "（无）" : t));
            };

            btnSaveSettings = MakeButton(p, "重新注册全部热键", 18, 162, 180, 30);
            btnSaveSettings.Click += delegate { RegisterAllHotkeys(); };

            Label tip = new Label();
            tip.Text = "配置文件位置：\r\n" + cfg.FilePath;
            tip.SetBounds(18, 210, 820, 40);
            tip.ForeColor = Color.FromArgb(110, 110, 110);
            p.Controls.Add(tip);

            MakeButton(p, "打开配置文件所在文件夹", 18, 256, 220, 30).Click += delegate
            {
                try { Process.Start("explorer.exe", "/select,\"" + cfg.FilePath + "\""); }
                catch (Exception) { }
            };
        }

        private void BuildTabHelp(TabPage p)
        {
            TextBox tb = new TextBox();
            tb.SetBounds(12, 12, 840, 510);
            tb.Multiline = true;
            tb.ReadOnly = true;
            tb.WordWrap = true;
            tb.ScrollBars = ScrollBars.Vertical;
            tb.BorderStyle = BorderStyle.None;
            tb.BackColor = Color.White;
            tb.Font = new Font("Microsoft YaHei UI", 9.5f);
            tb.Text = HelpText.Replace("\n", "\r\n");
            tb.TabStop = false;          // 只读框拿到焦点会整段反白，禁止它抢焦点
            tb.HideSelection = true;
            tb.Select(0, 0);
            p.Controls.Add(tb);
        }

        private const string HelpText =
            "【怎么用】\n" +
            "  双击右下角托盘图标，或打开本窗口，点一下配置 —— 分辨率立刻切换。\n" +
            "  热键：Ctrl+Alt+1 / 2 / 3 / 4 直接切换，Ctrl+Alt+0 回到原来的分辨率。\n" +
            "  切换是临时的，不会改注册表，重启电脑自动回到原来的分辨率，放心用。\n" +
            "\n" +
            "【切到 4:3 后两边有黑边？】\n" +
            "  分辨率其实已经切过去了，但显卡还要决定“缩放方式”。A 卡设一次就永久有效：\n" +
            "  AMD Software → 设置 → 显示器 → GPU 缩放 → 缩放模式选“全屏”。\n" +
            "  显示器 OSD 菜单里的“画面比例”也设成“全屏 / 16:9”，不要设“4:3 / 自动”。\n" +
            "  设完再切 1600x1200 就是铺满全屏的真实拉伸。\n" +
            "\n" +
            "【提示“不支持”怎么办】\n" +
            "  说明显卡驱动里没有这个分辨率，先加一个自定义分辨率：\n" +
            "  AMD Software → 设置 → 显示器 → 自定义分辨率 → 新建 1600x1200 @ 60Hz。\n" +
            "  加好后回到本工具点“全部检测一次”，状态变成“可用”就能切了。\n" +
            "  嫌麻烦也可以直接用 1280x960，同样是 4:3，多数驱动自带。\n" +
            "\n" +
            "【打游戏的小提示】\n" +
            "  · 独占全屏的游戏以游戏内分辨率为准 —— 游戏里也选 1600x1200，然后靠上面的\n" +
            "    GPU 缩放把它拉满。\n" +
            "  · 无边框 / 窗口化游戏跟着桌面走 —— 所以先用本工具把桌面切成 4:3，再进游戏。\n" +
            "  · 建议进游戏前切换，不要在游戏全屏时切，个别游戏会黑屏一下。\n" +
            "\n" +
            "【命令行（可选）】\n" +
            "  ResoStretch.exe list              列出所有显示器和可用分辨率\n" +
            "  ResoStretch.exe apply 1600x1200   直接切换\n" +
            "  ResoStretch.exe restore           恢复原始分辨率\n" +
            "  ResoStretch.exe diag              生成诊断报告\n";

        // ---------------- 托盘 ----------------
        private void BuildTray()
        {
            trayMenu = new ContextMenuStrip();
            tray = new NotifyIcon();
            tray.Icon = this.Icon;
            tray.Text = "ResoStretch";
            tray.Visible = true;
            tray.ContextMenuStrip = trayMenu;
            tray.DoubleClick += delegate { ShowMain(); };
        }

        private void RebuildTrayMenu()
        {
            trayMenu.Items.Clear();
            for (int i = 0; i < cfg.Profiles.Count; i++)
            {
                Profile p = cfg.Profiles[i];
                string label = p.Name + "   (" + p.ResText +
                               (p.Hz > 0 ? "@" + p.Hz.ToString() : "@自动") + ")";
                if (!string.IsNullOrEmpty(p.HotkeyText)) label += "   " + p.HotkeyText;
                ToolStripMenuItem mi = new ToolStripMenuItem(label);
                Profile captured = p;
                mi.Click += delegate { Profile target = captured; ApplyProfile(target); };
                trayMenu.Items.Add(mi);
            }
            trayMenu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem restore = new ToolStripMenuItem("恢复原始分辨率");
            if (!string.IsNullOrEmpty(cfg.RestoreHotkeyText)) restore.Text += "   " + cfg.RestoreHotkeyText;
            restore.Click += delegate { RestoreOriginal(); };
            trayMenu.Items.Add(restore);

            trayMenu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem show = new ToolStripMenuItem("显示主窗口");
            show.Click += delegate { ShowMain(); };
            trayMenu.Items.Add(show);
            ToolStripMenuItem quit = new ToolStripMenuItem("退出");
            quit.Click += delegate { reallyExit = true; Close(); };
            trayMenu.Items.Add(quit);
        }

        private void ShowMain()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
        }

        // ---------------- 数据刷新 ----------------
        private void LoadDisplays()
        {
            cbDisplay.Items.Clear();
            List<DisplayInfo> displays = DisplayManager.GetDisplays();
            int sel = 0;
            for (int i = 0; i < displays.Count; i++)
            {
                cbDisplay.Items.Add(displays[i]);
                if (!string.IsNullOrEmpty(cfg.DisplayDevice) &&
                    string.Equals(displays[i].DeviceName, cfg.DisplayDevice, StringComparison.OrdinalIgnoreCase))
                    sel = i;
            }
            if (cbDisplay.Items.Count > 0) cbDisplay.SelectedIndex = sel;
        }

        private string TargetDevice()
        {
            DisplayInfo d = cbDisplay.SelectedItem as DisplayInfo;
            if (d == null) return null;
            // 主屏时传 null 最稳
            if (d.Primary) return null;
            return d.DeviceName;
        }

        private void OnDisplayChanged()
        {
            if (syncingChecks) return;
            DisplayInfo d = cbDisplay.SelectedItem as DisplayInfo;
            if (d != null) { cfg.DisplayDevice = d.Primary ? "" : d.DeviceName; cfg.Save(); }
            FillModeList();
            UpdateCurrentLabel();
        }

        private void FillModeList()
        {
            lbModes.BeginUpdate();
            lbModes.Items.Clear();
            DisplayInfo d = cbDisplay.SelectedItem as DisplayInfo;
            string dev = d == null ? null : (d.Primary ? null : d.DeviceName);
            List<ModeInfo> modes = DisplayManager.GetModes(dev);
            for (int i = 0; i < modes.Count; i++)
                lbModes.Items.Add(modes[i].ToString() + "   " + modes[i].Aspect);
            lbModes.EndUpdate();
            SetStatus("该显示器共 " + modes.Count.ToString() + " 个模式");
        }

        private static readonly uint[] CheckW = new uint[] { 1600, 1280, 1920, 1400, 1152, 1024, 800, 640 };
        private static readonly uint[] CheckH = new uint[] { 1200, 960, 1440, 1050, 864, 768, 600, 480 };

        private void RunCheck43()
        {
            lvCheck.BeginUpdate();
            lvCheck.Items.Clear();
            string dev = TargetDevice();
            for (int i = 0; i < CheckW.Length; i++)
            {
                uint w = CheckW[i], h = CheckH[i];
                ModeInfo m = DisplayManager.Resolve(w, h, 0, dev);
                int code = DisplayManager.Test(w, h, 0, dev);
                ListViewItem it = new ListViewItem(w.ToString() + "x" + h.ToString());
                it.SubItems.Add(m == null ? "（无）" : m.Frequency.ToString() + " Hz");
                if (code == 0)
                {
                    it.SubItems.Add("✔ 可用");
                    it.ForeColor = Color.FromArgb(0, 130, 60);
                }
                else
                {
                    it.SubItems.Add("✘ 不支持 (" + code.ToString() + ")");
                    it.ForeColor = Color.FromArgb(190, 60, 40);
                    it.ToolTipText = Native.Describe(code);
                }
                lvCheck.Items.Add(it);
            }
            lvCheck.EndUpdate();
            SetStatus("检测完成。0 = 可用；-2/-1 = 需要去显卡驱动里添加自定义分辨率。");
        }

        private void UpdateCurrentLabel()
        {
            DisplayInfo d = cbDisplay.SelectedItem as DisplayInfo;
            string dev = d == null ? null : (d.Primary ? null : d.DeviceName);
            ModeInfo cur = DisplayManager.GetCurrent(dev);
            if (cur == null) { lblCurrent.Text = "当前模式：读取失败"; return; }
            string extra = cur.Aspect == "4:3" ? "   ← 当前是 4:3（拉伸中）" : "";
            lblCurrent.Text = "当前模式：" + cur.ToString() + "   " + cur.Aspect + extra;
        }

        private void RefreshProfileList()
        {
            lv.BeginUpdate();
            lv.Items.Clear();
            string dev = TargetDevice();
            for (int i = 0; i < cfg.Profiles.Count; i++)
            {
                Profile p = cfg.Profiles[i];
                int code = DisplayManager.Test(p.W, p.H, p.Hz, dev);

                ListViewItem it = new ListViewItem(p.Name);
                it.SubItems.Add(p.ResText);
                it.SubItems.Add(p.Hz == 0 ? "自动" : p.Hz.ToString() + " Hz");
                it.SubItems.Add(ModeInfo.DescribeAspect(p.W, p.H));
                it.SubItems.Add(p.HotkeyText);
                if (code == 0) { it.SubItems.Add("✔ 可用"); it.ForeColor = Color.FromArgb(0, 120, 55); }
                else { it.SubItems.Add("✘ 不支持"); it.ForeColor = Color.FromArgb(200, 60, 40); it.ToolTipText = Native.Describe(code); }
                it.Tag = p;
                lv.Items.Add(it);
            }
            lv.EndUpdate();
            if (lv.Items.Count > 0 && lv.SelectedIndices.Count == 0) lv.Items[0].Selected = true;
            RebuildTrayMenu();
        }

        private void SetStatus(string s)
        {
            lblStatus.Text = s;
        }

        // ---------------- 热键 ----------------
        private void RegisterAllHotkeys()
        {
            UnregisterAllHotkeys();
            int ok = 0, fail = 0;
            StringBuilder fails = new StringBuilder();
            for (int i = 0; i < cfg.Profiles.Count && i < 300; i++)
            {
                Hotkey k = cfg.Profiles[i].Key;
                if (k.IsEmpty) continue;
                if (Native.RegisterHotKey(Handle, 1000 + i, k.Mods, k.Vk)) ok++;
                else { fail++; fails.Append(k.Text + "  "); }
            }
            Hotkey rk = cfg.RestoreKey;
            if (!rk.IsEmpty)
            {
                if (Native.RegisterHotKey(Handle, 2000, rk.Mods, rk.Vk)) ok++;
                else { fail++; fails.Append(rk.Text + "  "); }
            }
            if (fail == 0) SetStatus("已注册 " + ok.ToString() + " 个全局热键。");
            else SetStatus("已注册 " + ok.ToString() + " 个热键，" + fail.ToString() + " 个被占用：" + fails.ToString());
        }

        private void UnregisterAllHotkeys()
        {
            for (int i = 0; i < cfg.Profiles.Count && i < 300; i++)
            {
                try { Native.UnregisterHotKey(Handle, 1000 + i); }
                catch (Exception) { }
            }
            try { Native.UnregisterHotKey(Handle, 2000); }
            catch (Exception) { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (cfg != null) RegisterAllHotkeys();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY)
            {
                long id = m.WParam.ToInt64();
                if (id == 2000) { RestoreOriginal(); return; }
                if (id >= 1000 && id < 1300)
                {
                    int idx = (int)(id - 1000);
                    if (idx >= 0 && idx < cfg.Profiles.Count) ApplyProfile(cfg.Profiles[idx]);
                    return;
                }
            }
            if (m.Msg == Native.WM_DISPLAYCHANGE)
            {
                try { UpdateCurrentLabel(); RefreshProfileList(); }
                catch (Exception) { }
            }
            base.WndProc(ref m);
        }

        // ---------------- 核心动作 ----------------
        private void ApplySelected()
        {
            if (lv.SelectedItems.Count == 0) { SetStatus("先选一个配置。"); return; }
            Profile p = lv.SelectedItems[0].Tag as Profile;
            if (p != null) ApplyProfile(p);
        }

        private void ApplyProfile(Profile p)
        {
            // 首次切换前记录还原点
            if (cfg.RestoreW == 0)
            {
                ModeInfo cur = DisplayManager.GetCurrent(TargetDevice());
                if (cur != null)
                {
                    cfg.RestoreW = cur.Width; cfg.RestoreH = cur.Height; cfg.RestoreHz = cur.Frequency;
                    cfg.Save();
                }
            }

            string detail;
            int code = DisplayManager.Apply(p.W, p.H, p.Hz, TargetDevice(), p.Persist, out detail);
            if (code == 0)
            {
                ModeInfo now = DisplayManager.GetCurrent(TargetDevice());
                string nowText = now == null ? "" : ("  实际: " + now.ToString());
                SetStatus("已切换到 " + p.Name + "  (" + p.ResText + ")" + nowText);
                Notify("已切换到 " + p.ResText + (p.Hz == 0 ? "" : " @" + p.Hz.ToString() + "Hz") + nowText,
                       p.Name);
                UpdateCurrentLabel();
                if (cfg.MinimizeAfterApply && Visible) Hide();
            }
            else
            {
                string msg = "切换到 " + p.ResText + " 失败。\r\n\r\n"
                           + "返回码：" + code.ToString() + "\r\n"
                           + Native.Describe(code) + "\r\n\r\n"
                           + "如果提示“不支持”：说明显卡驱动里没有这个分辨率。\r\n"
                           + "请到显卡驱动里添加自定义分辨率（见“帮助”页第四节），\r\n"
                           + "或者先用 1280x960 试试。";
                SetStatus("切换失败：" + Native.Describe(code));
                MessageBox.Show(this, msg, "切换失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RestoreOriginal()
        {
            if (cfg.RestoreW == 0)
            {
                MessageBox.Show(this, "还没有记录原始分辨率。\r\n请先在“诊断”页点“把当前分辨率设为还原点”。",
                                "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string detail;
            int code = DisplayManager.Apply(cfg.RestoreW, cfg.RestoreH, cfg.RestoreHz, TargetDevice(), false, out detail);
            if (code == 0)
            {
                SetStatus("已恢复原始分辨率 " + cfg.RestoreW.ToString() + "x" + cfg.RestoreH.ToString());
                Notify("已恢复原始分辨率 " + cfg.RestoreW.ToString() + "x" + cfg.RestoreH.ToString(), "ResoStretch");
                UpdateCurrentLabel();
                RefreshProfileList();
            }
            else
            {
                MessageBox.Show(this, "恢复失败：" + Native.Describe(code), "提示",
                                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void SetRestorePoint()
        {
            ModeInfo cur = DisplayManager.GetCurrent(TargetDevice());
            if (cur == null) return;
            cfg.RestoreW = cur.Width; cfg.RestoreH = cur.Height; cfg.RestoreHz = cur.Frequency;
            cfg.Save();
            SetStatus("还原点已设为 " + cur.ToString());
        }

        private void Notify(string title, string text)
        {
            try
            {
                if (text != null && text.Length > 60) text = text.Substring(0, 60);
                tray.ShowBalloonTip(2500, title, text, ToolTipIcon.Info);
            }
            catch (Exception) { }
        }

        private void OpenGpuPanel()
        {
            string[] candidates = new string[]
            {
                @"C:\Program Files\AMD\CNext\CNext\RadeonSoftware.exe",
                @"C:\Program Files\AMD\CNext\CNext\RadeonSettings.exe",
                @"C:\Program Files (x86)\AMD\CNext\CNext\RadeonSoftware.exe",
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                try
                {
                    if (File.Exists(candidates[i])) { Process.Start(candidates[i]); return; }
                }
                catch (Exception) { }
            }
            try { Process.Start("ms-settings:display"); }
            catch (Exception) { }
        }

        private void WriteReport()
        {
            try
            {
                string text = Diagnostics.Build(cfg);
                string path = Path.Combine(Path.GetDirectoryName(cfg.FilePath), "诊断报告.txt");
                File.WriteAllText(path, text, new UTF8Encoding(true));
                SetStatus("诊断报告已保存：" + path);
                if (MessageBox.Show(this, "诊断报告已保存到：\r\n" + path + "\r\n\r\n现在打开看看吗？",
                                    "完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    Process.Start("notepad.exe", "\"" + path + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ---------------- 配置管理 ----------------
        private void OnAdd(object sender, EventArgs e)
        {
            Profile seed = new Profile();
            seed.Name = "新配置";
            seed.W = 1600; seed.H = 1200; seed.Hz = 0;
            using (ProfileDialog dlg = new ProfileDialog(seed, true))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                cfg.Profiles.Add(dlg.Result);
            }
            cfg.Save();
            RefreshProfileList();
            RegisterAllHotkeys();
            lv.Items[lv.Items.Count - 1].Selected = true;
        }

        private void OnEdit(object sender, EventArgs e)
        {
            if (lv.SelectedItems.Count == 0) return;
            Profile p = lv.SelectedItems[0].Tag as Profile;
            if (p == null) return;
            int idx = cfg.Profiles.IndexOf(p);
            using (ProfileDialog dlg = new ProfileDialog(p, false))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                cfg.Profiles[idx] = dlg.Result;
            }
            cfg.Save();
            RefreshProfileList();
            RegisterAllHotkeys();
            lv.Items[idx].Selected = true;
        }

        private void OnDelete(object sender, EventArgs e)
        {
            if (lv.SelectedItems.Count == 0) return;
            Profile p = lv.SelectedItems[0].Tag as Profile;
            if (p == null) return;
            if (MessageBox.Show(this, "删除配置“" + p.Name + "”？", "确认",
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            int idx = cfg.Profiles.IndexOf(p);
            cfg.Profiles.Remove(p);
            cfg.Save();
            RefreshProfileList();
            RegisterAllHotkeys();
            if (lv.Items.Count > 0) lv.Items[Math.Min(idx, lv.Items.Count - 1)].Selected = true;
        }

        private void MoveProfile(int delta)
        {
            if (lv.SelectedItems.Count == 0) return;
            Profile p = lv.SelectedItems[0].Tag as Profile;
            int idx = cfg.Profiles.IndexOf(p);
            int ni = idx + delta;
            if (ni < 0 || ni >= cfg.Profiles.Count) return;
            cfg.Profiles.RemoveAt(idx);
            cfg.Profiles.Insert(ni, p);
            cfg.Save();
            RefreshProfileList();
            RegisterAllHotkeys();
            lv.Items[ni].Selected = true;
        }

        private void OnProfileListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { ApplySelected(); e.Handled = true; }
            else if (e.KeyCode == Keys.F2) { OnEdit(sender, EventArgs.Empty); e.Handled = true; }
            else if (e.KeyCode == Keys.Delete) { OnDelete(sender, EventArgs.Empty); e.Handled = true; }
        }

        // ---------------- 设置 ----------------
        private void LoadSettingsUi()
        {
            syncingChecks = true;
            chkAutoStart.Checked = cfg.AutoStart;
            chkStartMin.Checked = cfg.StartMinimized;
            chkMinAfter.Checked = cfg.MinimizeAfterApply;
            hkRestore.SetHotkey(cfg.RestoreKey);
            syncingChecks = false;
        }

        private static void ApplyAutoStart(bool enable)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (k == null) return;
                    if (enable)
                        k.SetValue("ResoStretch", "\"" + Application.ExecutablePath + "\"");
                    else
                        k.DeleteValue("ResoStretch", false);
                }
            }
            catch (Exception) { }
        }

        // ---------------- 窗体事件 ----------------
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            FillModeList();
            if (cfg.StartMinimized)
            {
                Hide();
                Notify("ResoStretch 已在后台运行，热键可用", "ResoStretch");
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!reallyExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                Notify("已最小化到托盘，全局热键依然有效", "ResoStretch");
                return;
            }
            UnregisterAllHotkeys();
            cfg.Save();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            base.OnFormClosing(e);
        }
    }

    // ========================================================================
    //  图标
    // ========================================================================
    internal static class IconFactory
    {
        public static Icon Create()
        {
            try
            {
                Bitmap bmp = new Bitmap(32, 32);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(255, 26, 30, 38)))
                        g.FillRectangle(b, 0, 0, 32, 32);
                    using (Pen p = new Pen(Color.FromArgb(255, 255, 96, 64), 2.6f))
                        g.DrawRectangle(p, 7.5f, 5.5f, 17, 12.5f);
                    using (SolidBrush w = new SolidBrush(Color.FromArgb(255, 235, 235, 235)))
                    {
                        g.FillRectangle(w, 15, 19, 2, 5);
                        g.FillRectangle(w, 9, 25, 14, 2.4f);
                    }
                }
                IntPtr h = bmp.GetHicon();
                return Icon.FromHandle(h);
            }
            catch (Exception)
            {
                return SystemIcons.Application;
            }
        }
    }

    // ========================================================================
    //  入口
    // ========================================================================
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Native.EnableDpiAwareness();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args != null && args.Length > 0)
            {
                string cmd = args[0].TrimStart('-', '/').ToLowerInvariant();
                if (cmd != "tray" && cmd != "ui")
                {
                    int rc = Cli.Run(cmd, args);
                    Environment.ExitCode = rc;
                    return;
                }
            }

            bool created;
            using (Mutex mtx = new Mutex(true, "Local\\ResoStretch.SingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("ResoStretch 已经在运行了。\r\n请到右下角托盘图标里找它。",
                                    "ResoStretch", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.Run(new MainForm());
            }
        }
    }
}
