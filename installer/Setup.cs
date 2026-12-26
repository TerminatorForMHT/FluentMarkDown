// Fluent Markdown 安装 / 卸载程序（C# 5，由 .NET Framework 4.x 的 csc.exe 编译）。
// build-release.ps1 在编译出的 stub exe 末尾追加负载 zip：[stub][payload][8 字节长度][8 字节魔数 "FMDSTUP1"]。
// 安装时把自身负载解压到 %LOCALAPPDATA%\Programs\FluentMarkdown，创建快捷方式并写入 HKCU 卸载项；
// 负载中带有同一份 stub 的副本 Uninstall.exe，按文件名或 --uninstall 进入卸载模式。
// 支持静默参数：--silent、--dir=<路径>、--no-shortcuts、--no-launch、--uninstall。

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class SetupProgram
{
    internal const string AppName = "Fluent Markdown";
    internal const string AppExe = "FluentMarkdown.App.exe";
    internal const string UninstallerExe = "Uninstall.exe";
    internal const string ShortcutName = "Fluent Markdown.lnk";
    internal const string RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\FluentMarkdown";
    internal const string PayloadMagic = "FMDSTUP1";
    internal const string ShortcutDescription = "Fluent Markdown — Markdown 写作与预览";

    internal static bool Silent;
    internal static bool NoShortcuts;
    internal static bool NoLaunch;
    internal static string TargetDirOption = "";

    [STAThread]
    private static int Main(string[] args)
    {
        bool uninstall = false;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i] ?? "";
            if (string.Equals(arg, "--silent", StringComparison.OrdinalIgnoreCase)) Silent = true;
            else if (string.Equals(arg, "--uninstall", StringComparison.OrdinalIgnoreCase)) uninstall = true;
            else if (string.Equals(arg, "--no-shortcuts", StringComparison.OrdinalIgnoreCase)) NoShortcuts = true;
            else if (string.Equals(arg, "--no-launch", StringComparison.OrdinalIgnoreCase)) NoLaunch = true;
            else if (arg.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase)) TargetDirOption = arg.Substring(6).Trim('"');
        }

        bool runningUninstaller = string.Equals(
            Path.GetFileName(Application.ExecutablePath),
            UninstallerExe,
            StringComparison.OrdinalIgnoreCase);
        uninstall = uninstall || runningUninstaller;

        string targetDir = ResolveTargetDir(uninstall, runningUninstaller);

        if (Silent)
        {
            try
            {
                if (uninstall)
                {
                    SetupEngine.Uninstall(targetDir, null);
                    SetupEngine.ScheduleDirectoryCleanup(targetDir);
                    return 0;
                }

                string exe = SetupEngine.Install(targetDir, !NoShortcuts, null);
                if (!NoLaunch)
                {
                    SetupEngine.Launch(exe, Path.GetDirectoryName(exe));
                }

                return 0;
            }
            catch
            {
                return 1;
            }
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (uninstall)
        {
            UninstallForm uninstallForm = new UninstallForm(targetDir);
            Application.Run(uninstallForm);
            return uninstallForm.ExitCode;
        }

        SetupForm setupForm = new SetupForm(targetDir);
        Application.Run(setupForm);
        return setupForm.ExitCode;
    }

    private static string ResolveTargetDir(bool uninstall, bool runningUninstaller)
    {
        if (!string.IsNullOrEmpty(TargetDirOption))
        {
            return Path.GetFullPath(TargetDirOption);
        }

        if (uninstall && runningUninstaller)
        {
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            if (!string.IsNullOrEmpty(dir))
            {
                return dir;
            }
        }

        return SetupEngine.DefaultInstallDir;
    }
}

/// <summary>安装 / 卸载的实际文件操作，UI 与静默模式共用。</summary>
internal static class SetupEngine
{
    private const BindingFlags MethodFlags = BindingFlags.InvokeMethod;
    private const BindingFlags PropertyFlags = BindingFlags.SetProperty;

