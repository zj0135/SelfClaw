# SelfClaw 宿主架构解耦与分层重构设计文档

> 更新：2026-12-13
> 定位：本稿是 [模块拆分方案（v5）](modularization-plan.md) 的**宿主侧补全篇**。`modularization-plan.md` 继续作为独立内核（`SelfClaw.LlmProvider` / `SelfClaw.AgentContracts` / `SelfClaw.AgentCore`）的权威边界定义；本稿定义宿主侧的应用编排、呈现与 ViewModel、OS 平台及 UI 外壳分层，目标是让后端与呈现层彻底脱离 WPF + WebView2，以便后续平滑切换为原生 Avalonia 或原生 WPF 壳，同时在迁移前置阶段主动裁撤**桌面宠物（Pet）**与**旧 CLI 子进程模式实现**（保留外部运行时抽象接口，留待全重构完成后以 ACP 协议接入第三方框架）。

## 1. 现状诊断与重构动因

当前 SelfClaw 以 WPF + WebView2 + Vue 3 作为唯一桌面形态，后端功能编排、基础设施与外壳深度耦合：

- **`SelfClaw.Desktop`（255 个 `.cs` 文件：Services 209 + Pet 38 + ViewModels 4 + Composition 1 + 根文件 3）**：既充当 WinExe 外壳，又承载了绝大部分应用编排与数据投影逻辑。扣除本轮计划裁撤的 Pet 与旧 CLI/ProgrammingAssistant 模块后，剩余代码中真正依赖 WPF / WebView2 / WinUI / Win32 的文件不足 30 个（且其中大部分仅泄漏了 `Dispatcher` / `DispatcherTimer`），其余均为 UI 框架无关的纯 .NET 逻辑。
- **呈现契约薄弱、业务编排散落在 WebView Bridge**：全项目主界面仅有 `MainWindowViewModel`（825 行），而审批、提问、消息队列、子代理活动面板、生图工作台、自动化、扩展管理、附件、Git 审查与终端的状态或业务编排大量散落在 15+ 个 `*Bridge.cs` 与 `*Presenter.cs` 中，且直接序列化匿名 JSON 对象，原生 Avalonia / WPF XAML 无法绑定。
- **`SelfClaw.Infrastructure`（264 个 `.cs` 文件）**：因内部 4 处 Windows API（DPAPI、WinINet 注册表代理、Win32 Job Object、Windows Shell 注册表探测）被锁定为 `net10.0-windows`。
- **已抽出的独立内核尚未接入宿主**：`SelfClaw.LlmProvider`、`SelfClaw.AgentContracts`、`SelfClaw.AgentCore` 已可独立构建打包（见 `docs/modularization-plan.md` §7.1），但宿主仍使用旧的 `AiChatClientFactory`、`DirectTurnRun` 和 `OpenAiImageGenerationClient`。

### 1.1 已确认的架构决策与约束

1. **务实的呈现与 ViewModel 分层**：未来切换原生 Avalonia 或原生 WPF 时，主界面直接以原生 XAML 绑定强类型 ViewModel；现有 WebView2 + Vue 降级为可替换外壳，通过薄 Bridge 消费同一套呈现状态与应用服务。**在没有真实 XAML 表单页面的当前阶段，不为设置页与命令查询型工作台提前构造有状态表单 ViewModel**——这些模块在宿主重构阶段只抽离强类型 `Application` 服务与不可变 DTO，表单类 ViewModel 留待原生 XAML 壳阶段按需建设，避免 WebView Bridge 穿透双轨有状态层。
2. **预留跨平台接口，先实现 Windows**：`Core`、`Infrastructure`、`Application`、`Presentation` 全部统一为纯 **`net10.0`**；所有 OS 专属能力抽离为接口，Windows 实现集中归入 `SelfClaw.Platform.Windows`（TFM 固定为 **`net10.0-windows10.0.19041.0`**，不可降级）。
3. **先裁剪冗余模块，再拆宿主与呈现层，最后接新内核与 ACP**：
   - 阶段 1 先完成**桌面宠物完全删除**与**旧 CLI 模式去实现留接口**，缩减迁移面与原生打包负担；
   - 阶段 2–5 在**除上述裁撤项外零业务行为变更**的前提下，完成基础契约收口、平台解耦、应用层与呈现层独立，保持现有 WPF + WebView2 其余全部功能与测试绿；
   - `LlmProvider` / `AgentCore` 内核切换作为后续独立阶段（阶段 6–7）推进；
   - 基于 **ACP（Agent Client Protocol）** 接入第三方代理框架作为全重构完成后的独立阶段（阶段 8）另行设计与实现，本轮不写任何 ACP 实现。
4. **轻量分层粒度**：按横切架构层拆项目，围绕 Agent 的能力与扩展（生图、插件/Skill/MCP、自动化、子代理、工作区工具、Git、终端）在各层内以清晰的垂直目录、独立契约与依赖禁令隔离，不强行制造 15+ 碎片化 csproj。
5. **产品不变量与数据库版本**：除本轮主动裁撤 Pet 与旧 CLI 实现外，`AGENTS.md` 中的核心产品不变量（网络代理出口、关闭顺序、审批无超时、`ask_user` 协议、单例护卫、自动化删除超时、子代理活动限额、单文件发布包自带 `rg.exe` 等）保持完全等价。**数据库不再强行锁定 v33**：在阶段 1b 去除 CLI 后直接升版至 **v34** 并清理无用表与字段，仍沿用“非当前版本只读拒绝、绝不迁移或回填”的洁净规则，不保留旧 CLI 方案的兼容逻辑。

### 1.2 本轮主动裁撤与预留范围（Pet 删除 / CLI 去实现留接口）

#### A. 桌面宠物（Pet）——完全删除

Pet 与主业务完全独立且不存在 `SelfClaw.Core` 依赖，在阶段 1a 彻底删除，不再做任何跨平台迁移或 ViewModel 抽象：

