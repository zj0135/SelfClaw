using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SelfClaw.Core.Interfaces;
using SelfClaw.Presentation.Transcript;
using SelfClaw.Presentation.Workspace;

namespace SelfClaw.Presentation.Shell;

public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    private const string ApplicationTitle = "SelfClaw";

    private readonly ShellSelectionState _selectionState;
    private readonly IExtensionStateChangeNotifier _extensionChanges;
    private readonly IUiDispatcher? _dispatcher;
    private Task? _initializationTask;
    private bool _disposed;

    internal ShellViewModel(
        WorkspaceSelectorViewModel workspaces,
        ConversationNavigationViewModel navigation,
        ChatSessionViewModel chatSession,
        ComposerViewModel composer,
        ShellSelectionState selectionState,
        IExtensionStateChangeNotifier extensionChanges,
        IUiDispatcher? dispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(workspaces);
        ArgumentNullException.ThrowIfNull(navigation);
        ArgumentNullException.ThrowIfNull(chatSession);
        ArgumentNullException.ThrowIfNull(composer);
        ArgumentNullException.ThrowIfNull(selectionState);
        ArgumentNullException.ThrowIfNull(extensionChanges);

        Workspaces = workspaces;
        Navigation = navigation;
        ChatSession = chatSession;
        Composer = composer;
        _selectionState = selectionState;
        _extensionChanges = extensionChanges;
        _dispatcher = dispatcher;

        _extensionChanges.StateChanged += OnExtensionStateChanged;
        Navigation.PropertyChanged += OnNavigationPropertyChanged;
        Navigation.StateInvalidated += OnChildStateInvalidated;
        Workspaces.StateInvalidated += OnChildStateInvalidated;
        Composer.StateInvalidated += OnChildStateInvalidated;
        ChatSession.PropertyChanged += OnChatSessionPropertyChanged;
    }

    public ShellViewModel(
        WorkspaceSelectorViewModel workspaces,
        ConversationNavigationViewModel navigation,
        ChatSessionViewModel chatSession,
        ComposerViewModel composer,
        IExtensionStateChangeNotifier extensionChanges,
        IUiDispatcher? dispatcher = null)
        : this(
            workspaces,
            navigation,
            chatSession,
            composer,
            new ShellSelectionState(),
            extensionChanges,
            dispatcher)
    {
    }

    public WorkspaceSelectorViewModel Workspaces { get; }

    public ConversationNavigationViewModel Navigation { get; }

    public ChatSessionViewModel ChatSession { get; }

    public ComposerViewModel Composer { get; }

    public long CapabilityRevision => _selectionState.CapabilityRevision;

    /// <summary>
    /// 任务栏 / Alt+Tab 只认窗口标题，网页里的顶栏到不了那一层。没有选中会话时回落到应用名：
    /// 空标题会被系统显示成 exe 文件名，任务栏需要一个恒定的可识别名字。
    /// 网页顶栏不同——它在没有会话时留空（见 WindowTitle.vue），两者刻意不一致。
    /// </summary>
    public string WindowTitle => Navigation.SelectedConversation is { Title: var title } && !string.IsNullOrWhiteSpace(title)
        ? $"{title} - {ApplicationTitle}"
        : ApplicationTitle;

    /// <summary>
    /// 启动时一次性加载：代理、工作区、会话列表，并发布初始 transcript。
    /// 由宿主窗口（OnLoaded）与通知激活服务调用，是渲染路径的引导入口。
    /// </summary>
    public Task InitializeAsync()
    {
        _dispatcher?.VerifyAccess();
        if (_initializationTask is null || _initializationTask.IsFaulted || _initializationTask.IsCanceled)
        {
            _initializationTask = InitializeCoreAsync();
        }

        return _initializationTask;
    }

    public void UpdateCapabilityRevision(long revision)
    {
        if (!_selectionState.TryUpdateCapabilityRevision(revision))
        {
            return;
        }

        OnPropertyChanged(nameof(CapabilityRevision));
        OnPropertyChanged(string.Empty);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _extensionChanges.StateChanged -= OnExtensionStateChanged;
        Navigation.PropertyChanged -= OnNavigationPropertyChanged;
        Navigation.StateInvalidated -= OnChildStateInvalidated;
        Workspaces.StateInvalidated -= OnChildStateInvalidated;
        Composer.StateInvalidated -= OnChildStateInvalidated;
        ChatSession.PropertyChanged -= OnChatSessionPropertyChanged;

        ChatSession.Dispose();
        Navigation.Dispose();
        Composer.Dispose();
    }

    private async Task InitializeCoreAsync()
    {
        Composer.ReloadAgents();
        await Workspaces.ReloadWorkspaceRootListAsync();
        await Navigation.ReloadConversationsAsync();
        await Navigation.WaitForSelectionLoadAsync();

        ChatSession.PublishNow(false);
        OnPropertyChanged(string.Empty);
    }

    private void OnExtensionStateChanged(long revision)
    {
        if (_disposed || _dispatcher?.IsShuttingDown == true)
        {
            return;
        }

        if (_dispatcher is not null && !_dispatcher.CheckAccess())
        {
            _dispatcher.Post(() =>
            {
                if (!_disposed)
                {
                    UpdateCapabilityRevision(revision);
                }
            });
            return;
        }

        UpdateCapabilityRevision(revision);
    }

    private void OnNavigationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) ||
            e.PropertyName == nameof(ConversationNavigationViewModel.SelectedConversation))
        {
            OnPropertyChanged(nameof(WindowTitle));
        }
    }

    private void OnChildStateInvalidated()
        => OnPropertyChanged(string.Empty);

    private void OnChatSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName))
        {
            OnPropertyChanged(string.Empty);
        }
    }
}
