using System;
using System.Collections.Generic;
using System.Text;
using NewLife.Serialization;

namespace NewLife.OllamaHub.Core;

/// <summary>
/// Anthropic Messages 入站适配（对齐 Ollama 官方 2026 年新增的 <c>/v1/messages</c> 兼容端点）。
/// 把 Anthropic 客户端（Claude Code 等）的请求翻译为本库内部 <see cref="OllamaChatRequest"/>，
/// 再把内部 Ollama NDJSON 帧翻译回 Anthropic Messages JSON / SSE 事件。
/// 出站上游适配仍由 <see cref="IUpstreamAdapter"/> 负责，本类只处理"客户端 → Hub"这一侧。
/// </summary>
/// <remarks>
/// 支持范围与 Ollama 官方一致的子集：文本/system/多轮/图片(base64)/工具调用与结果/思考块、
/// 流式 message_start/content_block_*/message_delta/message_stop。
/// 不做鉴权（Hub 本身无鉴权，与其余端点一致）；<c>anthropic-version</c> 头按协议要求接受但忽略。
/// </remarks>
public sealed class AnthropicInboundAdapter
{
    /// <summary>解析后的请求。</summary>
    public sealed class ParsedRequest
    {
        /// <summary>客户端请求模型 Id。</summary>
        public String Model { get; set; } = "";

        /// <summary>内部聊天请求（已翻译 system / messages / tools）。</summary>
        public OllamaChatRequest Chat { get; set; } = new();

        /// <summary>客户端是否要求 SSE 流式响应。</summary>
        public Boolean Stream { get; set; }
    }

    /// <summary>把 Anthropic <c>/v1/messages</c> 请求体翻译为内部聊天请求。</summary>
    /// <param name="json">原始请求 JSON。</param>
    /// <returns>解析结果（永不返回 null）。</returns>
    /// <exception cref="HubException">请求体非法或缺少 model/messages。</exception>
    public ParsedRequest Parse(String json)
    {
        if (String.IsNullOrEmpty(json)) throw HubException.BadRequest("请求体为空");
        var root = JsonHelper.ToJsonEntity<Dictionary<String, Object?>>(json)
                   ?? throw HubException.BadRequest("请求体无法解析为 Anthropic messages 请求");

        var model = Str(Get(root, "model"));
        if (String.IsNullOrEmpty(model)) throw HubException.BadRequest("缺少 model 字段");

        var result = new ParsedRequest
        {
            Model = model!,
            Stream = Bool(Get(root, "stream")),
        };
        var chat = result.Chat;
        chat.model = model!;
        chat.stream = result.Stream;

        // max_tokens 是 Anthropic 必填项；映射为 Ollama num_predict，供各上游适配器取上限。
        var maxTokens = ToInt(Get(root, "max_tokens"));
        if (maxTokens > 0)
            chat.options = new Dictionary<String, Object> { ["num_predict"] = maxTokens };

        // system 可传字符串或 text 块数组；内部统一为 system 消息置于最前。
        var system = CollectText(Get(root, "system"));
        if (system.Length > 0)
            chat.messages.Add(new OllamaMessage { role = "system", content = system });

        if (Get(root, "messages") is not List<Object> messages)
            throw HubException.BadRequest("缺少 messages 数组");

        foreach (var item in messages)
        {
            if (item is not Dictionary<String, Object?> m) continue;
            var role = Str(Get(m, "role")) ?? "user";
            AppendMessage(chat.messages, role, Get(m, "content"));
        }

        if (Get(root, "tools") is List<Object> tools && tools.Count > 0)
            chat.tools = ConvertTools(tools);

        return result;
    }

    /// <summary>把内部 Ollama NDJSON 帧转换为 Anthropic 非流式响应 JSON。</summary>
    /// <param name="finalFrame">含完整内容的 done:true 帧。</param>
    /// <param name="requestedModel">客户端请求的模型 Id（回填到响应 model 字段）。</param>
    /// <returns>Anthropic Messages 响应 JSON。</returns>
    public String ToResponse(String finalFrame, String requestedModel)
    {
        var acc = Accumulate(new[] { finalFrame });
        var blocks = BuildContentBlocks(acc);
        var response = new Dictionary<String, Object?>
        {
            ["id"] = NewMessageId(),
            ["type"] = "message",
            ["role"] = "assistant",
            ["model"] = requestedModel,
            ["content"] = blocks,
            ["stop_reason"] = MapStopReason(acc),
            ["stop_sequence"] = null,
            ["usage"] = new Dictionary<String, Object?>
            {
                ["input_tokens"] = acc.Prompt,
                ["output_tokens"] = acc.Completion,
            },
        };
        return JsonHelper.ToJson(response);
    }

