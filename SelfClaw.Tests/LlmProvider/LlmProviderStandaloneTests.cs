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
using SelfClaw.LlmProvider.Errors;
using FluentAssertions;

namespace SelfClaw.Tests.LlmProvider;

public sealed class LlmProviderStandaloneTests
{
    private static readonly Assembly ProviderAssembly = typeof(LlmClientFactory).Assembly;

    [Fact]
    public void 程序集不引用任何SelfClaw程序集()
    {
        ProviderAssembly.GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .Where(name => name.StartsWith("SelfClaw.", StringComparison.Ordinal))
            .Should()
            .BeEmpty();
    }

    [Fact]
    public void 程序集不引用持久化加密或宿主程序集()
    {
        string[] forbidden =
        [
            "Microsoft.Data.Sqlite",
            "System.Security.Cryptography.ProtectedData",
            "Microsoft.Extensions.Hosting",
            "Microsoft.Extensions.DependencyInjection",
            "Microsoft.Extensions.Configuration",
            "Microsoft.Web.WebView2",
            "Microsoft.ML.Tokenizers"
        ];

        ProviderAssembly.GetReferencedAssemblies()
            .Select(name => name.Name ?? string.Empty)
            .Should()
            .NotIntersectWith(forbidden);
    }

    [Fact]
    public void 目标框架不含Windows后缀()
    {
        var targetFramework = ProviderAssembly
            .GetCustomAttribute<System.Runtime.Versioning.TargetFrameworkAttribute>();
        targetFramework.Should().NotBeNull();
        targetFramework?.FrameworkName.Should().Be(".NETCoreApp,Version=v10.0");
        ProviderAssembly.GetCustomAttribute<System.Runtime.Versioning.TargetPlatformAttribute>().Should().BeNull();
    }

    [Fact]
    public void 默认工厂无需外部描述符即可使用内置提供商()
    {
        var factory = LlmClientFactory.CreateDefault();
        factory.ProviderDescriptors.Select(vendor => vendor.VendorId)
            .Should().BeEquivalentTo("openai", "anthropic", "deepseek");
        factory.CreateConnection("deepseek", "test-key").Endpoint
            .Should().Be(new Uri("https://api.deepseek.com/"));
    }
}
