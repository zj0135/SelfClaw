# LlmProvider 独立类库设计

> 当前状态：独立库已实现并完成本地构建、单元测试和外部包消费验证；SelfClaw 宿主尚未接入。当前文档以实现修正后的边界为准。

## 1. 职责

库接收已解析的连接、模型与凭据，提供 M.E.AI 的 IChatClient、IImageGenerator、IEmbeddingGenerator 及模型清单。

它不引用其他 SelfClaw 项目，不负责配置编辑器、存储、解密、默认模型、账务、DI 或 AgentLoop。目标框架为 net10.0，依赖 Microsoft.Extensions.AI.OpenAI 与 Anthropic。API 和完整示例集中在 [库 README](../SelfClaw.LlmProvider/README.md)，模块关系见 [拆分讨论稿](modularization-plan.md)。

厂商是调用方提供的数据；协议是可替换实现。厂商描述符指定协议集合、参数表、模型清单格式和 quirk。未提供描述符时库明确报错，不偷偷构造应用默认配置。

## 2. 公开输入

- LlmConnection：VendorId、HTTP(S) Endpoint、显式 Credential、连接选项和可选 Timeout。
- LlmCredential：Bearer/Header/Query、Value 与 Header/Query 所需的 Name。
- LlmModel：ModelId、Protocol、Sampling、Options、ReasoningEffort、Limits。
- LlmRequestOptions：Tools、LoggerFactory、StreamIdleTimeout。

DTO 保持纯数据；工厂和厂商目录入口校验。图片工具能力查询放在 LlmImageToolCapabilities 服务，不放在 DTO 方法中。

宿主完成旧配置优先级、启用开关、模型目录输出上限兜底，然后传入具体字段。类库不再接受 HasTypedConfiguration 或 gateLegacySources，也不解释 display.maxOutputTokens/tokenizer.encoding。JSON 中旧 gateLegacySources 字段被明确拒绝，不能忽略后悄悄改变语义。

## 3. 认证和 HTTP 生命周期

连接认证是所有请求的一致入口，覆盖聊天、图像、向量、模型列表：先清除 SDK 默认的 Authorization/x-api-key，再按连接 Kind/Name 放置。Query 认证正确编码并保留已有查询/分页，密钥不能当作 after_id。

厂商 auth 只用于调用方建立默认连接；已传入的凭据为准。标准 Anthropic key 使用 Header/x-api-key。显式 header-auth quirk 可再次覆盖默认认证头。

调用方拥有 ILlmTransport 返回的共享 handler。每次调用在其外放非拥有转发器，再构造 quirk/认证链与 HttpClient。租约释放整条自有包装链，不释放共享 transport。部分构造失败也清理已创建链；创建客户端后构造选项失败时还要释放客户端。失败清理不能遮蔽原始异常。

默认 transport 跟随系统代理；SelfClaw 宿主接入时必须提供 AiProviderHttpClientProvider/NetworkProxyHttpHandler 的出口适配。系统/自定义/本地网络语义见 [网络代理设计](network-proxy-design.md)，本地网络显式 UseProxy=false。

## 4. 参数与协议

参数表的来源链按声明顺序取第一个值，不隐式读取宿主的配置历史。支持字符串、布尔、整数和数值标量、常量与映射。

OpenAI Chat 和 Responses 均通过 ref JsonPatch 写入解析后的字段；自定义嵌套路径与标准字段走同一条已测试的序列化路径。不能只支持少量硬编码字段却宣称任意参数表都有效。

内置 Anthropic、Images、Embeddings 暂不支持参数表；有声明即在创建时抛 NotSupportedException。标准字段使用框架强类型选项，需要其他线格式的使用者实现 ILlmProtocolEngine。这个限制必须在 README 和错误信息中一致表达。

库仍保留协议内部的思考历史/原始工具调用信息补偿。包升级时按真实序列化和流式响应重验，官方修复后删除冗余实现。针对某家网关的脏流补偿由使用者显式注册 quirk。

## 5. SelfClaw 接入要求

当前 Infrastructure 仍运行原 AiChatClientFactory/adapter，本库验证不能代替宿主迁移。

接入时：

1. 宿主查询 enabled 模型、解析 desktop-default、解密凭据，构造 LlmConnection/LlmModel。
2. 宿主提供厂商描述符，映射现有类型化配置/旧选项/目录上限；原行为用宿主测试固定。
3. 注入应用代理出口、必要的网关 quirk 和符合现有日志脱敏要求的日志设施。
4. 把客户端与 ChatOptions 提供给 AgentCore；客户端租约覆盖运行/压缩需要的生命周期。
5. 删除被替代的旧 provider 实现，不长期维护两套协议逻辑。数据 schema 保持 v33，不在这一步迁移或回填。

生图工作台的默认模型选择、jobId 取消、产物保存和保留期仍是宿主职责。embedding 是库已有能力，不自动接入产品 UI。

## 6. 验证边界

- 程序集无 SelfClaw 依赖，目标框架/平台元数据与包资产正确。
- 各类请求的 Bearer/Header/Query 实际请求矩阵及查询分页。
- 客户端、quirk、共享 transport 的成功/失败/重复释放语义。
- Chat/Responses 自定义字段及不支持参数表的创建期失败。
- 调用方取消与闲置超时，结构化工具和图片的 SDK 行为。
- [离线样例](../samples/LlmProviderProbe/Program.cs)支持项目引用和指定版本的 NuGet 包引用；仓库外复制样例并仅使用打包产物验证独立消费。

本地模拟测试不宣称真实 provider、多操作系统或旧版 .NET 已通过。相应支持必须单独测试并记录。
