// Looking at a housing furnishing before building a prop for it: which files draw it and what shape they are.
//
//   furniture <row or item>      the item's name, model key and every model and collision file its scene names
//   obj <model.mdl> <out.obj>    a game model's first level of detail as an OBJ (positions, normals, uvs), with its box
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Lumina.Excel.Sheets;
using Lumina.Models.Models;
using GameMesh = Lumina.Models.Models.Mesh;

public static class Furniture
{
    const uint RowBase = 0x30000;

    public static void Describe(string key)
    {
        var id = uint.Parse(key, CultureInfo.InvariantCulture);
        var sheet = GameFiles.Data.GetExcelSheet<HousingFurniture>()!;
        HousingFurniture? found = sheet.GetRowOrDefault(id >= RowBase ? id : id + RowBase);
        found ??= sheet.FirstOrDefault(row => row.Item.RowId == id);
        if (found is not { } row)
        {
            Console.WriteLine($"No HousingFurniture row or item {id}.");
            return;
        }

        var item = row.Item.ValueNullable;
        Console.WriteLine($"{item?.Name.ExtractText()} (item {row.Item.RowId}, furniture {row.RowId}), model key {row.ModelKey}");
        var folder = $"bgcommon/hou/indoor/general/{row.ModelKey:D4}";
        var scene = $"{folder}/asset/fun_b0_m{row.ModelKey:D4}.sgb";
        var bytes = GameFiles.Data.GetFile(scene)?.Data;
        if (bytes is null)
        {
            Console.WriteLine($"  no scene at {scene}");
            return;
        }

        Console.WriteLine($"  scene {scene}");
        foreach (Match match in Regex.Matches(Encoding.ASCII.GetString(bytes), @"[a-z0-9_/\.]+\.(mdl|pcb|sgb|avfx|tmb)"))
            Console.WriteLine($"  names {match.Value}");
    }

    public static void Obj(string path, string outFile)
    {
        var model = new Model(GameFiles.Data, path);
        var text = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        var offset = 1;
        for (var m = 0; m < model.Meshes.Length; m++)
        {
            var mesh = model.Meshes[m];
            if (mesh.Types.Length != 0 && !mesh.Types.Contains(GameMesh.MeshType.Main))
                continue;

            Vector3 mMin = new(float.MaxValue), mMax = new(float.MinValue);
            text.AppendLine($"o mesh{m}_{Path.GetFileNameWithoutExtension(mesh.Material.MaterialPath)}");
            foreach (var v in mesh.Vertices)
            {
                var p = new Vector3(v.Position!.Value.X, v.Position.Value.Y, v.Position.Value.Z);
                mMin = Vector3.Min(mMin, p);
                mMax = Vector3.Max(mMax, p);
                text.AppendLine(string.Format(inv, "v {0} {1} {2}", p.X, p.Y, p.Z));
                var n = v.Normal ?? Vector3.UnitY;
                text.AppendLine(string.Format(inv, "vn {0} {1} {2}", n.X, n.Y, n.Z));
                var uv = v.UV ?? Vector4.Zero;
                text.AppendLine(string.Format(inv, "vt {0} {1}", uv.X, 1 - uv.Y));
            }

            for (var i = 0; i + 2 < mesh.Indices.Length; i += 3)
            {
                int a = mesh.Indices[i] + offset, b = mesh.Indices[i + 1] + offset, c = mesh.Indices[i + 2] + offset;
                text.AppendLine($"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}");
            }

            offset += mesh.Vertices.Length;
            min = Vector3.Min(min, mMin);
            max = Vector3.Max(max, mMax);
            Console.WriteLine($"  mesh {m}: {mesh.Material.MaterialPath}, {mesh.Vertices.Length} vertices, box {Format(mMin)}..{Format(mMax)}");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile))!);
        File.WriteAllText(outFile, text.ToString());
        Console.WriteLine($"{path}: box {Format(min)}..{Format(max)} -> {outFile}");
    }

    static string Format(Vector3 v) => string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###}, {2:0.###})", v.X, v.Y, v.Z);
}
