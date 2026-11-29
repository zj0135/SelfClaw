# LlmProvider 独立类库设计

> 当前状态：独立库以提供商为默认入口，内置 OpenAI、Anthropic、DeepSeek，调用方通过 ILlmProvider 扩展；配置来源与加载方式属于调用方。SelfClaw 宿主尚未接入。

## 1. 职责

库接收提供商、模型与凭据，或已经解析的连接配置，提供 M.E.AI 的 IChatClient、IImageGenerator、IEmbeddingGenerator 及模型清单。

它不引用其他 SelfClaw 项目，不负责配置编辑器、存储、解密、默认模型、账务、DI 或 AgentLoop。目标框架为 net10.0，依赖 Microsoft.Extensions.AI.OpenAI 与 Anthropic。API 和完整示例集中在 [库 README](../SelfClaw.LlmProvider/README.md)，模块关系见 [拆分讨论稿](modularization-plan.md)。

提供商的通用接入知识属于类库，用户连接和应用选择属于宿主。ILlmProvider 组合纯数据描述符和可选 Configure 入口；每家提供商有独立目录，复用协议引擎，不继承其他厂商。当前不引入无实际复用需要的公共基类。

LlmVendorDescriptor 只承载提供商标识、名称和接入能力；副标题、颜色、图标等界面信息由宿主按 VendorId 关联，不进入独立库契约。

LlmProviderRegistry.CreateDefault 注册 OpenAI、Anthropic、DeepSeek；LlmClientFactory.CreateDefault 可直接使用。工厂按提供商分别装配协议、quirk、参数策略和模型发现；提供商内的替换不影响其他厂商。注册表构造拒绝重复 id，With 显式替换并返回新注册表。未知提供商明确报错。

OpenAI 默认聊天走 Responses，可覆盖为 Chat，并接入 Images、Embeddings 和模型发现。Anthropic 接入 Messages 与模型发现。DeepSeek 首版只接入 Chat Completions 和模型发现；不代表厂商仅支持这些能力，其他 API 格式需要单独验证。Qwen 暂未内置。

所有提供商通过 ILlmProvider 注册，工厂仅接受 LlmProviderRegistry。调用方自行实现自定义提供商，并决定定义是否来自代码、JSON、数据库或远程配置；类库不提供文件格式、目录扫描或通用自定义提供商。纯数据 LlmVendorDescriptor 与参数表仍是组装契约，可直接通过 C# 构造。

提供商通过 LlmProviderBuilder 注册本地协议引擎、quirk、ILlmModelPolicy 和 ILlmModelDiscovery。模型发现必须使用工厂传入的已认证 HttpClient，借用期间不得释放或缓存。扩展可被并发调用，不保存会话或凭据状态。

注册表保存提供商实例并在注册时校验，提供商应提供稳定的描述信息。工厂再次校验并复制、冻结描述符与嵌套集合；ProviderDescriptors 属性仅暴露只读元数据集合，不包含行为扩展。重建工厂使用提供商注册表。厂商支持能力与具体模型能力不同，不根据厂商名猜测所有模型的窗口、多模态或价格。

## 2. 公开输入

- LlmConnection：VendorId、HTTP(S) Endpoint、显式 Credential、连接选项和可选 Timeout。
- LlmCredential：Bearer/Header/Query、Value 与 Header/Query 所需的 Name。
- LlmModel：ModelId、可选 Protocol、Sampling、Options、ReasoningEffort、Limits。
- LlmRequestOptions：Tools、LoggerFactory、StreamIdleTimeout。

DTO 保持纯数据；提供商注册与工厂入口校验。CreateConnection 应用默认端点和认证，也接受显式端点及完整凭据。协议省略时按操作取描述符 Defaults.Chat/Images/Embeddings；没有声明默认值时仅选择唯一匹配的内置协议，存在歧义就要求显式选择。自定义协议可通过 Defaults 指定。显式协议必须属于该提供商。

模型策略在协议选择后应用，可校验/规范化参数，不得修改调用方对象或更改已选协议。图片工具能力查询仍放在 LlmImageToolCapabilities 服务，应传入 lease.Model 获取已解析协议的能力。客户端租约的 Model 提供解析后的模型快照。

宿主完成旧配置优先级、启用开关、模型目录输出上限兜底，然后传入具体字段。类库不解释 HasTypedConfiguration、gateLegacySources、display.maxOutputTokens/tokenizer.encoding 等宿主约定，也不负责旧配置解析。

## 3. 认证和 HTTP 生命周期

连接认证是所有请求的一致入口，覆盖聊天、图像、向量、模型列表：先清除 SDK 默认的 Authorization/x-api-key，再按连接 Kind/Name 放置。Query 认证正确编码并保留已有查询/分页，密钥不能当作 after_id。

厂商 auth 由 CreateConnection 用来建立默认连接；已传入的完整凭据为准。标准 Anthropic key 使用 Header/x-api-key。显式 header-auth quirk 可再次覆盖默认认证头。

调用方拥有 ILlmTransport 返回的共享 handler。每次调用在其外放非拥有转发器，再构造 quirk/认证链与 HttpClient。租约释放整条自有包装链，不释放共享 transport。部分构造失败也清理已创建链；创建客户端后构造选项失败时还要释放客户端。失败清理不能遮蔽原始异常。

