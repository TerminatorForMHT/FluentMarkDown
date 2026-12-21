using System.Text;

namespace FluentMarkdown.Core.Tests;

public class AiProviderTests
{
    private static async Task<string> CollectAsync(IAiProvider provider, string source, string instruction, CancellationToken token = default)
    {
        var builder = new StringBuilder();
        await foreach (var chunk in provider.RewriteAsync(source, instruction, token))
        {
            builder.Append(chunk);
        }

        return builder.ToString();
    }

    [Fact]
    public void Stub_ExposesDisplayName()
    {
        Assert.False(string.IsNullOrWhiteSpace(new LocalStubAiProvider().DisplayName));
    }

    [Fact]
    public async Task RewriteAsync_StreamsInSmallChunks()
    {
        var provider = new LocalStubAiProvider();
        var chunks = new List<string>();
        await foreach (var chunk in provider.RewriteAsync("原来的文字", "润色", CancellationToken.None))
        {
            chunks.Add(chunk);
        }

        Assert.True(chunks.Count > 1);
        Assert.All(chunks, chunk => Assert.InRange(chunk.Length, 1, 3));
    }

    [Fact]
    public async Task RewriteAsync_RemovesFillerWords()
    {
        var result = await CollectAsync(new LocalStubAiProvider(), "其实这个方案非常不错，真的。", "润色");

        Assert.Contains("这个方案不错", result);
        Assert.DoesNotContain("其实", result);
        Assert.DoesNotContain("非常", result);
        Assert.DoesNotContain("真的", result);
    }

    [Fact]
    public async Task RewriteAsync_ExpandInstruction_AddsDetailSections()
    {
        var result = await CollectAsync(new LocalStubAiProvider(), "结论先行。", "扩写并补充细节");

        Assert.Contains("沿着原有判断展开一层", result);
        Assert.Contains("结论先行。", result);
    }

    [Fact]
    public async Task RewriteAsync_AlternatesVariantsAcrossCalls()
    {
        var provider = new LocalStubAiProvider();
        var first = await CollectAsync(provider, "同一段文字", "润色");
        var second = await CollectAsync(provider, "同一段文字", "润色");

        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task RewriteAsync_EmptySource_ProducesPlaceholderText()
    {
        var result = await CollectAsync(new LocalStubAiProvider(), "   ", "润色");

        Assert.Contains("当前段落为空", result);
    }

    [Fact]
    public async Task RewriteAsync_CanceledToken_StopsEarlyAndKeepsPartialOutput()
    {
        using var cts = new CancellationTokenSource();
        var provider = new LocalStubAiProvider();
        var received = 0;

        await foreach (var _ in provider.RewriteAsync("一段足够长的文字用于触发取消。", "润色", cts.Token))
        {
            received++;
            if (received == 1)
            {
                cts.Cancel();
            }
        }

        Assert.Equal(1, received);
    }
}
