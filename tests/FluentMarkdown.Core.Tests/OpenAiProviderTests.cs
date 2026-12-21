using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace FluentMarkdown.Core.Tests;

public class OpenAiProviderTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> _responder;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        public HttpRequestMessage? LastRequest { get; private set; }

        public string? LastBody { get; private set; }

        public string? LastAuthorization { get; private set; }

        public string? LastAccept { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastRequest = request;
            LastAuthorization = request.Headers.Authorization?.ToString();
            LastAccept = request.Headers.Accept.ToString();
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return _responder(request, cancellationToken);
        }
    }

    private static HttpResponseMessage Sse(params string[] lines)
    {
        var content = new StringContent(string.Join("\n", lines) + "\n", Encoding.UTF8, "text/event-stream");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        var content = new StringContent(body, Encoding.UTF8, "application/json");
        return new HttpResponseMessage(status) { Content = content };
    }

    private static async Task<string> CollectAsync(IAiProvider provider, string source, string instruction, CancellationToken token = default)
    {
        var builder = new StringBuilder();
        await foreach (var chunk in provider.RewriteAsync(source, instruction, token))
        {
            builder.Append(chunk);
        }

        return builder.ToString();
    }

    private static AiSettings Cloud(string endpoint = "https://api.example.com/v1", string model = "test-model", string apiKey = "secret") =>
        new()
        {
            Provider = AiProviderKind.OpenAiCompatible,
            Endpoint = endpoint,
            Model = model,
            ApiKey = apiKey,
        };

    [Fact]
    public void AiSettings_Endpoint_AppendsChatCompletions()
    {
        var settings = Cloud(endpoint: "https://api.example.com/v1/");

        Assert.True(settings.TryGetCompletionsUri(out var uri));
        Assert.Equal("https://api.example.com/v1/chat/completions", uri!.ToString());
    }

    [Fact]
    public void AiSettings_Endpoint_KeepsExistingChatCompletions()
    {
        var settings = Cloud(endpoint: "https://api.example.com/v1/chat/completions/");

        Assert.True(settings.TryGetCompletionsUri(out var uri));
        Assert.Equal("https://api.example.com/v1/chat/completions", uri!.ToString());
    }

    [Fact]
    public void AiSettings_Endpoint_RejectsInvalidValues()
    {
        Assert.False(Cloud(endpoint: string.Empty).TryGetCompletionsUri(out _));
        Assert.False(Cloud(endpoint: "ftp://example.com/v1").TryGetCompletionsUri(out _));
        Assert.False(Cloud(endpoint: "not a url").TryGetCompletionsUri(out _));
        Assert.True(Cloud(endpoint: "http://localhost:11434/v1").TryGetCompletionsUri(out var local));
        Assert.Equal("http://localhost:11434/v1/chat/completions", local!.ToString());
    }

    [Fact]
    public void AiSettings_Local_IsNeverCloudReady()
    {
        var settings = new AiSettings { Provider = AiProviderKind.Local, Model = "gpt-4o-mini" };

        Assert.False(settings.IsCloudReady);
        Assert.Equal("本地模型", settings.DisplayName);
    }

    [Fact]
    public void AiSettings_CloudReady_RequiresModelAndValidEndpoint()
    {
        var incomplete = Cloud(model: "  ");
        Assert.False(incomplete.IsCloudReady);
        Assert.Contains("未配置", incomplete.DisplayName);

        var badEndpoint = Cloud(endpoint: "ftp://example.com");
        Assert.False(badEndpoint.IsCloudReady);

        var ready = Cloud(model: " deepseek-chat ");
        Assert.True(ready.IsCloudReady);
        Assert.Equal("deepseek-chat", ready.DisplayName);
    }

    [Fact]
    public void AiSettings_Assistant_DefaultsToHidden()
    {
        var settings = new AiSettings();

        Assert.False(settings.ShowAssistant);
        Assert.True(settings.IsAssistantReady);
        Assert.False(settings.IsAssistantVisible);
    }

    [Fact]
    public void AiSettings_Assistant_VisibleOnlyWhenShownAndReady()
    {
        var local = new AiSettings { Provider = AiProviderKind.Local, ShowAssistant = true };
        Assert.True(local.IsAssistantReady);
        Assert.True(local.IsAssistantVisible);

        var cloudIncomplete = Cloud(model: " ") with { ShowAssistant = true };
        Assert.False(cloudIncomplete.IsAssistantReady);
        Assert.False(cloudIncomplete.IsAssistantVisible);

        var cloudReady = Cloud() with { ShowAssistant = true };
        Assert.True(cloudReady.IsAssistantReady);
        Assert.True(cloudReady.IsAssistantVisible);

        var cloudHidden = Cloud() with { ShowAssistant = false };
        Assert.False(cloudHidden.IsAssistantVisible);
    }

    [Fact]
    public void BuildBody_SerializesModelStreamAndMessages()
    {
        var body = OpenAiChatRequest.BuildBody(" test-model ", "原来的文字", " 润色 ");

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        Assert.Equal("test-model", root.GetProperty("model").GetString());
        Assert.True(root.GetProperty("stream").GetBoolean());

        var messages = root.GetProperty("messages");
        Assert.Equal(JsonValueKind.Array, messages.ValueKind);
        Assert.Equal(2, messages.GetArrayLength());
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal(OpenAiChatRequest.SystemPrompt, messages[0].GetProperty("content").GetString());
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        var user = messages[1].GetProperty("content").GetString();
        Assert.Contains("润色", user);
        Assert.Contains("原来的文字", user);
    }

    [Fact]
    public void TryParseDataLine_ExtractsDeltaContent()
    {
        var parsed = OpenAiStreamParser.TryParseDataLine(
            "data: {\"choices\":[{\"delta\":{\"content\":\"你好\"}}]}",
            out var delta,
            out var done,
            out var error);

        Assert.True(parsed);
        Assert.Equal("你好", delta);
        Assert.False(done);
        Assert.Null(error);
    }

    [Fact]
    public void TryParseDataLine_DetectsDoneMarker()
    {
        var parsed = OpenAiStreamParser.TryParseDataLine("data: [DONE]", out var delta, out var done, out var error);

        Assert.True(parsed);
        Assert.True(done);
        Assert.Null(delta);
        Assert.Null(error);
    }

    [Fact]
    public void TryParseDataLine_ExtractsErrorObject()
    {
        var parsed = OpenAiStreamParser.TryParseDataLine(
            "data: {\"error\":{\"message\":\"rate limit exceeded\"}}",
            out var delta,
            out var done,
            out var error);

        Assert.True(parsed);
        Assert.Equal("rate limit exceeded", error);
        Assert.Null(delta);
        Assert.False(done);
    }

    [Fact]
    public void TryParseDataLine_JoinsContentParts()
    {
        var parsed = OpenAiStreamParser.TryParseDataLine(
            "data: {\"choices\":[{\"delta\":{\"content\":[{\"type\":\"text\",\"text\":\"A\"},{\"type\":\"text\",\"text\":\"B\"}]}}]}",
            out var delta,
            out _,
            out _);

        Assert.True(parsed);
        Assert.Equal("AB", delta);
    }

    [Fact]
    public void TryParseDataLine_IgnoresNonDataAndInvalidJson()
    {
        Assert.False(OpenAiStreamParser.TryParseDataLine(": keep-alive", out _, out _, out _));
        Assert.False(OpenAiStreamParser.TryParseDataLine("event: message", out _, out _, out _));
        Assert.False(OpenAiStreamParser.TryParseDataLine(string.Empty, out _, out _, out _));
        Assert.False(OpenAiStreamParser.TryParseDataLine("data: {not json", out _, out _, out _));

        Assert.True(OpenAiStreamParser.TryParseDataLine("data:", out var delta, out var done, out var error));
        Assert.Null(delta);
        Assert.False(done);
        Assert.Null(error);
    }

    [Fact]
    public void ExtractMessageContent_ReadsNonStreamingResponse()
    {
        var content = OpenAiStreamParser.ExtractMessageContent(
            "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"整段回答\"}}]}");

        Assert.Equal("整段回答", content);
        Assert.Null(OpenAiStreamParser.ExtractMessageContent("{}"));
        Assert.Null(OpenAiStreamParser.ExtractMessageContent("not json"));
    }

    [Fact]
    public void ExtractErrorDetail_PrefersStructuredMessage()
    {
        Assert.Equal("invalid api key", OpenAiStreamParser.ExtractErrorDetail("{\"error\":{\"message\":\"invalid api key\"}}"));
        Assert.Equal("quota exceeded", OpenAiStreamParser.ExtractErrorDetail("{\"error\":\"quota exceeded\"}"));
        Assert.Equal("bad request", OpenAiStreamParser.ExtractErrorDetail("{\"message\":\"bad request\"}"));
        Assert.Null(OpenAiStreamParser.ExtractErrorDetail("  "));

        var longText = new string('x', 300);
        var truncated = OpenAiStreamParser.ExtractErrorDetail(longText);
        Assert.NotNull(truncated);
        Assert.EndsWith("…", truncated);
        Assert.Equal(161, truncated!.Length);
    }

    [Fact]
    public async Task Provider_StreamsSseDeltasAndSendsExpectedRequest()
    {
        var handler = new StubHandler((_, _) => Sse(
            "data: {\"choices\":[{\"delta\":{\"content\":\"Hello\"}}]}",
            "data: {\"choices\":[{\"delta\":{\"content\":\" world\"}}]}",
            "data: [DONE]"));
        using var http = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(Cloud(), http);

        var result = await CollectAsync(provider, "原文", "润色");

        Assert.Equal("Hello world", result);
        Assert.Equal("https://api.example.com/v1/chat/completions", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer secret", handler.LastAuthorization);
        Assert.Contains("text/event-stream", handler.LastAccept);

        using var body = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("test-model", body.RootElement.GetProperty("model").GetString());
        Assert.True(body.RootElement.GetProperty("stream").GetBoolean());
    }

    [Fact]
    public async Task Provider_WithoutApiKey_OmitsAuthorizationHeader()
    {
        var handler = new StubHandler((_, _) => Sse("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}", "data: [DONE]"));
        using var http = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(Cloud(apiKey: "  "), http);

        var result = await CollectAsync(provider, "a", "b");

        Assert.Equal("ok", result);
        Assert.Null(handler.LastRequest!.Headers.Authorization);
    }

    [Fact]
    public async Task Provider_FallsBackToWholeJsonWhenStreamIgnored()
    {
        var handler = new StubHandler((_, _) => Json("{\"choices\":[{\"message\":{\"content\":\"完整结果\"}}]}"));
        using var http = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(Cloud(), http);

        var result = await CollectAsync(provider, "a", "b");

        Assert.Equal("完整结果", result);
    }

    [Fact]
    public async Task Provider_HttpError_ThrowsWithStatusAndDetail()
    {
        var handler = new StubHandler((_, _) => Json("{\"error\":{\"message\":\"invalid api key\"}}", HttpStatusCode.Unauthorized));
        using var http = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(Cloud(), http);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => CollectAsync(provider, "a", "b"));

        Assert.Contains("401", exception.Message);
        Assert.Contains("invalid api key", exception.Message);
    }

    [Fact]
    public async Task Provider_StreamErrorEvent_ThrowsInvalidOperation()
    {
        var handler = new StubHandler((_, _) => Sse("data: {\"error\":{\"message\":\"server busy\"}}"));
        using var http = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(Cloud(), http);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => CollectAsync(provider, "a", "b"));

        Assert.Contains("server busy", exception.Message);
    }

    [Fact]
    public async Task Provider_MissingModelOrInvalidEndpoint_ThrowsBeforeSending()
    {
        var handler = new StubHandler((_, _) => Sse("data: [DONE]"));
        using var http = new HttpClient(handler);

        using var missingModel = new OpenAiCompatibleProvider(Cloud(model: " "), http);
        await Assert.ThrowsAsync<InvalidOperationException>(() => CollectAsync(missingModel, "a", "b"));

        using var badEndpoint = new OpenAiCompatibleProvider(Cloud(endpoint: "ftp://example.com"), http);
        await Assert.ThrowsAsync<InvalidOperationException>(() => CollectAsync(badEndpoint, "a", "b"));

        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task Provider_CanceledToken_ThrowsOperationCanceled()
    {
        var handler = new StubHandler((_, _) => Sse("data: [DONE]"));
        using var http = new HttpClient(handler);
        using var provider = new OpenAiCompatibleProvider(Cloud(), http);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CollectAsync(provider, "a", "b", cts.Token));
    }

    [Fact]
    public void Provider_DisplayName_UsesSettings()
    {
        using var provider = new OpenAiCompatibleProvider(Cloud(model: "gpt-4o-mini"));

        Assert.Equal("gpt-4o-mini", provider.DisplayName);
    }
}
