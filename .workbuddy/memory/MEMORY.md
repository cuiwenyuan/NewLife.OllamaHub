# NewLife.OllamaHub — 项目长期记忆

## 硬约束
- 仅 NewLife 生态 NuGet：`NewLife.Core` 12.1.2026.1201 + `NewLife.Agent` 10.19.2026.1201；无 ASP.NET Core / 第三方 NuGet；`ServiceBase` 服务名 `NewLife.OllamaHub`。
- 双目标 `net8.0;net10.0`（非自包含单文件，win-x64；产物 `NewLife.OllamaHub-net8.0.exe` / `-net10.0.exe`，装错框架起不来）；`dotnet run` 多目标必须带 `-f`。
- 日期版本 4 段 `1.3.2026.MMDD`，tag 同名 `v1.3.2026.MMDD`（CI 正则校验，`-p:Version` 只来自 tag）。最新已发 `v1.3.2026.1222`。

## 关键架构
- HttpServer 单发：一律缓冲后 `ctx.Response.Body = new ArrayPacket(bytes)`，勿手动分块。
- 流式桥接：上游一律 `forceStream:true`，`OllamaStreamTranslator` 输出增量 delta NDJSON；`done:true` 末帧仅结束信号；非流式 `Finalize()` 保留完整内容。
- 上游适配：`IUpstreamAdapter` / `UpstreamAdapterFactory`（openai/anthropic/gemini/google/responses，未知→openai）；Anthropic=`x-api-key`+`anthropic-version`；Gemini key 走 `x-goog-api-key` 头（12-21 从 URL query 迁移，日志 URL 用 `UpstreamClient.SanitizeUrl` 脱敏）；Responses `/v1/responses`；多模态 images → image_url / source.base64 / inline_data。
- `ToolSchemaSanitizer` 递归删 `$schema`/`definitions`/`$defs`/`title`/`examples`/`additionalProperties`/`x-*`，保留 null。
- 入站端点：Ollama `/api/tags` `/api/chat` `/api/generate` `/api/show`（12-21 起输出 `licenses` 数组 + 兼容 `license`）；必须保留 `GET /v1/models`、`POST /v1/chat/completions`；`POST /v1/messages`（12-09，AnthropicInboundAdapter；stop_reason 可空且支持 `pause_turn`/`refusal`/`model_context_window_exceeded`，`content_filter`→`refusal`）；`POST /v1/completions`（12-21，OpenAiCompletionAdapter，prompt→单轮 chat、`text_completion`，n=1，ollama 透传需上游 Ollama≥v0.40.20）。入站协议与出站 `apiMode` 解耦，ollama 模式用 `RelayAsync` 原样透传。
- 冒烟：11434 常被本机服务占用，用备用端口 11439 + 临时 settings.json 复制到 `bin/Release/net8.0/win-x64/`（mock 上游 :9099），用完删。
- `UpgradeCommand.PickAssetUrl` 按当前 TFM 挑资产（net10→`-net10.0.exe`，否则 `-net8.0.exe`），不得盲取首个；证书加载 `#if NET9_0_OR_GREATER` 用 `X509CertificateLoader.LoadPkcs12FromFile`。

## 配置 / 监听 / 预设
- `HubSettings` 三独立节点：`local`(默认 127.0.0.1:11434) / `lanHttp`(默认关，0.0.0.0:11436) / `lanHttps`(默认关，0.0.0.0:11435，PFX)；旧顶层字段已删。
- `SecretProtector`=BCL AES-256-CBC 机器绑定（非 DPAPI）；优先级 明文>env:NAME>dpapi:>明文。
- VS 局域网：启用 `lanHttps` + 证书被 VS 机器信任（`hub.cer` 导入「受信任的根证书颁发机构」），VS 填 `https://<IP>:11435`（不带 /v1）；`lanHttp` 仅备选；Hub 无鉴权，仅可信网络/VPN。
- 12 家预设（glm/zhipu 双通道）：deepseek/qwen/kimi/glm/zhipu/siliconflow/volcengine/hunyuan/modelscope/openrouter/anthropic/gemini。模型 Id 易漂移，新增/核对务必联网，无线上端点不写入；现行清单见当日 memory 日志。Kimi K2 系列 2026-12-31 下线后删 `kimi-k2.7-code`/`kimi-k2.6`。

## 构建 / 发布
- 构建 `dotnet build -c Release`；self-test `.exe self-test` 当前 **404/0**（双框架均 404/0，12-26）。
- 发版：`git tag v1.3.2026.MMDD && git push origin v1.3.2026.MMDD` → CI 双框架测试+publish 并建 Release。
- GitHub SNI 偶发阻断走 `api.github.com`；沙箱内取不到 PAT，push 失败需本机手动或 API 重建 commit（字节读 UTF-8 防 GBK、日期转 ISO8601 `+08:00`、嵌套 tree 用 base_tree、message 取 `git cat-file` 原字节）。
- 菜单命令 p/k/c 由 `HubAgentService` 嵌套子类 `BaseCommandHandler` 自动注册。不引入 NewLife.AI。
