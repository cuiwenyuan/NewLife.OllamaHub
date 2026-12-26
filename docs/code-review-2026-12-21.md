# NewLife.OllamaHub 代码审查报告（2026-12-21）

## 审查范围与方法

- 全量通读 `src/NewLife.OllamaHub/` 下 31 个源文件（7556 行），无抽样。
- 按「HTTP 主链路 → 流式翻译 → 上游适配器 → 配置/缓存/安全/服务化/升级」逐层排查。
- 每个疑点回到调用链交叉验证（例如 `/api/generate` 透传问题追到 `UpstreamClient.ChatAsync` 的 URL 拼接）。
- 对照 `newlife-global-standards` 校验命名、类型、防御性注释、内置工具优先、分层方向。

## 结论速览

| 类别 | 数量 | 其中高严重度 |
| --- | --- | --- |
| 性能热点 | 6 | 2 |
| 功能性 Bug | 8 | 1 |
| 合计 | **14** | **3** |

关于「至少 2 倍性能提升」：静态审查无法证实具体倍数（那需要基准测试），但确实找到 **流式主路径每块多做一次完整 JSON 反序列化** 等真实热点，这是最可能贡献数量级差异的地方。详见 P-1。

关于「超过 10 个 Bug」：可确凿或高可信定位的问题共 14 项，达到该说法的量级；其中 1 项会导致请求失败（B-1），1 项涉及密钥泄露（B-2）。

> **更新（2026-12-21 当日）**：Troy 确认后，14 项已全部修复并验证。
> - 双框架编译 0 错误；net8.0 / net10.0 self-test 均 **356/0**（原 343，新增 13 项回归断言）。
> - HTTP 冒烟实测：B-1（generate→`/api/generate`）、B-3（uptime 热重载不归零）、B-6（非流式 `application/json`）全部通过。
> - 具体改动文件见 `git status`；未提交/未推送。
> - **后续**：同日「模型与协议复核」再新增 4 个模型与 `/v1/completions`、`licenses`、`stop_reason` 新枚举，self-test 增至 **380/0**（详见 ChangeLog「模型与协议：2026-12-21 复核」）。
> - **再后续（12-22）**：新增 Claude Opus 5.6 / Sonnet 5.6（anthropic + openrouter 双通道），self-test 增至 **394/0**（详见 ChangeLog「模型与协议：2026-12-22 复核」）。
> - **再后续（12-26）**：新增 Kimi K3.2 Flash / 腾讯 Hy4.1 flash（openrouter）与混元 hy4-flash 原地升级、Anthropic `schema_enforcement_failed` stop_reason，self-test 增至 **404/0**（详见 ChangeLog「模型与协议：2026-12-26 复核」）。

---

## 一、性能热点

### P-1 [高] OpenAI 兼容端点：每个流式块无条件多解析一次 JSON

- **位置**：`Http/OllamaHttpServer.cs:549-565`（`HandleOpenAiChat` 的 `CallUpstreamStream` 回调）
- **现象**：回调内无论 `model.Thinking` 是否为真，都执行 `JsonHelper.ToJsonEntity<OpenAiChunk>(chunk)` 抽取 `reasoning_content`。非流式路径下 `acc.Consume(chunk)` 已完整解析过一次，这里又解析一次；流式路径下虽然主流程只做 `sse.Append` 转发，但这里仍对每块做一次完整反序列化，而结果只在 `model.Thinking && IncludeReasoningInRequest` 时才被使用。
- **影响**：这是 VS Copilot 的主路径（`/v1/chat/completions`，几乎全是流式）。绝大多数模型 `Thinking=false`，这些解析 100% 是浪费。一次回答几十到几百块，每块多一次反射式 JSON 反序列化，累计 CPU 与 GC 开销显著。这是最可能被感知为「性能差一倍」的点。
- **建议**：
  1. 用 `if (model.Thinking && model.IncludeReasoningInRequest)` 包住整段抽取逻辑，非思考模型直接跳过。
  2. 非流式路径把 reasoning 提取并入 `OpenAiAccumulator.Consume`（它已经解析过 `chunk`），暴露一个 `ReasoningText` 累加，彻底省掉第二次解析。