    /// <summary>把内部 Ollama NDJSON 帧转换为 Anthropic SSE 事件流（单发文本，事件间以空行分隔）。</summary>
    /// <param name="frames">全部帧（含末帧）。</param>
    /// <param name="requestedModel">客户端请求的模型 Id。</param>
    /// <returns><c>event: ...</c> / <c>data: ...</c> 形式的完整响应体。</returns>
    public String ToStreamEvents(IEnumerable<String> frames, String requestedModel)
    {
        var acc = Accumulate(frames);
        var id = NewMessageId();
        var sb = new StringBuilder();

        Emit(sb, "message_start", new Dictionary<String, Object?>
        {
            ["message"] = new Dictionary<String, Object?>
            {
                ["id"] = id,
                ["type"] = "message",
                ["role"] = "assistant",
                ["model"] = requestedModel,
                ["content"] = new List<Object?>(),
                ["stop_reason"] = null,
                ["stop_sequence"] = null,
                ["usage"] = new Dictionary<String, Object?> { ["input_tokens"] = acc.Prompt, ["output_tokens"] = 0 },
            },
        });

        var index = 0;
        if (acc.Thinking.Count > 0)
        {
            Emit(sb, "content_block_start", BlockStart(index, "thinking", new Dictionary<String, Object?> { ["thinking"] = "" }));
            foreach (var t in acc.Thinking)
                Emit(sb, "content_block_delta", Delta(index, "thinking_delta", new Dictionary<String, Object?> { ["thinking"] = t }));
            Emit(sb, "content_block_stop", new Dictionary<String, Object?> { ["index"] = index });
            index++;
        }

        // 即便无文本也发一个空 text 块：Anthropic SDK 约定首个内容块通常为 text。
        Emit(sb, "content_block_start", BlockStart(index, "text", new Dictionary<String, Object?> { ["text"] = "" }));
        foreach (var t in acc.Text)
            Emit(sb, "content_block_delta", Delta(index, "text_delta", new Dictionary<String, Object?> { ["text"] = t }));
        Emit(sb, "content_block_stop", new Dictionary<String, Object?> { ["index"] = index });
        index++;

        foreach (var tool in acc.Tools)
        {
            Emit(sb, "content_block_start", BlockStart(index, "tool_use", new Dictionary<String, Object?>
            {
                ["id"] = tool.TryGetValue("id", out var tid) ? tid : "toolu_" + Guid.NewGuid().ToString("N")[..16],
                ["name"] = Str(Get(tool, "name")) ?? "",
                ["input"] = new Dictionary<String, Object?>(),
            }));
            var function = Get(tool, "function") as Dictionary<String, Object?>;
            var args = Str(function != null ? Get(function, "arguments") : null) ?? "{}";
            Emit(sb, "content_block_delta", Delta(index, "input_json_delta", new Dictionary<String, Object?> { ["partial_json"] = args }));
            Emit(sb, "content_block_stop", new Dictionary<String, Object?> { ["index"] = index });
            index++;
        }

        Emit(sb, "message_delta", new Dictionary<String, Object?>
        {
            ["delta"] = new Dictionary<String, Object?> { ["stop_reason"] = MapStopReason(acc) },
            ["usage"] = new Dictionary<String, Object?> { ["output_tokens"] = acc.Completion },
        });
        Emit(sb, "message_stop", new Dictionary<String, Object?>());
        return sb.ToString();
    }

    // ---- 内部 ----

    private sealed class Accumulator
    {
        public readonly List<String> Text = new();
        public readonly List<String> Thinking = new();
        public readonly List<Dictionary<String, Object?>> Tools = new();
        public Int64 Prompt;
        public Int64 Completion;
        public String DoneReason = "stop";
    }

