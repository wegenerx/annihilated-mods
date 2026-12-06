using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using AnnihilatedModManager;

internal sealed class InstallerPackage : IDisposable
{
    private const string Manager = "Annihilated.ModManager.dll";
    private const string Game = "GameAssembly.dll";
    private const string Unity = "UnityPlayer.dll";
    private const string Plugins = "BepInEx/plugins/";
    private const string Home = "BepInEx/AnnihilatedModManager/";
    private const string Modules = Home + "modules/";
    private static readonly string[] LoaderMarkers = {
        "winhttp.dll", "BepInEx/core/BepInEx.Unity.IL2CPP.dll", "dotnet/coreclr.dll"
    };

    private readonly ZipArchive archive;
    internal InstallerPackage()
    {
        var assembly = Assembly.GetExecutingAssembly();
        archive = new ZipArchive(assembly.GetManifestResourceStream("payload"), ZipArchiveMode.Read);
    }

    public void Dispose() { archive.Dispose(); }

    internal sealed class Detected
    {
        internal string GameHash;
        internal int Mask;
        internal bool HasMods;
    }

    internal static bool IsGameFolder(string root)
    {
        return File.Exists(Path.Combine(root, "Annihilated.exe")) &&
            File.Exists(Path.Combine(root, Game)) && File.Exists(Path.Combine(root, Unity));
    }

    internal Detected Inspect(string root)
    {
        if (!IsGameFolder(root))
            throw new IOException("请选择包含 Annihilated.exe、GameAssembly.dll 和 UnityPlayer.dll 的游戏文件夹。");

        string manager = Path.Combine(root, Plugins + Manager);
        bool hasManager = File.Exists(manager);
        int ignored;
        if (hasManager)
        {
            string hash = ModuleCatalog.Hash(manager);
            if (hash != PayloadHash("managed/" + Manager) && !ModuleCatalog.TryLegacy(Manager, hash, out ignored))
                throw new IOException("发现未知版本的 Mod 管理器。请使用与已装版本匹配或更新的安装包。");
        }
        int mask = ModuleCatalog.ReadInstalled(root);
        return new Detected {
            GameHash = ModuleCatalog.Hash(Path.Combine(root, Game)),
            Mask = mask,
            HasMods = hasManager || mask != 0
        };
    }

