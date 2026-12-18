> 本文件只收录"无法从代码或 `docs/` 推断、且违反会导致错误行为"的规则。架构叙事、文件/类清单、DI 注册、变更日志、阶段性状态一律不写：细节写进 `docs/`，这里只留一行指针。

# SelfClaw — 项目上下文

Windows 桌面 AI 编程助手：WPF + .NET 10 外壳，WebView2 内托管 Vue 转录。当前运行模式为 **Direct**（进程内经 Microsoft.Extensions.AI 调用已配置 provider），同时保留外部运行时分派接口骨架（`IAgentChatRuntime` / `IAgentRuntimeAdapter` / `DispatchingAgentChatRuntime`）供后续以 ACP 协议接入外部代理。

## 构建与运行

```powershell
dotnet restore SelfClaw.slnx --force-evaluate
dotnet build SelfClaw.slnx
dotnet run --project SelfClaw.Desktop/SelfClaw.Desktop.csproj
```

- TranscriptVue：开发 `cd SelfClaw.TranscriptVue && npm install && npm run dev`，测试 `npm test` / `npm run test:e2e`。
- 发布（WPF 单文件自包含）：`dotnet publish SelfClaw.Desktop/SelfClaw.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true`。交付时必须**整个 publish 文件夹**一起发（exe + `Assets/` + `runtimes/`），只拷 exe 会让 agent 的 `search_text` / `glob_files` 报 "bundled ripgrep binary ('rg.exe') was not found"；`runtimes/win-x64/native/*` 靠 csproj 的 `ExcludeFromSingleFile` 才不被塞进 bundle。
- WPF/WebView2 与进程恢复测试需 `SELFCLAW_DESKTOP_SMOKE=1`；合成 live-provider 冒烟需 `SELFCLAW_PROVIDER_SMOKE=1` 且启用一个具备推理能力的模型。

## 不变量与陷阱