    private static Accumulator Accumulate(IEnumerable<String> frames)
    {
        var acc = new Accumulator();
        foreach (var frame in frames)
        {
            if (String.IsNullOrWhiteSpace(frame)) continue;
            Dictionary<String, Object?>? root;
            try { root = JsonHelper.ToJsonEntity<Dictionary<String, Object?>>(frame); }
            catch { continue; }
            if (root == null) continue;

            acc.Prompt = ToLong(Get(root, "prompt_eval_count"));
            acc.Completion = ToLong(Get(root, "eval_count"));
            if (Get(root, "done_reason") is { } dr) acc.DoneReason = dr.ToString() ?? "stop";

            if (Get(root, "message") is not Dictionary<String, Object?> msg) continue;
            var text = Str(Get(msg, "content"));
            if (!String.IsNullOrEmpty(text)) acc.Text.Add(text!);
            var thinking = Str(Get(msg, "thinking"));
            if (!String.IsNullOrEmpty(thinking)) acc.Thinking.Add(thinking!);
            if (Get(msg, "tool_calls") is List<Object> calls)
            {
                acc.Tools.Clear();
                foreach (var c in calls)
                    if (c is Dictionary<String, Object?> d) acc.Tools.Add(d);
            }
        }
        return acc;
    }

    private static List<Object?> BuildContentBlocks(Accumulator acc)
    {
        var blocks = new List<Object?>();
        if (acc.Thinking.Count > 0)
            blocks.Add(new Dictionary<String, Object?> { ["type"] = "thinking", ["thinking"] = String.Concat(acc.Thinking) });
        blocks.Add(new Dictionary<String, Object?> { ["type"] = "text", ["text"] = String.Concat(acc.Text) });
        foreach (var tool in acc.Tools)
        {
            var function = Get(tool, "function") as Dictionary<String, Object?>
                           ?? new Dictionary<String, Object?>();
            Object? input;
            try { input = JsonHelper.ToJsonEntity<Object>(Str(Get(function, "arguments")) ?? "{}"); }
            catch { input = new Dictionary<String, Object?>(); }
            blocks.Add(new Dictionary<String, Object?>
            {
                ["type"] = "tool_use",
                ["id"] = Str(Get(tool, "id")) ?? "toolu_" + Guid.NewGuid().ToString("N")[..16],
                ["name"] = Str(Get(function, "name")) ?? "",
                ["input"] = input ?? new Dictionary<String, Object?>(),
            });
        }
        return blocks;
    }

    private static String MapStopReason(Accumulator acc)
    {
        if (acc.Tools.Count > 0) return "tool_use";
        return acc.DoneReason switch
        {
            "length" => "max_tokens",
            "max_tokens" => "max_tokens",
            // Anthropic Messages 2026 年新增枚举：refusal / pause_turn / model_context_window_exceeded；12-21 起
            // Claude 5.5 之后模型的结构化输出/严格工具调用还可能返回 schema_enforcement_failed（输出未匹配 schema）。
            // 上游 OpenAI 风格的 content_filter 归一到 refusal；其余同名直通。
            "content_filter" => "refusal",
            "refusal" => "refusal",
            "pause_turn" => "pause_turn",
            "model_context_window_exceeded" => "model_context_window_exceeded",
            "schema_enforcement_failed" => "schema_enforcement_failed",
            _ => "end_turn",
        };
    }

    private static Dictionary<String, Object?> BlockStart(Int32 index, String type, Dictionary<String, Object?> fields)
    {
        var block = new Dictionary<String, Object?> { ["type"] = type };
        foreach (var kv in fields) block[kv.Key] = kv.Value;
        return new Dictionary<String, Object?>
        {
            ["index"] = index,
            ["content_block"] = block,
        };
    }

    private static Dictionary<String, Object?> Delta(Int32 index, String type, Dictionary<String, Object?> fields)
    {
        var delta = new Dictionary<String, Object?> { ["type"] = type };
        foreach (var kv in fields) delta[kv.Key] = kv.Value;
        return new Dictionary<String, Object?> { ["index"] = index, ["delta"] = delta };
    }

    private static void Emit(StringBuilder sb, String name, Object data) =>
        sb.Append("event: ").Append(name).Append("\ndata: ").Append(JsonHelper.ToJson(data)).Append("\n\n");

    private static String NewMessageId() => "msg_" + Guid.NewGuid().ToString("N")[..24];

