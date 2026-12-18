using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Desktop.WebView.Bridges;

namespace SelfClaw.Tests.Desktop.WebView.Bridges;

public sealed class AiProviderSettingsBridgeTests
{
    public static TheoryData<string, string, string> SupportedMessages => new()
    {
        { "ai-providers/get-state", "{}", "get-state" },
        { "ai-providers/list-model-configurations", "{}", "list-model-configurations" },
        { "ai-providers/save-model-configuration", "{\"configuration\":{\"model\":\"model\",\"name\":\"Model\",\"sampling\":{\"temperatureEnabled\":true,\"temperature\":0.3,\"topPEnabled\":false,\"topP\":0.9},\"reasoningEffort\":\"max\",\"priceCacheReadPerMTok\":0}}", "save-model-configuration" },
        { "ai-providers/delete-model-configuration", "{\"model\":\"model\"}", "delete-model-configuration" },
        { "ai-providers/save-provider", "{\"catalogId\":\"openai\",\"name\":\"OpenAI\",\"endpoint\":\"https://api.openai.com/v1/\",\"apiKey\":\"sk-test\"}", "save-provider" },
        { "ai-providers/set-provider-enabled", ProviderBooleanPayload(), "set-provider-enabled" },
        { "ai-providers/delete-provider", ProviderPayload(), "delete-provider" },
        { "ai-providers/fetch-models", ProviderPayload(), "fetch-models" },
        { "ai-providers/check", ProviderAndModelPayload(), "check" },
        { "ai-providers/upsert-model", UpsertModelPayload(), "upsert-model" },
        { "ai-providers/set-model-enabled", ModelBooleanPayload(), "set-model-enabled" },
        { "ai-providers/set-all-models-enabled", ProviderBooleanPayload(), "set-all-models-enabled" },
        { "ai-providers/delete-model", ModelPayload(), "delete-model" },
        { "ai-providers/set-default-model", DefaultModelPayload("desktop-default"), "set-default-model" },
        { "ai-providers/list-enabled-models", "{}", "list-enabled-models" },
    };

    [Theory]
    [MemberData(nameof(SupportedMessages))]
    public async Task TryHandleAsync_routes_every_supported_message_and_echoes_request_id(
        string type,
        string payloadJson,
        string expectedCall)
    {
        var service = new RecordingSettingsService();
        var bridge = new AiProviderSettingsBridge(service, service);
        using var document = JsonDocument.Parse(AddRequestId(payloadJson, "request-42"));

        var response = await bridge.TryHandleAsync(type, document.RootElement);

        response.Should().NotBeNull();
        service.Calls.Should().Contain(expectedCall);
        var responseJson = SerializeResponse(response);
        responseJson.GetProperty("type").GetString().Should().Be(type);
        responseJson.GetProperty("requestId").GetString().Should().Be("request-42");
        responseJson.TryGetProperty("error", out _).Should().BeFalse();
    }

    [Fact]
    public async Task TryHandleAsync_ignores_non_provider_messages()
    {
        var service = new RecordingSettingsService();
        var bridge = new AiProviderSettingsBridge(service, service);
        using var document = JsonDocument.Parse("{}");

        (await bridge.TryHandleAsync("send-prompt", document.RootElement)).Should().BeNull();

        service.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData("ai-providers/not-supported", "{}", "Unsupported AI provider message type")]
    [InlineData("ai-providers/set-provider-enabled", "{}", "GUID property 'id' is required")]
    public async Task TryHandleAsync_returns_correlated_errors(string type, string payloadJson, string errorFragment)
    {
        var service = new RecordingSettingsService();
        var bridge = new AiProviderSettingsBridge(service, service);
        using var document = JsonDocument.Parse(AddRequestId(payloadJson, "bad-request"));

        var response = await bridge.TryHandleAsync(type, document.RootElement);
        response.Should().NotBeNull();

        var responseJson = SerializeResponse(response);
        responseJson.GetProperty("requestId").GetString().Should().Be("bad-request");
        responseJson.GetProperty("error").GetString().Should().Contain(errorFragment);
    }

    [Fact]
    public async Task List_returns_the_authoritative_scoped_default_in_its_response()
    {
        var service = new RecordingSettingsService();
        var bridge = new AiProviderSettingsBridge(service, service);
        using var listDocument = JsonDocument.Parse("{}");
        var response = await bridge.TryHandleAsync("ai-providers/list-enabled-models", listDocument.RootElement);
        SerializeResponse(response).GetProperty("defaultModelProfileId").GetGuid().Should().Be(service.DefaultModelId);
    }

