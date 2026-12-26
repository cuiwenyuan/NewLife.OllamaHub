# 供应商预设

以下 `baseUrl` 均为 OpenAI 兼容接口的“基址”（程序会自动拼接 `/chat/completions`）。`apiMode` 均为 `openai`。

> **收录口径（2026-12-26 复核）**：只写入**已有线上端点、可直接调用**的模型。尚未公开开放 API、需审批/白名单、仅邀请制灰度
> （Kimi K3.2 Flash 官方平台暂未开放、Gemini Helium for cyber（12-23，Fairwind 白名单）、GPT-6.2 Cyber（Daybreak Red 审批）、GPT-Ada（邀请制）、GLM-5.5、Kimi K4、Hy5、Gemini 4 Krypton、DeepSeek V5）、或非对话端点（豆包 Seedance 2.5 / 2.6 视频生成、Gemini Nano Banana 3 图像生成、Lyria 4 音乐生成、Gemini Decision 2 Decisions API）
> 的模型一律不写入，避免用户调用即 404。Claude Mythos 5.2 与 Fable 5.2 为同一模型（Cyber Verification Program 验证组织变体），不另行收录。
> 12-26 新增：`moonshotai/kimi-k3.2-flash`（OpenRouter 12-25 上架；官方 Kimi API 尚未公开开放）、`tencent/hy4.1-flash`（OpenRouter 12-24）；腾讯混元 `hy4-flash` 原地升级为 Hy4.1 flash（模型 Id 不变，显示名更新）。
> 12-22 新增：`claude-opus-5-6`、`claude-sonnet-5-6`（anthropic）与 `anthropic/claude-opus-5.6`、`anthropic/claude-sonnet-5.6`（openrouter）。
> 12-21 新增：`openai/gpt-6.3-astra`、`google/gemini-helium`、`gemini-helium`、`doubao-seed-2-2-turbo-261215`。

