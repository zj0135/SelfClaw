using System.ComponentModel;

namespace SelfClaw.Presentation.Activities;

public interface IActivityPanelScopeSource : INotifyPropertyChanged
{
    Guid? CaptureActivityParent();
}
