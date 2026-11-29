# SelfClaw.LlmProvider

独立的 .NET 10 模型客户端库。内置 OpenAI、Anthropic、DeepSeek 提供商，接收模型与凭据，输出 Microsoft.Extensions.AI 的 `IChatClient`、`IImageGenerator` 或 `IEmbeddingGenerator`。调用方通过实现 `ILlmProvider` 扩展提供商。

没有其他 SelfClaw 项目依赖，不要求 DI、WPF、配置文件、数据库或密钥存储。依赖包为 `Microsoft.Extensions.AI.OpenAI` 和 `Anthropic`。独立使用要求调用程序支持 `net10.0`；其他运行时版本和操作系统应单独验证。

## 快速开始

内置提供商不需要外部描述符、配置目录或协议选择。调用方明确提供凭据和自己可用的模型：

```csharp
using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Client.Implementations;
var key = Environment.GetEnvironmentVariable("LLM_API_KEY")
    ?? throw new InvalidOperationException("Set LLM_API_KEY.");
var modelId = Environment.GetEnvironmentVariable("LLM_MODEL")
    ?? throw new InvalidOperationException("Set LLM_MODEL to an available chat model.");
var factory = LlmClientFactory.CreateDefault();
var connection = factory.CreateConnection("deepseek", key);
using var lease = factory.CreateChatClient(connection, modelId);
await foreach (var update in lease.Client.GetStreamingResponseAsync(
                   [new ChatMessage(ChatRole.User, "你好")], lease.Options))
{
    Console.Write(update.Text);
}
```

把 `deepseek` 换成 `openai` 或 `anthropic` 即使用对应提供商的默认接入方式。覆盖协议、采样和思考设置时传 `new LlmModel(modelId, Protocol: ..., ReasoningEffort: ...)`；Protocol 可省略。`lease.Model` 返回解析后的协议与模型参数，可交给图片工具能力查询。

传 `LlmRequestOptions(Tools: tools)` 可绑定 AIFunction；库负责把 schema 发给模型，不负责 AgentLoop 或自动执行工具。使用支持该操作的提供商（例如 OpenAI）时，也可省略图像和向量协议：

```csharp
var openAi = factory.CreateConnection("openai", openAiKey);
using var images = factory.CreateImageGenerator(openAi, new LlmModel(imageModelId));
var image = await images.Generator.GenerateAsync(new ImageGenerationRequest("一只橘猫"));
using var embeddings = factory.CreateEmbeddingGenerator(openAi, new LlmModel(embeddingModelId), dimensions: 512);
var vectors = await embeddings.Generator.GenerateAsync(["hello"]);
var models = await factory.ListModelsAsync(connection);
```

Images 的框架接口当前标记 `MEAI001`，调用方按所使用的包版本处理该诊断。

## 能力与边界

目录按能力组织，能力内 `Abstractions` 放接口、`Dtos` 放纯数据、`Implementations` 放行为。协议实现单独放在 `Protocols/<协议名>`，异常集中于 `Errors`。命名空间跟随目录。DTO 校验在提供商注册和工厂入口执行，使用 `with` 修改后的对象也会校验。

### Providers — 内置与自定义提供商

`ILlmProvider` 提供纯数据 Descriptor 和可选的 Configure 组装入口。每家提供商在 `Providers/<厂商名>` 中独立维护定义和策略，复用共享协议引擎，不通过继承另一家提供商复用行为。当前不需要公共基类。

| id | 默认聊天协议 | 其他已接入操作 | 默认认证 |
|---|---|---|---|
| openai | openai-responses；可显式选 openai-chat | 生图、向量、模型发现 | Bearer |
| anthropic | anthropic-messages | 模型发现 | Header / x-api-key |
| deepseek | openai-chat | 模型发现 | Bearer |

本表是本库接入范围，不表示厂商只支持这些 API。DeepSeek 的 Responses / Anthropic 兼容接口和 Qwen 尚未加入内置实现。不猜测模型名、模型能力或默认模型；服务端新增模型可直接按 id 使用。

`LlmProviderRegistry.CreateDefault()` 注册三家提供商。`new LlmProviderRegistry(providers)` 创建明确的集合并拒绝重复 id；`With(provider)` 返回替换同 id 后的新集合。未知提供商不会回退到其他厂商。

调用方实现自己的提供商，与内置实现通过同一个注册表接入。下面的最小实现复用 Chat 协议，无需实现 Configure：

