using System;
using System.Collections.Generic;
using System.Linq;
using NewLife.Serialization;

namespace NewLife.OllamaHub.Config;

/// <summary>
/// 内置供应商预设（M4：12 家全内置，含 GLM 双供应商 BigModel + Z.ai）。
/// 仅描述"基址 + 已知模型"的模板，不含任何 API Key——密钥由 <c>setkey</c> 命令写入。
/// 用途：<c>presets</c> 子命令据此列出全部、或生成开箱即用的 settings.json 脚手架。
/// </summary>
public sealed class ProviderPreset
{
    /// <summary>供应商 Id（与模型 Provider 字段对应，如 deepseek）。</summary>
    public String Id { get; set; } = "";

    /// <summary>展示名（如 DeepSeek）。</summary>
    public String Name { get; set; } = "";

    /// <summary>上游 BaseUrl（OpenAI 兼容基址，程序自动拼接 /chat/completions）。</summary>
    public String BaseUrl { get; set; } = "";

    /// <summary>协议模式，默认 openai。</summary>
    public String ApiMode { get; set; } = "openai";

    /// <summary>该供应商下的已知模型模板（不含密钥）。</summary>
    public List<ModelOptions> Models { get; set; } = new();
}

/// <summary>
/// 12 家国内/海外模型供应商的内置预设目录（含 GLM 双供应商 BigModel + Z.ai）。
/// 决策来源：项目 2026-08-03 选定"首批 11 家全内置"，2026-08 增补 Z.ai 镜像 GLM 预设。列表与 <c>docs/providers.md</c> 保持一致。
/// 2026-11-24 全量复核：新增 Qwen4-Max（阿里 11-16 正式版）、Gemini 4 Neon（Google 11-18）、
/// 腾讯 Hy4 Flash（11-16）、OpenAI GPT-6.2 Astra / Sol（11-17，经 OpenRouter）、Kimi K3.1 Pro 的两个托管渠道
/// （硅基流动开放权重 Day-0 / 火山方舟 261024）；DeepSeek、Anthropic、Kimi 官方旗舰均无新正式版。
/// 2026-12-09 复核：GLM-5.4 API 已于 12-02 正式开放（双通道 glm / zhipu 均补入）、Qwen4-35B-A3B 开源版
/// 12-04 上线百炼 OpenAI 兼容端点，两者均写入。
/// 2026-12-21 复核：GPT-6.3 Astra（12-11，经 OpenRouter）、Gemini Helium（12-18/19，gemini 与 OpenRouter 双通道）、
/// Doubao Seed 2.2 Turbo（12-15，火山方舟）上线，均已写入；deepseek-flash 自 12-14 起指向 V4.1-Flash-1214（模型名不变）。
/// 2026-12-22 复核：Claude Opus 5.6（claude-opus-5-6）与 Sonnet 5.6（claude-sonnet-5-6）已于 12-21 正式发布并上线 API
/// （1M 上下文 / 128K 输出，$4/$20 与 $2/$10，Sonnet 5.6 为免费版默认模型，官方承诺 2027-12-21 前不退役），
/// anthropic 与 openrouter 双通道均已写入；Kimi K3.2 Flash（12-22 发布）官方明确"未来几周上线 API"，暂不写入。
/// 2026-12-26 复核：**Kimi K3.2 Flash**（12-22 发布，12-25 起 OpenRouter 可调用 `moonshotai/kimi-k3.2-flash`，1M 上下文 / 原生图+视频输入 /
/// 始终思考、五档 reasoning_effort、temperature/top_p 固定不可传；Kimi 官方 API 平台仍「暂未上线，请联系销售」→ 仅写入 openrouter）；
/// **腾讯 Hy4.1 flash**（12-24 发布并开源，hy4-flash 原地升级：TokenHub 模型 ID 不变、价格不变、1M / 64K / 文本+图像，预设显示名更新；
/// OpenRouter 新增独立 Id `tencent/hy4.1-flash`）。未写入：Gemini Helium for cyber（12-23，Fairwind 白名单）、GPT-Ada（12-21，仅邀请制 preview）、
/// GPT-6.2 Cyber（12-21，Daybreak Red 早期访问的垂直安全模型，OpenRouter 目录无可用端点）、GLM-5.5 / Kimi K4 / Hy5 / Gemini 4 Krypton / DeepSeek V5（未发布）、
/// Claude Mythos 5.2（与 Fable 5.2 同模型的安全验证变体）、qwen4-max-preview（已下线）、豆包 Seedance 2.5 / 2.6（视频生成非 chat）、
/// Gemini Nano Banana 3 / Lyria 4（图像 / 音乐生成非 chat）、Gemini Decision 2（Decisions API，非 chat）。
/// </summary>
public static class ProviderPresets
{
    /// <summary>全部内置预设（只读）。</summary>
    public static IReadOnlyList<ProviderPreset> All { get; } = Build();

