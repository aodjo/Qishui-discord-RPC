using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

namespace QishuiPresence {
    internal static class Uninstaller {
        static void Uninstall() {
            Product.ReadManifest();
            Product.ShutdownInstalled();
            string[] files = Product.ReadManifest().Skip(2).ToArray();
            // Reject every out-of-root or reparse path before the first deletion.
            foreach (string file in files) Product.OwnedFile(file);
            Product.SetAutostart(false);
#if !TEST_BUILD
            Product.RemoveShortcut(Product.ShortcutPath, Product.LauncherPath);
            Product.RemoveShortcut(Path.Combine(Product.MenuDirectory, Product.Name + ".lnk"), Product.LauncherPath);
            Product.RemoveShortcut(Path.Combine(Product.MenuDirectory, "삭제.lnk"), Path.Combine(Product.Root, Product.UninstallerName));
            Product.RemoveEmpty(Product.MenuDirectory);
#endif
            foreach (string file in files) {
                if (String.Equals(file, Product.UninstallerName, StringComparison.OrdinalIgnoreCase) || String.Equals(file, "cleanup.ps1", StringComparison.OrdinalIgnoreCase)) continue;
                string full = Product.OwnedFile(file);
                if (File.Exists(full)) File.Delete(full);
            }
            // User-created extra files are left in place; only product logs are removed.
            foreach (string file in new[] { "presence.log", "self-test.log", "setup-error.log", "launcher.pid", "bridge.pid" }) {
                string full = Path.Combine(Product.DataRoot, file); if (File.Exists(full)) File.Delete(full);
            }
            Product.RemoveEmpty(Product.DataRoot);
            using (var key = Registry.CurrentUser.OpenSubKey(Product.RegistryPath)) {
                if (key != null && Product.SamePath(key.GetValue("InstallLocation") as string ?? Product.Root, Product.Root)) Registry.CurrentUser.DeleteSubKeyTree(Product.RegistryPath, false);
            }
            // A PowerShell helper waits for this EXE to exit before removing it.
            string powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
            string arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File " + Product.Quote(Path.Combine(Product.Root, "cleanup.ps1"))
                + " -InstallRoot " + Product.Quote(Product.Root) + " -WaitPid " + Process.GetCurrentProcess().Id + " -ProductId " + Product.Quote(Product.Id);
            Process.Start(new ProcessStartInfo(powershell, arguments) { UseShellExecute = false, CreateNoWindow = true });
        }
        [STAThread] static int Main(string[] args) {
            bool silent = Array.IndexOf(args, "--silent") >= 0;
            if (!File.Exists(Product.ManifestPath)) {
                if (!silent) MessageBox.Show("설치된 연동 프로그램이 없습니다.", Product.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            Application.EnableVisualStyles();
            if (!silent && MessageBox.Show(Product.Name + "을(를) 삭제할까요?\n汽水音乐과 Discord는 삭제하지 않습니다.", "삭제", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 0;
            try {
                Uninstall();
                if (!silent) MessageBox.Show("삭제가 완료되었습니다.", Product.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            } catch (Exception ex) {
                if (!silent) MessageBox.Show(ex.Message, Product.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                else File.WriteAllText(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "uninstall-error.log"), ex.ToString());
                return 1;
            }
        }
    }
}
