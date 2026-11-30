using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace QishuiPresence {
    internal static class ShortcutTests {
        static void Verify(string root, string name) {
            string directory = Path.Combine(root, "中文 한글 音乐");
            Directory.CreateDirectory(directory);
            string target = Path.Combine(directory, "音乐播放器-" + name + ".exe");
            string link = Path.Combine(directory, "汽水音乐 Discord 연동-" + name + ".lnk");
            File.WriteAllText(target, "Shortcut test target; never executed.");
            Product.Shortcut(link, target);
            if (!File.Exists(link)) throw new Exception(name + ": Unicode shortcut was not created.");
            Product.RemoveShortcut(link, target + ".other");
            if (!File.Exists(link)) throw new Exception(name + ": A different target's shortcut was removed.");
            Product.RemoveShortcut(link, target);
            if (File.Exists(link)) throw new Exception(name + ": Unicode shortcut was not removed.");
            File.Delete(target);
            Console.WriteLine(name + ": Unicode shortcut creation, target verification and removal passed.");
        }
        [STAThread] static int Main(string[] args) {
            Console.OutputEncoding = new UTF8Encoding(false);
            try {
                string root = Path.GetFullPath(args[0]);
                Verify(root, "STA");
                Task.Run(() => Verify(root, "MTA")).GetAwaiter().GetResult();
                return 0;
            } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
