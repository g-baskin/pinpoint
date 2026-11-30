using System.Text.Json;
using Pinpoint.Core;

namespace Pinpoint.Core.Tests;

public class SensitiveTests
{
    [Fact]
    public void FindsCommonSecretsAndPII()
    {
        // Split so GitHub push protection does not flag this fake key.
        var fakeAwsKey = "AKIA" + "ABCDEFGHIJKLMNOP";
        var text = $"Contact jane.doe@example.com or +1 (555) 123-4567. Key {fakeAwsKey}, token [REDACTED] card 4242 4242 4242 4242 ip 192.168.1.20";
        var kinds = SensitiveDetector.FindMatches(text).Select(m => m.Kind).ToHashSet();
        Assert.Equal(new HashSet<SensitiveKind> { SensitiveKind.Email, SensitiveKind.Phone, SensitiveKind.ApiKey, SensitiveKind.CreditCard, SensitiveKind.IpAddress }, kinds);
    }

    [Fact]
    public void RejectsNonLuhnNumbers() =>
        Assert.All(SensitiveDetector.FindMatches("order 1234 5678 9012 3456"), m => Assert.NotEqual(SensitiveKind.CreditCard, m.Kind));

    [Fact]
    public void PlainTextHasNoMatches() => Assert.Empty(SensitiveDetector.FindMatches("Click Save to keep your changes"));
}

public class AccountIdTests
{
    private static List<SensitiveKind> Kinds(string s, params string[] custom) => SensitiveDetector.FindMatches(s, custom).Select(m => m.Kind).ToList();

    [Fact]
    public void MetaAdAccount()
    {
        var m = SensitiveDetector.FindMatches("act_637806241957561. It last synced successfully at 18:00 today. The app uses this");
        Assert.Equal([SensitiveKind.AccountID], m.Select(x => x.Kind));
        Assert.Equal("act_637806241957561", m[0].Value);
    }

    [Fact]
    public void OtherPlatformIds()
    {
        Assert.Equal([SensitiveKind.AccountID], Kinds("Pixel ID 1234567890123456 is live"));
        Assert.Equal([SensitiveKind.ApiKey], Kinds("token EAAGm0PX4ZCpsBAKZB2zxyzLongTokenValue123"));
        Assert.Equal([SensitiveKind.AccountID], Kinds("Stripe acct_1NAbcDEfGhIjKlMn"));
        Assert.Equal([SensitiveKind.AccountID, SensitiveKind.AccountID], Kinds("GA: G-ABC123XYZ9 and GTM-5XK2P7"));
        Assert.Contains(SensitiveKind.AccountID, Kinds("Customer ID: 123-456-7890"));
    }

    [Fact]
    public void ShortNumbersAndCardsStillCorrect()
    {
        Assert.Empty(Kinds("Order 12345 shipped at 18:00"));
        Assert.Equal([SensitiveKind.CreditCard], Kinds("card 4242424242424242"));
    }

    [Fact]
    public void CustomTermsAreCaseAndAccentInsensitive()
    {
        var m = SensitiveDetector.FindMatches("Meta Ads connection \"Storewren\" for StoreWren and Störewren", ["storewren"]);
        Assert.Equal(3, m.Count(x => x.Kind == SensitiveKind.Custom));
    }
}

public class JsonTests
{
    [Fact]
    public void RoundTripAndAccessors()
    {
        var v = JsonValue.Obj(("a", 1), ("b", JsonValue.Arr("x", true)), ("c", JsonValue.Null));
        var back = JsonValue.Parse(v.ToBytes());
        Assert.Equal(v, back);
        Assert.Equal(1, back["a"]?.DoubleValue);
        Assert.Equal("x", back["b"]?[0]?.StringValue);
    }

    [Fact]
    public void SortedCompactOutputWithoutSlashEscaping() =>
        Assert.Equal("""{"a":"x/y","b":1.5,"c":2}""", JsonValue.Obj(("c", 2), ("a", "x/y"), ("b", 1.5)).ToJsonString());

