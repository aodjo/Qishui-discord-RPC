using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace QishuiPresence {
    internal sealed class ChildJob : IDisposable {
        [StructLayout(LayoutKind.Sequential)] struct Basic { public long ProcessTime, JobTime; public uint Flags; public UIntPtr MinSet, MaxSet; public uint Processes; public UIntPtr Affinity; public uint Priority, Scheduling; }
        [StructLayout(LayoutKind.Sequential)] struct Counters { public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes; }
        [StructLayout(LayoutKind.Sequential)] struct Limits { public Basic Basic; public Counters Counters; public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory; }
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool SetInformationJobObject(IntPtr job, int type, ref Limits limits, uint length);
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        IntPtr handle;
        public ChildJob(Process process) {
            handle = CreateJobObject(IntPtr.Zero, null);
            var limits = new Limits(); limits.Basic.Flags = 0x2000;
            if (handle == IntPtr.Zero || !SetInformationJobObject(handle, 9, ref limits, (uint)Marshal.SizeOf(typeof(Limits))) || !AssignProcessToJobObject(handle, process.Handle)) {
                Dispose(); throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }
        }
        public void Dispose() { if (handle != IntPtr.Zero) { CloseHandle(handle); handle = IntPtr.Zero; } }
    }

    internal sealed class TrayApp : ApplicationContext {
        readonly NotifyIcon tray;
        readonly Control dispatcher = new Control();
        readonly ToolStripMenuItem toggle = new ToolStripMenuItem("연동 끄기");
        readonly ToolStripMenuItem autostart = new ToolStripMenuItem("Windows 시작 시 자동 실행");
        Process bridge; ChildJob job; StreamWriter log; bool stopping;
        NamedPipeServerStream server;
        public TrayApp() {
            var handle = dispatcher.Handle;
            Directory.CreateDirectory(Product.DataRoot);
            File.WriteAllText(Path.Combine(Product.DataRoot, "launcher.pid"), Process.GetCurrentProcess().Id.ToString());
            var menu = new ContextMenuStrip();
            menu.Items.Add(toggle); toggle.Click += delegate { if (bridge == null || bridge.HasExited) StartBridge(); else StopBridge(); };
            autostart.Checked = Product.IsAutostart();
            autostart.Click += delegate { try { Product.SetAutostart(!autostart.Checked); autostart.Checked = Product.IsAutostart(); } catch (Exception ex) { MessageBox.Show(ex.Message, Product.Name); } };
            menu.Items.Add(autostart); menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("설정 열기", null, delegate { Process.Start("notepad.exe", Product.Quote(Path.Combine(Product.Root, "config.json"))); });
            menu.Items.Add("로그 폴더 열기", null, delegate { Process.Start("explorer.exe", Product.Quote(Product.DataRoot)); });
            menu.Items.Add("종료", null, delegate { ExitThread(); });
            tray = new NotifyIcon { Text = Product.Name, ContextMenuStrip = menu, Visible = true,
                Icon = new Icon(Path.Combine(Product.Root, "app.ico")) };
            tray.DoubleClick += delegate { menu.Show(Cursor.Position); };
            var listener = new Thread(Listen) { IsBackground = true }; listener.Start();
            StartBridge();
        }
        void Listen() {
            try {
                using (server = new NamedPipeServerStream(Product.PipeName, PipeDirection.In)) {
                    server.WaitForConnection();
                    using (var reader = new StreamReader(server)) {
                        if (reader.ReadLine() == "exit") dispatcher.BeginInvoke((Action)delegate { ExitThread(); });
                    }
                }
            } catch (ObjectDisposedException) { } catch (IOException) { }
        }
        void StartBridge() {
            try {
                if (bridge != null) StopBridge();
                if (!File.Exists(Product.NodePath) || !File.Exists(Product.EntryPath)) throw new IOException("설치 파일이 누락되었습니다. 설치 프로그램을 다시 실행해 주세요.");
                // Handoff from a previous workspace or installed instance.
#if !TEST_BUILD
                Product.StopBridge();
#endif
                log = new StreamWriter(Path.Combine(Product.DataRoot, "presence.log"), true, new UTF8Encoding(false)) { AutoFlush = true };
                bridge = new Process { StartInfo = Product.NodeInfo(
#if TEST_BUILD
                    "--diagnose"
#else
                    ""
#endif
                ), EnableRaisingEvents = true };
                bridge.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) { WriteLog(e.Data); };
                bridge.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) { WriteLog(e.Data); };
                bridge.Start();
                try { job = new ChildJob(bridge); } catch { bridge.Kill(); throw; }
                bridge.BeginOutputReadLine(); bridge.BeginErrorReadLine();
                File.WriteAllText(Path.Combine(Product.DataRoot, "bridge.pid"), bridge.Id.ToString());
                toggle.Text = "연동 끄기"; tray.Text = Product.Name + " · 실행 중";
            } catch (Exception ex) { WriteLog(ex.ToString()); MessageBox.Show(ex.Message, Product.Name, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
        void WriteLog(string value) { if (value == null) return; lock (this) { if (log != null) log.WriteLine(value); } }
        void StopBridge() {
            if (bridge != null) {
#if !TEST_BUILD
                try { if (!bridge.HasExited) Product.StopBridge(); } catch (Exception ex) { WriteLog(ex.Message); }
#endif
                if (job != null) { job.Dispose(); job = null; }
                try { bridge.WaitForExit(3000); } catch (InvalidOperationException) { }
                bridge.Dispose(); bridge = null;
            }
            lock (this) { if (log != null) { log.Dispose(); log = null; } }
            string pid = Path.Combine(Product.DataRoot, "bridge.pid"); if (File.Exists(pid)) File.Delete(pid);
            toggle.Text = "연동 켜기"; tray.Text = Product.Name + " · 중지됨";
        }
        protected override void ExitThreadCore() {
            if (stopping) return; stopping = true;
            StopBridge();
            if (server != null) server.Dispose();
            tray.Visible = false; tray.Dispose(); dispatcher.Dispose();
            string pid = Path.Combine(Product.DataRoot, "launcher.pid"); if (File.Exists(pid)) File.Delete(pid);
            base.ExitThreadCore();
        }
    }

    internal static class Launcher {
        [STAThread] static int Main(string[] args) {
            if (Array.IndexOf(args, "--shutdown") >= 0) { Product.ShutdownInstalled(); return 0; }
            if (Array.IndexOf(args, "--self-test") >= 0) {
                Directory.CreateDirectory(Product.DataRoot);
                using (var process = Process.Start(Product.NodeInfo("--diagnose --once"))) {
                    string output = process.StandardOutput.ReadToEnd(); string errors = process.StandardError.ReadToEnd();
                    if (!process.WaitForExit(10000)) { process.Kill(); return 1; }
                    File.WriteAllText(Path.Combine(Product.DataRoot, "self-test.log"), output + errors, Encoding.UTF8);
                    return process.ExitCode;
                }
            }
            bool created;
            using (var mutex = new Mutex(true, @"Local\" + Product.PipeName, out created)) {
                if (!created) return 0;
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                try { Application.Run(new TrayApp()); return 0; }
                catch (Exception ex) { MessageBox.Show(ex.Message, Product.Name, MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
            }
        }
    }
}
