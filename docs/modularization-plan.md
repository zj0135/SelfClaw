# 模块拆分方案（讨论稿 v5）

> 目标：把核心 AgentLoop 做成可以独立嵌入第三方 .NET 程序的类库。
> 已完成：独立 LlmProvider 修复及提交；AgentContracts / AgentCore 独立循环、上下文规划/压缩/贡献/投影、steer 与输入提交、内容快照和工具运行关联。SelfClaw 宿主尚未接入新库；当前实现见 §7.1，完整设计见 [AgentCore 设计](agent-core-design.md)。
> 本稿以独立 API 和职责边界为准，不以搬文件或改动最少为准。CLI 不纳入本轮设计与迁移计划。
> v5 明确：持久化、重启恢复和跨回合 message queue 由宿主负责；AgentCore 提供可选的当前运行 steer、上下文演进与状态校验，不内置持久化引擎。

## 1. 本轮结论

1. 保留 `SelfClaw.LlmProvider`：零其他 SelfClaw 项目依赖，以提供商为默认入口，内置 OpenAI/Anthropic/DeepSeek，把模型和凭据转换成 M.E.AI 对象，保留自定义提供商扩展。
2. 新建 `SelfClaw.AgentContracts`：只放运行输入/输出、工具契约、上下文状态及外部交互协议，不放 Todo 规则、插件安装检查或提示词生成实现。
3. 新建 `SelfClaw.AgentCore`：负责模型→工具→模型循环、上下文预算/压缩、事件、终止、取消与运行资源生命周期。
4. AgentCore 面向 `IChatClient`、`ChatOptions` 与明确的模型能力；不强制引用 LlmProvider。应用可以使用 LlmProvider，也可以把自己已有的 `IChatClient` 交给内核。
5. SelfClaw 的模型配置、凭据解密、插件/技能/MCP 选择、任务来源规则、子代理 checkpoint、转录持久化和桌面交互，由宿主适配层承担。
6. 当前范围是上述两个新库及宿主适配。Tooling、Extensions、生图工作台等是否继续拆项目，由其独立复用需求决定，不作为 AgentLoop 独立的前置条件。
7. 当前类库目标为 `net10.0`；独立于 WPF/Windows 不等于支持 .NET Framework 或 .NET 8/9。其他 TFM 需另行验证依赖兼容性，不能只修改项目属性后宣称支持。
8. AgentCore 以单次运行作为职责边界：steer 的工具裁决与输入生效机制进入内核；等待下一轮的 message queue、调度、存储格式与重启恢复留在宿主。通用持久化组件和动态工具源不作为核心循环交付前提。
9. 交付目标是完整且可扩展的通用 Agent 内核，SelfClaw 只作为一个消费宿主。公开扩展需要同时验证知识问答/检索、业务操作、无界面后台运行与交互式助手；不能只围绕 Todo 或 SelfClaw 现有内部类型设计。默认实现与可替换策略分开，内核始终维护协议和生命周期不变量。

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

### 2.1 运行、调度与存储的边界

| 能力 | AgentCore | 宿主 |
|---|---|---|
| 当前运行 steer | 受理、生效边界、工具准入、回执与终止结算 | 授权、UI、durable 受理与消费确认 |
| 跨回合 message queue | 接收宿主为一次运行准备的输入 | 排队、编辑、暂停、优先级、启动下一轮、重启恢复 |
| 状态延续 | 一致快照、工具配对、摘要覆盖范围、重建状态校验 | 存储格式和版本、序列化、读写、附件加载 |
| 执行前 checkpoint | 确保屏障成功之后才调用工具 | 写入执行证据、核对提交、处理 lease 与重试 |

内核可以有本轮 steer 的有界内存缓冲，但不自动启动下一轮，不维护会话队列或执行启动恢复扫描。输入提交屏障确认“输入被消费”，工具执行前屏障确认“可以开始产生副作用”，两者语义与接口分开。

