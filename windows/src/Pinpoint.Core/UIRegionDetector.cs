namespace Pinpoint.Core;

/// <summary>
/// Finds UI structure (toolbars, sidebars, panels, dialogs) inside a window screenshot, with no permissions needed.
/// Recursive XY-cut: a row (or column) where almost every pixel differs sharply from its neighbour is a separator
/// line or a background change between two areas; cutting there splits the window into panels, then repeat inside.
/// </summary>
public static class UIRegionDetector
{
    public sealed record Node(RectD Rect, IReadOnlyList<Node> Children)
    {
        public Node(RectD rect) : this(rect, []) { }

        /// <summary>Regions containing <paramref name="p"/>, from this node down to the smallest.</summary>
        public List<RectD> PathTo(PointD p)
        {
            if (!Rect.Contains(p)) return [];
            foreach (var c in Children)
            {
                var sub = c.PathTo(p);
                if (sub.Count > 0) { sub.Insert(0, Rect); return sub; }
            }
            return [Rect];
        }

        public int Count => 1 + Children.Sum(c => c.Count);
    }

    public sealed record Options
    {
        public int MaxWorkingDimension { get; init; } = 1100;   // analyse a downscaled copy for speed
        public int EdgeThreshold { get; init; } = 14;           // 0-255 luminance step that counts as an edge
        public double Coverage { get; init; } = 0.88;           // fraction of the span that must be edge to count as a cut
        public int MinRegion { get; init; } = 24;               // working-pixel minimum panel size
        public int MaxDepth { get; init; } = 5;
    }

    public static Node Detect(PixelImage image, RectD rect, Options? options = null)
    {
        var opt = options ?? new Options();
        var r = rect.Integral.Intersect(new RectD(0, 0, image.Width, image.Height));
        if (r.IsNull || r.Width < 8 || r.Height < 8 || image.Crop(r) is not { } crop) return new Node(rect);
        double s = Math.Min(1, opt.MaxWorkingDimension / Math.Max(r.Width, r.Height));
        int w = Math.Max(1, (int)(r.Width * s)), h = Math.Max(1, (int)(r.Height * s));
        var g = new Grid(w, h, (w == crop.Width && h == crop.Height ? crop : crop.Resized(w, h)).Luma());
        var root = Split(new IRect(0, 0, w, h), g, 0, opt, horizontalFirst: true);
        return Map(root, s, r.Origin);
    }

    internal readonly record struct IRect(int X, int Y, int W, int H);
    private sealed record WNode(IRect R, List<WNode> Kids);

    private sealed class Grid(int w, int h, byte[] px)
    {
        public int W { get; } = w;
        public int H { get; } = h;
        public int At(int x, int y) => px[y * W + x];
    }

    private static Node Map(WNode n, double s, PointD o) =>
        new(new RectD(o.X + n.R.X / s, o.Y + n.R.Y / s, n.R.W / s, n.R.H / s).Integral, n.Kids.Select(k => Map(k, s, o)).ToList());

    /// <summary>Indices along the axis where a full-span edge occurs (grouped runs collapse to one cut).</summary>
    private static List<int> Cuts(IRect r, Grid g, bool horizontal, Options opt)
    {
        int span = horizontal ? r.W : r.H, length = horizontal ? r.H : r.W;
        if (span < opt.MinRegion || length < opt.MinRegion * 2) return [];
        int need = (int)(span * opt.Coverage), allowedMisses = span - need;
        var marks = new List<int>();
        for (int i = 1; i < length; i++)
        {
            int hits = 0, misses = 0;
            for (int j = 0; j < span; j++)
            {
                int d = horizontal
                    ? Math.Abs(g.At(r.X + j, r.Y + i) - g.At(r.X + j, r.Y + i - 1))
                    : Math.Abs(g.At(r.X + i, r.Y + j) - g.At(r.X + i - 1, r.Y + j));
                if (d >= opt.EdgeThreshold) hits++;
                else if (++misses > allowedMisses) break;
            }
            if (hits >= need) marks.Add(i);
        }
        // Collapse runs (a 1-3 px line produces 2 edges close together).
        var o = new List<int>();
        foreach (var m in marks) { if (o.Count > 0 && m - o[^1] <= 4) continue; o.Add(m); }
        return o;
    }

