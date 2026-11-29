# SelfClaw.AgentCore

可直接嵌入第三方 .NET 10 程序的流式 AgentLoop。只引用 `SelfClaw.AgentContracts`，通过它使用 M.E.AI 抽象。不需要 SelfClaw.Core、Infrastructure、LlmProvider、WPF、数据库、DI 容器或工作目录。

## 项目结构与命名

与 LlmProvider 一致，按能力组织目录：`Abstractions` 放接口，`Dtos` 放纯数据及枚举，`Implementations` 放行为，异常放 `Errors`；命名空间与目录一致。公开运行契约和扩展接口统一在 AgentContracts，本项目提供实现。内部类型继续使用 internal，目录名称不表示公开权限。

```text
SelfClaw.AgentCore/
  Runtime/Implementations/   AgentLoop、AgentRun、循环推进、快照与校验
  Context/Implementations/   上下文管理、预算、规划、压缩、贡献与投影
  Context/Dtos/              内部已准备请求数据
  Inputs/Implementations/    steer 受理、提交与结算
  Inputs/Dtos/               内部输入批次数据
  Tools/Implementations/    工具工厂与执行器
  Errors/                   内部执行异常
```

常用公开入口：

| 命名空间 | 类型 |
|---|---|
| `SelfClaw.AgentCore.Runtime.Implementations` | AgentLoop、AgentRun |
| `SelfClaw.AgentCore.Context.Implementations` | DefaultCompactionPlanner、DefaultContextProjector、ModelContextCompressor |
| `SelfClaw.AgentCore.Tools.Implementations` | AgentToolFactory |
| `SelfClaw.AgentContracts.Runtime.Dtos` | AgentInput、AgentState、AgentServices、AgentLimits、AgentResult 等 |
| `SelfClaw.AgentContracts.<能力>.Abstractions` | Context / Inputs / Tools 的扩展接口 |
| `SelfClaw.AgentContracts.<能力>.Dtos` | Context / Inputs / Tools / Events 的数据与事件 |

命名空间与目录保持一致；审批与执行屏障的调用参数使用下文的 AgentToolInvocationContext。

## 最小调用

`client` 是调用方已有的 `Microsoft.Extensions.AI.IChatClient`。可以来自任意 provider 适配器，也可以由可选的 SelfClaw.LlmProvider 创建。传入直接返回模型响应的客户端；不要再套一层自动工具调用中间件，否则会绕过内核的审批、屏障与调用预算。

```csharp
using Microsoft.Extensions.AI;
using SelfClaw.AgentContracts.Events.Dtos;
using SelfClaw.AgentContracts.Runtime.Dtos;
using SelfClaw.AgentCore.Runtime.Implementations;
using SelfClaw.AgentCore.Tools.Implementations;

var add = AgentToolFactory.Create((int left, int right) => left + right, "add");
var loop = new AgentLoop(client, tools: [add]);
AgentState? state = null;

await foreach (var item in loop.RunAsync(
    new AgentInput([new ChatMessage(ChatRole.User, "2 + 3 等于多少？")]), cancellationToken))
{
    if (item is AgentModelUpdate update)
        Console.Write(update.Update.Text);
    if (item is AgentCompleted completed)
        state = completed.Result.State;
}

// 下一轮：new AgentInput([new ChatMessage(ChatRole.User, "继续")], state)
```

已有 AIFunction 可以通过 `new AgentTool(function)` 传入；无需使用工厂。普通返回值会自动转换为模型结果。需要返回图片、结构化错误或控制指示时，使用 `AgentToolFactory.Create` 包装返回 `AgentToolResult` 的方法，或自行设置 AIFunction 的 MarshalResult 保留原始返回值。

## 状态与生命周期

需要在取消之后读取状态时，保留运行句柄：

```csharp
await using var run = loop.CreateRun(input, cancellationToken);
try
{
    await foreach (var item in run.ReadEventsAsync())
    {
        // 消费事件；break 会取消并等待生产任务退出。
    }
}
catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
{
    // 由应用决定如何呈现取消。
}
AgentResult result = await run.Completion;
```

