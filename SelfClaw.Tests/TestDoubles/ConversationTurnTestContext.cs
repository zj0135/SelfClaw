using SelfClaw.Application.ConversationInputs;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Models;
using SelfClaw.Core.Options;
using SelfClaw.Core.Runtime;
using SelfClaw.Core.Runtime.Agent;
using SelfClaw.Core.Storage;
using SelfClaw.Desktop.Services.ConversationInputs;
using SelfClaw.Application.Runtime;
using SelfClaw.Infrastructure.Data.Sqlite;
using SelfClaw.Infrastructure.Extensions.Skills;
using SelfClaw.Infrastructure.Data.Sqlite.Repositories;

namespace SelfClaw.Tests.TestDoubles;

internal sealed class ConversationTurnTestContext : IDisposable
{
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02];
    private static readonly JsonSerializerOptions PayloadJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string _root = Path.Combine(Path.GetTempPath(), "SelfClawP2Tests", Guid.NewGuid().ToString("N"));
    private ConversationRuntimeState? _state;
    private long _inputSequence;

    internal ConversationTurnTestContext()
    {
        Database = new SqliteDatabase(StoragePathDefaults.Create(_root, Path.Combine(_root, "turns.db"), Path.Combine(_root, "secrets")));
        Conversations = new SqliteConversationRepository(Database);
        Turns = new SqliteConversationTurnRepository(Database);
        Compactions = new SqliteConversationCompactionRepository(Database);
        Inputs = new SqliteConversationInputRepository(Database, new SkillTokenParser());
        var now = DateTimeOffset.UtcNow;
        Conversation = new ConversationRecord(Guid.NewGuid(), "P2 fixture", null, ToolPermissionMode.RequireApproval, "build", now, now);
        Record = new ConversationTurnRecord(Guid.NewGuid(), Conversation.Id, AgentExecutionMode.Direct,
            DirectTurnOrigin.Interactive, ConversationTurnStatus.Running, now);
        Agent = new AgentRuntimeDefinition("build", "Builder", "fixture", AgentExecutionMode.Direct,
            AgentRuntimeDefinition.SystemToolPolicy, [], [], [], [], string.Empty);
        InputSession = new DirectTurnInputSession(Conversation.Id, Record.Id, RunId, Inputs, Inputs, Changes);
        Turn = new AgentTurnState(Record, Agent, InputSession);
        Recorder = CreateRecorder();
        Finalizer = new DesktopTurnFinalizer(Turns, NullLogger<DesktopTurnFinalizer>.Instance);
    }

    internal SqliteDatabase Database { get; }
    internal SqliteConversationRepository Conversations { get; }
    internal SqliteConversationTurnRepository Turns { get; }
    internal SqliteConversationCompactionRepository Compactions { get; }
    internal SqliteConversationInputRepository Inputs { get; }
    internal ConversationRecord Conversation { get; }
    internal ConversationTurnRecord Record { get; }
    internal AgentRuntimeDefinition Agent { get; }
    internal Guid RunId { get; } = Guid.NewGuid();
    internal ConversationInputChangeNotifier Changes { get; } = new();
    internal DirectTurnInputSession InputSession { get; }
    internal AgentTurnState Turn { get; }
    internal ConversationTurnRecorder Recorder { get; }
    internal DesktopTurnFinalizer Finalizer { get; }
    internal ConversationRuntimeState State => _state ?? throw new InvalidOperationException("Start the fixture first.");

    internal Task<IReadOnlyList<ConversationCompactionRecord>> ListCompactionsAsync()
        => Compactions.ListAsync(Conversation.Id);

    internal Task<ConversationCompactionRecord?> LatestCompactionAsync()
        => Compactions.GetLatestAsync(Conversation.Id);

    internal async Task StartAsync(string prompt = "U0")
    {
        var start = await Turns.StartTurnAsync(new ConversationTurnStart(Conversation, Record, prompt, Guid.NewGuid()));
        _state = new ConversationRuntimeState(Conversation, [start.Turn], start.Messages, []);
        Recorder.BeginTurn(State, Turn);
    }

    internal ConversationTurnRecorder CreateRecorder(IConversationTurnRepository? turns = null, IConversationInputRepository? inputs = null)
        => new(Conversations, turns ?? Turns, inputs ?? Inputs, NullLogger<ConversationTurnRecorder>.Instance);

    internal Task ApplyAsync(AgentStreamEvent streamEvent)
        => Recorder.ApplyEventAsync(State, Turn, streamEvent, Finalizer, CancellationToken.None);

    internal async Task<ConversationInputBatch> SeedClaimAsync(params string[] prompts)
    {
        await SeedPendingSteerAsync(prompts);
        return await InputSession.ReadBoundaryAsync()
            ?? throw new InvalidOperationException("The pending fixture batch was not claimable.");
    }

    /// <summary>Inserts Pending steers targeted at this turn without claiming them.</summary>
    internal Task SeedPendingSteerAsync(params string[] prompts)
        => SeedPendingSteersAsync(null, prompts);

    /// <summary>Seeds one Pending steer whose payload carries a real stored image reference.</summary>
    internal async Task<AttachmentReference> SeedPendingSteerWithAttachmentAsync(string prompt)
    {
        var attachmentId = Guid.NewGuid();
        var root = AttachmentPathRules.ResolveRoot(Database.Paths.AppDataDirectory);
        var relativePath = AttachmentPathRules.CreateRelativePath(Conversation.Id, attachmentId,
            AttachmentPathRules.PngMediaType);
        Directory.CreateDirectory(AttachmentPathRules.ResolveConversationDirectory(root, Conversation.Id));
        await File.WriteAllBytesAsync(Path.Combine(root, relativePath), PngBytes);
        var reference = new AttachmentReference(attachmentId, "steer.png", AttachmentPathRules.PngMediaType,
            PngBytes.Length, relativePath);
        await SeedPendingSteersAsync([reference], [prompt]);
        return reference;
    }

    private async Task SeedPendingSteersAsync(IReadOnlyList<AttachmentReference>? attachments, params string[] prompts)
    {
        var snapshot = JsonSerializer.Serialize(new ConversationInputExecutionSnapshot("build", 1,
            AgentExecutionMode.Direct, Guid.NewGuid(), null, null, ToolPermissionMode.RequireApproval),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        await using var connection = await Database.OpenConnectionAsync();
        await using var transaction = connection.BeginTransaction();
        foreach (var prompt in prompts)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT INTO conversation_inputs
                    (id, conversation_id, client_request_id, sequence, kind, target_turn_id,
                     payload_json, execution_snapshot_json, status, revision, claim_id, claim_owner_run_id,
                     created_at_utc, updated_at_utc)
                VALUES ($id, $conversation, $request, $sequence, 1, $turn, $payload, $snapshot, 0, 1, NULL, NULL, $now, $now);
                """;
            command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
            command.Parameters.AddWithValue("$conversation", Conversation.Id.ToString());
            command.Parameters.AddWithValue("$request", Guid.NewGuid().ToString());
            command.Parameters.AddWithValue("$sequence", ++_inputSequence);
            command.Parameters.AddWithValue("$turn", Record.Id.ToString());
            command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(new { version = 1, prompt, attachments }, PayloadJson));
            command.Parameters.AddWithValue("$snapshot", snapshot);
            command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            await command.ExecuteNonQueryAsync();
        }
        await transaction.CommitAsync();
    }

    internal async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = await Database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    internal async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = await Database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    public void Dispose()
    {
        InputSession.Close();
        if (!Directory.Exists(_root)) return;
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }
}