## 3. AgentCore 的公开面

以下是完整目标的契约要求。首版已实现的 API 与尚未实现的能力见 §7.1；不能把完整目标当作当前功能清单。

### 3.1 最简单的调用路径

普通调用方只需要提供：

- 一个 `IChatClient` 及基础 `ChatOptions`；
- 一组绑定好的函数/工具，可为空；
- 一条或多条输入消息及可选已有上下文；
- 运行限制与可选服务；均应有能独立运行的默认路径。

不要求创建 DI 容器、数据库、工作目录、模型档案 Guid、插件目录或桌面会话。DI 注册只作便利入口，必须存在直接构造入口。

首版调用示例：

```csharp
using var modelLease = providerFactory.CreateChatClient(connection, model);
var loop = new AgentLoop(modelLease.Client, modelLease.Options, tools);
var input = new AgentInput([new ChatMessage(ChatRole.User, "执行任务")], previousState);
await foreach (var item in loop.RunAsync(input, cancellationToken))
{
    // AgentModelUpdate / AgentToolStarted / AgentToolCompleted / AgentCompleted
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

状态延续不要求内核实现持久化。AgentCore 输出通用状态，并校验宿主重建后的调用/结果关联、上下文顺序和摘要覆盖边界；宿主选择保存内容、存储格式与版本，并负责序列化、读取及附件加载。SDK RawRepresentation 和 live-only 图片结果不能默认当作可序列化对象。SelfClaw 的 SQL sequence/ThroughToolRunId 等映射留在适配层。

通用序列化辅助可以将来独立提供，不作为 AgentCore 必备能力。执行前 checkpoint 可能包含尚未闭合的调用，应与可续聊状态明确区分；重启后的任务收敛与是否重试由宿主决定，内核不恢复半截模型流，也不自动重跑历史工具。详细状态边界见 [AgentCore 设计 §3](agent-core-design.md#3-状态延续与持久化边界)。

### 3.3 工具契约与控制语义

工具可以由 AIFunction 提供 schema 与调用入口。内核使用统一结果描述：模型可见内容、执行状态、错误，以及运行控制指示；UI 展示元数据可选。

必须区分“展示分类”和“执行控制”：不能因为工具图标分类是 Ask，就隐式中断工具批次。工具应显式声明“调用后需要模型重新决策”，内核据此结束当前预规划批次、为未执行调用生成对应结果，再发起下一次模型决策。现有 ask_user 的有效和无效问卷都需要这一边界。

普通函数返回值应有默认转换，不要求每个外部函数都手写 SelfClaw 专用结果类型。需要图片、错误或控制语义的工具可返回完整结果契约。

静态工具列表是默认路径，宿主准备绑定并拥有资源。动态工具源按实际需求补充，不作为后续必做前置；若需要 `IAgentToolSource`，其输入只包括通用运行上下文，输出包含工具绑定与显式资源租约，不强迫简单调用方实现 resolver。系统指令/上下文贡献属于独立的上下文扩展协议，不能藏在 AgentCore 私有 lease 中才能使用。

### 3.4 运行服务与生命周期

| 服务/策略 | 内核保证 | 宿主职责 |
|---|---|---|
| 工具审批 | 需要审批且无处理器时拒绝；拒绝不算工具故障 | Vue/toast 或第三方程序自己的交互方式 |
| 执行前屏障 | 屏障成功提交之后才能执行工具；失败不可绕过 | continuation 的 durable checkpoint |
| 用户提问 | 工具可异步等待回答；不受 FullAccess 审批豁免影响 | 只有能回答的运行才绑定提问工具 |
| 动态输入/steer | 可选；在明确边界生效；抢占未获执行许可的工具；输入提交确认后纳入上下文 | 输入授权、队列提升、消费事务与 UI |
| 跨回合 message queue | 不调度下一轮；本轮剩余输入明确结算 | 排队、暂停/清空、下一轮启动及重启恢复 |
| 状态延续 | 输出与校验通用状态；明确完整历史和执行快照的区别 | 序列化、格式版本、数据库和重启策略 |
| 运行预算 | 请求/工具次数、连续故障、无进展和上下文预算均有终止条件 | 产品默认值与策略配置 |
| 取消 | 调用方取消传播 OperationCanceledException；provider/tool 自发取消按失败处理 | 应用停止、窗口关闭和任务取消 |
| 资源 | 初始化失败、正常完成、异常和提前停止枚举都释放运行拥有的资源 | 共享模型/transport 的生命周期 |

运行实例独占当次状态；共享服务不得保存“当前会话/当前运行”可变字段。事件订阅者提前退出时必须终止生产任务，不允许留下后台无限循环。

成功/失败恰有一个终态；工具调用恰有一个终结结果。取消后的部分状态获取方式需在公开 API 中明确，不能依赖 UI recorder 才能恢复。事件及结果描述同一事实，避免消费者通过字符串错误文案推断状态。

### 3.5 当前运行 steer 的补充要求

steer 使用针对 AgentRun 的可选输入端口，区分受理与生效。每个已受理输入都有稳定标识和最终处理结果；重复投递不能重复插入消息，容量与累计受理数量均有界。暂存缓冲不跨运行存活；未生效输入是否转回队列由宿主决定。

输入受理与工具最后执行准入由同一运行内裁决点排序：steer 先赢则跳过尚未取得许可的调用，工具许可先赢则完成该次 checkpoint/执行。被取代的审批必须结束且拒绝迟到批准，不能把取消异常当作 steer 决策。审批接口已返回 Approved / Denied / Superseded 明确决策，工具跳过有结构化原因。

模型流完整读取、工具调用/结果闭合后才追加用户消息。宿主可以提供输入提交服务，纯内存使用者走默认确认。提交已知成功与提交结果不确定必须分别处理；后者停止运行并交给宿主核对，不能自动重投。最终回答后检查待处理输入与关闭入口必须原子裁决；取消/异常/提前停止枚举均结算全部输入等待。

这些机制已在独立内核实现；宿主 SQL/队列映射仍待接入。生命周期、审批抢占、提交与终止竞态的完整规则见 [AgentCore 设计 §5](agent-core-design.md#5-可选-steer只作用于当前运行)。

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

具体实现遵循 [AgentCore 设计 §4](agent-core-design.md#4-上下文预算压缩与扩展)：完整上下文单元是权威表示；计数与请求使用同一投影；窗口与输出预留由宿主提供；压缩先生成并校验候选，成功后才替换摘要和覆盖范围。未知计数采用显式策略，压缩失败保留旧状态，受保护内容本身超窗也必须报告。扩展以隔离快照输入、贡献输出，不直接修改内核对象。

当前 IAgentCompactionPlanner、IAgentContextCompressor 和 IAgentContextProjector 分别允许调用方替换触发/候选选择、摘要生成与声明式请求投影；IAgentContextContributor 提供有来源权限、作用域、替换和移除规则的通用贡献。内核统一校验保护、关联、预算及应用版本。摘要结果仍限定文本，投影不能任意改写消息。可扩展性边界和现有限制见 [AgentCore 设计 §2.3](agent-core-design.md#23-扩展策略与内核保证) 与 [§4.5](agent-core-design.md#45-压缩的抽象层次与现有限制)。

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
| message queue、输入受理/派发、promote/pause/retry、输入仓储 | 宿主；仅把已授权的当前运行输入接入 AgentCore |
| DirectTurnInputSession | 运行内输入与等待/关闭机制进内核；SQL claim/commit、recorder 事务协调留宿主 |
| SqliteStartupRecovery、子代理/自动化恢复与 delivery checkpoint 存储 | 宿主；不迁移到 AgentCore，不自动重跑历史工具 |

尤其不能以“零 I/O、纯函数”认定某段代码是契约。DirectCapabilityRules 还会经 ExtensionInstallation 检查安装目录；TodoPlanHistory 当前接受 MessageRecord/ToolExecutionRecord。迁移必须修改边界，不存在这些类型无修改就能搬进零依赖库的步骤。

## 6. LlmProvider 当前结论

LlmProvider 已能独立构建、打包和从仓库外的 .NET 10 控制台消费，直接提供 IChatClient、IImageGenerator、IEmbeddingGenerator。只依赖 Microsoft.Extensions.AI.OpenAI 和 Anthropic 包，无其他 SelfClaw 项目引用。

本轮修复后的契约：

- 提供商通用接入知识由独立库维护；ILlmProvider 各自组合描述符、参数策略、协议扩展和模型发现。LlmProviderRegistry.CreateDefault 提供 OpenAI/Anthropic/DeepSeek；调用方实现 ILlmProvider 走同一执行链，提供商局部扩展互不影响。配置文件、目录扫描及配置来源由调用方负责。
- LlmClientFactory.CreateDefault/CreateConnection 提供简单入口，模型 Protocol 可省略并按操作解析默认值；不替调用方选择模型。DeepSeek 首版覆盖 Chat Completions、思考参数、工具回放及模型发现；Qwen 未接入。
- 连接明确指定 Bearer/Header/Query，所有模型操作与模型列表统一应用。SDK 自带认证由连接认证替换，Query 密钥不参与分页游标。
- 厂商 auth 由 CreateConnection 应用为默认认证；不会覆盖连接中的显式凭据。显式声明的 header-auth quirk 可再覆盖连接默认放置。
- 每次调用拥有认证/quirk 包装链；底层共享 transport 由调用方拥有。构造失败也清理已创建的链与客户端，清理异常不能遮蔽原始失败。
- OpenAI Chat 与 Responses 支持声明式标量参数表；Responses 不再只读取硬编码白名单。Anthropic/Images/Embeddings 暂不支持参数表，声明后在创建时拒绝，使用其强类型选项或自定义协议引擎。
- DTO 是纯数据；提供商注册/工厂入口校验，ProviderDescriptors 暴露只读元数据快照，图片能力判断由 LlmImageToolCapabilities 提供。
- Chat reasoning_content 回放由提供商显式声明；DeepSeek 开启，OpenAI 关闭。需要该行为的调用方提供商设置 LlmVendorProtocol.ReplayReasoning；Responses SDK 工具信息补偿保留在协议引擎。
- HasTypedConfiguration、gateLegacySources 和 display.maxOutputTokens 解释已移出类库。宿主负责旧配置优先级与目录兜底，再传 LlmModel.ReasoningEffort、Sampling、Limits 和显式选项。
- 默认 transport 跟随系统代理；SelfClaw 接入时必须传自身出口，保留本地网络 UseProxy=false 的约定。
- 库不负责成本计算、模型默认选择、凭据存储或日志脱敏政策。宿主继续执行其日志约束。

库的详细 API、调用方提供商实现示例及认证/所有权说明见 [LlmProvider README](../SelfClaw.LlmProvider/README.md)。

**宿主仍未接入新库。** 当前测试通过不能证明桌面已经完成 provider 迁移；旧 AiChatClientFactory/adapter 在接入后必须删除，不能长期维持两份协议逻辑。

## 7. 实施顺序

### 7.1 当前落地状态（2026-11-28）

LlmProvider 已提交为 `c3197d2`（`fix(llm-provider): harden standalone authentication and lifecycle`）。阶段 A/B 已新增两个独立的 `net10.0` 类库，核心扩展与运行输入已实现：

| 项目 | 当前内容 | 依赖 |
|---|---|---|
| SelfClaw.AgentContracts | 输入/状态、工具与事件、审批/执行快照、计数/规划/压缩/贡献/投影、steer 与提交确认契约 | 仅 Microsoft.Extensions.AI.Abstractions 10.10.0 |
| SelfClaw.AgentCore | AgentLoop、运行句柄、流式循环、上下文管理与默认策略、steer 裁决与结算及生命周期 | 仅 AgentContracts 项目及其传递的 M.E.AI 抽象 |

两个类库均按 LlmProvider 的能力目录组织，能力内使用 Abstractions / Dtos / Implementations，异常归入 Errors，命名空间随目录调整。Contracts 的根级 DTO 归入 Runtime/Dtos；AgentCore 的循环入口归入 Runtime/Implementations，工具工厂归入 Tools/Implementations，上下文默认策略归入 Context/Implementations。调用方更新 using 后重新编译，具体结构和接入代码见两库 README。

中央版本文件中原先未使用的 Abstractions 10.4.0 条目已对齐到 10.10.0，与现有 M.E.AI/OpenAI 包实际使用的版本一致。

已实现：

- 直接传入 IChatClient、可选 ChatOptions 和 AgentTool 集合；普通 AIFunction 与普通委托均可调用。不需要 LlmProvider、DI 或持久化设施。
- 完整模型→工具→模型循环，流式更新与 usage；校验完成原因、空/重复调用 ID、错误响应，截断响应不执行工具。
- 输入、事件和运行消息快照隔离；AgentState 可直接用于下一轮。图片工具结果保留 M.E.AI 内容结构，协议与模型支持仍由外部客户端负责。
- 审批缺失时拒绝需要审批的工具；审批通过后才进入执行前屏障，屏障成功后才执行。审批/屏障异常终止整个批次。
- 工具绑定或结果可声明 RequireModelDecision；无须以工具名称或 UI 分类决定中断。剩余调用生成 Skipped 结果后重新请求模型。
- 请求/工具次数、连续失败、重复批次预算；未知工具、参数错误、工具自身超时交回模型纠正。
- AgentRun 单消费者句柄、32 项有界事件队列、提前退出取消并等待生产者、调用方取消与外部超时区分。Completion 提供取消后的闭合状态，已接受的每个工具调用都有对应结果。
- 客户端、函数与服务由调用方拥有。运行仅拥有自己的状态、事件队列、取消源与模型枚举，不释放共享客户端。
- 每次模型请求前通过 IAgentTokenCounter 检查输入与输出预留；未知计数采用显式 Allow/Reject 策略，不伪造可用 token 值。
- AgentContextPolicy 与 IAgentContextCompressor 控制压缩；候选计数可用、严格变小且能放入窗口后才替换状态，失败保留原历史。
- 内部按完整工具批次分组；系统指令、本轮输入及主模型尚未读取的最新工具结果受到保护。跨轮后 CurrentRun 保护解除，Persistent 保留。
- AgentState.Context 携带单元 span、摘要与覆盖区间，支持宿主保存/重建后的关联与边界校验；摘要不会重复存入 Messages。
- ModelContextCompressor 使用独立客户端、计数器、窗口和输出上限；压缩尝试和用量单独报告，图片转为摘要占位，无隐式模型回退或工具调用。
- IAgentCompactionPlanner 可替换触发、合法候选选择和摘要额度；IAgentContextProjector 声明摘要角色/位置及贡献顺序，拒绝遗漏/重复与权限提升。
- IAgentContextContributor 支持初始化、请求准备和工具批次完成边界，来源顺序、整次边界原子更新、显式 Replace/移除和 Request/Run/Conversation 作用域。检索内容按请求刷新，业务状态可跨轮保留，所有有效贡献参与预算。
- AgentRun.SubmitInputAsync / WaitForInputAsync 提供有界输入、同 ID 去重、受理与生效分离及完整终态；AgentResult.Inputs 在事件消费取消后仍可读。
- steer 与工具许可共用裁决点；审批中断后等待退出，迟到批准无效；工具先获许可则完成 checkpoint/执行。压缩/检索准备期间的新输入在模型请求准入前消费并重新准备。
- IAgentInputCommitter 区分 Committed / NotCommitted / Uncertain，已知成功后取消仍保留 Applied，异常/取消导致提交未知时不自动重投；纯内存不要求此服务。
- IAgentExecutionBarrier 使用 AgentExecutionSnapshot，显式带 RunId、Context、PendingCalls；与输入提交屏障和可续聊状态区分。
- 审批、执行屏障和函数调用使用 AgentToolInvocationContext 关联运行；函数上下文由内核注入，不进入模型 schema，不接受模型同名参数伪造运行身份。
- 内容与注释逐类型复制，图片字节和嵌套载荷隔离，不透明 SDK 元数据按不可变对象借用；连续图片跟随段与工具往返成组，显式 span 同样校验。

当前状态边界：AgentState 支持内存续聊及宿主重建；Messages 保存未被摘要覆盖的原消息，Context 保存分组/摘要元数据，完整 UI 历史由宿主另存。未完成模型响应的增量保留在事件中，不进入可续跑历史。RawRepresentation、任意 SDK 元数据和选项委托按不可变对象借用；它们不是持久化载荷。屏障收到的快照可能包含未执行调用，适用于 checkpoint，不能直接视作闭合的下一轮历史。

**尚未实现，不能据此宣称全部拆分/行为对齐已完成：** 同一助手多调用消息内的细粒度压缩锚点、任意替代消息形式的压缩、通用图片投递转换、provider 实测用量参与触发及自动备用压缩模型编排。动态工具源与资源租约按需要另补。持久化格式/版本、跨回合队列与重启恢复属于宿主，不列为 AgentCore 待实现功能。SelfClaw 宿主的历史/附件/模型能力映射、Todo/问答/子代理适配与旧运行器删除仍属于阶段 C；LlmProvider 的宿主接入仍属于阶段 D。本轮不切换现有桌面执行链。

已落地 API 的所有权、事件顺序、工具策略、使用限制与调用代码见 [AgentCore README](../SelfClaw.AgentCore/README.md)；契约见 [AgentContracts README](../SelfClaw.AgentContracts/README.md)。后续能力先通过独立包的临时验证，再做宿主适配；验证工程使用后删除，不保留在仓库。

2026-11-29 的 49 项定向回归覆盖内容快照、连续图片关联、并发运行身份、审批与工具准入、输入提交三态和取消清理；先以项目引用执行，再以仓库外 NuGet 包执行。临时验证工程随后删除。当前验证使用 Windows 上的模拟模型，不包含真实 provider、其他操作系统或桌面接入。当前实现细节、验证范围和限制见 [AgentCore 设计 §7.1](agent-core-design.md#71-核心与扩展实现2026-11-29)。

完整解决方案构建 0 警告、0 错误。Contracts / AgentCore Release 包包含 README 与 net10.0 资产，NuGet 依赖为 AgentCore → AgentContracts → M.E.AI.Abstractions。仓库外消费不引用宿主工程，也不向公共源发布验证包。

### 阶段 A：固定独立 API 与行为基线

- 按第 3–4 节及配套 AgentCore 设计具体化 Contracts、状态延续/重建校验、工具控制与生命周期契约；存储与调度留在宿主。
- 从现有 SelfClaw 测试提取结构化请求和事件基线，覆盖文本、thinking、工具、图片、Todo、提问、steer、压缩与取消。
- 独立行为验收不依赖 WPF 宿主启动；临时工程完成测试与外部包消费验证后删除，不保留样例项目。
- 边界断言随可实现边界启用，不长期 Skip。

### 阶段 B：实现独立 AgentCore

基础路径及以下核心能力已实现并通过独立测试；保留普通构造入口及无工具/无扩展/无持久化的默认运行。详细交付与剩余范围以 §7.1 为准：

1. 上下文单元与保护基础、计数、窗口预算、压缩规划和执行。
2. 可选 steer、审批终结、输入回执及输入提交屏障，提供无需持久化的内存路径。
3. 通用上下文贡献、包含摘要的状态重建校验，以及区分执行快照与可续聊状态。

单次运行保持唯一所有权；动态工具源/租约按实际需求补充，不引入持久化引擎或跨回合队列服务。持续验证第三方自有 IChatClient 可接入，不引用 LlmProvider。

### 阶段 C0：宿主侧分层解耦（已完成，见 [宿主架构解耦与分层重构设计](host-modularization-design.md)）

- 已完成主动裁撤桌面宠物与旧 CLI 子进程实现（SQLite schema 升版至 v34，仅保留 `IAgentChatRuntime` / `IAgentRuntimeAdapter` / `DispatchingAgentChatRuntime` 等外部运行时接口骨架待后续 ACP），并在保持 Direct / Provider 其余业务行为不变的前提下完成宿主五层拆分：
  - `SelfClaw.Core`（纯 `net10.0`，零包依赖与零项目引用）
  - `SelfClaw.Platform.Windows`（`net10.0-windows10.0.19041.0`，无 `UseWPF`，承接 DPAPI / 注册表代理 / JobObject / Shell 探测 / ConPTY / WinUI Toast / 单实例 / HWND 窗口控制）
  - `SelfClaw.Infrastructure`（降回纯 `net10.0`，承接 SQLite v34 / TickerQ 调度适配 / Extensions / Git / 生图存储 / Direct 宿主适配）
  - `SelfClaw.Application`（纯 `net10.0`，仅引用 `Core`，收拢回合引擎、输入队列、子代理、自动化、工作台编排与显式生命周期协调）
  - `SelfClaw.Presentation`（纯 `net10.0`，仅引用 `Core` + `Application`，承接 10 个聚焦 ViewModel、不可变呈现契约与投影）
  - `SelfClaw.Desktop`（极薄 WPF + WebView2 外壳：组合根、`App`/`MainWindow`/托盘/WPF 平台胶水及 `WebView/Bridges` + `WebView/Delivery` 薄协议层）
- `SelfClaw.Tests` 已按上述目标层重整，并配备 `AssemblyDependencyGuardTests` 自动反射门禁。后续在此分层基线上推进下述内核接入阶段（阶段 D 与阶段 C，均需独立验证与审批）。

### 阶段 C：接入 SelfClaw 适配层

- 把模型配置/凭据、能力选择、附件、历史、任务策略映射到独立 API。
- 为现有 Todo、ask_user、技能、子代理完成结果实现相应扩展。
- 保留宿主队列与启动恢复，将受理/消费事实映射到内核回执；同一工具仅由一套执行准入裁决控制，数据库领取状态不能替代内核执行许可。
- 保留 continuation 工具前 checkpoint、审批无超时拒绝、后台不绑定问答、队列/steer 始终开启等产品不变量。
- 对比最终模型请求、事件与持久化投影；删除被完全替代的运行实现。

### 阶段 D：接入 LlmProvider 与交付验证

- 宿主选择/解密模型并创建 LlmConnection/LlmModel；把客户端租约接入 AgentCore。
- 宿主消费内置提供商，通过 ILlmProvider 补充自定义接入、必要的网关 quirk 和代理 transport；验证实际提供商参数与日志政策。
- 删除旧 provider 适配和重复配置解释逻辑。
- 完成桌面冒烟及完整 publish 文件夹验证。数据库保持 v34，不迁移、不回填。

阶段 B 的普通调用示例先于大规模文件迁移落地，以真实可用的 API 校验设计。工作量应在契约与上下文扩展具体化后估算，本稿不继续沿用旧文件搬迁方案的天数。

## 8. 验收标准

### 独立使用

1. Contracts、AgentCore、LlmProvider 分别构建与打包。
2. 仓库外控制台仅通过 NuGet 包消费；没有 Core/Infrastructure/Desktop 项目引用，也不继承仓库的构建配置。
3. AgentCore 用外部 IChatClient 与一个函数完成模型→工具→模型→最终回答，完全不引用 LlmProvider。
4. LlmProvider 通过临时离线工程验证真实 SDK 序列化与流式解析，验证后删除工程；真实 provider 和其他操作系统另列验证结果，不以模拟测试替代。
5. 新建下一轮能消费上轮状态；提前停止枚举、取消、失败初始化和并发运行没有任务/资源残留。
6. steer 与输入提交使用纯内存服务也能完成；不要求队列仓储或数据库。宿主可以用自己的存储格式重建通用状态并继续运行。

### 行为正确性

- 结构化消息、工具 schema、call id、结果关联、图片形状和必要 RawRepresentation 的 live-only 行为正确。
- 审批拒绝、缺处理器、屏障失败、用户提问重决策边界、steer 抢占均不执行不应执行的工具。
- 调用方取消与 provider/tool 超时区分；请求预算、无进展、连续错误均能终止。
- 压缩成功/失败、模型回退、摘要覆盖边界、受保护内容、Todo 新旧状态跨轮恢复正确。
- SelfClaw 适配层的 prompt/事件快照对齐当前行为；宿主映射保留 CorrelationId 兜底、Blocked 剔除、Interrupted 重放和归属校验。
- 所有 `.NET` 出站在 SelfClaw 内经过既有代理出口，默认模型和凭据约束不变。
- steer 覆盖重复/冲突输入、容量上限、审批被取代、输入与工具许可竞争、最终回答与入口关闭竞争，以及提前停止枚举后的全部回执结算。
- 输入提交覆盖成功后取消、确定失败和结果不确定；不能重复消费或在未确认时向模型投递新消息。宿主负责核对跨进程提交事实。
- 状态重建覆盖摘要边界、受保护内容与多模态；未闭合执行快照不能直接作为下一轮历史；内核不自动重放工具或调度队列。

分阶段测试矩阵见 [AgentCore 设计 §8](agent-core-design.md#8-验收矩阵)。本次定向验证范围见 §7.1；真实宿主事务、桌面接入及尚未实现的扩展不计入这些结果。

### 当前 provider 回归范围

提供商职责、当前接入范围和最近验证记录见 [LlmProvider 设计](llm-provider-abstraction-design.md)。内置与调用方提供商都通过 ILlmProvider 验证，不要求配置文件或外部目录。

认证矩阵覆盖五个模型协议入口、两种模型列表格式和三种凭据；另覆盖分页查询保留、header-auth 覆盖、共享 handler 复用、包装链释放、部分构造失败、客户端释放失败不遮蔽原异常、Chat/Responses 自定义参数及不支持参数表的明确拒绝。

2026-11-28 LlmProvider 修复提交前的验证：完整解决方案构建 0 警告、0 错误；LlmProvider 测试 82 项全部通过；Release 打包包含 README 和 net10.0 资产。把样例复制到仓库外，仅引用本地 NuGet 包后，流式输出为 `Standalone streaming works.`。请求由内存 handler 应答，没有使用真实模型或密钥。新增 AgentCore 后的构建与回归结果另见 §7.1。

## 9. 文档与实现约束

- 本稿及配套 AgentCore 设计覆盖旧方案的边界和排期结论；尤其不再把持久化协议、跨回合队列作为内核必做项，后续不根据旧类名清单机械搬家。
- 公开 DTO 保持纯数据；Contracts 中的接口小而明确，避免把内部服务全部公开。
- 迁移阶段同步更新 pipeline/runtime-flow 与相关功能设计文档；AGENTS.md 仅更新不变量或一行指针。
- 库测试证明独立性，宿主测试证明映射和产品规则，桌面测试证明 UI 行为，三者不能互相替代。