1. **模型与凭据**：Direct 用 composer 选中的 enabled 模型，缺省 `desktop-default`；provider 凭据只在 Infrastructure 内解密。
2. **子代理投递**：continuation 的任何工具执行前，必须先提交 durable execution checkpoint。
3. **桌面并发**：run handle 独占回合生命周期；SessionCoordinator 独占选择与快照替换；`ConversationRuntimeState` 只串行化内容变更，不持运行标志。
4. **关闭顺序**：停受理 → 取消并等待活动 → 释放 UI → dispose 服务 → 停 WPF；`OnExit` 只做同步兜底。
5. **定义目录**：Agent 定义在 `{AppData}\agents\`，子代理定义在 `{AppData}\subagents\`；会话绑定的定义缺失时保持不可用并拒绝执行。
6. **工具审批**：Direct 工具审批（默认 `RequireApproval`）只有 Vue 审批栏或 Windows toast 能裁决；没有超时自动拒绝；订阅者失败、调用方取消或关闭即拒绝。`ask_user`（模型主动提问）**不是审批**：`FullAccess` 下同样阻塞等待，且自动化/子代理/continuation 回合不绑定它（无界面会死锁）；`requestId` 是 WebView 传输关联键，提问批次 id 走 `questionRequestId`，两者不得混用。
7. **WPF**：`WindowStyle` 必须保持 `SingleBorderWindow`。
8. **会话删除**：先墓碑 → 停回合 → 取消并限时等待子任务 → 才做 SQLite 级联；超时中止删除；列表与导航只接受 `ConversationKind.Interactive`。
9. **数据库**：schema 版本 **34**；非 v34 或未版本化数据库只读拒绝，绝不迁移、回填或隐式删除。
10. **子代理活动面板**：与主转录、输入区互相独立；子内容不得进入父转录项或影响 composer 忙碌态；摘要页 ≤50 条、详情窗口 ≤64 块、序列化 ≤256 KiB；文本更新不得触发 per-token SQL。
11. **自动化历史**：转录永久保留、回收只靠手动删除；删除单条 run / 清空历史只删终态 run 并级联其会话（在跑先停止）；删除任务先取消 → 限时等待（`AutomationDefaults.DeleteWait`）→ 级联，超时返回 `DeleteTimeout` 且绝不半删。体积显示是 SQL `LENGTH()` 只读粗算，不得为此改 schema。
12. **输入框 chip 与 token**：技能 `[/id]` 是宿主契约（`SkillTokenParser` 独占 `[/…]` 形态，Direct 剥离并注入）；文件引用 `@path`（含空白或特殊字符时 `@"..."`）与指令 `/name` 是纯文本约定，宿主不解析、不剥离。不要为文件 / 指令引入第二套宿主 token 解析；转录 `file_mention` 规则与 `renderers/composerText.js` 的裸路径字符类必须保持一致。
13. **网络出口**：所有 .NET 出站必须经 `AiProviderHttpClientProvider`（handler 由 `NetworkProxyHttpHandler` 构造），新增出站路径要么走它，要么用 `NetworkProxyEnvironment` 给自建子进程注入出口；`SocketsHttpHandler` 默认跟随系统代理，所以「本地网络」必须显式 `UseProxy = false`。WebView2 不接入代理（理由见 `docs/network-proxy-design.md` §5），Skill 脚本 / 终端 / Git 命令刻意不注入。
14. **主进程单例**：一个登录会话只允许一个 SelfClaw 主进程（`Local\SelfClaw.Desktop` mutex）。后启动的进程只负责置位命名事件把已有窗口叫到前面，然后立刻退出——不得建宿主、不得碰数据库；已有实例的信号绝不能丢（窗口没建好就到的请求要补放）。详见 `docs/single-instance-design.md`。
15. **宿主分层边界**：`Core`、`Infrastructure`、`Application`、`Presentation` 保持纯 `net10.0`（零 WPF/WebView2/Windows API）；`Application` 绝不引用 `Infrastructure`/`Presentation`/`Platform.Windows`；`Platform.Windows` 不启用 `UseWPF`；`Desktop` 仅保留组合根、WPF/托盘平台胶水与 `WebView/Bridges` / `WebView/Delivery` 薄协议层。边界由 `SelfClaw.Tests/Architecture/AssemblyDependencyGuardTests.cs` 门禁强制校验。

## 代码约定

1. DTO 是纯数据载体（`record` + 主构造器），无方法、逻辑或副作用；一个文件只放一个 DTO 或一个服务类，绝不混放。
2. 领域契约放 `SelfClaw.Core/Interfaces/<Feature>/`；仅 Infrastructure 内部使用的抽象放 `SelfClaw.Infrastructure/<Feature>/Abstractions/`；接口保持 1–5 个方法。
3. 非为继承设计的类一律 `sealed`；DI 注册的内部类型用 `internal sealed`；依赖以 private `_camelCase` 字段构造注入，字段列在构造函数之前；类内顺序：字段 → 构造 → 主公开方法 → 私有辅助。`internal` 构造函数的服务在 `ServiceCollectionExtensions` 必须用工厂 lambda 注册：`AddSingleton<T>()` 的约定解析看不到 `internal` 构造函数。
4. 公开方法超 40–50 行即拆分；无状态辅助用 `private static`。
5. 异步方法一律 `Async` 后缀；公开名不用缩写（`Conversation` 而非 `Conv`）。
6. Infrastructure / Application 全量 `ConfigureAwait(false)`，Presentation ViewModel 不加；回合/调用方自己的 token 触发的 `OperationCanceledException` 必须重抛、绝不转成失败结果，取消分支一律写 `when (cancellationToken.IsCancellationRequested)`——token 仍有效时冒出来的取消异常（SDK/HTTP 超时、对端断开）是失败，按失败处理，不得伪装成用户取消；流式用 `IAsyncEnumerable<T>` + `Channel<T>`。
7. 启用 NRT；公开方法用 `ArgumentNullException.ThrowIfNull`；除编译器不可追踪的可证明空检查外禁用 `!`。
8. 优先朴素控制流（`if` / `return` / `switch`）；不为单一调用方造泛型包装或基类；只被调用一次的 3 行辅助函数应内联。
9. 注释只写 why；不加显而易见的注释；私有成员与平凡属性不加 XML 文档注释。
10. 改动时顺带检查相邻死代码可否删除；新实现完整替代旧实现时删除旧实现，不留 "retained"。
11. 见到违反以上约定的代码（DTO 混逻辑、超大方法、缺 `ConfigureAwait(false)`、死代码）主动指出并重构。

## 前端约定（SelfClaw.TranscriptVue）

1. 一组件一职责；超过 ~300 行即考虑拆到 `components/<Feature>/`。`views/` 只做编排；领域逻辑进 `composables/`（`use<Feature>()`），`<script setup>` 内除 trivial 本地状态外不写逻辑；纯渲染逻辑进 `renderers/`。
2. 组件样式一律 `<style scoped>`；全局布局/重置/主题变量只放 `App.vue` 的未作用域 `<style>`；设置页共用 `styles/settings-console.css`（`sc-page` / `sc-page-head` / `sc-page-body`，页面根 `sc-root` / `sc-stage`），在 scoped 块内 `@import` 引入。组件目录只放 `.vue`：共用样式进 `styles/`、纯渲染逻辑进 `renderers/`、状态与副作用进 `composables/`；`components/` 下的特性文件夹名一律小写（`chat/composer`、`settings/providers`、`shell`）。
3. 图标统一 `lucide-vue-next`；界面禁止 emoji 和手写内联 SVG 图标表。
4. 设计标准：对标 Awwwards 每日最佳水准（先锋视觉、实验性排版、流畅物理动效、沉浸式体验）。
5. SFC 顺序 `<script setup>` → `<template>` → `<style scoped>`；路由级/设置面板用 `defineAsyncComponent` 懒加载。
6. 组件变大、逻辑混入组件、重复模式出现时，见到就拆或抽（composable / renderer util）。

## 已移除 / 停用（不要复活或顺手启用）

- **Plan mode**：已删除；当前仅启用 `AgentExecutionMode.Direct`，外部运行时接口骨架保留待后续 ACP。
- **旧 CLI 子进程实现（Claude Code / Codex / OpenCode）**：已彻底删除（含 `Infrastructure/Agents/Cli/`、`cli_agent_sessions` 表、`CliAgentKind`、`CliChatTurnRequest`、`RunStartedEvent.AgentKind`、`Desktop/Services/ProgrammingAssistant/`、`CliConversationSubmitter`、`ComposerSettings`、`ExecutionModeOverride`、Vue 编程助手页与输入框模式切换）；仅保留 `IAgentChatRuntime`、`IAgentRuntimeAdapter`、`DispatchingAgentChatRuntime`、`AgentExecutionMode`、`ChatTurnRequest`、`AgentStreamEvent` 与 `conversation_turns.execution_mode` 列供后续 ACP 接入。
- **Channel conversations**：数据模型保留；UI 与调度只接受 `ConversationKind.Interactive`。
- **Legacy provider profiles**（`ProviderProfile`、`IProfileRepository`、`profiles` 表、`ChatTurnRequest.Profile/ApiKey`）：已删除；Direct 只用 `ModelProfileId`。
- **Queue / Steer 开关**（`ConversationInputFeatureSwitch`、`SELFCLAW_QUEUE_ENABLED` / `SELFCLAW_STEER_ENABLED`）：已删除，队列与 steer 始终开启；不要再引入默认关闭开关、`queue-disabled` / `steer-not-enabled` / `pending-inputs` 分支或宿主「未启用」文案，暂停只由每会话队列状态表达。设计要求见 `docs/direct-message-input-design.md` §11。
- **附件（旧「输入入口一律拒绝」已废）**：图片附件已接入 Direct 交互式输入（见 `docs/input-attachment-design.md`）：仅图片、仅 Direct、单文件 10 MiB、每条最多 6 张、需要模型声明多模态；子代理不支持。`attachments-unsupported` 仅作为历史 reason 保留，不要再把它当输入入口的拒绝原因。
- **设置页**：AI 提供商 / 模型管理 / 代理助手 / 插件 / 上下文压缩已接宿主；自动化已接宿主（`AutomationView` + `AutomationBridge`，含删除/清空历史与体积显示）；图像生成已接宿主（`ImageGenerationView` + `ImageGenerationBridge`，OpenAI Images 协议，见 `docs/image-generation-design.md`）；其余页面（翻译等）仍是前端 mock。
- **桌面宠物（Pet）**：已完全删除（含 `SelfClaw.Desktop/Pet/`、`libwebp.dll`/`libsharpyuv.dll`、托盘开关、Vue 宠物页与资源）。
- **`image_tool_results` 模型选项**：`read_file` 读图曾有一个模型级逃生开关，现**已删除**。`IsMultimodal == true` 即表示支持 tool result 携带图片，协议只决定投递形状（见 `docs/direct-tool-result-image-design.md` §3）。不要再引入第二个开关、`Unsupported` 的「选项已关闭」分支或相应文案。

## 深入阅读

- 端到端主干：`docs/pipeline-architecture.md`（全局图）→ `docs/runtime-execution-flow.md`（当前调用链、回合/准入/消费基线）。
- 模块拆分与宿主分层：`docs/modularization-plan.md`（独立内核 `LlmProvider` / `AgentContracts` / `AgentCore` 边界与阶段 A–D）→ `docs/host-modularization-design.md`（宿主五层架构、裁撤 Pet 与旧 CLI 边界、平台/UI 抽象缝、ViewModel 独立与阶段 0–9 路线图）。
- Direct 输入与队列 / steer 语义：`docs/direct-message-input-design.md`。
- 输入框图片附件（存储 / 桥 / 队列 / 模型调用 / 前端）：`docs/input-attachment-design.md`。
- 会话自动标题总结（首条用户消息触发、模型与「不传思考等级」纪律、`MaxOutputTokens` 是「思考 + 标题」共享预算、CAS 写库与 `updated_at` 不变量）：`docs/conversation-title-design.md`。
- 输入框快捷命令（`@` 文件 / `/` 指令 / `$` 技能的行内 chip：触发规则、token 形态、`plaintext-only` 编辑器、弹层键盘与数据源）：`docs/composer-mention-design.md`。
- `read_file` 读取图片（tool result 携带图片、三种协议投递、live-only 回放）：`docs/direct-tool-result-image-design.md`。
- Direct `ask_user` 提问工具（强制中断语义、AskUserRules 限额、绑定闸门、`questionRequestId` 协议）：`docs/direct-ask-user-design.md`。
- 桌面/前端：`docs/message-segments-system-design.md`。
- 侧栏会话分组（项目 / 对话 / 归档：168 小时归档判定、宿主导航时间戳、文件夹 id 前缀与陈旧 `updated_at` 陷阱）：`docs/sidebar-archive-design.md`。
- 窗口顶栏 / 任务栏标题（顶栏「有会话才出现」与任务栏「恒有名字」的两套空态、标题只能取自导航列表、`pointer-events` 与最大化 4px 补偿）：`docs/window-title-design.md`。
- 右侧功能面板（聊天视图 SideDock：终端 / 子代理看板的承载、开合与宿主终端状态映射、新增工具 tab 的方式）：`docs/side-dock-design.md`。
- 右侧面板「审查」工具（工作区 Git diff：`git-diff/*` 协议与「非仓库不是错误」的回包规则、workspace 子树作用域、未跟踪文件合成、限额与空态）：`docs/git-review-pane-design.md`。
- 生图工作台（OpenAI Images 协议：按模型能力协商 size/quality/style/n、6 分钟长请求的超时与 `jobId` 取消、产物走 `generated-images.selfclaw.local` 虚拟主机与 7 天保留、与聊天模型列表的隔离）：`docs/image-generation-design.md`。
- 关于页应用用量仪表盘：`docs/app-usage-dashboard-design.md`（数据契约、热力图/趋势/环形口径、SQL 分桶边界）。
- 网络出口 / 代理（本地 / 系统 / 自定义三档语义、覆盖与刻意不覆盖的请求、生效时机、为什么 WebView2 不接入）：`docs/network-proxy-design.md`。
- 主进程单例（mutex + 命名事件、后启动的进程怎样把窗口叫到前面、关闭竞态的宽限、为什么需要强抢前台、刻意不做的事）：`docs/single-instance-design.md`。
- 子系统：`docs/direct-subagent-system-design.md`、`docs/direct-extensions-system-design.md`、`docs/automation-system-design.md`、`docs/direct-context-compaction-design.md`（配套实施记录 `docs/direct-context-compaction-implementation-tasks.md`）、`docs/direct-in-turn-compaction-design.md`。
- 规则：spec/issue 写 `.scratch/<feature-slug>/`（git 忽略）；耐久结论写 `docs/`；被取代的设计要么更新要么删除，不留"历史保留"。
