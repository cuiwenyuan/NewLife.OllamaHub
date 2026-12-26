# ChangeLog

本文件记录所有发版（Git tag）的主要变化。**每个版本对应一个独立 tag**，单文件 exe 发布包见 [GitHub Releases](https://github.com/cuiwenyuan/NewLife.OllamaHub/releases)。

版本号规则：对齐 NewLife 全家桶主干库（`NewLife.Core` / `XCode` / `Redis` / `Remoting` / `Stardust`），
`AssemblyVersion = FileVersion = 主.次.年.月日`（如 `1.3.2026.1113`），tag 命名为 `v主.次.年.月日`；
`ProductVersion` 由 SDK 追加 `+<提交号>`，可直接从 exe 追溯源码版本。
只含日期不含时刻 → **同一天任意次构建版本号恒定（幂等），一天只有一个版本号**；年月日单调递增 → 升级比较天然正确。

---

## [Unreleased] - .NET 10 双目标 + 模型预设全量刷新（2026-11，待发版）

> 对应待打 tag；本版新增 **.NET 10 目标框架**（与 .NET 8 并列，发布两个单文件产物），并将 12 家供应商模型预设对齐到 2026-11 各家官方最新 Id 与端点（**含 2026-11-24 第二次全量复核**）。

### 模型预设：2026-11-24 全量复核（第二次刷新）

- **新增可调用模型（9 个）**：`qwen4-max`（阿里 Qwen4 系列首款正式版，11-16）、`gemini-4-neon`（Google，11-18）、`hy4-flash`（腾讯混元，11-16）、`openai/gpt-6.2-astra` 与 `openai/gpt-6.2-sol`（OpenAI 11-17，经 OpenRouter）、`google/gemini-4-neon` 与 `tencent/hy4-flash`（OpenRouter 通道）、`moonshotai/Kimi-K3.1-Pro`（硅基流动开放权重 Day-0）、`kimi-k3-1-pro-261024`（火山方舟托管）。
- **明确不写入**（避免调用即 404）：**GLM-5.4**（11-23 发布，官方明确「API 将在完成安全评估后开放」，截至 11-24 仅 Coding Plan 可用）、`qwen4-max-preview`（仅 Token Plan，11-25 24:00 下线）、`doubao-seedance-2-5-flash-261115`（视频生成，非 chat 端点）、Claude Opus 5.6 / Fable 5.5（仅泄露，无官方 model ID）、GLM-5.5 / Kimi K4 / Hy5（未发布）。
- **生命周期标注**：Kimi K2 系列（`kimi-k2.7-code` / `kimi-k2.6`）2026-10-31 起对新账号关闭、2026-12 底整体下线，仅老账号可用；混元 `hy4-preview` 平台计划 2026-12-07 下线；Gemini `gemini-4-argon` 在 App 侧已被 Neon 取代（API 仍可用）。
- **定价提醒（写进文档）**：Gemini 4 Carbon / Argon 首发价 $2/$10 仅到 2026-11-30，12-01 起涨至 $4/$20；Neon 与 Hydrogen 不涨价。Qwen4-Max 输出上限非思考 131,072 / 思考 262,144，预设取保守值。
- `self-test` 防漂移断言同步扩充 9 条（新增模型各一条），总数 306 → **324，双框架 324/0 全绿**。

### 模型预设：2026-12-01 复核（第三次）

- **结论：无新增可调用模型**。GLM-5.4 截至 12-01 API 仍未开放（官方口径「完成安全评估后开放」，第三方挂价非官方 API，不作写入依据）；OpenAI 11-24 新发为医疗垂直系列（不在本库预设范围）；其余新发均为 Fireworks 托管变体或库外厂商（StepFun / Upstage / 蚂蚁 Ling）。
- **注释与文档口径刷新**：`ProviderPresets` glm/zhipu 待办注释与 `docs/providers.md` 更新 GLM-5.4 已知规格（1M 上下文 / 最大输出 128K / 原生视觉 文本/图像/视频/文件 / 非高峰约 200 tok/s）与「API 开放后补入」预案（`glm-5.4` + `zhipu-glm-5.4`）。
- **定价提醒已生效**：Gemini 4 Carbon / Argon 自 **2026-12-01 起**正式涨价至 $4/$20（首发价 $2/$10 已结束），文档表述同步更新。
- 代码零改动（预设模型集不变），self-test 双框架 324/0 全绿。

### 模型与协议：2026-12-09 复核
- **GLM-5.4 API 已开放**（智谱官方公告 12-02）：双通道补入 `glm-5.4` 与 `zhipu-glm-5.4`（命名空间化，`upstreamModel: glm-5.4`），1M 上下文 / 128K 输出 / 原生视觉（文本·图像·视频·文件）/ 思考常开且默认保留思考。官方支持 OpenAI Chat Completion、Response 与 Anthropic Message 协议，价格与上代持平。
- **Qwen4-35B-A3B 上线**（阿里云百炼 12-04）：开源版 `qwen4-35b-a3b` 入 `qwen` 预设，35B 总参 / 3B 激活，1M 上下文，文本+图像+视频输入，思考常开，输出上限保守取 131072。
- **新增入站 Anthropic Messages 端点 `POST /v1/messages`**：对齐 Ollama 官方 2026 年新增兼容端点，Claude Code 等 Anthropic 客户端可直接接入。支持 system / 多轮 / base64 图片 / 工具调用与结果 / thinking 块；流式发 `message_start` → `content_block_*` → `message_delta` → `message_stop`，错误按 Anthropic `type=error` 结构返回。上游协议仍由 `apiMode` 决定，入站与出站解耦。
- **生命周期标注**：Gemini `gemini-4-argon` 官方弃用，12-15 起 Gemini Developer API 自动路由至 Carbon（$4/$20）；未写入的传闻模型：Claude Opus 5.6 / Sonnet 5.6、Gemini 4 Krypton、GPT-6.3、DeepSeek V5、GLM-5.5、Grok 4.8、Gemini Nano Banana 3（图像生成）。
- 防漂移断言新增 3 条、入站协议断言新增 16 条，self-test **324 → 343，双框架 343/0 全绿**；样例配置 `settings.sample.json` 24→27、`settings.newmodels.json` 56→59、`settings.qwen-kimi-glm.json` 16→18。

### 模型与协议：2026-12-21 复核

- **新增可调用模型（4 个）**：`openai/gpt-6.3-astra`（OpenAI 12-11，经 OpenRouter，1.05M 上下文 / 128K 输出，$8/$40，推理强度 low/medium/high/xhigh/max，支持 Chat Completions 与 Responses，原生音视频输入）、`gemini-helium` 与 `google/gemini-helium`（Google 12-18/19，Hydrogen 直接继任者，名称去掉 "4"，1M 统一上下文 / 默认输出 65,536，长解码可到 1M，$1.50/$7.50，thinking 五档 minimal/low/medium/high(默认)/xhigh，输入含文本/图像/音频/视频/Office 文档，无显式缓存）、`doubao-seed-2-2-turbo-261215`（火山方舟 12-15，1M 上下文 / 256K 输出，文本+图像+视频+音频输入）。
- **版本跟踪**：DeepSeek 12-14 起 `deepseek-flash` 指向 V4.1-Flash-1214（模型名 / 调用方式 / 价格不变，新增并行工具调用与 Computer Use），预设 Id 不变、显示名更新为 `DeepSeek Flash (V4.1-1214)`；Kimi K2 系列确认 **2026-12-31 整体下线**（届时删除预设中的 `kimi-k2.7-code` / `kimi-k2.6`）；Claude Opus/Sonnet 5.6、GLM-5.5、Kimi K4、Hy5、Gemini 4 Krypton、DeepSeek V5 均未发布；Claude Mythos 5.2 与 Fable 5.2 为同一模型（Cyber Verification Program 安全验证组织变体），不另行收录；Gemini 4 缓存写入自 2027-01-12 起收 1.25× 基础输入价（本库不处理缓存，不受影响）。
- **新增入站端点 `POST /v1/completions`**：对齐 Ollama v0.40.20 新增的 OpenAI 兼容 completion 端点。`prompt`（字符串，数组取首项）转写为单轮聊天请求，响应翻译为 `text_completion`（非流式单 JSON 含 usage / 流式 SSE + `data: [DONE]`），支持 `temperature` / `top_p` / `max_tokens`；`apiMode=ollama` 原样透传上游 `/v1/completions`（需本机 Ollama ≥ v0.40.20）。新增 `Core/OpenAiCompletionAdapter.cs`。
- **`/api/show` 补 `licenses` 字段**：Ollama v0.40.21 新增 `licenses` 数组并将 `license` 标为 deprecated；响应现同时输出两者以兼容新旧客户端。
- **Anthropic Messages `stop_reason` 对齐新枚举**：支持可空及 `pause_turn` / `refusal` / `model_context_window_exceeded`（上游 `content_filter` 归一为 `refusal`）。
- 防漂移断言新增 4 条（新模型各一）、协议/端点断言新增 16 条，self-test **356 → 380，双框架 380/0 全绿**；样例配置 `settings.sample.json` 27→31、`settings.newmodels.json` 59→63。

### 模型与协议：2026-12-22 复核

- **新增可调用模型（2 个，双通道同步）**：Claude **Opus 5.6**（`claude-opus-5-6`）与 **Sonnet 5.6**（`claude-sonnet-5-6`）于 12-21 正式发布并开放 API：1M 上下文 / 128K 输出，定价与上代持平（Opus $4/$20、Sonnet $2/$10），thinking 自适应始终开启（默认 medium），知识截止 2026-10，官方承诺 2027-12-21 前不退役，Sonnet 5.6 成为免费版默认模型；两模型默认要求 30 天数据留存（符合 ZDR 资格组织除外）并加强安全限制（预训练/分词器/模型架构类请求默认拦截）。`anthropic` 预设新增两者并保留 Fable 5.2 / Opus 5.5 等回退通道；`openrouter` 同步上架 `anthropic/claude-opus-5.6` 与 `anthropic/claude-sonnet-5.6`（已核对聚合器规格 1M / 128K）。
- **明确不写入**（避免调用即 404）：Kimi **K3.2 Flash**（12-22 发布，官方称「未来几周内上线 API」，待上线后补入 `kimi` 与 `siliconflow`）、GPT-Ada（12-21，仅邀请制 preview）、GPT-6.2 Cyber（12-21，Daybreak Red 早期访问的垂直安全模型）、GLM-5.5 / Kimi K4 / Hy5 / Gemini 4 Krypton / DeepSeek V5（仍未发布）。
- **协议/接口**：本轮无入站协议变更。Ollama v0.40.24（12-17）改进 OpenAI 兼容 API 工具调用可靠性、支持 molmoweb2，v0.40.25（12-19）新增 `muse-glimmer-1.5` 与 MLX runner 改进，均属已支持协议下的行为/模型变化，本库无需适配；DeepSeek `deepseek-flash` 仍指向 V4.1-Flash-1214（12-21 已更新显示名）。
- 防漂移断言新增 4 条（OpenRouter 与 anthropic 各 2）、模型归属断言随新增模型 +4、复核断言新增 6 条，self-test **380 → 394，双框架 394/0 全绿**；样例配置 `settings.sample.json` 31→35、`settings.newmodels.json` 63→67、`settings.anthropic.json` 8→10。

### 模型与协议：2026-12-26 复核

- **新增可调用模型**：**Kimi K3.2 Flash**（`moonshotai/kimi-k3.2-flash`，12-22 发布、12-25 OpenRouter 上架，已写入 `openrouter`）：月之暗面首款 Flash，1M 上下文、原生文本+图像+视频输入、thinking 常开（`reasoning_effort` 五档 low/medium/high/xhigh/max，默认 max）、输入 $0.30/输出 $1.20、默认 `max_completion_tokens` 131,072；`temperature`/`top_p`/`n`/惩罚项固定不可传，预设已配 `dropParams: ["temperature","top_p"]` 防 400。Kimi 开放平台仍标注「暂未上线 API，请联系销售」→ `kimi` / `siliconflow` 官方预设暂不写入，待公开开放后补入。**腾讯 Hy4.1 flash**（12-24 发布并开源，220B 总参 / 12B 激活）：轻量线原地升级，TokenHub 模型名 Hy4.1 flash 但**调用参数仍为 `hy4-flash`**（预设 Id 不变、显示名更新为 `Hunyuan Hy4.1 Flash`；1M 上下文 / 最大输入 960K / 最大输出 64K，价格不变）；OpenRouter 另提供独立 Id `tencent/hy4.1-flash`，已写入 `openrouter`。
- **明确不写入**（避免调用即 404）：Gemini Helium for cyber（`gemini-helium-cyber-permissive`，12-23 GA 但仅 Fairwind 白名单）、GPT-6.2 Cyber（Daybreak Red 审批；OpenRouter 目录虽列出但无可用端点）、GPT-Ada（邀请制预览）、GLM-5.5 / Kimi K4 / Hy5 / Gemini 4 Krypton / DeepSeek V5（仍未发布）；GLM-5.4 于 12-23 开放权重、Hy4.1 flash 12-23/24 开源权重，均为既有模型无 API 变化。
- **协议/接口更新**：Anthropic 12-21 起对 Claude 5.5 之后模型新增 `stop_reason: schema_enforcement_failed`（结构化输出/严格工具调用未匹配 schema），入站 `/v1/messages` 已补充同名直通映射；Anthropic 12-22 新增 Resumable Messages（beta `resumption-2026-10-08` 头）与 Claude Tag API（企业），属 Anthropic 专有 beta/管理接口，本库不翻译。Ollama v0.40.26（12-24）仅改进工具调用可靠性、OpenAI 兼容 Responses API 长响应流式与放宽空参数工具调用报错，并新增实验性 `ollama run -x` 本地代理，无新增/变更的协议字段，本库无需改动（本库亦不提供 `/v1/responses` 入站，见 `docs/providers.md`）。OpenAI / Gemini 本轮无影响本库的 API 变更。
- 防漂移断言新增 2 条、模型归属断言随新增模型 +2、复核断言新增 5 条、`schema_enforcement_failed` 断言 +1，self-test **394 → 404，双框架 404/0 全绿**；样例配置 `settings.sample.json` 35→37、`settings.newmodels.json` 67→69（并更新混元 `hy4-flash` 显示名）。

### 代码审查修复（2026-12-21）

- 代码审查发现 14 项（6 性能 + 8 Bug）：generate 透传误走 `/api/chat`、URL 日志未脱敏、Gemini API Key 拼在 URL、`/api/health` uptime 起点错误、`/v1/chat/completions` 非流式响应误用 SSE Content-Type、`/v1/messages` 非流式拼接中间帧、`/api/tags` 每次新建 HttpClient 等，均已修复。
- `SelfTest.cs` 新增 `CheckReviewFixes()` 13 条回归断言（原 343 → 356），报告见 `docs/code-review-2026-12-21.md`。

### 版本号规则改为日期式（对齐 NewLife 主干库）

- **规则**：`AssemblyVersion` / `FileVersion` 统一为 `主.次.年.月日`，tag 同步改为 `v主.次.年.月日`（例 `v1.3.2026.1113`）。此前 `AssemblyVersion` 为「距 2000-01-01 天数 + 自午夜半秒数」，同一天每次构建都会变，无法满足「一天一个版本号」。
- **幂等**：版本号只含日期不含时刻，同一天任意次构建结果完全相同；年月日部分单调递增，`upgrade` 的版本比较逻辑无需任何改动。
- **可追溯**：`ProductVersion` = `1.3.2026.1113+<提交 sha>`，从 exe 右键属性即可追溯对应源码提交。
- **CI 单一来源**：tag 触发时版本号完全取自 tag（`-p:Version=`），并校验 tag 必须为 4 段格式；分支构建由 csproj 按当天日期推导。发布前新增 `Verify published version` 步骤，产物 `FileVersion` 与 tag 不一致即失败。
- 主次版本（`BaseVersion`）为语义版本，随功能/兼容性手工递增；当前 `1.3`。

### 目标框架：新增 .NET 10（双目标）

- `csproj` 由 `net8.0` 单目标改为 **`net8.0;net10.0` 双目标**；两个目标均为非自包含单文件发布，产物功能完全一致。
- **按机器运行时选产物**：`NewLife.OllamaHub-net8.0.exe`（需 .NET 8 运行时）/ `NewLife.OllamaHub-net10.0.exe`（需 .NET 10 运行时）。装错版本会因缺运行时直接起不来。
- CI 改为同时安装 8.0.x + 10.0.x 两套 SDK，两个框架各跑一遍 self-test，分别 `publish` 到独立目录，Release 上传两个不同文件名的 exe。
- **修复 `upgrade` 跨框架误升级**：多产物 Release 下原逻辑盲取首个 `browser_download_url`，可能把 net8 用户升级成 net10 产物（机器无 .NET 10 运行时则起不来）。现改为按当前进程目标框架挑选匹配的 `*-net8.0.exe` / `*-net10.0.exe`，并新增 3 条 self-test 断言；匹配不到时回退首个并打印告警。
- **消除 .NET 10 目标新增的 `SYSLIB0057`**：证书加载在 `#if NET9_0_OR_GREATER` 下改用 `X509CertificateLoader.LoadPkcs12FromFile`，net8.0 目标保持原 `X509Certificate2` 构造，两边均零新增警告。
- `self-test` 由 303 增至 **306 项**（模型预设第二次复核后为 **324 项**），两个框架均全绿。

### 依赖升级（NewLife 生态）
- `NewLife.Core` 11.18.2026.801 → **12.0.2026.1024**（跨大版本）。本项目只用 `HttpServer` / `JsonHelper` / `XTrace` / `NetUri` / `Setting` 等既有 API，12.0 下**编译 0 错误**；self-test 双框架 306/0 全绿；端到端冒烟（`/`、`/api/version`、`/api/tags`、`/v1/models`、`/admin`、未知模型 404 路径）全部正常。
- `NewLife.Agent` 10.17.2026.801 → **10.18.2026.1024**（小版本递增，`ServiceBase` 菜单/命令注册机制无变化）。
- **2026-12-01 追加升级**：`NewLife.Core` 12.0.2026.1024 → **12.1.2026.1201**、`NewLife.Agent` 10.18.2026.1024 → **10.19.2026.1201**。编译 0 错误、双框架 self-test 324/0 全绿、发布产物 self-test 通过；单文件 exe 因 Core 增量约 3.13 MB → 3.36 MB。仍为零第三方依赖。
- 仍为零第三方依赖：两个包都只依赖 BCL 与彼此。

### 本轮（2026-11）增量
- **DeepSeek**：新增旗舰 `deepseek-v4-pro`（V4-Pro-0813，1M / 384K，纯文本深度推理）；`deepseek-flash` 现指向 V4.1-Flash-1017（1M / 384K，原生视觉 + 可切换思考）。
- **Kimi**：新增 `kimi-k3.1-pro`（K3 后训练强化版，2.8T/104B，1M，原生视觉，思考常开）与高速版 `kimi-k3.1-pro-highspeed`；K4 尚未发布，保留 `kimi-k3` / `kimi-k2.7-code` / `kimi-k2.6`。
- **智谱 GLM**：新增 `glm-5.3-flashx`（约 200 tok/s 极速版），BigModel 与 Z.ai 双通道同步（Z.ai 侧命名空间 `zhipu-glm-5.3-flashx`）。GLM-5.4/5.5 仍为路线图，未发布。
- **Google Gemini**：升级 **Gemini 4 家族** —— `gemini-4-hydrogen`（2026-11-12，取代 3.8 Flash，1M 统一输入输出）、`gemini-4-carbon`（11-10 GA）、`gemini-4-argon`；保留 `gemini-3.8-flash` / `gemini-3.1-pro-preview`。
- **腾讯混元**：Hy4 正式版上线，模型 Id 改为 `hy4`（1M / 64K，首次支持图像理解与电脑操作），取代 `hy4-preview`；`hy3` 保留。
- **火山方舟**：校正 `doubao-seed-2-1-pro-260915` 为 1024K / 256K（原值偏小），新增 `doubao-seed-2-1-lite-260915`，`doubao-seed-evolving` 同步 1024K / 256K。
- **Anthropic**：新增 `claude-fable-5-2`（11-09，1M / 128K）、`claude-sonnet-5-5`、`claude-haiku-5-5`；保留 opus-5.5 / opus-5 / sonnet-5 / fable-5.1 / haiku-4.5。
- **OpenRouter**：新增 `anthropic/claude-fable-5.2`、`anthropic/claude-opus-5.5`、`google/gemini-4-hydrogen`、`google/gemini-4-carbon`、`tencent/hy4`；保留 gpt-6-astra / gpt-5.6 / opus-5 / gemini-3.8-flash。
- **ModelScope**：DeepSeek 升到 `deepseek-ai/DeepSeek-V4.1-Flash-1017` 最新检查点。
- **Qwen 未升级**：Qwen4 系列 2026-11 仅放出预告与代码标识，截至 11-13 无线上端点，写入会 404，故保留 `qwen3.8-*` / `qwen3.7-*`。
- **硅基流动未改动**：V4 系列 / GLM-5.3 / Qwen3.8 / Kimi-K3 均仍在线，K3.1 尚未上架。

### 上一轮（2026-09/10，同批未发版）
- DeepSeek 直切 `deepseek-flash`（移除 v4 别名）；混元迁移 TokenHub（`https://tokenhub.tencentmaas.com/v1`）；硅基流动/ModelScope 升 V4；火山新增 260915；OpenRouter/Anthropic/Gemini 新增 2026-09 模型；GLM 补齐 GLM-5.3 / GLM-5.3-Flash。

### 文档与示例
- `docs/providers.md` 12 家 + 2 家原生协议表格刷新到上述模型 Id / 端点；`examples/settings.*.json`（deepseek / siliconflow / gemini / anthropic / vision / newmodels）同步。
- 运行时文档全面改写为双目标口径：`README.md` 新增产物选择对照表与构建说明（`dotnet run` 需 `-f`）；`docs/faq.md` 新增「两个 exe 该下哪个」；`docs/upgrade.md` 补产物同框架升级提醒；`docs/competitor-analysis.md` 框架对比行同步；推广物料（`marketing/`）文案不再写死单一版本。
- **已知风险**：硅基流动模型 Id 的 owner 大小写在第三方源间有分歧（openaisuite 显示小写 `zhipuai/glm-5.3`，而官方模型名为大写 GLM-5.3）；本版采用与既有 `deepseek-ai/` / `Qwen/` 一致的大写惯例，若调用 404，请以你自己账号 `GET https://api.siliconflow.cn/v1/models` 返回的实际 Id 为准并反馈。

---

## [v1.3.4] - 2026-08-29

> Tag：[v1.3.4](https://github.com/cuiwenyuan/NewLife.OllamaHub/releases/tag/v1.3.4)

### 供应商预设升级
- **GLM 双供应商模型命名空间化（Z.ai 与 BigModel 可并存）**：`zhipu`（智谱 Z.ai）模型 Id 由 `glm-5.3` 等改为命名空间形式 `zhipu-glm-5.3` / `zhipu-glm-5.3-flash` / `zhipu-glm-5.2` / `zhipu-glm-5.1` / `zhipu-glm-4.7` / `zhipu-glm-4.7-flashx`，避免与 `glm`（智谱 BigModel）的 `glm-5.3` 在 `/api/tags` / `/v1/models` 撞车。新增 `ModelOptions.UpstreamModel` 字段，`zhipu` 模型借此仍向上游发送真实模型名（如 `glm-5.3`）。上游请求（OpenAI/Anthropic/Gemini/Responses）一律改用 `model.UpstreamModelName`（回落 `Id`）；响应回填客户端的 `model` 仍用 `Id`。以此实现「两家 GLM 同时启用、客户端各自选择」而互不冲突。
- `self-test` 新增 `CheckUpstreamModelMapping` 防回归断言（6 条）：校验 `zhipu` 请求体发出真实上游名 `glm-5.3`（而非 `zhipu-glm-5.3`）、`UpstreamModelName` 回落逻辑、以及 12 家标志性模型 Id 存在性。

---

## [v1.3.3] - 2026-08-28

> Tag：[v1.3.3](https://github.com/cuiwenyuan/NewLife.OllamaHub/releases/tag/v1.3.3)

### 供应商预设升级（2026-08 模型刷新）
- **GLM 拆分为双供应商**：保留 `glm`（智谱 BigModel `open.bigmodel.cn/api/paas/v4`），新增 `zhipu`（智谱 Z.ai `api.z.ai/v1`，OpenAI 兼容），两者镜像同一 GLM 模型集，用户可按密钥/配额二选一或同时启用。内置供应商总数 11 → **12**。
- **9 家供应商模型刷新**：
  - `deepseek`：新增 `deepseek-v4-flash-vision-exp`（实验多模态）。
  - `siliconflow`：新增 `Qwen/Qwen3-235B-A22B-Instruct`、`deepseek-ai/DeepSeek-V3.1`。
  - `volcengine`：新增统一 ID 思考模型 `doubao-seed-evolving`（1M 上下文）。
  - `hunyuan`：新增 `hunyuan-hy4-preview`（2026-08 开源 Hy4 系列）。
  - `modelscope`：基址修正为 API-Inference 域名 `api-inference.modelscope.cn/v1`，新增 `Qwen/Qwen3-235B-A22B-Instruct`、`deepseek-ai/DeepSeek-V3.1`。
  - `openrouter`：模型迭代为 `openai/gpt-5.6` / `anthropic/claude-opus-5` / `google/gemini-3.7-flash`（旧 `gpt-4o` / `claude-3.5-sonnet` / `gemini-pro-1.5` 已弃用）。
  - `anthropic`：新增 `claude-fable-5`。
  - `gemini`：迭代为 `gemini-3.1-pro-preview` / `gemini-3.7-flash` / `gemini-3.5-flash-lite`（2.5 系列退役）。
  - `kimi`：保持 `kimi-k3` / `kimi-k2.7-code` / `kimi-k2.6` 当前集。

### 质量
- `self-test` 新增 `CheckPresetModelIds` 防漂移断言：对 12 家供应商的标志性模型 Id 做存在性校验，误改名/误删会立即 FAIL，把"静默漂移"变成可见回归。全量 **271/0**（含新增 ~42 条断言）。
- `self-test` 新增 `CheckToolCallIdRequestPassthrough`：验证上游 OpenAI 请求中 tool 消息带 `tool_call_id` 且与 assistant `tool_calls` 的 id 对应（DeepSeek 等强制要求，缺失即 400）。

### 修复
- **调用 DeepSeek（含工具调用）返回 400 `missing field tool_call_id`**：根因为三层叠加——① `OpenAiMessage` 类原本没有 `tool_call_id` 属性，入站 `/v1/chat/completions` 的 `tool_call_id` 未被解析；② `ToOllamaRequest`（OpenAI→Ollama 转换）未透传 `tool_call_id`；③ `OpenAiAdapter.BuildOpenAiRequest` 构造上游消息时，对 `role:"tool"` 只写 `role`+`content` 而从不输出 `tool_call_id`。现已补齐：解析端加属性、转换端透传、构造端输出 `tool_call_id`（优先用入站值，缺失时按最近 assistant 的 `tool_calls` 顺序合成 `call_0`/`call_1`… 并严格配对）。这样即使客户端未下发 `tool_call_id`（如 Ollama 原生格式），也能生成合规请求，避免对 DeepSeek/OpenAI 兼容上游 400。

### 示例与文档
- `examples/` 新增 `settings.newmodels.json`（汇集本次新增模型 + Z.ai 通道）；`settings.gemini.json`、`settings.qwen-kimi-glm.json` 更新为当前模型。
- `docs/providers.md`、`README.md`、`docs/configuration.md`、`docs/install-as-service.md`、`docs/README.md`、`docs/newlife-ai-evaluation.md`：供应商计数 11 → 12，补充 `zhipu` 与刷新后的模型 Id。

---

## [v1.3.2] - 2026-08-20

> Tag：[v1.3.2](https://github.com/cuiwenyuan/NewLife.OllamaHub/releases/tag/v1.3.2)

### 修复与增强
- **诊断响应头全端点一致**：`HandleGenerate` 此前全程漏调 `SetDiagnosticHeaders`，现已补齐 `ollama 透传 / fallback / 流式 / 非流式` 四个分支，所有端点均注入 `X-Proxy-Requested-Model` / `X-Proxy-Resolved-Model` / `X-Proxy-Provider` / `X-Proxy-Upstream-Mode`（排障时一眼看出路由到哪家供应商、哪个模型）。
- **OpenAI 兼容端点对齐 Ollama v0.32.6**：此前未把客户端 `stream_options`（含 `include_usage`）透传给上游，导致 `usage` 独立块缺失。现已在 `OpenAiChatRequest` / `OllamaChatRequest` 增加 `stream_options` 字段，经 `ToOllamaRequest` → `OpenAiAdapter.BuildOpenAiRequest` 透传（仅 openai 上游生效，原生 / anthropic / gemini 不受影响）。原生 `/api/chat` 帧格式 v0.32.6 未变更，本项目的 `OllamaStreamTranslator` 行为保持正确。

### 文档
- `docs/architecture.md` / `docs/vs-setup.md`：VS Code 1.127+ 已弃用内置 Ollama 提供程序（[microsoft/vscode#299907](https://github.com/microsoft/vscode/issues/299907)），引导 VS Code 用户改走「自定义端点（Chat Completions）」`http://localhost:11434/v1/chat/completions` 或官方 Ollama 扩展；新增「VS Code（1.127+）接入」整节。Visual Studio 的 Ollama BYO 路径不受影响。
- `docs/faq.md` / `docs/vs-setup.md`：**新增 Visual Studio 版本要求**——Ollama（Bring Your Own Model）提供程序是 **Visual Studio 2026（18.6.0+）** 才引入的能力，**Visual Studio 2022（17.x）内置的 Copilot Chat 没有 Ollama 选项、也无法手动添加**；需升级到 VS 2026，或改用 VS Code 自定义端点（不依赖 VS 的 Ollama 提供程序）。

### 质量
- `self-test` 全量 **214/0**（新增 3 条 `stream_options` 透传断言）；`dotnet build` 0 错误（既有 NRT 警告，零新增）。

---

## [v1.3.1] - 2026-08-13

> Tag：[v1.3.1](https://github.com/cuiwenyuan/NewLife.OllamaHub/releases/tag/v1.3.1)

### 修复（交互配置向导）
- **修复向导“一闪取消”**：菜单用 `Console.ReadKey` 读字符后，用户按 Enter 的回车符残留在输入缓冲区，导致向导内部 `ReadLine` 立即读到空行、误判“未输入供应商 id，已取消”。已在读取前清空输入缓冲区。
- **修复首次配置提示不明确**：`c` 配置向导在首次配置（无 `settings.json`）时直接等待输入却无任何提示，用户不知该键入什么。现已在向导中打印明确的输入规则（单个 / 空格逗号分号分隔多个 / `all` 启用全部 / 回车取消）并列出全部 11 家内置供应商的 id 与名称。
- **修复残留回车跳过首个 API Key**：`ReadKey` 后的回车残留会在沿用现有配置时跳过向导中第一个供应商的 Key 输入；已统一在每次 `ReadKey` 后清空输入缓冲区。
- 涉及文件：`src/NewLife.OllamaHub/HubAgentService.cs`（`PickPresetIds` 增加 `prompt` 参数、新增 `ClearInputBuffer` 辅助方法、`ConfigureWizard` 首次/覆盖/沿用分支均补清晰引导）。

### 文档
- `docs/install-as-service.md`「配置大模型」一节：补全 `c` 配置向导的交互流程说明（输入规则、供应商列表、逐家填 Key、已存在配置时的覆盖询问），与修复后的交互一致。

### 质量
- `self-test` 全量 **211/0**；`dotnet build` 0 错误（9 个历史遗留 NRT 警告，本次零新增）。

---

## [v1.3.0] - 2026-08-07

> Tag：[v1.3.0](https://github.com/cuiwenyuan/NewLife.OllamaHub/releases/tag/v1.3.0)

### 新增
- **局域网明文 HTTP 监听 `lanHttp`**：新增第三监听节点（默认 `0.0.0.0:11436`，默认禁用，无证书）。与 `local`（本机 HTTP `127.0.0.1:11434`）、`lanHttps`（局域网 HTTPS `0.0.0.0:11435`）共同构成「三监听」架构；各节点独立 `enabled` 启停、独立证书，支持配置热重载对账。详见[配置参考](docs/configuration.md)。
  - 引入目的：为 VS Copilot 的 “Ollama” BYO 在**局域网**接入提供明文 HTTP 路径（当时作为解决 VS 非 localhost 强制 HTTPS 证书校验失败的 workaround）。

### 变更（配置结构）
- `HubSettings` 新增 `LanHttp` 节点；`Normalize()` 统一归一化 `local` / `lanHttp` / `lanHttps` 三个子对象（旧顶层字段已删除，见 v1.1.0）。

### 文档
- 新增 `ChangeLog.md` 记录各发版变化，并接入 `README.md`（「文档」列表增加「更新日志 ChangeLog」链接）。
- `docs/configuration.md` / `docs/vs-setup.md` / `docs/faq.md` 补充「三监听」与「VS 局域网接入说明」；`/api/status` 输出三监听状态。
- `self-test` 新增 7 项三监听断言，全量 **211/0** 通过。

### 质量
- `self-test` 全量 **211/0**；`dotnet build` 0 错误（9 个历史遗留 NRT 警告，本次零新增）。

---

## 文档维护 - 2026-08-08（未发版，commit `0ea4b29`）

> 仅文档更新，未打 tag，未触发 Release。

### 文档
- **移除 mkcert（方案 A）**：证书生成统一为「纯 PowerShell 自签」，删除全部 mkcert 相关内容（含 `-p12` 写法与「最省心推荐」措辞）。
- **VS 局域网接入主路径改为证书直连**：经实测，纯 PowerShell 自签证书（IP 写进 `iPAddress` 型 SAN，导出 `hub.cer` 导入 VS 机器「受信任的根证书颁发机构」）后，VS 可直接填 `https://<服务器IP>:11435` 拉到模型列表；`lanHttp` 由此降级为「可选明文备选 / 无法导入证书时的退路」，不再必需。
- **修正 VS Endpoint URL**：去掉尾部 `/v1`（VS 会自动在其后拼接 `/v1/models`、`/v1/chat/completions` 等路径，带 `/v1` 会变成 `/v1/v1/...` 双路径）；`curl` 连通性测试命令（`.../v1/models`）保留完整路径。
- 同步更新 `docs/configuration.md` / `docs/vs-setup.md` / `docs/faq.md` 三处相关段落，并同步项目记忆日志。

---

## [v1.2.0] - 2026-08-07

> Tag：[v1.2.0](https://github.com/cuiwenyuan/NewLife.OllamaHub/releases/tag/v1.2.0)

### 新增
- **OpenAI Responses 上游适配器**（`apiMode=responses`）：对接 `/v1/responses` 端点，把 Ollama 对话转换为 Responses 的 `input` items（含图片 `input_image`、工具调用 `function_call`、工具结果 `function_call_output`），并将 Responses 语义事件翻译为统一的 Ollama 帧。详见[配置参考](docs/configuration.md)。
  - 覆盖事件：`response.output_text.delta`、`response.reasoning_text.delta`、`response.reasoning_summary_text.delta`、`response.function_call_arguments.delta`、`response.output_item.added`、`response.completed` / `incomplete` / `failed`、`error`。
  - 相对外部 PR #2 的加固：`AsList` 兼容数组避免非流式丢项；`refusal.delta` 不混入 `content`（Ollama 无该字段，降级丢弃）；`reasoning_text.delta` 也映射 `thinking`。
  - 复用 `OpenAiAdapter.ApplyModelParams` / `SplitImage` 与 `ToolSchemaSanitizer`。

### 修复
- **`/api/chat` 流式增量下发对齐真实 Ollama 协议**：此前每帧下发累积完整内容，违反 Ollama 官方协议（流式每帧 `message.content` 为增量 delta，`done:true` 帧 content 为空），导致 CherryStudio / Open WebUI 等原生 Ollama 客户端**重复输出**。现已改为逐帧下发本块增量，流式结束帧仅发结束信号。
  - `OllamaStreamTranslator.Consume` 改为逐帧下发本块增量；`Finalize(includeContent)` 默认保留完整内容（非流式），流式末帧 `Finalize(false)` 仅发结束信号。
  - VS Copilot 走 `/v1/chat/completions` 直接中继 OpenAI 增量 SSE，**不受影响**。

### 文档
- `docs/configuration.md` 补充 `responses` 的 `apiMode` 说明与配置示例；`self-test` 新增 3 项 Responses 适配/翻译/非流式测试，全量 **204/0** 通过。

---

## [v1.1.0] - 2026-08-06

> Tag：[v1.1.0](https://github.com/cuiwenyuan/NewLife.OllamaHub/releases/tag/v1.1.0)

### 新增
- **原生 HTTPS 监听（Issue #1）**：支持局域网 / VS Copilot 通过 HTTPS 接入，无需反代。
- **本地 HTTP + 局域网 HTTPS 双监听节点独立**：`settings.json` 拆为 `local`（明文 HTTP 本机）+ `lanHttps`（TLS 局域网）两个独立子对象，各自按 `enabled` 启停；支持**配置热重载**一键切换（监听地址 / 证书即时生效，无需重启）。详见[配置参考](docs/configuration.md)。

### 变更（不向后兼容）
- `HubSettings` 删除旧顶层字段 `url` / `host` / `port` / `httpsPort` / `certificate` / `certPassword`，直接采用 `local` + `lanHttps` 新结构。`settings.json` 需按新结构改写（旧结构不再兼容）。

---

## [v1.0.0] - 2026-08-05

> Tag：[v1.0.0](https://github.com/cuiwenyuan/NewLife.OllamaHub/releases/tag/v1.0.0)
>
> 首个正式发版 tag，确立核心产品形态。

### 新增
- **Ollama 兼容代理内核**：在本机起一个“伪装成本地 Ollama”的 HTTP 服务，让 VS / VS Code 的 GitHub Copilot Chat 直接识别并调用国内（及海外）大模型，**无需任何 IDE 插件**。
- **OpenAI 兼容端点**（`/v1/chat/completions`、`/v1/models`）：修复 VS Copilot 调用 404，模型列表自动出现。
- **统一上游适配层**：OpenAI / Anthropic / Gemini / 透传 Ollama；多模态图像透传；Anthropic·Gemini 原生上游 + 2 家预设，**共 11 家供应商开箱预设**。
- **流式与工具桥接**：NDJSON⇄SSE 桥、`tools` 映射、`thinking` 映射。
- **服务化**：基于 `NewLife.Agent` 装成 Windows 服务（开机自启、崩溃自愈）；内置只读 Web 管理面板（用量统计）。
- **配置与安全**：`setkey` 加密 Key；`presets` 子命令一键生成 11 家供应商预设；配置热重载。
- **推理缓存重注、force-mode 强制参数、X-Proxy 诊断头**。
- **质量与发布**：内置 `self-test` 协议全覆盖（零测试框架）；GitHub Actions 版本化发布（push `v*` tag 触发）；`docs/` + `examples/` 完整。

### 修复
- 修复 Admin 统计为 0 的问题。
- DeepSeek `BaseUrl` 统一补全 `/v1`。
- 修正文档 / 示例中残留的弃用模型名 `deepseek-chat` / `deepseek-reasoner` → `deepseek-v4-flash` / `deepseek-v4-pro`。

### 变更
- exe 版本号改为「构建日期 + 时间」编码（文件版本），语义版本由 Release tag 承载。
