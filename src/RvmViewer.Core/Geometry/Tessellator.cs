using System.Numerics;
using RvmViewer.Core.Model;

namespace RvmViewer.Core.Geometry;

public sealed class TessellationOptions
{
    /// <summary>현(chord) 허용오차, 월드 단위. 0 이하이면 SceneBuilder 가 모델 크기로 자동 결정합니다.</summary>
    public float Tolerance { get; set; }

    public int MinSegments { get; set; } = 8;
    public int MaxSegments { get; set; } = 48;
}

public sealed class TessellationStats
{
    public Dictionary<RvmPrimitiveKind, int> PrimitivesByKind { get; } = new();
    public int SkippedLines { get; set; }
    public int DegeneratePrimitives { get; set; }
    public int PolygonsWithHoles { get; set; }
    public int TriangulationFallbacks { get; set; }
    public long Triangles { get; set; }
    public long Vertices { get; set; }

    public void Merge(TessellationStats o)
    {
        foreach (var (k, v) in o.PrimitivesByKind)
            PrimitivesByKind[k] = PrimitivesByKind.GetValueOrDefault(k) + v;
        SkippedLines += o.SkippedLines;
        DegeneratePrimitives += o.DegeneratePrimitives;
        PolygonsWithHoles += o.PolygonsWithHoles;
        TriangulationFallbacks += o.TriangulationFallbacks;
        Triangles += o.Triangles;
        Vertices += o.Vertices;
    }
}

/// <summary>
/// RVM 파라메트릭 프리미티브 → 삼각형 메시.
/// 로컬 좌표계 규약은 PDMS/rvmparser 와 동일하게 Z 축을 높이 방향으로, 원점을 중심으로 둡니다.
/// </summary>
public sealed class Tessellator
{
    private readonly TessellationOptions _options;

    public Tessellator(TessellationOptions options) => _options = options;

    public TessellationStats Stats { get; } = new();

    public void Tessellate(RvmPrimitive prim, MeshBuilder mb)
    {
        int v0 = mb.VertexCount, i0 = mb.Indices.Count;
        mb.SetTransform(prim.Transform);
        float scale = MaxScale(prim.Transform);

        Stats.PrimitivesByKind[prim.Kind] = Stats.PrimitivesByKind.GetValueOrDefault(prim.Kind) + 1;

        switch (prim)
        {
            case RvmBox b: Box(b, mb); break;
            case RvmCylinder c: Cylinder(c, mb, scale); break;
            case RvmSnout s: Snout(s, mb, scale); break;
            case RvmPyramid p: Pyramid(p, mb); break;
            case RvmSphere s: Sphere(s, mb, scale); break;
            case RvmCircularTorus t: CircularTorus(t, mb, scale); break;
            case RvmRectangularTorus t: RectangularTorus(t, mb, scale); break;
            case RvmEllipticalDish d: EllipticalDish(d, mb, scale); break;
            case RvmSphericalDish d: SphericalDish(d, mb, scale); break;
            case RvmFacetGroup f: FacetGroup(f, mb); break;
            case RvmLine: Stats.SkippedLines++; break;
        }

        Stats.Vertices += mb.VertexCount - v0;
        Stats.Triangles += (mb.Indices.Count - i0) / 3;
    }

    // ------------------------------------------------------------------ helpers

    private static float MaxScale(Matrix4x4 m)
    {
        float sx = new Vector3(m.M11, m.M12, m.M13).Length();
        float sy = new Vector3(m.M21, m.M22, m.M23).Length();
        float sz = new Vector3(m.M31, m.M32, m.M33).Length();
        return MathF.Max(sx, MathF.Max(sy, sz));
    }

    /// <summary>반지름 r(로컬), 각도 arc 에 대해 허용오차를 만족하는 분할 수.</summary>
    private int Segments(float radius, float scale, float arc = MathF.Tau)
    {
        float rWorld = MathF.Abs(radius) * scale;
        float tol = _options.Tolerance;
        int full;
        if (tol <= 0 || rWorld <= tol)
        {
            full = _options.MinSegments;
        }
        else
        {
            float step = 2f * MathF.Acos(1f - tol / rWorld);
            full = (int)MathF.Ceiling(MathF.Tau / MathF.Max(step, 1e-4f));
        }
        full = Math.Clamp(full, _options.MinSegments, _options.MaxSegments);
        int n = (int)MathF.Ceiling(full * MathF.Abs(arc) / MathF.Tau);
        return Math.Max(n, 2);
    }