```csharp
using SelfClaw.LlmProvider.Providers.Abstractions;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Vendors.Dtos;

public sealed class CompanyProvider : ILlmProvider
{
    public LlmVendorDescriptor Descriptor { get; } = new(
        "company", "Company", new Uri("https://gateway.example/v1/"),
        new Dictionary<string, LlmVendorProtocol>
        {
            [LlmProtocols.OpenAiChat] = new()
        },
        ModelListing: new(),
        Defaults: new(Chat: LlmProtocols.OpenAiChat));
}
```

调用方注册并使用：

```csharp
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Providers.Implementations;

var providers = LlmProviderRegistry.CreateDefault().With(new CompanyProvider());
var factory = new LlmClientFactory(providers);
var connection = factory.CreateConnection("company", apiKey);
using var lease = factory.CreateChatClient(connection, modelId);
```

提供商定义来自代码、文件、数据库或远程配置，由调用方自己决定和加载。类库只消费 ILlmProvider，不提供配置文件格式、目录扫描或通用自定义提供商实现。原文件加载入口已移除；需要动态配置的应用自行实现相应提供商。

复杂提供商实现 `Providers.Abstractions.ILlmProvider`，在 Configure 中通过 LlmProviderBuilder 组装：

- `WithProtocol`：只覆盖当前提供商的协议引擎；工厂传入的协议注册表作为基础。
- `WithQuirk`：只注册当前提供商的请求包装器。
- `UseModelPolicy`：注入 ILlmModelPolicy，校验并返回规范化模型；不得修改调用方对象或切换已选协议。
- `UseModelDiscovery`：注入 ILlmModelDiscovery，支持独立模型清单格式；必须使用传入的已认证 HttpClient，不持有或释放它。

Configure 在工厂构造时调用，配置结果随后独立保存。注册表保存提供商实例，实例应提供稳定的描述信息；工厂会复制并冻结描述符及嵌套集合。提供商、策略和引擎可被并发调用，必须无会话状态且不得保存调用方凭据。工厂集中负责 HTTP 出口和资源租约；提供商扩展不建立自己的连接池。

