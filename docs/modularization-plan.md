# 模块拆分方案（讨论稿 v4）

> 目标：把核心 AgentLoop 做成可以独立嵌入第三方 .NET 程序的类库。
> 已完成：独立 LlmProvider 的构建、包消费验证及本轮认证/资源释放/参数投递修复。SelfClaw 宿主尚未接入新库；AgentCore 尚未实现。
> 本稿以独立 API 和职责边界为准，不以搬文件或改动最少为准。CLI 不纳入本轮设计与迁移计划。

## 1. 本轮结论

1. 保留 `SelfClaw.LlmProvider`：零其他 SelfClaw 项目依赖，负责把连接、模型和凭据转换成 M.E.AI 对象。
2. 新建 `SelfClaw.AgentContracts`：只放运行输入/输出、工具契约、上下文状态及外部交互协议，不放 Todo 规则、插件安装检查或提示词生成实现。
3. 新建 `SelfClaw.AgentCore`：负责模型→工具→模型循环、上下文预算/压缩、事件、终止、取消与运行资源生命周期。
4. AgentCore 面向 `IChatClient`、`ChatOptions` 与明确的模型能力；不强制引用 LlmProvider。应用可以使用 LlmProvider，也可以把自己已有的 `IChatClient` 交给内核。
5. SelfClaw 的模型配置、凭据解密、插件/技能/MCP 选择、任务来源规则、子代理 checkpoint、转录持久化和桌面交互，由宿主适配层承担。
6. 当前范围是上述两个新库及宿主适配。Tooling、Extensions、生图工作台等是否继续拆项目，由其独立复用需求决定，不作为 AgentLoop 独立的前置条件。
7. 当前类库目标为 `net10.0`；独立于 WPF/Windows 不等于支持 .NET Framework 或 .NET 8/9。其他 TFM 需另行验证依赖兼容性，不能只修改项目属性后宣称支持。

## 2. 依赖边界

```mermaid
flowchart TB
    App["第三方应用 / SelfClaw 宿主适配层"]
    Loop["SelfClaw.AgentCore"]
    Contracts["SelfClaw.AgentContracts"]
    Provider["SelfClaw.LlmProvider"]
    Tools["可选工具 / 上下文扩展"]
    AI["Microsoft.Extensions.AI.Abstractions"]
    App --> Loop
    App --> Provider
    App --> Tools
    Loop --> Contracts
    Loop --> AI
    Contracts --> AI
    Tools --> Contracts
    Provider --> AI
```

应用分别组合模型客户端与 AgentLoop，模型选择不由 AgentCore 查询配置主键完成。工具与扩展只需要共享契约，不需要引用 loop 的实现。

| 项目 | 允许的 SelfClaw 依赖 | 不应出现的依赖/知识 |
|---|---|---|
| LlmProvider | 无 | Core、Infrastructure、SQLite、DPAPI、WPF、宿主配置迁移规则 |
| AgentContracts | 无 | provider SDK、持久化、安装目录、具体工具实现、提示词构造 |
| AgentCore | AgentContracts | Core、Infrastructure、LlmProvider、插件/MCP SDK、WPF、宿主表模型 |
| 可选工具/上下文扩展 | AgentContracts；实现自身能力所需的依赖 | 为注册工具而引用 AgentCore |
| SelfClaw 宿主适配层 | 上述库和现有应用域 | 把数据库对象反向暴露为类库必填输入 |

AgentCore 可以为分词、压缩提供默认实现；相应服务仍可替换。无需为了一个图片投递枚举让普通工具引入 OpenAI/Anthropic SDK；图片能力通过 Contracts 中的通用能力描述传递，由宿主把 provider 能力映射过来。

`SelfClaw.Core` 是应用域，不要求为了形式上的“零引用”维持重复运行枚举。共享运行协议可引用 AgentContracts；若持久化语义不同则明确映射，保持现有存储值。AgentContracts 永远不能反向引用 Core。

