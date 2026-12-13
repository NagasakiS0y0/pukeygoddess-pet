namespace FxePet.Geometry;

/// <summary>
/// Builds closed rectilinear boundary loops for the empty desktop space across one or multiple monitors:
///     Empty = Union(MonitorWorkAreas) \ Union(SnappedWindows)
/// Supports negative coordinates, L-shaped/stepped multi-monitor layouts, seam dissolution between
/// adjacent monitors, narrow-gap corridor closing, and exact outer-union fallback when maximized.
/// </summary>
public static class ContourBuilder
{
    private readonly record struct GridEdge(int X1, int Y1, int X2, int Y2, EdgeKind Kind, IntPtr OwnerHwnd);
    private static readonly (int Dx, int Dy)[] CardinalDirs = { (1, 0), (-1, 0), (0, 1), (0, -1) };

    public static DesktopContourResult Build(
        PixelRect workArea,
        IReadOnlyList<TrackedWindow> windows,
        double gapThresholdPx)
    {
        return BuildMultiMonitor(new[] { workArea }, windows, gapThresholdPx);
    }

    public static DesktopContourResult BuildMultiMonitor(
        IReadOnlyList<PixelRect> workAreas,
        IReadOnlyList<TrackedWindow> windows,
        double gapThresholdPx)
    {
        if (workAreas.Count == 0)
        {
            return new DesktopContourResult();
        }

        int gap = Math.Max(16, (int)Math.Ceiling(gapThresholdPx));

        // Compute overall virtual bounding box
        int vLeft = int.MaxValue, vTop = int.MaxValue, vRight = int.MinValue, vBottom = int.MinValue;
        foreach (var wa in workAreas)
        {
            if (wa.Left < vLeft) vLeft = wa.Left;
            if (wa.Top < vTop) vTop = wa.Top;
            if (wa.Right > vRight) vRight = wa.Right;
            if (wa.Bottom > vBottom) vBottom = wa.Bottom;
        }
        var virtualBounds = new PixelRect(vLeft, vTop, vRight, vBottom);

        // Precompute which edges of each monitor touch another monitor (internal seams should NOT snap windows!)
        var outerSnapMask = new (bool SnapL, bool SnapT, bool SnapR, bool SnapB)[workAreas.Count];
        for (int i = 0; i < workAreas.Count; i++)
        {
            var a = workAreas[i];
            bool hasL = false, hasT = false, hasR = false, hasB = false;
            for (int j = 0; j < workAreas.Count; j++)
            {
                if (i == j) continue;
                var b = workAreas[j];
                bool vOverlap = b.Bottom > a.Top && b.Top < a.Bottom;
                bool hOverlap = b.Right > a.Left && b.Left < a.Right;
                if (vOverlap && Math.Abs(b.Right - a.Left) <= gap) hasL = true;
                if (vOverlap && Math.Abs(b.Left - a.Right) <= gap) hasR = true;
                if (hOverlap && Math.Abs(b.Bottom - a.Top) <= gap) hasT = true;
                if (hOverlap && Math.Abs(b.Top - a.Bottom) <= gap) hasB = true;
            }
            outerSnapMask[i] = (!hasL, !hasT, !hasR, !hasB);
        }

        // 1. Clamp & snap windows per overlapping monitor (only snapping to outer monitor borders)
        var snappedWindows = new List<(IntPtr Hwnd, PixelRect Rect, int ZOrder)>(windows.Count);
        foreach (var w in windows)
        {
            for (int i = 0; i < workAreas.Count; i++)
            {
                var wa = workAreas[i];
                var inter = w.Rect.Intersect(wa);
                if (inter.IsEmpty) continue;

                var (snapL, snapT, snapR, snapB) = outerSnapMask[i];
                int l = (snapL && (inter.Left - wa.Left) < gap) ? wa.Left : inter.Left;
                int t = (snapT && (inter.Top - wa.Top) < gap) ? wa.Top : inter.Top;
                int r = (snapR && (wa.Right - inter.Right) < gap) ? wa.Right : inter.Right;
                int b = (snapB && (wa.Bottom - inter.Bottom) < gap) ? wa.Bottom : inter.Bottom;

                snappedWindows.Add((w.Hwnd, new PixelRect(l, t, r, b), w.ZOrder));
            }
        }

        // 2. Coordinate compression across all monitor work areas & snapped window pieces
        var xSet = new SortedSet<int>();
        var ySet = new SortedSet<int>();

        foreach (var wa in workAreas)
        {
            xSet.Add(wa.Left);
            xSet.Add(wa.Right);
            ySet.Add(wa.Top);
            ySet.Add(wa.Bottom);
        }
        foreach (var (_, rect, _) in snappedWindows)
        {
            xSet.Add(rect.Left);
            xSet.Add(rect.Right);
            ySet.Add(rect.Top);
            ySet.Add(rect.Bottom);
        }

        int[] xs = xSet.ToArray();
        int[] ys = ySet.ToArray();
        int nx = xs.Length - 1;
        int ny = ys.Length - 1;

        if (nx <= 0 || ny <= 0)
        {
            return BuildSingleRectFallback(workAreas[0], workAreas, windows);
        }

        // Start with everything SOLID (dead space outside all monitors), then carve out each monitor's WorkArea!
        var inAnyScreen = new bool[nx, ny];
        var occupied = new bool[nx, ny];
        var owner = new IntPtr[nx, ny];

        for (int ix = 0; ix < nx; ix++)
            for (int iy = 0; iy < ny; iy++)
                occupied[ix, iy] = true;

        foreach (var wa in workAreas)
        {
            int ix0 = Array.BinarySearch(xs, wa.Left);
            int ix1 = Array.BinarySearch(xs, wa.Right);
            int iy0 = Array.BinarySearch(ys, wa.Top);
            int iy1 = Array.BinarySearch(ys, wa.Bottom);
            for (int ix = ix0; ix < ix1; ix++)
            {
                for (int iy = iy0; iy < iy1; iy++)
                {
                    inAnyScreen[ix, iy] = true;
                    occupied[ix, iy] = false;
                }
            }
        }

        // Stamp visible windows in Z-order (front-to-back)
        foreach (var (hwnd, rect, _) in snappedWindows)
        {
            int ix0 = Array.BinarySearch(xs, rect.Left);
            int ix1 = Array.BinarySearch(xs, rect.Right);
            int iy0 = Array.BinarySearch(ys, rect.Top);
            int iy1 = Array.BinarySearch(ys, rect.Bottom);

            for (int ix = ix0; ix < ix1; ix++)
            {
                for (int iy = iy0; iy < iy1; iy++)
                {
                    if (inAnyScreen[ix, iy] && !occupied[ix, iy])
                    {
                        occupied[ix, iy] = true;
                        owner[ix, iy] = hwnd;
                    }
                }
            }
        }

        // 3. Narrow-gap corridor closing (horizontal & vertical runs < gap sandwiched by solids/borders)
        for (int pass = 0; pass < 2; pass++)
        {
            bool changed = false;

            for (int iy = 0; iy < ny; iy++)
            {
                int ix = 0;
                while (ix < nx)
                {
                    if (occupied[ix, iy]) { ix++; continue; }
                    int start = ix;
                    while (ix < nx && !occupied[ix, iy]) ix++;
                    int end = ix;

                    int runWidth = xs[end] - xs[start];
                    if (runWidth < gap)
                    {
                        IntPtr fillOwner = start > 0 && owner[start - 1, iy] != IntPtr.Zero
                            ? owner[start - 1, iy]
                            : (end < nx ? owner[end, iy] : IntPtr.Zero);
                        for (int k = start; k < end; k++)
                        {
                            occupied[k, iy] = true;
                            owner[k, iy] = fillOwner;
                        }
                        changed = true;
                    }
                }
            }

            for (int ix = 0; ix < nx; ix++)
            {
                int iy = 0;
                while (iy < ny)
                {
                    if (occupied[ix, iy]) { iy++; continue; }
                    int start = iy;
                    while (iy < ny && !occupied[ix, iy]) iy++;
                    int end = iy;

                    int runHeight = ys[end] - ys[start];
                    if (runHeight < gap)
                    {
                        IntPtr fillOwner = start > 0 && owner[ix, start - 1] != IntPtr.Zero
                            ? owner[ix, start - 1]
                            : (end < ny ? owner[ix, end] : IntPtr.Zero);
                        for (int k = start; k < end; k++)
                        {
                            occupied[ix, k] = true;
                            owner[ix, k] = fillOwner;
                        }
                        changed = true;
                    }
                }
            }

            if (!changed) break;
        }

        // 4. Filter out tiny enclosed empty pockets
        RemoveTinyEmptyComponents(occupied, owner, xs, ys, nx, ny, gap);

        // 5. Check if any empty space remains
        bool hasEmpty = false;
        for (int ix = 0; ix < nx && !hasEmpty; ix++)
            for (int iy = 0; iy < ny; iy++)
                if (!occupied[ix, iy]) { hasEmpty = true; break; }

        if (!hasEmpty)
        {
            return BuildScreenUnionFallback(virtualBounds, workAreas, xs, ys, inAnyScreen, windows);
        }

        // 6. Emit directed unit boundary edges (Empty is always to the RIGHT of forward travel in screen coords)
        var rawEdges = EmitBoundaryEdges(occupied, owner, nx, ny);

        // 7. Trace closed loops with pinch-vertex disambiguation
        var loops = TraceLoops(rawEdges, xs, ys);
        if (loops.Count == 0)
        {
            return BuildScreenUnionFallback(virtualBounds, workAreas, xs, ys, inAnyScreen, windows);
        }

        return new DesktopContourResult
        {
            WorkArea = virtualBounds,
            WorkAreas = workAreas.ToList(),
            Loops = loops,
            Windows = windows.ToList(),
            IsMaximizedFallback = false
        };
    }