- `CreateRun` 拍摄输入快照；首次枚举 `ReadEventsAsync` 才启动。每个句柄只允许一个消费者。
- 事件使用容量为 32 的有界 Channel；先消费事件或 Dispose，再 await Completion，避免因背压等待。未启动的句柄 Dispose 后同样能取得取消状态。
- 完整消费的成功/失败运行恰有一个 `AgentCompleted`。调用方取消会从事件枚举传播 OperationCanceledException；Completion 返回包含取消状态的 AgentResult。取消或提前退出后不保证继续投递事件，以 Completion 为准。
- Dispose 会取消并等待生产任务、模型枚举及当前工具退出。外部客户端、工具和审批/屏障实现必须响应 CancellationToken；内核无法强制终止不合作的第三方代码。
- 模型、AIFunction 和服务均由调用方拥有，内核不会 Dispose 它们。并发复用 AgentLoop 时，这些对象也必须支持并发，或者由调用方为每次运行分别创建。
- 状态只纳入完整且通过协议检查的模型响应。未完成响应的增量只存在于事件中；已接受的工具调用即使被中断，也在最终状态中有且只有一个对应结果。
- 输入、事件、工具参数、模型消息与普通结果均有独立的数据快照。M.E.AI 内容逐类型复制可变载荷、图片字节、嵌套内容和注释，保留 reasoning 签名。RawRepresentation、AdditionalProperties 中的任意 SDK 对象以及 ChatOptions 中的委托按不可变对象借用，不要求可 JSON 序列化；调用方与适配器不得修改这些不透明对象。未知内容/注释派生类型明确拒绝，宿主或客户端适配器应先转换为受支持的 M.E.AI 内容。
- AgentState 支持同进程下一轮使用；宿主也可加载自己的历史并构造消息。序列化、存储格式与版本、附件加载及重启恢复由宿主负责；直接序列化整个 AgentState 不保证保留任意 SDK 内容。状态已包含可选的上下文分组、保护属性、摘要与覆盖范围，使用方式见下文。

## 工具执行与终止

`AgentTool.RequiresApproval` 默认为 false，表示调用方已授权绑定的工具。设为 true 后，没有 `IAgentToolApproval` 或返回 `AgentApprovalDecision.Denied` 都会拒绝执行；批准返回 `Approved`，内核不设置审批超时。审批服务抛异常会终止运行，不能继续执行后续工具。`Superseded` 表示审批被已受理的新输入取代；没有对应输入时返回该值属于契约错误。

通过 `new AgentServices(approval, executionBarrier)` 注入服务。执行顺序是审批 → 最后执行准入 → `BeforeToolAsync` → 函数调用。屏障取得 `AgentExecutionSnapshot(RunId, Context, PendingCalls)`，其中 Context 可能包含未闭合工具调用，PendingCalls 包含本次即将执行及其后的调用。它用于 durable checkpoint；宿主必须先核对副作用和补齐结果，不能直接作为下一轮历史。屏障失败立即终止运行。`AgentToolStarted` 表示开始处理一个调用，发生在审批之前；它不表示函数已经执行。

审批 `RequestApprovalAsync(invocation, token)` 与屏障 `BeforeToolAsync(invocation, snapshot, token)` 均接收 `AgentToolInvocationContext(RunId, Call)`。共享服务用 `(RunId, Call.CallId)` 关联请求，CallId 本身只保证运行内唯一。各阶段收到独立参数快照，修改审批或屏障参数不会改变实际函数入参。

通过工厂创建的函数可以直接声明 `AgentToolInvocationContext` 参数；内核注入此参数并从模型 schema 中排除，模型提供的同名参数不会替代它：

```csharp
using SelfClaw.AgentContracts.Tools.Dtos;

var inspect = AgentToolFactory.Create(
    (string path, AgentToolInvocationContext invocation) =>
        new { path, runId = invocation.RunId, callId = invocation.Call.CallId },
    "inspect");
```

只引用 Contracts 的自定义 AIFunction 可从 `arguments.Context[nameof(AgentToolInvocationContext)]` 读取相同的类型化上下文；该字典与模型参数字典分离。宿主按 RunId 关联自己的权限与业务状态，不需要把应用会话类型或 DI 服务放入内核。