    [Fact]
    public async Task Save_provider_parses_the_custom_protocol_kind_and_default_format()
    {
        var service = new RecordingSettingsService();
        var bridge = new AiProviderSettingsBridge(service, service);
        const string payload =
            "{\"catalogId\":\"custom\",\"name\":\"My Gateway\",\"base\":\"https://api.example.com/v1/\"," +
            "\"apiKey\":null,\"providerKind\":3,\"apiFormat\":2}";
        using var document = JsonDocument.Parse(AddRequestId(payload, "req"));

        (await bridge.TryHandleAsync("ai-providers/save-provider", document.RootElement)).Should().NotBeNull();

        var command = service.LastSaveCommand;
        command.Should().NotBeNull();
        command!.CatalogId.Should().Be("custom");
        command.Name.Should().Be("My Gateway");
        command.Endpoint.Should().Be(new Uri("https://api.example.com/v1/"));
        command.ApiKey.Should().BeNull();
        command.ProviderKind.Should().Be(AiProviderKind.Anthropic);
        command.DefaultApiFormat.Should().Be(AiProviderApiFormat.AnthropicMessages);
    }

    [Fact]
    public async Task Save_provider_leaves_the_protocol_unset_when_the_payload_omits_it()
    {
        var service = new RecordingSettingsService();
        var bridge = new AiProviderSettingsBridge(service, service);
        const string payload =
            "{\"catalogId\":\"openai\",\"name\":\"OpenAI\",\"base\":\"https://api.openai.com/v1/\",\"apiKey\":\"sk-x\"}";
        using var document = JsonDocument.Parse(AddRequestId(payload, "req"));

        (await bridge.TryHandleAsync("ai-providers/save-provider", document.RootElement)).Should().NotBeNull();

        service.LastSaveCommand.Should().NotBeNull();
        service.LastSaveCommand!.ProviderKind.Should().BeNull();
        service.LastSaveCommand.DefaultApiFormat.Should().BeNull();
    }