    internal static string DefaultInstallDir
    {
        get
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Programs\FluentMarkdown");
        }
    }

    private static string StartMenuShortcut
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), SetupProgram.ShortcutName); }
    }

    private static string DesktopShortcut
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), SetupProgram.ShortcutName); }
    }

    internal static bool IsDriveRoot(string fullPath)
    {
        string root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root))
        {
            return false;
        }

        return string.Equals(fullPath.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
    }

    internal static string NormalizeTargetDir(string targetDir)
    {
        if (string.IsNullOrEmpty(targetDir) || !Path.IsPathRooted(targetDir))
        {
            throw new InvalidOperationException("安装位置无效，请选择绝对路径。");
        }

        string full = Path.GetFullPath(targetDir).TrimEnd('\\');
        if (IsDriveRoot(full))
        {
            throw new InvalidOperationException("请选择磁盘根目录之外的文件夹作为安装位置。");
        }

        return full;
    }

    /// <summary>执行安装，返回主程序 exe 的完整路径。report 可为 null（静默模式）。</summary>
    internal static string Install(string targetDir, bool desktopShortcut, Action<int, string> report)
    {
        string full = NormalizeTargetDir(targetDir);

        Report(report, 3, "正在准备安装目录…");
        StopRunningApp(full);
        DeleteDirectory(full);
        Directory.CreateDirectory(full);

        Report(report, 12, "正在解压程序文件…");
        string tempZip = Path.Combine(Path.GetTempPath(), "FluentMarkdownSetup-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            ExtractPayload(tempZip);
            ZipFile.ExtractToDirectory(tempZip, full);
        }
        finally
        {
            try
            {
                if (File.Exists(tempZip))
                {
                    File.Delete(tempZip);
                }
            }
            catch
            {
                // 临时文件清理失败不影响安装结果。
            }
        }

        string exePath = Path.Combine(full, SetupProgram.AppExe);
        string uninstallerPath = Path.Combine(full, SetupProgram.UninstallerExe);
        if (!File.Exists(exePath))
        {
            throw new InvalidOperationException("安装包中缺少主程序文件，请重新下载安装包。");
        }

        if (!File.Exists(uninstallerPath))
        {
            throw new InvalidOperationException("安装包中缺少卸载程序，请重新下载安装包。");
        }

        if (!SetupProgram.NoShortcuts)
        {
            Report(report, 74, "正在创建开始菜单快捷方式…");
            CreateShortcut(StartMenuShortcut, exePath, full, SetupProgram.ShortcutDescription);
            if (desktopShortcut)
            {
                Report(report, 80, "正在创建桌面快捷方式…");
                CreateShortcut(DesktopShortcut, exePath, full, SetupProgram.ShortcutDescription);
            }
            else
            {
                TryDeleteFile(DesktopShortcut);
            }
        }

        Report(report, 90, "正在写入卸载信息…");
        WriteUninstallEntry(full, exePath, uninstallerPath);

        Report(report, 100, "安装完成");
        return exePath;
    }

    /// <summary>执行卸载：关闭程序、移除快捷方式与注册表项、删除程序文件。</summary>
    internal static void Uninstall(string targetDir, Action<int, string> report)
    {
        string full = NormalizeTargetDir(targetDir);

        Report(report, 10, "正在关闭正在运行的程序…");
        StopRunningApp(full);

        Report(report, 25, "正在移除快捷方式…");
        TryDeleteFile(StartMenuShortcut);
        TryDeleteFile(DesktopShortcut);

        Report(report, 40, "正在移除卸载信息…");
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(SetupProgram.RegistryPath, false);
        }
        catch
        {
            // 注册表项不存在或无法访问时继续清理文件。
        }

        Report(report, 55, "正在删除程序文件…");
        DeleteInstallFiles(full);

        Report(report, 100, "卸载完成");
    }

    internal static void Launch(string exePath, string workingDir)
    {
        try
        {
            ProcessStartInfo info = new ProcessStartInfo(exePath);
            info.WorkingDirectory = string.IsNullOrEmpty(workingDir) ? Path.GetDirectoryName(exePath) : workingDir;
            info.UseShellExecute = true;
            Process.Start(info);
        }
        catch
        {
            // 启动失败不影响安装结果。
        }
    }

    /// <summary>进程退出后延迟 2 秒用 cmd 删除安装目录（卸载器自身 exe 正在被运行，无法立即删除）。</summary>
    internal static void ScheduleDirectoryCleanup(string targetDir)
    {
        try
        {
            string trimmed = targetDir.TrimEnd('\\', '/');
            if (trimmed.Length == 0 || IsDriveRoot(trimmed))
            {
                return;
            }

            ProcessStartInfo info = new ProcessStartInfo();
            info.FileName = "cmd.exe";
            info.Arguments = "/c ping -n 3 127.0.0.1 >nul & rmdir /s /q \"" + trimmed + "\"";
            info.CreateNoWindow = true;
            info.UseShellExecute = false;
            info.WindowStyle = ProcessWindowStyle.Hidden;
            Process.Start(info);
        }
        catch
        {
            // 清理失败时保留目录，不影响卸载结果。
        }
    }

    private static void Report(Action<int, string> report, int percent, string text)
    {
        if (report != null)
        {
            report(percent, text);
        }
    }

    /// <summary>从自身文件尾部读取 [8 字节负载长度][8 字节魔数]，把负载 zip 写到 destinationZip。</summary>
    private static void ExtractPayload(string destinationZip)
    {
        string self = Application.ExecutablePath;
        using (FileStream input = new FileStream(self, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (input.Length < 16)
            {
                throw new InvalidOperationException("安装包不完整，找不到安装数据。");
            }

            input.Seek(-16, SeekOrigin.End);
            byte[] tail = ReadExact(input, 16);
            string magic = System.Text.Encoding.ASCII.GetString(tail, 8, 8);
            if (!string.Equals(magic, SetupProgram.PayloadMagic, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("找不到安装数据，安装包可能已损坏。");
            }

            long payloadLength = BitConverter.ToInt64(tail, 0);
            long offset = input.Length - 16 - payloadLength;
            if (payloadLength <= 0 || offset <= 0)
            {
                throw new InvalidOperationException("安装数据长度无效，安装包可能已损坏。");
            }

            input.Seek(offset, SeekOrigin.Begin);
            using (FileStream output = new FileStream(destinationZip, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[81920];
                long remaining = payloadLength;
                while (remaining > 0)
                {
                    int read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                    if (read <= 0)
                    {
                        throw new InvalidOperationException("读取安装数据失败，安装包可能已损坏。");
                    }

                    output.Write(buffer, 0, read);
                    remaining -= read;
                }
            }
        }
    }

    private static byte[] ReadExact(Stream stream, int count)
    {
        byte[] buffer = new byte[count];
        int offset = 0;
        while (offset < count)
        {
            int read = stream.Read(buffer, offset, count - offset);
            if (read <= 0)
            {
                throw new InvalidOperationException("读取安装数据失败。");
            }

            offset += read;
        }

        return buffer;
    }

    private static void StopRunningApp(string dir)
    {
        string prefix = dir.TrimEnd('\\') + "\\";
        Process[] processes = Process.GetProcessesByName("FluentMarkdown.App");
        foreach (Process process in processes)
        {
            try
            {
                string path = process.MainModule.FileName;
                if (!string.IsNullOrEmpty(path) && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    process.CloseMainWindow();
                    if (!process.WaitForExit(2500))
                    {
                        process.Kill();
                        process.WaitForExit(1500);
                    }
                }
            }
            catch
            {
                // 无法访问进程信息时跳过。
            }
            finally
            {
                process.Dispose();
            }
        }
    }

    private static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        for (int attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                Directory.Delete(path, true);
                return;
            }
            catch
            {
                if (attempt == 5)
                {
                    throw new IOException("无法清理安装目录，请先关闭正在运行的 Fluent Markdown 后重试：\n" + path);
                }

                Thread.Sleep(250);
            }
        }
    }

    private static void DeleteInstallFiles(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return;
        }

        string self = Path.GetFullPath(Application.ExecutablePath);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                string[] files = Directory.GetFiles(dir);
                foreach (string file in files)
                {
                    if (string.Equals(Path.GetFullPath(file), self, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    TryDeleteFile(file);
                }

                string[] subDirs = Directory.GetDirectories(dir);
                foreach (string sub in subDirs)
                {
                    try
                    {
                        Directory.Delete(sub, true);
                    }
                    catch
                    {
                        // 单个子目录清理失败不阻断其余清理。
                    }
                }

                break;
            }
            catch
            {
                Thread.Sleep(200);
            }
        }

        // 卸载器不在安装目录时（例如 Setup.exe --uninstall），立即尝试移除整个目录。
        if (!self.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch
            {
                // 目录仍被占用时由延迟清理兜底。
            }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 文件被占用或不存在时忽略。
        }
    }

    private static void CreateShortcut(string lnkPath, string targetExe, string workingDir, string description)
    {
        string folder = Path.GetDirectoryName(lnkPath);
        if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder);
        }

        Type shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null)
        {
            throw new InvalidOperationException("当前系统缺少 WScript.Shell，无法创建快捷方式。");
        }

        object shell = Activator.CreateInstance(shellType);
        try
        {
            object shortcut = shellType.InvokeMember("CreateShortcut", MethodFlags, null, shell, new object[] { lnkPath });
            if (shortcut == null)
            {
                throw new InvalidOperationException("无法创建快捷方式：" + lnkPath);
            }

            Type type = shortcut.GetType();
            type.InvokeMember("TargetPath", PropertyFlags, null, shortcut, new object[] { targetExe });
            type.InvokeMember("WorkingDirectory", PropertyFlags, null, shortcut, new object[] { workingDir });
            type.InvokeMember("Description", PropertyFlags, null, shortcut, new object[] { description });
            type.InvokeMember("IconLocation", PropertyFlags, null, shortcut, new object[] { targetExe + ",0" });
            type.InvokeMember("Save", MethodFlags, null, shortcut, null);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void WriteUninstallEntry(string dir, string exePath, string uninstallerPath)
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(SetupProgram.RegistryPath, false);
        }
        catch
        {
            // 旧项不存在时忽略。
        }

        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SetupProgram.RegistryPath))
        {
            if (key == null)
            {
                throw new InvalidOperationException("无法写入卸载信息（注册表不可写）。");
            }

            key.SetValue("DisplayName", SetupProgram.AppName);
            key.SetValue("DisplayVersion", SetupInfo.Version);
            key.SetValue("Publisher", SetupProgram.AppName);
            key.SetValue("DisplayIcon", exePath + ",0");
            key.SetValue("InstallLocation", dir);
            key.SetValue("UninstallString", "\"" + uninstallerPath + "\"");
            key.SetValue("QuietUninstallString", "\"" + uninstallerPath + "\" --silent");
            key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            long bytes = GetDirectorySize(dir);
            int sizeKb = (int)Math.Max(1, Math.Min(int.MaxValue, bytes / 1024));
            key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
        }
    }

    private static long GetDirectorySize(string dir)
    {
        long total = 0;
        try
        {
            string[] files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);
            foreach (string file in files)
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch
                {
                    // 单个文件无法读取大小时忽略。
                }
            }
        }
        catch
        {
            // 统计失败时返回 0。
        }

        return total;
    }
}