    private static List<GridEdge> EmitBoundaryEdges(bool[,] occupied, IntPtr[,] owner, int nx, int ny)
    {
        var rawEdges = new List<GridEdge>();

        for (int ix = 0; ix < nx; ix++)
        {
            for (int iy = 0; iy < ny; iy++)
            {
                if (occupied[ix, iy]) continue;

                // Top boundary -> Ceiling (Solid above, Empty below), forward = Right (+X)
                if (iy == 0 || occupied[ix, iy - 1])
                {
                    IntPtr segOwner = iy == 0 ? IntPtr.Zero : owner[ix, iy - 1];
                    rawEdges.Add(new GridEdge(ix, iy, ix + 1, iy, EdgeKind.Ceiling, segOwner));
                }

                // Bottom boundary -> Floor (Empty above, Solid below), forward = Left (-X)
                if (iy == ny - 1 || occupied[ix, iy + 1])
                {
                    IntPtr segOwner = iy == ny - 1 ? IntPtr.Zero : owner[ix, iy + 1];
                    rawEdges.Add(new GridEdge(ix + 1, iy + 1, ix, iy + 1, EdgeKind.Floor, segOwner));
                }

                // Left boundary -> RightWall (Solid left, Empty right), forward = Up (-Y)
                if (ix == 0 || occupied[ix - 1, iy])
                {
                    IntPtr segOwner = ix == 0 ? IntPtr.Zero : owner[ix - 1, iy];
                    rawEdges.Add(new GridEdge(ix, iy + 1, ix, iy, EdgeKind.RightWall, segOwner));
                }

                // Right boundary -> LeftWall (Empty left, Solid right), forward = Down (+Y)
                if (ix == nx - 1 || occupied[ix + 1, iy])
                {
                    IntPtr segOwner = ix == nx - 1 ? IntPtr.Zero : owner[ix + 1, iy];
                    rawEdges.Add(new GridEdge(ix + 1, iy, ix + 1, iy + 1, EdgeKind.LeftWall, segOwner));
                }
            }
        }

        return rawEdges;
    }