    private static bool IsFullCircle(float angle) => MathF.Abs(angle) >= MathF.Tau - 1e-3f;

    private void Degenerate() => Stats.DegeneratePrimitives++;

    // ------------------------------------------------------------------ primitives

    private void Box(RvmBox b, MeshBuilder mb)
    {
        var h = b.Lengths * 0.5f;
        if (h.X <= 0 || h.Y <= 0 || h.Z <= 0) { Degenerate(); return; }

        // 면마다 정점을 따로 두어 각진 셰이딩
        Face(mb, Vector3.UnitX, new(h.X, -h.Y, -h.Z), new(h.X, h.Y, -h.Z), new(h.X, h.Y, h.Z), new(h.X, -h.Y, h.Z));
        Face(mb, -Vector3.UnitX, new(-h.X, h.Y, -h.Z), new(-h.X, -h.Y, -h.Z), new(-h.X, -h.Y, h.Z), new(-h.X, h.Y, h.Z));
        Face(mb, Vector3.UnitY, new(h.X, h.Y, -h.Z), new(-h.X, h.Y, -h.Z), new(-h.X, h.Y, h.Z), new(h.X, h.Y, h.Z));
        Face(mb, -Vector3.UnitY, new(-h.X, -h.Y, -h.Z), new(h.X, -h.Y, -h.Z), new(h.X, -h.Y, h.Z), new(-h.X, -h.Y, h.Z));
        Face(mb, Vector3.UnitZ, new(-h.X, -h.Y, h.Z), new(h.X, -h.Y, h.Z), new(h.X, h.Y, h.Z), new(-h.X, h.Y, h.Z));
        Face(mb, -Vector3.UnitZ, new(-h.X, h.Y, -h.Z), new(h.X, h.Y, -h.Z), new(h.X, -h.Y, -h.Z), new(-h.X, -h.Y, -h.Z));
    }

    private static void Face(MeshBuilder mb, Vector3 n, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        mb.AddQuad(mb.AddVertex(a, n), mb.AddVertex(b, n), mb.AddVertex(c, n), mb.AddVertex(d, n));
    }

    private void Cylinder(RvmCylinder c, MeshBuilder mb, float scale)
    {
        if (c.Radius <= 0 || c.Height <= 0) { Degenerate(); return; }
        Frustum(mb, c.Radius, c.Radius, c.Height, Vector2.Zero, Vector2.Zero, Vector2.Zero, Segments(c.Radius, scale));
    }

    private void Snout(RvmSnout s, MeshBuilder mb, float scale)
    {
        if ((s.RadiusBottom <= 0 && s.RadiusTop <= 0) || s.Height <= 0) { Degenerate(); return; }
        int n = Segments(MathF.Max(s.RadiusBottom, s.RadiusTop), scale);
        Frustum(mb, s.RadiusBottom, s.RadiusTop, s.Height, s.Offset, s.BottomShear, s.TopShear, n);
    }