    [Fact]
    public void ExtractJsonFromProse()
    {
        var j = JsonValue.ExtractObject("Sure! ```json\n{\"name\": \"Login {page}\", \"tags\": [\"auth\"]}\n``` done");
        Assert.Equal("Login {page}", j?["name"]?.StringValue);
    }
}

public class AnnotationTests
{
    [Fact]
    public void HitTesting()
    {
        var a = new Annotation(AnnotationKind.Arrow, PointD.Zero, new PointD(100, 100), lineWidth: 4);
        Assert.True(a.HitTest(new PointD(50, 52), 4));
        Assert.False(a.HitTest(new PointD(90, 10), 4));
    }

    [Fact]
    public void ColorParsing()
    {
        Assert.Equal(Rgba.Red, Rgba.Parse("Red"));
        Assert.Equal(new Rgba(1, 0, 0), Rgba.Parse("#ff0000"));
        Assert.Null(Rgba.Parse("nope"));
    }

    [Fact]
    public void DecodesMetaWrittenByTheMacApp()
    {
        // Captures saved before notes existed still load, in the macOS app's format.
        var old = """{"id":"6F9619FF-8B86-D011-B42D-00C04FC964FF","kind":"arrow","start":[1,2],"end":[3,4],"color":{"r":1,"g":0,"b":0,"a":1},"lineWidth":4,"fontSize":28}""";
        var a = JsonSerializer.Deserialize<Annotation>(old, StoreJson.Options)!;
        Assert.Null(a.Note);
        Assert.Equal(new PointD(3, 4), a.End);
        Assert.Equal(AnnotationKind.Arrow, a.Kind);
    }

    [Fact]
    public void WritesTheMacAppFormat()
    {
        var a = new Annotation(AnnotationKind.Rectangle, new PointD(1, 2), new PointD(3, 4));
        var meta = new CaptureMeta("x", 10, 10) { Annotations = [a], Crop = new RectD(0, 0, 5, 6) };
        var json = JsonSerializer.Serialize(meta, StoreJson.Options);
        Assert.Contains("\"start\": [\n", json.Replace("\r\n", "\n"));
        Assert.Contains(a.Id.ToString("D").ToUpperInvariant(), json);
        Assert.DoesNotContain("\"note\"", json);
        Assert.Contains("\"kind\": \"rectangle\"", json);
        var back = JsonSerializer.Deserialize<CaptureMeta>(json, StoreJson.Options)!;
        Assert.Equal(new RectD(0, 0, 5, 6), back.Crop);
        Assert.Equal(a, back.Annotations[0]);
    }
}

public class ImageTests
{
    [Fact]
    public void PngRoundTripKeepsPixels()
    {
        var img = TestImages.White(37, 23);
        img.FillRect(new RectD(3, 4, 10, 5), 10, 200, 30, 128);
        var back = new PngCodec().Decode(new PngCodec().EncodePng(img))!;
        Assert.Equal(img.Width, back.Width);
        Assert.Equal(img.Rgba, back.Rgba);
    }

    [Fact]
    public void CropAndDownscale()
    {
        var img = TestImages.White(2000, 1000);
        Assert.Equal((200, 100), (img.Crop(new RectD(-5, 0, 205, 100))!.Width, img.Crop(new RectD(0, 0, 200, 100))!.Height));
        var (small, s) = img.Downscaled(1000);
        Assert.Equal(1000, small.Width);
        Assert.Equal(500, small.Height);
        Assert.Equal(0.5, s);
        Assert.Null(img.Crop(new RectD(3000, 0, 10, 10)));
    }

    [Fact]
    public void PixelateAveragesBlocks()
    {
        var img = TestImages.White(40, 40);
        img.FillRect(new RectD(0, 0, 5, 10), 0, 0, 0);
        var p = img.Pixelated();
        Assert.Equal(p.GetPixel(0, 0), p.GetPixel(9, 9));
        Assert.Equal(127, p.GetPixel(0, 0).R);
    }
}