- **C# 宿主与资源**：删除 `SelfClaw.Desktop/Pet/` 全部 38 个 `.cs` 文件及 `PetWindow.xaml`；删除 `SelfClaw.Desktop/runtimes/win-x64/native/libwebp.dll`；从 `SelfClaw.Desktop.csproj` 移除 `assets/pets` 链接与 `SyncPetAssets` MSBuild target。
- **壳层集成点清理**：移除 `App.xaml.cs`、`MainWindow.xaml.cs`、`DesktopServiceRegistration.cs`、`WebViewMessageRouter.cs` 中的 Pet 初始化、停止与路由；移除 `SystemTrayService.cs` 与 `TrayMenuWindow.xaml(.cs)` 中的宠物开关菜单项（`PetRow` / `TogglePetRequested`）。
- **前端与文档测试**：删除 `SelfClaw.TranscriptVue/assets/pets/`、`src/components/settings/Pet.vue`、`src/composables/usePetSettings.js` 及设置页导航入口；删除 `SelfClaw.Tests/Desktop/Pet/`、`PetSettingsBridgeTests.cs` 与 `docs/pet-system-design.md`。
- **架构收益**：省去 `IPetSpriteDecoder`、`WebpSpriteLoader`、`PetViewModel`、`PetHost`、`PetActivityPresenter` 整套跨平台重构；单文件发布包不再携带 `libwebp.dll`（仅剩 `rg.exe`）。

#### B. CLI 模式——彻底去除当前实现与无用字段，仅保留外部运行时接口（面向后续 ACP）

当前 CLI 模式（硬编码适配 Claude Code / Codex / OpenCode 子进程及各自的 stream-json 解析器）在阶段 1b 彻底去除全部实现、产品入口、无用表与字段，**不做旧 CLI 数据或配置兼容**，仅保留协议无关的多模式运行时接口骨架，为全重构完成后引入 ACP 协议留出干净落点：

- **保留的纯接口与扩展骨架（供阶段 8 接入 ACP）**：
  - `SelfClaw.Core`：`IAgentChatRuntime`、`AgentExecutionMode`（保留扩展位，未来接入 ACP 时按需演进/增补 `Acp`）、`ChatTurnRequest` 抽象基类、`AgentStreamEvent` 统一流事件模型。
  - `SelfClaw.Infrastructure`：`IAgentRuntimeAdapter`（单模式运行时适配器契约）与 `DispatchingAgentChatRuntime`（按 `ChatTurnRequest.Mode` 分派适配器，对未注册模式优雅返回 `UnsupportedMode` 失败事件）。当前组合根仅注册 `DirectAgentChatRuntime`。
  - **数据库保留扩展列**：保留 `conversation_turns.execution_mode` 以记录不同执行模式的回合来源（Direct / 未来 ACP）。
- **彻底删除的旧 CLI 实现、无用表与无用字段（不兼容旧方案）**：
  - **SQLite schema 升级为 v34**：从 `SqliteSchema.RequiredTables` 与 `CreateSql` 彻底删除 `cli_agent_sessions` 表（未来 ACP 会话存储按 ACP 协议重新设计，不复用旧表）；同步将 schema 版本升级至 **v34**（旧 v33 库按既定规则只读拒绝，不迁移不回填）。
  - **Core 契约与 DTO 清理**：删除 `CliAgentKind` 枚举、删除 `CliChatTurnRequest`（含 `CliAgent` / `CliModel` / `CliReasoningEffort` 三个旧 CLI 专属字段；未来 ACP 接入时再按 ACP 定义新请求子类）；清理 `RunStartedEvent` 中无用的 `CliAgentKind? AgentKind` 字段。
  - **宿主、基础设施与前端清理**：
    - 删除 `SelfClaw.Infrastructure/Agents/Cli/` 全部代码（Claude / Codex / OpenCode 适配器、流解析器、进程宿主、命令与模型解析、`SqliteCliAgentSessionStore`）；
    - 删除 `SelfClaw.Desktop/Services/ProgrammingAssistant/` 全部文件、`Services/Runtime/CliConversationSubmitter.cs`、`ComposerSettings`、`PromptSubmissionSnapshot.ExecutionModeOverride` 及 `MainWindowViewModel` 中的 CLI 提交与模式覆盖分支；
    - 清理 `desktop-settings.json` 中 `programming_assistant`、`composer.executionMode`、`pet` 等失效节点的读写代码；
    - 删除 `SelfClaw.TranscriptVue` 中的编程助手设置页（`ProgrammingAssistant.vue`、`ProgrammingCliCard.vue`、`useProgrammingAssistantPage.js`、`useProgrammingAssistantSelection.js`、`programming-assistant.css`）及输入框中的 Direct/CLI 切换入口；
    - 删除上述旧实现对应的全部 `Infrastructure/Agents/Cli/` 与 `Desktop/Services/ProgrammingAssistant/` 单元测试。

---

## 2. 现状代码盘点与耦合矩阵

### 2.1 现有 7 个项目盘点

| 项目 | 当前 TFM | 文件规模 | 现状问题 |
|---|---|---|---|
| `SelfClaw.LlmProvider` | `net10.0` | 74 cs | 已独立（OpenAI/Anthropic/DeepSeek，含 Chat/Images/Embeddings），宿主未接入 |
| `SelfClaw.AgentContracts` | `net10.0` | 71 cs | 已独立（仅依赖 `M.E.AI.Abstractions`），宿主未接入 |
| `SelfClaw.AgentCore` | `net10.0` | 28 cs | 已独立（AgentLoop/上下文压缩/steer/屏障），宿主未接入 |
| `SelfClaw.Core` | `net10.0` | 297 cs | 领域模型、接口与运行时契约（部分 `AiProvider` 契约仍滞留在 `Infrastructure`） |
| `SelfClaw.Infrastructure` | `net10.0-windows` | 264 cs | 因 4 处 Win API 锁定 Windows TFM；同时承载旧 Provider、旧 Direct 运行器及待删 CLI 实现 |
| `SelfClaw.Desktop` | `net10.0-windows10.0.19041.0` | 255 cs | 混杂 WinExe 外壳、WebView2 Bridge、应用编排、TickerQ 适配、子代理/自动化/队列/转录/活动（及待删 Pet 38 cs 与 ProgrammingAssistant 15 cs） |
| `SelfClaw.Tests` | `net10.0-windows10.0.19041.0` | 278 cs | 直接引用 `SelfClaw.Desktop` 与 `InternalsVisibleTo`，92 个测试位于 `Desktop/` |

### 2.2 裁剪 Pet 与 CLI 后，`SelfClaw.Desktop` 剩余 WPF / WebView2 / Win32 接触文件分类

