using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace MultiAgentOllamaWinForms.AI;

public sealed class AgentAiClient
{
    private readonly AppConfig _config;
    private readonly HttpClient _httpClient;
    private readonly JsonSerializerOptions _jsonOptions;

    public AgentAiClient(AppConfig config)
    {
        _config = config;
        _httpClient = new HttpClient
        {
            Timeout = config.AgentHttpTimeout
        };
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true
        };
    }

    public async Task<T> GetStructuredResponseAsync<T>(string systemPrompt, IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
    {
        var text = _config.AgentProvider == AiProviderKind.OpenAI
            ? await GetOpenAiResponseTextAsync(systemPrompt, messages, cancellationToken)
            : await GetOllamaResponseTextAsync(systemPrompt, messages, cancellationToken);

        var normalized = RemoveTrailingCommas(ExtractAndNormalizeJson(text));
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new InvalidOperationException($"Model did not return JSON. Raw preview: {TrimToSingleLine(text, 400)}");
        }

        try
        {
            var result = JsonSerializer.Deserialize<T>(normalized, _jsonOptions);
            if (result is not null)
            {
                ValidateStructuredEnvelope(result, normalized);
                return result;
            }
        }
        catch (JsonException ex)
        {
            var repaired = TryRepairCommonEnvelopeIssues(normalized);
            if (!string.Equals(repaired, normalized, StringComparison.Ordinal))
            {
                var repairedResult = JsonSerializer.Deserialize<T>(repaired, _jsonOptions);
                if (repairedResult is not null)
                {
                    ValidateStructuredEnvelope(repairedResult, repaired);
                    return repairedResult;
                }
            }

            throw new InvalidOperationException($"Failed to deserialize model JSON for {typeof(T).Name}: {ex.Message}. JSON preview: {TrimToSingleLine(normalized, 600)}", ex);
        }

        throw new InvalidOperationException($"Failed to deserialize model JSON for {typeof(T).Name}. JSON preview: {TrimToSingleLine(normalized, 600)}");
    }

    public string Serialize(object value) => JsonSerializer.Serialize(value, _jsonOptions);

    private static void ValidateStructuredEnvelope<T>(T result, string normalizedJson)
    {
        if (result is null)
        {
            throw new InvalidOperationException("Structured model response is null.");
        }

        var type = result.GetType();
        var modeProp = type.GetProperty("Mode");
        var toolCallProp = type.GetProperty("ToolCall");
        var finalResultProp = type.GetProperty("FinalResult");
        if (modeProp is null || toolCallProp is null || finalResultProp is null)
        {
            return;
        }

        var mode = modeProp.GetValue(result) as string ?? string.Empty;
        var toolCall = toolCallProp.GetValue(result);
        var finalResult = finalResultProp.GetValue(result);

        if (string.IsNullOrWhiteSpace(mode))
        {
            if (TryPromoteBareToolCallEnvelope(result, type, modeProp, toolCallProp))
            {
                mode = modeProp.GetValue(result) as string ?? string.Empty;
                toolCall = toolCallProp.GetValue(result);
            }
            else
            {
                throw new InvalidOperationException($"Model returned an empty Mode in {type.Name}. JSON preview: {TrimToSingleLine(normalizedJson, 500)}");
            }
        }

        if (string.Equals(mode, "tool", StringComparison.OrdinalIgnoreCase) && toolCall is null)
        {
            throw new InvalidOperationException($"Model returned mode=tool without ToolCall in {type.Name}. JSON preview: {TrimToSingleLine(normalizedJson, 500)}");
        }

        if (string.Equals(mode, "final", StringComparison.OrdinalIgnoreCase) && finalResult is null)
        {
            throw new InvalidOperationException($"Model returned mode=final without FinalResult in {type.Name}. JSON preview: {TrimToSingleLine(normalizedJson, 500)}");
        }
    }

    private static bool TryPromoteBareToolCallEnvelope<T>(T result, Type type, System.Reflection.PropertyInfo modeProp, System.Reflection.PropertyInfo toolCallProp)
    {
        var rootToolName = type.GetProperty("ToolName")?.GetValue(result) as string ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rootToolName))
        {
            return false;
        }

        var toolCall = Activator.CreateInstance(toolCallProp.PropertyType);
        if (toolCall is null)
        {
            return false;
        }

        var rootArguments = ConvertRootArgumentsToStringDictionary(type.GetProperty("Arguments")?.GetValue(result));
        var rootReason = type.GetProperty("Reason")?.GetValue(result) as string ?? string.Empty;

        toolCallProp.PropertyType.GetProperty("ToolName")?.SetValue(toolCall, rootToolName);
        toolCallProp.PropertyType.GetProperty("Arguments")?.SetValue(toolCall, rootArguments);
        toolCallProp.PropertyType.GetProperty("Reason")?.SetValue(toolCall, rootReason);

        modeProp.SetValue(result, "tool");
        toolCallProp.SetValue(result, toolCall);
        return true;
    }


    private static Dictionary<string, string> ConvertRootArgumentsToStringDictionary(object? value)
    {
        if (value is Dictionary<string, string> stringDictionary)
        {
            return stringDictionary;
        }

        if (value is Dictionary<string, JsonElement> jsonDictionary)
        {
            return jsonDictionary.ToDictionary(x => x.Key, x => JsonElementToString(x.Value));
        }

        return new Dictionary<string, string>();
    }

    private static string JsonElementToString(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.Null => string.Empty,
            JsonValueKind.Undefined => string.Empty,
            _ => value.GetRawText()
        };
    }
    private async Task<string> GetOllamaResponseTextAsync(string systemPrompt, IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
    {
        var url = _config.AgentBaseUrl.TrimEnd('/') + "/api/chat";
        var payload = new
        {
            model = _config.AgentModelName,
            stream = false,
            messages = BuildOllamaMessages(systemPrompt, messages)
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        response.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("message", out var message) &&
            message.TryGetProperty("content", out var content))
        {
            return content.GetString() ?? string.Empty;
        }

        return string.Empty;
    }


private async Task<string> GetOpenAiResponseTextAsync(string systemPrompt, IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken)
{
    if (string.IsNullOrWhiteSpace(_config.AgentApiKey))
    {
        throw new InvalidOperationException("OpenAI API key is required when Agent provider is set to OpenAI.");
    }

    var url = _config.AgentBaseUrl.TrimEnd('/') + "/responses";
    var payload = new
    {
        model = _config.AgentModelName,
        instructions = systemPrompt,
        input = BuildFlattenedConversation(messages)
    };

    var attempt = 0;
    var maxAttempts = Math.Max(1, _config.OpenAiMaxRetries + 1);
    Exception? lastException = null;

    while (attempt < maxAttempts)
    {
        attempt++;
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _config.AgentApiKey);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (response.IsSuccessStatusCode)
        {
            return ExtractOpenAiResponseText(body);
        }

        if (!ShouldRetry(response.StatusCode) || attempt >= maxAttempts)
        {
            throw new HttpRequestException(BuildOpenAiErrorMessage(response.StatusCode, body), null, response.StatusCode);
        }

        lastException = new HttpRequestException(BuildOpenAiErrorMessage(response.StatusCode, body), null, response.StatusCode);
        var delay = GetRetryDelay(response, attempt);
        await Task.Delay(delay, cancellationToken);
    }

    throw lastException ?? new InvalidOperationException("OpenAI request failed after retries.");
}