    private static WNode Split(IRect r, Grid g, int depth, Options opt, bool horizontalFirst)
    {
        if (depth >= opt.MaxDepth) return new WNode(r, []);
        foreach (var horizontal in horizontalFirst ? new[] { true, false } : [false, true])
        {
            var cs = Cuts(r, g, horizontal, opt);
            if (cs.Count == 0) continue;
            int length = horizontal ? r.H : r.W;
            var bounds = new List<int> { 0 };
            foreach (var v in cs.Append(length)) if (bounds[^1] != v) bounds.Add(v);
            var kids = new List<WNode>();
            for (int k = 0; k < bounds.Count - 1; k++)
            {
                int a = bounds[k], b = bounds[k + 1];
                if (k > 0) a++;   // skip the separator line itself
                if (b - a < opt.MinRegion) continue;
                var child = horizontal ? new IRect(r.X, r.Y + a, r.W, b - a) : new IRect(r.X + a, r.Y, b - a, r.H);
                kids.Add(Split(child, g, depth + 1, opt, !horizontal));
            }
            if (kids.Count >= 2) return new WNode(r, kids);
            if (kids.Count == 1) return new WNode(r, kids[0].Kids);   // only a thin strip was cut: don't add a duplicate level
        }
        // No full-span cuts: look for self-contained boxes (dialogs, cards, popovers, text blocks) on a plain background.
        var boxes = ComponentBoxes(r, g, opt);
        return boxes.Count > 0 ? new WNode(r, boxes.Select(b => Split(b, g, depth + 1, opt, true)).ToList()) : new WNode(r, []);
    }

    /// <summary>Connected blobs that differ from the region's dominant background colour.</summary>
    private static List<IRect> ComponentBoxes(IRect r, Grid g, Options opt)
    {
        if (r.W < opt.MinRegion * 2 || r.H < opt.MinRegion * 2) return [];
        var hist = new int[256];
        int stride = Math.Max(1, r.W * r.H / 40_000), idx = 0;
        for (int y = r.Y; y < r.Y + r.H; y++)
            for (int x = r.X; x < r.X + r.W; x++) { if (idx % stride == 0) hist[g.At(x, y)]++; idx++; }
        int bg = 0;
        for (int i = 1; i < 256; i++) if (hist[i] > hist[bg]) bg = i;
        // Coarse cells (4 px) so nearby glyphs merge; then one cell of dilation to bridge small gaps.
        const int cell = 4;
        int cw = (r.W + cell - 1) / cell, ch = (r.H + cell - 1) / cell;
        var on = new bool[cw * ch];
        for (int cy = 0; cy < ch; cy++)
            for (int cx = 0; cx < cw; cx++)
            {
                int y0 = r.Y + cy * cell, x0 = r.X + cx * cell;
                bool hit = false;
                for (int y = y0; y < Math.Min(y0 + cell, r.Y + r.H) && !hit; y++)
                    for (int x = x0; x < Math.Min(x0 + cell, r.X + r.W); x++)
                        if (Math.Abs(g.At(x, y) - bg) >= opt.EdgeThreshold) { hit = true; break; }
                on[cy * cw + cx] = hit;
            }
        var dil = (bool[])on.Clone();
        for (int cy = 0; cy < ch; cy++)
            for (int cx = 0; cx < cw; cx++)
            {
                if (!on[cy * cw + cx]) continue;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = cx + dx, ny = cy + dy;
                        if (nx >= 0 && ny >= 0 && nx < cw && ny < ch) dil[ny * cw + nx] = true;
                    }
            }
        var seen = new bool[cw * ch];
        var boxes = new List<IRect>();
        int regionArea = r.W * r.H;
        var stack = new Stack<int>();
        for (int start = 0; start < cw * ch; start++)
        {
            if (!dil[start] || seen[start]) continue;
            stack.Push(start); seen[start] = true;
            int minX = int.MaxValue, minY = int.MaxValue, maxX = 0, maxY = 0;
            while (stack.Count > 0)
            {
                int i = stack.Pop(), cx = i % cw, cy = i / cw;
                minX = Math.Min(minX, cx); maxX = Math.Max(maxX, cx); minY = Math.Min(minY, cy); maxY = Math.Max(maxY, cy);
                foreach (var (nx, ny) in new[] { (cx + 1, cy), (cx - 1, cy), (cx, cy + 1), (cx, cy - 1) })
                {
                    if (nx < 0 || ny < 0 || nx >= cw || ny >= ch) continue;
                    int j = ny * cw + nx;
                    if (dil[j] && !seen[j]) { seen[j] = true; stack.Push(j); }
                }
            }
            // Undo the dilation margin and convert to pixels.
            int px0 = r.X + Math.Min(r.W - 1, (minX + 1) * cell - (minX == 0 ? cell : 0));
            int py0 = r.Y + Math.Min(r.H - 1, (minY + 1) * cell - (minY == 0 ? cell : 0));
            int px1 = r.X + Math.Min(r.W, maxX * cell + (maxX == cw - 1 ? cell : 0));
            int py1 = r.Y + Math.Min(r.H, maxY * cell + (maxY == ch - 1 ? cell : 0));
            var b = new IRect(px0, py0, Math.Max(0, px1 - px0), Math.Max(0, py1 - py0));
            if (b.W >= opt.MinRegion && b.H >= opt.MinRegion && b.W * b.H < regionArea * 85 / 100) boxes.Add(b);
        }
        return boxes.OrderByDescending(b => b.W * b.H).Take(40).ToList();
    }
}
