using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using FluentAssertions;
using SelfClaw.AgentContracts.Runtime.Dtos;
using SelfClaw.AgentCore.Runtime.Implementations;
using SelfClaw.Application;
using SelfClaw.Core.Options;
using SelfClaw.Desktop.Composition;
using SelfClaw.Infrastructure;
using SelfClaw.LlmProvider.Client.Abstractions;
using SelfClaw.Platform.Windows;
using SelfClaw.Presentation;

namespace SelfClaw.Tests.Architecture;

/// <summary>
/// CI gate enforcing the five-layer host dependency boundaries, standalone kernel isolation,
/// net10.0 TFM purity, external package whitelists, and InternalsVisibleTo hygiene via reflection.
/// </summary>
public sealed class AssemblyDependencyGuardTests
{
    private static readonly Assembly LlmProviderAssembly = typeof(ILlmClientFactory).Assembly;
    private static readonly Assembly AgentContractsAssembly = typeof(AgentInput).Assembly;
    private static readonly Assembly AgentCoreAssembly = typeof(AgentLoop).Assembly;
    private static readonly Assembly CoreAssembly = typeof(StoragePaths).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(ServiceCollectionExtensions).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(ApplicationServiceCollectionExtensions).Assembly;
    private static readonly Assembly PresentationAssembly = typeof(PresentationServiceCollectionExtensions).Assembly;
    private static readonly Assembly PlatformWindowsAssembly = typeof(WindowsPlatformServiceCollectionExtensions).Assembly;
    private static readonly Assembly DesktopAssembly = typeof(DesktopServiceRegistration).Assembly;

