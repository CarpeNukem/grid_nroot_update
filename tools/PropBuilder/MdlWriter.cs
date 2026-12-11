// Writes a background (bg) .mdl from scratch: one LOD, any number of meshes, no bones. The vertex layout is the one
// the game's dyeable furniture uses (checked against a template model, so a game-side change shows up as an error):
//   stream 0: Position Half4 (w = 1)                                                       stride 8
//   stream 1: Normal Half4 (w 0) | Tangent UByte4n ((t + 1) / 2, w = handedness) | UV Half2   stride 16
// Written with Penumbra.GameData's MdlFile writer, then the runtime header is padded to 16 bytes as in the game's
// own files (Penumbra's writer leaves that padding out).
using System.Numerics;
using Lumina.Data.Parsing;
using Penumbra.GameData.Files;
using PMesh = Penumbra.GameData.Files.ModelStructs.MeshStruct;

public static class MdlWriter
{
    /// <summary>The Horizontal Neon Wall Light: a furniture model with exactly the layout above.</summary>
    public const string DefaultTemplate = "bgcommon/hou/indoor/general/1388/bgparts/fun_b0_m1388.mdl";

    static readonly MdlStructs.VertexElement[] Layout =
    [
        new() { Stream = 0, Offset = 0, Type = 14, Usage = 0, UsageIndex = 0 },
        new() { Stream = 1, Offset = 0, Type = 14, Usage = 3, UsageIndex = 0 },
        new() { Stream = 1, Offset = 8, Type = 8, Usage = 6, UsageIndex = 0 },
        new() { Stream = 1, Offset = 12, Type = 13, Usage = 4, UsageIndex = 0 },
    ];

    /// <summary>
    /// Writes the model. <paramref name="materials"/> are full game paths (the plugin later hands Penumbra a file for
    /// each); a mesh's Material is its index here. <paramref name="clipOut"/> is the squared distance at which the
    /// model stops drawing (9216 = 96 yalms; housing models use up to 160000). <paramref name="flags3"/> 0 says "no
    /// bgcolorchange material": the template's own 0x01 only fits dyeable materials.
    /// </summary>
    public static void Write(string outFile, IReadOnlyList<string> materials, IReadOnlyList<Mesh> meshes, float clipOut = 9216f,
        string template = DefaultTemplate, byte flags3 = 0)
    {
        var tmpl = new MdlFile(GameFiles.Read(template));
        string Key(IEnumerable<MdlStructs.VertexElement> elements) => string.Join(";", elements.Select(e => $"{e.Stream}.{e.Offset}.{e.Type}.{e.Usage}.{e.UsageIndex}"));
        if (Key(tmpl.VertexDeclarations[0].VertexElements) != Key(Layout))
            throw new InvalidDataException($"The template's vertex layout changed: {Key(tmpl.VertexDeclarations[0].VertexElements)}");
        foreach (var mesh in meshes)
            if (mesh.Material < 0 || mesh.Material >= materials.Count)
                throw new InvalidDataException($"A mesh uses material {mesh.Material}, but the model has {materials.Count}.");

        var output = new MdlFile { Version = tmpl.Version };
        var structs = new List<PMesh>();
        var declarations = new List<MdlStructs.VertexDeclarationStruct>();
        var vertices = new List<byte>();
        var indices = new List<byte>();
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);

