using System;
using System.Collections.Generic;
using NewLife.Serialization;

namespace NewLife.OllamaHub.Core;

/// <summary>OpenAI /v1/completions 请求（旧式文本补全，prompt 可为字符串或字符串数组）。</summary>
public class OpenAiCompletionRequest
{
    /// <summary>上游模型名。</summary>
    public String model { get; set; } = "";

    /// <summary>提示词（字符串或字符串数组）。</summary>
    public Object? prompt { get; set; }

    /// <summary>是否流式。</summary>
    public Boolean stream { get; set; }

    /// <summary>温度（受模型 dropParams 约束）。</summary>
    public Double? temperature { get; set; }

    /// <summary>top_p（受模型 dropParams 约束）。</summary>
    public Double? top_p { get; set; }

    /// <summary>最大生成 token。</summary>
    public Int32? max_tokens { get; set; }

    /// <summary>生成条数（本库仅支持 1，其余值忽略）。</summary>
    public Int32? n { get; set; }

    /// <summary>流式选项（原样透传上游）。</summary>
    public Object? stream_options { get; set; }
}

/// <summary>
/// OpenAI 旧式文本补全端点 <c>/v1/completions</c> 的入站适配。
/// 对齐 Ollama v0.40.20 新增的 OpenAI 兼容 completion 端点：请求侧把 prompt 转写为单条 user 消息复用聊天链路，
/// 响应侧把上游 OpenAI 形状的块翻译成 <c>text_completion</c> 对象（非流式单 JSON / 流式 SSE + <c>data: [DONE]</c>）。
/// 说明：仅支持 n=1、单 prompt；<c>stop</c> / <c>suffix</c> / <c>logprobs</c> / <c>best_of</c> 等旧参数本库未实现，按忽略处理。
/// </summary>
public static class OpenAiCompletionAdapter
{
    /// <summary>把补全请求转写为内部聊天请求（prompt → 单条 user 消息，采样参数进 options）。</summary>
    public static OllamaChatRequest ToChatRequest(OpenAiCompletionRequest req)
    {
        var chat = new OllamaChatRequest
        {
            model = req.model,
            stream = req.stream,
            stream_options = req.stream_options,
        };
        chat.messages.Add(new OllamaMessage { role = "user", content = ExtractPrompt(req.prompt) });

        var opts = new Dictionary<String, Object>();
        if (req.temperature != null) opts["temperature"] = req.temperature.Value;
        if (req.top_p != null) opts["top_p"] = req.top_p.Value;
        if (req.max_tokens != null) opts["max_tokens"] = req.max_tokens.Value;
        if (opts.Count > 0) chat.options = opts;

        return chat;
    }

    /// <summary>提取 prompt 文本：字符串原样返回；数组取首项（n 固定 1）。</summary>
    public static String ExtractPrompt(Object? prompt)
    {
        if (prompt is String s) return s;
        if (prompt is List<Object> list) return list.Count > 0 ? list[0]?.ToString() ?? "" : "";
        return prompt?.ToString() ?? "";
    }

    /// <summary>
    /// 把一个上游归一化后的 OpenAI chat 流式块翻译为 <c>text_completion</c> 流式块 JSON。
    /// 无正文增量且无结束原因时返回 null（不产生空事件）。
    /// </summary>
    public static String? FromChunk(String chunkJson, String id, Int64 created, String model)
    {
        if (String.IsNullOrEmpty(chunkJson)) return null;
        OpenAiChunk? chunk;
        try { chunk = JsonHelper.ToJsonEntity<OpenAiChunk>(chunkJson); }
        catch { return null; }
        if (chunk == null) return null;

        var choice = chunk.choices != null && chunk.choices.Count > 0 ? chunk.choices[0] : null;
        var text = choice?.delta?.content;
        var finish = choice?.finish_reason;
        if (String.IsNullOrEmpty(text) && String.IsNullOrEmpty(finish)) return null;

        return ChunkJson(id, created, model, text ?? "", finish);
    }

    /// <summary>构造单个流式 <c>text_completion</c> 块 JSON（finish_reason 未到时为 null）。</summary>
    public static String ChunkJson(String id, Int64 created, String model, String text, String? finishReason)
    {
        var chunk = new Dictionary<String, Object?>
        {
            ["id"] = id,
            ["object"] = "text_completion",
            ["created"] = created,
            ["model"] = model,
            ["choices"] = new Object[]
            {
                new Dictionary<String, Object?>
                {
                    ["text"] = text ?? "",
                    ["index"] = 0,
                    ["logprobs"] = null,
                    ["finish_reason"] = String.IsNullOrEmpty(finishReason) ? null : finishReason,
                },
            },
        };
        return JsonHelper.ToJson(chunk);
    }

    /// <summary>构造非流式 <c>text_completion</c> 响应 JSON。</summary>
    public static String BuildResponse(String id, Int64 created, String model, String text, String? finishReason, Int64 promptTokens, Int64 completionTokens)
    {
        var resp = new Dictionary<String, Object?>
        {
            ["id"] = id,
            ["object"] = "text_completion",
            ["created"] = created,
            ["model"] = model,
            ["choices"] = new Object[]
            {
                new Dictionary<String, Object?>
                {
                    ["text"] = text ?? "",
                    ["index"] = 0,
                    ["logprobs"] = null,
                    ["finish_reason"] = String.IsNullOrEmpty(finishReason) ? "stop" : finishReason,
                },
            },
            ["usage"] = new Dictionary<String, Object?>
            {
                ["prompt_tokens"] = promptTokens,
                ["completion_tokens"] = completionTokens,
                ["total_tokens"] = promptTokens + completionTokens,
            },
        };
        return JsonHelper.ToJson(resp);
    }
}
