using System.Text.RegularExpressions;

namespace FluentMarkdown.Core;

/// <summary>任务列表项的勾选状态：按文档顺序定位第 index 个任务（跳过代码围栏内的误匹配）。</summary>
public static partial class MarkdownTasks
{
    public readonly record struct TaskToggle(int StateIndex, char NewState);

    private static readonly Regex TaskLine = new(@"^[ \t]*(?:[-*+]|\d+[.)])[ \t]+\[(?<state>[ xX])\]", RegexOptions.Compiled);

    /// <summary>返回第 index 个任务的状态字符位置及翻转后的字符；越界返回 null。</summary>
    public static TaskToggle? Toggle(string? text, int index)
    {
        if (string.IsNullOrEmpty(text) || index < 0)
        {
            return null;
        }

        var states = StateIndices(text);
        if (index >= states.Count)
        {
            return null;
        }

        var position = states[index];
        var current = text[position];
        var next = current is 'x' or 'X' ? ' ' : 'x';
        return new TaskToggle(position, next);
    }

    /// <summary>统计任务项数量。</summary>
    public static int Count(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : StateIndices(text).Count;

    private static List<int> StateIndices(string text)
    {
        var indices = new List<int>();
        var offset = 0;
        var inFence = false;
        var fenceChar = '\0';
        var fenceLength = 0;

        while (offset <= text.Length)
        {
            var end = text.IndexOf('\n', offset);
            if (end < 0)
            {
                end = text.Length;
            }

            var line = text.AsSpan(offset, end - offset);
            var trimmedStart = 0;
            while (trimmedStart < line.Length && (line[trimmedStart] == ' ' || line[trimmedStart] == '\t'))
            {
                trimmedStart++;
            }

            var isFence = false;
            if (line.Length - trimmedStart >= 3)
            {
                var ch = line[trimmedStart];
                if (ch == '`' || ch == '~')
                {
                    var run = 0;
                    while (trimmedStart + run < line.Length && line[trimmedStart + run] == ch)
                    {
                        run++;
                    }

                    if (run >= 3)
                    {
                        isFence = true;
                        if (!inFence)
                        {
                            inFence = true;
                            fenceChar = ch;
                            fenceLength = run;
                        }
                        else if (ch == fenceChar && run >= fenceLength)
                        {
                            inFence = false;
                        }
                    }
                }
            }

            if (!inFence && !isFence && trimmedStart < line.Length)
            {
                var match = TaskLine.Match(line.ToString());
                if (match.Success)
                {
                    indices.Add(offset + match.Groups["state"].Index);
                }
            }

            if (end >= text.Length)
            {
                break;
            }

            offset = end + 1;
        }

        return indices;
    }
}
