using System.Globalization;
using System.Text;

/// <summary>
/// The same meshes as a Wavefront .obj, for a quick look in Blender or any viewer before going in game (one object
/// per mesh, named by its material index). Positions, normals and uvs as written to the .mdl; v is flipped for
/// viewers that put v = 0 at the bottom.
/// </summary>
public static class ObjWriter
{
    public static void Write(string outFile, IReadOnlyList<Mesh> meshes)
    {
        var text = new StringBuilder();
        string F(float value) => value.ToString("0.#####", CultureInfo.InvariantCulture);
        var offset = 1;
        for (var m = 0; m < meshes.Count; m++)
        {
            var mesh = meshes[m];
            text.AppendLine($"o mesh{m}_material{mesh.Material}");
            foreach (var v in mesh.V)
                text.AppendLine($"v {F(v[0])} {F(v[1])} {F(v[2])}");
            foreach (var v in mesh.V)
                text.AppendLine($"vn {F(v[4])} {F(v[5])} {F(v[6])}");
            foreach (var v in mesh.V)
                text.AppendLine($"vt {F(v[11])} {F(1 - v[12])}");
            for (var i = 0; i < mesh.I.Count; i += 3)
            {
                int a = mesh.I[i] + offset, b = mesh.I[i + 1] + offset, c = mesh.I[i + 2] + offset;
                text.AppendLine($"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}");
            }
            offset += mesh.V.Count;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile))!);
        File.WriteAllText(outFile, text.ToString());
    }
}
