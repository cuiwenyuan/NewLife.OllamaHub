using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using NewLife.Log;
using NewLife.OllamaHub.Config;
using NewLife.OllamaHub.Core;
using NewLife.OllamaHub.Diagnostics;
using NewLife.OllamaHub.Http;
using NewLife.OllamaHub.Security;
using NewLife.Serialization;

namespace NewLife.OllamaHub.Commands
{
    /// <summary>
    /// 内置自检子命令。验证配置加载与协议转换等核心链路，零外部测试框架，
    /// 以退出码表达结果（0=通过，非 0=存在失败项）。
    /// 设计意图：用户在自己的机器上执行 `NewLife.OllamaHub.exe self-test` 即可判断
    /// 是"本地装错了"还是"上游有问题"，无需我们远程排查。
    /// </summary>
    public static class SelfTest
    {
        private static Int32 _pass;
        private static Int32 _fail;

        /// <summary>执行自检并返回进程退出码。</summary>
        /// <returns>0 表示全部通过；非 0 表示失败项数量。</returns>
        public static Int32 Run()
        {
            // 自检是面向用户的诊断命令，结果必须直接打在控制台，
            // 否则用户要去翻 Log 目录才能看到结论，失去"一键排障"的意义
            XTrace.UseConsole();

            _pass = 0;
            _fail = 0;
            XTrace.WriteLine("===== SelfTest 开始 =====");

            CheckConfigLoad();
            CheckRequestConversion();
            CheckStreamPassthrough();
            CheckForceStream();
            CheckDropParams();

            // ---- P0：强制参数覆盖（force-mode）/ 推理缓存（reasoning cache） ----
            CheckForceModeOverride();
            CheckForceModeFillDefault();
            CheckForceModeDropWins();
            CheckReasoningEffortEmission();
            CheckReasoningCacheInjectStore();

            CheckChatResponseConversion();
            CheckGenerateResponseConversion();
            CheckThinkingMapping();
            CheckUpstreamErrorIsBadGateway();

            // ---- M2：流式桥接 / 工具调用 / schema 清洗 ----
            CheckStreamTranslation();
            CheckStreamTranslationGenerate();
            CheckStreamOptionsPassthrough();
            CheckToolSchemaSanitizer();
            CheckToolForwarding();

            // ---- M3：配置 schema / 密钥 / 用量 / 升级逻辑 ----
            CheckSettingsSchema();
            CheckSetKeyRoundTrip();
            CheckUsageStats();
            CheckUpgradeLogic();

            // ---- M4：热重载 / 内置预设 ----
            CheckConfigHotReload();
            CheckProviderPresets();
            CheckPresetModelIds();
            CheckUpstreamModelMapping();

            // ---- M5：协议转换补强（tool_calls 响应合并） ----
            CheckToolCallsResponseMerge();
            CheckToolCallIdRequestPassthrough();

            // ---- M6：多模态透传 + Anthropic/Gemini 上游适配器 ----
            CheckMultimodalOpenAi();
            CheckAdapterFactoryDispatch();
            CheckAnthropicStreamTranslation();
            CheckAnthropicNonStream();
            CheckGeminiStreamTranslation();
            CheckGeminiNonStream();

            // ---- M6+：OpenAI Responses 上游适配器（评审采纳 PR #2） ----
            CheckResponsesRequestConversion();
            CheckResponsesStreamTranslation();
            CheckResponsesNonStream();

            // ---- 2026-12-09：Ollama 官方新增 Anthropic Messages 兼容端点的入站翻译 ----
            CheckAnthropicInbound();

            // ---- 2026-12-21：模型与协议复核（licenses / stop_reason 新枚举 / /v1/completions）----
            CheckProtocol20261221();

            // ---- 2026-12-22：模型复核（Claude Opus 5.6 / Sonnet 5.6 入预设）----
            CheckPresets20261222();

            // ---- 2026-12-26：模型复核（Kimi K3.2 Flash / Hy4.1 flash）与 Anthropic 新 stop_reason ----
            CheckPresets20261226();

            // ---- 2026-12-21：代码审查修复项（HTTP 层盲区 + 配置路径） ----
            CheckReviewFixes();

            XTrace.WriteLine("===== SelfTest 完成：通过 {0}，失败 {1} =====", _pass, _fail);
            return _fail;
        }

        // ---- 各项检查 ----

