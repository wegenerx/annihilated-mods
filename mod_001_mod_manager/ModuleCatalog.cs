using System;
using System.Globalization;
using System.Reflection;
using System.IO;
using System.Security.Cryptography;

namespace AnnihilatedModManager
{
    internal static partial class ModuleCatalog
    {
        internal const int Save = 1, Treasure = 2, NewGamePlus = 4, ExitFix = 8, SkipCardQte = 16;
        internal const int Damage9999 = 32;
        internal const int All = Save | Treasure | NewGamePlus | ExitFix | SkipCardQte | Damage9999;
        internal const string NewGamePlusFile = "Annihilated.NewGamePlus.dll";
        internal const string SkipCardQteFile = "Annihilated.SkipCardQte.dll";
        internal const string Damage9999File = "Annihilated.Damage9999.dll";

        internal static readonly string[] GameHashes = {
            "AB27FAA27ABF2AE18431C1586662C0B4720F7F59DACEAF6399B6B5BB9F2C8E39",
            "F13E822CCFB403D1E177910E2792ACD3E8E1A1B5C71F0593FAC16C912C56F064",
            "05039F4EA2090456F3701257C4EB2D29825C045D1867580B416CC80F69049C6E",
            "582FCC701C697362E7C70ED076054C45B4E1234681C7155201CC4AE9E67972E2"
        };

        internal static readonly string[] UnityHashes = {
            "EEA205BECA44A252E1751E57EC5A1F866EEE2A9B4066263E5089BDE7D70C7350",
            "4D3EAC7CE939C5ABB4F9E3047488D5E187A8F0520D157C47445ABBF5B61FA706"
        };

        internal static string Home(string root)
        {
            return Path.Combine(root, "BepInEx", "AnnihilatedModManager");
        }

        internal static int Available(string root)
        {
            string modules = Path.Combine(Home(root), "modules");
            int flags = File.Exists(Path.Combine(modules, "game-1.dll")) ? Save : 0;
            if (File.Exists(Path.Combine(modules, "game-2.dll")) && File.Exists(Path.Combine(modules, "game-3.dll")))
                flags |= Treasure;
            if (File.Exists(Path.Combine(modules, "unity-0.dll")) && File.Exists(Path.Combine(modules, "unity-1.dll")))
                flags |= ExitFix;
            if (File.Exists(Path.Combine(modules, NewGamePlusFile))) flags |= NewGamePlus;
            if (File.Exists(Path.Combine(modules, SkipCardQteFile))) flags |= SkipCardQte;
            if (File.Exists(Path.Combine(modules, Damage9999File))) flags |= Damage9999;
            return flags;
        }

        internal static int NativeState(string file, string hash, string[] current, int multiplier)
        {
            int index = Array.IndexOf(current, hash);
            if (index >= 0) return index * multiplier;
            int state;
            if (TryLegacy(file, hash, out state)) return state;
            throw new IOException("无法识别游戏文件版本：" + file);
        }

        internal static bool TryLegacy(string name, string hash, out int state)
        {
            state = 0;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("compatibility"))
            {
                if (stream == null) return false;
                using (var reader = new StreamReader(stream))
                {
                    for (string line; (line = reader.ReadLine()) != null;)
                    {
                        if (line.Length == 0 || line.StartsWith("#")) continue;
                        string[] fields = line.Split(' ');
                        if (fields[0] != name || fields[1] != hash) continue;
                        if (fields.Length == 3) state = int.Parse(fields[2], CultureInfo.InvariantCulture);
                        return true;
                    }
                }
            }
            return false;
        }

        private static void RequireKnownPlugin(string path, string expected)
        {
            int ignored;
            string hash = Hash(path);
            if (hash != expected && !TryLegacy(Path.GetFileName(path), hash, out ignored))
                throw new IOException("无法识别 Mod 版本：" + path);
        }

        private static string PluginPath(string root, string file)
        {
            return Path.Combine(root, "BepInEx", "plugins", file);
        }

        internal static int ReadInstalled(string root)
        {
            int game = NativeState("GameAssembly.dll", Hash(Path.Combine(root, "GameAssembly.dll")), GameHashes, 1);
            int unity = NativeState("UnityPlayer.dll", Hash(Path.Combine(root, "UnityPlayer.dll")), UnityHashes, ExitFix);
            return game | unity
                | ReadPlugin(root, NewGamePlusFile, NewGamePlusHash, NewGamePlus)
                | ReadPlugin(root, SkipCardQteFile, SkipCardQteHash, SkipCardQte)
                | ReadPlugin(root, Damage9999File, Damage9999Hash, Damage9999);
        }

