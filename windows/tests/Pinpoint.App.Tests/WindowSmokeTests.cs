using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pinpoint.App;
using Pinpoint.Core;

namespace Pinpoint.App.Tests;

/// <summary>Builds, lays out and renders the main UI pieces the way the app does, so crashes like a bad visual-tree swap show up in CI.</summary>
public class WindowSmokeTests
{
    private static PixelImage Image(int w = 320, int h = 200) => PixelImage.Solid(w, h, 0, 0, 255);

    private static Annotation Make(AnnotationKind kind, int i)
    {
        var start = new PointD(10 + i * 20, 10 + i * 10);
        return new Annotation(kind, start, new PointD(start.X + 60, start.Y + 40),
                              text: kind is AnnotationKind.Text or AnnotationKind.Callout or AnnotationKind.Step ? "Hi" : null,
                              note: kind == AnnotationKind.Note ? "Look here" : null);
    }

    [Fact]
    public void CanvasBuildsAndRebuildsWithEveryAnnotationKind() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var store = new LibraryStore(dir.Path);
        var image = Image();
        var model = new EditorModel(store.Create(image, "Smoke"), image, store);
        // 0.4.1 threw "Specified index is already in use" here, on the first build.
        var canvas = new CanvasView(model);
        Sta.Layout(canvas, image.Width, image.Height);
        var kinds = Enum.GetValues<AnnotationKind>();
        for (int i = 0; i < kinds.Length; i++) model.Add(Make(kinds[i], i));
        model.Undo();
        model.Redo();
        model.SelectedId = model.Annotations[0].Id;
        Sta.Layout(canvas, image.Width, image.Height);
        Assert.Equal(2, VisualTreeHelper.GetChildrenCount(canvas));
        Assert.Equal(kinds.Length, model.Annotations.Count);
        var px = Sta.Render(canvas, image.Width, image.Height);
        // Bottom-right corner is untouched: the blue screenshot shows through (BGRA).
        int last = px.Length - 4;
        Assert.True(px[last] > 200 && px[last + 2] < 60, "the screenshot should be drawn under the markup");

        var host = new CanvasHost(canvas);
        Sta.Layout(host, 800, 600);
        host.Fit();
        Assert.InRange(host.Percent, 1, 1000);
    });

    [Fact]
    public void TallScrollingCaptureFitsItsWidthInsteadOfShrinking() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var store = new LibraryStore(dir.Path);
        var image = Image(400, 4000);
        var model = new EditorModel(store.Create(image, "Scrolling"), image, store);
        var host = new CanvasHost(new CanvasView(model));
        Sta.Layout(host, 800, 600);
        host.Fit();
        // Fitting the whole page would show it at 14%; it stays at actual pixels and scrolls instead.
        Assert.Equal(100, host.Percent);
        Assert.Equal(0, host.VerticalOffset);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectionPickerRenders(bool recording) => Sta.Run(() =>
    {
        var monitor = new MonitorInfo(IntPtr.Zero, "Test display", new RectD(0, 0, 640, 400), true, 1);
        var windows = new List<WindowInfo> { new(IntPtr.Zero, "Notepad", "Untitled", new RectD(40, 40, 200, 120)) };
        var view = new SelectionView(monitor, Image(640, 400), windows, preferWindow: false, allowScrolling: true, scrolling: false, recording);
        Sta.Layout(view, 640, 400);
        Assert.Equal(640 * 400 * 4, Sta.Render(view, 640, 400).Length);

        var overlay = new SelectionOverlay(monitor, Image(640, 400), windows, preferWindow: true, allowScrolling: true, scrolling: false, _ => { }, recording);
        Assert.IsType<SelectionView>(overlay.Content);
    });

    [Fact]
    public void SettingsWindowBuildsWithTheWindowsGroup() => Sta.Run(() =>
    {
        var w = new SettingsWindow();
        Sta.Layout((FrameworkElement)w.Content, 560, 720);
        var groups = Sta.Descendants(w).OfType<GroupBox>().Select(g => (g.Header as TextBlock)?.Text).ToList();
        Assert.Contains("AI provider", groups);
        Assert.Contains("Windows", groups);
        CheckBox Box(string text) => Sta.Descendants(w).OfType<CheckBox>().Single(c => (c.Content as TextBlock)?.Text == text);
        Assert.True(Box("Add Pinpoint to the Start menu").IsChecked);
        Assert.True(Box("Check for updates once a day").IsChecked);
        // The test runner isn't Pinpoint.exe, so the startup option is off and can't be changed.
        Assert.False(Box("Open Pinpoint when you sign in to Windows").IsEnabled);
    });

    [Fact]
    public void AppIconResolvesFromAnyEntryPoint() => Sta.Run(() =>
    {
        using var s = Application.GetResourceStream(new Uri(AppController.IconUri))?.Stream;
        Assert.NotNull(s);
        Assert.True(s.Length > 0);
    });

    [Fact]
    public void MainWindowShowsEmptyEditorLibraryAndAssistant() => Sta.Run(() =>
    {
        using var dir = new TempDir();
        var store = new LibraryStore(dir.Path);
        var ws = new Workspace(store);
        var w = new MainWindow(ws);
        var root = (FrameworkElement)w.Content;
        Sta.Layout(root, 1280, 820);

        var image = Image();
        var editor = ws.Open(store.Create(image, "Smoke"), image);
        editor.Add(Make(AnnotationKind.Arrow, 0));
        Sta.Pump();
        Sta.Layout(root, 1280, 820);
        Assert.Contains(Sta.Descendants(w), d => d is CanvasHost);

        ws.SidebarTab = 1;
        Sta.Layout(root, 1280, 820);
        ws.CurrentMode = Workspace.Mode.Library;
        Sta.Pump();
        Sta.Layout(root, 1280, 820);
        Assert.DoesNotContain(Sta.Descendants(w), d => d is CanvasHost);
        ws.CurrentMode = Workspace.Mode.Editor;
        Sta.Layout(root, 1280, 820);
        Assert.Contains(Sta.Descendants(w), d => d is CanvasHost);
    });
}