| 分类 | 约计数量 | 代表文件 | 耦合本质 | 拆解方式 |
|---|---|---|---|---|
| **A. 仅泄漏 `Dispatcher` / `DispatcherTimer`** | ~19 | `MainWindowViewModel.cs`、`TranscriptPublisher.cs`、`TranscriptDelivery.cs`、`ActivityPanelPublisher.cs`、`ActivityPanelDelivery.cs`、`ConversationInputPublisher.cs`、`ToolApprovalPresenter.cs`、`UserQuestionPresenter.cs`、`TerminalHostController.cs`、以及 10 个 `*Bridge.cs` | 逻辑本身无 WPF 控件依赖，仅用 `Dispatcher` 封送 UI 线程或用 `DispatcherTimer` 节流/重试 | 引入平台无关 `IUiDispatcher` + `IUiTimerFactory` 后 100% 脱离 WPF |
| **B. 真 WPF 视觉 / 窗口 / 托盘 / 对话框壳** | ~9 | `App.xaml.cs`、`MainWindow.xaml.cs`、`AssemblyInfo.cs`、`Composition/DesktopServiceRegistration.cs`、`SystemTrayService.cs`、`TrayMenuWindow.xaml.cs`、`DesktopConversationActivationService.cs`（窗口复原段）、`WpfWorkspaceFolderPicker.cs`、`WpfImageFilePicker.cs`（及 `ExtensionSettingsBridge` 内嵌的 `OpenFileDialog`） | 真实依赖 `Window`、`CoreWebView2`、`NotifyIcon`、系统文件/文件夹对话框 | 保留在 `SelfClaw.Desktop` 极薄 WPF 外壳中，统一实现 `IFileDialogService`、`IMainWindowVisibilitySource` 等壳侧抽象 |
| **C. Windows OS 原生能力** | ~5 | `ConPtyTerminalSession.cs`、`DesktopNotificationService.cs`（WinUI Toast）、`DesktopSingleInstanceGuard.cs`（Win32 命名互斥锁/事件）、`WindowActivation.cs`、`WindowDwmAttributes.cs` | 依赖 Win32 P/Invoke、ConPTY、WinUI Toast、DWM | 解除对 WPF `Window`/`Dispatcher` 的直接参数依赖后，迁入 `SelfClaw.Platform.Windows` |

### 2.3 `SelfClaw.Infrastructure` 中 4 处 Windows 专属依赖

| 文件 | Windows 依赖 | 目标解耦方案 |
|---|---|---|
| `Security/DpapiSecretProtector.cs` | `ProtectedData` (DPAPI) | `ISecretProtector` 已在 `Core`，实现迁入 `SelfClaw.Platform.Windows` |
| `Network/SystemProxyAddressReader.cs` | `Microsoft.Win32.Registry` (WinINet) | `Core` 新增 `ISystemProxyReader`（默认返回 `null`），Windows 实现迁入 `Platform.Windows` |
| `Processes/ProcessJob.cs` | `kernel32.dll` Job Object P/Invoke | 新增 `IProcessJobFactory` + `IProcessJob`（保留 `Detach()` 语义），Windows 实现迁入 `Platform.Windows` |
| `Processes/ShellExecutableLocator.cs` | `Microsoft.Win32.Registry` + Windows PowerShell / Git Bash 探测 | `Core` 新增 `IShellExecutableLocator`，Windows 探测实现迁入 `Platform.Windows` |

### 2.4 必须显式拆解的 7 处隐蔽耦合

1. **DI「后注册覆盖先注册」隐式契约**（`DesktopServiceRegistration.cs:157-169`）：`Infrastructure` 先注册默认 `IDirectCompressionPolicySource`、`INetworkProxySource`、`IWorkspaceShellPreferenceSource`，依赖 `Desktop` 后注册同名单例覆盖；`SubagentCapabilitySource` 通过可选 `GetService<ISubagentTaskCoordinator>()` 依赖注册顺序。拆分后必须改为显式组合配置与启动自检。
2. **WebView 虚拟主机 URL 泄漏进投影与基础设施**：`AttachmentPathResolver.CreateSourceUrl` 与 `GeneratedImagePathResolver.CreateSourceUrl` 硬编码 `https://attachments.selfclaw.local/...` 与 `https://generated-images.selfclaw.local/...`，并被 `TranscriptMessageProjector` 与 `ImageGenerationBridge` 直接产出。原生 XAML 无法加载 WebView 虚拟域名，必须拆分为「`Core/Storage/` 纯路径与越界 containment 规则」+「`IMediaAssetUriResolver` 按壳解析 URI」。
3. **业务逻辑与原生对话框混入 WebView Bridge**：
   - `ImageGenerationBridge.cs` 混杂了 `_activeJobs` 取消跟踪、模型列表聚合、图片落盘、魔数探测扩展名与 7 天目录清理；
   - `AttachmentBridge.cs` 混杂了 base64 大小限制、校验入库与丢弃；
   - `AutomationBridge.cs` 直接 `new TranscriptProjection(storagePaths)` 并组装任务/历史/设置视图；
   - `ExtensionSettingsBridge.cs` 混杂了 Agent 分配关系聚合、`ListEffectiveSkillsAsync` 计算、读盘统计安装包文件数与 manifest 解析，并在第 414 行直接 `new Microsoft.Win32.OpenFileDialog()`；
   - `WebViewMessageRouter.cs` 包含附件路径校验（`ReadAttachmentRecords`）与提问答案校验（`ReadPromptAnswers`）。
4. **`AiProvider` 服务契约与命令 DTO 滞留在 `Infrastructure`**：`AiProviderSettingsBridge.cs` 直接引用 `SelfClaw.Infrastructure.AiProviders.Abstractions`（`IAiProviderSettingsService`）和 `SelfClaw.Infrastructure.AiProviders.Models`（`SaveProviderCommand`、`UpsertModelCommand`、`AiModelConfiguration` 等）。若不迁入 `Core`，`Application` / `Presentation` 无法在不引用 `Infrastructure` 的前提下消费提供商管理能力。
5. **`TickerQ` 调度引擎适配器错放在 `Desktop`**：`TickerQAutomationScheduleRegistrar.cs` 与 `UseTickerQ` 注册当前位于 `SelfClaw.Desktop`，本质上是第三方调度基础设施，应归入 `SelfClaw.Infrastructure` 而非 `SelfClaw.Application`。
6. **Windows 平台服务直接耦合 WPF `Window` 与 Toast 激活链路**：
   - `WindowActivation.cs` 与 `WindowDwmAttributes.cs` 直接接收 `System.Windows.Window` 并通过 `WindowInteropHelper` 取句柄；
   - `DesktopNotificationService.cs` 直接持有 `Window? _mainWindow` 判断可见性，且 Toast 点击激活链路在 `App.xaml.cs` 硬挂载 `ToastNotificationManagerCompat.OnActivated` → `DesktopNotificationActivationService` → `DesktopConversationActivationService`（后者同时耦合 `Window`、`MainWindowViewModel`、`WebViewHostChannel`）；
   - `DesktopSingleInstanceGuard.cs` 构造参数接收 WPF `Dispatcher`，但在 `App.OnStartup` 必须在建 `IHost` 之前执行（AGENTS.md 不变量 #14），不应绑定 DI 内的 `IUiDispatcher`。