/// <summary>Fluent 风格的配色与控件工厂（安装器窗口专用，与主程序浅色色板一致）。</summary>
internal static class UiTheme
{
    internal static readonly Color Back = Color.FromArgb(243, 243, 243);
    internal static readonly Color Surface = Color.White;
    internal static readonly Color TextPrimary = Color.FromArgb(26, 26, 26);
    internal static readonly Color TextSecondary = Color.FromArgb(90, 90, 90);
    internal static readonly Color TextTertiary = Color.FromArgb(128, 128, 128);
    internal static readonly Color Accent = Color.FromArgb(15, 108, 189);
    internal static readonly Color AccentHover = Color.FromArgb(12, 95, 168);
    internal static readonly Color AccentPressed = Color.FromArgb(10, 80, 142);
    internal static readonly Color Stroke = Color.FromArgb(229, 229, 229);
    internal static readonly Color Hover = Color.FromArgb(245, 245, 245);

    internal static Font CreateFont(float size, FontStyle style)
    {
        return new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
    }

    internal static Font CreateFont(float size)
    {
        return CreateFont(size, FontStyle.Regular);
    }

    internal static Bitmap LoadAppBitmap(int size)
    {
        try
        {
            using (Icon icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            {
                if (icon == null)
                {
                    return null;
                }

                using (Bitmap source = icon.ToBitmap())
                {
                    Bitmap result = new Bitmap(size, size);
                    using (Graphics graphics = Graphics.FromImage(result))
                    {
                        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        graphics.DrawImage(source, 0, 0, size, size);
                    }

                    return result;
                }
            }
        }
        catch
        {
            return null;
        }
    }

    internal static Panel CreateHeader(string title, string subtitle)
    {
        Panel panel = new Panel();
        panel.Dock = DockStyle.Top;
        panel.Height = 88;
        panel.BackColor = Color.White;
        panel.Paint += delegate(object sender, PaintEventArgs e)
        {
            using (Pen pen = new Pen(Stroke))
            {
                e.Graphics.DrawLine(pen, 0, panel.Height - 1, panel.Width, panel.Height - 1);
            }
        };

        PictureBox picture = new PictureBox();
        picture.Location = new Point(24, 22);
        picture.Size = new Size(44, 44);
        picture.SizeMode = PictureBoxSizeMode.Zoom;
        picture.BackColor = Color.Transparent;
        picture.Image = LoadAppBitmap(88);
        panel.Controls.Add(picture);

        Label titleLabel = new Label();
        titleLabel.AutoSize = true;
        titleLabel.Text = title;
        titleLabel.Font = CreateFont(15F, FontStyle.Bold);
        titleLabel.ForeColor = TextPrimary;
        titleLabel.BackColor = Color.Transparent;
        titleLabel.Location = new Point(84, 20);
        panel.Controls.Add(titleLabel);

        Label subtitleLabel = new Label();
        subtitleLabel.AutoSize = true;
        subtitleLabel.Text = subtitle;
        subtitleLabel.Font = CreateFont(9F, FontStyle.Regular);
        subtitleLabel.ForeColor = TextSecondary;
        subtitleLabel.BackColor = Color.Transparent;
        subtitleLabel.Location = new Point(86, 50);
        panel.Controls.Add(subtitleLabel);

        return panel;
    }

    internal static Button CreatePrimaryButton(string text)
    {
        Button button = new Button();
        button.Text = text;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = Accent;
        button.ForeColor = Color.White;
        button.Font = CreateFont(9F, FontStyle.Bold);
        button.Cursor = Cursors.Hand;
        button.UseVisualStyleBackColor = false;
        button.FlatAppearance.MouseOverBackColor = AccentHover;
        button.FlatAppearance.MouseDownBackColor = AccentPressed;
        return button;
    }

    internal static Button CreateSecondaryButton(string text)
    {
        Button button = new Button();
        button.Text = text;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Color.FromArgb(209, 209, 209);
        button.BackColor = Color.White;
        button.ForeColor = TextPrimary;
        button.Font = CreateFont(9F, FontStyle.Regular);
        button.Cursor = Cursors.Hand;
        button.UseVisualStyleBackColor = false;
        button.FlatAppearance.MouseOverBackColor = Hover;
        button.FlatAppearance.MouseDownBackColor = Color.FromArgb(235, 235, 235);
        return button;
    }

    internal static Panel CreateDivider(int y, int width)
    {
        Panel line = new Panel();
        line.BackColor = Stroke;
        line.Location = new Point(0, y);
        line.Size = new Size(width, 1);
        line.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        return line;
    }
}

internal abstract class FluentFormBase : Form
{
    protected FluentFormBase()
    {
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = UiTheme.Back;
        Font = UiTheme.CreateFont(9F);
        try
        {
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        }
        catch
        {
            // 取不到图标时使用系统默认图标。
        }
    }

