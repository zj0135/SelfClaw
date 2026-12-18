using CommunityToolkit.Mvvm.ComponentModel;
using SelfClaw.Application.AgentActivity;
using SelfClaw.Application.Questions;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Runtime;

namespace SelfClaw.Presentation.Questions;

public sealed partial class UserQuestionViewModel : ObservableObject, IDisposable
{
    private readonly UserQuestionCoordinator _handler;
    private readonly AgentActivityCoordinator _activity;
    private readonly IUiDispatcher _dispatcher;
    private PendingUserQuestion? _currentQuestion;
    private string? _conversationTitle;
    private long _revision;
    private int _queued;
    private bool _disposed;

    public UserQuestionViewModel(
        UserQuestionCoordinator handler,
        AgentActivityCoordinator activity,
        IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(dispatcher);

        _handler = handler;
        _activity = activity;
        _dispatcher = dispatcher;

        _activity.SnapshotChanged += OnActivityChanged;
        SyncFromSnapshot(_activity.CurrentSnapshot, notifyStateChanged: false);
    }

    public event Action<UserQuestionState>? StateChanged;

    public PendingUserQuestion? CurrentQuestion => _currentQuestion;

    public string? ConversationTitle => _conversationTitle;

    public bool HasPendingQuestion => _currentQuestion is not null;

    public long Revision => Volatile.Read(ref _revision);

    public UserQuestionState CaptureState()
    {
        var snapshot = _activity.CurrentSnapshot;
        var question = Project(snapshot.Question);
        var revision = Interlocked.Increment(ref _revision);
        _currentQuestion = question;
        _conversationTitle = snapshot.ConversationTitle;
        return new UserQuestionState(question, snapshot.ConversationTitle, revision);
    }

    public UserQuestionRequest? GetPendingRequest(Guid requestId)
        => _handler.GetPendingRequest(requestId);

    public bool Resolve(Guid requestId, UserQuestionAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return _handler.TryAnswer(requestId, answer);
    }

    public bool Resolve(
        Guid requestId,
        bool skipped,
        IReadOnlyList<UserQuestionPromptSubmission>? answers)
        => _handler.SubmitAnswers(requestId, skipped, answers);

    public bool SkipCurrent()
        => _currentQuestion is { } question
           && Resolve(question.RequestId, new UserQuestionAnswer(question.RequestId, [], Skipped: true));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _activity.SnapshotChanged -= OnActivityChanged;
    }

    private void OnActivityChanged(object? sender, AgentActivitySnapshot snapshot)
    {
        if (_disposed || _dispatcher.IsShuttingDown || Interlocked.Exchange(ref _queued, 1) != 0)
        {
            return;
        }

        _dispatcher.Post(() =>
        {
            Interlocked.Exchange(ref _queued, 0);
            if (!_disposed)
            {
                SyncFromSnapshot(_activity.CurrentSnapshot, notifyStateChanged: true);
            }
        });
    }

    private void SyncFromSnapshot(AgentActivitySnapshot snapshot, bool notifyStateChanged)
    {
        var nextQuestion = Project(snapshot.Question);
        var questionChanged = nextQuestion?.RequestId != _currentQuestion?.RequestId;
        var titleChanged = !string.Equals(snapshot.ConversationTitle, _conversationTitle, StringComparison.Ordinal);

        _currentQuestion = nextQuestion;
        _conversationTitle = snapshot.ConversationTitle;

        if (!questionChanged && !titleChanged)
        {
            return;
        }

        OnPropertyChanged(nameof(CurrentQuestion));
        OnPropertyChanged(nameof(HasPendingQuestion));
        OnPropertyChanged(nameof(ConversationTitle));

        if (!notifyStateChanged || !questionChanged)
        {
            return;
        }

        var revision = Interlocked.Increment(ref _revision);
        OnPropertyChanged(nameof(Revision));
        StateChanged?.Invoke(new UserQuestionState(nextQuestion, snapshot.ConversationTitle, revision));
    }

    // Projected field by field instead of shipping the record: the dock reads this shape, and a turn id it
    // never uses would become part of the frontend contract.
    private static PendingUserQuestion? Project(UserQuestionRequest? question)
        => question is null
            ? null
            : new PendingUserQuestion(
                question.RequestId,
                question.ConversationId,
                question.Prompts.Select(prompt => new PendingUserQuestionPrompt(
                    prompt.PromptId,
                    prompt.Header,
                    prompt.Question,
                    prompt.MultiSelect,
                    prompt.Options.Select(option => new PendingUserQuestionOption(
                        option.Label,
                        option.Description)).ToArray())).ToArray());
}