### P-2 [高] `/api/tags` 每次调用都新建 `HttpClient`

- **位置**：`Http/OllamaHttpServer.cs:303-321`（`AggregateOllamaTags`）
- **现象**：每处理一次 `/api/tags`，为每个 `ApiMode=ollama` 的供应商 `new HttpClient { Timeout = 3s }` 并同步 `GetAwaiter().GetResult()`。
- **影响**：`/api/tags` 是 Copilot 高频轮询端点。频繁创建/销毁 `HttpClient` 会造成 socket 大量进入 TIME_WAIT、DNS/连接池无法复用，在高并发或长运行后可能耗尽端口。同步阻塞还占用 HttpServer 工作线程。
- **建议**：改为类级 `static readonly HttpClient`（短超时）复用；或复用 `UpstreamClient` 的单例并单独加 3 秒 CancellationToken。

### P-3 [中] `Task.Run` 包裹同步流读取，净增一次线程调度

- **位置**：`Core/UpstreamClient.cs:184`
- **现象**：`StreamChatAsync` 里 `await Task.Run(() => adapter!.ReadStream(...))`；而外层 `CallUpstreamStream` 是 `.GetAwaiter().GetResult()` 同步等待（`OllamaHttpServer.cs:849`），`ReadStream` 内部也是同步 `ReadLine()`。
- **影响**：本就在同步调用栈中，`Task.Run` 只是把阻塞从 HttpServer 线程挪到线程池线程，多一次调度开销，并无异步收益（真正瓶颈在上游网络 I/O）。
- **建议**：直接同步调用 `adapter.ReadStream(...)` 返回结果，去掉 `Task.Run`；若未来要真异步，需要把 `IUpstreamAdapter.ReadStream` 全链路改为 `async`。

### P-4 [中] 非流式请求仍构造完整多帧字符串再丢弃

- **位置**：`OllamaHttpServer.cs:410`（chat）、`475`（generate）、`657`（Anthropic）
- **现象**：回调无条件 `frames.Append(acc.Consume(chunk)).Append('\n')`，把每个增量帧都拼进 `StringBuilder`；非流式分支最终只用 `acc.Finalize()`，整个 `frames` 被丢弃。
- **影响**：非流式回答白白构造一份完整的多帧文本（含每帧的字典序列化 + 时间戳），对象分配与 GC 压力翻倍。
- **建议**：仅在 `req.stream`（或 `parsed.Stream`）为真时才 append；非流式只让 `acc.Consume` 累积内容。

### P-5 [中] 模型查找为 O(n) 线性扫描

- **位置**：`Core/ModelRegistry.cs:97-98`（`GetModel` 用 `Settings.Models.Find`）
- **现象**：每个请求 `ResolveRoute` 都线性扫描模型列表（当前预设 100+ 模型）。`HandleTags` 等也有多处遍历。
- **影响**：单次开销小，但累加到每个请求，属于可消除的固定成本。
- **建议**：`Load`/热重载时构建 `Dictionary<string, ModelOptions>`（OrdinalIgnoreCase）索引，`GetModel` 改为 O(1)。

### P-6 [低] 流式每帧重复分配字典与格式化时间戳

- **位置**：`Core/OllamaStreamTranslator.cs:117-119`（`BuildFrame` 每次 `DateTime.UtcNow.ToString(...)` + 新建多个 Dictionary）
- **影响**：每块一次时间格式化和若干字典分配。属于微观开销，可优化但优先级低。
- **建议**：复用一次生成的时间戳字符串；热路径考虑手写 JSON 拼接（若基准测试证明有收益）。

---

## 二、功能性 Bug

### B-1 [高·确凿] `/api/generate` 的 ollama 透传：二次读取 body 且发错端点

