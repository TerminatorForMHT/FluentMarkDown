using System.Diagnostics;
using Windows.ApplicationModel.DataTransfer;

namespace FluentMarkdown.App.Hosting;

/// <summary>与系统交互的小工具：写剪贴板、在资源管理器中定位文件。</summary>
internal static class SystemActions
{
    /// <summary>把一段纯文本写入剪贴板（剪贴板被占用时静默忽略）。</summary>
    public static void CopyText(string? text)
    {
        if (text is null)
        {
            return;
        }

        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            Clipboard.Flush();
        }
        catch
        {
            // 剪贴板被占用时忽略本次复制。
        }
    }

    /// <summary>在资源管理器中选中文件；传入目录时直接打开该目录。</summary>
    public static void RevealInExplorer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            string arguments;
            if (File.Exists(path))
            {
                arguments = $"/select,\"{path}\"";
            }
            else if (Directory.Exists(path))
            {
                arguments = $"\"{path}\"";
            }
            else
            {
                return;
            }

            Process.Start(new ProcessStartInfo("explorer.exe", arguments)
            {
                UseShellExecute = true,
            });
        }
        catch
        {
            // 资源管理器启动失败时忽略。
        }
    }
}