        private static int ReadPlugin(string root, string file, string hash, int flag)
        {
            string plugin = PluginPath(root, file);
            if (!File.Exists(plugin)) return 0;
            RequireKnownPlugin(plugin, hash);
            return flag;
        }

        internal static void Apply(string root, int desired, Action requireGameClosed)
        {
            if (desired < 0 || desired > All) throw new ArgumentOutOfRangeException("desired");
            int current = ReadInstalled(root);
            string modules = Path.Combine(Home(root), "modules");
            int game = desired & (Save | Treasure);
            int unity = (desired & ExitFix) / ExitFix;
            string gameSource = Path.Combine(modules, "game-" + game + ".dll");
            string unitySource = Path.Combine(modules, "unity-" + unity + ".dll");
            bool changeGame = ((current ^ desired) & (Save | Treasure)) != 0;
            bool changeUnity = ((current ^ desired) & ExitFix) != 0;

            if (changeGame) RequireHash(gameSource, GameHashes[game]);
            if (changeUnity) RequireHash(unitySource, UnityHashes[unity]);

            var changes = new System.Collections.Generic.List<Replacement>();
            string transaction = Path.Combine(Home(root), "apply-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(transaction);
            bool retainTransaction = false;
            try
            {
                if (changeGame) changes.Add(new Replacement(transaction, Path.Combine(root, "GameAssembly.dll"), gameSource));
                if (changeUnity) changes.Add(new Replacement(transaction, Path.Combine(root, "UnityPlayer.dll"), unitySource));
                StagePlugin(changes, transaction, root, modules, current, desired, NewGamePlus, NewGamePlusFile, NewGamePlusHash);
                StagePlugin(changes, transaction, root, modules, current, desired, SkipCardQte, SkipCardQteFile, SkipCardQteHash);
                StagePlugin(changes, transaction, root, modules, current, desired, Damage9999, Damage9999File, Damage9999Hash);
                int applied = 0;
                try
                {
                    requireGameClosed();
                    foreach (var change in changes)
                    {
                        requireGameClosed();
                        change.Install();
                        applied++;
                    }
                    if (ReadInstalled(root) != desired) throw new IOException("Module verification failed.");
                }
                catch (Exception installError)
                {
                    try
                    {
                        if (applied > 0) requireGameClosed();
                        for (int i = applied - 1; i >= 0; i--) changes[i].Restore();
                    }
                    catch (Exception rollbackError)
                    {
                        retainTransaction = true;
                        throw new IOException("Rollback files retained in " + transaction,
                            new AggregateException(installError, rollbackError));
                    }
                    throw;
                }
            }
            finally
            {
                if (!retainTransaction)
                {
                    foreach (string file in Directory.GetFiles(transaction)) File.Delete(file);
                    Directory.Delete(transaction);
                }
            }
        }

        private static void StagePlugin(System.Collections.Generic.List<Replacement> changes, string transaction,
            string root, string modules, int current, int desired, int flag, string file, string hash)
        {
            if (((current ^ desired) & flag) == 0) return;
            string source = null;
            if ((desired & flag) != 0)
            {
                source = Path.Combine(modules, file);
                RequireKnownPlugin(source, hash);
            }
            changes.Add(new Replacement(transaction, PluginPath(root, file), source));
        }

        private static void RequireHash(string path, string expected)
        {
            if (Hash(path) != expected) throw new IOException("Unexpected module fingerprint: " + path);
        }

        internal static string Hash(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        private sealed class Replacement
        {
            private readonly string target, staged, backup;
            private readonly bool targetExists;

            internal Replacement(string directory, string target, string source)
            {
                this.target = target;
                targetExists = File.Exists(target);
                string name = Path.GetFileName(target);
                backup = Path.Combine(directory, name + ".before");
                if (source == null) return;
                staged = Path.Combine(directory, name + ".next");
                File.Copy(source, staged);
            }

            internal void Install()
            {
                if (staged == null) File.Move(target, backup);
                else if (targetExists) File.Replace(staged, target, backup);
                else File.Move(staged, target);
            }

            internal void Restore()
            {
                if (!targetExists) File.Move(target, staged);
                else if (staged == null) File.Move(backup, target);
                else File.Replace(backup, target, null);
            }
        }
    }
}
