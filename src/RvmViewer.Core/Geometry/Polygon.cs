using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace RvmViewer.Core.Geometry
{
    /// <summary>3D 평면 다각형 삼각분할 (ear clipping).</summary>
    public static class Polygon
    {
        /// <summary>다각형 면적.</summary>
        public static float Area(IReadOnlyList<Vector3> pts) => NewellNormal(pts).Length() * 0.5f;

        public static Vector3 NewellNormal(IReadOnlyList<Vector3> pts)
        {
            float x = 0, y = 0, z = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[i];
                var b = pts[(i + 1) % pts.Count];
                x += (a.Y - b.Y) * (a.Z + b.Z);
                y += (a.Z - b.Z) * (a.X + b.X);
                z += (a.X - b.X) * (a.Y + b.Y);
            }
            return new Vector3(x, y, z);
        }

        /// <summary>
        /// 다각형을 삼각분할해 indices 에 (baseIndex + 로컬 인덱스) 를 추가합니다.
        /// 실패(자기교차 등) 시 팬 분할로 대체하고 false 를 반환합니다.
        /// </summary>
        public static bool Triangulate(IReadOnlyList<Vector3> pts, List<int> indices, int baseIndex)
        {
            int n = pts.Count;
            if (n < 3) return true;
            if (n == 3)
            {
                indices.Add(baseIndex); indices.Add(baseIndex + 1); indices.Add(baseIndex + 2);
                return true;
            }

            // 지배 축을 버리고 2D 로 투영
            var normal = NewellNormal(pts);
            var an = Vector3.Abs(normal);
            int drop = an.X > an.Y ? (an.X > an.Z ? 0 : 2) : (an.Y > an.Z ? 1 : 2);
            var p2 = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                var p = pts[i];
                p2[i] = drop == 0 ? new Vector2(p.Y, p.Z) : drop == 1 ? new Vector2(p.Z, p.X) : new Vector2(p.X, p.Y);
            }
            float axis = drop == 0 ? normal.X : drop == 1 ? normal.Y : normal.Z;
            float sign = axis >= 0 ? 1 : -1;

            var remaining = Enumerable.Range(0, n).ToList();
            int guard = n * n;
            int start = indices.Count;

            while (remaining.Count > 3 && guard-- > 0)
            {
                bool clipped = false;
                for (int i = 0; i < remaining.Count; i++)
                {
                    int ia = remaining[(i + remaining.Count - 1) % remaining.Count];
                    int ib = remaining[i];
                    int ic = remaining[(i + 1) % remaining.Count];
                    var a = p2[ia]; var b = p2[ib]; var c = p2[ic];

                    if (Cross(b - a, c - b) * sign <= 0) continue; // 오목 정점

                    bool contains = false;
                    foreach (int k in remaining)
                    {
                        if (k == ia || k == ib || k == ic) continue;
                        if (InTriangle(p2[k], a, b, c, sign)) { contains = true; break; }
                    }
                    if (contains) continue;

                    indices.Add(baseIndex + ia); indices.Add(baseIndex + ib); indices.Add(baseIndex + ic);
                    remaining.RemoveAt(i);
                    clipped = true;
                    break;
                }

                if (!clipped)
                {
                    // 퇴화/자기교차 다각형 → 팬 분할로 대체
                    indices.RemoveRange(start, indices.Count - start);
                    for (int i = 1; i + 1 < n; i++)
                    {
                        indices.Add(baseIndex); indices.Add(baseIndex + i); indices.Add(baseIndex + i + 1);
                    }
                    return false;
                }
            }

            if (remaining.Count == 3)
            {
                indices.Add(baseIndex + remaining[0]);
                indices.Add(baseIndex + remaining[1]);
                indices.Add(baseIndex + remaining[2]);
            }
            return true;
        }

        private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

        private static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c, float sign)
        {
            float d1 = Cross(b - a, p - a) * sign;
            float d2 = Cross(c - b, p - b) * sign;
            float d3 = Cross(a - c, p - c) * sign;
            return d1 >= 0 && d2 >= 0 && d3 >= 0;
        }
    }
}