    private static DesktopContourResult BuildScreenUnionFallback(
        PixelRect virtualBounds,
        IReadOnlyList<PixelRect> workAreas,
        int[] xs,
        int[] ys,
        bool[,] inAnyScreen,
        IReadOnlyList<TrackedWindow> windows)
    {
        int nx = xs.Length - 1;
        int ny = ys.Length - 1;
        var solidOutside = new bool[nx, ny];
        var zeroOwner = new IntPtr[nx, ny];

        for (int ix = 0; ix < nx; ix++)
            for (int iy = 0; iy < ny; iy++)
                solidOutside[ix, iy] = !inAnyScreen[ix, iy];

        var rawEdges = EmitBoundaryEdges(solidOutside, zeroOwner, nx, ny);
        var loops = TraceLoops(rawEdges, xs, ys);
        if (loops.Count == 0)
        {
            return BuildSingleRectFallback(workAreas[0], workAreas, windows);
        }

        return new DesktopContourResult
        {
            WorkArea = virtualBounds,
            WorkAreas = workAreas.ToList(),
            Loops = loops,
            Windows = windows.ToList(),
            IsMaximizedFallback = true
        };
    }

    private static DesktopContourResult BuildSingleRectFallback(
        PixelRect workArea,
        IReadOnlyList<PixelRect> workAreas,
        IReadOnlyList<TrackedWindow> windows)
    {
        var segs = new List<BoundarySegment>
        {
            new(workArea.Left, workArea.Top, workArea.Right, workArea.Top, EdgeKind.Ceiling, IntPtr.Zero),
            new(workArea.Right, workArea.Top, workArea.Right, workArea.Bottom, EdgeKind.LeftWall, IntPtr.Zero),
            new(workArea.Right, workArea.Bottom, workArea.Left, workArea.Bottom, EdgeKind.Floor, IntPtr.Zero),
            new(workArea.Left, workArea.Bottom, workArea.Left, workArea.Top, EdgeKind.RightWall, IntPtr.Zero)
        };

        return new DesktopContourResult
        {
            WorkArea = workArea,
            WorkAreas = workAreas.ToList(),
            Loops = new List<BoundaryLoop> { new(segs) },
            Windows = windows.ToList(),
            IsMaximizedFallback = true
        };
    }