## 3. AgentCore 的公开面

以下是待实施的契约要求，不代表这些类型已经存在。

### 3.1 最简单的调用路径

普通调用方只需要提供：

- 一个 `IChatClient` 及基础 `ChatOptions`；
- 一组绑定好的函数/工具，可为空；
- 一条或多条输入消息及可选已有上下文；
- 运行限制与可选服务；均应有能独立运行的默认路径。

不要求创建 DI 容器、数据库、工作目录、模型档案 Guid、插件目录或桌面会话。DI 注册只作便利入口，必须存在直接构造入口。

概念示例（API 名称在实施时确定）：

```csharp
using var modelLease = providerFactory.CreateChatClient(connection, model);
var loop = new AgentLoop(modelLease.Client, modelLease.Options, tools);
await foreach (var item in loop.RunAsync(input, cancellationToken))
{
    // 应用消费输出、工具事件和上下文状态变更。
}
```

调用方已有 IChatClient 时直接传入，完全不需要 LlmProvider。Loop 默认借用传入的客户端，不能在运行结束时释放应用共享的模型客户端；由模型工厂创建并交给运行拥有的资源，必须走显式租约。

### 3.2 输入与上下文状态

输入应表达运行意图，不复制 SelfClaw 的数据库结构：

| 概念 | 内核需要 | 宿主负责转换 |
|---|---|---|
| 标识 | 不透明运行/上下文标识，用于关联事件 | 数据库会话 id、导航、任务 id |
| 模型 | IChatClient、ChatOptions、窗口/输出预算、图片投递能力 | ModelProfileId、默认选择、enabled 校验、凭据 |
| 历史 | 有序消息、完整的工具调用/结果关联、压缩摘要与覆盖范围 | MessageRecord、ToolExecutionRecord、转录片段、Blocked 过滤 |
| 工具 | 已授权的绑定集合、工具描述、执行控制语义 | PluginIds/SkillIds/McpServerIds、安装与版本检查 |
| 附件 | 模型内容或可注入读取器解析的内容引用 | 磁盘存储地址、附件仓储、产品尺寸和数量限制 |
| 额外上下文 | 指令、受保护消息、扩展贡献内容 | 子代理完成批次、技能激活及专用提示词 |

库自己的 `AgentState` 应能交给下一轮继续运行；不得要求调用方先把事件落成 SelfClaw 表再重放。调用方提供的集合和可变 ChatMessage 不能被运行就地修改；一次运行的状态与并发运行隔离。

区分运行内状态与可持久化状态。SDK RawRepresentation 和 live-only 图片结果不能默认当作可序列化对象。持久化表示应有明确版本与可重放内容，序列化恢复的契约必须经过工具调用关联、压缩边界和多模态测试。SelfClaw 的 SQL sequence/ThroughToolRunId 等映射留在适配层，不作为内核存储格式。

### 3.3 工具契约与控制语义

工具可以由 AIFunction 提供 schema 与调用入口。内核使用统一结果描述：模型可见内容、执行状态、错误，以及运行控制指示；UI 展示元数据可选。

必须区分“展示分类”和“执行控制”：不能因为工具图标分类是 Ask，就隐式中断工具批次。工具应显式声明“调用后需要模型重新决策”，内核据此结束当前预规划批次、为未执行调用生成对应结果，再发起下一次模型决策。现有 ask_user 的有效和无效问卷都需要这一边界。

普通函数返回值应有默认转换，不要求每个外部函数都手写 SelfClaw 专用结果类型。需要图片、错误或控制语义的工具可返回完整结果契约。

工具源若需要动态解析，`IAgentToolSource` 的输入只包括通用运行上下文，输出包含工具绑定与显式资源租约。静态列表是默认路径，不强迫简单调用方实现 resolver。系统指令/上下文贡献属于独立的上下文扩展协议，不能藏在 AgentCore 私有 lease 中才能使用。