        foreach (var mesh in meshes)
        {
            var n = mesh.V.Count;
            if (n > 65535)
                throw new InvalidDataException("A mesh has more than 65535 vertices: split it.");
            var s0 = new byte[8 * n];
            var s1 = new byte[16 * n];
            for (var v = 0; v < n; v++)
            {
                var x = mesh.V[v];
                Half(s0, v * 8, x[0]); Half(s0, v * 8 + 2, x[1]); Half(s0, v * 8 + 4, x[2]); Half(s0, v * 8 + 6, x[3]);
                Half(s1, v * 16, x[4]); Half(s1, v * 16 + 2, x[5]); Half(s1, v * 16 + 4, x[6]); Half(s1, v * 16 + 6, 0f);
                s1[v * 16 + 8] = Byte(x[7]); s1[v * 16 + 9] = Byte(x[8]); s1[v * 16 + 10] = Byte(x[9]); s1[v * 16 + 11] = Byte(x[10]);
                Half(s1, v * 16 + 12, x[11]); Half(s1, v * 16 + 14, x[12]);
                var p = new Vector3(x[0], x[1], x[2]);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            structs.Add(new PMesh
            {
                VertexCount = (ushort)n, IndexCount = (uint)mesh.I.Count, MaterialIndex = (ushort)mesh.Material,
                SubMeshIndex = 0, SubMeshCount = 0, BoneTableIndex = 255, StartIndex = (uint)(indices.Count / 2),
                VertexBufferOffset1 = (uint)vertices.Count, VertexBufferOffset2 = (uint)(vertices.Count + s0.Length), VertexBufferOffset3 = 0,
                VertexBufferStride1 = 8, VertexBufferStride2 = 16, VertexBufferStride3 = 0, VertexStreamCount = 2,
            });
            vertices.AddRange(s0);
            vertices.AddRange(s1);
            foreach (var i in mesh.I)
            {
                if (i < 0 || i >= n)
                    throw new InvalidDataException("A triangle points past its mesh's vertices.");
                indices.AddRange(BitConverter.GetBytes((ushort)i));
            }
            declarations.Add(new MdlStructs.VertexDeclarationStruct { VertexElements = Layout });
        }

        var data = new List<byte>();
        var lod = new MdlStructs.LodStruct
        {
            MeshIndex = 0, MeshCount = (ushort)meshes.Count,
            WaterMeshIndex = (ushort)structs.Count, ShadowMeshIndex = (ushort)structs.Count, VerticalFogMeshIndex = (ushort)structs.Count,
            ModelLodRange = 0, TextureLodRange = 100,
            VertexBufferSize = (uint)vertices.Count, IndexBufferSize = (uint)indices.Count,
            VertexDataOffset = 0,
        };
        data.AddRange(vertices);
        lod.IndexDataOffset = (uint)data.Count;
        data.AddRange(indices);
        output.VertexOffset[0] = lod.VertexDataOffset;
        output.IndexOffset[0] = lod.IndexDataOffset;
        output.VertexBufferSize[0] = lod.VertexBufferSize;
        output.IndexBufferSize[0] = lod.IndexBufferSize;

        output.LodCount = 1;
        output.Lods = [lod, new MdlStructs.LodStruct(), new MdlStructs.LodStruct()];
        output.Meshes = structs.ToArray();
        output.VertexDeclarations = declarations.ToArray();
        output.Materials = materials.ToArray();
        output.EnableIndexBufferStreaming = tmpl.EnableIndexBufferStreaming;
        output.EnableEdgeGeometry = false;
        output.Flags1 = tmpl.Flags1;
        output.Flags2 = tmpl.Flags2;
        var field = typeof(MdlFile).GetField(nameof(MdlFile.Flags3))!;
        field.SetValue(output, field.FieldType.IsEnum ? Enum.ToObject(field.FieldType, flags3) : Convert.ChangeType(flags3, field.FieldType));
        output.ModelClipOutDistance = clipOut;
        output.ShadowClipOutDistance = tmpl.ShadowClipOutDistance;
        output.CullingGridCount = 0;
        output.BgChangeMaterialIndex = 0;
        output.BgCrestChangeMaterialIndex = 0;
        output.Radius = Vector3.Max(Vector3.Abs(min), Vector3.Abs(max)).Length();
        output.BoundingBoxes = Box(min, max);
        output.ModelBoundingBoxes = Box(min, max);
        output.WaterBoundingBoxes = new() { Min = new float[4], Max = new float[4] };
        output.VerticalFogBoundingBoxes = new() { Min = new float[4], Max = new float[4] };

        // Written once to learn the runtime header's size, then again with the data moved to a 16-byte boundary.
        output.RemainingData = data.ToArray();
        var first = output.Write();
        var runtime = BitConverter.ToUInt32(first, 8);
        var pad = (16 - runtime % 16) % 16;
        output.VertexOffset[0] += pad;
        output.IndexOffset[0] += pad;
        output.Lods[0].VertexDataOffset += pad;
        output.Lods[0].IndexDataOffset += pad;
        output.RemainingData = new byte[pad].Concat(data).ToArray();
        var bytes = output.Write();
        BitConverter.TryWriteBytes(bytes.AsSpan(8), runtime + pad);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile))!);
        File.WriteAllBytes(outFile, bytes);
        Console.WriteLine($"{Path.GetFileName(outFile)}: {meshes.Count} meshes, {meshes.Sum(m => m.V.Count)} vertices, {meshes.Sum(m => m.I.Count) / 3} triangles,"
                          + $" box ({min.X:0.###}, {min.Y:0.###}, {min.Z:0.###})..({max.X:0.###}, {max.Y:0.###}, {max.Z:0.###}), {bytes.Length} bytes");
    }

    static void Half(byte[] d, int o, float v) => BitConverter.TryWriteBytes(d.AsSpan(o), (System.Half)v);

    static byte Byte(float f) => (byte)Math.Clamp((int)MathF.Round(f * 255f), 0, 255);

    static MdlStructs.BoundingBoxStruct Box(Vector3 a, Vector3 b) => new() { Min = [a.X, a.Y, a.Z, 1f], Max = [b.X, b.Y, b.Z, 1f] };
}