    /// <summary>
    /// 必须在派生窗体设置完 ClientSize 与全部控件之后再启用 DPI 自动缩放。
    /// AutoScale 以启用时刻的窗体布局为基准：若在基类构造函数里提前开启，
    /// 派生类随后设置的坐标与尺寸不会参与缩放，高 DPI 下点值字体放大而控件框不变，文字会被裁切。
    /// </summary>
    protected void EnableDpiScaling()
    {
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
    }

    protected static Label CreateLabel(string text, float size, Color color, Point location, bool bold)
    {
        Label label = new Label();
        label.Text = text;
        label.AutoSize = true;
        label.Font = bold ? UiTheme.CreateFont(size, FontStyle.Bold) : UiTheme.CreateFont(size, FontStyle.Regular);
        label.ForeColor = color;
        label.BackColor = Color.Transparent;
        label.Location = location;
        return label;
    }
}

internal sealed class InstallRequest
{
    internal string Dir;
    internal bool Desktop;
}

internal sealed class SetupForm : FluentFormBase
{
    private readonly TextBox _dirBox;
    private readonly Button _browse;
    private readonly CheckBox _desktop;
    private readonly CheckBox _launch;
    private readonly Label _info;
    private readonly ProgressBar _progress;
    private readonly Label _status;
    private readonly Button _primary;
    private readonly Button _cancel;
    private readonly Label _doneTitle;
    private readonly Label _doneDetail;
    private readonly BackgroundWorker _worker;
    private bool _busy;
    private bool _finished;
    private string _installedExe = "";

