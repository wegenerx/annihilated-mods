using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using AnnihilatedModManager;

internal sealed class Installer : Form
{
    private const string Title = "勇者小队全灭了。 Mod 一键安装器";
    private static readonly string[] Names = { "随时存档" };
    private static readonly int[] Flags = { ModuleCatalog.Save };
    private const int DefaultSelection = ModuleCatalog.Save;

    private readonly TextBox folder = new TextBox { Dock = DockStyle.Fill };
    private readonly Button browse = new Button { Text = "浏览…", AutoSize = true };
    private readonly Button check = new Button { Text = "读取状态", AutoSize = true };
    private readonly Button install = new Button { Text = "安装 / 升级", AutoSize = true, Enabled = false };
    private readonly CheckedListBox modules = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, Enabled = false };
    private readonly Label status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
    private string inspectedPath;
    private int inspectedMask;
    private bool busy;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 0) return Command(args);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var form = new Installer()) Application.Run(form);
        return 0;
    }

    private static int Command(string[] args)
    {
        try
        {
            using (var package = new InstallerPackage())
            {
                string root = Path.GetFullPath(args[1]);
                var state = package.Inspect(root);
                if (args.Length == 2 && args[0] == "--inspect")
                    Console.WriteLine(state.Mask);
                else if (args.Length == 3 && args[0] == "--install")
                    Console.WriteLine(package.Install(root, int.Parse(args[2], CultureInfo.InvariantCulture), state.Mask) ?? "Already installed");
                else
                    throw new ArgumentException("Use --inspect <game directory> or --install <game directory> <module mask>.");
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private Installer()
    {
        Text = Title;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(640, 300);
        MinimumSize = new Size(560, 315);
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Font;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(18) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var heading = new Label {
            Text = "Mod 管理器 v" + InstallerRelease.Version + " · Steam 构建 " + InstallerRelease.SteamBuild,
            AutoSize = true, Margin = new Padding(3, 0, 3, 10)
        };
        var pathRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true };
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pathRow.Controls.Add(folder, 0, 0);
        pathRow.Controls.Add(browse, 1, 0);
        pathRow.Controls.Add(check, 2, 0);
        var prompt = new Label {
            AutoSize = true, Margin = new Padding(3, 9, 3, 5),
            Text = "勾选「随时存档」可一并启用该模块。管理器及加载器自动安装。"
        };
        modules.Items.AddRange(Names);
        status.Margin = new Padding(3, 9, 3, 5);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
        footer.Controls.Add(install);
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(pathRow, 0, 1);
        layout.Controls.Add(prompt, 0, 2);
        layout.Controls.Add(modules, 0, 3);
        layout.Controls.Add(status, 0, 4);
        layout.Controls.Add(footer, 0, 5);
        Controls.Add(layout);

        folder.TextChanged += delegate { ClearSelection("点击「读取状态」检查所选目录。"); };
        check.Click += async delegate { await InspectFolder(); };
        browse.Click += async delegate
        {
            using (var dialog = new FolderBrowserDialog { Description = "请选择包含 Annihilated.exe 的游戏目录", ShowNewFolderButton = false })
            {
                if (Directory.Exists(folder.Text)) dialog.SelectedPath = folder.Text;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                folder.Text = dialog.SelectedPath;
            }
            await InspectFolder();
        };
        install.Click += async delegate { await ApplySelection(); };
        Shown += async delegate
        {
            string path = FindSteamGame();
            if (path == null) ClearSelection("点击「浏览」选择游戏目录。可从 Steam → 管理 → 浏览本地文件找到它。");
            else
            {
                folder.Text = path;
                await InspectFolder();
            }
        };
        FormClosing += delegate(object sender, FormClosingEventArgs args) { args.Cancel = busy; };
    }

    private void ClearSelection(string message)
    {
        inspectedPath = null;
        for (int index = 0; index < Flags.Length; index++) modules.SetItemChecked(index, false);
        modules.Enabled = install.Enabled = false;
        status.Text = message;
    }

    private void SetBusy(bool value)
    {
        busy = value;
        browse.Enabled = check.Enabled = folder.Enabled = !value;
        install.Enabled = modules.Enabled = !value && inspectedPath != null;
        UseWaitCursor = value;
    }

    private async Task InspectFolder()
    {
        ClearSelection("正在读取游戏文件…");
        SetBusy(true);
        try
        {
            if (String.IsNullOrWhiteSpace(folder.Text))
                throw new IOException("请先点击「浏览」，选择游戏目录。");
            string path = Path.GetFullPath(folder.Text.Trim().Trim('"'));
            var state = await Task.Run(() =>
            {
                using (var package = new InstallerPackage()) return package.Inspect(path);
            });
            inspectedPath = path;
            inspectedMask = state.Mask;
            int selection = state.HasMods ? state.Mask : DefaultSelection;
            for (int index = 0; index < Flags.Length; index++)
                modules.SetItemChecked(index, (selection & Flags[index]) != 0);
            status.Text = state.HasMods
                ? "已读取随时存档状态。取消勾选可停用随时存档，其他已装模块保持原样。"
                : "首次安装默认启用随时存档。取消勾选可只安装管理器。";
        }
        catch (Exception error) { ClearSelection(error.Message); }
        finally { SetBusy(false); }
    }

    private async Task ApplySelection()
    {
        string path = inspectedPath;
        int previous = inspectedMask;
        int desired = 0;
        for (int index = 0; index < Flags.Length; index++)
            if (modules.GetItemChecked(index)) desired |= Flags[index];
        SetBusy(true);
        status.Text = "正在校验、安装并备份原文件…";
        try
        {
            string backup = await Task.Run(() =>
            {
                using (var package = new InstallerPackage()) return package.Install(path, desired, previous);
            });
            inspectedMask = (previous & ~ModuleCatalog.Save) | desired;
            status.Text = backup == null ? "所选模块和管理器已是此版本。" : "安装完成。现在可以从 Steam 启动游戏。";
            if (backup != null)
                MessageBox.Show(this, status.Text + "\n\n备份目录\n" + backup, Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception error)
        {
            status.Text = "安装未完成。可重新读取状态后重试。";
            MessageBox.Show(this, error.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { SetBusy(false); }
    }

    private static string FindSteamGame()
    {
        try
        {
            var steamRoots = new List<string>();
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
            {
                var root = key == null ? null : key.GetValue("SteamPath") as string;
                if (!String.IsNullOrEmpty(root)) steamRoots.Add(root);
            }
            steamRoots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
            foreach (var root in steamRoots)
            {
                var libraries = new List<string> { root };
                var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                    foreach (Match match in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
                        libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
                foreach (var library in libraries)
                {
                    string steamapps = Path.Combine(library, "steamapps");
                    string manifest = Path.Combine(steamapps, "appmanifest_2638080.acf");
                    string name = "Annihilated";
                    if (File.Exists(manifest))
                    {
                        var match = Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
                        if (match.Success && Path.GetFileName(match.Groups[1].Value) == match.Groups[1].Value)
                            name = match.Groups[1].Value;
                    }
                    var candidate = Path.Combine(steamapps, "common", name);
                    if (InstallerPackage.IsGameFolder(candidate)) return Path.GetFullPath(candidate);
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }
}
