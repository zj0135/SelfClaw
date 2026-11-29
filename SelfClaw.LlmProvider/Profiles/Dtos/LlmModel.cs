
namespace SelfClaw.LlmProvider.Profiles.Dtos;

/// <summary>
/// 一个要用的模型：协议 + 模型 id + 这一回合的参数。宿主负责把所有配置来源解析到这些字段上。
/// </summary>
/// <param name="ModelId">发给 provider 的模型 id。</param>
/// <param name="Protocol">null 使用提供商对本次操作的默认协议；也可以显式选择内置或自注册引擎。</param>
/// <param name="Sampling">采样参数。</param>
/// <param name="Options">自由线参数袋，键名即参数表里 <c>option:&lt;key&gt;</c> 引用的键。</param>
/// <param name="ReasoningEffort">思考等级；null 表示不发送。</param>
/// <param name="Limits">模型能力上限。</param>
public sealed record LlmModel(
    string ModelId,
    string? Protocol = null,
    LlmSampling Sampling = default,
    IReadOnlyDictionary<string, System.Text.Json.JsonElement>? Options = null,
    string? ReasoningEffort = null,
    LlmModelLimits Limits = default);