    private static void RemoveTinyEmptyComponents(
        bool[,] occupied,
        IntPtr[,] owner,
        int[] xs,
        int[] ys,
        int nx,
        int ny,
        int gap)
    {
        var visited = new bool[nx, ny];
        var queue = new Queue<(int X, int Y)>();
        var cells = new List<(int X, int Y)>();

        for (int sx = 0; sx < nx; sx++)
        {
            for (int sy = 0; sy < ny; sy++)
            {
                if (occupied[sx, sy] || visited[sx, sy]) continue;

                cells.Clear();
                visited[sx, sy] = true;
                queue.Enqueue((sx, sy));

                int minX = int.MaxValue, minY = int.MaxValue;
                int maxX = int.MinValue, maxY = int.MinValue;
                IntPtr borderOwner = IntPtr.Zero;

                while (queue.Count > 0)
                {
                    var (cx, cy) = queue.Dequeue();
                    cells.Add((cx, cy));
                    if (xs[cx] < minX) minX = xs[cx];
                    if (xs[cx + 1] > maxX) maxX = xs[cx + 1];
                    if (ys[cy] < minY) minY = ys[cy];
                    if (ys[cy + 1] > maxY) maxY = ys[cy + 1];

                    foreach (var (dx, dy) in CardinalDirs)
                    {
                        int tx = cx + dx, ty = cy + dy;
                        if (tx < 0 || tx >= nx || ty < 0 || ty >= ny) continue;
                        if (occupied[tx, ty])
                        {
                            if (borderOwner == IntPtr.Zero && owner[tx, ty] != IntPtr.Zero)
                                borderOwner = owner[tx, ty];
                            continue;
                        }
                        if (!visited[tx, ty])
                        {
                            visited[tx, ty] = true;
                            queue.Enqueue((tx, ty));
                        }
                    }
                }

                if ((maxX - minX) < gap || (maxY - minY) < gap)
                {
                    foreach (var (cx, cy) in cells)
                    {
                        occupied[cx, cy] = true;
                        owner[cx, cy] = borderOwner;
                    }
                }
            }
        }
    }

