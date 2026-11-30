using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace LineCs.MapCompiler;

public sealed record MapEntity(string ClassName, int? Model, Vector3 Origin,
    ImmutableDictionary<string, string> Properties);

internal static class MapEntities
{
    internal static ImmutableArray<MapEntity> Parse(byte[] bytes, int modelCount)
    {
        string data = Encoding.Latin1.GetString(bytes).TrimEnd('\0');
        int pos = 0;
        string? Next()
        {
            while (pos < data.Length)
            {
                if (char.IsWhiteSpace(data[pos])) { pos++; continue; }
                if (data.AsSpan(pos).StartsWith("//"))
                {
                    while (pos < data.Length && data[pos] != '\n') pos++;
                    continue;
                }
                break;
            }
            if (pos == data.Length) return null;
            char c = data[pos++];
            if (c is '{' or '}') return c.ToString();
            if (c != '"') throw new InvalidDataException("Expected quoted BSP entity field.");
            int begin = pos;
            while (pos < data.Length && data[pos] != '"' && data[pos] != '\0') pos++;
            if (pos == data.Length || data[pos] == '\0') throw new InvalidDataException("Unterminated entity field.");
            return data[begin..pos++];
        }

        var entities = ImmutableArray.CreateBuilder<MapEntity>();
        while (Next() is string open)
        {
            if (open != "{") throw new InvalidDataException("Expected an entity.");
            var fields = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.OrdinalIgnoreCase);
            string? key;
            while ((key = Next()) != "}")
            {
                if (key is null or "{" || Next() is not string value || value is "{" or "}")
                    throw new InvalidDataException("Incomplete BSP entity.");
                fields[key] = value;
            }
            string name = fields.TryGetValue("classname", out string? cn) ? cn : "";
            int? model = null;
            if (fields.TryGetValue("model", out string? refName) && refName.StartsWith('*'))
            {
                if (!int.TryParse(refName.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int id)
                    || id == 0) throw new InvalidDataException("Invalid inline model name.");
                model = BspReader.Index(id, modelCount, "entity model");
            }
            var origin = Vector3.Zero;
            if (fields.TryGetValue("origin", out string? coords))
            {
                var parts = coords.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 3) throw new InvalidDataException("Expected 3-D entity origin.");
                float Number(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float n)
                    && float.IsFinite(n) ? n : throw new InvalidDataException("Invalid entity origin.");
                origin = new(Number(parts[0]), Number(parts[1]), Number(parts[2]));
            }
            entities.Add(new MapEntity(name, model, origin, fields.ToImmutable()));
        }
        if (entities.Count == 0 || entities[0].ClassName != "worldspawn")
            throw new InvalidDataException("Missing worldspawn.");
        return entities.ToImmutable();
    }
}