private bool ShouldRetry(HttpStatusCode statusCode)
{
    return statusCode == HttpStatusCode.TooManyRequests
        || statusCode == HttpStatusCode.RequestTimeout
        || statusCode == HttpStatusCode.BadGateway
        || statusCode == HttpStatusCode.ServiceUnavailable
        || statusCode == HttpStatusCode.GatewayTimeout
        || statusCode == HttpStatusCode.InternalServerError;
}

private TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
{
    if (response.Headers.TryGetValues("Retry-After", out var retryAfterValues))
    {
        var raw = retryAfterValues.FirstOrDefault();
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) && seconds > 0)
        {
            return TimeSpan.FromSeconds(seconds);
        }

        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var retryAt))
        {
            var delay = retryAt - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero)
            {
                return delay;
            }
        }
    }

    var baseDelayMs = Math.Max(250, _config.OpenAiRetryBaseDelayMs);
    var exponentialMs = Math.Min(15000, baseDelayMs * Math.Max(1, attempt) * Math.Max(1, attempt));
    var jitterMs = Random.Shared.Next(150, 850);
    return TimeSpan.FromMilliseconds(exponentialMs + jitterMs);
}

private static string BuildOpenAiErrorMessage(HttpStatusCode statusCode, string body)
{
    var bodySnippet = string.IsNullOrWhiteSpace(body)
        ? string.Empty
        : " Body: " + TrimToSingleLine(body, 600);

    return $"OpenAI-compatible request failed with {(int)statusCode} ({statusCode}).{bodySnippet}";
}

private static string TrimToSingleLine(string value, int maxLength)
{
    var normalized = Regex.Replace(value ?? string.Empty, @"\s+", " ").Trim();
    if (normalized.Length <= maxLength)
    {
        return normalized;
    }

    return normalized[..maxLength] + "...";
}

