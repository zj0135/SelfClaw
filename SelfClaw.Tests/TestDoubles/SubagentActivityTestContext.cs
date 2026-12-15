using SelfClaw.Application.Approvals;
using SelfClaw.Desktop.Services.Tools;
using SelfClaw.Desktop.Services.Agents.Definitions;
using SelfClaw.Core.Runtime;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Core.Models;
using SelfClaw.Application.Runtime;
using SelfClaw.Desktop.Services.Subagents;
using SelfClaw.Desktop.Services.Subagents.Models;
using SelfClaw.Infrastructure.Agents.Subagents.Persistence;
using SelfClaw.Infrastructure.Agents.Subagents.Runtime;
using SelfClaw.Infrastructure.Data.Sqlite;
using SelfClaw.Infrastructure.Data.Sqlite.Repositories;
using SelfClaw.Core.Options;

namespace SelfClaw.Tests.TestDoubles;

internal sealed class SubagentActivityTestContext : IDisposable
{
    private readonly string _rootPath;
    private readonly bool _ownsRoot;

    internal SubagentActivityTestContext(string? rootPath = null)
    {
        _rootPath = rootPath ?? Path.Combine(Path.GetTempPath(), "SelfClawTests", Guid.NewGuid().ToString("N"));
        _ownsRoot = rootPath is null;
        Database = new SqliteDatabase(StoragePathDefaults.Create(_rootPath, Path.Combine(_rootPath, "activity.db"), Path.Combine(_rootPath, "secrets")));
        Changes = new SubagentStateChangeNotifier(NullLogger<SubagentStateChangeNotifier>.Instance);
        Conversations = new SqliteConversationRepository(Database);
        Turns = new SqliteConversationTurnRepository(Database);
        Compactions = new SqliteConversationCompactionRepository(Database);
        Inputs = new SqliteConversationInputRepository(Database);
        Tasks = new SqliteSubagentTaskRepository(Database, new SubagentCompletionEnvelopeFactory(), Changes);
        Store = new InterceptingSubagentExecutionStore(Tasks);
        Registry = new SubagentActivityRegistry(Changes);
        Reader = new CountingSubagentActivityReader(new SqliteSubagentActivityReader(Database));
        Approvals = new ToolApprovalCoordinator();
        Service = new SubagentActivityService(Reader, Registry, Changes, Approvals, NullLogger<SubagentActivityService>.Instance);
        Recorder = new ConversationTurnRecorder(Conversations, Turns, Inputs, NullLogger<ConversationTurnRecorder>.Instance);
    }

    internal SqliteDatabase Database { get; }
    internal SubagentStateChangeNotifier Changes { get; }
    internal SqliteConversationRepository Conversations { get; }
    internal SqliteConversationTurnRepository Turns { get; }
    internal SqliteConversationCompactionRepository Compactions { get; }
    internal SqliteConversationInputRepository Inputs { get; }
    internal SqliteSubagentTaskRepository Tasks { get; }
    internal InterceptingSubagentExecutionStore Store { get; }
    internal SubagentActivityRegistry Registry { get; }
    internal CountingSubagentActivityReader Reader { get; }
    internal ToolApprovalCoordinator Approvals { get; }
    internal SubagentActivityService Service { get; }
    internal ConversationTurnRecorder Recorder { get; }
    internal SubagentTaskExecutionRegistry Executions { get; } = new();

    internal async Task<SubagentTaskRecord> CreateTaskAsync(ConversationRecord? parent = null, bool claim = true)
    {
        await Tasks.InitializeAsync();
        var task = await SubagentTaskTestData.CreateQueuedTaskAsync(Conversations, Tasks, parent);
        return claim
            ? await Tasks.TryClaimNextAsync(DateTimeOffset.UtcNow) ?? throw new InvalidOperationException("Could not claim task.")
            : task;
    }

    internal SubagentTaskExecutor CreateExecutor(SubagentTaskRecord task, ControlledSubagentRuntime runtime, TimeProvider? timeProvider = null)
    {
        var modelId = task.ResolvedModelProfileId ?? throw new InvalidOperationException("Missing model.");
        var settings = new StubAiModelCatalog(modelId)
        {
            EnabledModels = [new EnabledModelView(modelId, "Test", "test", "Fixture")]
        };
        return new SubagentTaskExecutor(Conversations, Turns, Compactions, Store, runtime, Recorder, Approvals,
            new SubagentTaskSnapshotSerializer(), new SubagentTaskPreflight(settings), Executions, timeProvider ?? TimeProvider.System,
            NullLogger<SubagentTaskExecutor>.Instance, Registry);
    }

    internal async Task<SubagentExecutionSession> RegisterSessionAsync(SubagentTaskRecord task)
    {
        var conversation = await Conversations.GetConversationAsync(task.ChildConversationId)
            ?? throw new InvalidOperationException("Missing child.");
        var input = new SubagentExecutionInput(conversation, await Turns.ListTurnsAsync(task.ChildConversationId),
            await Conversations.ListMessagesAsync(task.ChildConversationId), await Conversations.ListToolExecutionsAsync(task.ChildConversationId),
            await Compactions.ListAsync(task.ChildConversationId));
        return await Registry.RegisterAsync(task, input, Recorder, Store, TimeProvider.System);
    }

    internal SubagentTaskCoordinator CreateCoordinator()
        => new(Tasks, new SubagentDefinitionCatalog(StoragePathDefaults.CreateDefault()), new SubagentTaskSnapshotSerializer(),
            new SubagentTaskPreflight(new StubAiModelCatalog(Guid.NewGuid())),
            new SubagentTaskWakeSignal(), Executions);

    public void Dispose()
    {
        Service.Dispose();
        Approvals.RejectAll();
        if (_ownsRoot && Directory.Exists(_rootPath))
        {
            try { Directory.Delete(_rootPath, recursive: true); }
            catch (IOException) { }
        }
    }
}