    public int ExitCode { get; private set; }

    public SetupForm(string defaultDir)
    {
        Text = "安装 " + SetupProgram.AppName;
        ClientSize = new Size(560, 396);

        Controls.Add(UiTheme.CreateHeader(
            SetupProgram.AppName,
            "安装程序 · 版本 " + SetupInfo.Version + " · " + SetupInfo.Runtime));

        Label dirLabel = CreateLabel("安装位置", 9F, UiTheme.TextPrimary, new Point(24, 106), true);
        Controls.Add(dirLabel);

        _dirBox = new TextBox();
        _dirBox.Location = new Point(24, 130);
        _dirBox.Size = new Size(424, 26);
        _dirBox.Text = defaultDir;
        _dirBox.Font = UiTheme.CreateFont(9.5F);
        Controls.Add(_dirBox);

        _browse = UiTheme.CreateSecondaryButton("浏览…");
        _browse.Location = new Point(456, 128);
        _browse.Size = new Size(80, 28);
        _browse.Click += OnBrowse;
        Controls.Add(_browse);

        _desktop = new CheckBox();
        _desktop.Text = "创建桌面快捷方式";
        _desktop.AutoSize = true;
        _desktop.Checked = true;
        _desktop.Location = new Point(24, 176);
        _desktop.Font = UiTheme.CreateFont(9.5F);
        _desktop.ForeColor = UiTheme.TextPrimary;
        Controls.Add(_desktop);

        _launch = new CheckBox();
        _launch.Text = "安装完成后启动 Fluent Markdown";
        _launch.AutoSize = true;
        _launch.Checked = true;
        _launch.Location = new Point(24, 206);
        _launch.Font = UiTheme.CreateFont(9.5F);
        _launch.ForeColor = UiTheme.TextPrimary;
        Controls.Add(_launch);

        _info = new Label();
        _info.Text = "将安装到当前用户目录，无需管理员权限。\n升级安装会替换同名文件；你的文档与个人设置不会被修改。";
        _info.Location = new Point(24, 244);
        _info.Size = new Size(512, 40);
        _info.ForeColor = UiTheme.TextSecondary;
        _info.BackColor = Color.Transparent;
        _info.Font = UiTheme.CreateFont(8.5F);
        Controls.Add(_info);

        _progress = new ProgressBar();
        _progress.Location = new Point(24, 296);
        _progress.Size = new Size(512, 10);
        _progress.Minimum = 0;
        _progress.Maximum = 100;
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Visible = false;
        Controls.Add(_progress);

        _status = new Label();
        _status.Text = "";
        _status.AutoSize = false;
        _status.Location = new Point(24, 312);
        _status.Size = new Size(512, 20);
        _status.ForeColor = UiTheme.TextSecondary;
        _status.BackColor = Color.Transparent;
        _status.Font = UiTheme.CreateFont(8.5F);
        Controls.Add(_status);

        _doneTitle = CreateLabel("安装完成", 16F, UiTheme.TextPrimary, new Point(24, 116), true);
        _doneTitle.Visible = false;
        Controls.Add(_doneTitle);

        _doneDetail = new Label();
        _doneDetail.Text = "";
        _doneDetail.AutoSize = false;
        _doneDetail.Location = new Point(24, 162);
        _doneDetail.Size = new Size(512, 140);
        _doneDetail.ForeColor = UiTheme.TextSecondary;
        _doneDetail.BackColor = Color.Transparent;
        _doneDetail.Font = UiTheme.CreateFont(9.5F);
        _doneDetail.Visible = false;
        Controls.Add(_doneDetail);

        Controls.Add(UiTheme.CreateDivider(340, 560));

        _primary = UiTheme.CreatePrimaryButton("安装");
        _primary.Location = new Point(356, 352);
        _primary.Size = new Size(88, 32);
        _primary.Click += OnPrimaryClick;
        Controls.Add(_primary);

        _cancel = UiTheme.CreateSecondaryButton("取消");
        _cancel.Location = new Point(452, 352);
        _cancel.Size = new Size(84, 32);
        _cancel.Click += delegate { Close(); };
        Controls.Add(_cancel);

        AcceptButton = _primary;
        CancelButton = _cancel;

        _worker = new BackgroundWorker();
        _worker.WorkerReportsProgress = true;
        _worker.DoWork += OnWorkerDoWork;
        _worker.ProgressChanged += OnWorkerProgress;
        _worker.RunWorkerCompleted += OnWorkerCompleted;

        FormClosing += OnFormClosing;
        EnableDpiScaling();
    }

