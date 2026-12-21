# 架构原理

## 为什么不需要 IDE 插件

Visual Studio 2026（18.6.0+）的 Copilot Chat 内置 **Ollama 提供程序（BYOM）**：在模型下拉 → 管理模型 → 提供程序选 Ollama，端点填 `http://localhost:11434`，IDE 就会把该端点当作本地 Ollama 拉取模型列表。

> **VS Code 用户请注意（1.127+）**：VS Code 的**内置 Ollama 提供程序已在 1.127 版本弃用**（[microsoft/vscode#299907](https://github.com/microsoft/vscode/issues/299907)）。不要再走「模型下拉 → Ollama 提供程序」这条原生 Ollama 路径，改为以下两种（OllamaHub 均已支持）：
> - **自定义端点（Chat Completions，推荐）**：在 VS Code「语言模型」编辑器 → 添加模型 → 选「自定义端点」，供应商类型选 **OpenAI 兼容**，端点填 `http://localhost:11434/v1/chat/completions`。OllamaHub 已实现 OpenAI 兼容面（`/v1/chat/completions` + `/v1/models`）。
> - **官方 Ollama 扩展**：从 VS Marketplace 安装 Ollama 官方扩展，指向本机 `http://localhost:11434`（Ollama 原生协议面）。
>
> 详见 [vs-setup.md](vs-setup.md) 的「VS Code（1.127+）接入」一节。

因此只要本机有一个“长得像 Ollama”的 HTTP 服务，Copilot 会自动把配置好的模型列出来，并在对话时把请求发过来。NewLife.OllamaHub 就是这个伪装服务。

> 已知边界：BYOM 只作用于 **Chat / Agent / Plan**，不覆盖行内代码补全（ghost text），补全仍走 GitHub 官方模型。

## 请求链路

```
Visual Studio / VS Code  Copilot Chat
        │  以为在和本地 Ollama 说话
        ▼
┌──────────────────────────────────────────────┐
│  NewLife.OllamaHub  (127.0.0.1:11434)         │
│  HttpServer (NewLife.Core)                    │
│   ① Ollama 兼容面                              │
│      GET  /            GET /api/version       │
│      GET  /api/tags    POST /api/show         │
│      GET  /api/ps      POST /api/chat         │
│      POST /api/generate  POST /api/embed      │
│                          ↕                    │
│   ② 协议转换 OpenAiAdapter                     │
│      Ollama NDJSON ⇄ OpenAI SSE               │
│      tools/tool_calls 映射                     │
│      reasoning_content ⇄ thinking             │
│      JSON Schema 清洗                          │
│      统一上游适配层 IUpstreamAdapter（按 apiMode 翻译） │
│                          ↕                    │
│   ③ UpstreamClient (BCL HttpClient)            │
│      openai | anthropic | gemini | ollama 透传  │
│                          ↕                    │
│   ④ 配置 & 密钥 (settings.json + 本地 AES 密文) │
│   ⑤ 宿主 NewLife.Agent → Windows 服务         │
└──────────────────────────────────────────────┘
        │
        ▼
  DeepSeek / 通义 / Kimi / GLM / 硅基流动 / 火山方舟 / 混元 / ModelScope / OpenRouter / Anthropic Claude / Google Gemini
```

## 技术栈（纯 NewLife 生态）

| 用途 | 选型 |
|---|---|
| HTTP 服务端 | `NewLife.Core.HttpServer` |
| 服务化 | `NewLife.Agent.ServiceBase` |
| JSON | `NewLife.Serialization.JsonHelper` |
| 日志 | `XTrace`（自动落 `Log/`） |
| 配置 | `settings.json` + `JsonHelper` |
| 调用上游 | BCL `System.Net.Http.HttpClient`（框架自带，非第三方 NuGet） |

## 关键端点

| 端点 | 作用 | 是否必须 |
|---|---|---|
| `GET /api/tags` | 列出模型（Copilot 据此显示可选模型） | ✅ |
| `POST /api/show` | 返回模型能力（`capabilities` 必须含 `tools`；v0.40.21 起同时输出 `licenses` 数组，`license` 保留兼容） | ✅ |
| `POST /api/chat` | 对话补全（支持流式 NDJSON） | ✅ |
| `POST /api/generate` | 文本生成（可选，便于 CLI/自测） | ◻️ |
| `GET /v1/models` + `POST /v1/chat/completions` | OpenAI 兼容面（VS Copilot "Ollama" BYO 实际走这套） | ✅ |
| `POST /v1/completions` | OpenAI 旧式文本补全兼容面（2026-12-21 新增，对齐 Ollama v0.40.20 新增端点） | ◻️ |
| `POST /v1/messages` | Anthropic Messages 兼容面（2026-12-09 新增，对齐 Ollama 官方新端点，供 Claude Code 等接入；stop_reason 支持可空与 pause_turn/refusal/model_context_window_exceeded） | ◻️ |
| `POST /api/embed` | 向量化（可选） | ◻️ |
| 其余 `/api/pull` 等 | 返回桩响应 | ◻️ |