`AgentToolControl.RequireModelDecision` 可由工具绑定或结果声明：结束当前预规划批次，为其余调用生成 Skipped 结果，再请求模型作出新决策。绑定上的控制在参数错误、工具失败或拒绝时同样生效，适用于宿主提供的交互工具；内核不认识 ask_user、Todo 或 UI 分类。

默认限制为 32 次模型请求、128 次工具调用处理、3 次连续工具失败和 5 个完全相同的连续工具批次。审批拒绝不计为工具失败。最后一次可用模型请求若仍要求工具，则关闭调用并以 RequestLimit 终止，避免执行后没有预算让模型处理结果。未知工具、参数错误和工具自身超时作为失败结果交回模型；调用方取消始终传播。屏障与审批异常有独立终止原因。

模型响应必须提供 Stop 或 ToolCalls 完成原因。Length、ContentFilter、ErrorContent、重复/空调用 ID、缺失完成原因等不会触发工具。流会读到结束，包括完成原因之后的 usage。结构化图片内容通过 M.E.AI 传递；具体模型是否支持以及协议转换由客户端/宿主负责。

工具统一经绑定集合注册，`ChatOptions.Tools` 不允许另行携带工具。当前为顺序执行，不自动重试有副作用的函数。

## 上下文预算与压缩

通过可选 `AgentContextPolicy` 指定窗口和压缩策略，通过 `AgentServices` 提供计数器与压缩器。保持原构造方式时，不限制未知的模型窗口，也不会自动发起压缩请求。

```csharp
using SelfClaw.AgentContracts.Context.Dtos;
using SelfClaw.AgentCore.Context.Implementations;

// mainCounter / summaryCounter 实现 IAgentTokenCounter，分别匹配各自模型的计数规则。
var compressor = new ModelContextCompressor(
    summaryClient, summaryCounter, contextWindowTokens: 32_000,
    options: new ChatOptions { ModelId = "summary-model", MaxOutputTokens = 1024 });

var loop = new AgentLoop(
    mainClient,
    options: new ChatOptions { MaxOutputTokens = 4096 },
    tools: tools,
    services: new AgentServices(TokenCounter: mainCounter, ContextCompressor: compressor),
    contextPolicy: new AgentContextPolicy(
        ContextWindowTokens: 128_000,
        OutputTokenReserve: 4096,
        CompactionTriggerRatio: 0.8,
        KeepRecentUnits: 2,
        MaxCompactionAttempts: 2,
        MaxSummaryTokens: 1024,
        UnknownTokenPolicy: AgentUnknownTokenPolicy.Reject));
```

`IAgentTokenCounter.CountAsync` 接收实际准备发送的完整消息和 ChatOptions 快照，包括工具 schema 与结构化图片。实现返回 `AgentTokenCount(InputTokens, IsEstimate)`，必须包含对应模型的消息封装、工具和图片开销；不能只数 Text。库目前不绑定 tokenizer 或按名称猜测模型。计数未知返回 null；Allow 会保留历史并交给 provider 判断，Reject 在调用模型之前以 ContextCountUnavailable 结束。计数服务自身异常属于 ContextPreparationFailure，不伪装成未知值。

每次模型请求前检查 `InputTokens + OutputTokenReserve <= ContextWindowTokens`，包括工具执行后准备的下一次请求。输出预留默认使用 ChatOptions.MaxOutputTokens；指定窗口而二者都未指定时预留 4096。预留必须小于窗口，不能小于显式输出上限；未指定 MaxOutputTokens 时，会把正的预留值作为实际请求输出上限。调用方的原始 ChatOptions 不被修改。

默认 `DefaultCompactionPlanner` 在达到 `min(窗口 × 触发比例, 窗口 − 输出预留)` 且有候选历史时进行压缩，选择近期保留范围之前的全部可压缩单元；窗口或计数未知时不生成计划。未配置压缩器或尝试额度耗尽时不调用规划器；每次请求边界至多尝试一次压缩。失败和候选拒绝也消耗 MaxCompactionAttempts，额度按一次 AgentRun 计算。

