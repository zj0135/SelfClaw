using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using FluentAssertions;
using SelfClaw.Application;
using SelfClaw.Core.Options;
using SelfClaw.Desktop.Composition;
using SelfClaw.Infrastructure;
using SelfClaw.Platform.Windows;
using SelfClaw.Presentation;

namespace SelfClaw.Tests.Architecture;

/// <summary>
/// CI gate enforcing the five-layer host dependency boundaries, net10.0 TFM purity,
/// external package restrictions, and InternalsVisibleTo hygiene via assembly reflection.
/// </summary>
public sealed class AssemblyDependencyGuardTests
{
    private static readonly Assembly CoreAssembly = typeof(StoragePaths).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(ServiceCollectionExtensions).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(ApplicationServiceCollectionExtensions).Assembly;
    private static readonly Assembly PresentationAssembly = typeof(PresentationServiceCollectionExtensions).Assembly;
    private static readonly Assembly PlatformWindowsAssembly = typeof(WindowsPlatformServiceCollectionExtensions).Assembly;
    private static readonly Assembly DesktopAssembly = typeof(DesktopServiceRegistration).Assembly;

    [Fact]
    public void Core_references_no_other_SelfClaw_projects_and_no_unauthorized_packages()
    {
        AssertPureNet10(CoreAssembly);

        var references = GetReferencedAssemblyNames(CoreAssembly);
        references.Should().NotContain(name => name.StartsWith("SelfClaw.", StringComparison.OrdinalIgnoreCase));
        references.Should().OnlyContain(name =>
            name.Equals("System.Runtime", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
            || name.Equals("netstandard", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Application_enforces_clean_layer_and_package_boundaries()
    {
        AssertPureNet10(ApplicationAssembly);

        var references = GetReferencedAssemblyNames(ApplicationAssembly);
        references.Should().Contain("SelfClaw.Core");
        AssertDoesNotReferenceAnyPrefix(
            references,
            "SelfClaw.Infrastructure",
            "SelfClaw.Presentation",
            "SelfClaw.Platform",
            "SelfClaw.Desktop",
            "SelfClaw.LlmProvider",
            "SelfClaw.AgentCore",
            "SelfClaw.AgentContracts",
            "TickerQ",
            "Microsoft.Data.Sqlite",
            "Microsoft.Extensions.AI",
            "System.Windows",
            "PresentationCore",
            "PresentationFramework",
            "WindowsBase",
            "Microsoft.Web.WebView2",
            "System.Security.Cryptography.ProtectedData",
            "Microsoft.Win32.Registry",
            "CommunityToolkit.WinUI.Notifications");
    }

    [Fact]
    public void Presentation_enforces_ui_framework_and_infrastructure_isolation()
    {
        AssertPureNet10(PresentationAssembly);

        var references = GetReferencedAssemblyNames(PresentationAssembly);
        references.Should().Contain("SelfClaw.Core");
        references.Should().Contain("SelfClaw.Application");
        AssertDoesNotReferenceAnyPrefix(
            references,
            "SelfClaw.Infrastructure",
            "SelfClaw.Platform",
            "SelfClaw.Desktop",
            "SelfClaw.LlmProvider",
            "SelfClaw.AgentCore",
            "SelfClaw.AgentContracts",
            "System.Windows",
            "PresentationCore",
            "PresentationFramework",
            "WindowsBase",
            "Microsoft.Web.WebView2",
            "TickerQ",
            "Microsoft.Data.Sqlite",
            "Microsoft.Extensions.AI",
            "System.Security.Cryptography.ProtectedData",
            "Microsoft.Win32.Registry",
            "CommunityToolkit.WinUI.Notifications");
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
    public void Host_assemblies_only_grant_InternalsVisibleTo_to_SelfClaw_Tests()
    {
        var assemblies = new[]
        {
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
        => AssertDoesNotReferenceAnyPrefix(references, allowProtectedData: false, forbiddenPrefixes);

    private static void AssertDoesNotReferenceAnyPrefix(
        string[] references,
        bool allowProtectedData,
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
            name => name.Contains("WebView2", StringComparison.OrdinalIgnoreCase)
                    || (!allowProtectedData && name.Contains("ProtectedData", StringComparison.OrdinalIgnoreCase)),
            because: "WebView2 and ProtectedData are forbidden outside their designated layers");
    }
}