public class AnalyzerTests
{
    private static RecognizedLine Line(string text, double x, double y, double charW = 14, double h = 28)
    {
        var words = new List<OcrWord>();
        int at = 0;
        foreach (var w in text.Split(' '))
        {
            words.Add(new OcrWord(w, new RectD(x + at * charW, y, w.Length * charW, h)));
            at += w.Length + 1;
        }
        return new RecognizedLine(text, new RectD(x, y, text.Length * charW, h), words);
    }

    [Fact]
    public void EmailBoxCoversTheAddressNotTheLabel()
    {
        var vision = new FakeVision(_ => [Line("Email: test.user@example.com", 60, 220), Line("Save Changes", 60, 60)]);
        var a = Analyzer.Analyze(vision, TestImages.White(1000, 400), faces: false);
        Assert.Equal("Save Changes", a.Lines[0].Text);   // reading order
        var email = Assert.Single(a.Sensitive, s => s.Kind == SensitiveKind.Email);
        Assert.True(email.Rect.MinX > 100, $"box {email.Rect} should skip 'Email:'");
    }

    [Fact]
    public void TallImageIsReadInStripsWithoutDuplicates()
    {
        // 600 wide: 1200 px strips overlapping by 200; text is placed in absolute coordinates and reported per strip.
        var absolute = new[] { Line("First line here", 40, 80), Line("Overlap line", 40, 1090), Line("Mail bottom@example.com", 40, 4850) };
        int stripTop = 0;
        var vision = new FakeVision(img =>
        {
            var hits = absolute.Where(l => l.Rect.MinY >= stripTop && l.Rect.MaxY <= stripTop + img.Height)
                .Select(l => l with { Rect = l.Rect.Offset(0, -stripTop), Words = l.Words.Select(w => w with { Rect = w.Rect.Offset(0, -stripTop) }).ToList() })
                .ToList();
            stripTop += 1000;
            return hits;
        });
        var a = Analyzer.Analyze(vision, TestImages.White(600, 5000), faces: false);
        Assert.Single(Analyzer.Find("overlap line", a.Lines));
        Assert.True(Analyzer.Find("first line", a.Lines)[0].Rect.MinY < 200);
        var email = Assert.Single(a.Sensitive, s => s.Kind == SensitiveKind.Email);
        Assert.True(email.Rect.MinY > 4800);
    }

    [Fact]
    public void FacesArePaddedAndRedactionsClamped()
    {
        var vision = new FakeVision(_ => [], [new RectD(0, 0, 100, 100)]);
        var a = Analyzer.Analyze(vision, TestImages.White(400, 300));
        var face = Assert.Single(a.Sensitive);
        Assert.Equal(new RectD(-15, -20, 130, 140), face.Rect);
        var r = Analyzer.Redactions(a.Sensitive, AnnotationKind.Redact, new SizeD(400, 300));
        Assert.Equal(0, r[0].Rect.MinX);
        Assert.Equal(AnnotationKind.Redact, r[0].Kind);
    }

    [Fact]
    public void SuggestedNameSkipsSensitiveLines()
    {
        var lines = new[] { new OcrLine("me@example.com", default), new OcrLine("Billing settings", default) };
        Assert.Equal("Billing settings", Analyzer.SuggestedName(lines, null));
        Assert.Equal("Notepad capture", Analyzer.SuggestedName([], "Notepad"));
    }
}

