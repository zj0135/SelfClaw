using System.Windows.Threading;
using SelfClaw.Core.Interfaces;

namespace SelfClaw.Desktop.Services.Threading;

internal sealed class WpfUiTimerFactory : IUiTimerFactory
{
    private readonly Dispatcher _dispatcher;

    public WpfUiTimerFactory(Dispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        _dispatcher = dispatcher;
    }

    public IUiTimer Create(TimeSpan interval) => new WpfUiTimer(_dispatcher, interval);
}