DeepSeek 将显式思考等级映射到自身字段：`none` 关闭 thinking 且省略 effort；`minimal/low` → low，`medium/high/xhigh` → high，`max/ultra` → max；未知等级在创建时拒绝。类型化 ReasoningEffort 优先于选项 `reasoning_effort`，显式 effort 决定 thinking 开关；没有 effort 时可用 `thinking.type` 指定 enabled/disabled。两者都未指定时不写这些字段，由服务端决定。thinking 开启或未指定时省略被服务端忽略的 Temperature，TopP 保留调用方值并遵循服务端的模型规则。规则依据 [DeepSeek 思考文档](https://api-docs.deepseek.com/guides/thinking_mode/)。

DeepSeek 开启 Chat 的 reasoning_content 回放，以支持思考后的工具往返。OpenAI 默认不启用这种兼容字段。该回放只对需要它的提供商生效，并保留调用方原始历史。

DeepSeek 将每次实际调用的 ChatOptions.MaxOutputTokens 写成 max_tokens，移除 SDK 的 max_completion_tokens；调用方或 AgentCore 克隆选项后修改预算仍然有效。其他提供商的预算字段不受此策略影响。

### Connections — 连接与凭据

`LlmConnection`：VendorId、Endpoint、Credential、连接选项和可选请求超时。`LlmCredential` 是已解密凭据；库不负责保存、解密或输出凭据。

| Kind | 实际发送 |
|---|---|
| Bearer | `Authorization: Bearer <Value>` |
| Header | `Name: Value`，Name 必填 |
| Query | URI 查询中的 `Name=Value`，按 URI 编码，Name 必填 |

所有操作，包括模型列表，都经过相同认证处理。SDK 添加的 Authorization/x-api-key 会被连接认证替换；查询认证保留现有查询和分页游标，同名认证查询键被替换而非重复追加。

连接的 Kind/Name 是实际决策。描述符的 AuthKind/AuthName 仅提供创建连接时的默认元数据，不会覆盖显式凭据。默认 Anthropic API key 应构造 `Header` + `x-api-key`；使用 Bearer 的兼容端点则显式选择 Bearer。

`factory.CreateConnection(providerId, apiKey, endpoint: ...)` 应用厂商默认认证和端点；另一个重载接受完整 LlmCredential。传入的 endpoint/credential 始终优先，Options/Timeout 可通过连接 record 的 `with` 设置。

Endpoint 必须是绝对 HTTP(S) URI。校验不探测网络可达性。

### Profiles — 模型参数

`LlmModel` 提供模型 id、可选协议、`LlmSampling`、自由选项、ReasoningEffort 和 `LlmModelLimits`。Protocol 为 null 时先取该操作的厂商默认值，没有默认值时仅自动选择唯一匹配的内置协议；多个候选时明确报错。显式选择必须属于该提供商，且不能把图像协议当聊天协议。采样值为 null 表示不主动设置；输出上限由 `Limits.MaxOutputTokens` 给出。

调用方负责配置优先级与默认值，包括旧配置覆盖、模型目录上限、产品设置中的启用开关。库不认识 `HasTypedConfiguration`、`display.maxOutputTokens`、`tokenizer.encoding` 等宿主约定，也不会因为它们出现在 Options 就改变输出预算。

`LlmModelDescriptor` 是模型列表返回的数据，可以含 provider 报告的价格；成本计算仍属于调用方。

### Parameters — 声明式参数表

`LlmVendorParameter` 定义路径、标量类型、来源链、值映射或常量。`Sources` 按顺序取首个有值的来源，`Value` 非 null 时直接使用常量。

| 来源 | 数据 |
|---|---|
| `reasoning.effort` | LlmModel.ReasoningEffort |
| `request.enableReasoning` | 显式思考等级存在且不为 none 时为 true，否则 false |
| `limits.multimodal` | LlmModel.Limits.IsMultimodal |
| `option:<key>` | 模型 Options |
| `connection:<key>` | 连接 Options |

参数表由提供商实现直接用 C# DTO 构造。调用方先解析自己的配置优先级；没有声明来源的自由选项不自动写入请求。

OpenAI Chat 和 Responses 均使用 SDK JsonPatch，支持 string/boolean/integer/number 的路径值，包括厂商自定义嵌套字段。实现通过 `ref` 修改原始 Patch，避免修改值副本后请求丢字段。

**参数表支持范围明确限制为 Chat 与 Responses。** 内置 Anthropic、Images、Embeddings 引擎若发现参数表，会在创建时抛 NotSupportedException，不能静默接受。它们的标准能力使用强类型选项；自定义字段可由调用方协议引擎实现。

### Vendors — 厂商描述符

Vendors 放置提供商描述 DTO 和内部校验/快照实现，不负责配置加载。`LlmVendorDescriptor` 是 ILlmProvider 的纯数据契约；内置与调用方实现使用相同的数据形状。

描述符承载提供商标识、名称和接入能力。副标题、颜色、图标等界面展示信息由宿主按 VendorId 关联管理。

必填：VendorId、DisplayName、DefaultEndpoint、至少一个 Protocols 条目。认证默认 Bearer；ModelListing、Quirks、Defaults 可选。`LlmVendorDefaults` 分别声明 Chat/Images/Embeddings，值必须是已声明的对应协议 id。描述符模型列表格式支持 openai/anthropic；其他格式使用 ILlmModelDiscovery。

Chat 的协议条目可设置 `new LlmVendorProtocol(ReplayReasoning: true)`，显式要求回放 reasoning_content。需要该兼容字段的提供商应明确声明。

例如，在提供商的协议定义中声明专有字段映射：

```csharp
using SelfClaw.LlmProvider.Parameters.Dtos;
using SelfClaw.LlmProvider.Vendors.Dtos;

var protocol = new LlmVendorProtocol(Parameters:
[
    new LlmVendorParameter("$.vendor.mode", LlmVendorValueType.String, ["option:mode"])
]);
```

### Protocols — 模型协议

内置 `openai-chat`、`openai-responses`、`anthropic-messages`、`openai-images`、`openai-embeddings`。`LlmProtocolRegistry.With(ILlmProtocolEngine)` 接入其他协议；工具/应用不需要依赖具体 SDK 类型。

自定义引擎获得已经解析的 LlmProtocolContext 和本次调用的 HttpClient。引擎负责解释自己的参数；不能把传入的 HttpClient 保存到跨租约缓存。

Chat 的思考历史回放由描述符选择，共享实现在协议内部；Responses 的 FunctionCallContent.RawRepresentation 补偿仍在协议内部。升级 M.E.AI/OpenAI 包时应重新验证需要性；不要让宿主接管这些协议适配。

### Chat — 聊天选项和能力

共享选项包含采样、输出预算和工具。`LlmImageToolCapabilities.Resolve(model)` 返回纯数据 `LlmImageToolCapability`：模型多模态声明决定是否允许，协议决定 Native 或 FollowUpUserMessage；未知协议明确 Unsupported。

`LlmImageToolCapabilities.Resolve` 应接收已解析的 `lease.Model`；原始模型省略 Protocol 时还不能确定投递形状。

`LlmRequestOptions.StreamIdleTimeout` 控制等待下一次模型 update 的最长时间。消费者处理上一项的时间不计入；本地闲置超时为 TimeoutException，调用方取消传播 OperationCanceledException。未提供该选项则不添加闲置守护。

### Transport — HTTP 出口与所有权

`ILlmTransport.GetHandler()` 返回调用方拥有的共享 handler。默认出口跟随系统代理，并使用五分钟的池连接寿命；直连需要调用方显式设置 UseProxy=false。

```csharp
using var sharedHandler = new SocketsHttpHandler { UseProxy = false };
var factory = LlmClientFactory.CreateDefault(LlmTransports.FromHandler(sharedHandler));
```

每个租约拥有自己的 HttpClient、认证 handler 和 quirk 包装链。包装链下的非拥有转发器隔离共享 handler，释放租约不会释放调用方的共享连接池。构造途中的失败也会释放已经创建的包装链。

SelfClaw 宿主接入时必须提供既有代理出口适配，不能直接使用默认 transport 绕过应用设置。独立调用方自行选择代理、证书与连接池配置。

### Quirks — 请求形状调整

`ILlmRequestQuirk.Wrap` 包装 handler；返回的链由本次调用释放，Dispose 必须传递给 inner。构造失败时，quirk 自己负责清理尚未返回的资源。库保护共享 transport 不被级联释放。

内置 `header-auth`、`query`、`path-prefix`。普通认证用 LlmCredential 即可；显式 header-auth 用于要求改写认证的协议/厂商配置，覆盖原 SDK/连接的标准认证头。query 添加静态参数；path-prefix 从连接 Options 展开路径占位符。

请求先应用连接认证，再进入 quirk 链；后声明的包装在外层，出站时先执行。协议级 quirks 在厂商级之外。模型列表只应用厂商级 quirks。

对某个网关的畸形 SSE 补偿由调用方实现 quirk 并显式注册。不要为了特定网关修改所有标准端点的响应。

### Client — 工厂与租约

`ILlmClientFactory` 提供 CreateChatClient、CreateChatOptions、CreateImageGenerator、CreateEmbeddingGenerator、ListModelsAsync。具体实现 LlmClientFactory 另提供 CreateDefault、CreateConnection 和按 modelId 创建聊天客户端的便利入口，不要求 DI 注册。工厂只接受 LlmProviderRegistry；`ProviderDescriptors` 是只读元数据快照，供列表与能力展示使用，不包含行为扩展。重建工厂应使用提供商注册表。

客户端创建成功但选项创建失败时，工厂会释放客户端与 HTTP 链。失败清理中的异常不覆盖原错误。正常租约 Dispose 即使客户端释放失败，也仍尝试释放 HTTP 链。

模型客户端租约由调用方显式释放；工厂不持有每轮缓存。若把 Client 交给 AgentLoop 使用，应保持租约覆盖该次运行的整个生命周期。

### Errors — 错误边界

提供商注册、定义和装配错误使用 LlmProviderException；非法调用参数使用 ArgumentException 家族；不支持的操作或参数表使用 NotSupportedException。网络与 SDK 请求异常保持原类型，模型列表非成功响应附带受限响应摘要。

库不统一包装为“用户取消”。仅调用方自己的 token 表示用户取消；SDK/网络失败由调用程序按原异常处理。

## 验证

```powershell
dotnet build SelfClaw.LlmProvider/SelfClaw.LlmProvider.csproj
dotnet test SelfClaw.Tests/SelfClaw.Tests.csproj --filter FullyQualifiedName~SelfClaw.Tests.LlmProvider
dotnet pack SelfClaw.LlmProvider/SelfClaw.LlmProvider.csproj -o .scratch/packages
```

测试覆盖内置提供商的默认路由、显式覆盖、DeepSeek 思考参数与流式工具回放、调用方 ILlmProvider 实现和局部扩展、注册校验与只读元数据快照，以及程序集边界、真实 SDK 请求体、认证矩阵、分页、共享出口、包装链和失败清理。仓库外临时工程验证 NuGet 包和第三方实现。模拟测试不代表真实提供商或所有操作系统已经验证。
