# SelfClaw.LlmProvider

独立的 .NET 10 模型客户端库。输入已经解析好的连接、模型和凭据，输出 Microsoft.Extensions.AI 的 `IChatClient`、`IImageGenerator` 或 `IEmbeddingGenerator`。

没有其他 SelfClaw 项目依赖，不要求 DI、WPF、配置文件、数据库或密钥存储。依赖包为 `Microsoft.Extensions.AI.OpenAI` 和 `Anthropic`。独立使用要求调用程序支持 `net10.0`；其他运行时版本和操作系统应单独验证。

## 快速开始

仓库内的离线样例使用真实 OpenAI SDK 与内存 HTTP 响应，不发网络请求、不需要密钥：

```powershell
dotnet run --project samples/LlmProviderProbe/LlmProviderProbe.csproj
```

预期输出：`Standalone streaming works.`。样例也支持通过 `LlmProviderPackageVersion` 属性切换到 PackageReference，用于仓库外验证打包产物。

下面是实际端点的完整接入代码。厂商目录由调用方提供，示例直接声明所需协议，不依赖隐含的 Vendors 文件夹：

```csharp
using Microsoft.Extensions.AI;
using SelfClaw.LlmProvider.Client.Implementations;
using SelfClaw.LlmProvider.Connections.Dtos;
using SelfClaw.LlmProvider.Profiles.Dtos;
using SelfClaw.LlmProvider.Protocols.Dtos;
using SelfClaw.LlmProvider.Vendors.Implementations;

var vendors = new LlmVendorCatalog().AddFromJson("""
    {
      "vendorId": "openai",
      "displayName": "OpenAI",
      "defaultEndpoint": "https://api.openai.com/v1/",
      "auth": { "kind": "bearer" },
      "modelListing": { "protocol": "openai", "path": "models" },
      "protocols": { "openai-chat": {}, "openai-responses": {} }
    }
    """);
var key = Environment.GetEnvironmentVariable("LLM_API_KEY")
    ?? throw new InvalidOperationException("Set LLM_API_KEY.");
var modelId = Environment.GetEnvironmentVariable("LLM_MODEL")
    ?? throw new InvalidOperationException("Set LLM_MODEL to an available chat model.");
var connection = new LlmConnection("openai", new Uri("https://api.openai.com/v1/"),
    new LlmCredential(LlmCredentialKind.Bearer, key));
var factory = new LlmClientFactory(vendors);
using var lease = factory.CreateChatClient(connection, new LlmModel(modelId, LlmProtocols.OpenAiChat));
await foreach (var update in lease.Client.GetStreamingResponseAsync(
                   [new ChatMessage(ChatRole.User, "你好")], lease.Options))
{
    Console.Write(update.Text);
}
```

传 `LlmRequestOptions(Tools: tools)` 可绑定 AIFunction；库负责把 schema 发给模型，不负责 AgentLoop 或自动执行工具。使用其他能力时，厂商描述符需声明相应协议：

```csharp
using var images = factory.CreateImageGenerator(connection, imageModel);
var image = await images.Generator.GenerateAsync(new ImageGenerationRequest("一只橘猫"));
using var embeddings = factory.CreateEmbeddingGenerator(connection, embeddingModel, dimensions: 512);
var vectors = await embeddings.Generator.GenerateAsync(["hello"]);
var models = await factory.ListModelsAsync(connection);
```

Images 的框架接口当前标记 `MEAI001`，调用方按所使用的包版本处理该诊断。

## 能力与边界

目录按能力组织，能力内 `Abstractions` 放接口、`Dtos` 放纯数据、`Implementations` 放行为。协议实现单独放在 `Protocols/<协议名>`，异常集中于 `Errors`。命名空间跟随目录。DTO 校验在工厂/目录入口执行，使用 `with` 修改后的对象也会校验。

### Connections — 连接与凭据

`LlmConnection`：VendorId、Endpoint、Credential、连接选项和可选请求超时。`LlmCredential` 是已解密凭据；库不负责保存、解密或输出凭据。

| Kind | 实际发送 |
|---|---|
| Bearer | `Authorization: Bearer <Value>` |
| Header | `Name: Value`，Name 必填 |
| Query | URI 查询中的 `Name=Value`，按 URI 编码，Name 必填 |

所有操作，包括模型列表，都经过相同认证处理。SDK 添加的 Authorization/x-api-key 会被连接认证替换；查询认证保留现有查询和分页游标，同名认证查询键被替换而非重复追加。

连接的 Kind/Name 是实际决策。厂商 `auth` 仅提供创建连接时的默认元数据，不会覆盖显式凭据。默认 Anthropic API key 应构造 `Header` + `x-api-key`；使用 Bearer 的兼容端点则显式选择 Bearer。

Endpoint 必须是绝对 HTTP(S) URI。校验不探测网络可达性。

### Profiles — 模型参数

`LlmModel` 提供模型 id、协议、`LlmSampling`、自由选项、ReasoningEffort 和 `LlmModelLimits`。采样值为 null 表示不主动设置；输出上限由 `Limits.MaxOutputTokens` 给出。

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

没有旧配置门控。JSON 若仍包含 `gateLegacySources` 会被拒绝，调用方应先解析旧配置。没有声明来源的自由选项不自动写入请求。

OpenAI Chat 和 Responses 均使用 SDK JsonPatch，支持 string/boolean/integer/number 的路径值，包括厂商自定义嵌套字段。实现通过 `ref` 修改原始 Patch，避免修改值副本后请求丢字段。

**参数表支持范围明确限制为 Chat 与 Responses。** 内置 Anthropic、Images、Embeddings 引擎若发现参数表，会在创建时抛 NotSupportedException，不能静默接受。它们的标准能力使用强类型选项；自定义字段可由调用方协议引擎实现。

