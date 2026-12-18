using SelfClaw.Core.Models;

namespace SelfClaw.Presentation.Shell;

/// <summary>
/// Coordinates cross-ViewModel selection state (monotonic selection version, active conversation
/// snapshot, and global capability revision) without creating circular DI dependencies.
/// </summary>
internal sealed class ShellSelectionState
{
    private int _selectionVersion;
    private long _capabilityRevision;

    public int SelectionVersion => _selectionVersion;

    public ConversationRecord? SelectedConversation { get; set; }

    public long CapabilityRevision => _capabilityRevision;

    public event Action? CapabilityRevisionChanged;

    public int AdvanceSelectionVersion() => ++_selectionVersion;

    public bool TryUpdateCapabilityRevision(long revision)
    {
        if (revision <= _capabilityRevision)
        {
            return false;
        }

        _capabilityRevision = revision;
        CapabilityRevisionChanged?.Invoke();
        return true;
    }
}