public class LibraryTests
{
    [Fact]
    public void CreateSaveLoadSearch()
    {
        using var dir = new TempDir();
        var store = new LibraryStore(dir.Path);
        var m = store.Create(TestImages.White(), "First", "Edge");
        m.Tags = ["billing"]; m.OcrText = "Invoice total 42";
        m.Annotations = [new Annotation(AnnotationKind.Step, new PointD(20, 20), new PointD(20, 20), text: "1")];
        store.Save(m, TestImages.White());
        store.Create(TestImages.White(), "Second");
        var all = store.LoadAll();
        Assert.Equal(2, all.Count);
        Assert.Single(store.Meta(m.Id)!.Annotations);
        Assert.Equal(["First"], LibraryStore.Search(all, "invoice edge").Select(x => x.Name));
        Assert.Single(LibraryStore.Search(all, "#billing"));
        Assert.NotNull(store.BestImage(m.Id));
        Assert.Equal(store.RenderedPath(m.Id), store.BestPath(m.Id));
        var plain = all.First(x => x.Name == "Second");
        Assert.Equal(store.OriginalPath(plain.Id), store.BestPath(plain.Id));
        Assert.True(File.Exists(store.ThumbPath(m.Id)));
        Assert.Equal(LibraryStore.FolderName(m.Id), Path.GetFileName(store.Folder(m.Id)));
    }

    [Fact]
    public void DeleteRemovesOnlyThatCapture()
    {
        using var dir = new TempDir();
        var store = new LibraryStore(dir.Path);
        var trashed = new List<string>();
        store.Trash = p => { trashed.Add(p); Directory.Delete(p, true); return null; };
        var keep = store.Create(TestImages.White(), "Keep");
        var gone = store.Create(TestImages.White(), "Gone");
        store.Delete(gone.Id);
        Assert.Equal([store.Folder(gone.Id)], trashed);
        Assert.Equal([keep.Id], store.LoadAll().Select(x => x.Id));
        Assert.NotNull(store.Original(keep.Id));
    }

    [Fact]
    public void DefaultTrashOffWindowsKeepsTheFolderRecoverable()
    {
        if (OperatingSystem.IsWindows()) return;
        using var dir = new TempDir();
        var store = new LibraryStore(dir.Path);
        var gone = store.Create(TestImages.White(), "Gone");
        var where = store.Delete(gone.Id);
        Assert.False(Directory.Exists(store.Folder(gone.Id)));
        Assert.True(Directory.Exists(where));
        Assert.Empty(store.LoadAll());
    }
}

public class HandoffTests
{
    [Fact]
    public void NumbersAndMarkdown()
    {
        var ocr = new[] { new OcrLine("Save", new RectD(600, 500, 60, 24)), new OcrLine("Error: token expired", new RectD(100, 100, 300, 30)) };
        var arrow = new Annotation(AnnotationKind.Arrow, new PointD(500, 400), new PointD(610, 505)) { Note = "This button does nothing when clicked" };
        var plain = new Annotation(AnnotationKind.Rectangle, new PointD(90, 90), new PointD(420, 140));
        var pin = new Annotation(AnnotationKind.Note, new PointD(120, 110), new PointD(120, 110)) { Note = "Started after the last deploy" };
        var anns = new[] { arrow, plain, pin };
        var nums = Notes.Numbers(anns);
        Assert.Equal(1, nums[arrow.Id]);
        Assert.Equal(2, nums[pin.Id]);
        Assert.False(nums.ContainsKey(plain.Id));
        var meta = new CaptureMeta("Login bug", 1000, 800, "Edge");
        var md = Handoff.Markdown(meta, anns, @"C:\x.png", ocr);
        Assert.Contains(@"Image: C:\x.png", md);
        Assert.Contains("1. Arrow pointing at “Save”", md);
        Assert.Contains("This button does nothing", md);
        Assert.Contains("2. Pin at “Error: token expired”", md);
        Assert.Contains("Other markup: Outlined area around “Error: token expired”", md);
    }
}

public class GuideTests
{
    [Fact]
    public void WritesGuideWithAllImages()
    {
        using var dir = new TempDir();
        var steps = new[] { new GuideStep(TestImages.White(), "Open", ""), new GuideStep(TestImages.White(), "Save", "") };
        var folder = GuideBuilder.Write("# T\n\n## Step 1: **Open**\n\n{{image 1}}\n", steps, "T: a/b", dir.Path);
        var md = File.ReadAllText(Path.Combine(folder, "guide.md"));
        Assert.Contains("images/step-1.png", md);
        Assert.Contains("images/step-2.png", md);
        var html = File.ReadAllText(Path.Combine(folder, "guide.html"));
        Assert.Contains("<h2>Step 1: <strong>Open</strong></h2>", html);
        Assert.Contains("""<img alt="Step 2" src="images/step-2.png">""", html);
        Assert.StartsWith("T- a-b ", Path.GetFileName(folder));
    }

