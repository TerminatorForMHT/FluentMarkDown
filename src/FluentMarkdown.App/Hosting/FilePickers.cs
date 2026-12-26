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

    /// <summary>选取要导入到文档旁 assets 目录的图片。</summary>
    public static async Task<string?> PickImageAsync()
    {
        if (Host is null)
        {
            return null;
        }

        var picker = new FileOpenPicker
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
        };

        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".gif");
        picker.FileTypeFilter.Add(".webp");
        picker.FileTypeFilter.Add(".bmp");
        picker.FileTypeFilter.Add(".svg");

        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(Host));

        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    public static async Task<string?> PickFolderAsync()
    {
        if (Host is null)
        {
            return null;
        }

        var picker = new FolderPicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
        };

        picker.FileTypeFilter.Add("*");

        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(Host));

        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    public static Task<string?> PickSaveAsync(string suggestedName) =>
        PickSaveAsync(suggestedName, "Markdown 文档", ".md");

    public static async Task<string?> PickSaveAsync(string suggestedName, string description, string extension)
    {
        if (Host is null)
        {
            return null;
        }

        if (!extension.StartsWith('.'))
        {
            extension = "." + extension;
        }

        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedName),
        };

        picker.FileTypeChoices.Add(description, new List<string> { extension });

        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(Host));

        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }
}