    /// <summary>按 Id 查找预设（不区分大小写）。</summary>
    public static ProviderPreset? Find(String id) =>
        All.FirstOrDefault(p => String.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 由若干预设生成一份可直接落盘的 <see cref="HubSettings"/> 脚手架（供应商不含密钥，模型引用对应供应商）。
    /// 用户拿到后用 <c>setkey &lt;providerId&gt; &lt;APIKey&gt;</c> 写入密钥即可。
    /// </summary>
    /// <param name="chosen">要纳入的预设集合（不可为 null）。</param>
    /// <returns>含 providers + models 的配置实例（永不为 null）。</returns>
    public static HubSettings BuildSettings(IEnumerable<ProviderPreset> chosen)
    {
        if (chosen == null) throw new ArgumentNullException(nameof(chosen));

        var settings = new HubSettings();
        foreach (var p in chosen)
        {
            settings.Providers.Add(new ProviderOptions
            {
                Id = p.Id,
                Name = p.Name,
                BaseUrl = p.BaseUrl,
                ApiMode = p.ApiMode,
            });
            foreach (var m in p.Models)
                settings.Models.Add(m.Clone());
        }
        return settings;
    }

    private static List<ProviderPreset> Build()
    {
        var list = new List<ProviderPreset>();

        // 1) DeepSeek（2026-11 复核：官方现行两个规范名不变 —— deepseek-flash（= V4.1-Flash-1017，原生多模态+可切换思考）
        //    与 deepseek-v4-pro（V4-Pro-0813 旗舰，纯文本深度推理）。11-13 官方新开放的是工具能力（web search / read_url /
        //    文件输入 / OCR / ASR / TTS），模型名与端点未变，故模型列表无需调整。
        //    旧 chat/reasoner 已于 2026-07-24 停止；deepseek-v4-flash / -vision-exp 仍被接受但已路由到 V4.1-Flash，不再写入预设。
        //    2026-12-21 复核：12-14 官方日志 deepseek-flash 升级到 V4.1-Flash-1214（模型名 / 调用方式 / 价格不变，
        //    新增并行工具调用与 Computer Use），deepseek-v4-pro 无变化；同时兼容 OpenAI 与 Anthropic 格式。）
        list.Add(new ProviderPreset
        {
            Id = "deepseek",
            Name = "DeepSeek",
            BaseUrl = "https://api.deepseek.com/v1",
            Models =
            {
                // 规范名 deepseek-flash：1M 上下文 / 384K 输出，原生视觉理解，思考默认可开关（思考时 temperature 无效）。
                // 12-14 起默认指向 V4.1-Flash-1214（Id 与价格不变）。
                M("deepseek-flash", "DeepSeek Flash (V4.1-1214)", "deepseek", ctx: 1000000, max: 384000, vision: true, thinking: true),
                // 旗舰 deepseek-v4-pro：1M 上下文 / 384K 输出，纯文本（不支持图片），思考默认可开关。
                M("deepseek-v4-pro", "DeepSeek V4 Pro", "deepseek", ctx: 1000000, max: 384000, thinking: true,
                  drop: new() { "temperature", "top_p" }),
            },
        });

        // 2) 阿里通义千问（2026-12-09 刷新：Qwen4 系列新增开源版 qwen4-35b-a3b（12-04 百炼 API 上线，
        //    35B 总参 / 3B 激活，1M 上下文，文本+图像+视频输入，思考常开）；旗舰 qwen4-max 不变。
        //    Qwen4-Max **正式版已于 2026-11-16 上线**，
        //    模型 ID qwen4-max，运行于百炼（DashScope）OpenAI 兼容模式；预览版 qwen4-max-preview 仅 Token Plan
        //    且 2026-11-25 24:00 下线，故只写正式版。Qwen3.8 系列保留为上一代。）
        list.Add(new ProviderPreset
        {
            Id = "qwen",
            Name = "通义千问",
            BaseUrl = "https://dashscope.aliyuncs.com/compatible-mode/v1",
            Models =
            {
                // Qwen4-Max：总参 2.4T / 每 token 激活 71B，1M 上下文，文本+图像+视频输入，默认开启深度思考
                // （reasoning_effort low/high/xhigh，默认 high，不传时按 high + thinking_budget 131072）。
                // 输出上限：非思考 131072 / 思考 262144，此处取较保守的非思考档，避免客户端传超过上限导致 400。
                M("qwen4-max", "通义千问 Qwen4 Max", "qwen", ctx: 1000000, max: 131072, vision: true, thinking: true),
                // Qwen4-35B-A3B：开源版，非思考输出上限 128K / 思考 256K，取保守值 131072；思考默认开启。
                M("qwen4-35b-a3b", "通义千问 Qwen4 35B A3B", "qwen", ctx: 1000000, max: 131072, vision: true, thinking: true),
                M("qwen3.8-max", "通义千问 Qwen3.8 Max", "qwen", ctx: 1000000, max: 8192, vision: true),
                M("qwen3.8-flash", "通义千问 Qwen3.8 Flash", "qwen", ctx: 1000000, max: 8192, vision: true),
                M("qwen3.8-27b", "通义千问 Qwen3.8 27B", "qwen", ctx: 1000000, max: 8192, vision: true),
                M("qwen3.7-plus", "通义千问 Qwen3.7 Plus", "qwen", ctx: 128000, max: 8192),
                M("qwen3.7-flash", "通义千问 Qwen3.7 Flash", "qwen", ctx: 1000000, max: 8192, vision: true),
            },
        });

        // 3) Moonshot Kimi（2026-11-24 复核：旗舰仍是 K3.1 系列 kimi-k3.1-pro / -highspeed（10-24 发布，11-05 开放权重），
        //    K4 尚未发布。注意 K2 系列生命周期：2026-10-31 起对新账号关闭，官方已确认 2026-12-31 整体下线，
        //    故 kimi-k2.7-code / kimi-k2.6 仅对老账号有效，新用户请直接用 K3.1 / K3；下线后本两行应删除。
        //    2026-12-26 复核：Kimi K3.2 Flash（12-22 发布：1M 上下文、原生图+视频输入、thinking 常开五档 reasoning_effort 默认 max、
        //    输入 $0.30/输出 $1.20）在 Kimi 开放平台仍标注「暂未上线 API，请联系销售」→ 官方 preset 暂不写入，
        //    先经 OpenRouter 通道提供 `moonshotai/kimi-k3.2-flash`（12-25 上架）；官方开放后补入 kimi 与 siliconflow。）
        list.Add(new ProviderPreset
        {
            Id = "kimi",
            Name = "Kimi",
            BaseUrl = "https://api.moonshot.cn/v1",
            Models =
            {
                // K3.1 Pro：K3 的后训练强化版，2.8T/104B，1M 上下文，原生视觉，思考常开（reasoning_effort low/high/max，默认 max）。
                M("kimi-k3.1-pro", "Kimi K3.1 Pro", "kimi", ctx: 1048576, max: 131072, vision: true, thinking: true),
                // 高速版：能力一致，输出速度约 2~3 倍，价格 2 倍。
                M("kimi-k3.1-pro-highspeed", "Kimi K3.1 Pro Highspeed", "kimi", ctx: 1048576, max: 131072, vision: true, thinking: true),
                M("kimi-k3", "Kimi K3", "kimi", ctx: 1000000, max: 8192, vision: true, thinking: true),
                // K2 系列：老账号可用，2026-12 底整体下线后本行应删除。
                M("kimi-k2.7-code", "Kimi K2.7 Code", "kimi", ctx: 256000, max: 8192, vision: true, thinking: true),
                M("kimi-k2.6", "Kimi K2.6", "kimi", ctx: 256000, max: 8192, vision: true, thinking: true),
            },
        });

        // 4) 智谱 GLM（2026-12-09 复核：GLM-5.4 **API 已于 2026-12-02 正式上线**，双通道均已补入。
        //    首个 Loop Transformer 架构旗舰，750B 基座达 2~3T 级水平，原生视觉（文本/图像/视频/文件输入）
        //    + "泛 Coding"（Code to Video/3D/Image），1M 上下文 / 最大输出 128K，非高峰 200 tok/s。
        //    协议：支持 OpenAI Chat Completion / Response 与 Anthropic Message；标准 API 默认开启保留式思考
        //    （thinking.clear_thinking 默认 false），其余参数与 GLM-5.3 一致；价格与上代持平。
        //    下一代 GLM-5.5（约 3T）尚未发布，不写入。）
        // BigModel 通道（open.bigmodel.cn）—— 默认 GLM 供应商，沿用历史 baseUrl 不破坏老配置。
        list.Add(new ProviderPreset
        {
            Id = "glm",
            Name = "智谱 GLM (BigModel)",
            BaseUrl = "https://open.bigmodel.cn/api/paas/v4",
            Models =
            {
                // GLM-5.4：12-02 API 上线，1M 上下文 / 最大输出 128K，原生视觉 + 思考常开（保留式思考）。
                M("glm-5.4", "GLM-5.4", "glm", ctx: 1000000, max: 131072, vision: true, thinking: true),
                M("glm-5.3", "GLM-5.3", "glm", ctx: 1000000, max: 8192, vision: true),
                M("glm-5.3-flash", "GLM-5.3 Flash", "glm", ctx: 1000000, max: 8192, vision: true, thinking: true),
                M("glm-5.3-flashx", "GLM-5.3 FlashX", "glm", ctx: 1000000, max: 8192, vision: true),
                M("glm-5.2", "GLM-5.2", "glm", ctx: 1000000, max: 8192),
                M("glm-5.1", "GLM-5.1", "glm", ctx: 200000, max: 8192),
                M("glm-4.7", "GLM-4.7", "glm", ctx: 200000, max: 8192),
                M("glm-4.7-flashx", "GLM-4.7 FlashX", "glm", ctx: 200000, max: 8192),
            },
        });

        // 4b) 智谱 GLM (Z.ai) 镜像通道——与 BigModel 同模型集，仅 baseUrl 不同（api.z.ai/v1，OpenAI 兼容）。
        // 两供应商 Id 不同且各自模型 Id 已命名空间化（zhipu-*），故可【同时启用】互不冲突：
        //   - 模型 Id 用 zhipu-glm-5.3 等，避免与 glm 供应商的 glm-5.3 在 /api/tags 撞车；
        //   - upstreamModel 仍填真正上游名 glm-5.3，发给 Z.ai 的请求体 model 字段正确。
        // 用户可按需二选一，或两家都启用、在客户端各自选择。
        // 2026-12-09：GLM-5.4 API 已于 12-02 开放，两通道同步补入 glm-5.4 / zhipu-glm-5.4
        //       （保留命名空间化约定；Z.ai 侧上游真名同为 glm-5.4，1M 上下文 / 最大输出 128K / 原生视觉）。
        list.Add(new ProviderPreset
        {
            Id = "zhipu",
            Name = "智谱 GLM (Z.ai)",
            BaseUrl = "https://api.z.ai/v1",
            Models =
            {
                M("zhipu-glm-5.4", "GLM-5.4 (Z.ai)", "glm", ctx: 1000000, max: 131072, vision: true, thinking: true, upstreamModel: "glm-5.4"),
                M("zhipu-glm-5.3", "GLM-5.3 (Z.ai)", "glm", ctx: 1000000, max: 8192, vision: true, upstreamModel: "glm-5.3"),
                M("zhipu-glm-5.3-flash", "GLM-5.3 Flash (Z.ai)", "glm", ctx: 1000000, max: 8192, vision: true, thinking: true, upstreamModel: "glm-5.3-flash"),
                M("zhipu-glm-5.3-flashx", "GLM-5.3 FlashX (Z.ai)", "glm", ctx: 1000000, max: 8192, vision: true, upstreamModel: "glm-5.3-flashx"),
                M("zhipu-glm-5.2", "GLM-5.2 (Z.ai)", "glm", ctx: 1000000, max: 8192, upstreamModel: "glm-5.2"),
                M("zhipu-glm-5.1", "GLM-5.1 (Z.ai)", "glm", ctx: 200000, max: 8192, upstreamModel: "glm-5.1"),
                M("zhipu-glm-4.7", "GLM-4.7 (Z.ai)", "glm", ctx: 200000, max: 8192, upstreamModel: "glm-4.7"),
                M("zhipu-glm-4.7-flashx", "GLM-4.7 FlashX (Z.ai)", "glm", ctx: 200000, max: 8192, upstreamModel: "glm-4.7-flashx"),
            },
        });

        // 5) 硅基流动（2026-11-24 复核：新增 moonshotai/Kimi-K3.1-Pro —— 2026-11-05 起平台提供开放权重 Day-0 访问。
        //    DeepSeek V4 系列、GLM-5.3 / 5.3-Flash、Qwen3.8 均仍在线；平台 2026-11-16 下线的 Qwen3-Coder-30B / GLM-4.5V
        //    等旧模型本表未收录。DeepSeek-V4.1-Flash 已于 10-21 静默升级到 1017 检查点（模型 ID 不变）。
        //    注意：模型 Id 的 owner 大小写在第三方源间有分歧，下列采用大写惯例；
        //    若调用 404，请以你自己账号 GET https://api.siliconflow.cn/v1/models 返回的实际 Id 为准。）
        list.Add(new ProviderPreset
        {
            Id = "siliconflow",
            Name = "硅基流动",
            BaseUrl = "https://api.siliconflow.cn/v1",
            Models =
            {
                M("deepseek-ai/DeepSeek-V4-Flash-0731", "SiliconFlow DeepSeek-V4-Flash", "siliconflow", ctx: 1048576, max: 131072),
                M("deepseek-ai/DeepSeek-V4-Flash-Vision-Exp", "SiliconFlow DeepSeek-V4-Flash Vision", "siliconflow", ctx: 1048576, max: 131072, vision: true),
                M("deepseek-ai/DeepSeek-V4-Pro-0813", "SiliconFlow DeepSeek-V4-Pro", "siliconflow", ctx: 1048576, max: 131072,
                  thinking: true, drop: new() { "temperature", "top_p" }),
                M("zhipuai/GLM-5.3", "SiliconFlow GLM-5.3", "siliconflow", ctx: 1048576, max: 262144),
                M("zhipuai/GLM-5.3-Flash", "SiliconFlow GLM-5.3-Flash", "siliconflow", ctx: 1048576, max: 262144, vision: true),
                M("Qwen/Qwen3.8-2.4T-A95B", "SiliconFlow Qwen3.8 2.4T", "siliconflow", ctx: 1048576, max: 131072, vision: true),
                // K3.1 Pro 开放权重：2.8T/104B，1M 上下文，原生视觉，思考常开。
                M("moonshotai/Kimi-K3.1-Pro", "SiliconFlow Kimi-K3.1-Pro", "siliconflow", ctx: 1048576, max: 131072, vision: true, thinking: true),
                M("moonshotai/Kimi-K3", "SiliconFlow Kimi-K3", "siliconflow", ctx: 1048576, max: 262144, vision: true, thinking: true),
            },
        });

        // 6) 火山方舟（2026-11-24 复核 —— 依据官方「模型发布公告」）：
        //    - 202611：doubao-seed-evolving 滚动升级（11-05，强化多步任务规划/结果验收、工具调用与事实一致性）；
        //      新发 doubao-seedance-2-5-flash-261115，属**视频生成**模型，不走 chat 端点，故不写入。
        //    - 202610：上架月之暗面 kimi-k3-1-pro-261024（Kimi K3.1 Pro 托管版，深度思考），本表已收录。
        //    - 豆包对话线仍是 2.1 pro/lite（1024K / 256K）。
        //    2026-12-21 复核：12-15 上架 doubao-seed-2-2-turbo-261215（1M 上下文 / 256K 输出，文本+图像+视频+音频输入，
        //    思考强度引入新默认档位）；同批 doubao-seedance-2-6-261215 为视频生成模型（不写入）。
        list.Add(new ProviderPreset
        {
            Id = "volcengine",
            Name = "火山方舟",
            BaseUrl = "https://ark.cn-beijing.volces.com/api/v3",
            Models =
            {
                // 12-15 新发：2.2 Turbo，1M 上下文 / 256K 输出，文本+图像+视频+音频输入，思考常开。
                M("doubao-seed-2-2-turbo-261215", "Doubao Seed 2.2 Turbo (261215)", "volcengine", ctx: 1024000, max: 262144, vision: true, thinking: true),
                M("doubao-seed-2-1-pro-260915", "Doubao Seed 2.1 Pro (260915)", "volcengine", ctx: 1024000, max: 262144, vision: true, thinking: true),
                M("doubao-seed-2-1-lite-260915", "Doubao Seed 2.1 Lite (260915)", "volcengine", ctx: 1024000, max: 262144, vision: true, thinking: true),
                M("doubao-seed-2-1-pro-260628", "Doubao Seed 2.1 Pro", "volcengine", ctx: 256000, max: 262144, vision: true, thinking: true),
                M("doubao-seed-2-1-turbo-260628", "Doubao Seed 2.1 Turbo", "volcengine", ctx: 256000, max: 262144, vision: true, thinking: true),
                M("doubao-seed-2-0-code-preview-260215", "Doubao Seed 2.0 Code", "volcengine", ctx: 256000, max: 32768, vision: true),
                // 统一 ID 思考模型：平台自动升级底层版本，1M 上下文 / 256K 输出。
                M("doubao-seed-evolving", "Doubao Seed Evolving", "volcengine", ctx: 1024000, max: 262144, vision: true, thinking: true),
                // 第三方托管：Kimi K3.1 Pro（2026-10-24 上架方舟，深度思考 + 函数调用 + 上下文缓存）。
                M("kimi-k3-1-pro-261024", "Kimi K3.1 Pro (火山方舟)", "volcengine", ctx: 1048576, max: 131072, vision: true, thinking: true),
            },
        });

        // 7) 腾讯混元（2026-11-24 复核：**新增 hy4-flash** —— 2026-11-16 发布，224B 总参（含 64B Engram）/ 12B 激活，
        //    1M 上下文，文本+图像输入，主打文档/检索/幻灯片/简单前端等高频日常；11-18 开放权重（tencent/Hy4-flash）。
        //    hy4 正式版（11-04，770B）仍是旗舰，长程软件工程用它。平台计划 2026-12-07 下线 hy4-preview（本表未收录）。
        //    2026-12-26 复核：**Hy4.1 flash**（12-24 发布并开源，220B 总参 / 12B 激活）上线腾讯云 TokenHub，
        //    模型名 Hy4.1 flash 但调用参数仍为 `hy4-flash`（原地升级，模型 ID 不变，价格不变：¥0.5/¥2/缓存 ¥0.02），
        //    1M 上下文 / 最大输入 960K / 最大输出 64K，文本+图像；OpenRouter 另提供独立 Id `tencent/hy4.1-flash`。
        //    下一代 Hy5 官方口径为"今年底明年初"，尚未发布。）
        list.Add(new ProviderPreset
        {
            Id = "hunyuan",
            Name = "腾讯混元 (TokenHub)",
            BaseUrl = "https://tokenhub.tencentmaas.com/v1",
            Models =
            {
                // Hy4 正式版：1,048,576 上下文 / 65,536 输出，文本+图像输入，推理等级 no_think / high。
                M("hy4", "Hunyuan Hy4", "hunyuan", ctx: 1048576, max: 65536, vision: true, thinking: true),
                // Hy4.1 flash（12-24 原地升级，TokenHub 模型名 Hy4.1 flash、调用参数仍 hy4-flash）：1M 上下文 / 960K 输入 / 64K 输出，文本+图像。
                M("hy4-flash", "Hunyuan Hy4.1 Flash", "hunyuan", ctx: 1048576, max: 65536, vision: true),
                // HY3 正式版：256K 上下文 / 64K 输出，推理型（快慢思考切换），原生工具调用，文本输入。
                M("hy3", "Hunyuan Hy3", "hunyuan", ctx: 256000, max: 64000, thinking: true),
            },
        });

        // 8) ModelScope（2026-11-24 复核：Qwen3.8、GLM-5.3、DeepSeek V4 / V4.1 仍在推理 API 在线。
        //    Kimi-K3.1-Pro 在魔搭目前只有**模型页（权重下载）**，推理 API 需 :DashScope 后缀才可调，
        //    为免 404 暂不写入；Qwen4-Max 走阿里云百炼（见 qwen 预设），魔搭推理 API 未见独立端点。）
        list.Add(new ProviderPreset
        {
            Id = "modelscope",
            Name = "ModelScope",
            BaseUrl = "https://api-inference.modelscope.cn/v1",
            Models =
            {
                M("Qwen/Qwen3.8-27B", "ModelScope Qwen3.8 27B", "modelscope", ctx: 262144, max: 131072, vision: true),
                M("Qwen/Qwen3.8-Flash-Next", "ModelScope Qwen3.8 Flash-Next", "modelscope", ctx: 262144, max: 131072, vision: true),
                M("deepseek-ai/DeepSeek-V4-Flash-0731", "ModelScope DeepSeek-V4-Flash", "modelscope", ctx: 1048576, max: 131072),
                M("deepseek-ai/DeepSeek-V4.1-Flash-1017", "ModelScope DeepSeek-V4.1-Flash-1017", "modelscope", ctx: 1048576, max: 131072, vision: true),
                M("ZhipuAI/GLM-5.3", "ModelScope GLM-5.3", "modelscope", ctx: 1048576, max: 262144),
            },
        });

        // 9) OpenRouter（聚合器，2026-11-24 刷新，四家新增）：
        //    - OpenAI GPT-6.2 Astra / Sol（11-17 发布，均 1,050,000 上下文 / 128,000 输出；Astra 旗舰、Sol 日常）
        //    - Google Gemini 4 Neon（11-18，取代 app 侧 Argon）
        //    - 腾讯 Hy4 Flash（11-16）
        //    旧代 gpt-6-astra / gpt-5.6 / claude-opus-5 / gemini-3.8-flash 仍在线，保留供对比与回退。
        //    2026-12-21 复核：新增 openai/gpt-6.3-astra（12-11，1.05M 上下文 / 128K 输出，$8/$40，推理强度
        //    low/medium/high/xhigh/max，支持 Chat Completions 与 Responses，原生音视频输入）与 google/gemini-helium（12-18/19）。
        //    2026-12-22 复核：新增 anthropic/claude-opus-5.6 与 anthropic/claude-sonnet-5.6（12-21 发布，OpenRouter 已上架并已核对规格）。
        //    2026-12-26 复核：新增 moonshotai/kimi-k3.2-flash（12-25 上架，Kimi 官方 API 尚未公开开放）与 tencent/hy4.1-flash（12-24，Hy4 flash 升级版）。
        //    Claude Mythos 5.2 与 Fable 5.2 为同一模型（Cyber Verification Program 安全验证组织变体），不单独写入。
        list.Add(new ProviderPreset
        {
            Id = "openrouter",
            Name = "OpenRouter",
            BaseUrl = "https://openrouter.ai/api/v1",
            Models =
            {
                // Kimi K3.2 Flash（12-22 发布，12-25 OpenRouter 上架）：1M 上下文，输入 文本/图像/视频，thinking 常开（reasoning_effort 五档，默认 max），
                // temperature/top_p 固定不可传（预设 drop，避免 400）；默认 max_completion_tokens 131,072（可调高）。
                M("moonshotai/kimi-k3.2-flash", "Kimi K3.2 Flash", "openrouter", ctx: 1048576, max: 131072, vision: true, thinking: true, drop: new() { "temperature", "top_p" }),
                // 腾讯 Hy4.1 flash（12-24 发布并开源）：Hy4 flash 同价升级版，1M 上下文 / 64K 输出，文本+图像。
                M("tencent/hy4.1-flash", "Hunyuan Hy4.1 Flash", "openrouter", ctx: 1048576, max: 65536, vision: true),
                // Claude Opus 5.6 / Sonnet 5.6（12-21 发布）：1M 上下文 / 128K 输出，Opus $4/$20、Sonnet $2/$10，thinking 自适应常开。
                M("anthropic/claude-opus-5.6", "Claude Opus 5.6", "openrouter", ctx: 1000000, max: 128000, vision: true),
                M("anthropic/claude-sonnet-5.6", "Claude Sonnet 5.6", "openrouter", ctx: 1000000, max: 128000, vision: true),
                // GPT-6.3 Astra：1.05M 上下文 / 128K 输出，推理强度五档，视觉（图像）+ 音频/视频原生输入。
                M("openai/gpt-6.3-astra", "GPT-6.3 Astra", "openrouter", ctx: 1050000, max: 128000, vision: true, thinking: true),
                // Gemini Helium（12-18/19）：Hydrogen 继任者，1M 统一上下文 / 默认输出 65,536，thinking 五档。
                M("google/gemini-helium", "Gemini Helium", "openrouter", ctx: 1048576, max: 65536, vision: true, thinking: true),
                // GPT-6.2 系列：Astra $8/$40（比 GPT-6 Astra 降 20%），Sol $2/$10。
                M("openai/gpt-6.2-astra", "GPT-6.2 Astra", "openrouter", ctx: 1050000, max: 128000, vision: true),
                M("openai/gpt-6.2-sol", "GPT-6.2 Sol", "openrouter", ctx: 1050000, max: 128000),
                M("openai/gpt-6-astra", "GPT-6 Astra", "openrouter", ctx: 1050000, max: 16384, vision: true),
                M("openai/gpt-5.6", "GPT-5.6", "openrouter", ctx: 256000, max: 16384),
                M("anthropic/claude-fable-5.2", "Claude Fable 5.2", "openrouter", ctx: 1000000, max: 128000, vision: true),
                M("anthropic/claude-opus-5.5", "Claude Opus 5.5", "openrouter", ctx: 1000000, max: 128000, vision: true),
                M("anthropic/claude-opus-5", "Claude Opus 5", "openrouter", ctx: 1000000, max: 16384),
                M("google/gemini-4-neon", "Gemini 4 Neon", "openrouter", ctx: 1048576, max: 65536, vision: true, thinking: true),
                M("google/gemini-4-hydrogen", "Gemini 4 Hydrogen", "openrouter", ctx: 1048576, max: 65536, vision: true),
                M("google/gemini-4-carbon", "Gemini 4 Carbon", "openrouter", ctx: 1048576, max: 32768, vision: true),
                M("google/gemini-3.8-flash", "Gemini 3.8 Flash", "openrouter", ctx: 1000000, max: 8192, vision: true),
                M("tencent/hy4", "Hunyuan Hy4", "openrouter", ctx: 1048576, max: 65536, vision: true),
                M("tencent/hy4-flash", "Hunyuan Hy4 Flash", "openrouter", ctx: 1048576, max: 65536, vision: true),
            },
        });

        // 10) Anthropic Claude（ApiMode=anthropic；2026-11-24 复核：最新正式版仍是 **Fable 5.2（11-09，$8/$40）**，
        //     Opus 5.5 / Sonnet 5.5 / Haiku 5.5 分别于 9-22 / 9-28 / 10-7 发布。传闻中的 Opus 5.6 与 Fable 5.5
        //     截至 11-24 均无官方 model ID、无模型卡，属泄露阶段 → 不写入。
        //     2026-12-21 复核：Opus 5.6 / Sonnet 5.6 当时仍无官方 model ID；Claude Mythos 5.2 与 Fable 5.2 同模型
        //     （面向通过 Cyber Verification Program 安全验证组织的变体），不额外写入。
        //     2026-12-22 复核：**Claude Opus 5.6（claude-opus-5-6）与 Sonnet 5.6（claude-sonnet-5-6）于 12-21 正式发布并可商用**，
        //     1M 上下文 / 128K 输出，定价与上代持平（Opus $4/$20、Sonnet $2/$10），thinking 自适应始终开启（默认 medium），
        //     知识截止 2026-10，官方承诺 2027-12-21 前不退役；Sonnet 5.6 成免费版默认模型。两模型均要求 30 天数据留存
        //     （符合 ZDR 资格的组织除外），并加强安全限制（预训练/分词器/模型架构类请求默认拦截）。
        list.Add(new ProviderPreset
        {
            Id = "anthropic",
            Name = "Anthropic Claude",
            BaseUrl = "https://api.anthropic.com",
            ApiMode = "anthropic",
            Models =
            {
                M("claude-opus-5-6", "Claude Opus 5.6", "anthropic", ctx: 1000000, max: 128000, vision: true),
                M("claude-sonnet-5-6", "Claude Sonnet 5.6", "anthropic", ctx: 1000000, max: 128000, vision: true),
                M("claude-fable-5-2", "Claude Fable 5.2", "anthropic", ctx: 1000000, max: 128000, vision: true),
                M("claude-fable-5-1", "Claude Fable 5.1", "anthropic", ctx: 1000000, max: 16384, vision: true),
                M("claude-opus-5-5", "Claude Opus 5.5", "anthropic", ctx: 1000000, max: 128000, vision: true),
                M("claude-opus-5", "Claude Opus 5", "anthropic", ctx: 1000000, max: 16384),
                M("claude-sonnet-5-5", "Claude Sonnet 5.5", "anthropic", ctx: 1000000, max: 128000, vision: true),
                M("claude-sonnet-5", "Claude Sonnet 5", "anthropic", ctx: 1000000, max: 16384),
                M("claude-haiku-5-5", "Claude Haiku 5.5", "anthropic", ctx: 200000, max: 8192),
                M("claude-haiku-4-5", "Claude Haiku 4.5", "anthropic", ctx: 200000, max: 8192),
            },
        });

        // 11) Google Gemini（ApiMode=gemini；2026-11-24 刷新：**新增 gemini-4-neon（11-18 GA）** ——
        //     Neon 定位"高频复杂编码与科研"主力，1,048,576 统一上下文，thinking_level 四档 low/medium/high(默认)/xhigh，
        //     非流式与流式单跳输出上限均为 65,536，$3/$15（无免费额度、无首发优惠）。
        //     定价变化：Carbon / Argon 首发价 $2/$10 只到 2026-11-30，12-01 起统一 $4/$20（Neon 与 Hydrogen 不涨价）。
        //     Argon 在 Gemini App 侧已被 Neon 取代（API 仍可用），故保留但排后。
        //     Hydrogen（11-12）仍是日常低成本的默认执行模型，$1.50/$7.50，有免费额度。
        //     2026-12-21 复核：新增 gemini-helium（12-18/19，Hydrogen 的直接继任者，名称去掉 "4"）：1M 统一上下文，
        //     默认输出 65,536（长解码可到 1M），$1.50/$7.50，thinking 五档 minimal/low/medium/high(默认)/xhigh，
        //     输入支持文本/图像/音频/视频/Office 文档，无显式缓存；Hydrogen 保留。另 2027-01-12 起 Gemini 4 缓存写入
        //     收 1.25× 基础输入价（可用 cache_control.mode=off 关闭），属未来计费变更，本库不受影响。
        list.Add(new ProviderPreset
        {
            Id = "gemini",
            Name = "Google Gemini",
            BaseUrl = "https://generativelanguage.googleapis.com/v1beta",
            ApiMode = "gemini",
            Models =
            {
                M("gemini-helium", "Gemini Helium", "gemini", ctx: 1048576, max: 65536, vision: true, thinking: true),
                M("gemini-4-neon", "Gemini 4 Neon", "gemini", ctx: 1048576, max: 65536, vision: true, thinking: true),
                M("gemini-4-hydrogen", "Gemini 4 Hydrogen", "gemini", ctx: 1048576, max: 65536, vision: true, thinking: true),
                M("gemini-4-carbon", "Gemini 4 Carbon", "gemini", ctx: 1048576, max: 32768, vision: true, thinking: true),
                M("gemini-4-argon", "Gemini 4 Argon", "gemini", ctx: 1048576, max: 32768, vision: true, thinking: true),
                M("gemini-3.8-flash", "Gemini 3.8 Flash", "gemini", ctx: 1000000, max: 8192, vision: true),
                M("gemini-3.1-pro-preview", "Gemini 3.1 Pro", "gemini", ctx: 2000000, max: 8192, vision: true),
            },
        });

        // 回填每个模型的 Provider 指向其所属预设，确保脚手架里模型能解析到供应商
        foreach (var p in list)
            foreach (var m in p.Models)
                if (String.IsNullOrEmpty(m.Provider)) m.Provider = p.Id;

        return list;
    }

    /// <summary>构造模型模板的便捷函数。</summary>
    private static ModelOptions M(String id, String display, String family, Int64 ctx, Int32 max,
        Boolean vision = false, Boolean thinking = false, List<String>? drop = null, String? upstreamModel = null)
        => new ModelOptions
        {
            Id = id,
            UpstreamModel = upstreamModel,
            DisplayName = display,
            Family = family,
            ContextLength = ctx,
            MaxTokens = max,
            Tools = true,
            Vision = vision,
            Thinking = thinking,
            DropParams = drop ?? new List<String>(),
        };
}