    [Fact]
    public async Task TryHandleAsync_propagates_caller_cancellation()
    {
        var service = new RecordingSettingsService { ObserveCancellation = true };
        var bridge = new AiProviderSettingsBridge(service, service);
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();
        using var document = JsonDocument.Parse("{}");

        Func<Task> act = () => bridge.TryHandleAsync(
            "ai-providers/get-state",
            document.RootElement,
            cancellationSource.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task TryHandleAsync_converts_non_caller_timeout_cancellation_into_error_response()
    {
        var service = new RecordingSettingsService { NextException = new TaskCanceledException("HTTP timeout") };
        var bridge = new AiProviderSettingsBridge(service, service);
        using var document = JsonDocument.Parse(AddRequestId(ProviderPayload(), "timeout-req"));

        var response = await bridge.TryHandleAsync("ai-providers/fetch-models", document.RootElement);

        var responseJson = SerializeResponse(response);
        responseJson.GetProperty("requestId").GetString().Should().Be("timeout-req");
        responseJson.GetProperty("error").GetString().Should().Contain("HTTP timeout");
    }

    private static JsonElement SerializeResponse(object? response)
    {
        response.Should().NotBeNull();
        return JsonSerializer.SerializeToElement(response, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });
    }

    private static string AddRequestId(string json, string requestId)
    {
        using var document = JsonDocument.Parse(json);
        var values = document.RootElement.EnumerateObject()
            .ToDictionary(property => property.Name, property => property.Value.Clone());
        values["requestId"] = JsonSerializer.SerializeToElement(requestId);
        return JsonSerializer.Serialize(values);
    }

    private static string ProviderPayload()
        => $"{{\"providerId\":\"{RecordingSettingsService.ProviderId:D}\"}}";

    private static string ProviderBooleanPayload()
        => $"{{\"providerId\":\"{RecordingSettingsService.ProviderId:D}\",\"enabled\":true}}";

    private static string ModelPayload()
        => $"{{\"modelProfileId\":\"{RecordingSettingsService.ModelId:D}\"}}";

    private static string ModelBooleanPayload()
        => $"{{\"modelProfileId\":\"{RecordingSettingsService.ModelId:D}\",\"enabled\":false}}";

    private static string ProviderAndModelPayload()
        => $"{{\"providerId\":\"{RecordingSettingsService.ProviderId:D}\",\"modelProfileId\":\"{RecordingSettingsService.ModelId:D}\"}}";

    private static string DefaultModelPayload(string scope)
        => $"{{\"scope\":\"{scope}\",\"modelProfileId\":\"{RecordingSettingsService.ModelId:D}\"}}";

    private static string UpsertModelPayload()
        => $"{{\"providerConnectionId\":\"{RecordingSettingsService.ProviderId:D}\",\"name\":\"GPT\",\"apiFormat\":\"OpenAIResponses\",\"model\":\"gpt-test\"}}";

    private sealed class RecordingSettingsService : IAiProviderSettingsService, IAiModelCatalog
    {
        public Task<IReadOnlyList<AiModelConfiguration>> ListModelConfigurationsAsync(CancellationToken cancellationToken = default)
        {
            Record("list-model-configurations", cancellationToken);
            return Task.FromResult<IReadOnlyList<AiModelConfiguration>>([]);
        }

        public Task<AiModelConfiguration> SaveModelConfigurationAsync(AiModelConfiguration configuration, CancellationToken cancellationToken = default)
        {
            Record("save-model-configuration", cancellationToken);
            return Task.FromResult(configuration);
        }

        public Task DeleteModelConfigurationAsync(string model, CancellationToken cancellationToken = default) => Complete("delete-model-configuration", cancellationToken);

        public static readonly Guid ProviderId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        public static readonly Guid ModelId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        public readonly Guid DefaultModelId = Guid.Parse("33333333-3333-3333-3333-333333333333");

        public List<string> Calls { get; } = [];
        public bool ObserveCancellation { get; init; }
        public Exception? NextException { get; init; }

        public Task<AiProviderSettingsState> GetStateAsync(CancellationToken cancellationToken = default)
        {
            Record("get-state", cancellationToken);
            return Task.FromResult(new AiProviderSettingsState([], DefaultModelId, []));
        }

        public Task<Guid?> GetDefaultModelAsync(string scope, CancellationToken cancellationToken = default)
        {
            Record("get-default-model", cancellationToken);
            return Task.FromResult<Guid?>(DefaultModelId);
        }

        public SaveProviderCommand? LastSaveCommand { get; private set; }

        public Task<AiProviderView> SaveProviderAsync(SaveProviderCommand command, CancellationToken cancellationToken = default)
        {
            Record("save-provider", cancellationToken);
            LastSaveCommand = command;
            return Task.FromResult(CreateProvider());
        }

        public Task SetProviderEnabledAsync(Guid connectionId, bool enabled, CancellationToken cancellationToken = default)
            => Complete("set-provider-enabled", cancellationToken);

        public Task DeleteProviderAsync(Guid connectionId, CancellationToken cancellationToken = default)
            => Complete("delete-provider", cancellationToken);

        public Task<IReadOnlyList<AiModelView>> FetchAndMergeRemoteModelsAsync(Guid connectionId, CancellationToken cancellationToken = default)
        {
            Record("fetch-models", cancellationToken);
            return Task.FromResult<IReadOnlyList<AiModelView>>([CreateModel()]);
        }

        public Task<ConnectivityCheckResult> CheckConnectivityAsync(Guid connectionId, Guid modelProfileId, CancellationToken cancellationToken = default)
        {
            Record("check", cancellationToken);
            return Task.FromResult(new ConnectivityCheckResult(true, 12, null));
        }

        public Task<AiModelView> UpsertModelAsync(UpsertModelCommand command, CancellationToken cancellationToken = default)
        {
            Record("upsert-model", cancellationToken);
            return Task.FromResult(CreateModel());
        }

        public Task SetModelEnabledAsync(Guid modelProfileId, bool enabled, CancellationToken cancellationToken = default)
            => Complete("set-model-enabled", cancellationToken);

        public Task SetAllModelsEnabledAsync(Guid connectionId, bool enabled, CancellationToken cancellationToken = default)
            => Complete("set-all-models-enabled", cancellationToken);

        public Task DeleteModelAsync(Guid modelProfileId, CancellationToken cancellationToken = default)
            => Complete("delete-model", cancellationToken);

        public Task SetDefaultModelAsync(string scope, Guid modelProfileId, CancellationToken cancellationToken = default)
            => Complete("set-default-model", cancellationToken);

        public Task<bool> IsModelAvailableAsync(Guid modelProfileId, CancellationToken cancellationToken = default)
            => Task.FromResult(modelProfileId == ModelId);

        public Task<bool> IsModelMultimodalAsync(Guid modelProfileId, CancellationToken cancellationToken = default)
            => Task.FromResult(false);

        public Task<IReadOnlyList<EnabledModelView>> ListEnabledModelsAsync(CancellationToken cancellationToken = default)
        {
            Record("list-enabled-models", cancellationToken);
            return Task.FromResult<IReadOnlyList<EnabledModelView>>(
                [new EnabledModelView(ModelId, "GPT", "gpt-test", "OpenAI")]);
        }

        private Task Complete(string call, CancellationToken cancellationToken)
        {
            Record(call, cancellationToken);
            return Task.CompletedTask;
        }

        private void Record(string call, CancellationToken cancellationToken)
        {
            Calls.Add(call);
            if (ObserveCancellation)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (NextException is not null)
            {
                throw NextException;
            }
        }

        private static AiProviderView CreateProvider()
            => new(
                ProviderId,
                "openai",
                "OpenAI",
                "Official",
                "#000000",
                true,
                true,
                true,
                "sk-…test",
                "https://api.openai.com/v1/",
                AiProviderKind.OpenAI,
                AiProviderAuthKind.ApiKey,
                true,
                AiProviderApiFormat.OpenAIResponses,
                [AiProviderApiFormat.OpenAIResponses],
                new Dictionary<string, JsonElement>(),
                [CreateModel()],
                1);

        private static AiModelView CreateModel()
            => new(
                ModelId,
                ProviderId,
                "GPT",
                "gpt-test",
                AiProviderApiFormat.OpenAIResponses,
                new AiSamplingOptions(false, 0.7, false, 0.7),
                new Dictionary<string, JsonElement>(),
                true,
                null,
                null,
                null,
                null,
                null,
                null);
    }
}
