using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace KeyBlock
{
    static class Program
    {
        static Mutex _mutex;

        [STAThread]
        static void Main()
        {
            bool created;
            _mutex = new Mutex(true, "KeyBlockSingleInstance", out created);
            if (!created) return; // already running
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    public class MainForm : Form
    {
        private const int WH_KEYBOARD_LL = 13;
        private const uint LLKHF_INJECTED = 0x10;

        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
        private static HookProc _proc;
        private static IntPtr _hook = IntPtr.Zero;
        public static volatile bool Blocking = false;

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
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
        private NotifyIcon _tray;
        private bool _reallyClose = false;
        private bool _trayTipShown = false;
        private Icon _iconOff;
        private Icon _iconOn;

        public MainForm()
        {
            Text = "键盘屏蔽";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(60, 60);
            Size = new Size(320, 190);
            TopMost = true;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;

            _status = new Label();
            _status.Text = "状态：未屏蔽（本地键盘正常）";
            _status.Location = new Point(16, 14);
            _status.Size = new Size(290, 24);
            _status.Font = new Font("Microsoft YaHei UI", 10f);
            Controls.Add(_status);

            _toggle = new Button();
            _toggle.Text = "屏蔽本地键盘";
            _toggle.Location = new Point(16, 46);
            _toggle.Size = new Size(288, 52);
            _toggle.Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
            _toggle.Click += delegate { SetBlocking(!Blocking); };
            Controls.Add(_toggle);

            Label hint = new Label();
            hint.Text = "屏蔽只拦本机物理键盘；Sunshine/Moonlight 串流输入不受影响。\r\n鼠标照常可用，点按钮即可恢复；Ctrl+Alt+Del 永远有效。点 X 缩到托盘。";
            hint.Location = new Point(16, 108);
            hint.Size = new Size(290, 44);
            hint.Font = new Font("Microsoft YaHei UI", 8.5f);
            hint.ForeColor = Color.DimGray;
            Controls.Add(hint);

            _iconOff = MakeTrayIcon(Color.FromArgb(64, 158, 92), false);
            _iconOn = MakeTrayIcon(Color.FromArgb(208, 56, 44), true);
            Icon = _iconOff;

            _tray = new NotifyIcon();
            _tray.Icon = _iconOff;
            _tray.Text = "键盘屏蔽：未屏蔽";
            _tray.Visible = true;
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("切换屏蔽", null, delegate { SetBlocking(!Blocking); });
            menu.Items.Add("显示窗口", null, delegate { ShowWindow(); });
            menu.Items.Add("退出", null, delegate { _reallyClose = true; Close(); });
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += delegate { SetBlocking(!Blocking); };

            InstallHook();
            StartPipeServer();
            FormClosing += delegate (object s, FormClosingEventArgs e)
            {
                if (!_reallyClose)
                {
                    // 点 X 不退出，只缩到托盘
                    e.Cancel = true;
                    Hide();
                    if (!_trayTipShown)
                    {
                        _trayTipShown = true;
                        _tray.ShowBalloonTip(2500, "键盘屏蔽", "已缩到托盘，程序还在运行。右键托盘图标可以退出。", ToolTipIcon.Info);
                    }
                    return;
                }
                if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
                _tray.Visible = false;
            };
        }

        private void ShowWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized) Hide();
        }

        private void InstallHook()
        {
            _proc = HookCallback;
            using (Process cur = Process.GetCurrentProcess())
            using (ProcessModule mod = cur.MainModule)
            {
                _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(mod.ModuleName), 0);
            }
        }

        private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && Blocking)
            {
                KBDLLHOOKSTRUCT kb = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                bool injected = (kb.flags & LLKHF_INJECTED) != 0;
                if (!injected)
                {
                    return (IntPtr)1; // swallow physical keystroke
                }
            }
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        public void SetBlocking(bool on)
        {
            Blocking = on;
            if (InvokeRequired)
            {
                BeginInvoke(new Action<bool>(SetBlocking), on);
                return;
            }
            _status.Text = on ? "状态：已屏蔽（本地键盘无反应）" : "状态：未屏蔽（本地键盘正常）";
            _status.ForeColor = on ? Color.Firebrick : Color.ForestGreen;
            _toggle.Text = on ? "恢复本地键盘" : "屏蔽本地键盘";
            _tray.Text = on ? "键盘屏蔽：已屏蔽" : "键盘屏蔽：未屏蔽";
            _tray.Icon = on ? _iconOn : _iconOff;
            Icon = on ? _iconOn : _iconOff;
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
                // keyboard keys: two rows of white dots + space bar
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
                    // prohibition slash across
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
                                string resp = "STATE " + (Blocking ? "ON" : "OFF");
                                if (cmd == "ON") { SetBlocking(true); resp = "OK ON"; }
                                else if (cmd == "OFF") { SetBlocking(false); resp = "OK OFF"; }
                                else if (cmd == "TOGGLE") { SetBlocking(!Blocking); resp = "OK " + (Blocking ? "ON" : "OFF"); }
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
    }
}