    private static List<BoundaryLoop> TraceLoops(List<GridEdge> rawEdges, int[] xs, int[] ys)
    {
        var outgoing = new Dictionary<(int X, int Y), List<int>>();
        for (int i = 0; i < rawEdges.Count; i++)
        {
            var e = rawEdges[i];
            var key = (e.X1, e.Y1);
            if (!outgoing.TryGetValue(key, out var list))
            {
                list = new List<int>(2);
                outgoing[key] = list;
            }
            list.Add(i);
        }

        var used = new bool[rawEdges.Count];
        var loops = new List<BoundaryLoop>();

        for (int i = 0; i < rawEdges.Count; i++)
        {
            if (used[i]) continue;

            var chain = new List<GridEdge>();
            int currIdx = i;

            while (!used[currIdx])
            {
                used[currIdx] = true;
                var curr = rawEdges[currIdx];
                chain.Add(curr);

                var nextKey = (curr.X2, curr.Y2);
                if (!outgoing.TryGetValue(nextKey, out var candidates))
                    break;

                int nextIdx = PickNextEdge(curr, candidates, rawEdges, used);
                if (nextIdx < 0)
                    break;

                currIdx = nextIdx;
            }

            if (chain.Count >= 4)
            {
                var merged = MergeCollinear(chain, xs, ys);
                if (merged.Count >= 4)
                {
                    var loop = new BoundaryLoop(merged);
                    if (loop.TotalLength >= 40)
                    {
                        loops.Add(loop);
                    }
                }
            }
        }

        return loops;
    }

    private static int PickNextEdge(GridEdge curr, List<int> candidates, List<GridEdge> rawEdges, bool[] used)
    {
        int best = -1;
        int bestScore = int.MaxValue;

        int inDx = Math.Sign(curr.X2 - curr.X1);
        int inDy = Math.Sign(curr.Y2 - curr.Y1);

        foreach (int idx in candidates)
        {
            if (used[idx]) continue;
            var cand = rawEdges[idx];
            int outDx = Math.Sign(cand.X2 - cand.X1);
            int outDy = Math.Sign(cand.Y2 - cand.Y1);

            int cross = inDx * outDy - inDy * outDx;
            int dot = inDx * outDx + inDy * outDy;

            int score = cross > 0 ? 0 : (dot > 0 ? 1 : (cross < 0 ? 2 : 3));
            if (score < bestScore)
            {
                bestScore = score;
                best = idx;
            }
        }

        return best;
    }

    private static List<BoundarySegment> MergeCollinear(List<GridEdge> chain, int[] xs, int[] ys)
    {
        var segs = new List<BoundarySegment>();
        int n = chain.Count;
        int i = 0;

        while (i < n)
        {
            var first = chain[i];
            int x1 = xs[first.X1];
            int y1 = ys[first.Y1];
            int x2 = xs[first.X2];
            int y2 = ys[first.Y2];

            int j = i + 1;
            while (j < n &&
                   chain[j].Kind == first.Kind &&
                   chain[j].OwnerHwnd == first.OwnerHwnd)
            {
                x2 = xs[chain[j].X2];
                y2 = ys[chain[j].Y2];
                j++;
            }

            if (x1 != x2 || y1 != y2)
            {
                segs.Add(new BoundarySegment(x1, y1, x2, y2, first.Kind, first.OwnerHwnd));
            }
            i = j;
        }

        if (segs.Count >= 2 &&
            segs[^1].Kind == segs[0].Kind &&
            segs[^1].OwnerHwnd == segs[0].OwnerHwnd)
        {
            var mergedFirst = new BoundarySegment(
                segs[^1].X1, segs[^1].Y1,
                segs[0].X2, segs[0].Y2,
                segs[0].Kind, segs[0].OwnerHwnd);
            segs[0] = mergedFirst;
            segs.RemoveAt(segs.Count - 1);
        }

        return segs;
    }

