using LineCs.Contracts;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace LineCs.MapCompiler;

internal readonly record struct Brush(int Model, Vector3 Origin);

internal sealed class BspCollision : ICollision, ICollisionIdentity
{
    private readonly Plane[] planes;
    private readonly Cut[] pointCuts, hullCuts;
    private readonly Model[] models;
    private readonly Brush[] solids;

    public string CollisionSha256 { get; }

    internal BspCollision(BspReader reader, Model[] models, Plane[] planes, Brush[] solids, string fileSha256)
    {
        // Version covers solid-brush policy, hull selection and contact tolerances.
        CollisionSha256 = Convert.ToHexString(SHA256.HashData(
            Encoding.ASCII.GetBytes("goldsrc-v30-hulls-3:" + fileSha256))).ToLowerInvariant();
        this.models = models;
        this.planes = planes;
        this.solids = solids;
        int[] leaves = reader.LeafContents();
        int ResolveLeaf(int child) => child >= 0 ? child :
            leaves[BspReader.Index(~child, leaves.Length, "point leaf")];
        pointCuts = reader.Nodes().Select(c => new Cut(c.Plane, ResolveLeaf(c.Front), ResolveLeaf(c.Back))).ToArray();
        hullCuts = reader.ClipNodes();
        ValidateTree(pointCuts);
        ValidateTree(hullCuts);
        foreach (var model in models)
        {
            model.Roots[0] = ResolveLeaf(model.Roots[0]);
            for (int h = 0; h < 4; h++) ValidateChild(model.Roots[h], h == 0 ? pointCuts.Length : hullCuts.Length);
        }
    }

    private static void ValidateChild(int child, int length)
    {
        if (child < -15 || child >= length) throw new InvalidDataException("Invalid BSP cut child or root.");
    }

    private void ValidateTree(Cut[] tree)
    {
        byte[] visited = new byte[tree.Length];
        int[] height = new int[tree.Length];
        int Visit(int id, int depth)
        {
            ValidateChild(id, tree.Length);
            if (id < 0) return 0;
            if (visited[id] == 2) return height[id];
            if (depth > 256 || visited[id] == 1) throw new InvalidDataException("Cyclic or excessively deep BSP tree.");
            visited[id] = 1;
            Cut cut = tree[id];
            BspReader.Index(cut.Plane, planes.Length, "cut plane");
            height[id] = 1 + Math.Max(Visit(cut.Front, depth + 1), Visit(cut.Back, depth + 1));
            if (height[id] > 256) throw new InvalidDataException("Excessive BSP depth.");
            visited[id] = 2;
            return height[id];
        }
        for (int i = 0; i < tree.Length; i++) Visit(i, 0);
    }

    private static bool Blocked(int contents) => contents is -2 or -8;
    internal bool Contains(Brush brush, Vector3 worldPoint)
    {
        Vector3 point = worldPoint - brush.Origin;
        int id = models[brush.Model].Roots[0];
        while (id >= 0)
        {
            Cut cut = pointCuts[id];
            Plane p = planes[cut.Plane];
            id = Vector3.Dot(point, p.Normal) >= p.Distance ? cut.Front : cut.Back;
        }
        return Blocked(id);
    }

    public Trace TraceRay(Vector3 start, Vector3 end) => Sweep(0, start, end);
    public Trace TraceHull(Vector3 start, Vector3 end, Stance posture) =>
        Sweep(posture == Stance.Stand ? 1 : 3, start, end);

    private Trace Sweep(int hull, Vector3 start, Vector3 end)
    {
        Trace earliest = Trace.Clear;
        bool allSolid = false, startSolid = false;
        foreach (var brush in solids)
        {
            Trace tr = SweepModel(hull, models[brush.Model].Roots[hull], start - brush.Origin, end - brush.Origin);
            if (tr.Fraction < earliest.Fraction) earliest = tr;
            startSolid |= tr.StartSolid;
            allSolid |= tr.AllSolid;
        }
        return earliest with { StartSolid = startSolid, AllSolid = allSolid };
    }

    // Traverse the actual intervals cut by each plane. Entering through a back
    // child keeps the outward positive normal. Hull 1/3 already include player extents.
    private Trace SweepModel(int hull, int root, Vector3 a, Vector3 b)
    {
        Cut[] tree = hull == 0 ? pointCuts : hullCuts;
        Vector3 delta = b - a;
        int id = root;
        while (id >= 0)
        {
            Cut c = tree[id]; Plane p = planes[c.Plane];
            id = Vector3.Dot(a, p.Normal) >= p.Distance ? c.Front : c.Back;
        }
        bool startsInSolid = Blocked(id), sawClear = false;
        float first = startsInSolid ? 0 : float.PositiveInfinity;
        Vector3 normal = Vector3.Zero;
        void Visit(int node, float lo, float hi, Vector3 entering)
        {
            if (node < 0)
            {
                if (!Blocked(node)) sawClear = true;
                else if (lo < first) { first = lo; normal = entering; }
                return;
            }
            // Acyclic BSPs can share subtrees. Zero-length intervals only need point classification.
            if ((!startsInSolid && lo >= first) || (startsInSolid && sawClear)) return;
            Cut cut = tree[node];
            Plane plane = planes[cut.Plane];
            float d = Vector3.Dot(a, plane.Normal) - plane.Distance;
            float velocity = Vector3.Dot(delta, plane.Normal);
            float from = d + lo * velocity, to = d + hi * velocity;
            if (from >= 0 && to >= 0) { Visit(cut.Front, lo, hi, entering); return; }
            if (from < 0 && to < 0) { Visit(cut.Back, lo, hi, entering); return; }
            float middle = Math.Clamp(-d / velocity, lo, hi);
            bool frontFirst = from >= 0;
            if (middle > lo) Visit(frontFirst ? cut.Front : cut.Back, lo, middle, entering);
            if (middle < hi || middle == 1)
                Visit(frontFirst ? cut.Back : cut.Front, middle, hi, frontFirst ? plane.Normal : -plane.Normal);
        }
        Visit(root, 0, 1, Vector3.Zero);
        if (float.IsPositiveInfinity(first)) return Trace.Clear;
        // A cut assigns an exact plane point to its front subtree. When that
        // subtree is solid, returning the mathematical impact can embed the
        // controller on the following tick (also on a hit exactly at the end).
        if (hull != 0 && !startsInSolid && first > 0)
        {
            float intoPlane = -Vector3.Dot(delta, normal);
            if (intoPlane > 0) first = Math.Max(0, first - CharacterShapeProfile.GoldSrc.Skin / intoPlane);
        }
        return new Trace(first, normal, startsInSolid, startsInSolid && !sawClear);
    }
}
