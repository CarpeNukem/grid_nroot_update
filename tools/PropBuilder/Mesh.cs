using System.Numerics;

/// <summary>
/// One mesh of a model: one material, its vertices and triangles. Units are yalms, y is up. Each vertex is the
/// 13 floats MdlWriter expects: position xyz and w (1), normal xyz, tangent xyz packed to 0..1 and its handedness
/// (1), then u and v (v = 0 at the top of the image). A mesh holds at most 65535 vertices.
/// </summary>
public sealed class Mesh(int material)
{
    /// <summary>The index of this mesh's material in the model's material list.</summary>
    public int Material = material;
    public readonly List<float[]> V = [];
    public readonly List<int> I = [];

    public int Add(Vector3 p, Vector3 n, Vector2 uv)
    {
        n = n.LengthSquared() < 1e-10f ? Vector3.UnitY : Vector3.Normalize(n);
        var t = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY));
        V.Add([p.X, p.Y, p.Z, 1, n.X, n.Y, n.Z, (t.X + 1) / 2, (t.Y + 1) / 2, (t.Z + 1) / 2, 1, uv.X, uv.Y]);
        return V.Count - 1;
    }

    /// <summary>
    /// A triangle. Front faces must wind counter-clockwise seen from the side their normals point to, or the game
    /// lights them from behind (dark) or culls them: each triangle is turned here to agree with its vertices' normals,
    /// so shapes never have to care about winding.
    /// </summary>
    public void Tri(int a, int b, int c)
    {
        Vector3 P(int i) => new(V[i][0], V[i][1], V[i][2]);
        Vector3 N(int i) => new(V[i][4], V[i][5], V[i][6]);
        if (Vector3.Dot(Vector3.Cross(P(b) - P(a), P(c) - P(a)), N(a) + N(b) + N(c)) < 0)
            (b, c) = (c, b);
        I.Add(a);
        I.Add(b);
        I.Add(c);
    }

    public void Quad(int a, int b, int c, int d)
    {
        Tri(a, b, c);
        Tri(a, c, d);
    }
}

/// <summary>
/// Shapes for a Mesh. A Vector2 "uv" is one point in the texture (a solid cell of an atlas); a Func maps a point
/// to its uv (a painted texture laid over the shape).
/// </summary>
public static class Shapes
{
    /// <summary>
    /// A stadium outline on the floor (x along, z across): straight sides out to x = ±halfStraight at z = ±halfDepth,
    /// ends that are half-ellipses endDepth deep, all moved in by inset. Every inset gives the same number of points
    /// in the same order, so two outlines can be joined (see Annulus). Convex.
    /// </summary>
    public static List<Vector2> Stadium(float halfStraight, float halfDepth, float endDepth, float inset, int endSteps = 28, int sideSteps = 10)
    {
        float a = endDepth - inset, b = halfDepth - inset;
        var points = new List<Vector2>();
        for (var i = 0; i <= endSteps; i++)
        {
            var t = -MathF.PI / 2 + MathF.PI * i / endSteps;
            points.Add(new(halfStraight + a * MathF.Cos(t), -b * MathF.Sin(t)));
        }
        for (var i = 1; i < sideSteps; i++)
            points.Add(new(halfStraight - 2 * halfStraight * i / sideSteps, -b));
        for (var i = 0; i <= endSteps; i++)
        {
            var t = MathF.PI / 2 + MathF.PI * i / endSteps;
            points.Add(new(-halfStraight + a * MathF.Cos(t), -b * MathF.Sin(t)));
        }
        for (var i = 1; i < sideSteps; i++)
            points.Add(new(-halfStraight + 2 * halfStraight * i / sideSteps, b));
        return points;
    }

    /// <summary>A regular polygon (a circle) on the floor.</summary>
    public static List<Vector2> Circle(float radius, int sides)
        => Enumerable.Range(0, sides).Select(i => new Vector2(radius * MathF.Cos(MathF.Tau * i / sides), radius * MathF.Sin(MathF.Tau * i / sides))).ToList();

    /// <summary>
    /// The wall of a closed outline from y0 to y1. Normals point away from the outline's middle (inward: towards it,
    /// for the inside of a rim). Corners sharper than 30 degrees stay sharp; gentler ones are smoothed.
    /// </summary>
    public static void Wall(Mesh m, IReadOnlyList<Vector2> outline, float y0, float y1, Vector2 uv, bool inward = false)
    {
        var n = outline.Count;
        var centre = outline.Aggregate(Vector2.Zero, (s, p) => s + p) / n;
        var normals = new Vector2[n];
        for (var i = 0; i < n; i++)
        {
            var d = outline[(i + 1) % n] - outline[i];
            var normal = Vector2.Normalize(new Vector2(d.Y, -d.X));
            if (Vector2.Dot(normal, (outline[i] + outline[(i + 1) % n]) / 2 - centre) < 0)
                normal = -normal;
            normals[i] = inward ? -normal : normal;
        }
        var smooth = MathF.Cos(MathF.PI / 6);
        for (var i = 0; i < n; i++)
        {
            int prev = (i + n - 1) % n, next = (i + 1) % n;
            var nA = Vector2.Dot(normals[prev], normals[i]) > smooth ? Vector2.Normalize(normals[prev] + normals[i]) : normals[i];
            var nB = Vector2.Dot(normals[i], normals[next]) > smooth ? Vector2.Normalize(normals[i] + normals[next]) : normals[i];
            Vector3 A = new(outline[i].X, 0, outline[i].Y), B = new(outline[next].X, 0, outline[next].Y);
            Vector3 NA = new(nA.X, 0, nA.Y), NB = new(nB.X, 0, nB.Y);
            m.Quad(m.Add(A with { Y = y0 }, NA, uv), m.Add(B with { Y = y0 }, NB, uv), m.Add(B with { Y = y1 }, NB, uv), m.Add(A with { Y = y1 }, NA, uv));
        }
    }

