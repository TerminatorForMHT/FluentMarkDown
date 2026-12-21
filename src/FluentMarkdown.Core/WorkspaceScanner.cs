namespace FluentMarkdown.Core;

/// <summary>工作区树节点：目录或 Markdown 文本文件，RelativePath 相对工作区根。</summary>
public sealed record WorkspaceEntry(string RelativePath, string Name, int Depth, bool IsDirectory);

/// <summary>
/// 扫描工作区目录，产出按「目录在前、名称排序」的扁平树列表，供侧栏文件树渲染。
/// 跳过隐藏项、常见构建/依赖目录与空目录，只保留 Markdown 文本文件。
/// </summary>
public static class WorkspaceScanner
{
    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        ".vs",
        ".idea",
        "bin",
        "obj",
        "node_modules",
        "dist",
        "build",
    };

    private static readonly string[] MarkdownExtensions = [".md", ".markdown", ".txt"];

    public static bool IsMarkdownFile(string path)
    {
        var extension = Path.GetExtension(path);
        return MarkdownExtensions.Any(candidate => extension.Equals(candidate, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<WorkspaceEntry> Scan(string root, int maxEntries = 400, int maxDepth = 5)
    {
        var entries = new List<WorkspaceEntry>();
        if (maxEntries <= 0 || maxDepth < 0 || string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return entries;
        }

        try
        {
            var fullRoot = Path.GetFullPath(root);
            Collect(new DirectoryInfo(fullRoot), fullRoot, 0, maxDepth, maxEntries, entries);
        }
        catch
        {
            // 路径不可访问时返回已扫描到的部分。
        }

        return entries;
    }

    private static void Collect(
        DirectoryInfo directory,
        string root,
        int depth,
        int maxDepth,
        int maxEntries,
        List<WorkspaceEntry> output)
    {
        if (depth > maxDepth || output.Count >= maxEntries)
        {
            return;
        }

        var directories = new List<DirectoryInfo>();
        var files = new List<FileInfo>();
        try
        {
            foreach (var info in directory.EnumerateFileSystemInfos())
            {
                if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0)
                {
                    continue;
                }

                if (info is DirectoryInfo child)
                {
                    if (!IgnoredDirectories.Contains(child.Name))
                    {
                        directories.Add(child);
                    }
                }
                else if (info is FileInfo file && IsMarkdownFile(file.Name))
                {
                    files.Add(file);
                }
            }
        }
        catch
        {
            return;
        }

        foreach (var child in directories.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (output.Count >= maxEntries)
            {
                return;
            }

            var before = output.Count;
            output.Add(new WorkspaceEntry(RelativePath(root, child.FullName), child.Name, depth, true));
            Collect(child, root, depth + 1, maxDepth, maxEntries, output);
            if (output.Count == before + 1)
            {
                // 目录里没有可见的 Markdown 文件，不单独展示这一层。
                output.RemoveAt(before);
            }
        }

        foreach (var file in files.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (output.Count >= maxEntries)
            {
                return;
            }

            output.Add(new WorkspaceEntry(RelativePath(root, file.FullName), file.Name, depth, false));
        }
    }

    private static string RelativePath(string root, string path) => Path.GetRelativePath(root, path);
}