    [Fact]
    public void FallbackHasOneSectionPerStep() =>
        Assert.Equal("# T\n\n## Step 1: Open\n\n{{image 1}}\n\n", GuideBuilder.FallbackMarkdown([new GuideStep(TestImages.White(), "Open", "")], "T"));
}

public class MarkdownSafetyTests
{
    [Fact]
    public void EscapesHtmlAndQuotes()
    {
        var html = Markdown.ToHtml("""<script>alert(1)</script> ![x" onerror="alert(1)](a.png)""");
        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("\" onerror=\"", html);
        Assert.Contains("&lt;script&gt;", html);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript:alert(1)")]
    [InlineData("data:text/html,hi")]
    [InlineData("vbscript:x")]
    public void BlocksUnsafeLinkSchemes(string bad) => Assert.DoesNotContain("<a ", Markdown.ToHtml($"[click]({bad})"));

    [Fact]
    public void KeepsSafeLinks()
    {
        Assert.Contains("""<a href="https://example.com/a">docs</a>""", Markdown.ToHtml("[docs](https://example.com/a)"));
        Assert.Contains("""<a href="mailto:a@b.co">""", Markdown.ToHtml("[mail](mailto:a@b.co)"));
        Assert.Contains("""<img alt="Step 1" src="images/step-1.png">""", Markdown.ToHtml("![Step 1](images/step-1.png)"));
    }

    [Fact]
    public void ListsAndParagraphs() =>
        Assert.Equal("<p>Intro <em>here</em></p>\n<ul>\n<li>a</li>\n</ul>\n<ol>\n<li>b</li>\n</ol>", Markdown.ToHtml("Intro *here*\n- a\n1. b"));
}

public class StorageTests
{
    [Fact]
    public void KeyValueStorePersists()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "s.json");
        var s = new KeyValueStore(path);
        s.Set("a", "x");
        s.Set("b", JsonValue.Arr("1", "2"));
        var again = new KeyValueStore(path);
        Assert.Equal("x", again.GetString("a"));
        Assert.Equal(2, again.Get("b")?.ArrayValue?.Count);
        again.Set("a", null);
        Assert.Null(new KeyValueStore(path).Get("a"));
    }

    [Fact]
    public void MemorySecretStoreDeletesOnEmpty()
    {
        var s = new MemorySecretStore();
        Assert.True(s.Set("v", "k"));
        Assert.Equal("v", s.Get("k"));
        s.Set("", "k");
        Assert.Equal("", s.Get("k"));
    }

    [Fact]
    public void DpapiRoundTripOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var dir = new TempDir();
        var s = new DpapiSecretStore(dir.Path);
        Assert.True(s.Set("secret-value", "chatgpt.credentials"));
        Assert.Equal("secret-value", s.Get("chatgpt.credentials"));
        Assert.DoesNotContain("secret-value", File.ReadAllText(Directory.GetFiles(dir.Path).Single()));
    }

    [Fact]
    public void LogSubsystemIsTheAppId() => Assert.Equal("app.pinpoint.Pinpoint", PinpointLog.Subsystem);
}

public class NoteAnswerTests
{
    [Theory]
    [InlineData("No.")]
    [InlineData("never mind")]
    [InlineData(" Skip ")]
    public void RefusalsSkip(string s) => Assert.True(NoteAnswer.Interpret(s).Skip);

    [Fact]
    public void LeadingYesIsDropped() => Assert.Equal((false, "The button is broken"), NoteAnswer.Interpret("Yes, the button is broken"));

    [Fact]
    public void OtherTextIsKept() => Assert.Equal((false, "Not now, later"), NoteAnswer.Interpret("Not now, later"));
}
