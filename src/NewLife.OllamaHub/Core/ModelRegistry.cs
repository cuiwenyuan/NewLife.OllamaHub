using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NewLife.Log;
using NewLife.Serialization;
using NewLife.OllamaHub.Config;

namespace NewLife.OllamaHub.Core;

/// <summary>
/// 模型/供应商注册表：从程序目录 settings.json 加载配置，对外提供模型与供应商查询。
/// M1 实现基础加载与查询；聚合本机真实 Ollama 在 M2 扩展，热重载在 M4 扩展。
/// </summary>
public class ModelRegistry
{
    /// <summary>全局单例。</summary>
    public static ModelRegistry Instance { get; } = new();

    /// <summary>当前配置（Load 后生效）。</summary>
    public HubSettings Settings { get; private set; } = new();

    /// <summary>模型列表（来自配置）。</summary>
    public IList<ModelOptions> Models => Settings.Models;

    /// <summary>供应商字典（Id 不区分大小写）。</summary>
    public IDictionary<String, ProviderOptions> Providers { get; private set; } =
        new Dictionary<String, ProviderOptions>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 模型 Id 索引（P-5）。原 GetModel 用 List.Find 线性扫描，每个请求都要遍历 100+ 模型；
    /// 改为 Load/热重载时一次性建 O(1) 字典。模型 Id 大小写敏感（与真实 Ollama 一致），用 Ordinal。
    /// 重复 Id 时保留首个（与 List.Find 的"取第一个匹配"语义一致）。
    /// </summary>
    private IDictionary<String, ModelOptions> _modelIndex =
        new Dictionary<String, ModelOptions>(StringComparer.Ordinal);

    /// <summary>从程序目录下的 settings.json 加载配置。</summary>
    public void Load() => Load(Path.Combine(AppContext.BaseDirectory, "settings.json"));

    /// <summary>从指定路径的 settings.json 加载配置（便于自检用合成配置，避免依赖部署目录）。</summary>
    /// <param name="file">配置文件完整路径。</param>
    public void Load(String file)
    {
        if (!File.Exists(file))
        {
            XTrace.WriteLine("未找到 settings.json（{0}），使用空配置。可用 settings.sample.json 作为模板。", file);
            return;
        }

        try
        {
            // B-5：编辑器保存常"先截断再写入"，去抖回调可能恰好读到半截 JSON。
            // 短暂重试几次，避免本次变更因一次坏读而永久停在旧配置（除非真的连续失败）。
            var s = ReadWithRetry(file);
            if (s == null)
            {
                XTrace.WriteLine("settings.json 读取/解析失败（已重试），保留旧配置：{0}", file);
                return;
            }

            Settings = s;
            s.Normalize(); // 确保 Url 由 host/port 派生（缺省空串时）

            // P-5：重建模型索引与供应商字典（热重载同样走这里，索引随之刷新）
            var index = new Dictionary<String, ModelOptions>(StringComparer.Ordinal);
            foreach (var m in s.Models)
                if (!String.IsNullOrEmpty(m.Id) && !index.ContainsKey(m.Id)) index[m.Id] = m;
            _modelIndex = index;

            Providers = new Dictionary<String, ProviderOptions>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in s.Providers)
                if (!String.IsNullOrEmpty(p.Id)) Providers[p.Id] = p;

            // 聚合开关：未手动配置 ollama 供应商时，自动注册一个指向本机 Ollama 的供应商，
            // 使 /api/tags 能并入真实 Ollama 的模型列表（M3）。
            if (s.AggregateLocalOllama &&
                !Providers.Values.Any(p => String.Equals(p.ApiMode, "ollama", StringComparison.OrdinalIgnoreCase)))
            {
                var baseUrl = (s.LocalOllamaBaseUrl ?? "").TrimEnd('/');
                if (!String.IsNullOrEmpty(baseUrl))
                {
                    Providers["local-ollama"] = new ProviderOptions
                    {
                        Id = "local-ollama",
                        Name = "本机 Ollama",
                        BaseUrl = baseUrl,
                        ApiMode = "ollama",
                    };
                    XTrace.WriteLine("已按 aggregateLocalOllama 自动注册本地 Ollama 供应商：{0}", baseUrl);
                }
            }

            XTrace.WriteLine("已加载 {0} 个模型、{1} 个供应商（来自 {2}）", s.Models.Count, s.Providers.Count, file);
        }
        catch (Exception ex)
        {
            XTrace.WriteLine("加载 settings.json 失败：{0}", ex.Message);
        }
    }

    /// <summary>
    /// 带短重试的配置读取（B-5）。文件被编辑器"截断→写入"时，中途可能读到不完整 JSON；
    /// 解析失败或读异常时隔 120ms 重试，共 4 次，避免单次坏读导致热重载永久停在旧配置。
    /// </summary>
    private static HubSettings? ReadWithRetry(String file)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                var json = File.ReadAllText(file);
                if (!String.IsNullOrWhiteSpace(json))
                {
                    var s = JsonHelper.ToJsonEntity<HubSettings>(json);
                    if (s != null) return s;
                }
            }
            catch (IOException)
            {
                // 文件被占用（写入中），稍后重试
            }
            catch (Exception ex)
            {
                // JSON 格式错误（半截内容），稍后重试
                XTrace.WriteLine("settings.json 第 {0} 次读取失败：{1}", attempt + 1, ex.Message);
            }
            if (attempt < 3) System.Threading.Thread.Sleep(120);
        }
        return null;
    }

    /// <summary>按 Id 查询供应商。</summary>
    /// <param name="id">供应商 Id（不区分大小写）。</param>
    /// <returns>命中返回供应商，否则 null。</returns>
    public ProviderOptions? GetProvider(String? id) =>
        id != null && Providers.TryGetValue(id, out var p) ? p : null;

    /// <summary>按模型配置反查其归属供应商（Provider 优先，回退 OwnedBy）。</summary>
    /// <param name="model">模型配置（不可为 null）。</param>
    /// <returns>命中返回供应商，否则 null。</returns>
    public ProviderOptions? GetProvider(ModelOptions model) =>
        model == null ? null : GetProvider(model.Provider ?? model.OwnedBy);

    /// <summary>按 Id 查询模型（P-5：走 O(1) 索引，不再线性扫描）。</summary>
    /// <param name="id">模型 Id。</param>
    /// <returns>命中返回模型，否则 null。</returns>
    public ModelOptions? GetModel(String? id) =>
        id != null && _modelIndex.TryGetValue(id, out var m) ? m : null;
}