| id | 名称 | baseUrl | 备注 |
|---|---|---|---|
| `deepseek` | DeepSeek | `https://api.deepseek.com/v1` | 当前两个规范名：`deepseek-flash`（= 12-14 起指向 V4.1-Flash-1214，原生多模态 + 可切换思考，1M 上下文 / 384K 输出）与旗舰 `deepseek-v4-pro`（V4-Pro-0813，纯文本深度推理，1M / 384K）；旧 `deepseek-chat` / `deepseek-reasoner` 已于 2026-07-24 停用。**2026-11-13 官方新开放的是工具能力**（web search / read_url / 文件输入 / OCR / ASR / TTS），模型名与端点未变。**12-14 更新**：`deepseek-flash` 升级 V4.1-Flash-1214（模型名 / 调用方式 / 价格不变，新增并行工具调用与 Computer Use），`deepseek-v4-pro` 无变化；兼容 OpenAI 与 Anthropic 格式 |
| `qwen` | 阿里通义千问 | `https://dashscope.aliyuncs.com/compatible-mode/v1` | 兼容模式地址；`qwen4-max`（Qwen4 系列首款正式版，2026-11-16 上线，总参 2.4T / 激活 71B，1M 上下文，文本+图像+视频输入，默认开思考 `reasoning_effort` low/high/xhigh，输出上限非思考 131072 / 思考 262144）；**12-09 新增 `qwen4-35b-a3b`**（Qwen4 开源版，12-04 百炼 API 上线，35B 总参 / 3B 激活，1M，文本+图像+视频，思考常开）；另有 `qwen3.8-max` / `qwen3.8-flash` / `qwen3.8-27b` / `qwen3.7-plus` / `qwen3.7-flash`。预览版 `qwen4-max-preview` 仅 Token Plan 且 2026-11-25 下线，不写入 |
| `kimi` | Moonshot Kimi | `https://api.moonshot.cn/v1` | 当前模型 `kimi-k3.1-pro` / `kimi-k3.1-pro-highspeed`（K3 后训练强化版，2.8T/104B，1M，原生视觉，思考常开）/ `kimi-k3` / `kimi-k2.7-code` / `kimi-k2.6`；K4 尚未发布。**Kimi K3.2 Flash**（12-22 发布，1M 上下文、原生图+视频输入、thinking 常开五档 `reasoning_effort` 默认 max、输入 $0.30/输出 $1.20、缓存输入 $0.006，默认 `max_completion_tokens` 131,072；`temperature`/`top_p`/`n`/惩罚项固定不可传）在 Kimi 开放平台仍标注「暂未上线 API，请联系销售」→ **官方预设暂不写入**，先经 OpenRouter 通道提供（`moonshotai/kimi-k3.2-flash`）；官方开放后补入本预设与 `siliconflow`。**K2 系列**：2026-10-31 起对新账号关闭，官方已确认 **2026-12-31 整体下线**，仅老账号可用；下线后预设应删除这两个 Id |
| `glm` | 智谱 GLM (BigModel) | `https://open.bigmodel.cn/api/paas/v4` | **已补入 `glm-5.4`**（**2026-12-02 API 正式上线**：首个 Loop Transformer 架构，750B 基座达 2~3T 级水平，原生视觉——文本/图像/视频/文件输入，泛 Coding 含 Code to Video/3D/Image；1M 上下文 / 最大输出 128K，非高峰约 200 tok/s，价格与上代持平；支持 OpenAI Chat Completion / Response 与 Anthropic Message 协议；标准端点默认保留式思考 `thinking.clear_thinking=false`）。其余 `glm-5.3` / `glm-5.3-flash` / `glm-5.3-flashx`（约 200 tok/s 极速版）/ `glm-5.2` / `glm-5.1` / `glm-4.7` / `glm-4.7-flashx`。GLM-5.5（约 3T）尚未发布 |
| `zhipu` | 智谱 GLM (Z.ai) | `https://api.z.ai/v1` | **GLM 双通道镜像**：与 `glm` 同模型集，仅基址不同。两供应商可**同时启用**——`zhipu` 模型 Id 已命名空间化为 `zhipu-glm-5.3` 等（避免与 `glm` 的 `glm-5.3` 在 `/api/tags` 撞车），但通过 `upstreamModel: glm-5.3` 字段仍向上游发送真实模型名。当前模型：**`zhipu-glm-5.4`**（12-02 开放，上游真名 `glm-5.4`，1M / 128K，视觉+思考）/ `zhipu-glm-5.3` / `zhipu-glm-5.3-flash` / `zhipu-glm-5.3-flashx` / `zhipu-glm-5.2` / `zhipu-glm-5.1` / `zhipu-glm-4.7` / `zhipu-glm-4.7-flashx`（上游真名各对应 `glm-*`） |
| `siliconflow` | 硅基流动 | `https://api.siliconflow.cn/v1` | 模型 Id 形如 `deepseek-ai/DeepSeek-V4-Flash-0731`；托管开源模型，平台固定 ID；当前 DeepSeek V4 系列（`DeepSeek-V4-Flash-0731` / `-Vision-Exp` / `-Pro-0813`）、智谱 `zhipuai/GLM-5.3`(+Flash)、`Qwen/Qwen3.8-2.4T-A95B`、**`moonshotai/Kimi-K3.1-Pro`（2026-11-05 起开放权重 Day-0 访问）** 与 `moonshotai/Kimi-K3`；平台 2026-11-16 下线了 Qwen3-Coder-30B / GLM-4.5V 等旧模型（本表未涉及）。**注意：硅基流动模型 Id 的 owner 大小写在第三方源间有分歧，若 404 请以 `GET /v1/models` 实际返回为准** |
| `volcengine` | 火山方舟 | `https://ark.cn-beijing.volces.com/api/v3` | **12-15 新增 `doubao-seed-2-2-turbo-261215`**（1M 上下文 / 256K 输出，文本+图像+视频+音频输入，思考强度引入新默认档位）；豆包对话线 `doubao-seed-2-1-pro-260915` / `doubao-seed-2-1-lite-260915`（1024K / 256K，多模态 + 深度思考）/ `doubao-seed-2-1-pro-260628` / `doubao-seed-2-1-turbo-260628`（256K / 256K）/ `doubao-seed-2-0-code` / `doubao-seed-evolving`（统一 ID，1024K / 256K，2026-11-05 滚动升级强化 Agent 与抗幻觉）；**新增第三方托管 `kimi-k3-1-pro-261024`**（2026-10-24 上架）。同批 `doubao-seedance-2-6-261215`（及 11-15 的 `doubao-seedance-2-5-flash-261115`）是**视频生成**模型，不走 chat 端点，不写入 |
| `hunyuan` | 腾讯混元 (TokenHub) | `https://tokenhub.tencentmaas.com/v1` | **12-24 `hy4-flash` 原地升级为 Hy4.1 flash**（220B 总参 / 12B 激活，1M 上下文 / 最大输入 960K / 最大输出 64K，文本+图像，价格不变：输入 ¥0.5 / 输出 ¥2 / 缓存命中 ¥0.02；TokenHub 模型名 Hy4.1 flash 但**调用参数仍为 `hy4-flash`**，本预设 Id 不变、显示名更新为 `Hunyuan Hy4.1 Flash`）；`hy4`（正式版，2026-11-04，770B，1M / 64K，首次支持图像理解与电脑操作）+ `hy3`（256K / 64K，推理型）。`hy4-preview` 平台计划 2026-12-07 下线；Hy5 官方口径「今年底明年初」 |
| `modelscope` | ModelScope | `https://api-inference.modelscope.cn/v1` | 托管开源模型，平台固定 ID；当前 `Qwen/Qwen3.8-27B` / `Qwen/Qwen3.8-Flash-Next`、DeepSeek `DeepSeek-V4-Flash-0731` / `DeepSeek-V4.1-Flash-1017`、`ZhipuAI/GLM-5.3`；旧 V3/V3.1 已退役。`moonshotai/Kimi-K3.1-Pro` 在魔搭目前只有权重模型页，推理 API 需 `:DashScope` 后缀，暂不写入 |
| `openrouter` | OpenRouter | `https://openrouter.ai/api/v1` | 聚合器；**12-26 新增 `moonshotai/kimi-k3.2-flash`（12-25 上架，1M 上下文 / 文本+图像+视频 / 思考常开，默认输出 131,072）与 `tencent/hy4.1-flash`（12-24，1M / 64K / 文本+图像）**；**12-22 新增 `anthropic/claude-opus-5.6` 与 `anthropic/claude-sonnet-5.6`（12-21 发布，已核对上架规格 1M / 128K）**；**12-21 新增 `openai/gpt-6.3-astra`（12-11，1.05M 上下文 / 128K 输出，$8/$40，推理强度 low/medium/high/xhigh/max，支持 Chat Completions 与 Responses，原生音视频输入）与 `google/gemini-helium`（12-18/19）**；此前新增 `openai/gpt-6.2-astra` / `openai/gpt-6.2-sol`（2026-11-17，均 1.05M 上下文 / 128K 输出）、`google/gemini-4-neon`、`tencent/hy4-flash`；另含 `openai/gpt-6-astra` / `openai/gpt-5.6` / `anthropic/claude-fable-5.2` / `anthropic/claude-opus-5.5` / `anthropic/claude-opus-5` / `google/gemini-4-hydrogen` / `google/gemini-4-carbon` / `google/gemini-3.8-flash` / `tencent/hy4` |

