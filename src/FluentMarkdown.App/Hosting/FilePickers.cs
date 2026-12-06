using Microsoft.UI.Xaml;
using Windows.Storage.Pickers;

namespace FluentMarkdown.App.Hosting;

/// <summary>系统文件选择器。非打包 WinUI 需要显式把选择器绑定到窗口句柄。</summary>
internal static class FilePickers
{
    public static Window? Host { get; set; }

    public static async Task<string?> PickOpenAsync()
    {
        if (Host is null)
        {
            return null;
        }

        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
        };

        picker.FileTypeFilter.Add(".md");
        picker.FileTypeFilter.Add(".markdown");
        picker.FileTypeFilter.Add(".txt");

        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(Host));

        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    public static async Task<string?> PickSaveAsync(string suggestedName)
    {
        if (Host is null)
        {
            return null;
        }

        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedName),
        };

        picker.FileTypeChoices.Add("Markdown 文档", new List<string> { ".md" });

        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(Host));

        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }
}
