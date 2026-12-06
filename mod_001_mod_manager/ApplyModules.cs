using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using AnnihilatedModManager;

internal static class ApplyModules
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool offline = args.Length == 2 && args[0] == "--offline";
        string home = AppDomain.CurrentDomain.BaseDirectory;
        string root = Directory.GetParent(home.TrimEnd(Path.DirectorySeparatorChar)).Parent.FullName;
        string result = Path.Combine(home, "last-apply.log");
        try
        {
            if (args.Length != 2) throw new ArgumentException("Expected game PID and module selection.");
            using (var mutex = new Mutex(false, "Local\\Annihilated.ModManager.Apply"))
            {
                bool acquired;
                try { acquired = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) throw new InvalidOperationException("A module update is already running.");
                try
                {
                    if (!offline) WaitForGame(int.Parse(args[0]));
                    ModuleCatalog.Apply(root, int.Parse(args[1]), RequireGameClosed);
                    File.WriteAllText(result, DateTime.Now.ToString("s") + " Applied " + args[1]);
                }
                finally { mutex.ReleaseMutex(); }
            }
            return 0;
        }
        catch (Exception error)
        {
            File.WriteAllText(result, DateTime.Now.ToString("s") + " " + error);
            if (!offline) MessageBox.Show("应用 Mod 设置失败。详情见 last-apply.log。\n" + error.Message,
                "Mod 管理器", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void WaitForGame(int id)
    {
        Process game;
        try { game = Process.GetProcessById(id); }
        catch (ArgumentException) { return; }
        using (game)
        {
            if (game.ProcessName != "Annihilated" || !game.WaitForExit(90000))
                throw new InvalidOperationException("The game did not exit normally in time.");
        }
    }

    private static void RequireGameClosed()
    {
        var running = Process.GetProcessesByName("Annihilated");
        foreach (var game in running) game.Dispose();
        if (running.Length != 0) throw new InvalidOperationException("Annihilated is running.");
    }
}