7. **`MainWindowViewModel` 职责过载与非契约化匿名推送**：`MainWindowViewModel`（825 行）同时负责导航过滤、工作区根选择、会话加载、提交、权限切换、标题计算与全量 `PublishShell()` 广播；`ToolApprovalPresenter`、`UserQuestionPresenter` 与多个 `*Bridge.cs` 直接构造匿名对象推送 JSON，将呈现状态与线格式强绑定。

---

## 3. 目标分层架构与依赖拓扑

采用**五层轻量分层 + 垂直能力目录边界**，所有核心、基础设施、应用编排与呈现层统一为纯 `net10.0`：

```mermaid
flowchart TB
    subgraph SHELL["⑤ UI 外壳层（可插拔替换）"]
        WPF["SelfClaw.Desktop<br/>(WPF + WebView2 极薄壳 + 托盘 + WebView Bridges)<br/>net10.0-windows10.0.19041.0"]
        AVA["远期：SelfClaw.Desktop.Avalonia<br/>(原生 XAML 直接绑定 Presentation + Application)<br/>net10.0 / 跨平台"]
    end

    subgraph PLAT["④ 平台适配层"]
        WIN["SelfClaw.Platform.Windows<br/>DPAPI / 注册表代理 / JobObject / Shell 探测 /<br/>ConPTY / WinUI Toast / 单实例 / HWND 窗口激活与 DWM<br/>net10.0-windows10.0.19041.0"]
    end

    subgraph PRES["③ 呈现与 ViewModel 层"]
        VM["SelfClaw.Presentation<br/>主壳与实时状态 ViewModel 树 + 冻结呈现契约 + TranscriptProjection<br/>(仅依赖 CommunityToolkit.Mvvm)<br/>net10.0"]
    end

    subgraph APP["② 应用编排层"]
        APPL["SelfClaw.Application<br/>回合引擎 / 队列 / 子代理 / 自动化编排 / 生图工作台 /<br/>扩展工作台 / 附件 / 工作区 / 设置 / 终端控制 / 生命周期协调<br/>net10.0"]
    end

    subgraph INFRA["① 基础设施与独立内核层"]
        INF["SelfClaw.Infrastructure<br/>SQLite(v34) / TickerQ 调度适配 / Extensions(Plugin,Skill,MCP) /<br/>WorkspaceTools / Git / ImageGen / Direct 宿主适配 /<br/>DispatchingAgentChatRuntime (预留未来 ACP 适配器)<br/>net10.0"]
        CORE["SelfClaw.Core<br/>领域 DTO / 契约接口 / 共享规则 / 路径安全规则 / 平台接口<br/>net10.0"]
        LLM["SelfClaw.LlmProvider<br/>(已有独立包) net10.0"]
        AC["SelfClaw.AgentCore<br/>(已有独立包) net10.0"]
        ACT["SelfClaw.AgentContracts<br/>(已有独立包) net10.0"]
    end

    WPF --> VM
    WPF --> APPL
    WPF --> WIN
    WPF --> INF
    AVA -.-> VM
    AVA -.-> APPL
    AVA -.-> WIN
    AVA -.-> INF

    VM --> APPL
    VM --> CORE
    APPL --> CORE
    INF --> CORE
    WIN --> CORE
    INF -.阶段6接入.-> LLM
    INF -.阶段7接入.-> AC
    INF -.阶段7接入.-> ACT
    AC --> ACT
```

### 3.1 项目清单、依赖禁令与外部包白名单

| 项目 | TFM | 允许依赖的 SelfClaw 项目 | 允许的主要外部 NuGet 包 | 严格禁止出现的依赖/知识 |
|---|---|---|---|---|
| `SelfClaw.LlmProvider` | `net10.0` | 无 | `Microsoft.Extensions.AI*`、`Anthropic` | 任何其他 SelfClaw 项目、配置/数据库/DPAPI/WPF |
| `SelfClaw.AgentContracts` | `net10.0` | 无 | `Microsoft.Extensions.AI.Abstractions` | provider SDK、Core、持久化、具体工具实现 |
| `SelfClaw.AgentCore` | `net10.0` | `AgentContracts` | 传递 `M.E.AI.Abstractions` | `Core`、`Infrastructure`、`LlmProvider`、WPF |
| `SelfClaw.Core` | `net10.0` | 无（阶段 7 可按需引用 `AgentContracts`；需知会传递引入 `M.E.AI.Abstractions`） | 零包依赖（保持最轻量契约层） | 任何实现层、SQLite、SDK、TickerQ、WPF、Windows API |
| `SelfClaw.Infrastructure` | `net10.0` | `Core`（阶段 6 +`LlmProvider`；阶段 7 +`AgentContracts`/`AgentCore`；阶段 8 +ACP 适配器） | `Microsoft.Data.Sqlite`、`SQLitePCLRaw`、`ModelContextProtocol.Core`、`NCrontab`、`TickerQ`、`Microsoft.ML.Tokenizers*`、`Microsoft.Extensions.Hosting`、当前 provider SDK | `Application`、`Presentation`、`Platform.Windows`、WPF、WebView2、Win32 P/Invoke、DPAPI、Registry |
| `SelfClaw.Application` | `net10.0` | `Core` | `Microsoft.Extensions.Hosting.Abstractions`、`Microsoft.Extensions.Logging.Abstractions`、`Microsoft.Extensions.DependencyInjection.Abstractions` | `Infrastructure` 具体实现类、`Presentation`、`TickerQ`、`Microsoft.Data.Sqlite`、`Microsoft.Extensions.AI`、WPF、WebView2、Win32 |
| `SelfClaw.Presentation` | `net10.0` | `Core`、`Application` | `CommunityToolkit.Mvvm`、`Microsoft.Extensions.Logging.Abstractions` | `Infrastructure`、`Platform.Windows`、WPF (`System.Windows.*`)、WebView2、`WebViewHostChannel`、JSON 线格式 |
| `SelfClaw.Platform.Windows` | `net10.0-windows10.0.19041.0` | `Core` | `CommunityToolkit.WinUI.Notifications`、`System.Security.Cryptography.ProtectedData`、`Microsoft.Extensions.Logging.Abstractions` | WPF 窗口/视觉控件（`System.Windows.Window`/`FrameworkElement`/`Dispatcher`）、WebView2、业务编排 |
| `SelfClaw.Desktop` | `net10.0-windows10.0.19041.0` | `Core`、`Infrastructure`、`Application`、`Presentation`、`Platform.Windows` | `Microsoft.Web.WebView2`、`Microsoft.Extensions.Hosting`、`Serilog*`、`System.Drawing.Common`（仅托盘图标） | 任何领域/编排/持久化/job 生命周期/规则校验逻辑；仅作组合根 + WPF 窗口/托盘/对话框 + WebView2 薄协议适配 |

