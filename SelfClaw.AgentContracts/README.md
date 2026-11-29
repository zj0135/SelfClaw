# SelfClaw.AgentContracts

面向 .NET 10 的 Agent 运行契约，只依赖 `Microsoft.Extensions.AI.Abstractions`。不依赖 SelfClaw 应用层、AgentCore 实现、LlmProvider 或任何 provider SDK。

## 项目结构与命名

沿用 LlmProvider 的能力目录与命名方式：`Abstractions` 仅放小接口，`Dtos` 放纯数据 record 和枚举，命名空间跟随目录。Contracts 不含 Implementations；运行行为在 AgentCore，业务扩展由调用方实现。

```text
SelfClaw.AgentContracts/
  Runtime/Dtos/             运行输入、状态、结果、限制与服务配置
  Context/Abstractions/     计数、规划、压缩、贡献、投影接口
  Context/Dtos/             上下文策略、单元、摘要和贡献数据
  Inputs/Abstractions/      输入消费提交接口
  Inputs/Dtos/              steer 输入、回执、结果和提交数据
  Tools/Abstractions/       审批与工具执行前屏障
  Tools/Dtos/               工具绑定、调用、结果与执行快照
  Events/Dtos/              模型、工具、上下文、输入和运行事件
```

例如实现压缩器需要 `SelfClaw.AgentContracts.Context.Abstractions` 和 `SelfClaw.AgentContracts.Context.Dtos`；创建工具绑定需要 `SelfClaw.AgentContracts.Tools.Dtos`；普通运行输入位于 `SelfClaw.AgentContracts.Runtime.Dtos`。

## 契约职责

- `AgentInput` / `AgentState`：输入消息与可用于下一轮的内存历史。
- `AgentLimits` / `AgentResult`：运行限制、结构化终止原因与最终状态。
- `AgentTool` / `AgentToolResult`：绑定的 AIFunction、审批要求与显式批次控制。
- `AgentToolInvocationContext(RunId, Call)`：贯通审批、执行屏障和函数调用的运行身份；以 `(RunId, Call.CallId)` 关联并发调用。
- `IAgentToolApproval` / `AgentApprovalDecision`：审批批准、拒绝及被新输入取代的明确决策。
- `IAgentExecutionBarrier` / `AgentExecutionSnapshot`：工具前 checkpoint，含 RunId、上下文与未执行调用；不等同可续聊历史。
- `AgentContextPolicy` / `IAgentTokenCounter` / `IAgentCompactionPlanner` / `IAgentContextCompressor`：窗口策略、完整请求计数、可替换压缩规划及候选摘要接口。
- `IAgentContextContributor` / `AgentContextSource` / `AgentContextChanges`：有来源权限、稳定 ID、作用域及替换/移除规则的通用贡献。
- `IAgentContextProjector` / `AgentContextProjection`：摘要和贡献的声明式角色、顺序及位置；不能任意改写历史。
- `AgentInputPolicy` / `AgentSteerInput` / `AgentInputReceipt` / `AgentInputOutcome`：运行内动态输入及受理、生效/未生效/提交不确定结果。
- `IAgentInputCommitter` / `AgentInputCommitRequest` / `AgentInputCommitResult`：宿主消费事务的确认；与工具执行屏障分开。
- `AgentContextState` / `AgentContextSpan` / `AgentContextSummary`：消息分组、保留属性与摘要覆盖区间；可随 AgentState 交给下一轮。
- `AgentEvent` 的派生 record：模型更新、工具开始/结果、上下文变化/计数/压缩、输入结果及运行终态。

DTO 不包含业务逻辑。工具可以只引用此包并构造 `AgentTool`；无需引用循环实现。返回 `AgentToolResult` 的 AIFunction 必须保留 CLR 返回值，例如使用 `AIFunctionFactoryOptions.MarshalResult = (value, _, _) => ValueTask.FromResult(value)`。默认 AIFunctionFactory 会把返回值转为 JSON，无法保留执行控制类型。普通函数返回值不需要这种设置。

`IAgentToolApproval.RequestApprovalAsync` 与 `IAgentExecutionBarrier.BeforeToolAsync` 的第一个参数都是 AgentToolInvocationContext。内核调用 AIFunction 时把隔离后的上下文放入 `arguments.Context[nameof(AgentToolInvocationContext)]`，自定义工具可以直接读取；模型参数仍在 arguments 自身的字典中。上下文由内核生成，不能从模型参数反序列化获取运行身份。AgentCore 的工厂支持把该类型直接声明为函数参数，并从 schema 排除。

`AgentState` 是运行时状态；宿主负责存储格式、版本、序列化与历史重建，内核校验通用消息关联。SDK 的 RawRepresentation 与扩展元数据可能不可序列化，不能假定整个状态可以无损写成 JSON。工具、模型和服务由调用方拥有。审批与屏障是两个独立接口：审批同意后，屏障成功返回，工具才能执行。

各扩展服务保持单一异步入口。AgentState.Contributions 记录有效贡献；下一轮仅继承 Conversation 作用域，Request/Run 内容按生命周期退出。调用方可分别替换计数、规划、摘要生成和投影；摘要结果目前仍为文本，不能返回任意替代消息。跨回合 message queue、数据库和启动恢复不进入 Contracts，内核也不规定宿主存储格式。具体边界及剩余能力见仓库 `docs/agent-core-design.md`。

使用循环实现与完整调用示例见 `SelfClaw.AgentCore` 包的 README。
