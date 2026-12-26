using FluentMarkdown.Core;

namespace FluentMarkdown.Core.Tests;

public class MarkdownTasksTests
{
    private const string Sample = "- [ ] one\n- [x] two\n1. [X] three\n```\n- [ ] not a task\n```\n* [ ] four";

    [Fact]
    public void Toggle_FindsNthTaskInDocumentOrder()
    {
        Assert.Equal(4, MarkdownTasks.Count(Sample));

        var first = MarkdownTasks.Toggle(Sample, 0);
        Assert.NotNull(first);
        Assert.Equal(Sample.IndexOf("[ ]", StringComparison.Ordinal) + 1, first!.Value.StateIndex);
        Assert.Equal('x', first.Value.NewState);

        var second = MarkdownTasks.Toggle(Sample, 1);
        Assert.Equal(' ', second!.Value.NewState);
        Assert.Equal(' ', MarkdownTasks.Toggle(Sample, 2)!.Value.NewState);

        var fourth = MarkdownTasks.Toggle(Sample, 3);
        Assert.Equal('x', fourth!.Value.NewState);
        Assert.Equal(Sample.LastIndexOf("[ ]", StringComparison.Ordinal) + 1, fourth.Value.StateIndex);
    }

    [Fact]
    public void Toggle_IgnoresFencedCodeAndOutOfRange()
    {
        var fenced = "```md\n- [ ] inside\n```";
        Assert.Equal(0, MarkdownTasks.Count(fenced));
        Assert.Null(MarkdownTasks.Toggle(fenced, 0));
        Assert.Null(MarkdownTasks.Toggle(Sample, 4));
        Assert.Null(MarkdownTasks.Toggle(Sample, -1));
        Assert.Null(MarkdownTasks.Toggle(null, 0));
    }
}