通过 `AgentServices.CompactionPlanner` 注入 `IAgentCompactionPlanner` 可替换触发条件、候选选择和摘要输出预算。`PlanAsync` 接收上下文 Revision、完整单元快照、EligibleSequences、既有摘要、计数和策略；返回 null 表示不压缩，否则返回 `AgentCompactionPlan(Revision, Sequences, MaxSummaryTokens)`。规划器可从合法集合中选择有序子集；内核拒绝陈旧版本、重复/无序/受保护单元及超过策略的输出额度。`KeepRecentUnits` 是默认规划器的策略，系统指令、本轮输入和未读工具结果的保护则始终生效。非法计划以 ContextPreparationFailure 终止；合法计划的摘要候选失败仍按原历史能否放入窗口处理。

压缩流程先调用服务，再对候选请求重新计数；只有计数可用、占用严格下降并能放入窗口，才提交摘要和覆盖范围。失败、空摘要、候选过大或候选计数不可用都保留原状态；原请求仍在窗口内则继续，超过窗口则以 ContextWindowExceeded 结束。没有为了继续请求而静默删消息的路径。

`ModelContextCompressor` 使用调用方提供的独立客户端、窗口与计数器。它把旧摘要及候选消息转为对话数据，图片用媒体类型占位，保留工具名称/参数/结果；不会把图片字节、SDK 原始对象或受保护 reasoning 数据直接交给另一模型。输出只能是完整文本摘要，截断、错误和工具调用均视为失败。实际输出上限取请求 MaxSummaryTokens 与压缩客户端 MaxOutputTokens 的较小值。压缩输入未知或超窗时不会请求压缩模型；没有隐式换模型、重试或凭据查找。需要其他压缩策略或备用模型时，实现 IAgentContextCompressor 并负责其自身请求预算。

`AgentContextMeasured` 报告计数与预留；`AgentCompactionStarted` / `Completed` / `Failed` 报告尝试、覆盖范围和结果。AgentResult.CompactionAttempts 与 CompactionUsage 单独记录，不混入主模型 ModelRequests / Usage。自定义压缩服务应通过 AgentCompactionResult 返回它观察到的用量，包括已收到失败模型响应的用量；未取得响应时用量仍未知。

## 上下文状态与宿主重建

`AgentState(Messages, Context, Contributions)` 保留简单消息入口，后两个参数可选。内部以完整上下文单元为权威；状态中的 Messages 只包含尚未被摘要替代的原始消息，Context 保存元数据，Contributions 单独保存有效扩展内容，不再复制一份消息载荷：

- `AgentContextSpan` 用 Sequence / MessageCount / Retention 划分连续消息；一个 span 必须是完整可重放单元，不能把工具调用和结果分开。
- `AgentContextSummary` 保存摘要文本和 Coverage 区间。保留单元与覆盖区间共同组成从 1 开始的连续序列，不允许重叠或缺口；被保护的单元可以留在摘要覆盖区间之间。
- `CurrentRun` 在生成它的运行内受保护，传入下一次 CreateRun 时成为可压缩历史；`Persistent` 持续保护。系统/developer 指令自动 Persistent，本轮 AgentInput.Messages 自动 CurrentRun，旧历史应放在 AgentInput.State 中。
- 最新一次模型工具请求的结果，在主模型读取前保持完整，即使 KeepRecentUnits 为零也不参与压缩。后续模型响应产生后，它才可能成为候选。
- 摘要默认投影为前导 system/developer 指令之后的一条 User 消息；自定义投影可选择 User/Assistant、前缀及历史前/后的位置，不能提升为系统权限，也不重复存入 State.Messages。

压缩成功后，被覆盖的原消息从当前运行状态移除。需要完整聊天记录的宿主通过事件或自己的历史仓储保存它们；压缩状态用于下一次模型上下文，不能充当完整 UI 转录。宿主保存压缩状态时必须同时保留 Context，不能只取 Messages 而丢弃摘要。重建的消息、span 和覆盖范围必须一致；非法分组、未闭合调用、缺口/重叠、无保护的 system 指令等在 CreateRun 阶段拒绝。

