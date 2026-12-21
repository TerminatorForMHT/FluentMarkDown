using System.Text.Json;
using System.Text.Json.Serialization;
using FluentMarkdown.Core;

namespace FluentMarkdown.App.Hosting;

/// <summary>AI 接入配置的本地存储：%LOCALAPPDATA%\FluentMarkdown\ai.json。</summary>
internal static class AiConfigStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static AiSettings? _current;

    private static string FilePath
    {
        get
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FluentMarkdown");
            return Path.Combine(directory, "ai.json");
        }
    }

    public static AiSettings Load()
    {
        if (_current is not null)
        {
            return _current;
        }

        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AiSettings>(File.ReadAllText(FilePath), Options);
                if (loaded is not null)
                {
                    _current = Sanitize(loaded);
                    return _current;
                }
            }
        }
        catch
        {
            // 配置损坏时回退到本地演示模型。
        }

        _current = new AiSettings();
        return _current;
    }

    public static AiSettings Save(AiSettings settings)
    {
        _current = Sanitize(settings);
        try
        {
            var path = FilePath;
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, JsonSerializer.Serialize(_current, Options));
        }
        catch
        {
            // 写盘失败时保留内存配置，本次会话内仍可用。
        }

        return _current;
    }

    private static AiSettings Sanitize(AiSettings settings)
    {
        var endpoint = (settings.Endpoint ?? string.Empty).Trim();
        if (endpoint.Length == 0)
        {
            endpoint = AiSettings.DefaultEndpoint;
        }

        return settings with
        {
            Endpoint = endpoint,
            Model = (settings.Model ?? string.Empty).Trim(),
            ApiKey = (settings.ApiKey ?? string.Empty).Trim(),
        };
    }
}
