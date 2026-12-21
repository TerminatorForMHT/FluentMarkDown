using System.Runtime.CompilerServices;

namespace FluentMarkdown.Core;

/// <summary>AI 改写能力抽象：本地模型与云端模型实现同一接口，输出为流式文本块。</summary>
public interface IAiProvider
{
    /// <summary>界面展示用的名称，例如“本地模型”。</summary>
    string DisplayName { get; }

    /// <summary>
    /// 按指令改写 <paramref name="source"/>。逐块返回待追加的文本；
    /// 取消 <paramref name="cancellationToken"/> 应立即停止并保留已产出内容。
    /// </summary>
    IAsyncEnumerable<string> RewriteAsync(string source, string instruction, CancellationToken cancellationToken);
}

/// <summary>
/// 本地演示实现：按规则收紧文本并模拟流式输出，用于在接入真实模型前跑通
/// “流式回答 → Diff 预览 → 单步撤销”的完整链路。
/// </summary>
public sealed class LocalStubAiProvider : IAiProvider
{
    private int _calls;

    public string DisplayName => "本地模型";

    public async IAsyncEnumerable<string> RewriteAsync(
        string source,
        string instruction,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var variant = Interlocked.Increment(ref _calls);
        var full = Compose(source, instruction, variant);

        var index = 0;
        while (index < full.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var take = Math.Min(3, full.Length - index);
            yield return full.Substring(index, take);
            index += take;

            try
            {
                await Task.Delay(24, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
        }
    }

    private static string Compose(string source, string instruction, int variant)
    {
        var cleaned = (source ?? string.Empty)
            .Replace("其实", string.Empty)
            .Replace("非常", string.Empty)
            .Replace("真的", string.Empty)
            .Replace("比较", string.Empty);

        var lines = cleaned
            .Replace("\r\n", "\n")
            .Split('\n')
            .Where(line => line.Trim().Length > 0)
            .Take(6)
            .ToArray();

        var core = string.Join("\n", lines);
        if (core.Length > 640)
        {
            core = core[..640] + "…";
        }

        if (core.Trim().Length == 0)
        {
            core = "（当前段落为空，先写下第一句判断。）";
        }

        var wantsExpand = instruction.Contains("扩写", StringComparison.Ordinal) ||
                          instruction.Contains("补充", StringComparison.Ordinal) ||
                          instruction.Contains("展开", StringComparison.Ordinal);

        if (wantsExpand)
        {
            return $"沿着原有判断展开一层，补上原因与例子：\n\n{core}\n\n" +
                   "先给出结论，再用一到两个具体场景说明为什么成立，最后收在可以执行的下一步上。";
        }

        return variant % 2 == 1
            ? $"我把这一段收紧了语序，删掉程度副词，并把结论提前：\n\n{core}\n\n保留原来的信息密度，只让句子更短。"
            : $"换一种更克制的写法：\n\n{core}\n\n界面与文字都应该后退一步，让判断本身站到前面。";
    }
}