    /// <summary>원기둥/스나웃 공용: 하단(z=-h/2, 중심 -offset/2)과 상단(z=h/2, 중심 +offset/2)을 잇고 양 끝을 막습니다.</summary>
    private static void Frustum(MeshBuilder mb, float rb, float rt, float height, Vector2 offset,
                                Vector2 bShear, Vector2 tShear, int n)
    {
        float h2 = height * 0.5f;
        var cb = new Vector3(-offset.X * 0.5f, -offset.Y * 0.5f, -h2);
        var ct = new Vector3(offset.X * 0.5f, offset.Y * 0.5f, h2);

        Vector3 Bottom(float cs, float sn) => cb + new Vector3(rb * cs, rb * sn,
            rb * cs * MathF.Tan(bShear.X) + rb * sn * MathF.Tan(bShear.Y));
        Vector3 Top(float cs, float sn) => ct + new Vector3(rt * cs, rt * sn,
            rt * cs * MathF.Tan(tShear.X) + rt * sn * MathF.Tan(tShear.Y));

        // 옆면
        int side = mb.VertexCount;
        for (int i = 0; i <= n; i++)
        {
            float a = MathF.Tau * i / n;
            float cs = MathF.Cos(a), sn = MathF.Sin(a);
            var pb = Bottom(cs, sn);
            var pt = Top(cs, sn);
            // 근사 법선: 반경 방향 + 경사 성분
            var radial = new Vector3(cs, sn, 0);
            var along = pt - pb;
            var tangent = new Vector3(-sn, cs, 0);
            var normal = Vector3.Cross(tangent, along);
            if (normal.LengthSquared() < 1e-12f || Vector3.Dot(normal, radial) < 0) normal = radial;
            mb.AddVertex(pb, normal);
            mb.AddVertex(pt, normal);
        }
        for (int i = 0; i < n; i++)
        {
            int a = side + i * 2;
            mb.AddQuad(a, a + 2, a + 3, a + 1);
        }

        // 뚜껑 (전단이 있으면 평면이 기울어지므로 법선을 실제 평면에서 계산)
        if (rb > 0) Cap(mb, n, Bottom, cb, flip: true);
        if (rt > 0) Cap(mb, n, Top, ct, flip: false);
    }

    private static void Cap(MeshBuilder mb, int n, Func<float, float, Vector3> ring, Vector3 center, bool flip)
    {
        var p0 = ring(1, 0);
        var p1 = ring(0, 1);
        var normal = Vector3.Normalize(Vector3.Cross(p0 - center, p1 - center));
        if (flip) normal = -normal;

        int c = mb.AddVertex(center, normal);
        int first = mb.VertexCount;
        for (int i = 0; i < n; i++)
        {
            float a = MathF.Tau * i / n;
            mb.AddVertex(ring(MathF.Cos(a), MathF.Sin(a)), normal);
        }
        for (int i = 0; i < n; i++)
        {
            int a = first + i, b = first + (i + 1) % n;
            if (flip) mb.AddTriangle(c, b, a);
            else mb.AddTriangle(c, a, b);
        }
    }

    private void Pyramid(RvmPyramid p, MeshBuilder mb)
    {
        if (p.Height <= 0) { Degenerate(); return; }
        float h2 = p.Height * 0.5f;
        var b = p.Bottom * 0.5f;
        var t = p.Top * 0.5f;
        var o = p.Offset * 0.5f;

        var q = new Vector3[]
        {
            new(-b.X - o.X, -b.Y - o.Y, -h2), new(b.X - o.X, -b.Y - o.Y, -h2),
            new(b.X - o.X, b.Y - o.Y, -h2), new(-b.X - o.X, b.Y - o.Y, -h2),
            new(-t.X + o.X, -t.Y + o.Y, h2), new(t.X + o.X, -t.Y + o.Y, h2),
            new(t.X + o.X, t.Y + o.Y, h2), new(-t.X + o.X, t.Y + o.Y, h2),
        };

        // 각 면 (상/하면은 크기가 0이면 생략), 법선은 면에서 계산
        PolyFace(mb, q[3], q[2], q[1], q[0]);
        PolyFace(mb, q[4], q[5], q[6], q[7]);
        PolyFace(mb, q[0], q[1], q[5], q[4]);
        PolyFace(mb, q[1], q[2], q[6], q[5]);
        PolyFace(mb, q[2], q[3], q[7], q[6]);
        PolyFace(mb, q[3], q[0], q[4], q[7]);
    }

    private static void PolyFace(MeshBuilder mb, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        var n = Vector3.Cross(c - a, d - b);
        if (n.LengthSquared() < 1e-20f) return; // 면적 0
        n = Vector3.Normalize(n);
        mb.AddQuad(mb.AddVertex(a, n), mb.AddVertex(b, n), mb.AddVertex(c, n), mb.AddVertex(d, n));
    }