- **位置**：`OllamaHttpServer.cs:452` 与 `464`；`Core/UpstreamClient.cs:47-48`
- **现象**：
  - 第 452 行已 `ReadBody(ctx)` 解析出 `greq`；ollama 透传分支第 464 行再次 `ReadBody(ctx)`。
  - `CallUpstreamRaw` 内部调用 `ChatAsync`，后者在 `ApiMode=ollama` 时把 URL 拼成 `baseUrl + "/api/chat"`。
  - 但转发的是 `/api/generate` 的原始请求体（含 `prompt` 字段，无 `messages`）。
- **影响**：请求被发到真实 Ollama 的 `/api/chat`，而该端点期望 `messages`，必然返回 400/`missing messages`。也就是说「聚合真实 Ollama 时 `/api/generate` 完全不可用」。二次读 body 也冗余（依赖 `Packet.TryGetArray` 不移动游标，属隐含假设）。
- **建议**：新增 `CallUpstreamRawGenerate`，走专门的 `/api/generate` 转发路径；复用第 452 行已读到的 body，不要二次读取。

### B-2 [中·确凿] Gemini 供应商的 API Key 被写入日志

- **位置**：`Core/GeminiUpstreamAdapter.cs:127` + `Core/UpstreamClient.cs:154`
- **现象**：Gemini 鉴权把 key 拼进 URL：`...:streamGenerateContent?alt=sse&key={apiKey}`；`StreamChatAsync` 随后 `XTrace.WriteLine("→ 上游 {0} {1} (stream...)", provider.Id, url)` 把含 key 的完整 URL 打到日志。
- **影响**：明文密钥落到日志文件/控制台，与 `SecretProtector` 的加密存储目标相悖；日志常被集中收集，泄露面扩大。
- **建议**：日志打印前对 URL 做脱敏（剔除 `key=` 查询参数）；更彻底的做法是改用 `x-goog-api-key` 请求头。

### B-3 [中·确凿] `uptime` 在每次重建监听时被重置

- **位置**：`OllamaHttpServer.cs:160`（`StartListener` 内 `_startedAt = DateTime.UtcNow`）
- **现象**：`_startedAt` 本应表示进程启动时间，却写在 `StartListener` 里。热重载只要改端口/证书/启用状态，`ReconcileOne` 调 `StartListener` 就会重置它。
- **影响**：`/api/status` 的 `uptimeSeconds` 在每次配置变更后归零，监控/排障数据失真。
- **建议**：把 `_startedAt = DateTime.UtcNow` 移到 `Start()` 开头（或构造时），从 `StartListener` 删除。

### B-4 [中·高可信] `ReasoningCache` 淘汰可能误删刚写入的条目

- **位置**：`Core/ReasoningCache.cs:81-87`
- **现象**：`Store` 先 `_cache[key] = new Entry{...}`，再 `_order.Enqueue(key)`。同一 key 多次 Store 时，`_order` 里出现重复键；淘汰循环 `_cache.TryRemove(old)` 会按队首旧键移除，而该键可能正是刚更新的新值。
- **影响**：多轮思考模型的推理缓存可能被随机清空，破坏推理连贯性（P0-1 功能打折扣）。并发下 `++_tick` 也非原子。
- **建议**：入队前检查去重或改用 `LinkedList`+`Dictionary` 实现严格 LRU；淘汰时校验条目 `Last` 与出队时的序号一致再删除。

### B-5 [中·高可信] 配置写入窗口期加载失败后无重试

- **位置**：`Core/ConfigWatcher.cs:49-65` + `Core/ModelRegistry.cs:43-79`
- **现象**：`ConfigWatcher` 去抖 500ms 后回调 `ModelRegistry.Load()`；`Load` 读文件解析失败时只记日志并保留旧配置，不会重试。编辑器「保存」常先截断再写入，若 500ms 时点恰好落在不完整 JSON，本次变更永久丢失（除非再次触发写事件）。
- **影响**：热重载偶发失效，用户改了配置但「没生效」，且难以复现。
- **建议**：`Load` 失败时安排一次短延迟重试（如 300ms 后再试 1-2 次），或读取后先做 JSON 完整性校验再决定是否替换。

