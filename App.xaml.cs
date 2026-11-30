using Microsoft.UI.Xaml;

namespace sumi;

public partial class App : Application
{
    private Task<StoredDocument>? _session;
    private Window? _window;

    internal App(Task<StoredDocument> session)
    {
        _session = session;
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new Window { Title = "sumi", SystemBackdrop = new Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop() };
        var view = new MainView();
        _window.Content = view;
        view.AttachWindow(_window);
        // Leave the Win32 message loop after the window's close handlers have finished.
        // A canceled close (hide to tray) never raises Closed.
        _window.Closed += (_, _) => _window.DispatcherQueue.TryEnqueue(() => Interop.NativeMethods.PostQuitMessage(0));
        var document = await _session!;
        _session = null;
        view.RestoreSession(document);
        _window.Activate();
    }
}
