using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pinpoint.App;
using Pinpoint.Core;

// The tests share process-wide state (settings, the WPF resource assembly), so they run one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Pinpoint.App.Tests;

/// <summary>Points settings, keys and logs at a temp folder before anything reads them, so tests never touch real data.</summary>
internal static class AppTestEnvironment
{
    private static readonly object Lock = new();
    private static bool _ready;
    public static string DataDir { get; } = Path.Combine(Path.GetTempPath(), $"pinpoint-apptests-{Guid.NewGuid():N}");

    public static void EnsureReady()
    {
        lock (Lock)
        {
            if (_ready) return;
            Directory.CreateDirectory(DataDir);
            AppPaths.DataDir = DataDir;
            KeyValueStore.Default = new KeyValueStore(Path.Combine(DataDir, "settings.json"));
            SecretStore.Default = new MemorySecretStore();
            ChatGPTAccount.Shared = new ChatGPTAccount(SecretStore.Default, KeyValueStore.Default);
            PinpointLog.WriteToFile = false;
            ImageFiles.Codec = new WicCodec();
            TextMetrics.Current = new WpfTextMeasurer();
            // Registers the pack:// scheme the windows use for their icon, as starting the real app does.
            RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);
            _ready = true;
        }
    }
}

/// <summary>WPF needs a single-threaded apartment with a dispatcher; xunit v2 has neither.</summary>
internal static class Sta
{
    public static void Run(Action body)
    {
        AppTestEnvironment.EnsureReady();
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try
            {
                body();
                Pump();
            }
            catch (Exception e) { failure = ExceptionDispatchInfo.Capture(e); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromMinutes(2))) throw new TimeoutException("The UI test thread didn't finish.");
        failure?.Throw();
    }

    /// <summary>Runs queued dispatcher work (layout, deferred rebuilds), so errors there fail the test too.</summary>
    public static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    public static void Layout(UIElement e, double width, double height)
    {
        e.Measure(new Size(width, height));
        e.Arrange(new Rect(0, 0, width, height));
        e.UpdateLayout();
    }

    /// <summary>Renders a laid-out element and returns its BGRA pixels.</summary>
    public static byte[] Render(Visual v, int width, int height)
    {
        var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        var pixels = new byte[width * height * 4];
        bmp.CopyPixels(pixels, width * 4, 0);
        return pixels;
    }

    public static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pinpoint-test-{Guid.NewGuid():N}");
    public TempDir() { Directory.CreateDirectory(Path); }
    public void Dispose() { try { Directory.Delete(Path, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}
