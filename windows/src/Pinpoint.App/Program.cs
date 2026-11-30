using System.Windows;
using System.Windows.Threading;
using Pinpoint.Core;

namespace Pinpoint.App;

internal static class Program
{
    private const string InstanceName = "app.pinpoint.Pinpoint.single-instance";

    [STAThread]
    public static int Main()
    {
        using var mutex = new Mutex(true, InstanceName, out bool first);
        using var wake = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".wake");
        if (!first)
        {
            // Pinpoint is already running: ask it to come forward instead of starting twice.
            wake.Set();
            return 0;
        }

        PinpointLog.WriteToFile = true;
        ImageFiles.Codec = new WicCodec();
        TextMetrics.Current = new WpfTextMeasurer();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            PinpointLog.App.Error($"unhandled: {e.Exception}");
            AppController.ShowError("Something went wrong", e.Exception.Message);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => PinpointLog.App.Error($"fatal: {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) => { PinpointLog.App.Error($"background task: {e.Exception}"); e.SetObserved(); };

        using var controller = new AppController();
        app.Startup += (_, _) => controller.Start();

        var listener = new Thread(() =>
        {
            while (wake.WaitOne())
                app.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () => controller.OpenLibraryFolder());
        }) { IsBackground = true, Name = "Pinpoint second-launch listener" };
        listener.Start();

        return app.Run();
    }
}