### 3.4 运行服务与生命周期

| 服务/策略 | 内核保证 | 宿主职责 |
|---|---|---|
| 工具审批 | 需要审批且无处理器时拒绝；拒绝不算工具故障 | Vue/toast 或第三方程序自己的交互方式 |
| 执行前屏障 | 屏障成功提交之后才能执行工具；失败不可绕过 | continuation 的 durable checkpoint |
| 用户提问 | 工具可异步等待回答；不受 FullAccess 审批豁免影响 | 只有能回答的运行才绑定提问工具 |
| 动态输入/steer | 在明确边界消费；抢占未开始工具；提交后才纳入上下文 | 输入队列持久化、UI 和 per-conversation 状态 |
| 运行预算 | 请求/工具次数、连续故障、无进展和上下文预算均有终止条件 | 产品默认值与策略配置 |
| 取消 | 调用方取消传播 OperationCanceledException；provider/tool 自发取消按失败处理 | 应用停止、窗口关闭和任务取消 |
| 资源 | 初始化失败、正常完成、异常和提前停止枚举都释放运行拥有的资源 | 共享模型/transport 的生命周期 |

运行实例独占当次状态；共享服务不得保存“当前会话/当前运行”可变字段。事件订阅者提前退出时必须终止生产任务，不允许留下后台无限循环。

成功/失败恰有一个终态；工具调用恰有一个终结结果。取消后的部分状态获取方式需在公开 API 中明确，不能依赖 UI recorder 才能恢复。事件及结果描述同一事实，避免消费者通过字符串错误文案推断状态。

## 4. 上下文与可选能力

AgentCore 保留通用的上下文预算、工具调用/结果成组处理、压缩计划、执行和失败回退。计数服务接收通用模型能力或计数配置，不接收 AiModelProfile。

压缩服务可以有默认实现，但专用压缩模型的配置选择和凭据属于宿主。替换压缩模型时必须使用实际模型的窗口、输出预算和计数规则；失败不能静默丢弃历史。

Todo 不进入 Contracts 的业务实现：

- `TodoToolset` 及参数校验属于可选工具。
- 当前计划的历史解析、旧快照省略、压缩后保留计划段属于该工具配套的上下文贡献实现。
- 内核暴露稳定的上下文单元、保留内容和压缩边界协议，让扩展实现这些行为；扩展不得接触 DirectConversationContext 内部对象。
- 这些协议应支持任意扩展保留事实，而不是名义通用、实际只写死 todo_write。

SelfClaw 子代理结果和技能指令同样由宿主/扩展生成。内核只知道有受保护上下文，不知道 SelfClaw 专用 XML 标签、任务来源枚举或 64 KiB 批次产品限制。

对 SelfClaw 的最终提示词和事件行为仍要求回归一致。移动提示词生成责任可以保持最终字节不变，“不改行为”不限制职责重构。

## 5. 现有代码如何归属

| 当前部分 | 目标 |
|---|---|
| DirectTurnRun 的模型/工具循环、终止判断、NoProgressGuard | AgentCore；预算改成运行策略 |
| DirectToolInvoker 的执行顺序、取消、错误处理 | AgentCore；依赖通用审批/屏障/steer 端口 |
| DirectConversationContext、CompactionPlanner/Step 的通用算法 | AgentCore；替换 app DTO 和 Todo 特判 |
| DirectTokenCounter | 可替换计数服务；移除 AiModelProfile 依赖 |
| DirectContextCompressor | 通用压缩实现；移除 IAiModelCatalog 与配置主键解析 |
| DirectTurnPreparer | 拆为宿主准备输入和内核初始化；不整体搬家 |
| DirectHistoryReplay | 宿主记录→通用历史的映射与内核历史算法分离 |
| DirectTurnCapabilityResolver、DirectCapabilityRules、DirectTurnPolicy | 宿主能力选择、授权和任务策略，不进入 AgentCore |
| TodoPlanHistory、TodoPlanSection、TodoPlanRules | 可选 Todo 能力及上下文实现，不进入 Contracts |
| DirectSystemPrompt 中技能/子代理专用内容 | 宿主/上下文扩展 |
| TurnUsageReporter/CostCalculator 中价格与账务 | 宿主；内核只报告模型用量 |
| Stream events 中直接含应用 DTO 的载荷 | 换为通用事件；宿主再映射到 recorder/UI |

