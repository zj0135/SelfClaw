using SelfClaw.Core.Runtime;

namespace SelfClaw.Application.Questions;

internal sealed record PendingUserQuestion(
    UserQuestionRequest Request,
    TaskCompletionSource<UserQuestionAnswer> CompletionSource,
    CancellationTokenRegistration CancellationRegistration);