        /// <summary>配置能否加载，且模型均可解析到归属供应商。用合成配置做隔离验证，不依赖部署目录的 settings.json。</summary>
        private static void CheckConfigLoad()
        {
            var dir = Path.Combine(Path.GetTempPath(), "ollamahub_cfgload_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var file = Path.Combine(dir, "settings.json");
                File.WriteAllText(file, "{\"providers\":[{\"id\":\"p1\",\"baseUrl\":\"https://api.x.com/v1\"}],\"models\":[{\"id\":\"m1\",\"provider\":\"p1\"}]}");

                ModelRegistry.Instance.Load(file);
                var models = ModelRegistry.Instance.Models;
                Assert("配置加载：至少注册 1 个模型", models.Count > 0);

                foreach (var m in models)
                {
                    var p = ModelRegistry.Instance.GetProvider(m);
                    Assert($"模型 {m.Id} 能解析到供应商", p != null);
                    if (p != null)
                        Assert($"供应商 {p.Id} 已配置 BaseUrl", !String.IsNullOrEmpty(p.BaseUrl));
                }
            }
            catch (Exception ex)
            {
                Fail("配置加载", ex.Message);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>Ollama 请求 → OpenAI 请求：字段与采样参数是否正确落位。</summary>
        private static void CheckRequestConversion()
        {
            var req = new OllamaChatRequest
            {
                model = "m1",
                stream = false, // M2 起 stream 透传上游；此处显式关流以校验非流式转换
                options = new Dictionary<String, Object> { ["temperature"] = 0.5, ["num_predict"] = 128 },
            };
            req.messages.Add(new OllamaMessage { role = "user", content = "hi" });

            var json = OpenAiAdapter.BuildOpenAiRequest(req, new ModelOptions { Id = "m1" });
            XTrace.WriteLine("  [DEBUG] 上游请求体：{0}", json);

            Assert("请求转换：包含 messages", json.Contains("\"messages\""));
            Assert("请求转换：stream 恒为 false", json.Contains("\"stream\":false"));
            Assert("请求转换：temperature 已透传", json.Contains("\"temperature\":0.5"));
            Assert("请求转换：num_predict → max_tokens", json.Contains("\"max_tokens\":128"));
        }

        /// <summary>dropParams：推理模型不支持的参数必须被剔除，否则上游直接 400。</summary>
        private static void CheckDropParams()
        {
            var req = new OllamaChatRequest
            {
                model = "r1",
                options = new Dictionary<String, Object> { ["temperature"] = 0.7, ["top_p"] = 0.9 },
            };
            req.messages.Add(new OllamaMessage { role = "user", content = "hi" });

            var model = new ModelOptions { Id = "r1", DropParams = new List<String> { "temperature", "top_p" } };
            var json = OpenAiAdapter.BuildOpenAiRequest(req, model);

            Assert("dropParams：temperature 已剔除", !json.Contains("\"temperature\""));
            Assert("dropParams：top_p 已剔除", !json.Contains("\"top_p\""));

            // temperature=0 是合法且常用的取值（确定性输出），绝不能被"省略空值"的序列化策略吞掉
            var zero = new OllamaChatRequest
            {
                model = "m1",
                options = new Dictionary<String, Object> { ["temperature"] = 0.0 },
            };
            zero.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            var zeroJson = OpenAiAdapter.BuildOpenAiRequest(zero, new ModelOptions { Id = "m1" });
            XTrace.WriteLine("  [DEBUG] temperature=0 请求体：{0}", zeroJson);
            Assert("边界：temperature=0 不被吞掉", zeroJson.Contains("\"temperature\":0"));
        }

        /// <summary>P0-3：force-mode 开启时，模型配置的采样值应<b>覆盖</b>客户端下发的值。</summary>
        private static void CheckForceModeOverride()
        {
            var model = new ModelOptions { Id = "fm", OverrideClientParams = true, Temperature = 1.0, TopP = 0.5 };
            var req = new OllamaChatRequest { model = "fm" };
            req.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            req.options = new Dictionary<String, Object> { ["temperature"] = 0.3, ["top_p"] = 0.2 };

            OpenAiAdapter.BuildOpenAiRequest(req, model, forceStream: true);
            Assert("force-mode 覆盖：temperature 被覆写为 1.0", ((Double)req.options["temperature"]) == 1.0);
            Assert("force-mode 覆盖：top_p 被覆写为 0.5", ((Double)req.options["top_p"]) == 0.5);

            var json = OpenAiAdapter.BuildOpenAiRequest(
                new OllamaChatRequest
                {
                    model = "fm",
                    messages = new List<OllamaMessage> { new OllamaMessage { role = "user", content = "hi" } },
                    options = new Dictionary<String, Object> { ["temperature"] = 0.3 },
                }, model, forceStream: true);
            Assert("force-mode 覆盖：上游请求体 temperature=1.0", json.Contains("\"temperature\":1"));
        }

        /// <summary>P0-3：默认模式（不强制）下，仅在客户端缺省时填入模型默认值；已给则不动。</summary>
        private static void CheckForceModeFillDefault()
        {
            var model = new ModelOptions { Id = "fm", Temperature = 1.0 };

            var empty = new OllamaChatRequest { model = "fm" };
            empty.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            OpenAiAdapter.BuildOpenAiRequest(empty, model, forceStream: true);
            Assert("force-mode 默认：客户端缺省→填入 temperature=1.0", ((Double)empty.options["temperature"]) == 1.0);

            var withVal = new OllamaChatRequest { model = "fm" };
            withVal.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            withVal.options = new Dictionary<String, Object> { ["temperature"] = 0.3 };
            OpenAiAdapter.BuildOpenAiRequest(withVal, model, forceStream: true);
            Assert("force-mode 默认：客户端已给→不覆盖(仍 0.3)", ((Double)withVal.options["temperature"]) == 0.3);
        }

        /// <summary>P0-3：dropParams 优先级高于 force-mode——即便强制覆盖，被丢弃的参数也绝不发送。</summary>
        private static void CheckForceModeDropWins()
        {
            var model = new ModelOptions
            {
                Id = "fm",
                OverrideClientParams = true,
                Temperature = 1.0,
                DropParams = new List<String> { "temperature" },
            };
            var req = new OllamaChatRequest { model = "fm" };
            req.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            var json = OpenAiAdapter.BuildOpenAiRequest(req, model, forceStream: true);

            Assert("force-mode：dropParams 优先（temperature 不出现于上游请求）", !json.Contains("\"temperature\""));
            // 内部 opts 仍被赋值（便于审计），但输出已剔除
            Assert("force-mode：drop 后 opts 仍含值（供审计）", req.options.ContainsKey("temperature"));
        }

        /// <summary>P0-3：模型配置 reasoning_effort 应在 openai 上游请求中下发。</summary>
        private static void CheckReasoningEffortEmission()
        {
            var model = new ModelOptions { Id = "r", ReasoningEffort = "high" };
            var req = new OllamaChatRequest { model = "r" };
            req.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            var json = OpenAiAdapter.BuildOpenAiRequest(req, model, forceStream: true);
            Assert("reasoning_effort：模型配置→下发", json.Contains("\"reasoning_effort\":\"high\""));
        }

        /// <summary>P0-1：推理内容多轮缓存——首轮缓存，次轮按前缀指纹重注入助手消息，且客户端自带 thinking 不覆盖、未命中不注入。</summary>
        private static void CheckReasoningCacheInjectStore()
        {
            // 第一轮：用户提问，缓存（真实流程：响应成功后 Store(ComputeKey(全量消息), reasoning)）
            var r1 = new List<OllamaMessage> { new OllamaMessage { role = "user", content = "hi" } };
            var key1 = ReasoningCache.ComputeKey(r1, r1.Count);
            ReasoningCache.Store(key1, "T1");

            // 第二轮：上轮助手回复（无 thinking）进入；注入应回填 T1
            var r2 = new List<OllamaMessage>
            {
                new OllamaMessage { role = "user", content = "hi" },
                new OllamaMessage { role = "assistant", content = "A1" },
                new OllamaMessage { role = "user", content = "follow up" },
            };
            ReasoningCache.Inject(r2);
            Assert("推理缓存：第二轮注入上一轮推理", r2[1].thinking is String s && s == "T1");

            // 已自带 thinking 的助手消息不覆盖（客户端可能已回传）
            var r3 = new List<OllamaMessage>
            {
                new OllamaMessage { role = "user", content = "hi" },
                new OllamaMessage { role = "assistant", content = "A1", thinking = "clientT" },
                new OllamaMessage { role = "user", content = "follow up" },
            };
            ReasoningCache.Inject(r3);
            Assert("推理缓存：已有 thinking 不被覆盖", r3[1].thinking is String s2 && s2 == "clientT");

            // 未命中前缀：无缓存时不注入
            var r4 = new List<OllamaMessage>
            {
                new OllamaMessage { role = "user", content = "unknown" },
                new OllamaMessage { role = "assistant", content = "X" },
            };
            ReasoningCache.Inject(r4);
            Assert("推理缓存：无命中不注入", r4[1].thinking == null || (r4[1].thinking is String e && e.Length == 0));
        }

        /// <summary>OpenAI 响应 → Ollama /api/chat：message 对象形态与用量统计。</summary>
        private static void CheckChatResponseConversion()
        {
            const String oa = """
            {"choices":[{"message":{"role":"assistant","content":"你好"},"finish_reason":"stop"}],
             "usage":{"prompt_tokens":3,"completion_tokens":7,"total_tokens":10}}
            """;

            var nd = OpenAiAdapter.ToOllamaNdJson(oa, new ModelOptions { Id = "m1" });

            Assert("chat 响应：内容在 message 对象内", nd.Contains("\"message\"") && nd.Contains("\"你好\""));
            Assert("chat 响应：done=true", nd.Contains("\"done\":true"));
            Assert("chat 响应：eval_count 回填", nd.Contains("\"eval_count\":7"));
            Assert("chat 响应：prompt_eval_count 回填", nd.Contains("\"prompt_eval_count\":3"));
            Assert("chat 响应：NDJSON 以换行结尾", nd.EndsWith("\n"));
            // 真实 Ollama 不输出空字段，多余的 null 会干扰严格解析的客户端
            Assert("chat 响应：不输出 null 字段", !nd.Contains("null"));
        }

        /// <summary>OpenAI 响应 → Ollama /api/generate：必须是 response 字符串而非 message 对象。</summary>
        private static void CheckGenerateResponseConversion()
        {
            const String oa = """
            {"choices":[{"message":{"role":"assistant","content":"世界"},"finish_reason":"stop"}]}
            """;

            var nd = OpenAiAdapter.ToOllamaGenerateNdJson(oa, new ModelOptions { Id = "m1" });

            Assert("generate 响应：使用 response 字段", nd.Contains("\"response\":\"世界\""));
            Assert("generate 响应：不得含 message 对象", !nd.Contains("\"message\""));
        }

        /// <summary>推理模型：上游 reasoning_content 应映射为 Ollama thinking。</summary>
        private static void CheckThinkingMapping()
        {
            const String oa = """
            {"choices":[{"message":{"role":"assistant","content":"答案","reasoning_content":"推理过程"},
             "finish_reason":"stop"}]}
            """;

            var nd = OpenAiAdapter.ToOllamaNdJson(oa, new ModelOptions { Id = "r1" });

            Assert("thinking 映射：reasoning_content → thinking", nd.Contains("\"thinking\":\"推理过程\""));
        }

        /// <summary>上游返回无法解析的内容时，应归类为 502 而非 500。</summary>
        private static void CheckUpstreamErrorIsBadGateway()
        {
            try
            {
                OpenAiAdapter.ToOllamaNdJson("<html>502 Bad Gateway</html>", new ModelOptions { Id = "m1" });
                Fail("上游异常分类", "解析非 JSON 响应本应抛出 HubException");
            }
            catch (HubException ex)
            {
                Assert("上游异常分类：非 JSON 响应归为 502",
                    ex.StatusCode == System.Net.HttpStatusCode.BadGateway);
            }
            catch (Exception ex)
            {
                Fail("上游异常分类", $"期望 HubException，实得 {ex.GetType().Name}");
            }
        }

        /// <summary>M2：stream 字段须按请求原样透传上游（Copilot 默认 stream:true）。</summary>
        private static void CheckStreamPassthrough()
        {
            var offReq = new OllamaChatRequest { model = "m1", stream = false };
            offReq.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            var off = OpenAiAdapter.BuildOpenAiRequest(offReq, new ModelOptions { Id = "m1" });
            Assert("stream 透传：false 下发上游", off.Contains("\"stream\":false"));

            var onReq = new OllamaChatRequest { model = "m1", stream = true };
            onReq.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            var on = OpenAiAdapter.BuildOpenAiRequest(onReq, new ModelOptions { Id = "m1" });
            Assert("stream 透传：true 下发上游", on.Contains("\"stream\":true"));
        }

        /// <summary>M2：forceStream=true 时，无论客户端是否要求流式，都应强制向上游请求 SSE（统一桥接的前提）。</summary>
        private static void CheckForceStream()
        {
            var offReq = new OllamaChatRequest { model = "m1", stream = false };
            offReq.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            var off = OpenAiAdapter.BuildOpenAiRequest(offReq, new ModelOptions { Id = "m1" }, forceStream: true);
            Assert("forceStream：客户端 false 仍强制上游 stream:true", off.Contains("\"stream\":true"));

            var onReq = new OllamaChatRequest { model = "m1", stream = true };
            onReq.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            var on = OpenAiAdapter.BuildOpenAiRequest(onReq, new ModelOptions { Id = "m1" }, forceStream: true);
            Assert("forceStream：客户端 true 仍为 stream:true", on.Contains("\"stream\":true"));
        }

        /// <summary>v0.32.6 对齐：stream_options（含 include_usage）须原样透传上游，使上游以独立块返回 usage；缺省时不下发该字段。</summary>
        private static void CheckStreamOptionsPassthrough()
        {
            var withOpts = new OllamaChatRequest { model = "m1", stream = true };
            withOpts.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            withOpts.stream_options = new Dictionary<String, Object?> { ["include_usage"] = true };
            var on = OpenAiAdapter.BuildOpenAiRequest(withOpts, new ModelOptions { Id = "m1" });
            Assert("stream_options 透传：含 stream_options 字段", on.Contains("\"stream_options\""));
            Assert("stream_options 透传：含 include_usage", on.Contains("\"include_usage\""));

            var noOpts = new OllamaChatRequest { model = "m1", stream = true };
            noOpts.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            var off = OpenAiAdapter.BuildOpenAiRequest(noOpts, new ModelOptions { Id = "m1" });
            Assert("stream_options 透传：缺省时不下发该字段", !off.Contains("\"stream_options\""));
        }

        /// <summary>M2：逐块 SSE → 累积 Ollama 帧（done:false → done:true + usage）。</summary>
        private static void CheckStreamTranslation()
        {
        var tr = new OllamaStreamTranslator(new ModelOptions { Id = "m1" }, forGenerate: false);
        var frames = new List<String>
        {
            tr.Consume("{\"choices\":[{\"delta\":{\"role\":\"assistant\",\"content\":\"你\"}}]}"),
            tr.Consume("{\"choices\":[{\"delta\":{\"content\":\"好\"}}]}"),
            tr.Consume("{\"choices\":[{\"delta\":{}}],\"usage\":{\"prompt_tokens\":2,\"completion_tokens\":3}}"),
        };

        // 增量语义：每帧只含本块 delta，而非累积全文（修复 CherryStudio 等原生 Ollama 客户端重复输出）
        Assert("流式翻译：首帧 content 仅含增量 你", frames[0].Contains("\"content\":\"你\""));
        Assert("流式翻译：次帧 content 仅含增量 好", frames[1].Contains("\"content\":\"好\""));
        Assert("流式翻译：增量帧不含累积全文 你好", !String.Join("\n", frames).Contains("\"content\":\"你好\""));
        Assert("流式翻译：每帧 done=false", frames.TrueForAll(f => f.Contains("\"done\":false")));

        // 流式结束帧：仅发结束信号，content 为空（与真实 Ollama 一致）
        var fin = tr.Finalize(false);
        Assert("流式翻译：末帧 done=true", fin.Contains("\"done\":true"));
        Assert("流式翻译：末帧 content 为空", fin.Contains("\"content\":\"\""));
        Assert("流式翻译：末帧不含累积全文", !fin.Contains("\"content\":\"你好\""));
        Assert("流式翻译：末帧含 eval_count", fin.Contains("\"eval_count\":3"));
        Assert("流式翻译：末帧含 prompt_eval_count", fin.Contains("\"prompt_eval_count\":2"));

        // 非流式路径：Finalize() 默认保留完整内容（单帧 done:true 含全文）
        var tr2 = new OllamaStreamTranslator(new ModelOptions { Id = "m1" }, forGenerate: false);
        tr2.Consume("{\"choices\":[{\"delta\":{\"content\":\"你\"}}]}");
        tr2.Consume("{\"choices\":[{\"delta\":{\"content\":\"好\"}}]}");
        var nonStream = tr2.Finalize();
        Assert("非流式：末帧含完整内容 你好", nonStream.Contains("\"content\":\"你好\""));
        Assert("非流式：末帧 done=true", nonStream.Contains("\"done\":true"));
        }

        /// <summary>M2：/api/generate 的流式帧须用 response 字符串而非 message 对象。</summary>
        private static void CheckStreamTranslationGenerate()
        {
        var tr = new OllamaStreamTranslator(new ModelOptions { Id = "m1" }, forGenerate: true);
        var frames = new List<String>
        {
            tr.Consume("{\"choices\":[{\"delta\":{\"content\":\"世\"}}]}"),
            tr.Consume("{\"choices\":[{\"delta\":{\"content\":\"界\"}}]}"),
        };
        // 增量：每帧只含本块 delta
        Assert("generate 流式：首帧 response 仅含增量 世", frames[0].Contains("\"response\":\"世\""));
        Assert("generate 流式：次帧 response 仅含增量 界", frames[1].Contains("\"response\":\"界\""));
        Assert("generate 流式：增量帧不含累积全文 世界", !String.Join("\n", frames).Contains("\"response\":\"世界\""));

        // 流式结束帧：response 为空（done:true）；非流式末帧才含完整内容
        var fin = String.Join("\n", frames) + tr.Finalize(false);
        Assert("generate 流式：末帧 response 为空", fin.Contains("\"response\":\"\""));
        Assert("generate 流式：不含 message 对象", !fin.Contains("\"message\""));

        // 非流式：Finalize() 含完整内容
        var tr2 = new OllamaStreamTranslator(new ModelOptions { Id = "m1" }, forGenerate: true);
        tr2.Consume("{\"choices\":[{\"delta\":{\"content\":\"世\"}}]}");
        tr2.Consume("{\"choices\":[{\"delta\":{\"content\":\"界\"}}]}");
        Assert("generate 非流式：末帧含完整内容 世界", tr2.Finalize().Contains("\"response\":\"世界\""));
        }

        /// <summary>M2：工具 schema 清洗须剔除上游不识别的键，并补 parameters.type=object。</summary>
        private static void CheckToolSchemaSanitizer()
        {
            var tools = new List<Object>
            {
                new Dictionary<String, Object>
                {
                    ["type"] = "function",
                    ["function"] = new Dictionary<String, Object>
                    {
                        ["name"] = "get_weather",
                        ["description"] = "获取天气",
                        ["parameters"] = new Dictionary<String, Object>
                        {
                            ["$schema"] = "http://json-schema.org/draft-07/schema",
                            ["title"] = "Weather",
                            ["additionalProperties"] = false,
                            ["type"] = "object",
                            ["properties"] = new Dictionary<String, Object> { ["city"] = new Dictionary<String, Object> { ["type"] = "string" } },
                            ["x-vendor-ext"] = "drop-me",
                        },
                    },
                },
            };

            var cleaned = ToolSchemaSanitizer.Sanitize(tools);
            var json = JsonHelper.ToJson(cleaned);

            Assert("schema 清洗：剔除 $schema", !json.Contains("$schema"));
            Assert("schema 清洗：剔除 additionalProperties", !json.Contains("additionalProperties"));
            Assert("schema 清洗：剔除 title", !json.Contains("\"title\""));
            Assert("schema 清洗：剔除 x- 扩展键", !json.Contains("x-vendor-ext"));
            Assert("schema 清洗：保留函数名与 parameters", json.Contains("get_weather") && json.Contains("\"parameters\""));
            Assert("schema 清洗：parameters 保留 type=object", json.Contains("\"type\":\"object\""));
        }

        /// <summary>M2：工具须透传上游且经清洗，tool_choice 原样透传。</summary>
        private static void CheckToolForwarding()
        {
            var tools = new List<Object>
            {
                new Dictionary<String, Object>
                {
                    ["type"] = "function",
                    ["function"] = new Dictionary<String, Object>
                    {
                        ["name"] = "f",
                        ["parameters"] = new Dictionary<String, Object> { ["$schema"] = "x" },
                    },
                },
            };

            var req = new OllamaChatRequest { model = "m1", stream = false, tools = tools, tool_choice = "auto" };
            req.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            var json = OpenAiAdapter.BuildOpenAiRequest(req, new ModelOptions { Id = "m1" });

            Assert("工具透传：请求含 tools", json.Contains("\"tools\""));
            Assert("工具透传：含工具名 f", json.Contains("\"f\""));
            Assert("工具透传：清洗掉 $schema", !json.Contains("$schema"));
            Assert("工具透传：tool_choice 透传", json.Contains("\"tool_choice\":\"auto\""));
        }

        /// <summary>M4：settings.json 变更后重载应为"整体替换"而非"累加合并"，否则热重载会残留已删除的模型。</summary>
        private static void CheckConfigHotReload()
        {
            var dir = Path.Combine(Path.GetTempPath(), "ollamahub_hot_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var file = Path.Combine(dir, "settings.json");
                File.WriteAllText(file, "{\"providers\":[{\"id\":\"p1\",\"baseUrl\":\"https://x\"}],\"models\":[{\"id\":\"m1\",\"provider\":\"p1\"}]}");
                ModelRegistry.Instance.Load(file);
                Assert("热重载：首次加载 1 个模型", ModelRegistry.Instance.Models.Count == 1 && ModelRegistry.Instance.Models[0].Id == "m1");

                // 模拟 setkey / 编辑器把配置改成只有 m2（m1 被移除）
                File.WriteAllText(file, "{\"providers\":[{\"id\":\"p2\",\"baseUrl\":\"https://y\"}],\"models\":[{\"id\":\"m2\",\"provider\":\"p2\"}]}");
                ModelRegistry.Instance.Load(file);

                Assert("热重载：重载后为整体替换", ModelRegistry.Instance.Models.Count == 1);
                Assert("热重载：旧模型 m1 已被移除", !ModelRegistry.Instance.Models.Any(m => m.Id == "m1"));
                Assert("热重载：新模型 m2 已生效", ModelRegistry.Instance.Models.Any(m => m.Id == "m2"));
            }
            catch (Exception ex)
            {
                Fail("热重载", ex.Message);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>M4：9 家内置供应商预设齐备，且脚手架可序列化为合法 settings.json。</summary>
        private static void CheckProviderPresets()
        {
            Assert("预设：共 12 家内置供应商", ProviderPresets.All.Count == 12);
            foreach (var p in ProviderPresets.All)
            {
                Assert($"预设 {p.Id}：baseUrl 非空", !String.IsNullOrEmpty(p.BaseUrl));
                Assert($"预设 {p.Id}：至少 1 个已知模型", p.Models.Count > 0);
                foreach (var m in p.Models)
                    Assert($"预设 {p.Id} 模型 {m.Id}：已归属供应商", !String.IsNullOrEmpty(m.Provider));
            }

            // 脚手架：序列化 → 反序列化 往返不丢供应商
            var settings = ProviderPresets.BuildSettings(ProviderPresets.All);
            settings.Normalize();
            var json = JsonHelper.ToJson(settings);
            var back = JsonHelper.ToJsonEntity<HubSettings>(json);
            Assert("预设：脚手架含 12 家供应商", back.Providers.Count == 12);
            Assert("预设：脚手架含模型", back.Models.Count > 0);
        }

        /// <summary>M4：防漂移——各家"标志性模型 Id"必须始终存在，防止预设被误改名/误删导致用户配置失效。</summary>
        private static void CheckPresetModelIds()
        {
            // 每条目为该供应商"必须保留"的标志性模型 Id（子集，非全量）；
            // 一旦有人重命名或删除其中某个，self-test 立即 FAIL，把"静默漂移"变成"编译期可见的回归"。
            var expected = new Dictionary<String, String[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["deepseek"]   = new[] { "deepseek-flash", "deepseek-v4-pro" },
                ["qwen"]       = new[] { "qwen4-max", "qwen4-35b-a3b", "qwen3.8-max", "qwen3.8-flash", "qwen3.8-27b" },
                ["kimi"]       = new[] { "kimi-k3.1-pro", "kimi-k3" },
                ["glm"]        = new[] { "glm-5.4", "glm-5.3", "glm-5.3-flash", "glm-5.3-flashx" },
                ["zhipu"]      = new[] { "zhipu-glm-5.4", "zhipu-glm-5.3", "zhipu-glm-5.3-flash", "zhipu-glm-5.3-flashx" },
                ["siliconflow"]= new[] { "deepseek-ai/DeepSeek-V4-Flash-0731", "zhipuai/GLM-5.3", "moonshotai/Kimi-K3.1-Pro" },
                ["volcengine"] = new[] { "doubao-seed-2-2-turbo-261215", "doubao-seed-2-1-pro-260915", "doubao-seed-2-1-lite-260915", "doubao-seed-evolving", "kimi-k3-1-pro-261024" },
                ["hunyuan"]    = new[] { "hy3", "hy4", "hy4-flash" },
                ["modelscope"] = new[] { "Qwen/Qwen3.8-27B", "deepseek-ai/DeepSeek-V4.1-Flash-1017" },
                ["openrouter"] = new[] { "moonshotai/kimi-k3.2-flash", "tencent/hy4.1-flash", "anthropic/claude-opus-5.6", "anthropic/claude-sonnet-5.6", "openai/gpt-6.3-astra", "google/gemini-helium", "openai/gpt-6.2-astra", "openai/gpt-6.2-sol", "openai/gpt-6-astra", "anthropic/claude-fable-5.2", "google/gemini-4-neon", "google/gemini-4-hydrogen", "tencent/hy4-flash" },
                ["anthropic"]  = new[] { "claude-opus-5-6", "claude-sonnet-5-6", "claude-fable-5-2", "claude-opus-5-5" },
                ["gemini"]     = new[] { "gemini-helium", "gemini-4-neon", "gemini-4-hydrogen", "gemini-4-carbon" },
            };

            // 预建 (providerId -> 模型 Id 集合)
            var index = ProviderPresets.All.ToDictionary(
                p => p.Id,
                p => new HashSet<String>(p.Models.Select(m => m.Id), StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);

            foreach (var (pid, ids) in expected)
            {
                Assert($"防漂移：预设 {pid} 存在", index.ContainsKey(pid));
                if (!index.TryGetValue(pid, out var have)) continue;
                foreach (var id in ids)
                    Assert($"防漂移：{pid} 标志模型 {id} 存在", have.Contains(id));
            }
        }

        /// <summary>M4：模型命名空间化——Z.ai(zhipu) 与 BigModel(glm) 模型集相同但 Id 已命名空间化，
        /// 上游请求必须发"真实模型名"(UpstreamModel)，而非 hub 内部命名空间 Id，否则 Z.ai 不识别。</summary>
        private static void CheckUpstreamModelMapping()
        {
            // 1) 预设层面：zhipu 模型 Id 命名空间化，但 UpstreamModel 指向真实上游名
            var all = ProviderPresets.All;
            var zhipu = all.First(p => String.Equals(p.Id, "zhipu", StringComparison.OrdinalIgnoreCase));
            var zModel = zhipu.Models.First(m => m.Id == "zhipu-glm-5.3");
            Assert("上游名映射：zhipu 模型 Id 命名空间化", zModel.Id == "zhipu-glm-5.3");
            Assert("上游名映射：zhipu 模型 UpstreamModel 为真实名 glm-5.3", zModel.UpstreamModel == "glm-5.3");
            Assert("上游名映射：UpstreamModelName 回落到真实名", zModel.UpstreamModelName == "glm-5.3");

            // 2) 构建上游 OpenAI 请求时，发出的 model 字段必须是真实上游名（glm-5.3），而非 zhipu-glm-5.3
            var req = new OllamaChatRequest { model = "zhipu-glm-5.3", stream = false };
            req.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            var json = new OpenAiUpstreamAdapter().BuildRequest(req, zModel, forceStream: false);
            Assert("上游名映射：请求体含真实上游模型名 glm-5.3", json.Contains("glm-5.3"));
            Assert("上游名映射：请求体不含命名空间 Id zhipu-glm-5.3", !json.Contains("zhipu-glm-5.3"));

            // 1b) 12-02 新增 GLM-5.4 双通道同样必须映射回真实上游名
            var z54 = zhipu.Models.First(m => m.Id == "zhipu-glm-5.4");
            Assert("上游名映射：zhipu-glm-5.4 → glm-5.4", z54.UpstreamModelName == "glm-5.4");

            // 3) 回落语义：未配置 UpstreamModel 时，UpstreamModelName == Id（如 glm 供应商）
            var glmModel = all.First(p => String.Equals(p.Id, "glm", StringComparison.OrdinalIgnoreCase))
                              .Models.First(m => m.Id == "glm-5.3");
            Assert("上游名映射：未配置时 UpstreamModelName 回落 Id", glmModel.UpstreamModelName == "glm-5.3");
        }

        /// <summary>M5：流式 tool_calls 跨块合并进 Ollama message.tool_calls（Copilot Agent 模式依赖）。</summary>
        private static void CheckToolCallsResponseMerge()
        {
            var tr = new OllamaStreamTranslator(new ModelOptions { Id = "m1" }, forGenerate: false);
            // 第一块：函数名 + arguments 前半
            tr.Consume("{\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_1\",\"type\":\"function\",\"function\":{\"name\":\"get_weather\",\"arguments\":\"{\\\"city\\\":\\\"\"}}]}}]}");
            // 第二块：arguments 后半（跨块拼接）
            tr.Consume("{\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"Beijing\\\"}\"}}]}}]}");
            var fin = tr.Finalize(false);

            Assert("tool_calls 响应：合并出 tool_calls", fin.Contains("\"tool_calls\""));
            Assert("tool_calls 响应：含调用 id", fin.Contains("call_1"));
            Assert("tool_calls 响应：含函数名", fin.Contains("get_weather"));
            Assert("tool_calls 响应：arguments 跨块拼接含 Beijing", fin.Contains("Beijing"));
            Assert("tool_calls 响应：末帧 done=true", fin.Contains("\"done\":true"));
        }

        /// <summary>M5：构建上游 OpenAI 请求时，tool 消息必须带 tool_call_id 且与 assistant tool_calls 的 id 对应（DeepSeek 等强制要求，缺失即 400）。</summary>
        private static void CheckToolCallIdRequestPassthrough()
        {
            // 场景 A：入站已带 id 与 tool_call_id，应原样透传
            var req = new OllamaChatRequest { model = "m1", stream = false };
            req.messages.Add(new OllamaMessage { role = "user", content = "天气如何？" });
            req.messages.Add(new OllamaMessage
            {
                role = "assistant",
                content = null,
                tool_calls = new List<Object> { new Dictionary<String, Object?>
                {
                    ["id"] = "call_abc",
                    ["type"] = "function",
                    ["function"] = new Dictionary<String, Object?> { ["name"] = "get_weather", ["arguments"] = "{}" },
                }},
            });
            req.messages.Add(new OllamaMessage
            {
                role = "tool",
                content = "晴 25℃",
                tool_call_id = "call_abc",
            });

            var json = new OpenAiUpstreamAdapter().BuildRequest(req, new ModelOptions { Id = "m1" }, forceStream: false);
            Assert("tool_call_id：请求含 tool_call_id 字段", json.Contains("tool_call_id"));
            Assert("tool_call_id：tool 消息引用 assistant 的 call_abc", json.Contains("call_abc"));

            // 场景 B：入站缺失 id / tool_call_id，应自动合成 call_0 并配对，避免上游 400
            var req2 = new OllamaChatRequest { model = "m1", stream = false };
            req2.messages.Add(new OllamaMessage { role = "user", content = "hi" });
            req2.messages.Add(new OllamaMessage
            {
                role = "assistant",
                tool_calls = new List<Object> { new Dictionary<String, Object?>
                {
                    ["type"] = "function",
                    ["function"] = new Dictionary<String, Object?> { ["name"] = "f", ["arguments"] = "{}" },
                }},
            });
            req2.messages.Add(new OllamaMessage { role = "tool", content = "ok" });

            var json2 = new OpenAiUpstreamAdapter().BuildRequest(req2, new ModelOptions { Id = "m1" }, forceStream: false);
            Assert("tool_call_id：缺失时自动合成 call_0", json2.Contains("tool_call_id") && json2.Contains("call_0"));
        }

        /// <summary>M6：OpenAI 多模态——user 消息带 images 时 content 须变为含 image_url 的数组。</summary>
        private static void CheckMultimodalOpenAi()
        {
            var req = new OllamaChatRequest { model = "m1", stream = false };
            req.messages.Add(new OllamaMessage
            {
                role = "user",
                content = "描述这张图",
                images = new List<String> { "data:image/png;base64,iVBORw0KGgo=" },
            });

            var json = new OpenAiUpstreamAdapter().BuildRequest(req, new ModelOptions { Id = "m1" }, forceStream: false);

            Assert("多模态：请求含 image_url", json.Contains("\"image_url\""));
            Assert("多模态：图片以 data URI 内联", json.Contains("data:image/png;base64,iVBORw0KGgo="));
            Assert("多模态：含原始文本", json.Contains("描述这张图"));

            // 纯 base64（无 data URI 前缀）也须正确判定为 png
            var img2 = OpenAiAdapter.SplitImage("iVBORw0KGgoAAAA");
            Assert("多模态：纯 base64 默认 image/png", img2.mime == "image/png" && img2.b64 == "iVBORw0KGgoAAAA");
        }

        /// <summary>M6：上游适配器工厂按 ApiMode 正确分发，未知模式回落 openai。</summary>
        private static void CheckAdapterFactoryDispatch()
        {
            Assert("适配器工厂：anthropic → Anthropic 适配器", UpstreamAdapterFactory.Get("anthropic") is AnthropicUpstreamAdapter);
            Assert("适配器工厂：gemini → Gemini 适配器", UpstreamAdapterFactory.Get("gemini") is GeminiUpstreamAdapter);
            Assert("适配器工厂：google → Gemini 适配器", UpstreamAdapterFactory.Get("google") is GeminiUpstreamAdapter);
            Assert("适配器工厂：openai → OpenAI 适配器", UpstreamAdapterFactory.Get("openai") is OpenAiUpstreamAdapter);
            Assert("适配器工厂：responses → Responses 适配器", UpstreamAdapterFactory.Get("responses") is ResponsesUpstreamAdapter);
            Assert("适配器工厂：空 → OpenAI 适配器", UpstreamAdapterFactory.Get("") is OpenAiUpstreamAdapter);
            Assert("适配器工厂：未知模式回落 openai", UpstreamAdapterFactory.Get("bogus-vendor") is OpenAiUpstreamAdapter);
        }

        /// <summary>M6：Anthropic SSE（event/data 块）经适配器翻译后，Ollama 帧含文本 / 工具调用 / 用量。</summary>
        private static void CheckAnthropicStreamTranslation()
        {
            var sse = new StringBuilder();
            void Ev(String type, Object data)
            {
                sse.Append("event: ").Append(type).Append('\n');
                sse.Append("data: ").Append(JsonHelper.ToJson(data)).Append("\n\n");
            }

            Ev("message_start", new Dictionary<String, Object?> { ["type"] = "message_start", ["message"] = new Dictionary<String, Object?> { ["usage"] = new Dictionary<String, Object?> { ["input_tokens"] = 5 } } });
            Ev("content_block_start", new Dictionary<String, Object?> { ["type"] = "content_block_start", ["index"] = 0, ["content_block"] = new Dictionary<String, Object?> { ["type"] = "text", ["text"] = "" } });
            Ev("content_block_delta", new Dictionary<String, Object?> { ["type"] = "content_block_delta", ["index"] = 0, ["delta"] = new Dictionary<String, Object?> { ["type"] = "text_delta", ["text"] = "Hello" } });
            Ev("content_block_start", new Dictionary<String, Object?> { ["type"] = "content_block_start", ["index"] = 1, ["content_block"] = new Dictionary<String, Object?> { ["type"] = "tool_use", ["id"] = "tu_1", ["name"] = "get_weather" } });
            Ev("content_block_delta", new Dictionary<String, Object?> { ["type"] = "content_block_delta", ["index"] = 1, ["delta"] = new Dictionary<String, Object?> { ["type"] = "input_json_delta", ["partial_json"] = "{\"city\":" } });
            Ev("content_block_delta", new Dictionary<String, Object?> { ["type"] = "content_block_delta", ["index"] = 1, ["delta"] = new Dictionary<String, Object?> { ["type"] = "input_json_delta", ["partial_json"] = "\"Beijing\"}" } });
            Ev("message_delta", new Dictionary<String, Object?> { ["type"] = "message_delta", ["delta"] = new Dictionary<String, Object?> { ["stop_reason"] = "tool_use" }, ["usage"] = new Dictionary<String, Object?> { ["output_tokens"] = 12 } });
            Ev("message_stop", new Dictionary<String, Object?> { ["type"] = "message_stop" });

            using var resp = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(sse.ToString()) };
            var frames = new List<String>();
            new AnthropicUpstreamAdapter().ReadStream(resp, frames.Add, CancellationToken.None);

            var tr = new OllamaStreamTranslator(new ModelOptions { Id = "m1" }, forGenerate: false);
            var ollama = String.Join("\n", frames.Select(f => tr.Consume(f))) + tr.Finalize();

            Assert("Anthropic 流：文本 Hello 已翻译", ollama.Contains("\"content\":\"Hello\""));
            Assert("Anthropic 流：工具调用 id 透传", ollama.Contains("tu_1"));
            Assert("Anthropic 流：工具名透传", ollama.Contains("get_weather"));
            Assert("Anthropic 流：arguments 跨块拼接含 Beijing", ollama.Contains("Beijing"));
            Assert("Anthropic 流：末帧 done=true", ollama.Contains("\"done\":true"));
            Assert("Anthropic 流：eval_count 回填", ollama.Contains("\"eval_count\":12"));
            Assert("Anthropic 流：prompt_eval_count 回填", ollama.Contains("\"prompt_eval_count\":5"));
        }

        /// <summary>M6：Anthropic 非流式响应（content 数组含 text + tool_use）转换为 Ollama 帧。</summary>
        private static void CheckAnthropicNonStream()
        {
            var json = JsonHelper.ToJson(new Dictionary<String, Object?>
            {
                ["content"] = new List<Object?>
                {
                    new Dictionary<String, Object?> { ["type"] = "text", ["text"] = "Hello" },
                    new Dictionary<String, Object?> { ["type"] = "tool_use", ["id"] = "t1", ["name"] = "f", ["input"] = new Dictionary<String, Object?> { ["a"] = 1 } },
                },
                ["stop_reason"] = "end_turn",
                ["usage"] = new Dictionary<String, Object?> { ["input_tokens"] = 2, ["output_tokens"] = 4 },
            });

            var oaLike = new AnthropicUpstreamAdapter().ConvertNonStream(json, new ModelOptions { Id = "m1" });
            var nd = OpenAiAdapter.ToOllamaNdJson(oaLike, new ModelOptions { Id = "m1" });

            Assert("Anthropic 非流式：文本 Hello", nd.Contains("\"content\":\"Hello\""));
            Assert("Anthropic 非流式：工具名 f", nd.Contains("\"f\""));
            Assert("Anthropic 非流式：eval_count 回填", nd.Contains("\"eval_count\":4"));
        }

        /// <summary>2026-12-09：Ollama 新兼容端点 /v1/messages —— Anthropic 入站请求/响应双向翻译。</summary>
        private static void CheckAnthropicInbound()
        {
            var adapter = new AnthropicInboundAdapter();
            var request = @"{
                ""model"": ""glm-5.4"",
                ""max_tokens"": 1024,
                ""stream"": true,
                ""system"": ""be concise"",
                ""messages"": [
                    {""role"": ""user"", ""content"": [
                        {""type"": ""text"", ""text"": ""hello""},
                        {""type"": ""image"", ""source"": {""type"": ""base64"", ""media_type"": ""image/png"", ""data"": ""AAAA""}}
                    ]}
                ],
                ""tools"": [
                    {""name"": ""lookup"", ""description"": ""d"", ""input_schema"": {""type"": ""object"", ""properties"": {""q"": {""type"": ""string""}}}}
                ]
            }";
            var parsed = adapter.Parse(request);
            Assert("Anthropic 入站：model 解析", parsed.Model == "glm-5.4" && parsed.Chat.model == "glm-5.4");
            Assert("Anthropic 入站：stream 解析", parsed.Stream);
            Assert("Anthropic 入站：system 置顶", parsed.Chat.messages.Count == 2 &&
                parsed.Chat.messages[0].role == "system" && parsed.Chat.messages[0].content == "be concise");
            Assert("Anthropic 入站：base64 图片转 data URI", parsed.Chat.messages[1].images != null &&
                parsed.Chat.messages[1].images![0] == "data:image/png;base64,AAAA");
            Assert("Anthropic 入站：max_tokens → num_predict", parsed.Chat.options != null &&
                parsed.Chat.options!.ContainsKey("num_predict"));
            var tools = parsed.Chat.tools as List<Object>;
            Assert("Anthropic 入站：tools 转 OpenAI 风格", tools != null && tools.Count == 1 &&
                JsonHelper.ToJson(tools).Contains("\"lookup\""));

            var f1 = @"{""model"":""glm-5.4"",""message"":{""role"":""assistant"",""content"":""你""},""done"":false,""eval_count"":1,""prompt_eval_count"":10}";
            var f2 = @"{""model"":""glm-5.4"",""message"":{""role"":""assistant"",""content"":""好""},""done"":false,""eval_count"":2,""prompt_eval_count"":10}";
            var end = @"{""model"":""glm-5.4"",""message"":{""role"":""assistant"",""content"":""""},""done"":true,""done_reason"":""stop"",""eval_count"":5,""prompt_eval_count"":10}";
            var sse = adapter.ToStreamEvents(new[] { f1, f2, end }, "glm-5.4");
            Assert("Anthropic 入站：SSE message_start", sse.Contains("event: message_start") && sse.Contains("\"input_tokens\":10"));
            Assert("Anthropic 入站：SSE 两次文本增量", sse.Split("\"type\":\"text_delta\"").Length - 1 == 2);
            Assert("Anthropic 入站：SSE message_delta 用量", sse.Contains("\"output_tokens\":5"));
            Assert("Anthropic 入站：SSE message_stop", sse.Contains("event: message_stop"));

            var nonStream = adapter.ToResponse(end.Replace("\"content\":\"\"", "\"content\":\"你好\""), "glm-5.4");
            Assert("Anthropic 入站：非流式文本与结束原因", nonStream.Contains("\"text\":\"你好\"") &&
                nonStream.Contains("\"stop_reason\":\"end_turn\""));

            var toolFrame = JsonHelper.ToJson(new Dictionary<String, Object?>
            {
                ["message"] = new Dictionary<String, Object?>
                {
                    ["role"] = "assistant",
                    ["content"] = "",
                    ["tool_calls"] = new List<Object?>
                    {
                        new Dictionary<String, Object?>
                        {
                            ["id"] = "call_1",
                            ["type"] = "function",
                            ["function"] = new Dictionary<String, Object?> { ["name"] = "get_weather", ["arguments"] = "{\"city\":\"上海\"}" },
                        },
                    },
                },
                ["done"] = true,
                ["done_reason"] = "stop",
                ["eval_count"] = 3,
                ["prompt_eval_count"] = 8,
            });
            var toolResponse = adapter.ToResponse(toolFrame, "glm-5.4");
            Assert("Anthropic 入站：tool_use 块与 stop_reason", toolResponse.Contains("\"type\":\"tool_use\"") &&
                toolResponse.Contains("\"stop_reason\":\"tool_use\"") && toolResponse.Contains("上海"));
        }

        /// <summary>2026-12-21：协议侧更新——Ollama /api/show licenses 字段、Anthropic stop_reason 新枚举、OpenAI 旧式 /v1/completions 入站翻译。</summary>
        private static void CheckProtocol20261221()
        {
            // 1) /api/show：Ollama v0.40.21 新增 licenses 数组（旧 license 字段保留兼容，已标 deprecated）
            var show = new OllamaShowResponse();
            Assert("show：licenses 默认空数组（v0.40.21）", show.licenses != null && show.licenses.Length == 0);
            var showJson = JsonHelper.ToJson(show);
            Assert("show：响应 JSON 含 licenses 字段", showJson.Contains("\"licenses\""));

            // 2) Anthropic Messages：stop_reason 新枚举（refusal / pause_turn / model_context_window_exceeded）
            var inbound = new AnthropicInboundAdapter();
            String StopOf(String doneReason)
            {
                var frame = JsonHelper.ToJson(new Dictionary<String, Object?>
                {
                    ["message"] = new Dictionary<String, Object?> { ["role"] = "assistant", ["content"] = "x" },
                    ["done"] = true,
                    ["done_reason"] = doneReason,
                    ["eval_count"] = 1,
                    ["prompt_eval_count"] = 1,
                });
                return inbound.ToResponse(frame, "m1");
            }
            Assert("Anthropic 入站：stop_reason=refusal 直通", StopOf("refusal").Contains("\"stop_reason\":\"refusal\""));
            Assert("Anthropic 入站：stop_reason=content_filter → refusal", StopOf("content_filter").Contains("\"stop_reason\":\"refusal\""));
            Assert("Anthropic 入站：stop_reason=pause_turn 直通", StopOf("pause_turn").Contains("\"stop_reason\":\"pause_turn\""));
            Assert("Anthropic 入站：stop_reason=model_context_window_exceeded 直通", StopOf("model_context_window_exceeded").Contains("\"stop_reason\":\"model_context_window_exceeded\""));
            Assert("Anthropic 入站：stop_reason=schema_enforcement_failed 直通", StopOf("schema_enforcement_failed").Contains("\"stop_reason\":\"schema_enforcement_failed\""));
            Assert("Anthropic 入站：流式 message_start 的 stop_reason 可为 null",
                inbound.ToStreamEvents(new[] { "{\"message\":{\"content\":\"x\"},\"done\":true}" }, "m1").Contains("\"stop_reason\":null"));

            // 3) OpenAI 旧式补全端点 /v1/completions（对齐 Ollama v0.40.20）
            Assert("透传路径：completions → /v1/completions",
                OllamaHttpServer.OllamaPassthroughPath(OllamaHttpServer.OllamaPassthrough.OpenAiCompletion) == "/v1/completions");

            var creq = new OpenAiCompletionRequest
            {
                model = "m1",
                prompt = "Hello",
                stream = true,
                temperature = 0.2,
                top_p = 0.9,
                max_tokens = 64,
            };
            var chat = OpenAiCompletionAdapter.ToChatRequest(creq);
            Assert("completions 请求：prompt 转单条 user 消息", chat.messages.Count == 1 && chat.messages[0].role == "user" && chat.messages[0].content == "Hello");
            Assert("completions 请求：model/stream 透传", chat.model == "m1" && chat.stream);
            Assert("completions 请求：采样参数进 options", chat.options != null && chat.options.ContainsKey("temperature") && chat.options.ContainsKey("top_p") && chat.options.ContainsKey("max_tokens"));
            Assert("completions 请求：prompt 数组取首项", OpenAiCompletionAdapter.ExtractPrompt(new List<Object> { "first", "second" }) == "first");

            var chatChunk = "{\"id\":\"chatcmpl-1\",\"object\":\"chat.completion.chunk\",\"created\":1700000000,\"model\":\"m1\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Hi\"},\"finish_reason\":null}]}";
            var line = OpenAiCompletionAdapter.FromChunk(chatChunk, "cmpl-x", 1700000000, "m1");
            Assert("completions 流式：块转为 text_completion", line != null && line.Contains("\"object\":\"text_completion\"") && line.Contains("\"text\":\"Hi\"") && line.Contains("\"finish_reason\":null"));
            Assert("completions 流式：空 delta 且无结束原因不产帧",
                OpenAiCompletionAdapter.FromChunk("{\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\"},\"finish_reason\":null}]}", "cmpl-x", 1, "m1") == null);
            var endLine = OpenAiCompletionAdapter.FromChunk("{\"choices\":[{\"index\":0,\"delta\":{},\"finish_reason\":\"length\"}]}", "cmpl-x", 1, "m1");
            Assert("completions 流式：结束块带 finish_reason=length", endLine != null && endLine.Contains("\"finish_reason\":\"length\""));

            var completion = OpenAiCompletionAdapter.BuildResponse("cmpl-x", 1700000000, "m1", "Hello world", "stop", 3, 2);
            Assert("completions 非流式：text_completion 结构与用量",
                completion.Contains("\"object\":\"text_completion\"") && completion.Contains("\"text\":\"Hello world\"") &&
                completion.Contains("\"finish_reason\":\"stop\"") && completion.Contains("\"prompt_tokens\":3") &&
                completion.Contains("\"completion_tokens\":2") &&                 completion.Contains("\"total_tokens\":5"));
        }

        /// <summary>2026-12-22：Claude Opus 5.6 / Sonnet 5.6 入预设（anthropic + openrouter 双通道），未上线/受限模型不得写入。</summary>
        private static void CheckPresets20261222()
        {
            var anthropic = ProviderPresets.Find("anthropic");
            Assert("2026-12-22：anthropic 预设存在", anthropic != null);
            var opus = anthropic!.Models.FirstOrDefault(m => m.Id == "claude-opus-5-6");
            var sonnet = anthropic.Models.FirstOrDefault(m => m.Id == "claude-sonnet-5-6");
            Assert("2026-12-22：anthropic 含 claude-opus-5-6（1M / 128K / 视觉）",
                opus != null && opus.ContextLength == 1000000 && opus.MaxTokens == 128000 && opus.Vision);
            Assert("2026-12-22：anthropic 含 claude-sonnet-5-6（1M / 128K / 视觉）",
                sonnet != null && sonnet.ContextLength == 1000000 && sonnet.MaxTokens == 128000 && sonnet.Vision);
            Assert("2026-12-22：anthropic 保留 Fable 5.2 / Opus 5.5 回退通道",
                anthropic.Models.Any(m => m.Id == "claude-fable-5-2") && anthropic.Models.Any(m => m.Id == "claude-opus-5-5"));

            var openrouter = ProviderPresets.Find("openrouter");
            Assert("2026-12-22：openrouter 同步上架 anthropic/claude-opus-5.6 与 anthropic/claude-sonnet-5.6",
                openrouter != null &&
                openrouter.Models.Any(m => m.Id == "anthropic/claude-opus-5.6") &&
                openrouter.Models.Any(m => m.Id == "anthropic/claude-sonnet-5.6"));
            Assert("2026-12-22：受限模型不写入（GPT-Ada / GPT-6.2 Cyber）",
                ProviderPresets.All.All(p => p.Models.All(m =>
                    !m.Id.Contains("gpt-ada", StringComparison.OrdinalIgnoreCase) &&
                    !m.Id.Contains("gpt-6.2-cyber", StringComparison.OrdinalIgnoreCase))));
        }

        /// <summary>2026-12-26：Kimi K3.2 Flash（仅 OpenRouter）与腾讯 Hy4.1 flash（混元原地升级 + OpenRouter）入预设；白名单/受限模型不写入。</summary>
        private static void CheckPresets20261226()
        {
            var openrouter = ProviderPresets.Find("openrouter");
            var kimiFlash = openrouter?.Models.FirstOrDefault(m => m.Id == "moonshotai/kimi-k3.2-flash");
            Assert("2026-12-26：openrouter 含 moonshotai/kimi-k3.2-flash（1M / 视觉 / 思考 / 丢弃固定采样参数）",
                kimiFlash != null && kimiFlash.ContextLength == 1048576 && kimiFlash.MaxTokens == 131072 &&
                kimiFlash.Vision && kimiFlash.Thinking &&
                kimiFlash.DropParams.Contains("temperature") && kimiFlash.DropParams.Contains("top_p"));
            var hy41 = openrouter?.Models.FirstOrDefault(m => m.Id == "tencent/hy4.1-flash");
            Assert("2026-12-26：openrouter 含 tencent/hy4.1-flash（1M / 64K / 视觉）",
                hy41 != null && hy41.ContextLength == 1048576 && hy41.MaxTokens == 65536 && hy41.Vision);

            // 混元 hy4-flash 原地升级为 Hy4.1 flash：TokenHub 调用参数仍是 hy4-flash，模型 Id 不变、仅显示名更新
            var hy = ProviderPresets.Find("hunyuan")?.Models.FirstOrDefault(m => m.Id == "hy4-flash");
            Assert("2026-12-26：混元 hy4-flash 原地升级 Hy4.1 flash（Id 不变、显示名更新）",
                hy != null && hy.DisplayName != null && hy.DisplayName.Contains("Hy4.1"));

            // Kimi 开放平台仍标注 kimi-k3.2-flash 暂未上线（仅联系销售），kimi 官方预设不写入
            var kimi = ProviderPresets.Find("kimi");
            Assert("2026-12-26：kimi 官方预设暂不写入 k3.2-flash（官方 API 未公开开放）",
                kimi != null && !kimi.Models.Any(m => m.Id.Contains("k3.2", StringComparison.OrdinalIgnoreCase)));

            // 白名单 / 受限垂直模型不写入（Gemini Helium for cyber 12-23 Fairwind 白名单、GPT-6.2 Cyber Daybreak Red 审批）
            Assert("2026-12-26：白名单/受限模型不写入（Helium for cyber / GPT-6.2 Cyber）",
                ProviderPresets.All.All(p => p.Models.All(m =>
                    !m.Id.Contains("cyber", StringComparison.OrdinalIgnoreCase))));
        }

        /// <summary>M6：Gemini SSE（data 行）经适配器翻译后，Ollama 帧含文本 / 用量 / 思考。</summary>
        private static void CheckGeminiStreamTranslation()
        {
            // 1) 普通文本 + 用量
            var sseText = "data: " + JsonHelper.ToJson(new Dictionary<String, Object?>
            {
                ["candidates"] = new List<Object?>
                {
                    new Dictionary<String, Object?>
                    {
                        ["content"] = new Dictionary<String, Object?> { ["parts"] = new List<Object?> { new Dictionary<String, Object?> { ["text"] = "Hi" } } },
                        ["finishReason"] = "STOP",
                    },
                },
                ["usageMetadata"] = new Dictionary<String, Object?> { ["promptTokenCount"] = 3, ["candidatesTokenCount"] = 7 },
            }) + "\n";

            using var respText = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(sseText) };
            var frames = new List<String>();
            new GeminiUpstreamAdapter().ReadStream(respText, frames.Add, CancellationToken.None);
            var tr = new OllamaStreamTranslator(new ModelOptions { Id = "m1" }, forGenerate: false);
            var ollamaText = String.Join("\n", frames.Select(f => tr.Consume(f))) + tr.Finalize();
            Assert("Gemini 流：文本 Hi 已翻译", ollamaText.Contains("\"content\":\"Hi\""));
            Assert("Gemini 流：eval_count 回填", ollamaText.Contains("\"eval_count\":7"));
            Assert("Gemini 流：prompt_eval_count 回填", ollamaText.Contains("\"prompt_eval_count\":3"));

            // 2) 思考过程（thought:true 的 part）映射为 thinking
            var sseThink = "data: " + JsonHelper.ToJson(new Dictionary<String, Object?>
            {
                ["candidates"] = new List<Object?>
                {
                    new Dictionary<String, Object?>
                    {
                        ["content"] = new Dictionary<String, Object?>
                        {
                            ["parts"] = new List<Object?>
                            {
                                new Dictionary<String, Object?> { ["thought"] = true, ["text"] = "hmm" },
                                new Dictionary<String, Object?> { ["text"] = "ans" },
                            },
                        },
                    },
                },
            }) + "\n";

            using var respThink = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(sseThink) };
            var frames2 = new List<String>();
            new GeminiUpstreamAdapter().ReadStream(respThink, frames2.Add, CancellationToken.None);
            var tr2 = new OllamaStreamTranslator(new ModelOptions { Id = "m1" }, forGenerate: false);
            var ollamaThink = String.Join("\n", frames2.Select(f => tr2.Consume(f))) + tr2.Finalize();
            Assert("Gemini 流：思考过程映射为 thinking", ollamaThink.Contains("\"thinking\":\"hmm\""));
            Assert("Gemini 流：正文 ans", ollamaThink.Contains("\"content\":\"ans\""));
        }

        /// <summary>M6：Gemini 非流式响应转换为 Ollama 帧。</summary>
        private static void CheckGeminiNonStream()
        {
            var json = JsonHelper.ToJson(new Dictionary<String, Object?>
            {
                ["candidates"] = new List<Object?>
                {
                    new Dictionary<String, Object?>
                    {
                        ["content"] = new Dictionary<String, Object?> { ["parts"] = new List<Object?> { new Dictionary<String, Object?> { ["text"] = "World" } } },
                    },
                },
                ["usageMetadata"] = new Dictionary<String, Object?> { ["promptTokenCount"] = 1, ["candidatesTokenCount"] = 2 },
            });

            var oaLike = new GeminiUpstreamAdapter().ConvertNonStream(json, new ModelOptions { Id = "m1" });
            var nd = OpenAiAdapter.ToOllamaNdJson(oaLike, new ModelOptions { Id = "m1" });
            Assert("Gemini 非流式：文本 World", nd.Contains("\"content\":\"World\""));
            Assert("Gemini 非流式：eval_count 回填", nd.Contains("\"eval_count\":2"));
        }

        /// <summary>M6+：Responses 请求应正确转换 input、图片、工具、工具结果与输出 token 参数。</summary>
        private static void CheckResponsesRequestConversion()
        {
            var req = new OllamaChatRequest
            {
                model = "m1",
                stream = false,
                options = new Dictionary<String, Object> { ["num_predict"] = 128, ["temperature"] = 0.3 },
                tools = new List<Object>
                {
                    new Dictionary<String, Object?>
                    {
                        ["type"] = "function",
                        ["function"] = new Dictionary<String, Object?>
                        {
                            ["name"] = "get_weather",
                            ["description"] = "查询天气",
                            ["parameters"] = new Dictionary<String, Object?> { ["type"] = "object" },
                        },
                    },
                },
            };
            req.messages.Add(new OllamaMessage
            {
                role = "user",
                content = "看图",
                images = new List<String> { "data:image/png;base64,AAAA" },
            });
            req.messages.Add(new OllamaMessage
            {
                role = "assistant",
                tool_calls = new List<Object>
                {
                    new Dictionary<String, Object?>
                    {
                        ["id"] = "call_1",
                        ["type"] = "function",
                        ["function"] = new Dictionary<String, Object?> { ["name"] = "get_weather", ["arguments"] = "{\"city\":\"广州\"}" },
                    },
                },
            });
            req.messages.Add(new OllamaMessage { role = "tool", tool_call_id = "call_1", content = "晴" });

            var adapter = new ResponsesUpstreamAdapter();
            var json = adapter.BuildRequest(req, new ModelOptions { Id = "m1", ReasoningEffort = "medium" }, forceStream: true);

            Assert("Responses 请求：URL 拼接 /responses",
                adapter.GetRequestUrl(new ProviderOptions { BaseUrl = "https://api.openai.com/v1" }, new ModelOptions()) == "https://api.openai.com/v1/responses");
            Assert("Responses 请求：使用 input items", json.Contains("\"input\""));
            Assert("Responses 请求：图片映射 input_image", json.Contains("\"type\":\"input_image\""));
            Assert("Responses 请求：历史工具调用映射 function_call", json.Contains("\"type\":\"function_call\""));
            Assert("Responses 请求：工具结果映射 function_call_output", json.Contains("\"type\":\"function_call_output\""));
            Assert("Responses 请求：max_tokens 映射 max_output_tokens", json.Contains("\"max_output_tokens\":128"));
            Assert("Responses 请求：工具定义为扁平 name", json.Contains("\"name\":\"get_weather\""));
            Assert("Responses 请求：reasoning effort 已下发", json.Contains("\"reasoning\":{\"effort\":\"medium\"}"));
            Assert("Responses 请求：强制上游流式", json.Contains("\"stream\":true"));
        }

        /// <summary>M6+：Responses SSE 应正确翻译文本、推理、工具调用、结束原因和 token 用量。</summary>
        private static void CheckResponsesStreamTranslation()
        {
            var events = new List<Object>
            {
                new Dictionary<String, Object?> { ["type"] = "response.output_text.delta", ["delta"] = "Hello" },
                new Dictionary<String, Object?> { ["type"] = "response.reasoning_summary_text.delta", ["delta"] = "think" },
                new Dictionary<String, Object?>
                {
                    ["type"] = "response.output_item.added",
                    ["output_index"] = 1,
                    ["item"] = new Dictionary<String, Object?>
                    {
                        ["type"] = "function_call", ["id"] = "fc_1", ["call_id"] = "call_1",
                        ["name"] = "get_weather", ["arguments"] = "",
                    },
                },
                new Dictionary<String, Object?>
                {
                    ["type"] = "response.function_call_arguments.delta", ["item_id"] = "fc_1",
                    ["output_index"] = 1, ["delta"] = "{\"city\":\"广州\"}",
                },
                new Dictionary<String, Object?>
                {
                    ["type"] = "response.completed",
                    ["response"] = new Dictionary<String, Object?>
                    {
                        ["status"] = "completed",
                        ["usage"] = new Dictionary<String, Object?> { ["input_tokens"] = 5, ["output_tokens"] = 9 },
                    },
                },
            };
            var sse = new StringBuilder();
            foreach (var item in events)
            {
                var type = (item as Dictionary<String, Object?>)?.Val("type")?.ToString() ?? "";
                sse.Append("event: ").Append(type).Append('\n');
                sse.Append("data: ").Append(JsonHelper.ToJson(item)).Append("\n\n");
            }

            using var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(sse.ToString()) };
            var chunks = new List<String>();
            new ResponsesUpstreamAdapter().ReadStream(response, chunks.Add, CancellationToken.None);
            var translator = new OllamaStreamTranslator(new ModelOptions { Id = "m1" }, forGenerate: false);
            var ollama = String.Join("\n", chunks.Select(translator.Consume)) + translator.Finalize(includeContent: false);

            Assert("Responses 流：文本 Hello 已翻译", ollama.Contains("\"content\":\"Hello\""));
            Assert("Responses 流：推理摘要映射 thinking", ollama.Contains("\"thinking\":\"think\""));
            Assert("Responses 流：工具调用 id 透传", ollama.Contains("call_1"));
            Assert("Responses 流：工具名透传", ollama.Contains("get_weather"));
            Assert("Responses 流：工具参数增量已合并", ollama.Contains("广州"));
            Assert("Responses 流：工具调用结束原因", ollama.Contains("\"done_reason\":\"stop\"") && ollama.Contains("\"tool_calls\""));
            Assert("Responses 流：eval_count 回填", ollama.Contains("\"eval_count\":9"));
            Assert("Responses 流：prompt_eval_count 回填", ollama.Contains("\"prompt_eval_count\":5"));
        }

        /// <summary>M6+：Responses 非流式 output items 应转换为统一 OpenAI 形状并可继续生成 Ollama 帧。</summary>
        private static void CheckResponsesNonStream()
        {
            var json = JsonHelper.ToJson(new Dictionary<String, Object?>
            {
                ["id"] = "resp_1",
                ["status"] = "completed",
                ["model"] = "m1",
                ["output"] = new List<Object?>
                {
                    new Dictionary<String, Object?>
                    {
                        ["type"] = "reasoning",
                        ["summary"] = new List<Object?> { new Dictionary<String, Object?> { ["type"] = "summary_text", ["text"] = "分析" } },
                    },
                    new Dictionary<String, Object?>
                    {
                        ["type"] = "message",
                        ["content"] = new List<Object?> { new Dictionary<String, Object?> { ["type"] = "output_text", ["text"] = "答案" } },
                    },
                    new Dictionary<String, Object?>
                    {
                        ["type"] = "function_call", ["id"] = "fc_1", ["call_id"] = "call_1",
                        ["name"] = "lookup", ["arguments"] = "{\"id\":1}",
                    },
                },
                ["usage"] = new Dictionary<String, Object?> { ["input_tokens"] = 3, ["output_tokens"] = 7 },
            });

            var oaLike = new ResponsesUpstreamAdapter().ConvertNonStream(json, new ModelOptions { Id = "m1" });
            var ollama = OpenAiAdapter.ToOllamaNdJson(oaLike, new ModelOptions { Id = "m1" });

            Assert("Responses 非流式：输出文本已转换", ollama.Contains("\"content\":\"答案\""));
            Assert("Responses 非流式：推理摘要已转换", ollama.Contains("\"thinking\":\"分析\""));
            Assert("Responses 非流式：工具调用已转换", ollama.Contains("lookup") && ollama.Contains("call_1"));
            Assert("Responses 非流式：eval_count 回填", ollama.Contains("\"eval_count\":7"));
            Assert("Responses 非流式：prompt_eval_count 回填", ollama.Contains("\"prompt_eval_count\":3"));
        }

        // ---- 断言工具 ----

        /// <summary>M3：HubSettings 采用 local/lanHttp/lanHttps 三监听结构，Save/Load 往返保留供应商。</summary>
        private static void CheckSettingsSchema()
        {
            var dir = Path.Combine(Path.GetTempPath(), "ollamahub_cfg_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var file = Path.Combine(dir, "settings.json");
                File.WriteAllText(file, "{\"local\":{\"enabled\":true,\"host\":\"127.0.0.1\",\"port\":12345},\"providers\":[{\"id\":\"p1\",\"baseUrl\":\"https://x\"}],\"models\":[{\"id\":\"m1\",\"provider\":\"p1\"}]}");
                var s = HubSettings.Load(file);
                Assert("配置 schema：local 节点解析 host/port", s.Local.Host == "127.0.0.1" && s.Local.Port == 12345);
                Assert("配置 schema：local 默认启用", s.Local.Enabled);
                Assert("配置 schema：lanHttps 默认禁用", !s.LanHttps.Enabled);
                Assert("配置 schema：lanHttps 默认端口 11435", s.LanHttps.Port == 11435);
                Assert("配置 schema：lanHttp 默认禁用", !s.LanHttp.Enabled);
                Assert("配置 schema：lanHttp 默认端口 11436", s.LanHttp.Port == 11436);
                Assert("配置 schema：local 推导 URL", s.Local.ResolveUrl("http") == "http://127.0.0.1:12345");

                // 三监听全启用场景：各自推导 URL 正确（local=http / lanHttp=http / lanHttps=https）
                var file3 = Path.Combine(dir, "settings3.json");
                File.WriteAllText(file3, "{\"local\":{\"enabled\":true,\"host\":\"127.0.0.1\",\"port\":11434},\"lanHttp\":{\"enabled\":true,\"host\":\"0.0.0.0\",\"port\":11436},\"lanHttps\":{\"enabled\":true,\"host\":\"0.0.0.0\",\"port\":11435,\"certificate\":\"hub.pfx\"}}");
                var s3 = HubSettings.Load(file3);
                Assert("配置 schema：三监听全启用解析", s3.Local.Enabled && s3.LanHttp.Enabled && s3.LanHttps.Enabled);
                Assert("配置 schema：local URL", s3.Local.ResolveUrl("http") == "http://127.0.0.1:11434");
                Assert("配置 schema：lanHttp URL", s3.LanHttp.ResolveUrl("http") == "http://0.0.0.0:11436");
                Assert("配置 schema：lanHttps URL", s3.LanHttps.ResolveUrl("https") == "https://0.0.0.0:11435");

                // 往返：写入后再读回，供应商/模型不丢
                s.Providers.Add(new ProviderOptions { Id = "p2", BaseUrl = "https://y" });
                s.Models.Add(new ModelOptions { Id = "m2", Provider = "p2" });
                s.Save(file);
                var s2 = HubSettings.Load(file);
                Assert("配置 schema：Save/Load 保留供应商", s2.Providers.Any(p => p.Id == "p2"));
                Assert("配置 schema：Save/Load 保留模型", s2.Models.Any(m => m.Id == "m2"));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>M3：SecretProtector 加密→解密还原，且不暴露明文。</summary>
        private static void CheckSetKeyRoundTrip()
        {
            var plain = "sk-secret-abc-123";
            var enc = SecretProtector.Protect(plain);
            Assert("密钥加密：返回 dpapi: 前缀", enc.StartsWith("dpapi:"));
            Assert("密钥加密：与明文不同", enc != plain);
            var dec = SecretProtector.Resolve(new ProviderOptions { ProtectedApiKey = enc });
            Assert("密钥解密：还原明文", dec == plain);
            // env: 形式透传环境变量
            Environment.SetEnvironmentVariable("NHUB_SELFTEST_KEY", plain);
            var fromEnv = SecretProtector.Resolve(new ProviderOptions { ProtectedApiKey = "env:NHUB_SELFTEST_KEY" });
            Assert("密钥解析：env: 形式读出环境变量", fromEnv == plain);
            Environment.SetEnvironmentVariable("NHUB_SELFTEST_KEY", null);
        }

        /// <summary>M3：用量统计累加与快照正确。</summary>
        private static void CheckUsageStats()
        {
            var u = new UsageStats();
            u.RecordSuccess("m1", 3, 7);
            u.RecordSuccess("m1", 1, 2);
            u.RecordError("m2", "boom");
            var snap = u.Snapshot();

            Assert("用量统计：m1 请求数=2", snap["m1"].Requests == 2);
            Assert("用量统计：m1 prompt token=4", snap["m1"].PromptTokens == 4);
            Assert("用量统计：m1 completion token=9", snap["m1"].CompletionTokens == 9);
            Assert("用量统计：m2 错误数=1", snap["m2"].Errors == 1);
            Assert("用量统计：m2 记录末次错误", snap["m2"].LastError == "boom");
        }

        /// <summary>M3：升级纯逻辑——版本比较、清单解析、替换脚本、文件替换。</summary>
        private static void CheckUpgradeLogic()
        {
            Assert("升级：1.2.3 > 1.2.0", UpgradeCommand.CompareVersions("1.2.3", "1.2.0") > 0);
            Assert("升级：1.2.0 < 1.2.3", UpgradeCommand.CompareVersions("1.2.0", "1.2.3") < 0);
            Assert("升级：1.2.3 == 1.2.3", UpgradeCommand.CompareVersions("1.2.3", "1.2.3") == 0);
            Assert("升级：v2.0.0 > 1.9.0（去 v 前缀）", UpgradeCommand.CompareVersions("v2.0.0", "1.9.0") > 0);

            var (ver, url, notes) = UpgradeCommand.ParseManifest("{\"version\":\"1.5.0\",\"url\":\"http://x/a.exe\",\"notes\":\"fix\"}");
            Assert("升级：清单解析 version", ver == "1.5.0");
            Assert("升级：清单解析 url", url == "http://x/a.exe");

            var gh = UpgradeCommand.ParseManifest("{\"tag_name\":\"v2.0.0\",\"assets\":[{\"browser_download_url\":\"http://x/b.exe\"}]}");
            Assert("升级：GitHub 清单取 tag_name", gh.version == "2.0.0");
            Assert("升级：GitHub 清单取 asset url", gh.url == "http://x/b.exe");

            // 双产物 Release：必须挑中与当前运行时匹配的 exe，不能盲取第一个（否则跨框架升级）
            var curTfm = UpgradeCommand.CurrentTargetFramework;
            Assert("升级：当前目标框架识别为 net8.0 或 net10.0", curTfm is "net8.0" or "net10.0");
            var multi = UpgradeCommand.ParseManifest(
                "{\"tag_name\":\"v3.0.0\",\"assets\":[" +
                "{\"browser_download_url\":\"http://x/NewLife.OllamaHub-net8.0.exe\"}," +
                "{\"browser_download_url\":\"http://x/NewLife.OllamaHub-net10.0.exe\"}]}");
            Assert("升级：双产物按当前框架挑 exe", multi.url == "http://x/NewLife.OllamaHub-" + curTfm + ".exe");
            var single = UpgradeCommand.ParseManifest("{\"tag_name\":\"v3.0.0\",\"assets\":[{\"browser_download_url\":\"http://x/NewLife.OllamaHub.exe\"}]}");
            Assert("升级：单产物（文件名无框架标记）回退首个", single.url == "http://x/NewLife.OllamaHub.exe");

            var script = UpgradeCommand.BuildReplaceScript(1234, @"C:\svc\a.exe", @"C:\tmp\b.exe", "NewLifeOllamaHub");
            Assert("升级脚本：等待指定 PID", script.Contains("PID eq 1234"));
            Assert("升级脚本：执行 move /Y", script.Contains("move /Y"));
            Assert("升级脚本：重启服务 net start", script.Contains("net start NewLifeOllamaHub"));

            var dir = Path.Combine(Path.GetTempPath(), "ollamahub_upg_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var cur = Path.Combine(dir, "cur.exe");
                var dl = Path.Combine(dir, "dl.exe");
                File.WriteAllText(cur, "old");
                File.WriteAllText(dl, "new");
                UpgradeCommand.PerformReplace(cur, dl);
                Assert("升级：PerformReplace 替换文件内容", File.Exists(cur) && File.ReadAllText(cur) == "new" && !File.Exists(dl));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>
        /// 2026-12-21 代码审查修复项的回归断言：HTTP 透传路径、日志脱敏、工具 schema null 保留等。
        /// 这些原本是 self-test 的盲区（此前只测纯函数、不覆盖 HTTP 层决策逻辑）。
        /// </summary>
        private static void CheckReviewFixes()
        {
            // B-1：generate 透传必须命中 /api/generate，绝不能误用 /api/chat
            var pGen = OllamaHttpServer.OllamaPassthroughPath(OllamaHttpServer.OllamaPassthrough.Generate);
            Assert("透传路径：generate → /api/generate（B-1）", pGen == "/api/generate");
            Assert("透传路径：generate 不是 /api/chat（B-1）", pGen != "/api/chat");
            Assert("透传路径：chat → /api/chat", OllamaHttpServer.OllamaPassthroughPath(OllamaHttpServer.OllamaPassthrough.Chat) == "/api/chat");
            Assert("透传路径：openai chat → /v1/chat/completions",
                OllamaHttpServer.OllamaPassthroughPath(OllamaHttpServer.OllamaPassthrough.OpenAiChat) == "/v1/chat/completions");
            Assert("透传路径：messages → /v1/messages",
                OllamaHttpServer.OllamaPassthroughPath(OllamaHttpServer.OllamaPassthrough.Messages) == "/v1/messages");

            // B-2：URL 日志脱敏——常见敏感查询参数不得原样出现在日志
            Assert("脱敏：key 参数被打码（B-2）",
                UpstreamClient.SanitizeUrl("https://x/v1/chat?key=sk-abc123&foo=1") == "https://x/v1/chat?key=***&foo=1");
            Assert("脱敏：api_key/access_token 被打码（B-2）",
                UpstreamClient.SanitizeUrl("https://x/v1?api_key=AAA&access_token=BBB&n=2") == "https://x/v1?api_key=***&access_token=***&n=2");
            Assert("脱敏：无查询串的 URL 原样返回",
                UpstreamClient.SanitizeUrl("https://x/v1/chat") == "https://x/v1/chat");
            Assert("脱敏：非敏感参数保持原值",
                !UpstreamClient.SanitizeUrl("https://x/v1?key=s&alt=sse").Contains("s&alt"));

            // B-2：Gemini 请求 URL 不再携带 API Key（改由 header 传递）
            var gemini = UpstreamAdapterFactory.Get("gemini");
            var gurl = gemini.GetRequestUrl(
                new ProviderOptions { BaseUrl = "https://generativelanguage.googleapis.com/v1beta", ApiKey = "SECRET_KEY_XYZ" },
                new ModelOptions { Id = "gemini-test", UpstreamModel = "gemini-4-neon" });
            Assert("Gemini URL 不含密钥（B-2）", !gurl.Contains("SECRET_KEY_XYZ"));
            Assert("Gemini URL 不含 key= 查询参数（B-2）", !gurl.Contains("key="));

            // B-7：工具 schema 清洗保留 null 语义（不再把 null 改成空串）
            var nullSchema = new Dictionary<String, Object?>
            {
                ["type"] = "object",
                ["nullableField"] = null,
                ["$schema"] = "http://json-schema.org/draft-07/schema#", // 应被剥离
            };
            var cleanedNull = ToolSchemaSanitizer.Sanitize(nullSchema) as Dictionary<String, Object>;
            Assert("schema 清洗：剥离 $schema", cleanedNull != null && !cleanedNull.ContainsKey("$schema"));
            Assert("schema 清洗：保留 null 字段（B-7）", cleanedNull != null && cleanedNull.ContainsKey("nullableField") && cleanedNull["nullableField"] == null);
        }

        private static void Assert(String name, Boolean ok)        {
            if (ok)
            {
                _pass++;
                XTrace.WriteLine("  [PASS] {0}", name);
            }
            else
            {
                _fail++;
                XTrace.WriteLine("  [FAIL] {0}", name);
            }
        }

        private static void Fail(String name, String reason)
        {
            _fail++;
            XTrace.WriteLine("  [FAIL] {0}：{1}", name, reason);
        }
    }
}
