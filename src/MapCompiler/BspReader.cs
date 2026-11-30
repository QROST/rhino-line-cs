using System.Buffers.Binary;
using System.Numerics;

namespace LineCs.MapCompiler;

internal readonly record struct Plane(Vector3 Normal, float Distance);
internal readonly record struct Cut(int Plane, int Front, int Back);
internal readonly record struct Model(int[] Roots, int FirstFace, int Faces);
internal readonly record struct Face(int Plane, int Side, int Start, int Count);
internal readonly record struct Segment(int First, int Last);

internal sealed class BspReader
{
    private readonly byte[] data;
    private readonly (int Offset, int Length)[] lumps = new (int, int)[15];
    internal const int MaxBytes = 64 * 1024 * 1024;

    internal BspReader(byte[] bytes)
    {
        data = bytes;
        if (data.Length < 124 || data.Length > MaxBytes || I32(0) != 30)
            throw new InvalidDataException("Expected a little-endian GoldSrc BSP v30 header.");
        for (int i = 0; i < lumps.Length; i++)
        {
            int offset = I32(4 + i * 8), length = I32(8 + i * 8);
            CheckRange(offset, length, data.Length, $"lump {i}");
            if (length > 0 && offset < 124) throw new InvalidDataException($"Header overlaps lump {i}.");
            lumps[i] = (offset, length);
        }
        int end = 124;
        foreach (var lump in lumps.Where(l => l.Length > 0).OrderBy(l => l.Offset))
        {
            if (lump.Offset < end) throw new InvalidDataException("Overlapping BSP lumps.");
            end = lump.Offset + lump.Length;
        }
    }

    internal static void CheckRange(int start, int length, int limit, string field)
    {
        if (start < 0 || length < 0 || start > limit - (long)length)
            throw new InvalidDataException($"Invalid {field} range.");
    }

    internal static int Index(int value, int limit, string field)
    {
        if ((uint)value >= (uint)limit) throw new InvalidDataException($"Invalid {field} reference {value}.");
        return value;
    }

    internal byte[] EntityBytes()
    {
        var (offset, length) = lumps[0];
        return data.AsSpan(offset, length).ToArray();
    }

    private int I32(int pos) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos));
    private int I16(int pos) => BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(pos));
    private int U16(int pos) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos));

    private float Scalar(int pos)
    {
        float value = BitConverter.Int32BitsToSingle(I32(pos));
        if (!float.IsFinite(value)) throw new InvalidDataException("Non-finite BSP coordinate.");
        return value;
    }

    private Vector3 Vector(int p) => new(Scalar(p), Scalar(p + 4), Scalar(p + 8));

    private T[] Records<T>(int lump, int width, int maxCount, Func<int, T> read)
    {
        var (pos, bytes) = lumps[lump];
        if (bytes % width != 0 || bytes / width > maxCount)
            throw new InvalidDataException($"Invalid record count in lump {lump}.");
        T[] result = new T[bytes / width];
        for (int i = 0; i < result.Length; i++, pos += width) result[i] = read(pos);
        return result;
    }

    internal Plane[] Planes() => Records(1, 20, 32767, p =>
    {
        Vector3 normal = Vector(p);
        if (Math.Abs(normal.LengthSquared() - 1) > .01f) throw new InvalidDataException("Non-unit BSP plane.");
        return new Plane(normal, Scalar(p + 12));
    });

    internal Vector3[] Vertices() => Records(3, 12, 65535, Vector);
    internal Cut[] Nodes() => Records(5, 24, 32767, p => new Cut(I32(p), I16(p + 4), I16(p + 6)));
    internal Face[] Faces() => Records(7, 20, 65535, p => new Face(U16(p), I16(p+2), I32(p+4), I16(p+8)));
    internal Cut[] ClipNodes() => Records(9, 8, 32767, p => new Cut(I32(p), I16(p + 4), I16(p + 6)));
    internal int[] LeafContents() => Records(10, 28, 8192, I32);
    internal Segment[] Edges() => Records(12, 4, 256000, p => new Segment(U16(p), U16(p+2)));
    internal int[] SurfEdges() => Records(13, 4, 512000, I32);

    internal Model[] Models() => Records(14, 64, 400, p => new Model(
        new[] { I32(p+36), I32(p+40), I32(p+44), I32(p+48) }, I32(p+56), I32(p+60)));
}