    [Fact]
    public void Standalone_kernels_enforce_pure_net10_and_zero_host_coupling()
    {
        AssertPureNet10(LlmProviderAssembly);
        AssertPureNet10(AgentContractsAssembly);
        AssertPureNet10(AgentCoreAssembly);

        var llmReferences = GetReferencedAssemblyNames(LlmProviderAssembly);
        llmReferences.Should().NotContain(name => name.StartsWith("SelfClaw.", StringComparison.OrdinalIgnoreCase));
        AssertDoesNotReferenceAnyPrefix(
            llmReferences,
            "Microsoft.Data.Sqlite",
            "TickerQ",
            "System.Windows",
            "PresentationCore",
            "PresentationFramework",
            "WindowsBase",
            "Microsoft.Web.WebView2",
            "System.Security.Cryptography.ProtectedData",
            "Microsoft.Win32.Registry",
            "CommunityToolkit.WinUI.Notifications");

        var contractsReferences = GetReferencedAssemblyNames(AgentContractsAssembly);
        contractsReferences.Should().NotContain(name => name.StartsWith("SelfClaw.", StringComparison.OrdinalIgnoreCase));
        contractsReferences.Should().OnlyContain(name =>
            IsBclReference(name)
            || name.Equals("Microsoft.Extensions.AI.Abstractions", StringComparison.OrdinalIgnoreCase));

        var agentCoreReferences = GetReferencedAssemblyNames(AgentCoreAssembly);
        agentCoreReferences.Should().Contain("SelfClaw.AgentContracts");
        agentCoreReferences.Should().OnlyContain(name =>
            IsBclReference(name)
            || name.Equals("SelfClaw.AgentContracts", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Microsoft.Extensions.AI.Abstractions", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Core_references_no_other_SelfClaw_projects_and_no_unauthorized_packages()
    {
        AssertPureNet10(CoreAssembly);

        var references = GetReferencedAssemblyNames(CoreAssembly);
        references.Should().NotContain(name => name.StartsWith("SelfClaw.", StringComparison.OrdinalIgnoreCase));
        references.Should().OnlyContain(name => IsBclReference(name));
    }

    [Fact]
    public void Application_enforces_strict_package_whitelist_and_layer_boundaries()
    {
        AssertPureNet10(ApplicationAssembly);

        var references = GetReferencedAssemblyNames(ApplicationAssembly);
        references.Should().Contain("SelfClaw.Core");
        references.Should().OnlyContain(name =>
            IsBclReference(name)
            || name.Equals("SelfClaw.Core", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Microsoft.Extensions.DependencyInjection.Abstractions", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Microsoft.Extensions.Hosting.Abstractions", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Microsoft.Extensions.Logging.Abstractions", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Presentation_enforces_strict_package_whitelist_and_ui_framework_isolation()
    {
        AssertPureNet10(PresentationAssembly);

        var references = GetReferencedAssemblyNames(PresentationAssembly);
        references.Should().Contain("SelfClaw.Core");
        references.Should().Contain("SelfClaw.Application");
        references.Should().OnlyContain(name =>
            IsBclReference(name)
            || name.Equals("SelfClaw.Core", StringComparison.OrdinalIgnoreCase)
            || name.Equals("SelfClaw.Application", StringComparison.OrdinalIgnoreCase)
            || name.Equals("CommunityToolkit.Mvvm", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Microsoft.Extensions.DependencyInjection.Abstractions", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Microsoft.Extensions.Logging.Abstractions", StringComparison.OrdinalIgnoreCase));

        // Guard against System.Text.Json wire-budget re-introduction in ActivityPanelProjection.
        var projectionRefs = typeof(SelfClaw.Presentation.Activities.ActivityPanelProjection)
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .SelectMany(method => method.GetParameters().Select(parameter => parameter.ParameterType).Append(method.ReturnType))
            .Concat(typeof(SelfClaw.Presentation.Activities.ActivityPanelProjection)
                .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                .Select(field => field.FieldType));
        projectionRefs.Should().NotContain(type =>
            type.Namespace != null && type.Namespace.StartsWith("System.Text.Json", StringComparison.Ordinal));
    }

    [Fact]
    public void Infrastructure_targets_net10_and_forbids_upper_layers_and_windows_ui_packages()
    {
        AssertPureNet10(InfrastructureAssembly);

        var references = GetReferencedAssemblyNames(InfrastructureAssembly);
        references.Should().Contain("SelfClaw.Core");
        AssertDoesNotReferenceAnyPrefix(
            references,
            "SelfClaw.Application",
            "SelfClaw.Presentation",
            "SelfClaw.Platform",
            "SelfClaw.Desktop",
            "System.Security.Cryptography.ProtectedData",
            "Microsoft.Win32.Registry",
            "CommunityToolkit.WinUI.Notifications",
            "System.Windows",
            "PresentationCore",
            "PresentationFramework",
            "WindowsBase",
            "Microsoft.Web.WebView2");
    }

    [Fact]
    public void Platform_Windows_targets_windows10_sdk_without_wpf_or_webview2()
    {
        var targetPlatform = PlatformWindowsAssembly
            .GetCustomAttributes<TargetPlatformAttribute>()
            .SingleOrDefault()?.PlatformName;
        targetPlatform.Should().Be("Windows10.0.19041.0");

        var references = GetReferencedAssemblyNames(PlatformWindowsAssembly);
        references.Should().Contain("SelfClaw.Core");
        references.Should().Contain("System.Security.Cryptography.ProtectedData");
        AssertDoesNotReferenceAnyPrefix(
            references,
            allowProtectedData: true,
            "SelfClaw.Infrastructure",
            "SelfClaw.Application",
            "SelfClaw.Presentation",
            "SelfClaw.Desktop",
            "PresentationCore",
            "PresentationFramework",
            "WindowsBase",
            "System.Windows",
            "Microsoft.Web.WebView2",
            "TickerQ",
            "Microsoft.Data.Sqlite",
            "Microsoft.Extensions.AI");
    }

    [Fact]
    public void Desktop_shell_does_not_directly_reference_migrated_scheduler_or_winui_toast_packages()
    {
        var references = GetReferencedAssemblyNames(DesktopAssembly);
        AssertDoesNotReferenceAnyPrefix(
            references,
            allowProtectedData: true,
            allowWebView2: true,
            "TickerQ",
            "CommunityToolkit.WinUI.Notifications",
            "Microsoft.Data.Sqlite");
    }

    [Fact]
    public void All_assemblies_only_grant_InternalsVisibleTo_to_SelfClaw_Tests()
    {
        var assemblies = new[]
        {
            LlmProviderAssembly,
            AgentContractsAssembly,
            AgentCoreAssembly,
            CoreAssembly,
            InfrastructureAssembly,
            ApplicationAssembly,
            PresentationAssembly,
            PlatformWindowsAssembly,
            DesktopAssembly
        };

        foreach (var assembly in assemblies)
        {
            var friends = assembly
                .GetCustomAttributes<InternalsVisibleToAttribute>()
                .Select(attribute => attribute.AssemblyName)
                .ToArray();
            friends.Should().OnlyContain(
                friend => string.Equals(friend, "SelfClaw.Tests", StringComparison.Ordinal),
                because: $"{assembly.GetName().Name} must not expose internals to non-test assemblies");
        }
    }

    private static bool IsBclReference(string name)
        => (name.Equals("System.Runtime", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
            || name.Equals("netstandard", StringComparison.OrdinalIgnoreCase))
           && !name.StartsWith("System.Windows", StringComparison.OrdinalIgnoreCase)
           && !name.StartsWith("System.Drawing.Common", StringComparison.OrdinalIgnoreCase)
           && !name.Contains("ProtectedData", StringComparison.OrdinalIgnoreCase);

    private static void AssertPureNet10(Assembly assembly)
    {
        var targetFramework = assembly
            .GetCustomAttributes<TargetFrameworkAttribute>()
            .Single()
            .FrameworkName;
        targetFramework.Should().Be(".NETCoreApp,Version=v10.0");

        assembly.GetCustomAttributes<TargetPlatformAttribute>().Should().BeEmpty(
            because: $"{assembly.GetName().Name} must remain platform-neutral net10.0");
    }

    private static string[] GetReferencedAssemblyNames(Assembly assembly)
        => assembly
            .GetReferencedAssemblies()
            .Select(name => name.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .ToArray();

    private static void AssertDoesNotReferenceAnyPrefix(string[] references, params string[] forbiddenPrefixes)
        => AssertDoesNotReferenceAnyPrefix(references, allowProtectedData: false, allowWebView2: false, forbiddenPrefixes);

    private static void AssertDoesNotReferenceAnyPrefix(
        string[] references,
        bool allowProtectedData,
        params string[] forbiddenPrefixes)
        => AssertDoesNotReferenceAnyPrefix(references, allowProtectedData, allowWebView2: false, forbiddenPrefixes);

    private static void AssertDoesNotReferenceAnyPrefix(
        string[] references,
        bool allowProtectedData,
        bool allowWebView2,
        params string[] forbiddenPrefixes)
    {
        foreach (var prefix in forbiddenPrefixes)
        {
            references.Should().NotContain(
                name => name.Equals(prefix, StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase),
                because: $"dependency on '{prefix}' is forbidden by the host layer contract");
        }

        references.Should().NotContain(
            name => (!allowWebView2 && name.Contains("WebView2", StringComparison.OrdinalIgnoreCase))
                    || (!allowProtectedData && name.Contains("ProtectedData", StringComparison.OrdinalIgnoreCase)),
            because: "WebView2 and ProtectedData are forbidden outside their designated layers");
    }
}
