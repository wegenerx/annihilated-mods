using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Setup
{
    private const string Title = "Annihilated 随时存档与宝箱 Mod v3.4";
    private const string BackupSuffix = ".save-anywhere.original.26845264";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--test" &&
            (args[1] == "install" || args[1] == "uninstall"))
        {
            try { Apply(Path.GetFullPath(args[2]), args[1] == "install"); return 0; }
            catch { return 1; }
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var form = new Form())
        {
            form.Text = Title;
            form.StartPosition = FormStartPosition.CenterScreen;
            form.ClientSize = new Size(580, 185);
            form.MinimumSize = new Size(480, 200);
            form.MaximizeBox = false;
            form.Font = SystemFonts.MessageBoxFont;
            var prompt = new Label { Text = "请先退出游戏。确认安装位置后，点击安装或卸载。", AutoSize = true, Location = new Point(17, 18) };
            var folder = new TextBox { Left = 17, Top = 54, Width = 450, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var browse = new Button { Text = "浏览…", Left = 477, Top = 53, Width = 86, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            var install = new Button { Text = "安装 Mod", Left = 17, Top = 102, Size = new Size(125, 34) };
            var uninstall = new Button { Text = "卸载 Mod", Left = 152, Top = 102, Size = new Size(125, 34) };
            var help = new Label { Text = "找不到游戏？在 Steam 里右键游戏 → 管理 → 浏览本地文件。", AutoSize = true, Location = new Point(17, 151) };
            browse.Click += delegate
            {
                using (var dialog = new FolderBrowserDialog { Description = "请选择包含 Annihilated.exe 的游戏文件夹", ShowNewFolderButton = false })
                {
                    if (Directory.Exists(folder.Text)) dialog.SelectedPath = folder.Text;
                    if (dialog.ShowDialog(form) == DialogResult.OK) folder.Text = dialog.SelectedPath;
                }
            };
            install.Click += delegate { Run(form, folder.Text, true); };
            uninstall.Click += delegate { Run(form, folder.Text, false); };
            form.Controls.AddRange(new Control[] { prompt, folder, browse, install, uninstall, help });
            form.Shown += delegate
            {
                try { folder.Text = FindSteamGame() ?? ""; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            };
            Application.Run(form);
        }
        return 0;
    }

    private static bool IsGameFolder(string directory)
    {
        return File.Exists(Path.Combine(directory, "Annihilated.exe")) &&
               File.Exists(Path.Combine(directory, "GameAssembly.dll"));
    }

    private static string FindSteamGame()
    {
        var locations = new List<string>();
        using (var steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
        {
            var root = steam == null ? null : steam.GetValue("SteamPath") as string;
            if (!String.IsNullOrEmpty(root)) locations.Add(root);
        }
        locations.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        foreach (var root in locations)
        {
            var libraries = new List<string> { root };
            var vdf = Path.Combine(root, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                foreach (Match match in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
                    libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
            }
            foreach (var library in libraries)
            {
                var steamapps = Path.Combine(library, "steamapps");
                string name = "Annihilated";
                var manifest = Path.Combine(steamapps, "appmanifest_2638080.acf");
                if (File.Exists(manifest))
                {
                    var match = Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
                    if (match.Success && Path.GetFileName(match.Groups[1].Value) == match.Groups[1].Value)
                        name = match.Groups[1].Value;
                }
                var candidate = Path.Combine(steamapps, "common", name);
                if (IsGameFolder(candidate)) return Path.GetFullPath(candidate);
            }
        }
        return null;
    }

    private static void Run(Form form, string path, bool install)
    {
        try
        {
            if (String.IsNullOrWhiteSpace(path))
                throw new InvalidOperationException("请先点击「浏览」，选择游戏文件夹。");
            form.UseWaitCursor = true;
            string result = Apply(Path.GetFullPath(path.Trim().Trim('"')), install);
            MessageBox.Show(form, result, Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (UnauthorizedAccessException)
        {
            MessageBox.Show(form, "Windows 拒绝写入游戏文件夹。请确认文件夹可写，然后重试。", Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception error)
        {
            MessageBox.Show(form, error.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { form.UseWaitCursor = false; }
    }

    private static string Hash(byte[] bytes)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }

    private static void RequireGameClosed()
    {
        var processes = Process.GetProcessesByName("Annihilated");
        foreach (var process in processes) process.Dispose();
        if (processes.Length != 0)
            throw new InvalidOperationException("游戏还在运行。请正常退出游戏，再点击一次。");
    }

    private static string Apply(string folder, bool install)
    {
        if (!IsGameFolder(folder))
            throw new InvalidOperationException("这个文件夹里找不到游戏。请选择同时包含 Annihilated.exe 和 GameAssembly.dll 的文件夹。");
        RequireGameClosed();
        var dll = Path.Combine(folder, "GameAssembly.dll");
        string backup = dll + BackupSuffix;
        byte[] current = File.ReadAllBytes(dll);
        string currentHash = Hash(current);
        if (install && currentHash == Release.Patched) return "已安装 v3.4。可以从 Steam 启动游戏。";
        if (!install && currentHash == Release.Original) return "当前已经是原版。";
        if (currentHash != Release.Original && currentHash != Release.Patched &&
            currentHash != Release.Previous && currentHash != Release.V31 && currentHash != Release.V32 &&
            currentHash != Release.V33)
            throw new InvalidOperationException("这个游戏版本与 Mod 不匹配，请使用适配当前 Steam 版本的安装包。");

        byte[] original = currentHash == Release.Original ? current : null;
        if (File.Exists(backup))
        {
            original = File.ReadAllBytes(backup);
            if (Hash(original) != Release.Original)
                throw new InvalidOperationException("原版游戏文件备份校验失败。可通过 Steam 的「验证游戏文件完整性」恢复原版。");
        }
        if (original == null)
            throw new InvalidOperationException("找不到原版游戏文件备份。请先通过 Steam 的「验证游戏文件完整性」恢复原版。");

        byte[] replacement = install ? BuildPatch(original) : original;
        if (!File.Exists(backup)) WriteFile(backup, original, null);
        WriteFile(dll, replacement, currentHash);
        string targetHash = install ? Release.Patched : Release.Original;
        if (Hash(File.ReadAllBytes(dll)) != targetHash)
            throw new IOException("写入后的文件校验失败。请通过 Steam 的「验证游戏文件完整性」恢复原版。");
        return install ? "安装成功。请从 Steam 启动游戏。" : "卸载成功。原版游戏文件已恢复。";
    }

    private static byte[] BuildPatch(byte[] original)
    {
        using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("patch"))
        using (var compressed = new GZipStream(resource, CompressionMode.Decompress))
        using (var reader = new BinaryReader(compressed))
        {
            var result = new byte[reader.ReadInt32()];
            Buffer.BlockCopy(original, 0, result, 0, original.Length);
            int count = reader.ReadInt32();
            for (int index = 0; index < count; index++)
            {
                int offset = reader.ReadInt32();
                int size = reader.ReadInt32();
                byte[] changed = reader.ReadBytes(size);
                if (changed.Length != size) throw new IOException("安装包读取失败，请重新获取安装包。");
                Buffer.BlockCopy(changed, 0, result, offset, size);
            }
            if (Hash(result) != Release.Patched) throw new IOException("补丁校验失败，请重新获取安装包。");
            return result;
        }
    }

    private static void WriteFile(string destination, byte[] content, string expected)
    {
        string pending = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(content, 0, content.Length);
                stream.Flush(true);
            }
            if (expected == null) File.Move(pending, destination);
            else
            {
                RequireGameClosed();
                if (Hash(File.ReadAllBytes(destination)) != expected)
                    throw new IOException("游戏文件正在被更新。请等 Steam 更新完成再试。");
                File.Replace(pending, destination, null);
            }
        }
        finally { if (File.Exists(pending)) File.Delete(pending); }
    }
}