尤其不能以“零 I/O、纯函数”认定某段代码是契约。DirectCapabilityRules 还会经 ExtensionInstallation 检查安装目录；TodoPlanHistory 当前接受 MessageRecord/ToolExecutionRecord。迁移必须修改边界，不存在这些类型无修改就能搬进零依赖库的步骤。

## 6. LlmProvider 当前结论

LlmProvider 已能独立构建、打包和从仓库外的 .NET 10 控制台消费，直接提供 IChatClient、IImageGenerator、IEmbeddingGenerator。只依赖 Microsoft.Extensions.AI.OpenAI 和 Anthropic 包，无其他 SelfClaw 项目引用。

本轮修复后的契约：

- 连接明确指定 Bearer/Header/Query，所有模型操作与模型列表统一应用。SDK 自带认证由连接认证替换，Query 密钥不参与分页游标。
- 厂商 auth 是调用方创建连接时的默认元数据；不会覆盖连接中的显式凭据。显式声明的 header-auth quirk 可再覆盖连接默认放置。
- 每次调用拥有认证/quirk 包装链；底层共享 transport 由调用方拥有。构造失败也清理已创建的链与客户端，清理异常不能遮蔽原始失败。
- OpenAI Chat 与 Responses 支持声明式标量参数表；Responses 不再只读取硬编码白名单。Anthropic/Images/Embeddings 暂不支持参数表，声明后在创建时拒绝，使用其强类型选项或自定义协议引擎。
- DTO 是纯数据；工厂/目录入口校验，图片能力判断由 LlmImageToolCapabilities 提供。
- HasTypedConfiguration、gateLegacySources 和 display.maxOutputTokens 解释已移出类库。宿主负责旧配置优先级与目录兜底，再传 LlmModel.ReasoningEffort、Sampling、Limits 和显式选项。
- 默认 transport 跟随系统代理；SelfClaw 接入时必须传自身出口，保留本地网络 UseProxy=false 的约定。
- 库不负责成本计算、模型默认选择、凭据存储或日志脱敏政策。宿主继续执行其日志约束。

库的详细 API、可复制的厂商描述符及认证/所有权说明见 [LlmProvider README](../SelfClaw.LlmProvider/README.md)。离线流式消费示例见 [LlmProviderProbe](../samples/LlmProviderProbe/Program.cs)，不需要真实密钥。

**宿主仍未接入新库。** 当前测试通过不能证明桌面已经完成 provider 迁移；旧 AiChatClientFactory/adapter 在接入后必须删除，不能长期维持两份协议逻辑。

## 7. 实施顺序

### 阶段 A：固定独立 API 与行为基线

- 按第 3–4 节具体化 Contracts、状态恢复、工具控制与生命周期契约。
- 从现有 SelfClaw 测试提取结构化请求和事件基线，覆盖文本、thinking、工具、图片、Todo、提问、steer、压缩与取消。
- 增加独立 net10.0 测试工程与外部包消费样例；测试不能依赖 WPF 宿主启动。
- 边界断言随可实现边界启用，不长期 Skip。

### 阶段 B：实现独立 AgentCore

- 用模拟 IChatClient + 内存工具跑通循环、状态延续和终止路径。
- 完成普通构造入口及无工具/无扩展/无持久化的默认运行。
- 加入审批、屏障、动态输入、上下文扩展和压缩，保持单次运行所有权。
- 验证第三方自有 IChatClient 可接入，不引用 LlmProvider。

