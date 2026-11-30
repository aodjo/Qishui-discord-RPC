using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace QishuiPresence {
    internal static class Product {
#if TEST_BUILD
        public const string Id = "QishuiDiscordPresence.BuildTest";
        public const string Name = "Qishui Discord Presence (Build Test)";
        public static string Root { get { return BuildPaths.TestInstallRoot; } }
#else
        public const string Id = "QishuiDiscordPresence";
        public const string Name = "汽水音乐 Discord 연동";
        public static string Root { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Id); } }
#endif
        public const string Version = "1.0.1";
        public const string LauncherName = "QishuiDiscordPresence.exe";
        public const string UninstallerName = "Uninstall.exe";
        public static string DataRoot { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Id); } }
        public static string RegistryPath { get { return @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Id; } }
        public static string PipeName { get { return Id + "-" + WindowsIdentity.GetCurrent().User.Value; } }
        public static string LauncherPath { get { return Path.Combine(Root, LauncherName); } }
        public static string NodePath { get { return Path.Combine(Root, "runtime", "node.exe"); } }
        public static string EntryPath { get { return Path.Combine(Root, "src", "index.mjs"); } }
        public static string ManifestPath { get { return Path.Combine(Root, "install.manifest"); } }
        public static string ShortcutPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"); } }
        public static string MenuDirectory { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name); } }

        public static string Quote(string value) {
            // Windows CommandLineToArgvW quoting, including trailing backslashes.
            var text = new StringBuilder("\""); int slashes = 0;
            foreach (char c in value) {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') text.Append('\\', slashes * 2 + 1);
                else text.Append('\\', slashes);
                text.Append(c); slashes = 0;
            }
            return text.Append('\\', slashes * 2).Append('"').ToString();
        }
        public static bool SamePath(string left, string right) {
            return String.Equals(Path.GetFullPath(left).TrimEnd('\\'), Path.GetFullPath(right).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        public static string OwnedFile(string relative) {
            if (String.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) throw new IOException("잘못된 설치 파일 경로입니다.");
            string root = Path.GetFullPath(Root).TrimEnd('\\');
            string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', '\\')));
            if (!full.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) throw new IOException("설치 폴더 밖의 경로를 거부했습니다.");
            for (string check = Path.GetDirectoryName(full); check != null && (SamePath(check, root) || check.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)); check = Path.GetDirectoryName(check)) {
                if (Directory.Exists(check) && (File.GetAttributes(check) & FileAttributes.ReparsePoint) != 0) throw new IOException("설치 폴더의 연결 경로는 지원하지 않습니다.");
            }
            return full;
        }
        public static string[] ReadManifest() {
            string[] lines = File.ReadAllLines(ManifestPath, Encoding.UTF8);
            if (lines.Length < 2 || lines[0] != "QISHUI-PRESENCE-1|" + Id || !SamePath(lines[1], Root)) throw new IOException("설치 정보가 일치하지 않아 파일을 삭제하지 않았습니다.");
            for (int i = 2; i < lines.Length; i++) OwnedFile(lines[i]);
            return lines;
        }
        public static ProcessStartInfo NodeInfo(string arguments) {
            return new ProcessStartInfo(NodePath, Quote(EntryPath) + " " + arguments) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Root,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
        }
        public static void StopBridge() {
            if (!File.Exists(NodePath)) return;
            using (var process = Process.Start(NodeInfo("--stop"))) {
                process.BeginOutputReadLine(); process.BeginErrorReadLine();
                if (!process.WaitForExit(6000)) { process.Kill(); throw new IOException("연동 종료가 지연되고 있습니다. 잠시 후 다시 시도해 주세요."); }
            }
        }
        public static bool SendExit() {
            try {
                using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out)) {
                    pipe.Connect(500);
                    using (var writer = new StreamWriter(pipe)) { writer.WriteLine("exit"); writer.Flush(); }
                }
                return true;
            } catch (IOException) { return false; } catch (TimeoutException) { return false; }
        }
        static Process OwnedProcess(string file, string expectedExe) {
            try {
                int pid;
                if (!File.Exists(file) || !Int32.TryParse(File.ReadAllText(file).Trim(), out pid)) return null;
                var process = Process.GetProcessById(pid);
                if (SamePath(process.MainModule.FileName, expectedExe)) return process;
                process.Dispose();
            } catch (ArgumentException) { } catch (System.ComponentModel.Win32Exception) { }
            return null;
        }
        public static void ShutdownInstalled() {
            using (var launcher = OwnedProcess(Path.Combine(DataRoot, "launcher.pid"), LauncherPath)) {
                if (launcher != null) { SendExit(); if (!launcher.WaitForExit(10000)) throw new IOException("트레이에서 연동 프로그램을 종료한 뒤 다시 시도해 주세요."); }
            }
            using (var bridge = OwnedProcess(Path.Combine(DataRoot, "bridge.pid"), NodePath)) {
                if (bridge != null) { StopBridge(); if (!bridge.WaitForExit(6000)) throw new IOException("실행 중인 연동 프로그램을 종료해 주세요."); }
            }
        }
        public static void SetAutostart(bool enabled) {
            using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) {
                if (enabled) key.SetValue(Id, Quote(LauncherPath));
                else if (String.Equals(key.GetValue(Id) as string, Quote(LauncherPath), StringComparison.OrdinalIgnoreCase)) key.DeleteValue(Id, false);
            }
        }
        public static bool IsAutostart() {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) {
                return key != null && String.Equals(key.GetValue(Id) as string, Quote(LauncherPath), StringComparison.OrdinalIgnoreCase);
            }
        }
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink {}
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, IntPtr findData, uint flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int length);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int length);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int command);
            void SetShowCmd(int command);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int length, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr window, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }
        static void OnShellThread(Action action) {
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) { action(); return; }
            Exception error = null;
            var thread = new Thread(delegate() { try { action(); } catch (Exception ex) { error = ex; } });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
            if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
        }
        public static void Shortcut(string filename, string target) {
            Directory.CreateDirectory(Path.GetDirectoryName(filename));
            OnShellThread(delegate {
                object shell = new ShellLink();
                try {
                    var link = (IShellLinkW)shell;
                    link.SetPath(target); link.SetWorkingDirectory(Root);
                    link.SetIconLocation(LauncherPath, 0); link.SetShowCmd(1);
                    // IPersistFile uses Unicode paths, unlike WScript's legacy Save.
                    ((System.Runtime.InteropServices.ComTypes.IPersistFile)shell).Save(filename, true);
                } finally { Marshal.FinalReleaseComObject(shell); }
            });
        }
        public static void RemoveShortcut(string filename, string target) {
            if (!File.Exists(filename)) return;
            OnShellThread(delegate {
                object shell = new ShellLink();
                try {
                    ((System.Runtime.InteropServices.ComTypes.IPersistFile)shell).Load(filename, 0);
                    var existing = new StringBuilder(32768);
                    ((IShellLinkW)shell).GetPath(existing, existing.Capacity, IntPtr.Zero, 4);
                    if (existing.Length > 0 && SamePath(existing.ToString(), target)) File.Delete(filename);
                } finally { Marshal.FinalReleaseComObject(shell); }
            });
        }
        public static void RemoveEmpty(string directory) {
            if (Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length == 0) Directory.Delete(directory, false);
        }
    }
}