    private void OnBrowse(object sender, EventArgs e)
    {
        using (FolderBrowserDialog dialog = new FolderBrowserDialog())
        {
            dialog.Description = "选择 Fluent Markdown 的安装位置";
            dialog.ShowNewFolderButton = true;
            string current = _dirBox.Text.Trim().Trim('"');
            if (Directory.Exists(current))
            {
                dialog.SelectedPath = current;
            }
            else
            {
                try
                {
                    string parent = Path.GetDirectoryName(current);
                    if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                    {
                        dialog.SelectedPath = parent;
                    }
                }
                catch
                {
                    // 路径解析失败时使用默认起始目录。
                }
            }

            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _dirBox.Text = Path.Combine(dialog.SelectedPath, "FluentMarkdown");
            }
        }
    }

    private void OnPrimaryClick(object sender, EventArgs e)
    {
        if (_finished)
        {
            if (_launch.Checked && !string.IsNullOrEmpty(_installedExe))
            {
                SetupEngine.Launch(_installedExe, Path.GetDirectoryName(_installedExe));
            }

            Close();
            return;
        }

        StartInstall();
    }

    private void StartInstall()
    {
        string raw = _dirBox.Text.Trim().Trim('"');
        if (raw.Length == 0)
        {
            MessageBox.Show(this, "请输入安装位置。", SetupProgram.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!Path.IsPathRooted(raw))
        {
            MessageBox.Show(this, "请输入完整的安装路径（例如 C:\\Users\\你\\AppData\\Local\\Programs\\FluentMarkdown）。", SetupProgram.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        string full;
        try
        {
            full = SetupEngine.NormalizeTargetDir(raw);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, SetupProgram.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (Directory.Exists(full))
        {
            bool hasInstalledExe = File.Exists(Path.Combine(full, SetupProgram.AppExe));
            bool hasEntries = false;
            try
            {
                hasEntries = Directory.GetFileSystemEntries(full).Length > 0;
            }
            catch
            {
                hasEntries = true;
            }

            if (hasEntries && !hasInstalledExe)
            {
                DialogResult answer = MessageBox.Show(
                    this,
                    "目标文件夹已有其他内容，继续安装会先清空该文件夹。\n\n" + full + "\n\n是否继续？",
                    SetupProgram.AppName,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes)
                {
                    return;
                }
            }
        }

        _dirBox.Text = full;
        _busy = true;
        SetInputsEnabled(false);
        _progress.Value = 0;
        _progress.Visible = true;
        _status.Text = "正在准备安装…";
        _primary.Enabled = false;
        _cancel.Enabled = false;

        InstallRequest request = new InstallRequest();
        request.Dir = full;
        request.Desktop = _desktop.Checked;
        _worker.RunWorkerAsync(request);
    }

    private void SetInputsEnabled(bool enabled)
    {
        _dirBox.Enabled = enabled;
        _browse.Enabled = enabled;
        _desktop.Enabled = enabled;
        _launch.Enabled = enabled;
    }

    private void OnWorkerDoWork(object sender, DoWorkEventArgs e)
    {
        InstallRequest request = (InstallRequest)e.Argument;
        e.Result = SetupEngine.Install(
            request.Dir,
            request.Desktop,
            delegate(int percent, string text)
            {
                _worker.ReportProgress(percent, text);
            });
    }

    private void OnWorkerProgress(object sender, ProgressChangedEventArgs e)
    {
        int value = Math.Max(0, Math.Min(100, e.ProgressPercentage));
        if (value > _progress.Value)
        {
            _progress.Value = value;
        }

        string text = e.UserState as string;
        if (text != null)
        {
            _status.Text = text;
        }
    }

    private void OnWorkerCompleted(object sender, RunWorkerCompletedEventArgs e)
    {
        _busy = false;
        if (e.Error != null)
        {
            _progress.Visible = false;
            _status.Text = "";
            SetInputsEnabled(true);
            _primary.Enabled = true;
            _cancel.Enabled = true;
            MessageBox.Show(
                this,
                "安装失败：\n" + e.Error.Message,
                SetupProgram.AppName,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        _installedExe = e.Result as string ?? "";
        ShowFinished();
    }

    private void ShowFinished()
    {
        _finished = true;
        ExitCode = 0;
        _dirBox.Visible = false;
        _browse.Visible = false;
        _desktop.Visible = false;
        _launch.Visible = false;
        _info.Visible = false;
        _progress.Visible = false;
        _status.Visible = false;
        _doneTitle.Visible = true;
        _doneDetail.Text = "Fluent Markdown " + SetupInfo.Version + " 已安装到：\n"
            + _dirBox.Text
            + "\n\n可从开始菜单或桌面快捷方式启动；之后可在 Windows「设置 → 应用」中卸载。";
        _doneDetail.Visible = true;
        _primary.Text = "完成";
        _primary.Enabled = true;
        _cancel.Visible = false;
        _primary.Focus();
    }

    private void OnFormClosing(object sender, FormClosingEventArgs e)
    {
        if (_busy && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
        }
    }
}

internal sealed class UninstallForm : FluentFormBase
{
    private readonly string _dir;
    private readonly Label _desc;
    private readonly Label _location;
    private readonly ProgressBar _progress;
    private readonly Label _status;
    private readonly Button _primary;
    private readonly Button _cancel;
    private readonly BackgroundWorker _worker;
    private bool _busy;
    private bool _finished;

    public int ExitCode { get; private set; }

    public UninstallForm(string dir)
    {
        _dir = dir;
        Text = "卸载 " + SetupProgram.AppName;
        ClientSize = new Size(500, 300);

        Controls.Add(UiTheme.CreateHeader(
            SetupProgram.AppName,
            "卸载程序 · 版本 " + SetupInfo.Version));

        _desc = new Label();
        _desc.Text = "将移除 Fluent Markdown 的程序文件、快捷方式和卸载项。你的文档与个人设置不会被删除。";
        _desc.AutoSize = false;
        _desc.Location = new Point(24, 106);
        _desc.Size = new Size(452, 44);
        _desc.ForeColor = UiTheme.TextPrimary;
        _desc.BackColor = Color.Transparent;
        _desc.Font = UiTheme.CreateFont(9.5F);
        Controls.Add(_desc);

        _location = new Label();
        _location.Text = "安装位置：" + dir;
        _location.AutoSize = false;
        _location.AutoEllipsis = true;
        _location.Location = new Point(24, 158);
        _location.Size = new Size(452, 20);
        _location.ForeColor = UiTheme.TextTertiary;
        _location.BackColor = Color.Transparent;
        _location.Font = UiTheme.CreateFont(8.5F);
        Controls.Add(_location);

        _progress = new ProgressBar();
        _progress.Location = new Point(24, 196);
        _progress.Size = new Size(452, 10);
        _progress.Minimum = 0;
        _progress.Maximum = 100;
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Visible = false;
        Controls.Add(_progress);

        _status = new Label();
        _status.Text = "";
        _status.AutoSize = false;
        _status.Location = new Point(24, 212);
        _status.Size = new Size(452, 20);
        _status.ForeColor = UiTheme.TextSecondary;
        _status.BackColor = Color.Transparent;
        _status.Font = UiTheme.CreateFont(8.5F);
        Controls.Add(_status);

        Controls.Add(UiTheme.CreateDivider(244, 500));

        _primary = UiTheme.CreatePrimaryButton("卸载");
        _primary.Location = new Point(296, 256);
        _primary.Size = new Size(88, 32);
        _primary.Click += OnPrimaryClick;
        Controls.Add(_primary);

        _cancel = UiTheme.CreateSecondaryButton("取消");
        _cancel.Location = new Point(392, 256);
        _cancel.Size = new Size(84, 32);
        _cancel.Click += delegate { Close(); };
        Controls.Add(_cancel);

        AcceptButton = _primary;
        CancelButton = _cancel;

        _worker = new BackgroundWorker();
        _worker.WorkerReportsProgress = true;
        _worker.DoWork += OnWorkerDoWork;
        _worker.ProgressChanged += OnWorkerProgress;
        _worker.RunWorkerCompleted += OnWorkerCompleted;

        FormClosing += OnFormClosing;
        EnableDpiScaling();
    }

    private void OnPrimaryClick(object sender, EventArgs e)
    {
        if (_finished)
        {
            Close();
            return;
        }

        _busy = true;
        _primary.Enabled = false;
        _cancel.Enabled = false;
        _progress.Value = 0;
        _progress.Visible = true;
        _status.Text = "正在准备卸载…";
        _worker.RunWorkerAsync();
    }

    private void OnWorkerDoWork(object sender, DoWorkEventArgs e)
    {
        SetupEngine.Uninstall(
            _dir,
            delegate(int percent, string text)
            {
                _worker.ReportProgress(percent, text);
            });
    }

    private void OnWorkerProgress(object sender, ProgressChangedEventArgs e)
    {
        int value = Math.Max(0, Math.Min(100, e.ProgressPercentage));
        if (value > _progress.Value)
        {
            _progress.Value = value;
        }

        string text = e.UserState as string;
        if (text != null)
        {
            _status.Text = text;
        }
    }

    private void OnWorkerCompleted(object sender, RunWorkerCompletedEventArgs e)
    {
        _busy = false;
        if (e.Error != null)
        {
            _progress.Visible = false;
            _status.Text = "";
            _primary.Enabled = true;
            _cancel.Enabled = true;
            MessageBox.Show(
                this,
                "卸载失败：\n" + e.Error.Message,
                SetupProgram.AppName,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        _finished = true;
        ExitCode = 0;
        _desc.Text = "Fluent Markdown 已从这台电脑移除。";
        _location.Visible = false;
        _progress.Visible = false;
        _status.Text = "卸载完成，可以关闭此窗口。";
        _primary.Text = "关闭";
        _primary.Enabled = true;
        _cancel.Visible = false;
        _primary.Focus();
    }

    private void OnFormClosing(object sender, FormClosingEventArgs e)
    {
        if (_busy && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            return;
        }

        if (_finished)
        {
            // 窗口关闭、进程即将退出时再延迟清理安装目录（卸载器自身 exe 仍占用着目录）。
            SetupEngine.ScheduleDirectoryCleanup(_dir);
        }
    }
}