### 阶段 C：接入 SelfClaw 适配层

- 把模型配置/凭据、能力选择、附件、历史、任务策略映射到独立 API。
- 为现有 Todo、ask_user、技能、子代理完成结果实现相应扩展。
- 保留 continuation 工具前 checkpoint、审批无超时拒绝、后台不绑定问答、队列/steer 始终开启等产品不变量。
- 对比最终模型请求、事件与持久化投影；删除被完全替代的运行实现。

### 阶段 D：接入 LlmProvider 与交付验证

- 宿主选择/解密模型并创建 LlmConnection/LlmModel；把客户端租约接入 AgentCore。
- 由宿主提供厂商描述符、必要的网关 quirk 和代理 transport；验证实际提供商参数与日志政策。
- 删除旧 provider 适配和重复配置解释逻辑。
- 完成桌面冒烟及完整 publish 文件夹验证。数据库保持 v33，不迁移、不回填。

阶段 B 的普通调用示例先于大规模文件迁移落地，以真实可用的 API 校验设计。工作量应在契约与上下文扩展具体化后估算，本稿不继续沿用旧文件搬迁方案的天数。

## 8. 验收标准

### 独立使用

1. Contracts、AgentCore、LlmProvider 分别构建与打包。
2. 仓库外控制台仅通过 NuGet 包消费；没有 Core/Infrastructure/Desktop 项目引用，也不继承仓库的构建配置。
3. AgentCore 用外部 IChatClient 与一个函数完成模型→工具→模型→最终回答，完全不引用 LlmProvider。
4. LlmProvider 的离线样例验证真实 SDK 序列化与流式解析；真实 provider 和其他操作系统另列验证结果，不以模拟测试替代。
5. 新建下一轮能消费上轮状态；提前停止枚举、取消、失败初始化和并发运行没有任务/资源残留。

### 行为正确性

- 结构化消息、工具 schema、call id、结果关联、图片形状和必要 RawRepresentation 的 live-only 行为正确。
- 审批拒绝、缺处理器、屏障失败、用户提问重决策边界、steer 抢占均不执行不应执行的工具。
- 调用方取消与 provider/tool 超时区分；请求预算、无进展、连续错误均能终止。
- 压缩成功/失败、模型回退、摘要覆盖边界、受保护内容、Todo 新旧状态跨轮恢复正确。
- SelfClaw 适配层的 prompt/事件快照对齐当前行为；宿主映射保留 CorrelationId 兜底、Blocked 剔除、Interrupted 重放和归属校验。
- 所有 `.NET` 出站在 SelfClaw 内经过既有代理出口，默认模型和凭据约束不变。

### 当前 provider 回归范围

认证矩阵覆盖五个模型协议入口、两种模型列表格式和三种凭据；另覆盖分页查询保留、header-auth 覆盖、共享 handler 复用、包装链释放、部分构造失败、客户端释放失败不遮蔽原异常、Chat/Responses 自定义参数及不支持参数表的明确拒绝。

2026-11-28 本地验证：完整解决方案构建 0 警告、0 错误；LlmProvider 测试 82 项全部通过；Release 打包包含 README 和 net10.0 资产。把样例复制到仓库外，仅引用本地 NuGet 包后，流式输出为 `Standalone streaming works.`。请求由内存 handler 应答，没有使用真实模型或密钥。

## 9. 文档与实现约束

- 本稿覆盖旧 v3 的边界和排期结论，后续不根据旧类名清单机械搬家。
- 公开 DTO 保持纯数据；Contracts 中的接口小而明确，避免把内部服务全部公开。
- 迁移阶段同步更新 pipeline/runtime-flow 与相关功能设计文档；AGENTS.md 仅更新不变量或一行指针。
- 库测试证明独立性，宿主测试证明映射和产品规则，桌面测试证明 UI 行为，三者不能互相替代。