private static object[] BuildOllamaMessages(string systemPrompt, IReadOnlyList<ChatMessage> messages)
    {
        var items = new List<object>
        {
            new
            {
                role = "system",
                content = systemPrompt
            }
        };

        items.AddRange(messages.Select(m => new
        {
            role = MapRole(m.Role),
            content = m.Text ?? string.Empty
        }));

        return items.ToArray();
    }

    private static string BuildFlattenedConversation(IReadOnlyList<ChatMessage> messages)
    {
        var sb = new StringBuilder();
        foreach (var message in messages)
        {
            sb.AppendLine($"[{MapRole(message.Role).ToUpperInvariant()}]");
            sb.AppendLine(message.Text ?? string.Empty);
            sb.AppendLine();
        }

        return sb.ToString().Trim();
    }

    private static string MapRole(ChatRole role)
    {
        if (role == ChatRole.Assistant) return "assistant";
        if (role == ChatRole.System) return "system";
        return "user";
    }

    private static string ExtractOpenAiResponseText(string rawJson)
    {
        using var doc = JsonDocument.Parse(rawJson);
        if (doc.RootElement.TryGetProperty("output_text", out var outputText) && outputText.ValueKind == JsonValueKind.String)
        {
            return outputText.GetString() ?? string.Empty;
        }

        if (!doc.RootElement.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        foreach (var item in output.EnumerateArray())
        {
            if (!item.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var contentItem in content.EnumerateArray())
            {
                if (contentItem.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                {
                    sb.AppendLine(text.GetString());
                }
            }
        }

        return sb.ToString().Trim();
    }


    private static string RemoveTrailingCommas(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return json;
        }

        var sb = new StringBuilder(json.Length);
        var inString = false;
        var escaped = false;

        for (var i = 0; i < json.Length; i++)
        {
            var ch = json[i];
            if (inString)
            {
                sb.Append(ch);
                if (escaped)
                {
                    escaped = false;
                }
                else if (ch == '\\')
                {
                    escaped = true;
                }
                else if (ch == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (ch == '"')
            {
                inString = true;
                sb.Append(ch);
                continue;
            }

            if (ch == ',')
            {
                var j = i + 1;
                while (j < json.Length && char.IsWhiteSpace(json[j]))
                {
                    j++;
                }

                if (j < json.Length && (json[j] == '}' || json[j] == ']'))
                {
                    continue;
                }
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    private static string ExtractAndNormalizeJson(string rawText)
    {
        var extracted = ExtractJson(rawText);
        if (string.IsNullOrWhiteSpace(extracted))
        {
            return string.Empty;
        }

        var normalized = Normalize(extracted);
        if (!string.IsNullOrWhiteSpace(normalized))
        {
            return normalized;
        }

        return extracted.Trim();
    }

    private static string TryRepairCommonEnvelopeIssues(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            if (node is not JsonObject obj)
            {
                return json;
            }

            if (obj.TryGetPropertyValue("response", out var responseNode) && responseNode is JsonObject responseObject)
            {
                obj = responseObject;
            }

            StripModelOwnedToolExecutions(obj);
            return obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }
        catch
        {
            return json;
        }
    }


    private static void StripModelOwnedToolExecutions(JsonObject obj)
    {
        if (obj.TryGetPropertyValue("FinalResult", out var finalResultNode) && finalResultNode is JsonObject finalResultObject)
        {
            finalResultObject["ToolExecutions"] = new JsonArray();
            finalResultObject.Remove("toolExecutions");
        }

        if (obj.TryGetPropertyValue("finalResult", out var finalResultNode2) && finalResultNode2 is JsonObject finalResultObject2)
        {
            finalResultObject2["ToolExecutions"] = new JsonArray();
            finalResultObject2.Remove("toolExecutions");
        }
    }

    private static string Normalize(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            if (node is null)
            {
                return json;
            }

            NormalizeNode(node);
            return node.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }
        catch
        {
            return json;
        }
    }

    private static void NormalizeNode(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            if (obj.TryGetPropertyValue("ToolCall", out var tc1) && tc1 is JsonObject tcObj1)
            {
                NormalizeArguments(tcObj1);
            }
            if (obj.TryGetPropertyValue("toolCall", out var tc2) && tc2 is JsonObject tcObj2)
            {
                NormalizeArguments(tcObj2);
            }
            if (obj.TryGetPropertyValue("FinalResult", out var fr1) && fr1 is JsonObject frObj1)
            {
                NormalizeExecutionTraces(frObj1);
            }
            if (obj.TryGetPropertyValue("finalResult", out var fr2) && fr2 is JsonObject frObj2)
            {
                NormalizeExecutionTraces(frObj2);
            }
            if (!obj.ContainsKey("Mode") && obj.TryGetPropertyValue("mode", out var modeNode))
            {
                obj["Mode"] = CoerceToStringNode(modeNode);
                obj.Remove("mode");
            }

            foreach (var kv in obj.ToList())
            {
                if (kv.Value is not null)
                {
                    NormalizeNode(kv.Value);
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var child in array)
            {
                if (child is not null)
                {
                    NormalizeNode(child);
                }
            }
        }
    }

    private static void NormalizeArguments(JsonObject toolCallObject)
    {
        if (!toolCallObject.TryGetPropertyValue("Arguments", out var argumentsNode) &&
            !toolCallObject.TryGetPropertyValue("arguments", out argumentsNode))
        {
            return;
        }

        if (argumentsNode is not JsonObject argsObject)
        {
            return;
        }

        var normalized = new JsonObject();
        foreach (var pair in argsObject)
        {
            normalized[pair.Key] = CoerceToStringNode(pair.Value);
        }

        toolCallObject["Arguments"] = normalized;
        toolCallObject.Remove("arguments");
    }

    private static void NormalizeExecutionTraces(JsonObject finalResult)
    {
        if (!finalResult.TryGetPropertyValue("ToolExecutions", out var node) &&
            !finalResult.TryGetPropertyValue("toolExecutions", out node))
        {
            return;
        }

        if (node is not JsonArray array)
        {
            return;
        }

        var normalizedItems = new JsonArray();
        foreach (var child in array)
        {
            JsonObject item;
            if (child is JsonObject obj)
            {
                item = obj;
            }
            else
            {
                item = new JsonObject
                {
                    ["ToolName"] = string.Empty,
                    ["ArgumentsSummary"] = string.Empty,
                    ["Success"] = false,
                    ["ResultSummary"] = CoerceToStringNode(child)
                };
            }

            EnsureStringProperty(item, "ToolName");
            EnsureStringProperty(item, "ArgumentsSummary");
            EnsureBoolProperty(item, "Success");
            EnsureStringProperty(item, "ResultSummary");
            normalizedItems.Add(item);
        }

        finalResult["ToolExecutions"] = normalizedItems;
        finalResult.Remove("toolExecutions");
    }

    private static void EnsureStringProperty(JsonObject obj, string propertyName)
    {
        if (!obj.TryGetPropertyValue(propertyName, out var node) &&
            !obj.TryGetPropertyValue(char.ToLowerInvariant(propertyName[0]) + propertyName[1..], out node))
        {
            obj[propertyName] = string.Empty;
            return;
        }

        obj[propertyName] = CoerceToStringNode(node);
    }

    private static void EnsureBoolProperty(JsonObject obj, string propertyName)
    {
        if (!obj.TryGetPropertyValue(propertyName, out var node) &&
            !obj.TryGetPropertyValue(char.ToLowerInvariant(propertyName[0]) + propertyName[1..], out node))
        {
            obj[propertyName] = false;
            return;
        }

        var value = CoerceToString(node);
        obj[propertyName] = bool.TryParse(value, out var parsed) && parsed;
    }

    private static JsonNode CoerceToStringNode(JsonNode? node) => JsonValue.Create(CoerceToString(node))!;

    private static string CoerceToString(JsonNode? node)
    {
        if (node is null)
        {
            return string.Empty;
        }

        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var s)) return s ?? string.Empty;
            if (value.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (value.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
            if (value.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
            if (value.TryGetValue<double>(out var d)) return d.ToString(CultureInfo.InvariantCulture);
            if (value.TryGetValue<decimal>(out var m)) return m.ToString(CultureInfo.InvariantCulture);
        }

        return node.ToJsonString();
    }

    private static string ExtractJson(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return string.Empty;

        var fenced = Regex.Match(rawText, @"```json\s*(\{[\s\S]*\}|\[[\s\S]*\])\s*```", RegexOptions.IgnoreCase);
        if (fenced.Success) return fenced.Groups[1].Value.Trim();

        var objectSlice = TryExtractBalancedSlice(rawText, '{', '}');
        if (!string.IsNullOrWhiteSpace(objectSlice))
        {
            return objectSlice;
        }

        var arraySlice = TryExtractBalancedSlice(rawText, '[', ']');
        return arraySlice.Trim();
    }

    private static string TryExtractBalancedSlice(string text, char openChar, char closeChar)
    {
        var start = text.IndexOf(openChar);
        if (start < 0) return string.Empty;

        var depth = 0;
        var inString = false;
        var escaped = false;

        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];
            if (escaped)
            {
                escaped = false;
                continue;
            }

            if (ch == '\\')
            {
                escaped = true;
                continue;
            }

            if (ch == '"')
            {
                inString = !inString;
                continue;
            }

            if (inString) continue;

            if (ch == openChar) depth++;
            else if (ch == closeChar)
            {
                depth--;
                if (depth == 0)
                {
                    return text[start..(i + 1)];
                }
            }
        }

        return string.Empty;
    }
}
