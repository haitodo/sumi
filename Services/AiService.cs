using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace sumi.Services
{
    public enum AiProvider
    {
        OpenRouter,
        OpenAI
    }

    public sealed class AiApiException : Exception
    {
        public HttpStatusCode? StatusCode { get; }
        public string ErrorDetail { get; }

        public AiApiException(string errorDetail, HttpStatusCode? statusCode = null)
            : base(errorDetail)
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
    /// OpenRouter のチャットリクエスト本文用の型です。
    /// </summary>
    internal class OpenRouterChatRequest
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

    internal class OpenAiResponseRequest
    {
        [JsonPropertyName("model")]
        public string Model { get; set; } = string.Empty;

        [JsonPropertyName("input")]
        public List<AiMessage> Input { get; set; } = new();

        [JsonPropertyName("max_output_tokens")]
        public int MaxOutputTokens { get; set; }

        [JsonPropertyName("stream")]
        public bool Stream { get; set; }

        [JsonPropertyName("store")]
        public bool Store { get; set; }
    }

    /// <summary>
    /// AI API リクエスト用の Native AOT JSON コンテキストです。
    /// </summary>
    [JsonSerializable(typeof(OpenRouterChatRequest))]
    [JsonSerializable(typeof(OpenAiResponseRequest))]
    internal partial class AiJsonContext : JsonSerializerContext
    {
    }

    /// <summary>
    /// AI 連携機能の共通クライアントです。
    /// </summary>
    public static class AiService
    {
        internal const int OpenAiMinOutputTokens = 16;

        private static readonly HttpClient _httpClient = new()
        {
            Timeout = TimeSpan.FromMinutes(5)
        };

        public static async Task<string[]> ListModelsAsync(
            AiProvider provider, string apiKey, CancellationToken cancellationToken)
        {
            string path = provider == AiProvider.OpenAI ? "/models" : "/models/user";
            using var request = CreateRequest(provider, HttpMethod.Get, path, apiKey);
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            await EnsureSuccessAsync(response, cancellationToken);

            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return ReadModelIds(doc.RootElement, provider);
        }

        private static string[] ReadModelIds(JsonElement payload, AiProvider provider)
        {
            var data = GetProperty(payload, "data");
            if (data.ValueKind != JsonValueKind.Array)
            {
                throw new JsonException("モデル一覧の形式が無効です。");
            }

            var models = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var model in data.EnumerateArray())
            {
                string? id = GetString(model, "id");
                if (string.IsNullOrWhiteSpace(id)) continue;

                bool supportsText = provider == AiProvider.OpenAI ? IsOpenAiTextModel(id) : IsOpenRouterTextModel(model);
                if (!supportsText) continue;

                var created = GetProperty(model, "created");
                long timestamp = created.ValueKind == JsonValueKind.Number && created.TryGetInt64(out long seconds) ? seconds : 0;
                if (!models.TryGetValue(id, out long previous) || timestamp > previous)
                {
                    models[id] = timestamp;
                }
            }

            return models.OrderByDescending(model => model.Value)
                .ThenBy(model => model.Key, StringComparer.Ordinal)
                .Select(model => model.Key)
                .ToArray();
        }

        private static bool IsOpenAiTextModel(string modelId)
        {
            // OpenAI の一覧には対応エンドポイントが含まれないため、専用モデルを ID で除外する。
            string baseModel = modelId.StartsWith("ft:", StringComparison.Ordinal) ? modelId.Split(':', 3)[1] : modelId;
            return baseModel is not ("babbage-002" or "davinci-002" or "o1-pro")
                && !baseModel.StartsWith("o1-pro-", StringComparison.Ordinal)
                && !baseModel.Contains("-deep-research", StringComparison.Ordinal)
                && !baseModel.StartsWith("computer-use-", StringComparison.Ordinal)
                && !baseModel.StartsWith("dall-e-", StringComparison.Ordinal)
                && !baseModel.StartsWith("sora-", StringComparison.Ordinal)
                && !baseModel.Split('-').Any(part => part is "audio" or "embedding" or "image" or "instruct"
                    or "moderation" or "realtime" or "search" or "transcribe" or "tts" or "whisper");
        }

        private static bool IsOpenRouterTextModel(JsonElement model)
        {
            var architecture = GetProperty(model, "architecture");
            return IncludesIfListed(model, "endpoints", "/api/v1/chat/completions")
                && IncludesIfListed(architecture, "input_modalities", "text")
                && IncludesIfListed(architecture, "output_modalities", "text");
        }

        private static bool IncludesIfListed(JsonElement element, string property, string expected)
        {
            var values = GetProperty(element, property);
            return values.ValueKind != JsonValueKind.Array
                || values.EnumerateArray().Any(value => value.ValueKind == JsonValueKind.String && value.GetString() == expected);
        }

        public static async Task StreamTextAsync(
            AiProvider provider,
            string apiKey,
            string model,
            List<AiMessage> messages,
            double temperature,
            int maxTokens,
            Action<string> onDelta,
            CancellationToken cancellationToken)
        {
            using var request = CreateCompletionRequest(provider, apiKey, model, messages, temperature, maxTokens);
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            await EnsureSuccessAsync(response, cancellationToken);

            using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            string? requestId = provider == AiProvider.OpenAI && response.Headers.TryGetValues("x-request-id", out var requestIds)
                ? requestIds.FirstOrDefault()
                : null;
            await ReadCompletionAsync(stream, provider, onDelta, requestId, cancellationToken);
        }

        private static HttpRequestMessage CreateCompletionRequest(
            AiProvider provider, string apiKey, string model, List<AiMessage> messages, double temperature, int maxTokens)
        {
            string path;
            string jsonBody;
            if (provider == AiProvider.OpenAI)
            {
                path = "/responses";
                // Temperature を受け付けないモデルにも同じリクエスト形式で対応する。
                var body = new OpenAiResponseRequest
                {
                    Model = model,
                    Input = messages,
                    MaxOutputTokens = Math.Max(OpenAiMinOutputTokens, maxTokens),
                    Stream = true,
                    Store = false
                };
                jsonBody = JsonSerializer.Serialize(body, AiJsonContext.Default.OpenAiResponseRequest);
            }
            else
            {
                path = "/chat/completions";
                var body = new OpenRouterChatRequest
                {
                    Model = model,
                    Messages = messages,
                    Temperature = temperature,
                    MaxTokens = maxTokens,
                    Stream = true
                };
                jsonBody = JsonSerializer.Serialize(body, AiJsonContext.Default.OpenRouterChatRequest);
            }

            var request = CreateRequest(provider, HttpMethod.Post, path, apiKey);
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            return request;
        }

        private static HttpRequestMessage CreateRequest(AiProvider provider, HttpMethod method, string path, string apiKey)
        {
            string baseUrl = provider == AiProvider.OpenAI ? "https://api.openai.com/v1" : "https://openrouter.ai/api/v1";
            var request = new HttpRequestMessage(method, baseUrl + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            if (provider == AiProvider.OpenRouter)
            {
                request.Headers.Add("HTTP-Referer", "https://github.com/haitodo/sumi");
                request.Headers.Add("X-Title", "sumi");
            }
            return request;
        }

        private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            if (!response.IsSuccessStatusCode)
            {
                string errorDetail = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new AiApiException(errorDetail, response.StatusCode);
            }
        }

        private static async Task ReadCompletionAsync(
            Stream stream, AiProvider provider, Action<string> onDelta, string? requestId, CancellationToken cancellationToken)
        {
            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            bool receivedText = false;
            string? eventName = null;

            string? line;
            while ((line = await reader.ReadLineAsync(cancellationToken)) != null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (line.Length == 0)
                {
                    eventName = null;
                    continue;
                }
                if (line.StartsWith("event:", StringComparison.Ordinal))
                {
                    eventName = line[6..].Trim();
                    continue;
                }
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;

                string data = line[5..].Trim();
                if (data == "[DONE]") break;
                if (data.Length == 0) continue;

                using var doc = ParseStreamData(data, provider);
                if (doc == null) continue;

                var payload = doc.RootElement;
                string? delta;
                if (provider == AiProvider.OpenAI)
                {
                    string? eventType = eventName == "error" ? eventName : GetString(payload, "type") ?? eventName;
                    if (eventType == null && GetProperty(payload, "error").ValueKind == JsonValueKind.Object)
                    {
                        eventType = "error";
                    }
                    if (eventType == "response.completed")
                    {
                        if (!receivedText)
                        {
                            throw new AiApiException("OpenAI からテキストの応答が返されませんでした。");
                        }
                        return;
                    }
                    delta = ReadOpenAiDelta(payload, eventType, requestId);
                }
                else
                {
                    var choices = GetProperty(payload, "choices");
                    delta = choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0
                        ? GetString(GetProperty(choices[0], "delta"), "content")
                        : null;
                }

                if (string.IsNullOrEmpty(delta)) continue;
                onDelta(delta);
                receivedText = true;
            }

            if (provider == AiProvider.OpenAI)
            {
                throw new AiApiException("OpenAI の応答が完了する前に接続が終了しました。");
            }
        }

        private static JsonDocument? ParseStreamData(string data, AiProvider provider)
        {
            try
            {
                return JsonDocument.Parse(data);
            }
            catch (JsonException) when (provider == AiProvider.OpenRouter)
            {
                // OpenRouter の不完全なチャンクは無視して次のイベントを読む。
                return null;
            }
        }

        private static string? ReadOpenAiDelta(JsonElement payload, string? eventType, string? requestId)
        {
            var response = GetProperty(payload, "response");
            switch (eventType)
            {
                case "response.output_text.delta":
                    return GetString(payload, "delta");
                case "response.incomplete":
                    string? reason = GetString(GetProperty(response, "incomplete_details"), "reason");
                    throw new AiApiException(reason == "max_output_tokens"
                        ? "OpenAI の応答がトークン上限に達しました。設定の Max Tokens を増やして再実行してください。"
                        : "OpenAI の応答が途中で終了しました。");
                case "response.failed":
                case "error":
                    throw CreateOpenAiStreamError(payload, response, eventType, requestId);
                case "response.refusal.done":
                    throw new AiApiException(GetString(payload, "refusal") ?? "OpenAI はこのリクエストに応答できませんでした。");
                default:
                    return null;
            }
        }

        private static AiApiException CreateOpenAiStreamError(
            JsonElement payload, JsonElement response, string eventType, string? requestId)
        {
            // Responses のエラーはイベント直下、error、response.error に含まれる。
            var error = GetProperty(response, "error");
            if (error.ValueKind != JsonValueKind.Object)
            {
                error = GetProperty(payload, "error");
            }

            string? message = GetString(error, "message") ?? GetString(payload, "message");
            string? code = GetString(error, "code") ?? GetString(payload, "code") ?? GetString(error, "type");
            string? parameter = GetString(error, "param") ?? GetString(payload, "param");
            var detail = new StringBuilder(string.IsNullOrWhiteSpace(message)
                ? $"OpenAI の生成に失敗しました（{eventType}）。"
                : message);

            if (!string.IsNullOrWhiteSpace(code))
            {
                detail.Append($"\nエラーコード {code}");
            }
            if (!string.IsNullOrWhiteSpace(parameter))
            {
                detail.Append($"\nパラメーター {parameter}");
            }
            if (!string.IsNullOrWhiteSpace(requestId))
            {
                detail.Append($"\nリクエストID {requestId}");
            }
            else if (GetString(response, "id") is { Length: > 0 } responseId)
            {
                detail.Append($"\nレスポンスID {responseId}");
            }

            return new AiApiException(detail.ToString());
        }

        private static JsonElement GetProperty(JsonElement element, string name)
        {
            return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;
        }

        private static string? GetString(JsonElement element, string name)
        {
            var value = GetProperty(element, name);
            return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
    }
}
