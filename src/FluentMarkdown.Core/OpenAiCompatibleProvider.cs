using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace FluentMarkdown.Core;

/// <summary>OpenAI Chat Completions 请求体构造，独立成静态方法便于单测。</summary>
public static class OpenAiChatRequest
{
    public const string SystemPrompt =
        "你是 Fluent Markdown 的写作助手。按照用户指令处理给定的 Markdown 片段，只输出处理后的正文本身，不要解释，也不要添加代码块围栏。";

    public static string BuildBody(string model, string source, string instruction, bool stream = true)
    {
        var user = $"指令：{(instruction ?? string.Empty).Trim()}\n\n待处理内容：\n{source ?? string.Empty}";
        var payload = new
        {
            model = (model ?? string.Empty).Trim(),
            stream,
            messages = new[]
            {
                new { role = "system", content = SystemPrompt },
                new { role = "user", content = user },
            },
        };

        return JsonSerializer.Serialize(payload);
    }
}

/// <summary>OpenAI 流式响应（SSE）与非流式 JSON 响应的解析工具。</summary>
public static class OpenAiStreamParser
{
    /// <summary>
    /// 解析一行 SSE 文本。返回 false 表示这一行无需处理（注释、空行或非法 JSON）；
    /// 返回 true 时 <paramref name="delta"/> 为要追加的文本片段，<paramref name="done"/> 表示流结束，
    /// <paramref name="error"/> 表示服务端在流中返回的错误信息。
    /// </summary>
    public static bool TryParseDataLine(string? line, out string? delta, out bool done, out string? error)
    {
        delta = null;
        done = false;
        error = null;
        if (line is null)
        {
            return false;
        }

        var trimmed = line.Trim();
        if (!trimmed.StartsWith("data:", StringComparison.Ordinal))
        {
            return false;
        }

        var payload = trimmed[5..].Trim();
        if (payload.Length == 0)
        {
            return true;
        }

        if (payload == "[DONE]")
        {
            done = true;
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (root.TryGetProperty("error", out var errorElement))
            {
                error = ExtractErrorMessage(errorElement) ?? "AI 服务返回错误";
                return true;
            }

            if (root.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0)
            {
                var first = choices[0];
                if (first.ValueKind == JsonValueKind.Object)
                {
                    if (first.TryGetProperty("delta", out var deltaElement) &&
                        deltaElement.ValueKind == JsonValueKind.Object &&
                        deltaElement.TryGetProperty("content", out var deltaContent))
                    {
                        delta = ReadContent(deltaContent);
                    }
                    else if (first.TryGetProperty("message", out var messageElement) &&
                             messageElement.ValueKind == JsonValueKind.Object &&
                             messageElement.TryGetProperty("content", out var messageContent))
                    {
                        delta = ReadContent(messageContent);
                    }
                    else if (first.TryGetProperty("text", out var textElement))
                    {
                        delta = ReadContent(textElement);
                    }
                }
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>从完整的非流式响应 JSON 中取出第一条回答文本。</summary>
    public static string? ExtractMessageContent(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array &&
                choices.GetArrayLength() > 0 &&
                choices[0].ValueKind == JsonValueKind.Object &&
                choices[0].TryGetProperty("message", out var message) &&
                message.ValueKind == JsonValueKind.Object &&
                message.TryGetProperty("content", out var content))
            {
                return ReadContent(content);
            }
        }
        catch (JsonException)
        {
            // 非法 JSON 返回 null，由调用方处理。
        }

        return null;
    }

    /// <summary>从错误响应体中提取人类可读的信息（error.message / message / 原文截断）。</summary>
    public static string? ExtractErrorDetail(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out var error))
                {
                    var message = ExtractErrorMessage(error);
                    if (!string.IsNullOrWhiteSpace(message))
                    {
                        return message;
                    }
                }

                if (root.TryGetProperty("message", out var topMessage) && topMessage.ValueKind == JsonValueKind.String)
                {
                    return topMessage.GetString();
                }
            }
        }
        catch (JsonException)
        {
            // 响应体不是 JSON，按原文截断返回。
        }

        var text = body.Trim();
        return text.Length <= 160 ? text : text[..160] + "…";
    }

    private static string? ExtractErrorMessage(JsonElement error)
    {
        if (error.ValueKind == JsonValueKind.String)
        {
            return error.GetString();
        }

        if (error.ValueKind == JsonValueKind.Object &&
            error.TryGetProperty("message", out var message) &&
            message.ValueKind == JsonValueKind.String)
        {
            return message.GetString();
        }

        return null;
    }

    private static string? ReadContent(JsonElement content) => content.ValueKind switch
    {
        JsonValueKind.String => content.GetString(),
        JsonValueKind.Array => string.Concat(content.EnumerateArray().Select(ReadPart)),
        _ => null,
    };

    private static string ReadPart(JsonElement part)
    {
        if (part.ValueKind == JsonValueKind.String)
        {
            return part.GetString() ?? string.Empty;
        }

        if (part.ValueKind == JsonValueKind.Object &&
            part.TryGetProperty("text", out var text) &&
            text.ValueKind == JsonValueKind.String)
        {
            return text.GetString() ?? string.Empty;
        }

        return string.Empty;
    }
}

/// <summary>
/// OpenAI 兼容的云端/本地服务实现：POST /chat/completions（stream=true），
/// 逐块读取 SSE 的 delta.content 并以 IAsyncEnumerable 返回；服务忽略 stream 时回退为整段 JSON。
/// </summary>
public sealed class OpenAiCompatibleProvider : IAiProvider, IDisposable
{
    private readonly AiSettings _settings;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public OpenAiCompatibleProvider(AiSettings settings, HttpClient? httpClient = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        _ownsHttp = httpClient is null;
    }

    public string DisplayName => _settings.DisplayName;

    public async IAsyncEnumerable<string> RewriteAsync(
        string source,
        string instruction,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!_settings.TryGetCompletionsUri(out var uri) || uri is null)
        {
            throw new InvalidOperationException("AI 服务地址无效，请在设置中检查 Endpoint。");
        }

        var model = (_settings.Model ?? string.Empty).Trim();
        if (model.Length == 0)
        {
            throw new InvalidOperationException("尚未填写模型名称，请在设置中补充。");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, uri);
        request.Content = new StringContent(
            OpenAiChatRequest.BuildBody(model, source, instruction, stream: true),
            Encoding.UTF8,
            "application/json");
        var apiKey = (_settings.ApiKey ?? string.Empty).Trim();
        if (apiKey.Length > 0)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }

        request.Headers.Accept.ParseAdd("text/event-stream");

        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            string detail;
            try
            {
                detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                detail = string.Empty;
            }

            var message = OpenAiStreamParser.ExtractErrorDetail(detail) ?? response.ReasonPhrase ?? "请求失败";
            throw new HttpRequestException($"AI 服务返回 {(int)response.StatusCode}：{message}");
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (!string.IsNullOrEmpty(mediaType) &&
            !mediaType.Contains("event-stream", StringComparison.OrdinalIgnoreCase))
        {
            // 部分兼容服务忽略 stream=true，直接返回完整 JSON。
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var content = OpenAiStreamParser.ExtractMessageContent(text);
            if (!string.IsNullOrEmpty(content))
            {
                yield return content;
            }

            yield break;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            if (!OpenAiStreamParser.TryParseDataLine(line, out var delta, out var done, out var error))
            {
                continue;
            }

            if (error is not null)
            {
                throw new InvalidOperationException(error);
            }

            if (!string.IsNullOrEmpty(delta))
            {
                yield return delta;
            }

            if (done)
            {
                break;
            }
        }
    }

    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }
}