当前采用完整工具批次作为压缩单元。自动分组会把紧跟工具结果的连续用户图片消息全部并入同一单元，直到出现其他消息；显式 span 也不得拆开这段关联。宿主有其他协议关联时，可提供显式 span 将消息保守地组合。暂不拆分同一多调用助手消息内的单个工具锚点；协议要求的图片投递转换及细粒度扩展仍待完善。

Context.Revision 标识上下文更新。执行前屏障使用专用 AgentExecutionSnapshot 与可续聊状态区分；任意 provider 原始对象的序列化由宿主负责。

## 通用上下文贡献与投影

在构造 AgentLoop 时传入 `contextSources: [new AgentContextSource("knowledge", contributor)]`。每个 `IAgentContextContributor.ContributeAsync` 接收运行 ID、边界、已有主模型请求数和隔离状态，返回 `AgentContextChanges(Upserts, RemoveIds)`。支持 `RunStarting`、`BeforeModelRequest`、`AfterToolBatch` 三个边界；来源按注册顺序执行，后一个能看到前一个的候选更新，整次边界全部成功后才应用，异常以 ContextPreparationFailure 结束且不留下半更新状态。

贡献由 `(SourceId, Id)` 标识；来源只能删除或替换自己的贡献。首次可用 Add，同 ID 更新必须显式 `AgentContributionUpdate.Replace`；同一边界重复操作同 ID 会拒绝。作用域为：

| Scope | 有效期 |
|---|---|
| Request（默认） | 保留到下一次主模型完整响应结束；初始化和工具批次后加入的内容也会进入下一次请求 |
| Run | 本次运行内保留，可以显式替换或移除；不进入下一次运行 |
| Conversation | 随 AgentState 进入下一轮，直到来源显式替换/移除 |

检索结果可以按请求刷新，业务快照可以 Replace，长期事实可以使用 Conversation。有效贡献全部参与预算，保持独立于可压缩历史；不能靠摘要静默丢弃。默认总数上限为 `AgentContextPolicy.MaxContributions = 128`；内容过大仍受窗口限制。最终快照可能含 Run/Request 贡献用于观测，CreateRun 仅继承 Conversation。

压缩或检索等待期间到达的输入会在模型请求最后准入前消费，并重新准备请求。因此同一模型请求前可能多次调用 BeforeModelRequest；按问题刷新的来源应使用稳定 ID 和 Replace，允许在发送前更新自己的候选内容。

默认来源只允许 User 消息；宿主对可信指令来源显式设置 `AllowInstructions: true` 后，才允许 system/developer。恢复带指令的 Conversation 贡献也必须有相同来源的授权。贡献不能包含 FunctionCall/FunctionResult，不能任意改写历史或工具结果；完整工具往返始终由内核管理。

`AgentServices.ContextProjector` 接受 `IAgentContextProjector`，默认使用 `DefaultContextProjector`。投影器返回声明式 `AgentContextProjection`：摘要角色/前缀/位置，以及每项贡献的顺序和历史前/后位置。内核拒绝遗漏、重复或未知贡献，检查角色和工具配对；计数与模型发送使用同一份准备结果。投影器不返回任意替换消息。压缩器仍输出文本摘要；替代消息集合、同一工具消息内的细粒度裁剪和 provider 图片转换暂不在该扩展接口内。

## 当前运行 steer 与宿主提交

提供 `inputPolicy: new AgentInputPolicy()` 后，可通过 AgentRun 投递本轮输入。默认上限为 32 条未结算输入、累计 128 条、单条序列化消息 256 KiB；InputId 最长 256 字符。只接受 User 角色的 Text/Data/Uri 内容，不接受工具协议、RawRepresentation 或任意扩展元数据。不配置策略时保留普通后台运行路径；SelfClaw 交互式适配仍应始终配置 steer，不引入产品开关。

