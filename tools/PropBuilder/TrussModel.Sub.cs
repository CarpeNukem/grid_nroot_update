// The subwoofers on the stage, either side of the DJ (SUB1, SUB2: sub.mdl), built as the speaker wall's cabinets are
// (the owner, 2026-12-11, of the wall's first rings: "DJ mod had some subwoofers also... and nicer effects", then "same
// on front speakers actually"). The box stays as it was, 1.2 wide, 0.62 tall and 0.85 deep on 15 mm rubber feet, with
// its origin at the middle of its underside, facing +z. Its front is now a recessed baffle with two 18" drivers, as
// the wall's: flange, bolts and surround in the box, the cones (speaker_cone_sub_18.mdl) on their own for the deck to
// pump. It has the wall's material, wall, and keeps its cyan power light on the truss's.
using System.Numerics;
using System.Text.Json.Nodes;

public static partial class TrussModel
{
    const float SubFeet = 0.015f;

    /// <summary>Writes sub.mdl (wall cabinet + the truss's LED) and returns its drivers in its own frame.</summary>
    static List<WallDriver> WriteSub(string outDir)
    {
        var box = new Mesh(0);
        float w = SubW / 2, d = SubD / 2;
        foreach (var (sx, sz) in Corners())
            Box(box, new(sx * (w - 0.08f) - 0.04f, 0, sz * (d - 0.08f) - 0.04f), new(sx * (w - 0.08f) + 0.04f, SubFeet, sz * (d - 0.08f) + 0.04f), WUv(WallCell.Rubber));
        var drivers = new List<WallDriver>();
        (Vector3 Middle, float W, float H)? led = null;
        Cabinet(box, SubW, SubFeet, SubH, Cab.StageSub, Layout(Cab.StageSub).Cuts, drivers, ref led, SubD);

        // The power light, on the front frame's bottom strip under the middle.
        var light = new Mesh(1);
        Disc(light, new(0, SubFeet + CabBevel + 0.0175f, d + 0.0005f), Vector3.UnitZ, 0.012f, 12, Uv(Cell.LedCyan));

        if (box.V.Count > 65535)
            throw new InvalidDataException($"sub has {box.V.Count} vertices: more than a mesh holds.");
        MdlWriter.Write(Path.Combine(outDir, "sub.mdl"), [Material("wall"), Material("truss")], [box, light]);
        ObjWriter.Write(Path.Combine(outDir, "build", "sub.obj"), [box, light]);
        Written.Add(("sub", box.V.Count + light.V.Count));
        return drivers;
    }

    /// <summary>A sub's drivers for hang_points.json, the sub standing at `at` (the middle of its underside) turned by yaw.</summary>
    static JsonArray SubDrivers(List<WallDriver> drivers, Vector3 at, float yaw)
    {
        var list = new JsonArray();
        var face = new List<(JsonObject Json, Vector3 Middle, string Kind)>();
        foreach (var dr in drivers)
        {
            var j = DriverJson(dr, at + Turn(dr.Middle, yaw), Forward(yaw));
            list.Add(j);
            face.Add((j, at + Turn(dr.Middle, yaw), dr.Kind));
        }
        LimitRipples(face);
        return list;
    }
}