### 3.2 三条硬防线与发布打包归属

1. **`SelfClaw.Application` 绝不引用 `SelfClaw.Infrastructure`**：
   - `StoragePaths` 迁入 `Core/Options/`；
   - `AttachmentPathResolver` 与 `GeneratedImagePathResolver` 的纯路径布局与越界 containment 规则迁入 `Core/Storage/`（URL 构造归 `IMediaAssetUriResolver`）；
   - `IAiProviderSettingsService` 与提供商/模型命令 DTO 迁入 `Core/Interfaces/AiProviders/` 与 `Core/Models/`；
   - `AutomationScheduleCalculator` 经 `IAutomationScheduleCalculator` 放 `Core/Interfaces/Automation/`；
   - `TickerQAutomationScheduleRegistrar` 迁入 `Infrastructure/Automation/`，通过 `IAutomationScheduleRegistrar` 暴露给 `Application`；
   - `IShellExecutableLocator` 放 `Core/Interfaces/Processes/`，供 `WorkspaceToolsSettingsService` 探测可用 Shell。
2. **`SelfClaw.Platform.Windows` 固定为 `net10.0-windows10.0.19041.0` 且不启用 `UseWPF`**：
   - 不可降为 `net10.0-windows`，因为 `CommunityToolkit.WinUI.Notifications` 依赖 Windows 10 SDK TFM，降级会导致 Toast 通知静默失效；
   - 不开启 `<UseWPF>true</UseWPF>`，从编译器层面杜绝 `Window` / `Dispatcher` 再次渗入平台层。
3. **单文件发布原生资产与依赖归属**：
   - 删除 Pet 后 `libwebp.dll` 一并移除，原生二进制仅剩 `runtimes/win-x64/native/rg.exe`；`ExcludeFromSingleFile=true` 配置保持在 `SelfClaw.Desktop.csproj`（或抽取共享 `.targets` 供未来新 Windows 壳复用），确保发布目录完整携带 `Assets/` 与 `runtimes/win-x64/native/rg.exe`。
   - `System.Security.Cryptography.ProtectedData` 归属 `SelfClaw.Platform.Windows`；验证 `CopyProtectedDataAssembly` 目标在 `Platform.Windows` 传递引用下是否仍需保留或迁移为 `.targets`，避免单文件或本地运行期缺 DLL。
   - 在 `SelfClaw.Tests` 中新增**自动化程序集依赖守卫测试**，通过反射 `Assembly.GetReferencedAssemblies()` 强制校验上述依赖禁令（成为 CI 自动门禁）。

### 3.3 各层内部垂直能力目录规范

| 垂直能力域 | `SelfClaw.Core` | `SelfClaw.Infrastructure` | `SelfClaw.Application` | `SelfClaw.Presentation` |
|---|---|---|---|---|
| **对话运行与转录** | `Conversations/*`、`Runtime/Agent/*`、`Interfaces/Agents/IAgentChatRuntime`、`ChatTurnRequest`（已清理 `CliAgentKind`/`CliChatTurnRequest`） | `Data/Sqlite/Conversation*`（v34，已删 `cli_agent_sessions`）、`Agents/Direct/*`、`Agents/Runtime/`（`DispatchingAgentChatRuntime` + `IAgentRuntimeAdapter`，阶段 8 接 ACP） | `Runtime/`（TurnEngine / RunCoordinator / SessionCoordinator / Recorder / Finalizer / Deletion / Title） | `Shell/`、`Transcript/`（`TranscriptProjection`、`TranscriptRenderState`、`ShellViewModel`、`ConversationNavigationViewModel`、`ChatSessionViewModel`、`ComposerViewModel`） |
| **输入队列与 Steer** | `ConversationInputs/*` | `Data/Sqlite/SqliteConversationInputRepository*` | `ConversationInputs/`（InputService / Dispatcher / QueueService / DirectTurnInputSession） | `ConversationInputs/ConversationQueueViewModel`（不可变 `ConversationQueueState`） |
| **审批与用户提问** | `Approvals/*`、`Questions/*` | `Agents/Direct/Tools/AskUserToolset` | `Approvals/ToolApprovalCoordinator`、`Questions/UserQuestionCoordinator` | `Approvals/ToolApprovalViewModel`、`Questions/UserQuestionViewModel` |
| **子代理与活动面板** | `Subagents/*` | `Data/Sqlite/Subagent*`、`Agents/Subagents/*` | `Subagents/`（TaskCoordinator / Executor / BackgroundHost / DeliveryDispatcher / ContinuationExecutor / ActivityService） | `Activities/`（`ActivityPanelViewModel`、`ActivityPanelSnapshotBuilder`、`ActivityPanelState`） |
| **自动化调度** | `Automation/*`、`Interfaces/Automation/IAutomationScheduleCalculator` | `Data/Sqlite/Automation*`、`Automation/AutomationScheduleCalculator`、`Automation/TickerQAutomationScheduleRegistrar` | `Automation/`（TaskService / RunExecutor / SchedulerHost / CancellationRegistry / AutomationWorkbenchService） | 阶段 5 消费 `ITranscriptProjectionFactory`；表单 `AutomationViewModel` 留阶段 9 按需建设 |
| **扩展能力（Plugin/Skill/MCP）** | `Extensions/*` | `Extensions/`（零 Direct 反向引用） | `Agents/AgentSettingsService`、`Extensions/ExtensionWorkbenchService`（含 Agent 分配聚合、生效技能查询与导入摘要） | 阶段 9 按需建设表单 ViewModel |
| **图像生成（生图工作台）** | `ImageGeneration/*`、`Storage/GeneratedImagePathRules` | `ImageGeneration/`（协议调用 → 阶段 6 接 `LlmProvider.IImageGenerator`；`GeneratedImageFileStore` 负责落盘与 7 天清理） | `ImageGeneration/ImageGenerationWorkbenchService`（job 取消、模型列表聚合、生成/编辑编排） | 冻结 `GeneratedImageItem` DTO；阶段 9 按需建设表单 ViewModel |
| **AI 提供商与模型** | `AiProviders/*`、`Interfaces/AiProviders/IAiProviderSettingsService` | `AiProviders/`（阶段 6 切 `LlmProvider` + `NetworkProxyHttpHandler`） | —（直接经 `Core` 契约由 `IAiProviderSettingsService` / `IAiModelCatalog` 提供） | 阶段 9 按需建设表单 ViewModel |
| **工作区与 Git 审查** | `Workspace/*`、`Git/*` | `Tools/Workspace/*`、`Git/*` | `Workspace/ConversationWorkspaceService`、`Workspace/WorkspaceToolsSettingsService` | `Workspace/WorkspaceSelectorViewModel`；Git 工作台表单 ViewModel 留阶段 9 按需建设 |
| **附件管理** | `Attachments/*`、`Storage/AttachmentPathRules` | `Attachments/AttachmentStore`、`AttachmentContentReader` | `Attachments/AttachmentAppService`、`Attachments/AttachmentMaintenanceHost` | 由 `ComposerViewModel` 与 `TranscriptProjection` 消费 |
| **终端面板** | `Interfaces/Terminal/ITerminalSession*` | —（Windows ConPTY 在 `Platform.Windows`） | `Terminal/TerminalSessionController`（状态机与缓冲，去 WebView 化） | `Terminal/TerminalPaneViewModel` |
| **应用设置、通知激活与用量** | `Network/*`、`Usage/*`、`Options/StoragePaths`、`Interfaces/Notifications/*` | `Network/*`、`Data/Sqlite/Usage*` | `Settings/`（JsonStore / Appearance / Compression / NetworkProxy）、`Lifecycle/AppLifecycleCoordinator`、`Notifications/NotificationActivationCoordinator` | 阶段 9 按需建设设置与用量仪表盘 ViewModel |