下列两家走原生协议（非 OpenAI 兼容），通过 `apiMode` 区分：

| id | 名称 | apiMode | baseUrl | 备注 |
|---|---|---|---|---|
| `anthropic` | Anthropic Claude | `anthropic` | `https://api.anthropic.com` | Messages API `/v1/messages`，鉴权头 `x-api-key` + `anthropic-version`；**12-21 发布 `claude-opus-5-6`（Opus 5.6，$4/$20）与 `claude-sonnet-5-6`（Sonnet 5.6，$2/$10），均已写入**：1M 上下文 / 128K 输出，定价与上代持平，thinking 自适应始终开启（默认 medium），知识截止 2026-10，官方承诺 2027-12-21 前不退役，Sonnet 5.6 为免费版默认模型；两模型默认要求 30 天数据留存（ZDR 资格组织除外）并加强安全限制（预训练/分词器/模型架构类请求默认拦截）。另含 `claude-fable-5-2`（2026-11-09，$8/$40，当前能力最强）/ `claude-fable-5-1` / `claude-opus-5-5`（9-22）/ `claude-opus-5` / `claude-sonnet-5-5`（9-28）/ `claude-sonnet-5` / `claude-haiku-5-5`（10-07）/ `claude-haiku-4-5`。**Claude Mythos 5.2** 与 Fable 5.2 为同一模型（面向通过 Cyber Verification Program 安全验证组织的变体，$8/$40，1M / 128K），不另收录 |
| `gemini` | Google Gemini | `gemini` | `https://generativelanguage.googleapis.com/v1beta` | `streamGenerateContent?alt=sse`，Key 走请求头；**12-18/19 新增 `gemini-helium`**（Hydrogen 的直接继任者，名称去掉 "4"：1M 统一上下文 / 默认输出 65,536，长解码可到 1M，$1.50/$7.50，thinking 五档 minimal/low/medium/high(默认)/xhigh，输入支持文本/图像/音频/视频/Office 文档，无显式缓存）；当前 **Gemini 4 家族**：**`gemini-4-neon`（2026-11-18 GA，1M 统一上下文，thinking_level 四档 low/medium/high(默认)/xhigh，输出上限 65,536，$3/$15，无免费额度）** / `gemini-4-hydrogen`（11-12，取代 3.8 Flash，$1.50/$7.50，有免费额度）/ `gemini-4-carbon`（11-10，最强长程推理，非流式输出上限 32,768）/ `gemini-4-argon`（App 侧已被 Neon 取代）。**生命周期**：Argon 官方已标记弃用，**2026-12-15 起 Gemini Developer API 请求自动路由至 Carbon**（按 Carbon $4/$20 计费；本库预设暂保留 Argon，届时上游会自动切换）；另有 12-01 起 `gemini-2.5-pro/flash` 自动路由到 Flash 系（本库未收录，不受影响）。另保留 `gemini-3.8-flash` / `gemini-3.1-pro-preview`。**定价提醒**：Carbon / Argon 已于 **2026-12-01 起正式涨价至 $4/$20**（首发价 $2/$10 已结束）；Neon 与 Hydrogen 价格不变；**2027-01-12 起 Gemini 4 缓存写入收 1.25× 基础输入价**（可用 `cache_control.mode=off` 关闭，本库不处理缓存，不受影响） |

