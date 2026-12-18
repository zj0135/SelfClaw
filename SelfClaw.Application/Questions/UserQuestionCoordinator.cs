using System.Collections.Concurrent;
using SelfClaw.Core.Interfaces;
using SelfClaw.Core.Runtime;

namespace SelfClaw.Application.Questions;

public sealed class UserQuestionCoordinator : IUserQuestionHandler
{
    private readonly ConcurrentDictionary<Guid, PendingUserQuestion> _pendingQuestions = new();

    public event Action<UserQuestionRequest>? QuestionAsked;

    /// <summary>
    /// Raised whenever a pending question leaves the queue for any reason (answered, cancelled, or dismissed
    /// in bulk). Lets the UI drop a single dock entry without caring how the request was closed.
    /// </summary>
    public event Action<Guid>? QuestionClosed;

    public UserQuestionRequest? GetPendingRequest(Guid requestId)
        => _pendingQuestions.TryGetValue(requestId, out var pending) ? pending.Request : null;

    public Task<UserQuestionAnswer> RequestAnswerAsync(
        UserQuestionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var completionSource = new TaskCompletionSource<UserQuestionAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration registration = default;

        if (cancellationToken.CanBeCanceled)
        {
            registration = cancellationToken.Register(() =>
            {
                if (_pendingQuestions.TryRemove(request.RequestId, out var pending))
                {
                    pending.CompletionSource.TrySetCanceled(cancellationToken);
                    DisposeRegistrations(pending);
                    RaiseQuestionClosed(request.RequestId);
                }
            });
        }

        var pendingQuestion = new PendingUserQuestion(request, completionSource, registration);
        if (!_pendingQuestions.TryAdd(request.RequestId, pendingQuestion))
        {
            registration.Dispose();
            throw new InvalidOperationException($"A question for '{request.RequestId}' is already pending.");
        }

        if (cancellationToken.IsCancellationRequested &&
            _pendingQuestions.TryRemove(request.RequestId, out var canceledPending))
        {
            DisposeRegistrations(canceledPending);
            canceledPending.CompletionSource.TrySetCanceled(cancellationToken);
            return canceledPending.CompletionSource.Task;
        }

        try
        {
            QuestionAsked?.Invoke(request);
        }
        catch
        {
            // A presenter that cannot render the dock must not leave the turn blocked forever, so the batch
            // settles as skipped instead of throwing into a call that is already waiting.
            TryAnswer(request.RequestId, SkippedAnswer(request.RequestId));
        }

        return AwaitAnswerAsync(pendingQuestion);
    }

    public bool SubmitAnswers(
        Guid requestId,
        bool skipped,
        IReadOnlyList<UserQuestionPromptSubmission>? answers)
    {
        if (skipped)
        {
            if (answers is { Count: > 0 })
            {
                throw new ArgumentException("A skipped question cannot carry answers.");
            }

            return TryAnswer(requestId, SkippedAnswer(requestId));
        }

        var request = GetPendingRequest(requestId);
        if (request is null)
        {
            return false;
        }

        if (answers is null || answers.Count == 0)
        {
            throw new ArgumentException("answers must carry at least one answer; skip the question instead.");
        }

        var promptAnswers = BuildPromptAnswers(request, answers);
        return TryAnswer(requestId, new UserQuestionAnswer(requestId, promptAnswers, Skipped: false));
    }

    public bool TryAnswer(Guid requestId, UserQuestionAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (!_pendingQuestions.TryRemove(requestId, out var pending))
        {
            return false;
        }

        DisposeRegistrations(pending);
        var resolved = pending.CompletionSource.TrySetResult(answer);
        RaiseQuestionClosed(requestId);
        return resolved;
    }

    public void DismissAll()
    {
        foreach (var requestId in _pendingQuestions.Keys)
        {
            TryAnswer(requestId, SkippedAnswer(requestId));
        }
    }

    private static UserQuestionAnswer SkippedAnswer(Guid requestId)
        => new(requestId, [], Skipped: true);

    private static IReadOnlyList<UserQuestionPromptAnswer> BuildPromptAnswers(
        UserQuestionRequest request,
        IReadOnlyList<UserQuestionPromptSubmission> submissions)
    {
        var resolved = new Dictionary<Guid, UserQuestionPromptAnswer>();
        foreach (var submission in submissions)
        {
            var answer = BuildPromptAnswer(request, submission);
            if (!resolved.TryAdd(answer.PromptId, answer))
            {
                throw new ArgumentException($"Prompt '{answer.PromptId}' was answered more than once.");
            }
        }

        // A prompt the UI left out is recorded as skipped, so the model still sees every question it asked.
        return request.Prompts
            .Select(prompt => resolved.TryGetValue(prompt.PromptId, out var answer)
                ? answer
                : new UserQuestionPromptAnswer(prompt.PromptId, [], null, Skipped: true))
            .ToArray();
    }

    private static UserQuestionPromptAnswer BuildPromptAnswer(
        UserQuestionRequest request,
        UserQuestionPromptSubmission submission)
    {
        var prompt = request.Prompts.FirstOrDefault(candidate => candidate.PromptId == submission.PromptId)
            ?? throw new ArgumentException($"Prompt '{submission.PromptId}' does not belong to this question.");

        var selected = new List<string>();
        foreach (var candidate in submission.SelectedLabels ?? [])
        {
            if (string.IsNullOrWhiteSpace(candidate) ||
                !prompt.Options.Any(option => string.Equals(option.Label, candidate, StringComparison.Ordinal)))
            {
                throw new ArgumentException($"'{candidate}' is not an option of this question.");
            }

            if (!selected.Contains(candidate, StringComparer.Ordinal))
            {
                selected.Add(candidate);
            }
        }

        var other = submission.OtherText?.Trim();
        if (other is { Length: > AskUserRules.MaximumOtherTextLength })
        {
            throw new ArgumentException($"other must be at most {AskUserRules.MaximumOtherTextLength} characters.");
        }

        var normalizedOther = string.IsNullOrEmpty(other) ? null : other;
        if (selected.Count == 0 && normalizedOther is null)
        {
            throw new ArgumentException($"Prompt '{submission.PromptId}' needs a selected option or a free-text answer.");
        }

        return new UserQuestionPromptAnswer(submission.PromptId, selected, normalizedOther, Skipped: false);
    }

    private void RaiseQuestionClosed(Guid requestId)
    {
        try
        {
            QuestionClosed?.Invoke(requestId);
        }
        catch
        {
        }
    }

    private static async Task<UserQuestionAnswer> AwaitAnswerAsync(PendingUserQuestion pendingQuestion)
    {
        try
        {
            return await pendingQuestion.CompletionSource.Task.ConfigureAwait(false);
        }
        finally
        {
            DisposeRegistrations(pendingQuestion);
        }
    }

    private static void DisposeRegistrations(PendingUserQuestion pending)
        => pending.CancellationRegistration.Dispose();
}