---

## 4. 四个核心解耦缝（Seams）与呈现层边界

### 4.1 Seam 1：UI 线程与定时器抽象（`SelfClaw.Core/Interfaces/Threading/`）

- **`IUiDispatcher`**：`CheckAccess()`、`VerifyAccess()`、`IsShuttingDown`、`Post(Action)`、`InvokeAsync(Action, CancellationToken)`、`InvokeAsync<T>(Func<T>, CancellationToken)`。
- **`IUiTimer` & `IUiTimerFactory`**：替代 `TranscriptPublisher`（120ms 流式合流）、`TranscriptDelivery`（2s 重试）、`ActivityPanelDelivery`、`TerminalHostController`（33ms 刷帧）中的全部 `DispatcherTimer`。
- WPF 壳提供 `WpfUiDispatcher`/`WpfUiTimerFactory`；未来 Avalonia 壳提供 `AvaloniaUiDispatcher`/`AvaloniaUiTimerFactory`；单元测试使用 `ImmediateUiDispatcher`/`ManualUiTimerFactory` 彻底摆脱 STA 线程。

### 4.2 Seam 2：OS 平台、对话框与媒体资源抽象（`SelfClaw.Core/Interfaces/`）

| 抽象接口 | Windows / 外壳实现 | 解除的耦合与关键约束 |
|---|---|---|
| `ISecretProtector`（已有） | `Platform.Windows/Security/DpapiSecretProtector` | 移除 `Infrastructure` 的 DPAPI 依赖 |
| `ISystemProxyReader` | `Platform.Windows/Network/WindowsSystemProxyReader` | 移除 `Infrastructure` 的 Registry 依赖 |
| `IProcessJobFactory` / `IProcessJob` | `Platform.Windows/Processes/WindowsProcessJobFactory` | 移除 `Infrastructure` 的 Win32 Job Object 依赖，保留 `Detach()` 语义 |
| `IShellExecutableLocator` | `Platform.Windows/Processes/WindowsShellExecutableLocator` | 隔离 Windows Shell 探测路径与 Registry 依赖 |
| `ITerminalSessionFactory` | `Platform.Windows/Terminal/ConPtyTerminalSessionFactory` | 隔离 ConPTY Win32 API |
| `INativeWindowEffects` / `INativeWindowActivation` | `Platform.Windows/Windowing/WindowsDwmEffects`、`WindowsForegroundActivation` | **面向原生 `nint`（`HWND`）而非 WPF `Window`**；WPF 壳经 `WindowInteropHelper` 传句柄，未来 Avalonia 壳经 `TryGetPlatformHandle()` 传句柄 |
| `IMainWindowVisibilitySource` + `IShellActivationTarget` | 壳层实现（WPF `MainWindow` / 未来 Avalonia 主窗） | 解耦通知可见性判定与“窗口复原/前置”；由应用层 `NotificationActivationCoordinator` 编排审批裁决、打开会话、跳转自动化 run，不再混入 `Window` 与 `WebViewHostChannel` |
| `IHostNotificationService` | `Platform.Windows/Notifications/WindowsToastNotificationService` | 通过 `IMainWindowVisibilitySource` 判断静默条件；**同时收口 `ToastNotificationManagerCompat.OnActivated` 并向外抛出强类型通知激活事件**，移除 `App.xaml.cs` 对 WinUI Toast 的直接引用 |
| `ISingleInstanceGuard` | `Platform.Windows/SingleInstance/WindowsSingleInstanceGuard` | 保留 `Local\SelfClaw.Desktop` 互斥锁与命名事件契约；**不依赖 DI 容器与 `IUiDispatcher`**（满足 AGENTS.md 不变量 #14，在建 `IHost` 之前即刻判定第二实例退出），仅暴露纯同步激活回调由壳层封送 UI 线程 |
| `IMediaAssetUriResolver` | WebView 壳：`WebViewVirtualHostAssetResolver`；原生壳：`LocalFileAssetUriResolver` | 消除投影与生图对 `https://*.selfclaw.local` 虚拟域名的硬编码 |
| `IFileDialogService` | WPF 壳实现（未来 Avalonia 用 `IStorageProvider`） | 统一合并工作区文件夹选择、图片多选与扩展包（Skill/Plugin）导入文件选择，替换 `WpfWorkspaceFolderPicker`、`WpfImageFilePicker` 及 `ExtensionSettingsBridge` 内嵌的 `OpenFileDialog` |