    internal string Install(string root, int desired, int inspectedMask)
    {
        if (desired != 0 && desired != ModuleCatalog.Save)
            throw new ArgumentOutOfRangeException("desired");

        using (var mutex = new Mutex(false, @"Local\Annihilated.ModManager.Apply"))
        {
            bool acquired;
            try { acquired = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("另一个安装或 Mod 更新正在运行。");
            try
            {
                RequireGameClosed();
                var detected = Inspect(root);
                if (detected.Mask != inspectedMask)
                    throw new IOException("上次读取后模块状态发生了变化。请点击「读取状态」再安装。");
                ValidateLoader(root);

                using (var change = new InstallFiles(root))
                {
                    StageLoader(root, change);
                    int target = (detected.Mask & ~ModuleCatalog.Save) | desired;
                    StageSave(root, change, detected,
                        target & (ModuleCatalog.Save | ModuleCatalog.Treasure));
                    StageEntry(change, Home + "ApplyModules.exe", "managed/ApplyModules.exe");
                    StageEntry(change, Plugins + Manager, "managed/" + Manager);
                    return change.Commit(delegate
                    {
                        if (ModuleCatalog.ReadInstalled(root) != target)
                            throw new IOException("安装后的模块状态与选择不符。");
                    });
                }
            }
            finally { mutex.ReleaseMutex(); }
        }
    }

    private void ValidateLoader(string root)
    {
        foreach (string name in LoaderMarkers)
        {
            string path = Path.Combine(root, name);
            if (File.Exists(path) && ModuleCatalog.Hash(path) != PayloadHash("loader/" + name))
                throw new IOException("发现不同的加载器文件 " + name + "。请保留原加载器的备份后处理加载器冲突。");
        }
        string ini = Path.Combine(root, "doorstop_config.ini");
        if (!File.Exists(ini)) return;
        string settings = File.ReadAllText(ini).Replace('/', '\\');
        if (!Regex.IsMatch(settings, @"(?im)^\s*enabled\s*=\s*true[ \t]*\r?$") ||
            !Regex.IsMatch(settings, @"(?im)^\s*target_assembly\s*=\s*BepInEx\\core\\BepInEx\.Unity\.IL2CPP\.dll[ \t]*\r?$") ||
            !Regex.IsMatch(settings, @"(?im)^\s*coreclr_path\s*=\s*dotnet\\coreclr\.dll[ \t]*\r?$") ||
            !Regex.IsMatch(settings, @"(?im)^\s*corlib_dir\s*=\s*dotnet[ \t]*\r?$"))
            throw new IOException("doorstop_config.ini 当前未启用此版本所需的 BepInEx 加载配置。");
    }

    private void StageLoader(string root, InstallFiles change)
    {
        foreach (var entry in archive.Entries.Where(item => item.FullName.StartsWith("loader/", StringComparison.Ordinal)))
        {
            string relative = entry.FullName.Substring("loader/".Length);
            if (!File.Exists(Path.Combine(root, relative)))
                change.Stage(relative, target => Extract(entry, target), null);
        }
    }

    private void StageSave(string root, InstallFiles change, Detected detected, int desired)
    {
        var hashes = ModuleCatalog.GameHashes;
        string live = Path.Combine(root, Game);
        if (ModuleCatalog.Hash(live) != detected.GameHash)
            throw new IOException(Game + " 在安装过程中发生了变化。");
        string stock = new[] { Game, Modules + "game-0.dll", Game + ".save-anywhere.original." + InstallerRelease.SteamBuild,
            Game + ".save-anywhere.original" }.Select(path => Path.Combine(root, path))
            .FirstOrDefault(path => File.Exists(path) && ModuleCatalog.Hash(path) == hashes[0]);
        if (stock == null)
            throw new IOException("找不到可校验的原版 " + Game + "。请通过 Steam 验证游戏文件完整性，再运行安装器。");

        var sources = new string[hashes.Length];
        for (int index = 0; index <= ModuleCatalog.Save; index++)
        {
            int variant = index;
            string relative = Modules + "game-" + index + ".dll";
            sources[index] = change.Stage(relative, target =>
            {
                File.Copy(stock, target);
                if (variant == ModuleCatalog.Save) ApplyDelta("delta/game-1", target);
            }, hashes[index]) ?? Path.Combine(root, relative);
        }
        if (detected.GameHash == hashes[desired]) return;

        if ((desired & ModuleCatalog.Treasure) != 0)
        {
            string combined = Path.Combine(root, Modules + "game-" + desired + ".dll");
            if (!File.Exists(combined) || ModuleCatalog.Hash(combined) != hashes[desired])
                throw new IOException("当前启用了宝箱全拿，需要旧版完整管理器中的对应组合文件才能保留该模块。");
            sources[desired] = combined;
        }
        change.Stage(Game, path => File.Copy(sources[desired], path), hashes[desired], detected.GameHash);
    }

    private void ApplyDelta(string entry, string target)
    {
        using (var reader = new BinaryReader(archive.GetEntry(entry).Open()))
        using (var file = new FileStream(target, FileMode.Open, FileAccess.Write))
        {
            int length = reader.ReadInt32();
            int count = reader.ReadInt32();
            file.SetLength(length);
            for (int index = 0; index < count; index++)
            {
                int offset = reader.ReadInt32();
                int size = reader.ReadInt32();
                if (offset < 0 || size < 0 || (long)offset + size > length)
                    throw new IOException("补丁范围损坏，请重新获取安装包。");
                byte[] bytes = reader.ReadBytes(size);
                if (bytes.Length != size) throw new EndOfStreamException();
                file.Position = offset;
                file.Write(bytes, 0, bytes.Length);
            }
        }
    }

    private void StageEntry(InstallFiles change, string relative, string entry)
    {
        change.Stage(relative, path => Extract(archive.GetEntry(entry), path), PayloadHash(entry));
    }

    private string PayloadHash(string path)
    {
        using (var stream = archive.GetEntry(path).Open())
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }

    private static void Extract(ZipArchiveEntry entry, string target)
    {
        using (var input = entry.Open())
        using (var output = File.Create(target))
        {
            input.CopyTo(output);
            if (output.Length != entry.Length) throw new EndOfStreamException(entry.FullName);
        }
    }

    private static void RequireGameClosed()
    {
        var running = Process.GetProcessesByName("Annihilated");
        foreach (var game in running) game.Dispose();
        if (running.Length != 0) throw new IOException("请正常退出游戏，然后再点击安装。");
    }

    private sealed class InstallFiles : IDisposable
    {
        private readonly string root, transaction, next, before;
        private readonly List<Change> changes = new List<Change>();
        private bool keepBackup;

        internal InstallFiles(string root)
        {
            this.root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            transaction = Path.Combine(this.root, Home, "installer-backups",
                DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            next = Path.Combine(transaction, "staged");
            before = Path.Combine(transaction, "before");
        }

        internal string Stage(string relative, Action<string> write, string expected, string expectedCurrent = null)
        {
            string target = Path.GetFullPath(Path.Combine(root, relative));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new IOException("安装包内的文件路径无效。");
            string current = HashIfExists(target);
            if (expectedCurrent != null && current != expectedCurrent)
                throw new IOException("文件已改变，请重新读取状态后再安装：" + relative);
            if (current == expected && (expected != null || write == null)) return null;
            string pending = null;
            if (write != null)
            {
                pending = Path.Combine(next, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(pending));
                write(pending);
                if (expected != null && ModuleCatalog.Hash(pending) != expected)
                    throw new IOException("待安装文件的校验失败：" + relative);
            }
            changes.Add(new Change {
                Relative = relative, Target = target, Pending = pending, Saved = Path.Combine(before, relative), Hash = current
            });
            return pending;
        }

        internal string Commit(Action verify)
        {
            if (changes.Count == 0) { verify(); return null; }
            Directory.CreateDirectory(transaction);
            File.WriteAllLines(Path.Combine(transaction, "files.tsv"), changes.Select(item =>
                (item.Pending == null ? "remove" : item.Hash == null ? "add" : "replace") + "\t" + item.Relative));
            int applied = 0;
            keepBackup = true;
            try
            {
                foreach (var item in changes)
                {
                    if (HashIfExists(item.Target) != item.Hash)
                        throw new IOException("安装时文件已变化：" + item.Relative);
                    RequireGameClosed();
                    item.Install();
                    applied++;
                }
                verify();
            }
            catch (Exception installError)
            {
                try
                {
                    if (applied > 0) RequireGameClosed();
                    for (int index = applied - 1; index >= 0; index--) changes[index].Restore();
                    keepBackup = false;
                }
                catch (Exception rollbackError)
                {
                    throw new IOException("安装和自动回滚均未完成。请保留备份目录：" + transaction + "\n" +
                        installError.Message + "\n" + rollbackError.Message, new AggregateException(installError, rollbackError));
                }
                throw;
            }
            return transaction;
        }

        public void Dispose()
        {
            string directory = keepBackup ? next : transaction;
            try
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string HashIfExists(string path)
        {
            return File.Exists(path) ? ModuleCatalog.Hash(path) : null;
        }

        private sealed class Change
        {
            internal string Relative, Target, Pending, Saved, Hash;

            internal void Install()
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Target));
                if (Hash != null) Directory.CreateDirectory(Path.GetDirectoryName(Saved));
                if (Pending == null) File.Move(Target, Saved);
                else if (Hash != null) File.Replace(Pending, Target, Saved);
                else File.Move(Pending, Target);
            }

            internal void Restore()
            {
                if (Hash == null) File.Delete(Target);
                else if (Pending == null) File.Move(Saved, Target);
                else File.Replace(Saved, Target, null);
            }
        }
    }
}
