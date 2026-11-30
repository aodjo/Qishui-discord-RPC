using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QishuiPresence {
    internal static class Setup {
        static string SaveError(Exception error) {
            try {
                Directory.CreateDirectory(Product.DataRoot);
                string file = Path.Combine(Product.DataRoot, "setup-error.log");
                File.WriteAllText(file, DateTimeOffset.Now.ToString("o") + "\n" + error, Encoding.UTF8);
                return file;
            } catch { return null; }
        }
        static void Install(bool desktop, bool autostart, bool launch, Action<string> progress) {
            string root = Path.GetFullPath(Product.Root);
            // The destination is a fixed product directory, never a parent/user folder.
            if (String.IsNullOrEmpty(Path.GetDirectoryName(root)) || Path.GetFileName(root) !=
#if TEST_BUILD
                "installed-test"
#else
                Product.Id
#endif
            ) throw new IOException("설치 경로를 확인할 수 없습니다.");
            progress("실행 중인 이전 버전을 확인하고 있습니다...");
            Product.ShutdownInstalled();
            string[] previous = File.Exists(Product.ManifestPath) ? Product.ReadManifest().Skip(2).ToArray() : new string[0];
            if (Directory.Exists(root) && !File.Exists(Product.ManifestPath) && Directory.GetFileSystemEntries(root).Length > 0)
                throw new IOException("설치 정보가 없는 폴더가 이미 존재합니다. 기존 파일을 확인해 주세요:\n" + root);
            Directory.CreateDirectory(root);
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")) {
                if (stream == null) throw new IOException("설치 파일이 손상되었습니다.");
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read)) {
                    var files = archive.Entries.Where(entry => !String.IsNullOrEmpty(entry.Name)).ToArray();
                    var paths = new HashSet<string>(previous, StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in files) { Product.OwnedFile(entry.FullName); paths.Add(entry.FullName.Replace('/', '\\')); }
                    var manifest = new List<string> { "QISHUI-PRESENCE-1|" + Product.Id, root };
                    manifest.AddRange(paths.OrderBy(value => value));
                    File.WriteAllLines(Product.ManifestPath, manifest.ToArray(), new UTF8Encoding(false));
                    int count = 0;
                    foreach (var entry in files) {
                        string destination = Product.OwnedFile(entry.FullName);
                        Directory.CreateDirectory(Path.GetDirectoryName(destination));
                        progress(String.Format("파일 설치 중... {0}/{1}", ++count, files.Length));
                        if (String.Equals(entry.FullName, "config.json", StringComparison.OrdinalIgnoreCase) && previous.Length > 0 && File.Exists(destination)) continue;
                        using (var input = entry.Open()) using (var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None)) input.CopyTo(output);
                    }
                }
            }
            progress("시작 메뉴와 삭제 정보를 등록하고 있습니다...");
#if !TEST_BUILD
            Product.Shortcut(Path.Combine(Product.MenuDirectory, Product.Name + ".lnk"), Product.LauncherPath);
            Product.Shortcut(Path.Combine(Product.MenuDirectory, "삭제.lnk"), Path.Combine(root, Product.UninstallerName));
            if (desktop) Product.Shortcut(Product.ShortcutPath, Product.LauncherPath);
            Product.SetAutostart(autostart);
#endif
            using (var key = Registry.CurrentUser.CreateSubKey(Product.RegistryPath)) {
                key.SetValue("DisplayName", Product.Name);
                key.SetValue("DisplayVersion", Product.Version);
                key.SetValue("Publisher", "Qishui Discord Presence");
                key.SetValue("InstallLocation", root);
                key.SetValue("DisplayIcon", Product.LauncherPath + ",0");
                key.SetValue("UninstallString", Product.Quote(Path.Combine(root, Product.UninstallerName)));
                key.SetValue("QuietUninstallString", Product.Quote(Path.Combine(root, Product.UninstallerName)) + " --silent");
                key.SetValue("NoModify", 1, RegistryValueKind.DWord); key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue("EstimatedSize", (int)Math.Min(Int32.MaxValue, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length) / 1024), RegistryValueKind.DWord);
            }
            if (launch) Process.Start(new ProcessStartInfo(Product.LauncherPath) { UseShellExecute = false, WorkingDirectory = root, CreateNoWindow = true });
        }

        [STAThread] static int Main(string[] args) {
            bool silent = Array.IndexOf(args, "--silent") >= 0;
            if (silent) {
                try { Install(Array.IndexOf(args, "--desktop") >= 0, Array.IndexOf(args, "--autostart") >= 0, Array.IndexOf(args, "--launch") >= 0, delegate { }); return 0; }
                catch (Exception ex) { SaveError(ex); return 1; }
            }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            using (var form = new Form { Text = Product.Name + " 설치", ClientSize = new Size(550, 350), FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterScreen, MaximizeBox = false, MinimizeBox = false, Font = new Font("맑은 고딕", 10) }) {
                form.Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
                var title = new Label { Text = Product.Name, Left = 24, Top = 20, Width = 510, Height = 35, Font = new Font("맑은 고딕", 17, FontStyle.Bold) };
                var body = new Label { Text = "Discord에 현재 곡 · 아티스트 · 커버 · 재생 막대를 표시합니다.\nNode.js가 포함되어 있어 따로 설치할 필요가 없습니다.\nWindows 10/11 64비트용 · 관리자 권한 불필요", Left = 26, Top = 65, Width = 500, Height = 75 };
                var path = new Label { Text = "설치 위치: " + Product.Root, Left = 26, Top = 148, Width = 500, Height = 42, AutoEllipsis = true };
                var desktop = new CheckBox { Text = "바탕 화면에 바로 가기 만들기", Left = 26, Top = 194, Width = 440, Checked = true };
                var autostart = new CheckBox { Text = "Windows 시작 시 자동 실행", Left = 26, Top = 224, Width = 440, Checked = Product.IsAutostart() };
                var launch = new CheckBox { Text = "설치 후 연동 실행", Left = 26, Top = 254, Width = 440, Checked = true };
                var status = new Label { Text = "", Left = 26, Top = 300, Width = 360, Height = 30 };
                var button = new Button { Text = "설치", Left = 422, Top = 300, Width = 100, Height = 32 };
                bool installing = false;
                form.FormClosing += delegate(object sender, FormClosingEventArgs e) { if (installing) e.Cancel = true; };
                button.Click += async delegate {
                    installing = true; button.Enabled = desktop.Enabled = autostart.Enabled = launch.Enabled = false;
                    bool createDesktop = desktop.Checked, startWithWindows = autostart.Checked, run = launch.Checked;
                    try {
                        await Task.Run(() => Install(createDesktop, startWithWindows, run, message => {
                            if (!form.IsDisposed) form.BeginInvoke((Action)delegate { status.Text = message; });
                        }));
                        installing = false; status.Text = "설치 완료"; button.Text = "닫기"; button.Enabled = true;
                        MessageBox.Show(form, "설치가 완료되었습니다.\n실행 중에는 작업 표시줄의 트레이 아이콘에서 연동을 켜고 끌 수 있습니다.", Product.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        form.Close();
                    } catch (Exception ex) {
                        installing = false; status.Text = "설치 실패"; button.Enabled = desktop.Enabled = autostart.Enabled = launch.Enabled = true;
                        string log = SaveError(ex);
                        string message = ex.GetBaseException().Message;
                        if (log != null) message += "\n\n오류 기록: " + log;
                        MessageBox.Show(form, message, Product.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                };
                form.Controls.AddRange(new Control[] { title, body, path, desktop, autostart, launch, status, button });
                Application.Run(form); return 0;
            }
        }
    }
}
