using System.Text;
using System.Text.Json;
using System.ClientModel.Primitives;

#pragma warning disable SCME0001

namespace SelfClaw.LlmProvider.Protocols.Implementations;

/// <summary>
/// 把参数表里的值写进 OpenAI SDK 的原始 JSON 请求体。这是厂商专有字段的通用落地方式：
/// 参数表说"写到哪、什么值"，这里只负责写。
/// </summary>
/// <remarks>
/// Patch 必须按 ref 传入；按值复制会丢掉对原始 SDK 请求对象的修改。
/// </remarks>
internal static class OpenAiRequestPatch
{
    internal static void Apply(
        ref JsonPatch patch,
        IReadOnlyDictionary<string, JsonElement> parameters)
    {
        foreach (var pair in parameters)
        {
            var key = Encoding.UTF8.GetBytes(pair.Key);
            switch (pair.Value.ValueKind)
            {
                case JsonValueKind.String:
                    patch.Set(key, pair.Value.GetString() ?? string.Empty);
                    break;
                case JsonValueKind.True:
                    patch.Set(key, true);
                    break;
                case JsonValueKind.False:
                    patch.Set(key, false);
                    break;
                case JsonValueKind.Number when pair.Value.TryGetInt64(out var integer):
                    patch.Set(key, integer);
                    break;
                case JsonValueKind.Number when pair.Value.TryGetDouble(out var real):
                    patch.Set(key, real);
                    break;
            }
        }
    }
}

#pragma warning restore SCME0001
