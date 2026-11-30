namespace Pinpoint.Core;

/// <summary>
/// Joins frames of one screen region, captured while its content scrolls, into one tall image.
/// Rows that stay put between frames (sticky headers and footers) appear once. Use one instance from one task at a time.
/// </summary>
public sealed class ScrollStitcher
{
    public enum StepKind
    {
        Started,     // first frame
        Unchanged,   // the content didn't move
        Added,       // it moved; Rows new rows joined the result (0 when scrolling back, or above the first frame)
        LostTrack,   // no overlap with the last good frame, usually from scrolling too far between frames
        Full,        // size limit reached; later frames are ignored
    }

    public readonly record struct Step(StepKind Kind, int Rows = 0)
    {
        public static readonly Step Started = new(StepKind.Started);
        public static readonly Step Unchanged = new(StepKind.Unchanged);
        public static readonly Step LostTrack = new(StepKind.LostTrack);
        public static readonly Step Full = new(StepKind.Full);
        public static Step Added(int rows) => new(StepKind.Added, rows);
    }

    public sealed record Options(int ScrollbarMargin = 0, int MaxPixels = 50_000_000);

    private sealed record Frame(byte[] Rgba, byte[] Luma, int W, int H);
    private readonly record struct Row(ulong Hash, bool Informative);

    private readonly Options _options;
    private Frame? _last;
    private int _lastPos;      // result row where the last good frame's top row sits
    private int _lastBottom;   // rows at the bottom of the last frame that stayed put (sticky footer)
    private byte[] _canvas = [];
    private int _canvasLength;
    private bool _isFull;
    private const double MinScore = 0.8;

    public ScrollStitcher(Options? options = null) { _options = options ?? new Options(); }

    private int CanvasRows(int w) => _canvasLength / (w * 4);

    /// <summary>Height of the image MakeImage() would return now.</summary>
    public int Height => _last is null ? 0 : _canvasLength == 0 ? _last.H : CanvasRows(_last.W) + _lastBottom;

    public Step Add(PixelImage image)
    {
        var cur = new Frame(image.Rgba, image.Luma(), image.Width, image.Height);
        if (_last is not { } prev) { _last = cur; return Step.Started; }
        if (cur.W != prev.W || cur.H != prev.H) return Step.LostTrack;
        if (_isFull) return Step.Full;
        int w = cur.W, h = cur.H;

        // Only the columns that changed are matched, so a static area beside the scrolling part can't hide the match.
        int limit = Math.Max(1, w - Math.Min(Math.Max(0, _options.ScrollbarMargin), w / 4));   // narrow regions keep most columns
        int x0 = limit, x1 = 0;
        for (int y = 0; y < h; y++)
        {
            int row = y * w, x = 0;
            while (x < limit && prev.Luma[row + x] == cur.Luma[row + x]) x++;
            if (x == limit) continue;
            x0 = Math.Min(x0, x);
            int r = limit - 1;
            while (r > x && r >= x1 && prev.Luma[row + r] == cur.Luma[row + r]) r--;
            x1 = Math.Max(x1, r + 1);
        }
        if (x1 <= x0) { _last = cur; return Step.Unchanged; }

        var hp = Rows(prev, x0, x1);
        var hc = Rows(cur, x0, x1);
        int t = 0;
        while (t < h && hp[t] == hc[t]) t++;
        if (t >= h) { _last = cur; return Step.Unchanged; }
        int b = 0;
        while (b < h - t && hp[h - 1 - b] == hc[h - 1 - b]) b++;
        int lo = t, hi = h - b, m = hi - lo;
        int minOverlap = Math.Max(4, m / 6);
        if (m <= minOverlap) { _last = cur; return Step.Unchanged; }

        // Shift d means the current frame's row r shows what the last frame had at row r + d.
        int bestD = 0;
        double bestScore = -1;
        for (int d = -(m - minOverlap); d <= m - minOverlap; d++)
        {
            int r0 = Math.Max(lo, lo - d), r1 = Math.Min(hi, hi - d);
            int info = 0, hit = 0;
            for (int r = r0; r < r1; r++)
            {
                if (!hc[r].Informative) continue;
                info++;
                if (hc[r].Hash == hp[r + d].Hash) hit++;
            }
            if (info < Math.Max(3, (r1 - r0) / 20)) continue;
            double score = (double)hit / info;
            if (score > bestScore + 1e-9 || (Math.Abs(score - bestScore) <= 1e-9 && Math.Abs(d) < Math.Abs(bestD))) { bestD = d; bestScore = score; }
        }
        if (bestScore < MinScore) return Step.LostTrack;
        if (bestD == 0) { _last = cur; return Step.Unchanged; }

        int pos = _lastPos + bestD;
        int added = Commit(prev, _lastPos, hi) + Commit(cur, pos, hi);
        _last = cur; _lastPos = pos; _lastBottom = b;
        return _isFull ? Step.Full : Step.Added(added);
    }

    /// <summary>The stitched image so far: everything scrolled past, then the last frame's sticky footer.</summary>
    public PixelImage? MakeImage()
    {
        if (_last is not { } f) return null;
        if (_canvasLength == 0) return new PixelImage(f.W, f.H, (byte[])f.Rgba.Clone());
        int footer = _lastBottom * f.W * 4;
        var bytes = new byte[_canvasLength + footer];
        Buffer.BlockCopy(_canvas, 0, bytes, 0, _canvasLength);
        Buffer.BlockCopy(f.Rgba, (f.H - _lastBottom) * f.W * 4, bytes, _canvasLength, footer);
        return new PixelImage(f.W, CanvasRows(f.W) + _lastBottom, bytes);
    }

    /// <summary>Appends the rows of <paramref name="f"/> (placed at result row <paramref name="p"/>) below what's already kept, up to frame row <paramref name="end"/>.</summary>
    private int Commit(Frame f, int p, int end)
    {
        int have = CanvasRows(f.W);
        int start = Math.Max(0, have - p);
        if (start >= end || p + start != have) return 0;
        int rows = end - start;
        int maxRows = Math.Max(f.H, _options.MaxPixels / f.W);
        if (have + rows > maxRows) { rows = Math.Max(0, maxRows - have); _isFull = true; }
        int bytes = rows * f.W * 4;
        if (_canvasLength + bytes > _canvas.Length)
            Array.Resize(ref _canvas, (int)Math.Min(Array.MaxLength, Math.Max(_canvasLength + bytes, (long)_canvas.Length * 2)));
        Buffer.BlockCopy(f.Rgba, start * f.W * 4, _canvas, _canvasLength, bytes);
        _canvasLength += bytes;
        return rows;
    }

    private static Row[] Rows(Frame f, int x0, int x1)
    {
        var rows = new Row[f.H];
        for (int y = 0; y < f.H; y++)
        {
            ulong hash = 0xcbf29ce484222325UL;
            byte lo = 255, hi = 0;
            int baseIdx = y * f.W;
            for (int x = x0; x < x1; x++)
            {
                byte v = f.Luma[baseIdx + x];
                hash = unchecked((hash ^ (ulong)(v >> 2)) * 0x00000100000001b3UL);
                if (v < lo) lo = v;
                if (v > hi) hi = v;
            }
            rows[y] = new Row(hash, hi - lo > 24);
        }
        return rows;
    }
}