完整可复制的样例见仓库 `examples/settings.*.json`（含 `settings.anthropic.json`、`settings.gemini.json`、`settings.vision.json`、`settings.newmodels.json`、`settings.qwen-kimi-glm.json`）与根目录 `settings.sample.json`。

## 入站协议兼容（2026-12-26 更新）

本库同时提供四套客户端协议端点（三个监听均生效）：

| 客户端协议 | 端点 | 说明 |
|---|---|---|
| Ollama 原生 | `/api/tags` / `/api/chat` / `/api/generate` / `/api/show` | 流式每帧为增量 delta，末帧 `done:true` 仅结束信号（与真实 Ollama 一致）。**`/api/show`（v0.40.21）**：新增 `licenses` 字符串数组（多许可模型可返回多项），旧的 `license` 字段已被官方标为 deprecated、本库保留兼容同时输出两者 |
| OpenAI 兼容（Chat） | `GET /v1/models` / `POST /v1/chat/completions` | VS / GitHub Copilot 的 "Ollama" BYO 实际走这套；流式直接中继上游 SSE |
| OpenAI 兼容（Completions） | `POST /v1/completions` | **2026-12-21 新增**，对齐 Ollama v0.40.20 新增的 OpenAI 兼容 completion 端点：旧式文本补全，`prompt`（字符串/数组取首项）转写为单轮聊天请求，响应为 `text_completion`（非流式单 JSON / 流式 SSE + `data: [DONE]`）；仅支持 `n=1`，`stop` / `suffix` / `logprobs` 等旧参数暂未实现。`apiMode=ollama` 的真实 Ollama 供应商原样透传至其 `/v1/completions`（需本机 Ollama ≥ v0.40.20） |
| Anthropic Messages | `POST /v1/messages` | **Ollama 官方 2026 年新增**，供 Claude Code 等 Anthropic 客户端接入；支持 system、多轮、base64 图片、工具调用/结果与 thinking 块，流式事件为 `message_start` / `content_block_*` / `message_delta` / `message_stop`；响应错误也按 Anthropic `type=error` 结构返回。`stop_reason` 已按官方新规范支持可空与 `pause_turn` / `refusal` / `model_context_window_exceeded` / `schema_enforcement_failed`（后者 12-21 起用于 Claude 5.5 之后模型的结构化输出/严格工具调用未匹配 schema；上游 `content_filter` 归一为 `refusal`）。Anthropic 12-22 新增的 Resumable Messages（beta，`resumption-2026-10-08` 头）与 Claude Tag API（企业）属 Anthropic 专有 beta/管理接口，本库不做翻译。上游协议仍由 `apiMode` 决定（openai / anthropic / gemini / responses / ollama），与入站协议解耦 |

> 注意：GLM-5.4 上游除 OpenAI Chat Completion 外还支持 Response 与 Anthropic Message 协议；本库默认走 OpenAI Compatible 路径（与既有 GLM 配置一致），无需改动 `apiMode`。
>
> 说明：真实 Ollama 自 v0.13.3 起还提供 OpenAI 兼容的 `/v1/responses`（12-24 的 v0.40.26 仅优化其长响应流式速度），另有 `/v1/embeddings`；本库当前不提供这两个入站端点，客户端如需 Responses API 请改用 `/v1/chat/completions` 或直连支持该协议的供应商。

> 想要“只跑 DeepSeek”等精简配置？复制 `examples/settings.deepseek.json` 即可。

## 用 `presets` 命令一键生成

不想手写？程序内置这 12 家预设，可用 `presets` 子命令直接生成配置脚手架：

```bat
NewLife.OllamaHub.exe presets            # 列出全部 12 家（id / 名称 / baseUrl）
NewLife.OllamaHub.exe presets deepseek  # 输出含 deepseek 供应商与已知模型的 settings.json（不含密钥）
NewLife.OllamaHub.exe presets deepseek qwen kimi  # 可一次叠多家
NewLife.OllamaHub.exe presets deepseek --write    # 直接写入程序目录 settings.json（已存在则拒绝，--force 强制覆盖）
```

生成后运行 `setkey <providerId> <APIKey>` 写入密钥即为可用配置。详见[配置参考](configuration.md#内置供应商预设presets-命令)。
