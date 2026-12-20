using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace KeyBlock
{
    static class Program
    {
        static Mutex _mutex;

        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            _mutex = new Mutex(true, "KeyBlockSingleInstance", out created);
            if (!created) return; // already running
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool tray = false;
            foreach (string a in args) if (a == "--tray") tray = true;
            Application.Run(new MainForm(tray));
        }
    }

    public class MainForm : Form
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WH_MOUSE_LL = 14;
        private const uint LLKHF_INJECTED = 0x10;
        private const uint LLMHF_INJECTED = 0x01;

        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
        private static HookProc _kbProc;
        private static HookProc _msProc;
        private static IntPtr _kbHook = IntPtr.Zero;
        private static IntPtr _msHook = IntPtr.Zero;
        public static volatile bool Blocking = false;       // keyboard
        public static volatile bool MouseBlocking = false;  // mouse

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public Point pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        private Label _status;
        private Button _toggle;
        private Label _msStatus;
        private Button _msToggle;
        private Button _allToggle;
        private Button _monitorToggle;
        private Label _remote;
        private NotifyIcon _tray;
        private bool _reallyClose = false;
        private bool _suppressFirstShow = false;
        private bool _trayTipShown = false;
        private Icon _iconOff;
        private Icon _iconOn;

        // remote control config (KeyBlock.ini next to the exe)
        private string _endpoint = "";
        private string _key = "";
        private volatile bool _devKbOff = false;
        private volatile bool _devMsOff = false;
        private readonly object _devLock = new object();
        private volatile string _remoteState = "未配置";

        public MainForm(bool startInTray)
        {
            _suppressFirstShow = startInTray;
            Text = "键盘鼠标屏蔽";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(60, 60);
            Size = new Size(330, 410);
            TopMost = true;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;

            _status = new Label();
            _status.Text = "键盘：未屏蔽";
            _status.Location = new Point(16, 12);
            _status.Size = new Size(300, 22);
            _status.Font = new Font("Microsoft YaHei UI", 10f);
            Controls.Add(_status);

            _toggle = new Button();
            _toggle.Text = "屏蔽本地键盘";
            _toggle.Location = new Point(16, 38);
            _toggle.Size = new Size(298, 42);
            _toggle.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            _toggle.Click += delegate { SetBlocking(!Blocking, true); };
            Controls.Add(_toggle);

            _msStatus = new Label();
            _msStatus.Text = "鼠标：未屏蔽";
            _msStatus.Location = new Point(16, 90);
            _msStatus.Size = new Size(300, 22);
            _msStatus.Font = new Font("Microsoft YaHei UI", 10f);
            Controls.Add(_msStatus);

            _msToggle = new Button();
            _msToggle.Text = "屏蔽本地鼠标";
            _msToggle.Location = new Point(16, 116);
            _msToggle.Size = new Size(298, 42);
            _msToggle.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            _msToggle.Click += delegate { SetMouseBlocking(!MouseBlocking, true); };
            Controls.Add(_msToggle);

            _allToggle = new Button();
            _allToggle.Text = "全部屏蔽（键盘 + 鼠标）";
            _allToggle.Location = new Point(16, 166);
            _allToggle.Size = new Size(298, 42);
            _allToggle.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            _allToggle.Click += delegate { SetAll(!(Blocking && MouseBlocking), true); };
            Controls.Add(_allToggle);

            _monitorToggle = new Button();
            _monitorToggle.Text = "关闭显示器";
            _monitorToggle.Location = new Point(16, 216);
            _monitorToggle.Size = new Size(298, 42);
            _monitorToggle.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
            _monitorToggle.Click += delegate { TurnOffMonitor(); };
            Controls.Add(_monitorToggle);

            _remote = new Label();
            _remote.Text = "远程：未配置";
            _remote.Location = new Point(16, 272);
            _remote.Size = new Size(300, 20);
            _remote.Font = new Font("Microsoft YaHei UI", 9f);
            _remote.ForeColor = Color.DimGray;
            Controls.Add(_remote);

            Label hint = new Label();
            hint.Text = "屏蔽只拦本机物理设备；Sunshine/Moonlight 串流输入不受影响。\r\n键盘鼠标都屏蔽时，用手机上的远程开关页恢复；Ctrl+Alt+Del 永远有效。\r\n点 X 缩到托盘。";
            hint.Location = new Point(16, 296);
            hint.Size = new Size(300, 66);
            hint.Font = new Font("Microsoft YaHei UI", 8.5f);
            hint.ForeColor = Color.DimGray;
            Controls.Add(hint);

            _iconOff = MakeTrayIcon(Color.FromArgb(64, 158, 92), false);
            _iconOn = MakeTrayIcon(Color.FromArgb(208, 56, 44), true);
            Icon = _iconOff;

            _tray = new NotifyIcon();
            _tray.Icon = _iconOff;
            _tray.Text = "键盘鼠标：未屏蔽";
            _tray.Visible = true;
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("切换键盘屏蔽", null, delegate { SetBlocking(!Blocking, true); });
            menu.Items.Add("切换鼠标屏蔽", null, delegate { SetMouseBlocking(!MouseBlocking, true); });
            menu.Items.Add("全部屏蔽 / 恢复", null, delegate { SetAll(!(Blocking && MouseBlocking), true); });
            menu.Items.Add("关闭显示器", null, delegate { TurnOffMonitor(); });
            menu.Items.Add("显示窗口", null, delegate { ShowWindow(); });
            menu.Items.Add("退出", null, delegate { _reallyClose = true; Close(); });
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += delegate { ShowWindow(); };

            LoadConfig();
            InstallHooks();
            // crash recovery: a previous run may have died with devices disabled
            try { int n; uint err; SetClassDevices(GUID_CLASS_KEYBOARD, true, out n, out err); SetClassDevices(GUID_CLASS_MOUSE, true, out n, out err); LogDev("startup recovery: force-enabled kb/mouse devices"); } catch { }
            StartPipeServer();
            StartRemotePoll();
            RefreshUi();
            FormClosing += delegate (object s, FormClosingEventArgs e)
            {
                if (!_reallyClose)
                {
                    e.Cancel = true;
                    Hide();
                    if (!_trayTipShown)
                    {
                        _trayTipShown = true;
                        _tray.ShowBalloonTip(2500, "键盘鼠标屏蔽", "已缩到托盘，程序还在运行。右键托盘图标可以退出。", ToolTipIcon.Info);
                    }
                    return;
                }
                try { int n; uint err; SetClassDevices(GUID_CLASS_KEYBOARD, true, out n, out err); SetClassDevices(GUID_CLASS_MOUSE, true, out n, out err); LogDev("exit: devices restored"); } catch { }
                if (_kbHook != IntPtr.Zero) UnhookWindowsHookEx(_kbHook);
                if (_msHook != IntPtr.Zero) UnhookWindowsHookEx(_msHook);
                _tray.Visible = false;
            };
        }

        private void ShowWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        // With --tray (autostart), swallow the very first show so no window ever pops up.
        protected override void SetVisibleCore(bool value)
        {
            if (_suppressFirstShow)
            {
                _suppressFirstShow = false;
                value = false;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized) Hide();
        }

        private void LoadConfig()
        {
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "KeyBlock.ini");
                if (!File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string t = line.Trim();
                    if (t.StartsWith("ENDPOINT=")) _endpoint = t.Substring(9).Trim();
                    else if (t.StartsWith("KEY=")) _key = t.Substring(4).Trim();
                }
                if (_endpoint.Length > 0 && _key.Length > 0) _remoteState = "连接中…";
            }
            catch { }
        }

        private void InstallHooks()
        {
            _kbProc = KbHookCallback;
            _msProc = MsHookCallback;
            using (Process cur = Process.GetCurrentProcess())
            using (ProcessModule mod = cur.MainModule)
            {
                IntPtr h = GetModuleHandle(mod.ModuleName);
                _kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, h, 0);
                _msHook = SetWindowsHookEx(WH_MOUSE_LL, _msProc, h, 0);
            }
        }

        private static IntPtr KbHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && Blocking)
            {
                KBDLLHOOKSTRUCT kb = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                if ((kb.flags & LLKHF_INJECTED) == 0)
                {
                    return (IntPtr)1; // swallow physical keystroke
                }
            }
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        private static IntPtr MsHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && MouseBlocking)
            {
                MSLLHOOKSTRUCT ms = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                if ((ms.flags & LLMHF_INJECTED) == 0)
                {
                    return (IntPtr)1; // swallow physical mouse event (move/buttons/wheel)
                }
            }
            return CallNextHookEx(_msHook, nCode, wParam, lParam);
        }

        public void SetBlocking(bool on, bool pushRemote)
        {
            Blocking = on;
            ApplyDevices();
            if (pushRemote) PushRemote("{\"kb\":" + (on ? "true" : "false") + "}");
            RefreshUi();
        }

        public void SetMouseBlocking(bool on, bool pushRemote)
        {
            MouseBlocking = on;
            ApplyDevices();
            if (pushRemote) PushRemote("{\"mouse\":" + (on ? "true" : "false") + "}");
            RefreshUi();
        }

        public void SetAll(bool on, bool pushRemote)
        {
            Blocking = on;
            MouseBlocking = on;
            ApplyDevices();
            if (pushRemote) PushRemote("{\"kb\":" + (on ? "true" : "false") + ",\"mouse\":" + (on ? "true" : "false") + "}");
            RefreshUi();
        }

        // ---- one-shot action: turn the physical monitor(s) off (PC stays awake) ----
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        public void TurnOffMonitor()
        {
            // Must run on the UI thread: the broadcast only reaches the interactive desktop from there.
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(TurnOffMonitor)); return; }
                catch { /* handle not ready yet: fall through and send from this thread */ }
            }
            try
            {
                IntPtr result;
                // HWND_BROADCAST=0xFFFF, WM_SYSCOMMAND=0x0112, SC_MONITORPOWER=0xF170, lParam 2 = power off
                SendMessageTimeout((IntPtr)65535, 274, (IntPtr)61808, (IntPtr)2, 2, 2000, out result);
                LogDev("monitor off sent");
            }
            catch (Exception ex) { LogDev("monitor off failed: " + ex.Message); }
        }

        private void RefreshUi()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(RefreshUi));
                return;
            }
            _status.Text = Blocking ? (_devKbOff ? "键盘：已屏蔽（设备已禁用）" : "键盘：已屏蔽（本地键盘无反应）") : "键盘：未屏蔽";
            _status.ForeColor = Blocking ? Color.Firebrick : Color.ForestGreen;
            _toggle.Text = Blocking ? "恢复本地键盘" : "屏蔽本地键盘";
            _msStatus.Text = MouseBlocking ? (_devMsOff ? "鼠标：已屏蔽（设备已禁用）" : "鼠标：已屏蔽（本地鼠标无反应）") : "鼠标：未屏蔽";
            _msStatus.ForeColor = MouseBlocking ? Color.Firebrick : Color.ForestGreen;
            _msToggle.Text = MouseBlocking ? "恢复本地鼠标" : "屏蔽本地鼠标";
            _allToggle.Text = (Blocking && MouseBlocking) ? "全部恢复" : "全部屏蔽（键盘 + 鼠标）";
            _remote.Text = "远程：" + _remoteState;
            bool any = Blocking || MouseBlocking;
            _tray.Text = "键盘" + (Blocking ? "已屏蔽" : "未屏蔽") + " / 鼠标" + (MouseBlocking ? "已屏蔽" : "未屏蔽");
            _tray.Icon = any ? _iconOn : _iconOff;
            Icon = any ? _iconOn : _iconOff;
        }

        // ---- device-level blocking: disable the physical devices in the driver layer ----
        private static readonly Guid GUID_CLASS_KEYBOARD = new Guid("{4D36E96B-E325-11CE-BFC1-08002BE10318}");
        private static readonly Guid GUID_CLASS_MOUSE = new Guid("{4D36E96F-E325-11CE-BFC1-08002BE10318}");
        private const uint DIGCF_PRESENT = 0x00000002;
        private const uint CM_DISABLE_PERSIST = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVINFO_DATA
        {
            public uint cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public UIntPtr Reserved;
        }

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string enumerator, IntPtr hwndParent, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);
        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInstanceId(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, StringBuilder deviceInstanceId, uint deviceInstanceIdSize, out uint requiredSize);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);
        [DllImport("cfgmgr32.dll")]
        private static extern uint CM_Disable_DevNode(uint devInst, uint flags);
        [DllImport("cfgmgr32.dll")]
        private static extern uint CM_Enable_DevNode(uint devInst, uint flags);

        private static void LogDev(string msg)
        {
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "KeyBlock.log");
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + msg + "\r\n", Encoding.UTF8);
            }
            catch { }
        }

        // Enables/disables every present device of a class, except virtual/streaming ones.
        private static bool SetClassDevices(Guid cls, bool enable, out int count, out uint lastErr)
        {
            count = 0; lastErr = 0;
            IntPtr set = SetupDiGetClassDevs(ref cls, null, IntPtr.Zero, DIGCF_PRESENT);
            if (set == new IntPtr(-1)) { lastErr = 0xFFFF; return false; }
            try
            {
                uint i = 0;
                while (true)
                {
                    SP_DEVINFO_DATA d = new SP_DEVINFO_DATA();
                    d.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
                    if (!SetupDiEnumDeviceInfo(set, i, ref d)) break;
                    i++;
                    StringBuilder sb = new StringBuilder(512);
                    uint req;
                    string id = "";
                    if (SetupDiGetDeviceInstanceId(set, ref d, sb, (uint)sb.Capacity, out req)) id = sb.ToString();
                    string up = id.ToUpperInvariant();
                    if (up.StartsWith("ROOT\\") || up.Contains("VIRTUAL") || up.Contains("VIGEM") || up.Contains("SUNSHINE")) continue;
                    uint cr = enable ? CM_Enable_DevNode(d.DevInst, 0) : CM_Disable_DevNode(d.DevInst, CM_DISABLE_PERSIST);
                    if (cr == 0) count++; else lastErr = cr;
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return count > 0;
        }

        // Drives the driver-layer state toward the hook state. Safe to call repeatedly.
        private void ApplyDevices()
        {
            lock (_devLock)
            {
                try
                {
                    if (Blocking && !_devKbOff)
                    {
                        int n; uint err;
                        if (SetClassDevices(GUID_CLASS_KEYBOARD, false, out n, out err)) { _devKbOff = true; LogDev("KB devices DISABLED x" + n); }
                        else LogDev("KB disable FAILED lastCR=" + err);
                    }
                    else if (!Blocking && _devKbOff)
                    {
                        int n; uint err;
                        if (SetClassDevices(GUID_CLASS_KEYBOARD, true, out n, out err)) { _devKbOff = false; LogDev("KB devices ENABLED x" + n); }
                        else LogDev("KB enable FAILED lastCR=" + err);
                    }
                    if (MouseBlocking && !_devMsOff)
                    {
                        int n; uint err;
                        if (SetClassDevices(GUID_CLASS_MOUSE, false, out n, out err)) { _devMsOff = true; LogDev("MS devices DISABLED x" + n); }
                        else LogDev("MS disable FAILED lastCR=" + err);
                    }
                    else if (!MouseBlocking && _devMsOff)
                    {
                        int n; uint err;
                        if (SetClassDevices(GUID_CLASS_MOUSE, true, out n, out err)) { _devMsOff = false; LogDev("MS devices ENABLED x" + n); }
                        else LogDev("MS enable FAILED lastCR=" + err);
                    }
                }
                catch (Exception ex) { LogDev("ApplyDevices EX " + ex.Message); }
            }
        }

        // ---- remote control: the web variable is the source of truth ----

        // ---- remote sync via WebSocket push (server pushes state changes; no polling) ----
        private volatile Stream _wsStream;
        private readonly object _wsSendLock = new object();
        private volatile int _wsSession = 0;

        private void StartRemotePoll()
        {
            if (_endpoint.Length == 0 || _key.Length == 0) return;
            Thread t = new Thread(RemoteWsLoop);
            t.IsBackground = true;
            t.Start();
        }

        private void RemoteWsLoop()
        {
            int backoff = 1000;
            int fails = 0;
            while (!_reallyClose)
            {
                try
                {
                    RunWsSession();
                    backoff = 1000;
                    fails = 0;
                }
                catch (Exception ex)
                {
                    fails++;
                    LogDev("WS session ended: " + ex.Message);
                    if (fails >= 3) { _remoteState = "连接失败，保留当前状态"; RefreshUi(); }
                }
                if (_reallyClose) break;
                Thread.Sleep(backoff);
                backoff = Math.Min(backoff * 2, 30000);
            }
        }

        private void ApplyRemoteState(string body)
        {
            bool kb = body.Contains("\"kb\":true");
            bool ms = body.Contains("\"mouse\":true");
            if (kb != Blocking) SetBlocking(kb, false);
            if (ms != MouseBlocking) SetMouseBlocking(ms, false);
            RefreshUi();
        }

        // One WebSocket session: connect, handshake, then read frames until the connection dies.
        private void RunWsSession()
        {
            Uri uri = new Uri(_endpoint.TrimEnd('/'));
            string host = uri.Host;
            int port = uri.Port > 0 ? uri.Port : 443;
            bool tls = uri.Scheme == "https" || uri.Scheme == "wss";
            int session = ++_wsSession;
            using (TcpClient tcp = new TcpClient())
            {
                tcp.Connect(host, port);
                Stream stream = tcp.GetStream();
                if (tls)
                {
                    SslStream ssl = new SslStream(stream, false);
                    ssl.AuthenticateAsClient(host);
                    stream = ssl;
                }
                stream.ReadTimeout = 70000;
                stream.WriteTimeout = 10000;

                // HTTP Upgrade handshake
                byte[] keyBytes = new byte[16];
                using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider()) { rng.GetBytes(keyBytes); }
                string req =
                    "GET /ws HTTP/1.1\r\n" +
                    "Host: " + host + "\r\n" +
                    "Upgrade: websocket\r\n" +
                    "Connection: Upgrade\r\n" +
                    "Sec-WebSocket-Key: " + Convert.ToBase64String(keyBytes) + "\r\n" +
                    "Sec-WebSocket-Version: 13\r\n" +
                    "X-Key: " + _key + "\r\n\r\n";
                byte[] reqBytes = Encoding.ASCII.GetBytes(req);
                stream.Write(reqBytes, 0, reqBytes.Length);
                stream.Flush();
                string headers = ReadHttpHeaders(stream);
                if (!headers.Contains("101")) throw new IOException("WS handshake failed: " + FirstLine(headers));

                _wsStream = stream;
                _remoteState = "已连接（实时推送）";
                RefreshUi();
                LogDev("WS connected");
                Thread hb = new Thread(delegate () { WsHeartbeat(session); });
                hb.IsBackground = true;
                hb.Start();
                try
                {
                    WsReadLoop(stream);
                }
                finally
                {
                    _wsStream = null;
                }
            }
        }

        private void WsHeartbeat(int session)
        {
            while (!_reallyClose && session == _wsSession && _wsStream != null)
            {
                Thread.Sleep(25000);
                if (_reallyClose || session != _wsSession || _wsStream == null) break;
                try { SendWsFrame(0x1, Encoding.UTF8.GetBytes("ping")); }
                catch { break; }
            }
        }

        private void WsReadLoop(Stream stream)
        {
            MemoryStream payload = new MemoryStream();
            while (!_reallyClose)
            {
                byte[] h = ReadExact(stream, 2);
                bool fin = (h[0] & 0x80) != 0;
                int opcode = h[0] & 0x0F;
                bool masked = (h[1] & 0x80) != 0;
                long len = h[1] & 0x7F;
                if (len == 126) { byte[] e = ReadExact(stream, 2); len = (e[0] << 8) | e[1]; }
                else if (len == 127)
                {
                    byte[] e = ReadExact(stream, 8);
                    len = 0;
                    for (int i = 0; i < 8; i++) len = (len << 8) | e[i];
                }
                if (len < 0 || len > 1048576) throw new IOException("WS frame too large");
                byte[] mask = masked ? ReadExact(stream, 4) : null;
                byte[] data = ReadExact(stream, (int)len);
                if (masked) for (int i = 0; i < data.Length; i++) data[i] = (byte)(data[i] ^ mask[i % 4]);
                if (opcode == 0x8) throw new IOException("WS closed by server");
                if (opcode == 0x9) { SendWsFrame(0xA, data); continue; }
                if (opcode == 0xA) continue;
                if (opcode == 0x1 || opcode == 0x2 || opcode == 0x0)
                {
                    payload.Write(data, 0, data.Length);
                    if (fin)
                    {
                        string body = Encoding.UTF8.GetString(payload.ToArray());
                        payload.SetLength(0);
                        if (body.Contains("\"action\":\"monitor_off\"")) { LogDev("WS: monitor_off command received"); TurnOffMonitor(); }
                        else if (body.Contains("\"kb\"")) ApplyRemoteState(body);
                    }
                }
            }
        }

        private void SendWsFrame(byte opcode, byte[] payload)
        {
            Stream s = _wsStream;
            if (s == null) throw new IOException("WS not connected");
            lock (_wsSendLock)
            {
                byte[] mask = new byte[4];
                using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider()) { rng.GetBytes(mask); }
                MemoryStream ms = new MemoryStream();
                ms.WriteByte((byte)(0x80 | opcode));
                if (payload.Length < 126) { ms.WriteByte((byte)(0x80 | payload.Length)); }
                else if (payload.Length <= 65535)
                {
                    ms.WriteByte(0x80 | 126);
                    ms.WriteByte((byte)(payload.Length >> 8));
                    ms.WriteByte((byte)(payload.Length & 0xFF));
                }
                else
                {
                    ms.WriteByte(0x80 | 127);
                    for (int i = 7; i >= 0; i--) ms.WriteByte((byte)(payload.Length >> (8 * i)));
                }
                ms.Write(mask, 0, 4);
                for (int i = 0; i < payload.Length; i++) ms.WriteByte((byte)(payload[i] ^ mask[i % 4]));
                byte[] frame = ms.ToArray();
                s.Write(frame, 0, frame.Length);
                s.Flush();
            }
        }

        private static byte[] ReadExact(Stream s, int n)
        {
            byte[] buf = new byte[n];
            int off = 0;
            while (off < n)
            {
                int r = s.Read(buf, off, n - off);
                if (r <= 0) throw new IOException("WS stream closed");
                off += r;
            }
            return buf;
        }

        private static string ReadHttpHeaders(Stream s)
        {
            MemoryStream ms = new MemoryStream();
            int matched = 0;
            byte[] end = { 13, 10, 13, 10 };
            while (ms.Length < 16384)
            {
                int b = s.ReadByte();
                if (b < 0) break;
                ms.WriteByte((byte)b);
                if (b == end[matched]) { matched++; if (matched == 4) break; }
                else matched = (b == 13) ? 1 : 0;
            }
            return Encoding.ASCII.GetString(ms.ToArray());
        }

        private static string FirstLine(string s)
        {
            int i = s.IndexOf('\r');
            return i >= 0 ? s.Substring(0, i) : s;
        }

        private void PushRemote(string json)
        {
            if (_endpoint.Length == 0 || _key.Length == 0) return;
            Thread t = new Thread(delegate ()
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(_endpoint.TrimEnd('/') + "/set");
                    req.Method = "POST";
                    req.Headers["X-Key"] = _key;
                    req.ContentType = "application/json";
                    req.Timeout = 2500;
                    byte[] data = Encoding.UTF8.GetBytes(json);
                    req.ContentLength = data.Length;
                    using (Stream s = req.GetRequestStream()) { s.Write(data, 0, data.Length); }
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse()) { }
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        private static Icon MakeTrayIcon(Color bg, bool blocked)
        {
            Bitmap bmp = new Bitmap(32, 32);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush b = new SolidBrush(bg))
                {
                    g.FillEllipse(b, 1, 1, 30, 30);
                }
                using (SolidBrush w = new SolidBrush(Color.White))
                {
                    for (int i = 0; i < 4; i++)
                    {
                        g.FillRectangle(w, 8 + i * 5, 11, 3, 3);
                        g.FillRectangle(w, 8 + i * 5, 17, 3, 3);
                    }
                    g.FillRectangle(w, 10, 23, 12, 3);
                }
                if (blocked)
                {
                    using (Pen p = new Pen(Color.White, 4.5f))
                    {
                        g.DrawLine(p, 7, 25, 25, 7);
                    }
                    using (Pen p2 = new Pen(bg, 1.6f))
                    {
                        g.DrawEllipse(p2, 2.5f, 2.5f, 27, 27);
                    }
                }
            }
            return Icon.FromHandle(bmp.GetHicon());
        }

        private void StartPipeServer()
        {
            Thread t = new Thread(delegate ()
            {
                while (true)
                {
                    try
                    {
                        using (NamedPipeServerStream pipe = new NamedPipeServerStream("KeyBlockPipe", PipeDirection.InOut, 1))
                        {
                            pipe.WaitForConnection();
                            using (StreamReader sr = new StreamReader(pipe, Encoding.UTF8))
                            using (StreamWriter sw = new StreamWriter(pipe, Encoding.UTF8))
                            {
                                string cmd = sr.ReadLine();
                                string resp = StateString();
                                if (cmd == "ON" || cmd == "KBON") { SetBlocking(true, true); resp = "OK " + StateString(); }
                                else if (cmd == "OFF" || cmd == "KBOFF") { SetBlocking(false, true); resp = "OK " + StateString(); }
                                else if (cmd == "TOGGLE") { SetBlocking(!Blocking, true); resp = "OK " + StateString(); }
                                else if (cmd == "MSON") { SetMouseBlocking(true, true); resp = "OK " + StateString(); }
                                else if (cmd == "MSOFF") { SetMouseBlocking(false, true); resp = "OK " + StateString(); }
                                else if (cmd == "MSTOGGLE") { SetMouseBlocking(!MouseBlocking, true); resp = "OK " + StateString(); }
                                else if (cmd == "MONITOROFF") { TurnOffMonitor(); resp = "OK MONITOR_OFF " + StateString(); }
                                else if (cmd == "ALLON") { SetAll(true, true); resp = "OK " + StateString(); }
                                else if (cmd == "ALLOFF") { SetAll(false, true); resp = "OK " + StateString(); }
                                sw.WriteLine(resp);
                                sw.Flush();
                            }
                        }
                    }
                    catch { Thread.Sleep(300); }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private string StateString()
        {
            return "KB=" + (Blocking ? "ON" : "OFF") + " MOUSE=" + (MouseBlocking ? "ON" : "OFF")
                + " DEVKB=" + (_devKbOff ? "DISABLED" : "ENABLED") + " DEVMS=" + (_devMsOff ? "DISABLED" : "ENABLED");
        }
    }
}
