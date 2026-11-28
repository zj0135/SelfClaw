using System.Reflection;
using SelfClaw.LlmProvider.Chat.Dtos;
using SelfClaw.LlmProvider.Chat.Implementations;
using SelfClaw.LlmProvider.Client.Abstractions;
using SelfClaw.LlmProvider.Client.Dtos;
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Parameters.Dtos;
using SelfClaw.LlmProvider.Parameters.Implementations;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Profiles.Implementations;
using SelfClaw.LlmProvider.Protocols.Abstractions;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Protocols.Implementations;
using SelfClaw.LlmProvider.Quirks.Abstractions;
using SelfClaw.LlmProvider.Quirks.Implementations;
using SelfClaw.LlmProvider.Transport.Implementations;
using SelfClaw.LlmProvider.Vendors.Dtos;
using SelfClaw.LlmProvider.Vendors.Implementations;
using SelfClaw.LlmProvider.Errors;
using FluentAssertions;

namespace SelfClaw.Tests.LlmProvider;

public sealed class LlmParameterTableTests
{
    private const string ThinkingTypePath = "$.thinking.type";
    private const string ReasoningEffortPath = "$.reasoning_effort";
    private const string ParallelToolCallsPath = "$.parallel_tool_calls";

    [Fact]
    public void 严格厂商在没有显式选项时不注入思考字段()
    {
        var parameters = TestVendors.Resolve(
            TestVendors.Strict,
            TestVendors.CreateModel());

        parameters.Should().NotContainKey(ThinkingTypePath);
    }

    [Fact]
    public void 网关厂商在没有配置时默认关闭思考()
    {
        var parameters = TestVendors.Resolve(
            TestVendors.Gateway,
            TestVendors.CreateModel());

        parameters[ThinkingTypePath].GetString().Should().Be("disabled");
    }

    [Fact]
    public void 网关厂商在有思考等级时打开思考()
    {
        var parameters = TestVendors.Resolve(
            TestVendors.Gateway,
            TestVendors.CreateModel(effort: "high"));

        parameters[ThinkingTypePath].GetString().Should().Be("enabled");
    }

    [Fact]
    public void 网关厂商的none等级映射成disabled()
    {
        var parameters = TestVendors.Resolve(
            TestVendors.Gateway,
            TestVendors.CreateModel(effort: "none"));

        parameters[ThinkingTypePath].GetString().Should().Be("disabled");
    }

    [Fact]
    public void 严格厂商即使有思考等级也不写非标准字段()
    {
        var parameters = TestVendors.Resolve(
            TestVendors.Strict,
            TestVendors.CreateModel(effort: "high"));

        parameters.Should().NotContainKey(ThinkingTypePath);
        parameters[ReasoningEffortPath].GetString().Should().Be("high");
    }

    [Fact]
    public void 缺少前序来源时使用选项袋()
    {
        var parameters = TestVendors.Resolve(
            TestVendors.Gateway,
            TestVendors.CreateModel(
                options: new() { ["thinking.type"] = "enabled" }));

        parameters[ThinkingTypePath].GetString().Should().Be("enabled");
    }

    [Fact]
    public void 来源链按声明顺序决定优先级()
    {
        var fallback = TestVendors.Resolve(
            TestVendors.Gateway,
            TestVendors.CreateModel(
                effort: null,
                options: new() { ["thinking.type"] = "enabled" }));
        fallback[ThinkingTypePath].GetString().Should().Be("enabled");

        // 有思考等级时，来源链里 reasoning.effort 先命中，写出口径来自映射。
        var byEffort = TestVendors.Resolve(
            TestVendors.Gateway,
            TestVendors.CreateModel(
                effort: "high",
                options: new() { ["thinking.type"] = "disabled" }));
        byEffort[ThinkingTypePath].GetString().Should().Be("enabled");
    }

    [Fact]
    public void 参数表可从选项袋读取推理等级()
    {
        var parameters = TestVendors.Resolve(
            TestVendors.Strict,
            TestVendors.CreateModel(
                options: new() { ["reasoning_effort"] = "low" }));

        parameters[ReasoningEffortPath].GetString().Should().Be("low");
    }

    [Fact]
    public void 布尔参数与推理等级独立求值()
    {
        var parameters = TestVendors.Resolve(
            TestVendors.Strict,
            TestVendors.CreateModel(
                effort: "high",
                options: new() { ["parallel_tool_calls"] = true, ["store"] = false }));

        parameters[ParallelToolCallsPath].GetBoolean().Should().BeTrue();
        parameters["$.store"].GetBoolean().Should().BeFalse();
    }

    [Fact]
    public void 未声明的选项键不会被写进请求()
    {
        var parameters = TestVendors.Resolve(
            TestVendors.Strict,
            TestVendors.CreateModel(
                options: new() { ["totally.unknown"] = "x" }));

        parameters.Should().NotContainKey("$.totally.unknown");
    }

    [Fact]
    public void 常量参数忽略来源链()
    {
        var vendor = new LlmVendorDescriptor(
            "const-vendor",
            "Const",
            new Uri("https://const.test/v1/"),
            new Dictionary<string, LlmVendorProtocol>(StringComparer.Ordinal)
            {
                [LlmProtocols.OpenAiChat] = new(
                [
                    new LlmVendorParameter(
                        "$.stream_options.include_usage",
                        LlmVendorValueType.Boolean,
                        ["option:ignored"],
                        Value: System.Text.Json.JsonSerializer.SerializeToElement(true))
                ])
            });

        var parameters = new LlmOptionResolver(TestVendors.CreateConnection("const-vendor"), TestVendors.CreateModel())
            .Resolve(vendor.Protocols[LlmProtocols.OpenAiChat].Parameters);

        parameters["$.stream_options.include_usage"].GetBoolean().Should().BeTrue();
    }
}