默认 transport 跟随系统代理；SelfClaw 宿主接入时必须提供 AiProviderHttpClientProvider/NetworkProxyHttpHandler 的出口适配。系统/自定义/本地网络语义见 [网络代理设计](network-proxy-design.md)，本地网络显式 UseProxy=false。

## 4. 参数与协议

参数表的来源链按声明顺序取第一个值，不隐式读取宿主的配置历史。支持字符串、布尔、整数和数值标量、常量与映射。

OpenAI Chat 和 Responses 均通过 ref JsonPatch 写入解析后的字段；自定义嵌套路径与标准字段走同一条已测试的序列化路径。不能只支持少量硬编码字段却宣称任意参数表都有效。

内置 Anthropic、Images、Embeddings 暂不支持参数表；有声明即在创建时抛 NotSupportedException。标准字段使用框架强类型选项，需要其他线格式的使用者实现 ILlmProtocolEngine。这个限制必须在 README 和错误信息中一致表达。

OpenAI 内置参数表包含显式 reasoning effort、store、parallel_tool_calls，Responses 另有 reasoning.summary。SDK 对已知嵌套 reasoning 路径执行强类型传播，因此补丁前需要初始化 ReasoningOptions；未提供 reasoning 时不构造该字段。

DeepSeek 独立策略解析 thinking.type 与 reasoning_effort：类型化 ReasoningEffort 优先于自由选项；显式 effort 同时决定开关。none 关闭且省略 effort，minimal/low → low，medium/high/xhigh → high，max/ultra → max；未知等级拒绝。未提供开关和等级时不注入默认值，由服务端决定。思考开启或未指定时省略无效的 Temperature，TopP 交给服务端模型规则；输出预算使用 max_tokens，移除 SDK 的 max_completion_tokens。规则来源：[思考模式](https://api-docs.deepseek.com/guides/thinking_mode/)、[Chat API](https://api-docs.deepseek.com/api/create-chat-completion/)、[模型列表](https://api-docs.deepseek.com/api/list-models/)。

Chat 的 reasoning_content 回放由 LlmVendorProtocol.ReplayReasoning 声明控制，DeepSeek 开启、OpenAI 关闭。需要该行为的调用方提供商显式开启。共享回放实现和 Responses 原始工具信息补偿仍位于协议内部；包升级时按真实序列化和流式响应重验，官方修复后删除冗余实现。针对某家网关的脏流补偿由使用者显式注册 quirk。

## 5. SelfClaw 接入要求

当前 Infrastructure 仍运行原 AiChatClientFactory/adapter，本库验证不能代替宿主迁移。

接入时：

1. 宿主查询 enabled 模型、解析 desktop-default、解密凭据，构造 LlmConnection/LlmModel。
2. 宿主消费内置提供商，为自定义端点实现并注册 ILlmProvider；映射现有类型化配置/旧选项/目录上限，原行为用宿主测试固定。内置接入知识不再在宿主重复维护，展示元数据仍由宿主选择。
3. 注入应用代理出口、必要的网关 quirk 和符合现有日志脱敏要求的日志设施。
4. 把客户端与 ChatOptions 提供给 AgentCore；客户端租约覆盖运行/压缩需要的生命周期。
5. 删除被替代的旧 provider 实现，不长期维护两套协议逻辑。数据 schema 保持 v33，不在这一步迁移或回填。

生图工作台的默认模型选择、jobId 取消、产物保存和保留期仍是宿主职责。embedding 是库已有能力，不自动接入产品 UI。

## 6. 验证边界

- 程序集无 SelfClaw 依赖，目标框架/平台元数据与包资产正确。
- 仅提供厂商、模型和密钥即可创建客户端；三家默认路由、认证、显式覆盖与不支持操作的失败。
- DeepSeek 的未指定/关闭/思考等级映射、真实 SDK 输出预算、流式 reasoning/tool 往返和 OpenAI 隔离。
- 内置与调用方 ILlmProvider 共用执行路径，局部协议/quirk 替换、模型发现格式、注册校验和只读描述符集合隔离。
- 各类请求的 Bearer/Header/Query 实际请求矩阵及查询分页。
- 客户端、quirk、共享 transport 的成功/失败/重复释放语义。
- Chat/Responses 自定义字段及不支持参数表的创建期失败。
- 调用方取消与闲置超时，结构化工具和图片的 SDK 行为。
- 使用临时工程分别通过项目引用和仓库外 NuGet 包引用验证独立消费；验证完成后删除工程与打包产物，不保留样例项目。

本地模拟测试不宣称真实 provider、多操作系统或旧版 .NET 已通过。相应支持必须单独测试并记录。

2026-11-29 配置加载清理后验证：LlmProvider 定向测试 114 项通过；完整解决方案与 Release 类库构建均为 0 警告、0 错误。仓库外临时 net10.0 控制台仅引用本地 NuGet 包，直接编译 README 的 CompanyProvider 示例，完成三家内置调用、调用方 ILlmProvider 聊天与模型发现、DeepSeek 流式预算、元数据查询和未知提供商错误处理。所有响应来自内存 HTTP handler；验证工程与临时包完成后清理。