    private static void AppendMessage(List<OllamaMessage> target, String role, Object? content)
    {
        var text = new StringBuilder();
        var images = new List<String>();
        var toolCalls = new List<Object?>();
        String? toolUseId = null;

        void Flush()
        {
            var msg = new OllamaMessage
            {
                role = role == "assistant" ? "assistant" : "user",
                content = text.ToString(),
            };
            if (images.Count > 0) msg.images = new List<String>(images);
            if (toolCalls.Count > 0) msg.tool_calls = toolCalls;
            if (toolUseId != null) msg.role = "tool";
            target.Add(msg);
        }

        void AddBlock(Dictionary<String, Object?> block)
        {
            var type = Str(Get(block, "type"));
            switch (type)
            {
                case "text":
                    text.Append(Str(Get(block, "text")));
                    break;
                case "thinking":
                    // 推理块不回传给上游：推理连贯由 ReasoningCache 负责，避免误当作回答正文。
                    break;
                case "image":
                    // 官方 Anthropic 兼容端点仅支持 base64 图片；URL 图片本代理不支持，跳过。
                    if (Get(block, "source") is Dictionary<String, Object?> src &&
                        String.Equals(Str(Get(src, "type")), "base64", StringComparison.OrdinalIgnoreCase))
                    {
                        var media = Str(Get(src, "media_type")) ?? "image/png";
                        var data = Str(Get(src, "data"));
                        if (!String.IsNullOrEmpty(data))
                            images.Add($"data:{media};base64,{data}");
                    }
                    break;
                case "tool_use":
                    var input = Get(block, "input");
                    toolCalls.Add(new Dictionary<String, Object?>
                    {
                        ["id"] = Str(Get(block, "id")) ?? "",
                        ["type"] = "function",
                        ["function"] = new Dictionary<String, Object?>
                        {
                            ["name"] = Str(Get(block, "name")) ?? "",
                            ["arguments"] = input == null ? "{}" : JsonHelper.ToJson(input),
                        },
                    });
                    break;
                case "tool_result":
                    toolUseId = Str(Get(block, "tool_use_id"));
                    text.Append(CollectText(Get(block, "content")));
                    break;
            }
        }

        if (content is String s) text.Append(s);
        else if (content is List<Object> blocks)
        {
            foreach (var b in blocks)
            {
                if (b is Dictionary<String, Object?> d) AddBlock(d);
                else if (b is String bs) text.Append(bs);
            }
        }

        Flush();
    }

    private static String CollectText(Object? content)
    {
        if (content is String s) return s;
        var sb = new StringBuilder();
        if (content is List<Object> blocks)
            foreach (var b in blocks)
            {
                if (b is Dictionary<String, Object?> d && String.Equals(Str(Get(d, "type")), "text", StringComparison.Ordinal))
                    sb.Append(Str(Get(d, "text")));
                else if (b is String bs) sb.Append(bs);
            }
        return sb.ToString();
    }

    private static Object? ConvertTools(List<Object> tools)
    {
        var list = new List<Object?>();
        foreach (var item in tools)
        {
            if (item is not Dictionary<String, Object?> t) continue;
            var name = Str(Get(t, "name"));
            if (String.IsNullOrEmpty(name)) continue;
            var schema = ToolSchemaSanitizer.Sanitize(Get(t, "input_schema"))
                         ?? new Dictionary<String, Object?> { ["type"] = "object" };
            list.Add(new Dictionary<String, Object?>
            {
                ["type"] = "function",
                ["function"] = new Dictionary<String, Object?>
                {
                    ["name"] = name,
                    ["description"] = Str(Get(t, "description")) ?? "",
                    ["parameters"] = schema,
                },
            });
        }
        return list;
    }

    private static Object? Get(Dictionary<String, Object?> dict, String key) =>
        dict.TryGetValue(key, out var value) ? value : null;

    private static String? Str(Object? value) => value?.ToString();

    private static Boolean Bool(Object? value) =>
        value is Boolean b ? b : String.Equals(value?.ToString(), "true", StringComparison.OrdinalIgnoreCase);

    private static Int32 ToInt(Object? value)
    {
        if (value is Int32 i32) return i32;
        if (value is Int64 i64) return (Int32)i64;
        return Int32.TryParse(value?.ToString(), out var v) ? v : 0;
    }

    private static Int64 ToLong(Object? value)
    {
        if (value is Int64 i64) return i64;
        if (value is Int32 i32) return i32;
        return Int64.TryParse(value?.ToString(), out var v) ? v : 0;
    }
}