### 4.3 Seam 3：呈现层务实边界与冻结契约（`SelfClaw.Presentation`）

1. **冻结不可变呈现契约**：将 `TranscriptRenderState`、`TranscriptRenderItem`、`TranscriptRenderSegment`、`TranscriptTodoPlan`、`TranscriptUsageSummary`、`ActivityPanelState`、`ConversationQueueState`、`PendingToolApproval`、`PendingUserQuestion`、`GeneratedImageItem` 提升为 `SelfClaw.Presentation` 公开不可变 `record`。原生 XAML 壳直接绑定渲染；WebView2 壳的 Delivery/Bridge 仅做单向序列化。
2. **`TranscriptProjection` DI 化**：将 `TranscriptProjection` 升级为 DI 管理的注入服务（并提供无状态/按需工厂 `ITranscriptProjectionFactory` 供自动化历史转录视图使用），彻底移除 `AutomationBridge` 中 `new TranscriptProjection(storagePaths)` 的直接构造。
3. **拆分 `MainWindowViewModel`**：去除 CLI 提交流程与执行模式覆盖后，拆分为 5 个职责单一的子 ViewModel 组合：
   - `ShellViewModel`（窗口标题、顶层初始化、全局能力版本刷新）
   - `ConversationNavigationViewModel`（会话列表、过滤、选中/新建/重命名/删除）
   - `WorkspaceSelectorViewModel`（工作区根列表与选择）
   - `ChatSessionViewModel`（转录状态与 120ms 流式合流、忙碌态、停止生成、实时用量与压缩刻度）
   - `ComposerViewModel`（Agent 选择、工具权限模式、附件管理、发送提示词）
4. **实时交互面板 ViewModel**：补齐 `ToolApprovalViewModel`、`UserQuestionViewModel`、`ConversationQueueViewModel`、`ActivityPanelViewModel`、`TerminalPaneViewModel`。
5. **命令/查询工作台与设置页收口至 `Application`（暂不提前建表单 ViewModel）**：生图工作台（`ImageGenerationWorkbenchService`）、自动化（`AutomationWorkbenchService`）、扩展管理（`ExtensionWorkbenchService`）、附件（`AttachmentAppService`）及各类设置服务统一收口为 `SelfClaw.Application` 强类型服务 + DTO；WebView2 侧的 `*Bridge.cs` 统一迁至 `SelfClaw.Desktop/WebView/Bridges/` 并瘦身为纯 JSON 协议翻译器。设置页/工作台的表单状态 ViewModel 留待阶段 9 原生 XAML 壳开发时按实际绑定需求建立。

### 4.4 Seam 4：显式组合根与生命周期协调

- **显式组合选项与启动校验**：改造 `AddSelfClawInfrastructure(...)` 支持显式组合选项，配合统一组合入口按确定顺序装配 `Infrastructure` + `Platform.Windows` + `Application` + `Presentation` + 外壳，并以启动校验确保 `IDirectCompressionPolicySource`、`INetworkProxySource`、`IWorkspaceShellPreferenceSource` 等策略源不会静默回退默认值。
- **`AppLifecycleCoordinator`（带壳侧扩展钩子）**：在 `SelfClaw.Application` 抽离 `AppLifecycleCoordinator`，统一承载 AGENTS.md 不变量 #4 的 5 步关闭顺序（停受理 → 取消并等待活动 → 释放 UI 回调 → dispose 宿主 → 停壳）。通过 `IShellShutdownHook`（例如停 `WebViewMessageRouter`、释放托盘与壳层事件）让壳层参与第 1 步与第 3 步，而 `Application` 无需知晓 `WebViewMessageRouter`；WPF `App.OnExit` 只保留同步兜底。

---

## 5. 分阶段实施路线图（持续可绿切片）

> **本轮范围边界**：本轮按顺序执行 **阶段 0 → 阶段 1（裁撤 Pet & CLI 实现）→ 阶段 2–5（宿主分层解耦）**；**阶段 6–7（内核接入）**涉及运行时行为切换，作为后续独立阶段另行审批；**阶段 8（ACP 外部代理协议接入）**在全重构完成后另行设计与实施；**阶段 9（原生 Avalonia/WPF 壳）**为远期工作。