    private void Sphere(RvmSphere s, MeshBuilder mb, float scale)
    {
        float r = s.Diameter * 0.5f;
        if (r <= 0) { Degenerate(); return; }
        int n = Segments(r, scale);
        SphereCap(mb, r, Vector3.Zero, MathF.PI, n, Math.Max(n / 2, 3));
    }

    /// <summary>+Z 극에서 극각 phiMax 까지의 구면. phiMax = π 이면 완전한 구.</summary>
    private static void SphereCap(MeshBuilder mb, float r, Vector3 center, float phiMax, int nTheta, int nPhi,
                                  float zScale = 1f)
    {
        int start = mb.VertexCount;
        for (int j = 0; j <= nPhi; j++)
        {
            float phi = phiMax * j / nPhi;
            float sp = MathF.Sin(phi), cp = MathF.Cos(phi);
            for (int i = 0; i <= nTheta; i++)
            {
                float th = MathF.Tau * i / nTheta;
                float ct = MathF.Cos(th), st = MathF.Sin(th);
                var p = new Vector3(r * sp * ct, r * sp * st, r * zScale * cp);
                // 타원체 법선: (x/a², y/a², z/c²)
                var nrm = new Vector3(sp * ct, sp * st, cp / zScale);
                mb.AddVertex(center + p, nrm);
            }
        }
        int row = nTheta + 1;
        for (int j = 0; j < nPhi; j++)
        for (int i = 0; i < nTheta; i++)
        {
            int a = start + j * row + i;
            mb.AddQuad(a, a + row, a + row + 1, a + 1);
        }
    }

    private void EllipticalDish(RvmEllipticalDish d, MeshBuilder mb, float scale)
    {
        if (d.BaseRadius <= 0 || d.Height <= 0) { Degenerate(); return; }
        int n = Segments(d.BaseRadius, scale);
        SphereCap(mb, d.BaseRadius, Vector3.Zero, MathF.PI / 2, n, Math.Max(n / 4, 3), d.Height / d.BaseRadius);
    }

    private void SphericalDish(RvmSphericalDish d, MeshBuilder mb, float scale)
    {
        float b = d.BaseRadius, h = d.Height;
        if (b <= 0 || h <= 0) { Degenerate(); return; }
        float r = (b * b + h * h) / (2 * h);
        float phiMax = MathF.Acos(Math.Clamp((r - h) / r, -1f, 1f));
        int n = Segments(r, scale);
        int nPhi = Math.Max((int)MathF.Ceiling(n * phiMax / MathF.Tau), 2);
        SphereCap(mb, r, new Vector3(0, 0, h - r), phiMax, Segments(b, scale), nPhi);
    }

    private void CircularTorus(RvmCircularTorus t, MeshBuilder mb, float scale)
    {
        if (t.Radius <= 0 || t.Angle == 0) { Degenerate(); return; }
        int nSweep = Segments(t.Offset + t.Radius, scale, t.Angle);
        int nTube = Segments(t.Radius, scale);

        int start = mb.VertexCount;
        for (int i = 0; i <= nSweep; i++)
        {
            float th = t.Angle * i / nSweep;
            float ct = MathF.Cos(th), st = MathF.Sin(th);
            for (int j = 0; j <= nTube; j++)
            {
                float ph = MathF.Tau * j / nTube;
                float cp = MathF.Cos(ph), sp = MathF.Sin(ph);
                float w = t.Offset + t.Radius * cp;
                mb.AddVertex(new Vector3(w * ct, w * st, t.Radius * sp), new Vector3(cp * ct, cp * st, sp));
            }
        }
        int row = nTube + 1;
        for (int i = 0; i < nSweep; i++)
        for (int j = 0; j < nTube; j++)
        {
            int a = start + i * row + j;
            mb.AddQuad(a, a + row, a + row + 1, a + 1);
        }

        if (!IsFullCircle(t.Angle))
        {
            TorusCap(mb, t, 0f, nTube, flip: true);
            TorusCap(mb, t, t.Angle, nTube, flip: false);
        }
    }

