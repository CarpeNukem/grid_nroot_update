using System.Text;
using Penumbra.GameData.Files;

/// <summary>What a .mdl or .mtrl holds: enough to pick a template and to check what you built.</summary>
public static class Info
{
    public static void Print(string path)
    {
        var bytes = GameFiles.Read(path);
        Console.WriteLine($"== {path} ({bytes.Length} bytes)");
        if (path.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase))
            Model(bytes);
        else if (path.EndsWith(".mtrl", StringComparison.OrdinalIgnoreCase))
            Material(bytes);
        else
            Console.WriteLine("  (only .mdl and .mtrl are described)");
    }

    static void Model(byte[] bytes)
    {
        var m = new MdlFile(bytes);
        Console.WriteLine($"  LODs {m.LodCount}, meshes {m.Meshes.Length}, flags1 {m.Flags1}, flags2 {m.Flags2}, flags3 {m.Flags3}, clip-out {m.ModelClipOutDistance}, radius {m.Radius:0.###}");
        Console.WriteLine($"  box ({string.Join(", ", m.ModelBoundingBoxes.Min.Take(3).Select(v => v.ToString("0.###")))})..({string.Join(", ", m.ModelBoundingBoxes.Max.Take(3).Select(v => v.ToString("0.###")))})");
        for (var i = 0; i < m.Materials.Length; i++)
            Console.WriteLine($"  material {i}: {m.Materials[i]}");
        for (var l = 0; l < m.LodCount; l++)
        {
            var lod = m.Lods[l];
            for (var i = lod.MeshIndex; i < lod.MeshIndex + lod.MeshCount; i++)
            {
                var mesh = m.Meshes[i];
                var layout = string.Join(" ", m.VertexDeclarations[i].VertexElements.Select(e => $"s{e.Stream}+{e.Offset}:type{e.Type}/usage{e.Usage}"));
                Console.WriteLine($"  LOD{l} mesh {i}: material {mesh.MaterialIndex}, {mesh.VertexCount} vertices, {mesh.IndexCount / 3} triangles, layout {layout}");
            }
        }
    }

    // .mtrl: file header (16), texture/uv/colour-set entries, strings, extra data, colour table, then the material
    // header (12): value bytes, key count, constant count, sampler count, flags (bit 0 = hide back faces), then keys
    // (8 each), constants (id, offset, size: 8 each), samplers (id, flags, texture index: 12 each) and the values.
    static void Material(byte[] m)
    {
        int dataSet = BitConverter.ToUInt16(m, 6), strings = BitConverter.ToUInt16(m, 8), shaderName = BitConverter.ToUInt16(m, 10);
        int textures = m[12], uvSets = m[13], colourSets = m[14], extra = m[15];
        var stringsStart = 16 + 4 * (textures + uvSets + colourSets);
        string Text(int offset)
        {
            var at = stringsStart + offset;
            return Encoding.ASCII.GetString(m, at, Array.IndexOf(m, (byte)0, at) - at);
        }

        Console.WriteLine($"  shader {Text(shaderName)}");
        for (var i = 0; i < textures; i++)
            Console.WriteLine($"  texture {i}: {Text(BitConverter.ToUInt16(m, 16 + 4 * i))}");
        var header = stringsStart + strings + extra + dataSet;
        int keys = BitConverter.ToUInt16(m, header + 2), constants = BitConverter.ToUInt16(m, header + 4), samplers = BitConverter.ToUInt16(m, header + 6);
        var flags = BitConverter.ToUInt16(m, header + 8);
        Console.WriteLine($"  flags 0x{flags:X4} ({((flags & 1) != 0 ? "back faces hidden" : "both sides drawn")})");
        var table = header + 12 + 8 * keys;
        var values = table + 8 * constants + 12 * samplers;
        for (var i = 0; i < constants; i++)
        {
            var at = table + 8 * i;
            var id = BitConverter.ToUInt32(m, at);
            int offset = BitConverter.ToUInt16(m, at + 4), size = BitConverter.ToUInt16(m, at + 6);
            var floats = Enumerable.Range(0, size / 4).Select(v => BitConverter.ToSingle(m, values + offset + 4 * v).ToString("0.###"));
            Console.WriteLine($"  constant 0x{id:X8}: {string.Join(", ", floats)}");
        }
        for (var i = 0; i < samplers; i++)
        {
            var at = table + 8 * constants + 12 * i;
            Console.WriteLine($"  sampler 0x{BitConverter.ToUInt32(m, at):X8} -> texture {m[at + 8]}");
        }
    }
}
