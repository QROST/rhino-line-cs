using System.Numerics;
using System.Text;

// Authored from primitive boxes and polygons. No commercial map bytes or layout.
internal static class Fixture
{
    internal static byte[] Create(string brushClass = "func_bomb_target", string brushFields = "", string extraEntities = "", float surfaceScale = 1)
    {
        byte[][] lumps = Enumerable.Range(0, 15).Select(_ => Array.Empty<byte>()).ToArray();
        byte[] Pack(Action<BinaryWriter> emit)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            emit(writer);
            return stream.ToArray();
        }
        static void Vec(BinaryWriter w, Vector3 p) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
        lumps[0] = Encoding.ASCII.GetBytes("{\"classname\" \"worldspawn\"}\n{\"classname\" \"" + brushClass +
            "\" \"model\" \"*1\" \"origin\" \"32 32 0\"" + (brushFields.Length == 0 ? "" : " " + brushFields) + "}\n{\"classname\" \"info_player_start\" \"origin\" \"32 32 36\"}" + extraEntities + "\0");
        var planes = new List<(Vector3 Normal, float Offset)>();
        List<(int Plane, short Front, short Back)> nodes = new(), clips = new();
        int Add(List<(int, short, short)> cuts, Vector3 normal, float offset, int front, int back)
        {
            int plane = planes.Count;
            planes.Add((normal, offset));
            cuts.Add((plane, (short)front, (short)back));
            return cuts.Count - 1;
        }
        // World is a floor and an overhead layer (120..128). Raw node
        // leaf references and clip contents have opposite meanings in this fixture.
        int Layer(List<(int, short, short)> tree, int clear, int solid, float expansion)
        {
            int slabTop = Add(tree, Vector3.UnitZ, 128 + expansion, clear, solid);
            int slabBottom = Add(tree, Vector3.UnitZ, 120 - expansion, slabTop, clear);
            return Add(tree, Vector3.UnitZ, expansion, slabBottom, solid);
        }
        int world = Layer(nodes, -2, -1, 0);
        int standing = Layer(clips, -1, -2, 36);
        int duck = Layer(clips, -1, -2, 18);
        int Box(List<(int, short, short)> tree, int clear, int solid, float xy, float z)
        {
            int cut = Add(tree, Vector3.UnitZ, 100+z, clear, solid);
            cut = Add(tree, Vector3.UnitZ, -z, cut, clear);
            cut = Add(tree, Vector3.UnitY, 10+xy, clear, cut);
            cut = Add(tree, Vector3.UnitY, -10-xy, cut, clear);
            cut = Add(tree, Vector3.UnitX, 10+xy, clear, cut);
            return Add(tree, Vector3.UnitX, -10-xy, cut, clear);
        }
        int box = Box(nodes, -2, -1, 0, 0);
        int standBox = Box(clips, -1, -2, 16, 36);
        int duckBox = Box(clips, -1, -2, 16, 18);
        lumps[1] = Pack(w => { foreach (var p in planes) { Vec(w, p.Normal); w.Write(p.Offset); w.Write(2); } });
        lumps[5] = Pack(w =>
        {
            foreach (var c in nodes) { w.Write(c.Plane); w.Write(c.Front); w.Write(c.Back); w.Write(new byte[16]); }
        });
        lumps[9] = Pack(w => { foreach (var c in clips) { w.Write(c.Plane); w.Write(c.Front); w.Write(c.Back); } });
        lumps[10] = Pack(w => { foreach (int contents in new[] {-2, -1}) { w.Write(contents); w.Write(new byte[24]); } });

        List<Vector3> vertices = new();
        List<(ushort A, ushort B)> edges = new() { (0, 0) };
        List<int> surf = new();
        List<(short Plane, int Start, short Count)> faces = new();
        void Polygon(int plane, params Vector3[] points)
        {
            int start = surf.Count;
            int offset = vertices.Count;
            vertices.AddRange(points);
            for (int i = 0; i < points.Length; i++)
            {
                ushort a = (ushort)(i+offset), b = (ushort)((i+1)%points.Length+offset);
                // Both signs occur. Coplanar neighbors intentionally use distinct vertex records.
                if ((i & 1) == 0) { surf.Add(edges.Count); edges.Add((a, b)); }
                else { surf.Add(-edges.Count); edges.Add((b, a)); }
            }
            faces.Add(((short)plane, start, (short)points.Length));
        }
        int floorPlane = nodes[world].Plane;
        Polygon(floorPlane, new(0,0,0), new(64,0,0), new(64,64,0), new(0,64,0));
        Polygon(floorPlane, new(64,0,0), new(128,0,0), new(128,64,0), new(64,64,0));
        Polygon(0, new(0,0,128), new(64,0,128), new(64,64,128), new(0,64,128));
        Polygon(floorPlane, new(-10,-10,0), new(10,-10,0), new(10,10,0), new(-10,10,0));
        lumps[3] = Pack(w => { foreach (var p in vertices) Vec(w,new Vector3(p.X*surfaceScale,p.Y*surfaceScale,p.Z)); });
        lumps[7] = Pack(w =>
        {
            foreach (var f in faces) { w.Write(f.Plane); w.Write((short)0); w.Write(f.Start); w.Write(f.Count); w.Write(new byte[10]); }
        });
        lumps[12] = Pack(w => { foreach (var e in edges) { w.Write(e.A); w.Write(e.B); } });
        lumps[13] = Pack(w => { foreach (var e in surf) w.Write(e); });
        lumps[14] = Pack(w =>
        {
            void Model(int p, int s, int d, int first, int count)
            {
                w.Write(new byte[36]);
                foreach (int i in new[] {p,s,-1,d,1,first,count}) w.Write(i);
            }
            Model(world, standing, duck, 0, 3);
            Model(box, standBox, duckBox, 3, 1);
        });
        return Pack(w =>
        {
            w.Write(30);
            int cursor = 124;
            foreach (byte[] lump in lumps) { w.Write(cursor); w.Write(lump.Length); cursor += (lump.Length+3)&~3; }
            foreach (byte[] lump in lumps) { w.Write(lump); while (w.BaseStream.Position % 4 != 0) w.Write((byte)0); }
        });
    }
}
