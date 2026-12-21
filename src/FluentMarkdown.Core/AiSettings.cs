namespace FluentMarkdown.Core;

/// <summary>AI 接入方式：本地演示模型，或任意 OpenAI 兼容的 Chat Completions 服务。</summary>
public enum AiProviderKind
{
    Local,
    OpenAiCompatible,
}

/// <summary>
/// AI 接入配置。Endpoint 可填服务根地址（如 https://api.openai.com/v1）或完整的 /chat/completions 地址；
/// ApiKey 可为空（自建本地服务通常无需鉴权）。
/// </summary>
public sealed record AiSettings
{
    public const string DefaultEndpoint = "https://api.openai.com/v1";

    public AiProviderKind Provider { get; init; } = AiProviderKind.Local;

    /// <summary>是否在界面中显示 AI 助手；默认关闭，打开且配置就绪后才显示。</summary>
    public bool ShowAssistant { get; init; }

    public string Endpoint { get; init; } = DefaultEndpoint;

    public string Model { get; init; } = string.Empty;

    public string ApiKey { get; init; } = string.Empty;

    /// <summary>云端服务是否已具备最小可用配置（合法 http(s) 地址 + 模型名称）。</summary>
    public bool IsCloudReady =>
        Provider == AiProviderKind.OpenAiCompatible &&
        !string.IsNullOrWhiteSpace(Model) &&
        TryGetCompletionsUri(out _);

    /// <summary>AI 配置是否就绪：本地演示模型离线可用视为就绪，云端需合法地址与模型名称。</summary>
    public bool IsAssistantReady => Provider == AiProviderKind.Local || IsCloudReady;

    /// <summary>界面是否显示 AI 助手：显示开关已打开，且当前配置已就绪。</summary>
    public bool IsAssistantVisible => ShowAssistant && IsAssistantReady;

    /// <summary>面板与设置页展示用的模型名称。</summary>
    public string DisplayName => Provider switch
    {
        AiProviderKind.OpenAiCompatible => IsCloudReady ? Model.Trim() : "云端模型（未配置）",
        _ => "本地模型",
    };

    /// <summary>把配置中的 Endpoint 规整成 Chat Completions 的完整地址。</summary>
    public bool TryGetCompletionsUri(out Uri? uri)
    {
        uri = null;
        var raw = (Endpoint ?? string.Empty).Trim();
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        var builder = new UriBuilder(parsed);
        var path = builder.Path.TrimEnd('/');
        if (!path.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            path += "/chat/completions";
        }

        builder.Path = path;
        uri = builder.Uri;
        return true;
    }
}
