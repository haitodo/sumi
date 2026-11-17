using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace sumi.Services
{
    public sealed class AiApiException : Exception
    {
        public HttpStatusCode StatusCode { get; }
        public string ErrorDetail { get; }

        public AiApiException(HttpStatusCode statusCode, string errorDetail)
            : base($"API Error ({statusCode}): {errorDetail}")
        {
            StatusCode = statusCode;
            ErrorDetail = errorDetail;
        }
    }

    /// <summary>
    /// AI API のチャットメッセージ型です。
    /// </summary>
    public class AiMessage
    {
        [JsonPropertyName("role")]
        public string Role { get; set; } = string.Empty;

        [JsonPropertyName("content")]
        public string Content { get; set; } = string.Empty;
    }

    /// <summary>
    /// AI API リクエスト本文用の型です。
    /// </summary>
    public class AiRequestBody
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("messages")]
        public List<AiMessage> Messages { get; set; } = new();

        [JsonPropertyName("temperature")]
        public double Temperature { get; set; }

        [JsonPropertyName("max_tokens")]
        public int MaxTokens { get; set; }

        [JsonPropertyName("stream")]
        public bool Stream { get; set; }
    }

    /// <summary>
    /// AI API リクエスト用の Native AOT JSON コンテキストです。
    /// </summary>
    [JsonSerializable(typeof(AiRequestBody))]
    [JsonSerializable(typeof(List<AiMessage>))]
    [JsonSerializable(typeof(AiMessage))]
    public partial class AiJsonContext : JsonSerializerContext
    {
    }

    /// <summary>
    /// AI 連携機能の共通クライアントです。
    /// </summary>
    public static class AiService
    {
        private static readonly HttpClient _httpClient = new()
        {
            Timeout = System.TimeSpan.FromMinutes(5)
        };

        public static HttpClient HttpClient => _httpClient;

        public static async Task StreamChatCompletionAsync(
            string apiKey,
            string model,
            List<AiMessage> messages,
            double temperature,
            int maxTokens,
            Action<string> onDelta,
            CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://openrouter.ai/api/v1/chat/completions");
            request.Headers.Add("Authorization", $"Bearer {apiKey}");
            request.Headers.Add("HTTP-Referer", "https://github.com/haitodo/sumi");
            request.Headers.Add("X-Title", "sumi");

            // Native AOT対応: 匿名型の代わりに具体的な型 + ソースジェネレーターコンテキストを使用
            var requestBody = new AiRequestBody
            {
                Model = model,
                Messages = new List<AiMessage>(messages),
                Temperature = temperature,
                MaxTokens = maxTokens,
                Stream = true
            };

            string jsonBody = JsonSerializer.Serialize(requestBody, AiJsonContext.Default.AiRequestBody);
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                string errorDetail = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new AiApiException(response.StatusCode, errorDetail);
            }

            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            string? line;
            while ((line = await reader.ReadLineAsync(cancellationToken)) != null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!line.StartsWith("data: ", StringComparison.Ordinal)) continue;

                string data = line.Substring(6).Trim();
                if (data == "[DONE]") break;

                try
                {
                    using var doc = JsonDocument.Parse(data);
                    if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
                    {
                        var choice = choices[0];
                        if (choice.TryGetProperty("delta", out var delta) &&
                            delta.TryGetProperty("content", out var contentProp))
                        {
                            string content = contentProp.GetString() ?? string.Empty;
                            if (!string.IsNullOrEmpty(content))
                            {
                                onDelta(content);
                            }
                        }
                    }
                }
                catch
                {
                    // 不完全なSSEチャンクJSONは無視して継続
                }
            }
        }
    }
}