| 阶段 | 子切片 | 核心交付 | 行为变更 |
|---|---|---|---|
| **阶段 0** | 基线 | 落盘本修订文档、建立 `.scratch/host-modularization/tasks.md` 与当前全量测试基线 | 无 |
| **阶段 1a** | 裁撤 Pet | 完全删除 `Desktop/Pet/`、`libwebp.dll`、`SyncPetAssets`、托盘宠物开关、Vue 宠物页与资源、对应测试与 `docs/pet-system-design.md` | **移除桌面宠物** |
| **阶段 1b** | 去除旧 CLI 实现与无用字段 | 删除 `Infrastructure/Agents/Cli/`、`Desktop/Services/ProgrammingAssistant/`、`CliConversationSubmitter`、`CliAgentKind`、`CliChatTurnRequest`、`RunStartedEvent.AgentKind`、`ComposerSettings`、`ExecutionModeOverride`、Vue 编程助手页与 Direct/CLI 切换；SQLite schema 升版至 **v34** 并删除 `cli_agent_sessions` 表（不兼容旧 CLI 数据与配置）；保留 `IAgentChatRuntime`、`IAgentRuntimeAdapter`、`DispatchingAgentChatRuntime`、`AgentExecutionMode`、`ChatTurnRequest` 与 `AgentStreamEvent` | **移除旧 CLI 与无用表/字段（schema → v34，仅留接口待 ACP）** |
| **阶段 2a** | 核心契约收口 | 将 `StoragePaths`、`AttachmentPathRules`/`GeneratedImagePathRules`、`IAiProviderSettingsService` 及提供商/模型命令 DTO、`IAutomationScheduleCalculator` 迁入 `Core`；更新全仓库引用并独立跑绿 | 无 |
| **阶段 2b** | UI 线程缝（原地替换） | 在 `Core` 新增 `IUiDispatcher` / `IUiTimerFactory`，在 `Desktop` 内原地替换所有 `Dispatcher` / `DispatcherTimer`（不搬文件），跑绿全部测试 | 无 |
| **阶段 3** | 平台层解耦 | 新增 `SelfClaw.Platform.Windows`（`net10.0-windows10.0.19041.0`，无 `UseWPF`）承接 DPAPI、Registry 代理、JobObject、Shell 探测、ConPTY、WinUI Toast（含激活事件与 `IMainWindowVisibilitySource`）、`HWND` 版窗口激活/DWM、去 DI 化 `WindowsSingleInstanceGuard`；将 `TickerQAutomationScheduleRegistrar` 与 `GeneratedImageFileStore` 归位 `Infrastructure`；`SelfClaw.Infrastructure` 降回纯 **`net10.0`** | 无 |
| **阶段 4a** | `Application` 第一批 | 新增 `SelfClaw.Application`（`net10.0`，仅依赖 `Core`）；迁入基础设置存储与各设置服务、工作区服务、附件应用服务与维护宿主、`IFileDialogService` 契约 | 无 |
| **阶段 4b** | `Application` 第二批 | 迁入运行时引擎（TurnEngine / RunCoordinator / SessionCoordinator / Recorder / Finalizer / Deletion / Title）、输入队列服务、审批与提问协调器 | 无 |
| **阶段 4c** | `Application` 第三批 | 迁入子代理协调/投递、自动化编排与 `AutomationWorkbenchService`、生图工作台 `ImageGenerationWorkbenchService`、扩展工作台 `ExtensionWorkbenchService`、`TerminalSessionController`、`NotificationActivationCoordinator`、`AppLifecycleCoordinator`（含 `IShellShutdownHook`）与显式组合根 | 无 |
| **阶段 5a** | `Presentation` 第一批 | 新增 `SelfClaw.Presentation`（`net10.0`），冻结不可变呈现契约，`TranscriptProjection` DI 化 + `ITranscriptProjectionFactory`，引入 `IMediaAssetUriResolver` 解除虚拟主机 URL 硬编码 | 无 |
| **阶段 5b** | `Presentation` 第二批 | 拆分 `MainWindowViewModel` 为 5 个聚焦子 ViewModel；建立审批/提问/队列/活动/终端呈现 ViewModel | 无 |
| **阶段 5c** | `Desktop` 瘦身与门禁 | 瘦身全部 WebView Bridge 至 `SelfClaw.Desktop/WebView/Bridges/`；按目标层重整 `SelfClaw.Tests`、重配各程序集 `InternalsVisibleTo`、新增**程序集依赖守卫测试**；同步更新 `AGENTS.md` 与 `modularization-plan.md` | 无 |
| **阶段 6** | 后续独立阶段（对应 `modularization-plan` 阶段 D） | `Infrastructure` 接入 `SelfClaw.LlmProvider`（Chat / Embedding / 模型发现 / 生图 `IImageGenerator`），保留 `NetworkProxyHttpHandler` 与日志脱敏，删除旧 provider 与 `OpenAiImageGenerationClient` | 需对比回归 |
| **阶段 7** | 后续独立阶段（对应 `modularization-plan` 阶段 C） | `Infrastructure/Agents/Direct` 接入 `SelfClaw.AgentCore` + `SelfClaw.AgentContracts`（Todo / AskUser / Skill / Subagent 贡献器与审批/屏障/steer 桥接），对比请求与事件快照后删除旧 `DirectTurnRun` 等实现 | 需对比回归 |
| **阶段 8** | 全重构完成后独立阶段 | **ACP 协议外部代理接入**：基于保留的 `IAgentRuntimeAdapter` / `DispatchingAgentChatRuntime` / `ChatTurnRequest` / `AgentStreamEvent` 设计并实现 ACP 协议适配器，支持接入第三方 Agent 框架 | 新功能 |
| **阶段 9** | 远期可选 | 新增 `SelfClaw.Desktop.Avalonia`（或原生 WPF 壳），直接绑定 `SelfClaw.Presentation` 实时 ViewModel 树，并按需补充设置与工作台表单 ViewModel，零改动复用全部后端 | 新 UI 壳 |

---

## 6. 验收标准

每个阶段完成必须同时满足：

1. **构建、依赖边界与架构守卫**：
   - `dotnet restore SelfClaw.slnx --force-evaluate` 与 `dotnet build SelfClaw.slnx` 0 错误且无新增警告（沿用既有 `NoWarn` 配置）。
   - `SelfClaw.Core`、`SelfClaw.Infrastructure`、`SelfClaw.Application`、`SelfClaw.Presentation` 均为纯 `net10.0`，零 `System.Windows` / `WebView2` / `ProtectedData` / `Microsoft.Win32` 引用；`SelfClaw.Platform.Windows` 保持 `net10.0-windows10.0.19041.0` 且不启用 `UseWPF`、零 WPF 引用。
   - 阶段 5c 起，程序集依赖守卫测试自动验证 `Application` 不引用 `Infrastructure`、4 个 `net10.0` 项目不引用任何 Windows/UI 程序集、`Core` 保持契约纯净。
2. **自动化测试**：
   - `dotnet test SelfClaw.slnx` 全量通过；
   - `$env:SELFCLAW_DESKTOP_SMOKE = '1'; dotnet test SelfClaw.Tests/SelfClaw.Tests.csproj` 桌面与恢复冒烟通过；
   - `cd SelfClaw.TranscriptVue && npm test` 全量通过（验证裁剪 Pet / ProgrammingAssistant 后的 WebView 协议与前端功能完整）。
3. **端到端运行与发布包校验**：
   - `dotnet run --project SelfClaw.Desktop/SelfClaw.Desktop.csproj` 手工覆盖 Direct 回合、审批、`ask_user`、队列与 steer、附件、终端、子代理看板、Git 审查、生图工作台、自动化、设置页、托盘、通知激活与单实例唤醒；
   - 验证全新初始化的数据库为 schema **v34** 且不再包含 `cli_agent_sessions` 表，非 v34 旧库继续按只读拒绝规则处理，同时 `DispatchingAgentChatRuntime` 多模式分派契约单测持续通过；
   - 单文件发布（命令见 `AGENTS.md`）后确认发布目录完整携带 `Assets/` 与 `runtimes/win-x64/native/rg.exe`，且不再包含已删除的 `libwebp.dll` 与宠物资源。
