using System.Text.Json;

namespace SelfClaw.LlmProvider.Parameters.Dtos;

/// <summary>
/// 一条厂商专有参数：把按来源链解析出的值写到请求体的某个 JSON 路径。
/// </summary>
/// <param name="Path">JSON 指针风格路径，例如 <c>$.thinking.type</c>。</param>
/// <param name="Type">写出去的 JSON 类型。</param>
/// <param name="Sources">来源链，按序求值，第一个有值的胜出。见 <see cref="LlmOptionResolver"/>。</param>
/// <param name="Map">值→写出口径；键 <c>*</c> 表示"任意非空值"。</param>
/// <param name="Value">常量值；非 null 时忽略 <see cref="Sources"/>。</param>
public sealed record LlmVendorParameter(
    string Path,
    LlmVendorValueType Type,
    IReadOnlyList<string>? Sources = null,
    IReadOnlyDictionary<string, string>? Map = null,
    JsonElement? Value = null);