### Vendors — 厂商描述符

库不内嵌厂商数据。用 `AddFromJson(string|Stream)`、`Add(LlmVendorDescriptor)` 或 `AddFromDirectory` 构造目录；调用方决定目录和发布资源位置。目录不存在时不添加任何数据，不自动注册默认厂商。相同 id 后添加者覆盖。

必填：vendorId、displayName、defaultEndpoint、至少一个 protocols 条目。auth、modelListing、quirks 可选。模型列表格式支持 openai/anthropic；配置不合法时在入口拒绝。

例如一个带专有字段的兼容端点：

```json
{
  "vendorId": "gateway",
  "displayName": "My gateway",
  "defaultEndpoint": "https://gateway.example/v1/",
  "protocols": {
    "openai-responses": {
      "parameters": [
        { "path": "$.vendor.mode", "type": "string", "sources": ["option:mode"] }
      ]
    }
  }
}
```

### Protocols — 模型协议

内置 `openai-chat`、`openai-responses`、`anthropic-messages`、`openai-images`、`openai-embeddings`。`LlmProtocolRegistry.With(ILlmProtocolEngine)` 接入其他协议；工具/应用不需要依赖具体 SDK 类型。

自定义引擎获得已经解析的 LlmProtocolContext 和本次调用的 HttpClient。引擎负责解释自己的参数；不能把传入的 HttpClient 保存到跨租约缓存。

Chat 的思考历史回放和 Responses 的 FunctionCallContent.RawRepresentation 补偿保留在协议内部。升级 M.E.AI/OpenAI 包时应重新验证需要性；不要让宿主接管这些协议适配。

### Chat — 聊天选项和能力

共享选项包含采样、输出预算和工具。`LlmImageToolCapabilities.Resolve(model)` 返回纯数据 `LlmImageToolCapability`：模型多模态声明决定是否允许，协议决定 Native 或 FollowUpUserMessage；未知协议明确 Unsupported。

`LlmRequestOptions.StreamIdleTimeout` 控制等待下一次模型 update 的最长时间。消费者处理上一项的时间不计入；本地闲置超时为 TimeoutException，调用方取消传播 OperationCanceledException。未提供该选项则不添加闲置守护。

### Transport — HTTP 出口与所有权

`ILlmTransport.GetHandler()` 返回调用方拥有的共享 handler。默认出口跟随系统代理，并使用五分钟的池连接寿命；直连需要调用方显式设置 UseProxy=false。

```csharp
using var sharedHandler = new SocketsHttpHandler { UseProxy = false };
var factory = new LlmClientFactory(vendors, LlmTransports.FromHandler(sharedHandler));
```

每个租约拥有自己的 HttpClient、认证 handler 和 quirk 包装链。包装链下的非拥有转发器隔离共享 handler，释放租约不会释放调用方的共享连接池。构造途中的失败也会释放已经创建的包装链。

SelfClaw 宿主接入时必须提供既有代理出口适配，不能直接使用默认 transport 绕过应用设置。独立调用方自行选择代理、证书与连接池配置。

### Quirks — 请求形状调整

`ILlmRequestQuirk.Wrap` 包装 handler；返回的链由本次调用释放，Dispose 必须传递给 inner。构造失败时，quirk 自己负责清理尚未返回的资源。库保护共享 transport 不被级联释放。

内置 `header-auth`、`query`、`path-prefix`。普通认证用 LlmCredential 即可；显式 header-auth 用于要求改写认证的协议/厂商配置，覆盖原 SDK/连接的标准认证头。query 添加静态参数；path-prefix 从连接 Options 展开路径占位符。

请求先应用连接认证，再进入 quirk 链；后声明的包装在外层，出站时先执行。协议级 quirks 在厂商级之外。模型列表只应用厂商级 quirks。

对某个网关的畸形 SSE 补偿由调用方实现 quirk 并显式注册。不要为了特定网关修改所有标准端点的响应。

### Client — 工厂与租约

`ILlmClientFactory` 提供 CreateChatClient、CreateChatOptions、CreateImageGenerator、CreateEmbeddingGenerator、ListModelsAsync。具体实现为 LlmClientFactory，不要求 DI 注册。

客户端创建成功但选项创建失败时，工厂会释放客户端与 HTTP 链。失败清理中的异常不覆盖原错误。正常租约 Dispose 即使客户端释放失败，也仍尝试释放 HTTP 链。

模型客户端租约由调用方显式释放；工厂不持有每轮缓存。若把 Client 交给 AgentLoop 使用，应保持租约覆盖该次运行的整个生命周期。

### Errors — 错误边界

目录/配置/装配错误使用 LlmVendorCatalogException/LlmProviderException；非法调用参数使用 ArgumentException 家族；不支持的操作或参数表使用 NotSupportedException。网络与 SDK 请求异常保持原类型，模型列表非成功响应附带受限响应摘要。

库不统一包装为“用户取消”。仅调用方自己的 token 表示用户取消；SDK/网络失败由调用程序按原异常处理。

## 验证

```powershell
dotnet build SelfClaw.LlmProvider/SelfClaw.LlmProvider.csproj
dotnet test SelfClaw.Tests/SelfClaw.Tests.csproj --filter FullyQualifiedName~SelfClaw.Tests.LlmProvider
dotnet pack SelfClaw.LlmProvider/SelfClaw.LlmProvider.csproj -o .scratch/packages
```

测试覆盖程序集边界、参数优先级、真实 SDK 请求体、认证矩阵、分页、共享出口、包装链和失败清理。离线样例验证流式 SDK 路径。模拟测试不代表真实提供商或所有操作系统已经验证。