    private static void TorusCap(MeshBuilder mb, RvmCircularTorus t, float th, int nTube, bool flip)
    {
        float ct = MathF.Cos(th), st = MathF.Sin(th);
        var normal = new Vector3(-st, ct, 0) * (flip ? -1 : 1) * MathF.Sign(t.Angle);
        int c = mb.AddVertex(new Vector3(t.Offset * ct, t.Offset * st, 0), normal);
        int first = mb.VertexCount;
        for (int j = 0; j < nTube; j++)
        {
            float ph = MathF.Tau * j / nTube;
            float w = t.Offset + t.Radius * MathF.Cos(ph);
            mb.AddVertex(new Vector3(w * ct, w * st, t.Radius * MathF.Sin(ph)), normal);
        }
        for (int j = 0; j < nTube; j++)
        {
            int a = first + j, b = first + (j + 1) % nTube;
            if (flip) mb.AddTriangle(c, a, b); else mb.AddTriangle(c, b, a);
        }
    }

    private void RectangularTorus(RvmRectangularTorus t, MeshBuilder mb, float scale)
    {
        if (t.OuterRadius <= t.InnerRadius || t.Height <= 0 || t.Angle == 0) { Degenerate(); return; }
        int n = Segments(t.OuterRadius, scale, t.Angle);
        float h2 = t.Height * 0.5f, ri = t.InnerRadius, ro = t.OuterRadius;

        // 단면의 4변: (반지름a, 높이a) → (반지름b, 높이b), 법선(반경성분, z성분)
        (float r0, float z0, float r1, float z1, float nr, float nz)[] edges =
        {
            (ro, -h2, ro, h2, 1, 0),   // 바깥
            (ri, h2, ri, -h2, -1, 0),  // 안쪽
            (ri, -h2, ro, -h2, 0, -1), // 아래
            (ro, h2, ri, h2, 0, 1),    // 위
        };

        foreach (var e in edges)
        {
            int start = mb.VertexCount;
            for (int i = 0; i <= n; i++)
            {
                float th = t.Angle * i / n;
                float ct = MathF.Cos(th), st = MathF.Sin(th);
                var nrm = new Vector3(e.nr * ct, e.nr * st, e.nz);
                mb.AddVertex(new Vector3(e.r0 * ct, e.r0 * st, e.z0), nrm);
                mb.AddVertex(new Vector3(e.r1 * ct, e.r1 * st, e.z1), nrm);
            }
            for (int i = 0; i < n; i++)
            {
                int a = start + i * 2;
                mb.AddQuad(a, a + 2, a + 3, a + 1);
            }
        }

        if (!IsFullCircle(t.Angle))
        {
            foreach (var (th, sgn) in new[] { (0f, -1f), (t.Angle, 1f) })
            {
                float ct = MathF.Cos(th), st = MathF.Sin(th);
                var nrm = new Vector3(-st, ct, 0) * sgn * MathF.Sign(t.Angle);
                Face(mb, nrm,
                    new(ri * ct, ri * st, -h2), new(ro * ct, ro * st, -h2),
                    new(ro * ct, ro * st, h2), new(ri * ct, ri * st, h2));
            }
        }
    }

    private void FacetGroup(RvmFacetGroup f, MeshBuilder mb)
    {
        foreach (var poly in f.Polygons)
        {
            if (poly.Contours.Count == 0) continue;
            var outer = poly.Contours[0];
            if (poly.Contours.Count > 1)
            {
                // TODO: 구멍(hole) 처리. 현재는 가장 큰 외곽선만 삼각분할합니다.
                Stats.PolygonsWithHoles++;
                outer = poly.Contours.MaxBy(c => MathF.Abs(Polygon.Area(c.Positions)))!;
            }
            if (outer.Positions.Count < 3) continue;

            int baseIndex = mb.VertexCount;
            for (int i = 0; i < outer.Positions.Count; i++)
                mb.AddVertex(outer.Positions[i], outer.Normals[i]);

            if (!Polygon.Triangulate(outer.Positions, mb.Indices, baseIndex))
                Stats.TriangulationFallbacks++;
        }
    }
}