```csharp
using SelfClaw.AgentContracts.Inputs.Dtos;

var loop = new AgentLoop(client, inputPolicy: new AgentInputPolicy());
await using var run = loop.CreateRun(input, cancellationToken);
// 在一个任务中持续消费 ReadEventsAsync，开始后由 UI 或另一个任务提交：
var receipt = await run.SubmitInputAsync(new AgentSteerInput(
    "stable-input-id", [new ChatMessage(ChatRole.User, "请改为只分析，不执行修改。")]), cancellationToken);
if (receipt.Accepted)
{
    var outcome = await run.WaitForInputAsync(receipt.InputId, cancellationToken);
    // Applied 表示已进入上下文，不表示模型已经回答。
}
```

不能在唯一事件消费者内等待未来输入结果，否则有界事件背压可能阻塞生产者。

- `SubmitInputAsync` 立即返回受理事实；尚未开始枚举或已经关闭时拒绝新输入。同一运行中相同 ID/内容去重，不同内容复用 ID 返回 ConflictingId；已知输入在关闭后仍可取得原结果。
- 每条 Accepted 输入恰有一个 `Applied`、`NotApplied` 或 `CommitUncertain` 终态，通过 `WaitForInputAsync`、`AgentInputProcessed` 或 `AgentResult.Inputs` 读取。取消等待不撤回已受理输入；取消运行或提前退出枚举会结算全部回执。
- 不打断正在发送的模型请求。完整响应后，尚未获执行许可的工具批次可被新输入取代，补齐 `Skipped / SupersededByInput` 结果；审批等待被取消并等待退出，迟到批准不能执行。审批服务必须响应 CancellationToken。
- 最后执行许可与受理在同一个锁内裁决。许可先授予时，当前 checkpoint/函数继续，后续调用再让步；锁不跨外部异步调用持有。steer 跳过不改变连续工具失败计数，输入 Applied 后重置无进展守卫。
- 工具批次闭合后才冻结输入批次、检查候选预算并应用。未放入窗口或已无下次请求预算时报告 NotApplied；已经跳过的工具不会自动重启。输入准入本身不发起压缩；下一次模型准备仍独立执行贡献更新、压缩和预算检查。
- 最终回答后，检查输入与关闭入口在同一裁决点完成；被受理的输入不会遗漏结算。运行不会自行启动下一轮。

没有 `AgentServices.InputCommitter` 时直接内存确认。有持久化需要的宿主实现 `IAgentInputCommitter.CommitAsync`，获得 `AgentInputCommitRequest(BoundaryId, RunId, BaseRevision, Inputs, CandidateState)` 的隔离快照，确认消费事务后返回：

| Status | 内核行为 |
|---|---|
| Committed | 应用候选并结算 Applied；即使此刻取消，也先保留已知提交事实，再退出 |
| NotCommitted | 不应用，结算 NotApplied(CommitFailed)，以 InputCommitFailure 终止 |
| Uncertain / 异常 / 无效结果 | 不推断未提交，结算 CommitUncertain 并停止；不自动重试 |

提交等待因运行取消而中断时，输入仍报告 CommitUncertain，运行结果为 Cancelled。宿主按 BoundaryId/InputId 核对事实；输入提交服务只确认候选，不修改实际消息。消费提交与 `IAgentExecutionBarrier` 的工具前 checkpoint 是两个独立接口。持久化、跨回合 message queue 和重启调度始终由宿主负责。

## 当前范围

本版提供独立循环、上下文分组/预算/压缩、可替换规划器与投影器、通用上下文贡献、当前运行 steer、输入提交和专用执行快照。审批与屏障实现需要使用 AgentToolInvocationContext 参数；审批返回 AgentApprovalDecision，屏障另接收 AgentExecutionSnapshot。

剩余能力包括细粒度工具锚点、provider 图片投递转换、任意替代消息形式的压缩、provider 实测用量参与触发和自动备用压缩模型编排。动态工具源与资源租约按实际需求补充；普通调用由宿主准备绑定并拥有资源。SelfClaw 桌面尚未接入，现有宿主行为仍需适配回归。

仓库中的详细职责、竞态与验收设计见 `docs/agent-core-design.md`，其中明确区分已实现 API 与剩余能力。

打包时为 Contracts 和 AgentCore 设置相同版本；消费方的恢复源需包含这两个包以及 M.E.AI 抽象依赖。