    /// <summary>A flat cap over a convex outline at height y, facing up (or down), its uv mapped from (x, z).</summary>
    public static void Cap(Mesh m, IReadOnlyList<Vector2> outline, float y, Func<Vector2, Vector2> uvOf, bool up = true)
    {
        var normal = up ? Vector3.UnitY : -Vector3.UnitY;
        var centre = outline.Aggregate(Vector2.Zero, (s, p) => s + p) / outline.Count;
        var middle = m.Add(new(centre.X, y, centre.Y), normal, uvOf(centre));
        var ring = outline.Select(p => m.Add(new(p.X, y, p.Y), normal, uvOf(p))).ToList();
        for (var i = 0; i < ring.Count; i++)
            m.Tri(middle, ring[i], ring[(i + 1) % ring.Count]);
    }

    public static void Cap(Mesh m, IReadOnlyList<Vector2> outline, float y, Vector2 uv, bool up = true) => Cap(m, outline, y, _ => uv, up);

    /// <summary>The flat ring between two outlines made with the same point count (Stadium at two insets).</summary>
    public static void Annulus(Mesh m, IReadOnlyList<Vector2> outer, IReadOnlyList<Vector2> inner, float y, Vector2 uv, bool up = true)
    {
        if (outer.Count != inner.Count)
            throw new ArgumentException("Both outlines need the same number of points.");
        var normal = up ? Vector3.UnitY : -Vector3.UnitY;
        for (var i = 0; i < outer.Count; i++)
        {
            var j = (i + 1) % outer.Count;
            m.Quad(m.Add(new(outer[i].X, y, outer[i].Y), normal, uv), m.Add(new(outer[j].X, y, outer[j].Y), normal, uv),
                m.Add(new(inner[j].X, y, inner[j].Y), normal, uv), m.Add(new(inner[i].X, y, inner[i].Y), normal, uv));
        }
    }

    /// <summary>A closed solid: the outline's wall from y0 to y1 with a top (and a bottom) cap.</summary>
    public static void Prism(Mesh m, IReadOnlyList<Vector2> outline, float y0, float y1, Vector2 uv, bool top = true, bool bottom = false)
    {
        Wall(m, outline, y0, y1, uv);
        if (top)
            Cap(m, outline, y1, uv);
        if (bottom)
            Cap(m, outline, y0, uv, up: false);
    }

    /// <summary>A tube bent into a ring around a vertical axis (a neon tube, a rim, a bowl's lip).</summary>
    public static void Torus(Mesh m, Vector3 centre, float ringRadius, float tubeRadius, int segments, int sides, Vector2 uv)
    {
        var first = m.V.Count;
        for (var i = 0; i <= segments; i++)
        {
            var a = MathF.Tau * i / segments;
            var outward = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            for (var j = 0; j <= sides; j++)
            {
                var b = MathF.Tau * j / sides;
                var normal = outward * MathF.Cos(b) + Vector3.UnitY * MathF.Sin(b);
                m.Add(centre + outward * ringRadius + normal * tubeRadius, normal, uv);
            }
        }
        for (var i = 0; i < segments; i++)
            for (var j = 0; j < sides; j++)
            {
                int a = first + i * (sides + 1) + j, b = a + sides + 1;
                m.Quad(a, b, b + 1, a + 1);
            }
    }

    public static void Sphere(Mesh m, Vector3 centre, float radius, int segments, int rings, Vector2 uv)
    {
        var first = m.V.Count;
        for (var r = 0; r <= rings; r++)
        {
            var phi = MathF.PI * r / rings;
            for (var s = 0; s <= segments; s++)
            {
                var theta = MathF.Tau * s / segments;
                var normal = new Vector3(MathF.Sin(phi) * MathF.Cos(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));
                m.Add(centre + normal * radius, normal, uv);
            }
        }
        for (var r = 0; r < rings; r++)
            for (var s = 0; s < segments; s++)
            {
                int a = first + r * (segments + 1) + s, b = a + segments + 1;
                if (r > 0)
                    m.Tri(a, b, a + 1);
                if (r < rings - 1)
                    m.Tri(a + 1, b, b + 1);
            }
    }

    /// <summary>An upright cylinder standing on base (its bottom centre).</summary>
    public static void Cylinder(Mesh m, Vector3 baseCentre, float radius, float height, int sides, Vector2 uv, bool top = true, bool bottom = false)
    {
        var outline = Circle(radius, sides).Select(p => p + new Vector2(baseCentre.X, baseCentre.Z)).ToList();
        Wall(m, outline, baseCentre.Y, baseCentre.Y + height, uv);
        if (top)
            Cap(m, outline, baseCentre.Y + height, uv);
        if (bottom)
            Cap(m, outline, baseCentre.Y, uv, up: false);
    }
}