    /// <summary>Finds the globally closest point across all loops to (px, py).</summary>
    public static (BoundaryLoop Loop, BoundarySegment Segment, double LoopDist, double X, double Y, double Distance)? FindClosest(
        DesktopContourResult contour,
        double px,
        double py,
        IntPtr? preferOwner = null,
        EdgeKind? preferKind = null)
    {
        (BoundaryLoop Loop, BoundarySegment Segment, double LoopDist, double X, double Y, double Distance)? best = null;
        double bestScore = double.MaxValue;

        foreach (var loop in contour.Loops)
        {
            foreach (var seg in loop.Segments)
            {
                var (cx, cy, t, distSq) = seg.ClosestPoint(px, py);
                double dist = Math.Sqrt(distSq);

                double penalty = 0;
                if (preferOwner.HasValue && seg.OwnerHwnd != preferOwner.Value) penalty += 14;
                if (preferKind.HasValue && seg.Kind != preferKind.Value) penalty += 10;

                double score = dist + penalty;
                if (score < bestScore)
                {
                    bestScore = score;
                    double loopDist = seg.LoopStartDist + seg.Length * t;
                    best = (loop, seg, loopDist, cx, cy, dist);
                }
            }
        }

        return best;
    }

    /// <summary>
    /// Casts a downward ray from (x, y) to find the highest horizontal floor edge (window top or monitor bottom) below the pet.
    /// Correctly respects each monitor's own bottom edge on uneven/L-shaped multi-monitor setups!
    /// </summary>
    public static (double FloorY, BoundaryLoop? Loop, BoundarySegment? Segment, double LoopDist) FindLandingFloorBelow(
        DesktopContourResult contour,
        double x,
        double y,
        bool ignoreWindowFloors = false,
        IntPtr ignoreHwnd = default)
    {
        // Determine the true bottom edge of the monitor containing column x
        double screenBottomForX = contour.GetMonitorWorkAreaForPoint(x, y).Bottom;
        double bestY = screenBottomForX;
        BoundaryLoop? bestLoop = null;
        BoundarySegment? bestSeg = null;
        double bestLoopDist = 0;

        foreach (var loop in contour.Loops)
        {
            foreach (var seg in loop.Segments)
            {
                if (seg.Kind != EdgeKind.Floor) continue;
                if (!seg.IsScreenEdge)
                {
                    if (ignoreWindowFloors) continue;
                    if (ignoreHwnd != IntPtr.Zero && seg.OwnerHwnd == ignoreHwnd) continue;
                }

                double minX = Math.Min(seg.X1, seg.X2);
                double maxX = Math.Max(seg.X1, seg.X2);
                double segY = seg.Y1;

                if (x >= minX - 4 && x <= maxX + 4 && segY >= y - 4 && segY <= bestY + 1)
                {
                    if (bestSeg == null || segY < bestY)
                    {
                        bestY = segY;
                        bestLoop = loop;
                        bestSeg = seg;
                        double clampedX = Math.Clamp(x, minX, maxX);
                        double t = seg.Length > 1e-6 ? Math.Abs(clampedX - seg.X1) / seg.Length : 0;
                        bestLoopDist = seg.LoopStartDist + seg.Length * t;
                    }
                }
            }
        }

        return (bestY, bestLoop, bestSeg, bestLoopDist);
    }
}