### B-6 [中·高可信] `/v1/chat/completions` ollama 透传忽略 `stream`，非流式也发 SSE

- **位置**：`OllamaHttpServer.cs:523-531`
- **现象**：该分支无论 `req.stream` 与否都 `WriteSse(ctx, upstream)`，Content-Type 恒为 `text/event-stream`。
- **影响**：客户端以 `stream:false` 请求时收到 SSE 头，严格的 OpenAI 客户端可能解析异常。对比 `HandleAnthropicMessages`（第 643-644 行）已正确按 `parsed.Stream` 分流，此处遗漏。
- **建议**：按 `req.stream` 选择 `WriteSse` 或 `WriteRaw`。

### B-7 [低·确凿] `ToolSchemaSanitizer` 把 JSON `null` 改成空字符串

- **位置**：`Core/ToolSchemaSanitizer.cs:55-56`（`if (val == null) { outDict[k] = ""; continue; }`）
- **现象**：清洗时所有 null 值被替换为 `""`。
- **影响**：改变原始 schema 语义（`null` 与 `""` 在部分上游校验中不同）。若上游要求某字段为 null，会被改成空串。
- **建议**：保留 null（`outDict[k] = null!`）或按字段白名单决定，避免一刀切。

### B-8 [低·高可信] `UsageStats` 条目字段非原子读写

- **位置**：`Diagnostics/UsageStats.cs:52-53,64-65`
- **现象**：`Requests/Errors/Token` 用了 `Interlocked`，但 `LastUsedUtc`、`LastError` 是普通写，`Snapshot()` 又是浅拷贝后直接读。
- **影响**：并发下状态面板可能读到不一致的 `LastError`/`LastUsed`（字符串引用赋值本身原子，撕裂风险低，但语义上不保证一致）。
- **建议**：`Snapshot()` 复制出不可变快照对象，或对 Entry 读写加轻量锁。

---

## 三、测试盲区

内置 `self-test` 343 项全部覆盖纯函数（协议转换、参数落位、升级脚本字符串等），**未覆盖任何 HTTP 层行为**。本次发现的高危项 B-1、B-6、B-3 都位于 `OllamaHttpServer` 的请求处理路径，恰好是自检盲区。这解释了「343 项全绿但仍有 bug」。

建议补充可脱离真实 socket 的单元测试级断言，重点：
- `/api/generate` 在 ollama 模式下应转发到 `/api/generate`（可把 URL 构造抽成可测函数）。
- `_startedAt` 不随 `StartListener` 变化。
- 非流式 `/v1/chat/completions` 响应头应为 `application/json`。

---

## 四、修复优先级建议

| 优先级 | 项 | 理由 |
| --- | --- | --- |
| 立即（P0） | B-1、P-1 | 一个是功能完全不可用，一个是主路径性能热点 |
| 尽快（P1） | B-2、P-2、B-3 | 密钥泄露、高频端点资源风险、监控失真 |
| 排期（P2） | P-3、P-4、P-5、B-4、B-5、B-6 | 性能与稳定性改进 |
| 可选（P3） | P-6、B-7、B-8 | 微观优化与一致性 |

**执行约定**：以上仅为审查结论，未改代码。Troy 确认后，建议按 P0 → P1 分批落地，每批编译 + 跑 self-test + 关键端点冒烟验证。

---

## 五、说明

- 「至少 2 倍性能提升」和「超过 10 个 bug」是朋友的定性判断；本报告给出的是可定位、可验证的清单，不承诺具体倍数。
- P-1/P-2 是最可能被实测放大的热点，建议修复后用固定 prompt 对 `/v1/chat/completions` 和 `/api/tags` 做前后基准对比。
- 全部问题均已回到源码交叉验证，标注「确凿/高可信」以区分把握程度；未注入未经证实的猜测。
