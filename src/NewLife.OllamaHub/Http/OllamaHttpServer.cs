using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using NewLife.Data;
using NewLife.Http;
using NewLife.Log;
using NewLife.Net;
using NewLife.OllamaHub.Config;
using NewLife.OllamaHub.Core;
using NewLife.OllamaHub.Diagnostics;
using NewLife.OllamaHub.Security;
using NewLife.Serialization;

namespace NewLife.OllamaHub.Http;

/// <summary>
/// Ollama 兼容 HTTP 服务封装（基于 NewLife.Core.HttpServer）。
/// 注册 Copilot 需要的 Ollama 端点，并回调上游 OpenAI 兼容供应商完成 /api/chat。
/// 路由采用显式 MapGet/MapPost（不依赖 MVC 特性路由，最稳）。
/// </summary>
public class OllamaHttpServer
{
    private HubSettings _settings;
    private readonly UpstreamClient _upstream = new();
    private readonly Core.AnthropicInboundAdapter _anthropicInbound = new();
    private DateTime _startedAt = DateTime.UtcNow;
    private ConfigWatcher? _watcher;

    /// <summary>重建监听套接字时的重入锁，避免文件变更去抖回调与 Stop 并发。</summary>
    private readonly Object _reloadLock = new();

    /// <summary>
    /// /api/tags 聚合用的短超时 HttpClient（静态复用，避免高频轮询时反复建连导致 socket 耗尽）。
    /// 超时固定 3 秒：真实 Ollama 未启动/不可达时快速跳过，不拖垮主流程。
    /// </summary>
    private static readonly HttpClient _tagsHttp = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        Timeout = TimeSpan.FromSeconds(3),
    };

    /// <summary>本地 HTTP 监听（明文，本机用）。null 表示未启用或启动失败。</summary>
    private BoundListener? _local;

    /// <summary>局域网 HTTPS 监听（TLS）。null 表示未启用或启动失败。</summary>
    private BoundListener? _https;

    /// <summary>局域网明文 HTTP 监听（无证书，VS "Ollama" BYO 局域网接入 workaround 用）。null 表示未启用或启动失败。</summary>
    private BoundListener? _lanHttp;

    /// <summary>单个监听的运行态记录（用于热重载对账）。</summary>
    private sealed class BoundListener
    {
        public HttpServer? Server;
        public String Scheme = "http";
        public String Host = "127.0.0.1";
        public Int32 Port;
        public String? CertPath;
    }

    /// <summary>构造服务封装。</summary>
    /// <param name="settings">全局配置（不可为 null）。</param>
    public OllamaHttpServer(HubSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <summary>启动 HTTP / HTTPS 服务并注册 Ollama 路由。本地 HTTP、局域网 HTTP、局域网 HTTPS 可同时在线。</summary>
    public void Start()
    {
        // 防御：确保两个监听节点非空、端口有效（无 settings.json 时取默认）
        _settings.Normalize();

        // uptime 起点只在服务启动时设置一次（B-3）：不能放在 StartListener，
        // 否则每次热重载重建监听都会把运行时间清零。
        _startedAt = DateTime.UtcNow;

        // 先起监听，再挂热重载监视（避免监视器先于服务就绪触发无意义回调）
        _local = StartListener(_settings.Local, "http", null);
        _https = StartListener(_settings.LanHttps, "https", _settings.LanHttps.Certificate);
        _lanHttp = StartListener(_settings.LanHttp, "http", null);

        // M4/M6 热重载：监视 settings.json，变更后立即重载注册表；
        // 若仅模型/供应商/密钥/聚合变更则即时生效，若监听配置变更则重建对应监听套接字，
        // 二者均无需重启进程。
        _watcher = new ConfigWatcher(Path.Combine(AppContext.BaseDirectory, "settings.json"), OnConfigChanged);
        _watcher.Start();
    }

    /// <summary>
    /// 按给定监听节点创建一个 HttpServer 并启动（绑定 Ollama 路由）。
    /// HTTPS 节点会加载 PFX 证书；证书缺失/无效则跳过该监听并返回 null。
    /// 仅当启动成功后才返回 <see cref="BoundListener"/>，避免半初始化实例残留。
    /// </summary>
    /// <param name="opts">监听节点配置（Enabled/Host/Port/Certificate）。</param>
    /// <param name="scheme">http 或 https。</param>
    /// <param name="certRelative">证书相对路径（仅 https 使用，可为 null）。</param>
    /// <returns>运行态记录；未启用或启动失败时返回 null。</returns>
    private BoundListener? StartListener(HttpListenerOptions opts, String scheme, String? certRelative)
    {
        if (opts == null || !opts.Enabled || opts.Port <= 0) return null;

        var address = ResolveBindAddress(opts.Host);

        var server = new HttpServer
        {
            ServerName = "NewLife.OllamaHub",
            Port = opts.Port,

            // 必须显式指定 Local，否则 NetServer 会绑定 0.0.0.0 + [::] 全部网卡。
            // 本进程持有付费大模型的 API Key 且不做鉴权，暴露到局域网等同于泄露密钥，
            // 因此默认只监听回环地址（与真实 Ollama 行为一致）。
            Local = new NetUri(NetType.Tcp, address, opts.Port),

            // 限定 IPv4，避免额外再创建一个 IPv6 监听套接字
            AddressFamily = AddressFamily.InterNetwork,
        };

        // HTTPS：加载证书（缺失/异常则跳过该监听）
        String? resolvedCert = null;
        if (scheme == "https")
        {
            if (String.IsNullOrEmpty(certRelative))
            {
                XTrace.WriteLine("[HTTPS] LanHttps.Enabled=true 但缺少 Certificate，跳过 HTTPS 监听。");
                return null;
            }
            resolvedCert = ResolveCertPath(certRelative!);
            if (!File.Exists(resolvedCert))
            {
                XTrace.WriteLine("[HTTPS] 证书文件不存在：{0}，跳过 HTTPS 监听。", resolvedCert);
                return null;
            }
            try
            {
#if NET9_0_OR_GREATER
                // .NET 9+ 起「构造 X509Certificate2 直接读文件」已标记过时（SYSLIB0057），改用 X509CertificateLoader。
                // 本项目证书固定为带私钥的 PKCS#12（.pfx/.p12），按内容解析，不依赖扩展名。
                server.Certificate = X509CertificateLoader.LoadPkcs12FromFile(resolvedCert, opts.CertPassword ?? "", X509KeyStorageFlags.Exportable);
#else
                server.Certificate = new X509Certificate2(resolvedCert, opts.CertPassword ?? "", X509KeyStorageFlags.Exportable);
#endif
            }
            catch (Exception ex)
            {
                XTrace.WriteException(ex);
                XTrace.WriteLine("[HTTPS] 加载证书失败（路径={0}），跳过 HTTPS 监听。", resolvedCert);
                return null;
            }
        }

        // 显式配置为非回环时给出告警：这是有意为之还是配置失误，用户需要知情
        if (!IPAddress.IsLoopback(address))
            XTrace.WriteLine("[安全告警] 正在监听非回环地址 {0}（{1}），本服务无鉴权且持有上游 API Key，请确保处于可信网络。", address, scheme);

        BindRoutes(server);

        var bound = new BoundListener
        {
            Server = server,
            Scheme = scheme,
            Host = opts.Host,
            Port = opts.Port,
            CertPath = resolvedCert,
        };

        server.Start();
        XTrace.WriteLine("NewLife.OllamaHub {1} 已启动，监听 {0}", opts.ResolveUrl(scheme), scheme == "https" ? "HTTPS" : "HTTP");
        return bound;
    }

    /// <summary>停止并释放单个监听套接字（若存在）。</summary>
    private void StopListener(BoundListener? bound)
    {
        if (bound?.Server == null) return;
        try { bound.Server.Stop("配置热重载：重建监听地址"); }
        catch (Exception ex) { XTrace.WriteException(ex); }
        bound.Server = null;
        bound.Port = 0;
        bound.CertPath = null;
    }

    /// <summary>
    /// 热重载时重新对账三个监听：当 Enabled/Host/Port/证书 发生变化时，
    /// 停止旧监听并按最新配置重启（无需重启进程）。三个监听相互隔离、各自独立。
    /// </summary>
    private void ReconcileListeners()
    {
        ReconcileOne(ref _local, _settings.Local, "http", null);
        ReconcileOne(ref _https, _settings.LanHttps, "https", _settings.LanHttps.Certificate);
        ReconcileOne(ref _lanHttp, _settings.LanHttp, "http", null);
    }

    private void ReconcileOne(ref BoundListener? bound, HttpListenerOptions opts, String scheme, String? certRelative)
    {
        var wantEnabled = opts != null && opts.Enabled && opts.Port > 0;
        var wantCert = scheme == "https" && !String.IsNullOrEmpty(certRelative)
            ? ResolveCertPath(certRelative!)
            : null;
        var wantSig = wantEnabled ? $"{opts!.Host}:{opts.Port}:{wantCert ?? ""}" : "off";
        var curSig = bound?.Server == null ? "off" : $"{bound.Host}:{bound.Port}:{bound.CertPath ?? ""}";
        if (String.Equals(wantSig, curSig, StringComparison.OrdinalIgnoreCase)) return;

        XTrace.WriteLine("[配置热重载] 检测到 {0} 监听变更（{1} → {2}），正在重建…", scheme, curSig, wantSig);
        StopListener(bound);
        bound = wantEnabled ? StartListener(opts!, scheme, certRelative) : null;
        XTrace.WriteLine("[配置热重载] {0} 监听已切换，无需重启进程。", scheme);
    }

    /// <summary>把证书相对路径解析为绝对路径（相对 settings.json 所在目录，即程序基目录）。</summary>
    private static String ResolveCertPath(String cert)
    {
        return Path.IsPathRooted(cert) ? cert : Path.Combine(AppContext.BaseDirectory, cert);
    }

    /// <summary>把 Ollama 兼容路由注册到给定 HttpServer（初始启动与重建监听时复用，避免重复声明）。</summary>
    private void BindRoutes(HttpServer server)
    {
        server.MapGet("/", HandleRoot);
        server.MapGet("/api/version", HandleVersion);
        server.MapGet("/api/tags", HandleTags);
        server.MapGet("/api/ps", HandlePs);
        server.MapPost("/api/show", HandleShow);
        server.MapPost("/api/chat", HandleChat);
        server.MapPost("/api/generate", HandleGenerate);
        // OpenAI 兼容端点：VS/GitHub Copilot 的 "Ollama" BYO 提供商底层用 OpenAI 客户端，
        // 实际打的是 /v1/chat/completions（真实 Ollama 同样支持），此前缺失导致 404。
        server.MapPost("/v1/chat/completions", HandleOpenAiChat);
        // OpenAI 旧式补全端点：对齐 Ollama v0.40.20 新增的 OpenAI 兼容 completion 端点（/v1/completions）。
        server.MapPost("/v1/completions", HandleOpenAiCompletions);
        server.MapGet("/v1/models", HandleOpenAiModels);
        // Anthropic Messages 兼容端点：Ollama 官方已支持 /v1/messages，Claude Code 等客户端按此协议接入。
        server.MapPost("/v1/messages", HandleAnthropicMessages);
        server.MapGet("/api/status", HandleStatus);
        server.MapGet("/admin", HandleAdmin);
    }

    /// <summary>停止服务并释放资源（含配置监视器）。</summary>
    public void Stop()
    {
        _watcher?.Dispose();
        _watcher = null;
        StopListener(_local);
        StopListener(_https);
        StopListener(_lanHttp);
        _local = null;
        _https = null;
        _lanHttp = null;
        XTrace.WriteLine("NewLife.OllamaHub 已停止。");
    }

    /// <summary>settings.json 变更回调：重新加载注册表，必要时重建监听套接字。</summary>
    /// <remarks>
    /// 两个监听（local / lanHttps）各自独立对账：Enabled/Host/Port/证书 变化即重建对应套接字，
    /// 无需重启进程；其余配置（模型 / 供应商 / 密钥 / 聚合开关）本就即时生效。
    /// 注意 <see cref="ModelRegistry.Load()"/> 会整体替换 <c>Settings</c> 对象，因此须把
    /// <c>_settings</c> 重新指向最新实例，否则 <see cref="HandleStatus"/> 读取的监听配置会停留在旧对象。
    /// </remarks>
    private void OnConfigChanged()
    {
        lock (_reloadLock)
        {
            ModelRegistry.Instance.Load();
            var fresh = ModelRegistry.Instance.Settings;
            fresh.Normalize();
            _settings = fresh;

            // 三个监听各自对账（端口/证书/启用状态变化即重建），无需重启进程
            ReconcileListeners();

            XTrace.WriteLine("[配置热重载] 已重新加载 settings.json：模型 {0} / 供应商 {1}。",
                ModelRegistry.Instance.Models.Count, ModelRegistry.Instance.Providers.Count);
        }
    }

    // ---- 端点处理 ----

    private void HandleRoot(IHttpContext ctx) =>
        WriteJsonNoCharset(ctx, new OllamaVersionResponse(), HttpStatusCode.OK);

    private void HandleVersion(IHttpContext ctx) =>
        WriteJsonNoCharset(ctx, new OllamaVersionResponse(), HttpStatusCode.OK);

    private void HandleTags(IHttpContext ctx)
    {
        var resp = new OllamaTagsResponse();
        foreach (var m in ModelRegistry.Instance.Models)
        {
            resp.models.Add(new OllamaTagModel
            {
                name = m.Id,
                model = m.Id,
                modified_at = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                details = new OllamaTagDetails { family = m.Family ?? "" },
            });
        }
        // 聚合真实 Ollama：把配置为 ollama 模式的供应商（指向本机 11434 等）的模型也并入列表
        try { AggregateOllamaTags(resp); }
        catch (Exception ex) { XTrace.WriteLine("聚合真实 Ollama 标签失败：{0}", ex.Message); }
        WriteJsonNoCharset(ctx, resp, HttpStatusCode.OK);
    }

    /// <summary>把 ApiMode=ollama 的供应商所暴露的模型并入 /api/tags（聚合能力）。失败静默跳过。</summary>
    private static void AggregateOllamaTags(OllamaTagsResponse resp)
    {
        foreach (var p in ModelRegistry.Instance.Providers.Values)
        {
            if (!String.Equals(p.ApiMode, "ollama", StringComparison.OrdinalIgnoreCase)) continue;
            var baseUrl = (p.BaseUrl ?? "").TrimEnd('/');
            if (String.IsNullOrEmpty(baseUrl)) continue;

            try
            {
                // 短超时拉一次真实 Ollama 标签；HttpServer 处理委托是同步签名，此处同步阻塞。
                // 复用静态短超时 HttpClient（P-2）：/api/tags 是 Copilot 高频轮询端点，
                // 每次 new HttpClient 会不断建立/销毁连接池，易耗尽 socket（TIME_WAIT）。
                var json = _tagsHttp.GetStringAsync(baseUrl + "/api/tags").GetAwaiter().GetResult();
                var tags = JsonHelper.ToJsonEntity<OllamaTagsResponse>(json);
                if (tags?.models == null) continue;
                foreach (var t in tags.models)
                {
                    if (resp.models.Exists(x => x.name == t.name)) continue; // 不与本地模型重名
                    resp.models.Add(t);
                }
            }
            catch
            {
                // 真实 Ollama 没开 / 不可达：跳过该供应商，不阻断主流程
            }
        }
    }

    private void HandlePs(IHttpContext ctx) =>
        WriteJsonNoCharset(ctx, new OllamaPsResponse(), HttpStatusCode.OK);

    private void HandleShow(IHttpContext ctx)
    {
        try
        {
            var req = JsonHelper.ToJsonEntity<OllamaShowRequest>(ReadBody(ctx))
                      ?? throw HubException.BadRequest("请求体无法解析为 Ollama show 请求");
            if (String.IsNullOrEmpty(req.model)) throw HubException.BadRequest("缺少 model 字段");

            // 未注册模型必须 404：若返回 200 且带默认 capabilities，
            // 等于向 Copilot 谎报一个不存在的模型支持工具调用，后续调用必然失败且难以定位
            var model = ModelRegistry.Instance.GetModel(req.model)
                        ?? throw HubException.NotFound($"未知模型：{req.model}");

            var resp = new OllamaShowResponse
            {
                details = new OllamaTagDetails { family = model.Family ?? "" },
            };

            // 能力声明：缺 tools 会导致 Copilot Agent/工具调用整体不可用（竞品坑 #2）
            var caps = new List<String> { "completion" };
            if (model.Tools) caps.Add("tools");
            if (model.Vision) caps.Add("vision");
            if (model.Thinking) caps.Add("thinking");
            resp.capabilities = caps.ToArray();

            // model_info：Copilot 据此判断上下文长度与截断（竞品坑 #3）
            var family = (model.Family ?? model.Id).ToLowerInvariant();
            resp.model_info = new Dictionary<String, Object>
            {
                [$"{family}.context_length"] = model.ContextLength,
                [$"{family}.architecture"] = family,
                ["family"] = family,
                ["parameter_size"] = "unknown",
                ["quantization_level"] = "unknown",
            };

            WriteJsonNoCharset(ctx, resp, HttpStatusCode.OK);
        }
        catch (Exception ex)
        {
            WriteException(ctx, ex);
        }
    }

    private void HandleChat(IHttpContext ctx)
    {
        String? modelId = null;
        String? requestedModel = null;
        try
        {
            var rawBody = ReadBody(ctx);
            var req = JsonHelper.ToJsonEntity<OllamaChatRequest>(rawBody)
                      ?? throw HubException.BadRequest("请求体无法解析为 Ollama chat 请求");
            requestedModel = req.model;
            var (model, provider) = ResolveRoute(req.model);
            modelId = model.Id;

            // 真实 Ollama 透传：原样转发请求、原样中继响应（NDJSON），实现聚合/兜底
            if (String.Equals(provider.ApiMode, "ollama", StringComparison.OrdinalIgnoreCase))
            {
                var upstream = CallUpstreamRaw(provider, rawBody);
                UsageStats.Instance.RecordSuccess(model.Id, 0, 0);
                SetDiagnosticHeaders(ctx, requestedModel, model, provider, "ollama");
                WriteRaw(ctx, upstream, HttpStatusCode.OK);
                return;
            }

            // P0-1：先算存储指纹（注入前），再把缓存的推理重注入历史 assistant 消息
            var storeKey = ReasoningCache.ComputeKey(req.messages, req.messages.Count);
            if (model.Thinking && model.IncludeReasoningInRequest)
                ReasoningCache.Inject(req.messages);

            // 统一向上游请求 stream:true，再由翻译器桥接成 Ollama NDJSON：
            //   - 上游正常回 SSE → 翻译器逐块下发【增量 delta 帧】（done:false），末帧 done:true 仅发结束信号；
            //   - 上游忽略 stream 仍回 SSE（部分国内网关如此）→ 同样被正确处理；
            //   - 极少数上游回单 JSON（fallback）→ 降级走 M1 非流式单帧转换。
            // 关键点：真实 Ollama 的流式每帧 content 就是增量 delta（客户端自行拼接），
            //   故这里逐帧下发增量而非累积全文——这也修复了 CherryStudio 等原生 Ollama 客户端的重复输出。
            //   Copilot 走 /v1/chat/completions（直接中继 OpenAI 增量 SSE），不受此累积逻辑影响。
            var adapter = UpstreamAdapterFactory.Get(provider.ApiMode);
            var oaReq = adapter.BuildRequest(req, model, forceStream: true);
            var acc = new OllamaStreamTranslator(model, forGenerate: false);
            var frames = new StringBuilder();
            var fallback = CallUpstreamStream(provider, model, oaReq, chunk =>
            {
                var frame = acc.Consume(chunk);
                // P-4：非流式只累积内容（acc 内部已完成），不拼接中间帧——最终只回 acc.Finalize()
                if (req.stream) frames.Append(frame).Append('\n');
            });
            if (fallback != null)
            {
                UsageStats.Instance.RecordSuccess(model.Id, 0, 0);
                var oaLike = adapter.ConvertNonStream(fallback, model);
                SetDiagnosticHeaders(ctx, requestedModel, model, provider, provider.ApiMode);
                WriteRaw(ctx, OpenAiAdapter.ToOllamaNdJson(oaLike, model), HttpStatusCode.OK);
                return;
            }

            if (req.stream)
            {
                // 流式：末帧只发结束信号（done:true，content 为空），与真实 Ollama 流式一致
                frames.Append(acc.Finalize(false)).Append('\n');
                SetDiagnosticHeaders(ctx, requestedModel, model, provider, provider.ApiMode);
                WriteRaw(ctx, frames.ToString(), HttpStatusCode.OK);
            }
            else
            {
                // 非流式：只回汇总末帧（含完整 content 与 usage），丢弃中间 done:false 帧
                SetDiagnosticHeaders(ctx, requestedModel, model, provider, provider.ApiMode);
                WriteRaw(ctx, acc.Finalize(), HttpStatusCode.OK);
            }
            var usage = acc.Usage;
            UsageStats.Instance.RecordSuccess(model.Id, usage.Prompt, usage.Completion);

            // P0-1：缓存本次推理，供后续多轮重注入，保持推理连贯
            if (model.Thinking && model.IncludeReasoningInRequest)
                ReasoningCache.Store(storeKey, acc.ThinkingText);
        }
        catch (Exception ex)
        {
            if (modelId != null) UsageStats.Instance.RecordError(modelId, ex.Message);
            WriteException(ctx, ex);
        }
    }

    private void HandleGenerate(IHttpContext ctx)
    {
        String? modelId = null;
        try
        {
            // 请求体只读一次：解析与透传共用同一份文本，避免二次 ReadBody（Packet 游标语义因实现而异）
            var rawBody = ReadBody(ctx);
            var greq = JsonHelper.ToJsonEntity<OllamaGenerateRequest>(rawBody)
                       ?? throw HubException.BadRequest("请求体无法解析为 Ollama generate 请求");
            var (model, provider) = ResolveRoute(greq.model);
            modelId = model.Id;

            // generate 语义上是单轮补全，转写为单条 user 消息复用 chat 链路
            var chat = new OllamaChatRequest { model = greq.model, stream = greq.stream, options = greq.options };
            chat.messages.Add(new OllamaMessage { role = "user", content = greq.prompt });

            // 真实 Ollama 透传：必须转发到上游 /api/generate（generate 请求体含 prompt、无 messages），
            // 绝不能走 CallUpstreamRaw → /api/chat，否则上游因缺少 messages 返回 400。
            if (String.Equals(provider.ApiMode, "ollama", StringComparison.OrdinalIgnoreCase))
            {
                var upstream = CallUpstreamGenerateRaw(provider, rawBody);
                UsageStats.Instance.RecordSuccess(model.Id, 0, 0);
                SetDiagnosticHeaders(ctx, greq.model, model, provider, "ollama");
                WriteRaw(ctx, upstream, HttpStatusCode.OK);
                return;
            }

            var adapter = UpstreamAdapterFactory.Get(provider.ApiMode);
            var oaReq = adapter.BuildRequest(chat, model, forceStream: true);
            var acc = new OllamaStreamTranslator(model, forGenerate: true);
            var frames = new StringBuilder();
            var fallback = CallUpstreamStream(provider, model, oaReq, chunk =>
            {
                var frame = acc.Consume(chunk);
                // P-4：非流式只累积内容，不拼接中间帧（最终只回 acc.Finalize()）
                if (chat.stream) frames.Append(frame).Append('\n');
            });
            if (fallback != null)
            {
            UsageStats.Instance.RecordSuccess(model.Id, 0, 0);
            var oaLike = adapter.ConvertNonStream(fallback, model);
            SetDiagnosticHeaders(ctx, greq.model, model, provider, provider.ApiMode);
            WriteRaw(ctx, OpenAiAdapter.ToOllamaGenerateNdJson(oaLike, model), HttpStatusCode.OK);
            return;
            }

            if (chat.stream)
            {
                // 流式：末帧只发结束信号（done:true，response 为空），与真实 Ollama 流式一致
                frames.Append(acc.Finalize(false)).Append('\n');
                SetDiagnosticHeaders(ctx, greq.model, model, provider, provider.ApiMode);
                WriteRaw(ctx, frames.ToString(), HttpStatusCode.OK);
            }
            else
            {
                SetDiagnosticHeaders(ctx, greq.model, model, provider, provider.ApiMode);
                WriteRaw(ctx, acc.Finalize(), HttpStatusCode.OK);
            }
            var usage = acc.Usage;
            UsageStats.Instance.RecordSuccess(model.Id, usage.Prompt, usage.Completion);
        }
        catch (Exception ex)
        {
            if (modelId != null) UsageStats.Instance.RecordError(modelId, ex.Message);
            WriteException(ctx, ex);
        }
    }

    // ---- OpenAI 兼容端点（VS Copilot "Ollama" BYO 提供商底层用 OpenAI 客户端实际调用） ----

    private void HandleOpenAiChat(IHttpContext ctx)
    {
        String? modelId = null;
        String? requestedModel = null;
        try
        {
            var rawBody = ReadBody(ctx);
            var req = JsonHelper.ToJsonEntity<OpenAiChatRequest>(rawBody)
                      ?? throw HubException.BadRequest("请求体无法解析为 OpenAI chat 请求");
            requestedModel = req.model;
            var (model, provider) = ResolveRoute(req.model);
            modelId = model.Id;

            // 真实 Ollama 透传：原样转发到其原生 /v1/chat/completions（真实 Ollama 同样支持该 OpenAI 兼容端点）
            if (String.Equals(provider.ApiMode, "ollama", StringComparison.OrdinalIgnoreCase))
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(5));
                var upstream = _upstream.RelayAsync(provider, OllamaPassthroughPath(OllamaPassthrough.OpenAiChat), rawBody, cts.Token)
                                      .GetAwaiter().GetResult();
                UsageStats.Instance.RecordSuccess(model.Id, 0, 0);
                SetDiagnosticHeaders(ctx, requestedModel, model, provider, "ollama");
                // B-6：stream:false 时上游返回单个 JSON，按 application/json 写出；
                // 只有 stream:true 才用 SSE Content-Type（与 /v1/messages 透传一致）。
                if (req.stream) WriteSse(ctx, upstream);
                else WriteRaw(ctx, upstream, HttpStatusCode.OK);
                return;
            }

            // 统一转换为 Ollama 请求形状，复用既有的适配 / 路由 / 流式逻辑
            var ollamaReq = ToOllamaRequest(req);

            // P0-1：先算存储指纹（注入前），再把缓存的推理重注入历史 assistant 消息
            var storeKey = ReasoningCache.ComputeKey(ollamaReq.messages, ollamaReq.messages.Count);
            if (model.Thinking && model.IncludeReasoningInRequest)
                ReasoningCache.Inject(ollamaReq.messages);

            var adapter = UpstreamAdapterFactory.Get(provider.ApiMode);
            var oaReq = adapter.BuildRequest(ollamaReq, model, forceStream: true);

            var sse = new StringBuilder();
            var acc = new OpenAiAccumulator(model);
            // P0-1：累积推理内容用于多轮缓存（流式逐块抽取 reasoning_content）
            var reasoning = new StringBuilder();
            // 仅推理模型且需要回传推理时才做抽取；绝大多数非思考模型完全跳过这段解析。
            var needReasoning = model.Thinking && model.IncludeReasoningInRequest;
            var fallback = CallUpstreamStream(provider, model, oaReq, chunk =>
            {
                // 各适配器已将上游响应归一化为 OpenAI 形状 SSE 块，直接中继给 OpenAI 客户端即可
                if (req.stream)
                    sse.Append("data: ").Append(chunk).Append("\n\n");
                else
                    acc.Consume(chunk);

                // 只在"流式 + 需要推理缓存"时解析：流式分支未走 acc.Consume，必须在此抽取；
                // 非流式分支 acc.Consume 已解析同一块并累积 reasoning_content，用它即可，避免每块二次反序列化。
                if (needReasoning && req.stream)
                {
                    try
                    {
                        var c = JsonHelper.ToJsonEntity<OpenAiChunk>(chunk);
                        var rc = c?.choices != null && c.choices.Count > 0 ? c.choices[0].delta?.reasoning_content : null;
                        if (!String.IsNullOrEmpty(rc)) reasoning.Append(rc);
                    }
                    catch { /* 单块解析失败不影响主流程 */ }
                }
            });

            if (fallback != null)
            {
                // 上游未用 SSE（返回单 JSON）：该 JSON 本身即合法 OpenAI 非流式响应，原样返回
                UsageStats.Instance.RecordSuccess(model.Id, 0, 0);
                SetDiagnosticHeaders(ctx, requestedModel, model, provider, provider.ApiMode);
                WriteRaw(ctx, fallback, HttpStatusCode.OK);
                return;
            }

            if (req.stream)
            {
                sse.Append("data: [DONE]\n\n");
                SetDiagnosticHeaders(ctx, requestedModel, model, provider, provider.ApiMode);
                WriteSse(ctx, sse.ToString());
            }
            else
            {
                // 非流式：把累积的 OpenAI 块聚合成单个响应 JSON
                var single = acc.BuildSingle();
                // 非流式推理由累加器在 Consume 时捕获，无需二次解析
                SetDiagnosticHeaders(ctx, requestedModel, model, provider, provider.ApiMode);
                WriteRaw(ctx, single, HttpStatusCode.OK);
            }
            // 关键修复：流式（VS Copilot 主流）与非流式都需记成功；流式累加器未聚合，token 记 0
            UsageStats.Instance.RecordSuccess(model.Id, acc.PromptTokens, acc.CompletionTokens);

            // P0-1：缓存本次推理，供后续多轮重注入，保持推理连贯
            // 流式取逐块抽取的 reasoning；非流式取累加器已累积的 ReasoningText。
            if (needReasoning)
            {
                var text = req.stream ? reasoning.ToString() : acc.ReasoningText;
                ReasoningCache.Store(storeKey, text);
            }
        }
        catch (Exception ex)
        {
            if (modelId != null) UsageStats.Instance.RecordError(modelId, ex.Message);
            WriteException(ctx, ex);
        }
    }

    /// <summary>
    /// OpenAI 旧式文本补全端点 <c>/v1/completions</c>（对齐 Ollama v0.40.20 新增的 OpenAI 兼容 completion 端点）。
    /// 把 prompt 转写为单轮聊天请求复用上游链路，响应翻译为 <c>text_completion</c>（非流式单 JSON / 流式 SSE + [DONE]）。
    /// </summary>
    private void HandleOpenAiCompletions(IHttpContext ctx)
    {
        String? modelId = null;
        String? requestedModel = null;
        try
        {
            var rawBody = ReadBody(ctx);
            var creq = JsonHelper.ToJsonEntity<OpenAiCompletionRequest>(rawBody)
                       ?? throw HubException.BadRequest("请求体无法解析为 OpenAI completion 请求");
            requestedModel = creq.model;
            var (model, provider) = ResolveRoute(creq.model);
            modelId = model.Id;

            // 真实 Ollama 透传：v0.40.20+ 原生支持 /v1/completions（旧版本 Ollama 会回 404，由上游原样返回）
            if (String.Equals(provider.ApiMode, "ollama", StringComparison.OrdinalIgnoreCase))
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                var upstream = _upstream.RelayAsync(provider, OllamaPassthroughPath(OllamaPassthrough.OpenAiCompletion), rawBody, cts.Token)
                                      .GetAwaiter().GetResult();
                UsageStats.Instance.RecordSuccess(model.Id, 0, 0);
                SetDiagnosticHeaders(ctx, requestedModel, model, provider, "ollama");
                if (creq.stream) WriteSse(ctx, upstream);
                else WriteRaw(ctx, upstream, HttpStatusCode.OK);
                return;
            }

            var chat = OpenAiCompletionAdapter.ToChatRequest(creq);
            var adapter = UpstreamAdapterFactory.Get(provider.ApiMode);
            var oaReq = adapter.BuildRequest(chat, model, forceStream: true);

            var completionId = "cmpl-" + Guid.NewGuid().ToString("N")[..24];
            var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var sse = new StringBuilder();
            var acc = new OpenAiAccumulator(model);

            var fallback = CallUpstreamStream(provider, model, oaReq, chunk =>
            {
                if (creq.stream)
                {
                    var line = OpenAiCompletionAdapter.FromChunk(chunk, completionId, created, requestedModel!);
                    if (line != null) sse.Append("data: ").Append(line).Append("\n\n");
                }
                else
                {
                    acc.Consume(chunk);
                }
            });

            if (fallback != null)
            {
                // 上游未用 SSE（少数网关）：ConvertNonStream 产物是 OpenAI chat 形状单 JSON，取正文/结束原因/用量转成补全响应
                var chatResp = JsonHelper.ToJsonEntity<OpenAiChatResponse>(fallback);
                var choice = chatResp?.choices != null && chatResp.choices.Count > 0 ? chatResp.choices[0] : null;
                var content = choice?.message?.content ?? "";
                var finish = choice?.finish_reason;
                var promptTokens = chatResp?.usage?.prompt_tokens ?? 0;
                var completionTokens = chatResp?.usage?.completion_tokens ?? 0;

                SetDiagnosticHeaders(ctx, requestedModel, model, provider, provider.ApiMode);
                if (creq.stream)
                {
                    var body = new StringBuilder();
                    body.Append("data: ").Append(OpenAiCompletionAdapter.ChunkJson(completionId, created, requestedModel!, content, finish)).Append("\n\n");
                    body.Append("data: [DONE]\n\n");
                    WriteSse(ctx, body.ToString());
                }
                else
                {
                    WriteRaw(ctx, OpenAiCompletionAdapter.BuildResponse(completionId, created, requestedModel!, content, finish, promptTokens, completionTokens), HttpStatusCode.OK);
                }
                UsageStats.Instance.RecordSuccess(model.Id, promptTokens, completionTokens);
                return;
            }

            SetDiagnosticHeaders(ctx, requestedModel, model, provider, provider.ApiMode);
            if (creq.stream)
            {
                sse.Append("data: [DONE]\n\n");
                WriteSse(ctx, sse.ToString());
            }
            else
            {
                WriteRaw(ctx, OpenAiCompletionAdapter.BuildResponse(completionId, created, requestedModel!, acc.ContentText, acc.FinishReason, acc.PromptTokens, acc.CompletionTokens), HttpStatusCode.OK);
            }
            // 流式未聚合 token（与 /v1/chat/completions 一致记 0），非流式取累加器统计
            UsageStats.Instance.RecordSuccess(model.Id, acc.PromptTokens, acc.CompletionTokens);
        }
        catch (Exception ex)
        {
            if (modelId != null) UsageStats.Instance.RecordError(modelId, ex.Message);
            WriteException(ctx, ex);
        }
    }

    private void HandleOpenAiModels(IHttpContext ctx)
    {
        var data = new List<Object>();
        foreach (var m in ModelRegistry.Instance.Models)
        {
            data.Add(new Dictionary<String, Object?>
            {
                ["id"] = m.Id,
                ["object"] = "model",
                ["owned_by"] = m.OwnedBy ?? m.Family ?? "ollamahub",
                ["created"] = 0,
            });
        }
        var resp = new Dictionary<String, Object?> { ["object"] = "list", ["data"] = data.ToArray() };
        WriteJsonNoCharset(ctx, resp, HttpStatusCode.OK);
    }

    /// <summary>
    /// Anthropic Messages 兼容端点（Ollama 官方 2026 新增）。把请求翻译为内部 chat 链路，
    /// 响应再翻译回 Anthropic JSON / SSE；各上游协议仍由 <see cref="UpstreamAdapterFactory"/> 处理。
    /// </summary>
    private void HandleAnthropicMessages(IHttpContext ctx)
    {
        String? modelId = null;
        try
        {
            var rawBody = ReadBody(ctx);
            var parsed = _anthropicInbound.Parse(rawBody);
            var (model, provider) = ResolveRoute(parsed.Model);
            modelId = model.Id;

            // 真实 Ollama 原生支持 /v1/messages：原样透传，保留其 SSE 事件与工具块语义。
            if (String.Equals(provider.ApiMode, "ollama", StringComparison.OrdinalIgnoreCase))
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                var upstream = _upstream.RelayAsync(provider, OllamaPassthroughPath(OllamaPassthrough.Messages), rawBody, cts.Token).GetAwaiter().GetResult();
                UsageStats.Instance.RecordSuccess(model.Id, 0, 0);
                SetDiagnosticHeaders(ctx, parsed.Model, model, provider, "ollama");
                if (parsed.Stream) WriteSse(ctx, upstream);
                else WriteRaw(ctx, upstream, HttpStatusCode.OK);
                return;
            }

            var chat = parsed.Chat;
            var storeKey = ReasoningCache.ComputeKey(chat.messages, chat.messages.Count);
            if (model.Thinking && model.IncludeReasoningInRequest)
                ReasoningCache.Inject(chat.messages);

            var adapter = UpstreamAdapterFactory.Get(provider.ApiMode);
            var oaReq = adapter.BuildRequest(chat, model, forceStream: true);
            var acc = new OllamaStreamTranslator(model, forGenerate: false);
            var frames = new StringBuilder();
            var fallback = CallUpstreamStream(provider, model, oaReq, chunk =>
            {
                var frame = acc.Consume(chunk);
                // P-4：非流式只累积内容，不拼接中间帧（ToResponse 用 acc.Finalize()）
                if (parsed.Stream) frames.Append(frame).Append('\n');
            });

            SetDiagnosticHeaders(ctx, parsed.Model, model, provider, provider.ApiMode);
            if (fallback != null)
            {
                // 上游未用 SSE（少数网关）：转一次非流式帧再翻译，仍满足 Anthropic 响应形状。
                var oaLike = adapter.ConvertNonStream(fallback, model);
                var ollama = OpenAiAdapter.ToOllamaNdJson(oaLike, model);
                var lastFrame = ollama.Split('\n').LastOrDefault(l => !String.IsNullOrWhiteSpace(l)) ?? "";
                if (parsed.Stream) WriteSse(ctx, _anthropicInbound.ToStreamEvents(new[] { lastFrame }, parsed.Model));
                else WriteRaw(ctx, _anthropicInbound.ToResponse(lastFrame, parsed.Model), HttpStatusCode.OK);
                UsageStats.Instance.RecordSuccess(model.Id, 0, 0);
                return;
            }

            if (parsed.Stream)
            {
                frames.Append(acc.Finalize(false)).Append('\n');
                WriteSse(ctx, _anthropicInbound.ToStreamEvents(frames.ToString().Split('\n'), parsed.Model));
            }
            else
            {
                WriteRaw(ctx, _anthropicInbound.ToResponse(acc.Finalize(), parsed.Model), HttpStatusCode.OK);
            }

            var usage = acc.Usage;
            UsageStats.Instance.RecordSuccess(model.Id, usage.Prompt, usage.Completion);
            if (model.Thinking && model.IncludeReasoningInRequest)
                ReasoningCache.Store(storeKey, acc.ThinkingText);
        }
        catch (Exception ex)
        {
            var status = ex is HubException he ? he.StatusCode : HttpStatusCode.InternalServerError;
            if ((Int32)status is >= 400 and < 500) XTrace.WriteLine("[Anthropic] {0}", ex.Message);
            else XTrace.WriteException(ex);
            WriteAnthropicError(ctx, status, ex.Message);
        }
    }

    /// <summary>把 OpenAI chat 请求转换为 Ollama chat 请求形状（供适配器构造上游请求）。</summary>
    private static OllamaChatRequest ToOllamaRequest(OpenAiChatRequest req)
    {
        var ollama = new OllamaChatRequest { model = req.model, stream = req.stream };
        foreach (var m in req.messages)
        {
            ollama.messages.Add(new OllamaMessage
            {
                role = m.role,
                content = m.content,
                tool_calls = m.tool_calls,
                // 透传入站 tool_call_id（OpenAI 兼容端点要求 tool 消息必须携带，否则上游 400）
                tool_call_id = m.tool_call_id,
                // 保留客户端回传的推理内容（若有），避免多轮时推理上下文丢失
                thinking = m.reasoning_content,
            });
        }
        var opts = new Dictionary<String, Object>();
        if (req.temperature != null) opts["temperature"] = req.temperature.Value;
        if (req.top_p != null) opts["top_p"] = req.top_p.Value;
        if (req.max_tokens != null) opts["max_tokens"] = req.max_tokens.Value;
        if (opts.Count > 0) ollama.options = opts;
        ollama.tools = req.tools;
        ollama.tool_choice = req.tool_choice;
        ollama.stream_options = req.stream_options;
        return ollama;
    }

    /// <summary>以 text/event-stream 写出 SSE 响应体（OpenAI 兼容流式）。</summary>
    private static void WriteSse(IHttpContext ctx, String text)
    {
        ctx.Response.StatusCode = HttpStatusCode.OK;
        ctx.Response.ContentType = "text/event-stream";
        var bytes = Encoding.UTF8.GetBytes(text);
        ctx.Response.Body = new ArrayPacket(bytes, 0, bytes.Length);
    }

    private void HandleStatus(IHttpContext ctx)
    {
        var snapshot = UsageStats.Instance.Snapshot();
        var models = new List<Object>();
        foreach (var m in ModelRegistry.Instance.Models)
        {
            snapshot.TryGetValue(m.Id, out var st);
            models.Add(new Dictionary<String, Object>
            {
                ["id"] = m.Id,
                ["displayName"] = m.DisplayName ?? m.Id,
                ["family"] = m.Family ?? "",
                ["provider"] = m.Provider ?? m.OwnedBy ?? "",
                ["tools"] = m.Tools,
                ["vision"] = m.Vision,
                ["thinking"] = m.Thinking,
                ["requests"] = st?.Requests ?? 0,
                ["errors"] = st?.Errors ?? 0,
                ["promptTokens"] = st?.PromptTokens ?? 0,
                ["completionTokens"] = st?.CompletionTokens ?? 0,
                ["lastError"] = st?.LastError ?? "",
            });
        }

        var providers = new List<Object>();
        foreach (var p in ModelRegistry.Instance.Providers.Values)
        {
            var hasKey = !String.IsNullOrEmpty(SecretProtector.Resolve(p));
            providers.Add(new Dictionary<String, Object>
            {
                ["id"] = p.Id,
                ["name"] = p.Name ?? p.Id,
                ["apiMode"] = p.ApiMode,
                ["baseUrl"] = p.BaseUrl,
                ["hasKey"] = hasKey,
            });
        }

        var status = new Dictionary<String, Object>
        {
            ["name"] = "NewLife.OllamaHub",
            ["version"] = typeof(OllamaHttpServer).Assembly.GetName().Version?.ToString() ?? "?",
            ["uptimeSeconds"] = (Int64)(DateTime.UtcNow - _startedAt).TotalSeconds,
            ["listeners"] = new Object[]
            {
                ListenerStatus("local", "http", _settings.Local, _local),
                ListenerStatus("lanHttp", "http", _settings.LanHttp, _lanHttp),
                ListenerStatus("lanHttps", "https", _settings.LanHttps, _https),
            },
            ["aggregateLocalOllama"] = _settings.AggregateLocalOllama,
            ["models"] = models.ToArray(),
            ["providers"] = providers.ToArray(),
            ["totalRequests"] = snapshot.Values.Sum(e => e.Requests),
            ["totalErrors"] = snapshot.Values.Sum(e => e.Errors),
        };
        WriteJsonNoCharset(ctx, status, HttpStatusCode.OK);
    }

    /// <summary>构造单个监听的状态块（供 /api/status 输出）。</summary>
    private static Dictionary<String, Object> ListenerStatus(String name, String scheme, HttpListenerOptions opts, BoundListener? bound)
    {
        return new Dictionary<String, Object>
        {
            ["name"] = name,
            ["scheme"] = scheme,
            ["enabled"] = opts.Enabled,
            ["url"] = opts.ResolveUrl(scheme),
            ["bound"] = bound?.Server != null,
        };
    }

    private void HandleAdmin(IHttpContext ctx)
    {
        var html = AdminPanel.Html;
        ctx.Response.StatusCode = HttpStatusCode.OK;
        ctx.Response.ContentType = "text/html; charset=utf-8";
        var bytes = Encoding.UTF8.GetBytes(html);
        ctx.Response.Body = new ArrayPacket(bytes, 0, bytes.Length);
    }

    // ---- 内部工具 ----

    /// <summary>
    /// 把配置 URL 中的主机名解析为监听 IP。
    /// localhost / 空 → 127.0.0.1；0.0.0.0 / + / * → 全网卡；其余按 IP 字面量解析。
    /// </summary>
    /// <param name="host">配置 URL 的主机部分。</param>
    /// <returns>用于绑定的 IP 地址。</returns>
    private static IPAddress ResolveBindAddress(String host)
    {
        if (String.IsNullOrEmpty(host)) return IPAddress.Loopback;

        if (String.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return IPAddress.Loopback;
        if (host == "0.0.0.0" || host == "+" || host == "*") return IPAddress.Any;

        // 非法主机名不静默降级为全网卡（那样会意外放开访问面），而是回落到最安全的回环
        return IPAddress.TryParse(host, out var ip) ? ip : IPAddress.Loopback;
    }

    /// <summary>按模型名解析出模型与其归属供应商，失败时抛出带状态码的异常。</summary>
    private static (ModelOptions Model, ProviderOptions Provider) ResolveRoute(String modelId)
    {
        if (String.IsNullOrEmpty(modelId)) throw HubException.BadRequest("缺少 model 字段");

        var model = ModelRegistry.Instance.GetModel(modelId)
                    ?? throw HubException.NotFound($"未知模型：{modelId}");
        var provider = ModelRegistry.Instance.GetProvider(model)
                       ?? throw HubException.NotFound($"模型 {modelId} 找不到归属供应商");

        return (model, provider);
    }

    /// <summary>流式：增量读上游 SSE 并逐块回调；返回 null 表示已按 SSE 发帧，否则返回未用 SSE 的原始响应体（降级用）。</summary>
    private String? CallUpstreamStream(ProviderOptions provider, ModelOptions model, String oaReqJson, Action<String> onChunk)
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(5));
        return _upstream.StreamChatAsync(provider, model, oaReqJson, onChunk, cts.Token).GetAwaiter().GetResult();
    }

    /// <summary>真实 Ollama 透传：原样把请求体转发给上游 /api/chat，返回其原始响应文本（NDJSON）供中继。</summary>
    private String CallUpstreamRaw(ProviderOptions provider, String rawBody)
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(5));
        return _upstream.ChatAsync(provider, new ModelOptions(), rawBody, cts.Token).GetAwaiter().GetResult();
    }

    /// <summary>
    /// 真实 Ollama /api/generate 透传：原样把 generate 请求体转发给上游 /api/generate。
    /// 与 <see cref="CallUpstreamRaw"/> 的区别仅在相对路径（generate vs chat），
    /// 故复用通用的 <see cref="UpstreamClient.RelayAsync"/>（原始路径中继，不做协议转换）。
    /// </summary>
    private String CallUpstreamGenerateRaw(ProviderOptions provider, String rawBody)
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(5));
        return _upstream.RelayAsync(provider, OllamaPassthroughPath(OllamaPassthrough.Generate), rawBody, cts.Token).GetAwaiter().GetResult();
    }

    /// <summary>按异常类型映射 HTTP 状态码并写出错误响应。</summary>
    private static void WriteException(IHttpContext ctx, Exception ex)
    {
        // HubException 自带语义状态码；其余未预期异常统一 500
        var status = ex is HubException he ? he.StatusCode : HttpStatusCode.InternalServerError;

        // 4xx 属客户端可预期错误（Copilot 会主动探测未注册模型），只记一行避免刷屏；
        // 5xx 才是需要排查的服务端/上游故障，保留完整堆栈
        if ((Int32)status is >= 400 and < 500)
            XTrace.WriteLine("[{0}] {1}", (Int32)status, ex.Message);
        else
            XTrace.WriteException(ex);

        WriteError(ctx, status, ex.Message);
    }

    /// <summary>真实 Ollama 透传目标类型（路径选择的唯一事实源，便于自检覆盖 HTTP 层盲区）。</summary>
    internal enum OllamaPassthrough { Chat, Generate, OpenAiChat, OpenAiCompletion, Messages }

    /// <summary>
    /// 按透传类型返回上游相对路径（纯函数，可单测）。
    /// 守护 B-1（generate 必须走 /api/generate，绝不能误用 /api/chat）与 B-6 的路径分流。
    /// </summary>
    internal static String OllamaPassthroughPath(OllamaPassthrough kind) => kind switch
    {
        OllamaPassthrough.Chat => "/api/chat",
        OllamaPassthrough.Generate => "/api/generate",
        OllamaPassthrough.OpenAiChat => "/v1/chat/completions",
        OllamaPassthrough.OpenAiCompletion => "/v1/completions",
        OllamaPassthrough.Messages => "/v1/messages",
        _ => "/api/chat",
    };

    /// <summary>读取请求体文本（UTF-8）。</summary>
    private static String ReadBody(IHttpContext ctx)
    {
        var body = ctx.Request.Body;
        if (body == null || body.Length == 0) return "";
        if (body.TryGetArray(out var seg) && seg.Array != null)
            return Encoding.UTF8.GetString(seg.Array, seg.Offset, seg.Count);
        return Encoding.UTF8.GetString(body.GetSpan());
    }

    /// <summary>以 application/json 写入原始文本响应体。</summary>
    private static void WriteRaw(IHttpContext ctx, String text, HttpStatusCode status)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        var bytes = Encoding.UTF8.GetBytes(text);
        ctx.Response.Body = new ArrayPacket(bytes, 0, bytes.Length);
    }

    /// <summary>
    /// 以 application/json（不含 charset）写出 JSON 对象。
    /// 注意：不能用 HttpContextExtensions.WriteJson——它会附加 "; charset=utf-8"。
    /// Copilot 的 Ollama 客户端对带 charset 的 Content-Type 可能直接返回 415，
    /// 因此所有端点统一发干净的 application/json（与真实 Ollama 一致）。
    /// </summary>
    private static void WriteJsonNoCharset(IHttpContext ctx, Object obj, HttpStatusCode status)
    {
        WriteRaw(ctx, JsonHelper.ToJson(obj), status);
    }

    /// <summary>写入 Ollama 风格错误响应（{"error":"..."}）。</summary>
    private static void WriteError(IHttpContext ctx, HttpStatusCode status, String message)
    {
        WriteRaw(ctx, JsonHelper.ToJson(new OllamaErrorResponse { error = message }), status);
    }

    /// <summary>写入 Anthropic 风格错误响应；Claude 系客户端只识别 type=error 结构。</summary>
    private static void WriteAnthropicError(IHttpContext ctx, HttpStatusCode status, String message)
    {
        var error = new Dictionary<String, Object?>
        {
            ["type"] = "error",
            ["error"] = new Dictionary<String, Object?>
            {
                ["type"] = status == HttpStatusCode.BadRequest ? "invalid_request_error" : "api_error",
                ["message"] = message,
            },
        };
        WriteRaw(ctx, JsonHelper.ToJson(error), status);
    }

    /// <summary>
    /// 写入诊断响应头（P0-2）。必须在设置响应体 <c>Body</c> 之前调用，
    /// 因为 NewLife.Http 为单发响应模型：响应头随 Body 一并构建发出。
    /// 这些头用于调试代理链路（请求的模型 / 实际解析到的模型 / 供应商 / 上游模式）。
    /// </summary>
    /// <param name="ctx">当前 HTTP 上下文。</param>
    /// <param name="requestedModel">客户端最初请求的模型名（可能未注册）。</param>
    /// <param name="model">实际解析到的模型配置。</param>
    /// <param name="provider">实际解析到的供应商。</param>
    /// <param name="upstreamMode">上游适配模式（openai / anthropic / gemini / ollama）。</param>
    private static void SetDiagnosticHeaders(IHttpContext ctx, String? requestedModel, ModelOptions model, ProviderOptions provider, String upstreamMode)
    {
        ctx.Response["X-Proxy-Requested-Model"] = requestedModel ?? "";
        ctx.Response["X-Proxy-Resolved-Model"] = model.Id ?? "";
        ctx.Response["X-Proxy-Provider"] = provider.Id ?? "";
        ctx.Response["X-Proxy-Upstream-Mode"] = upstreamMode ?? "";
    }
}
