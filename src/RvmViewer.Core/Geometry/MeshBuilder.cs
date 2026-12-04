using System.Collections.Generic;
using System.Numerics;

namespace RvmViewer.Core.Geometry
{
    /// <summary>삼각형 메시 누적기. 추가되는 정점에 현재 변환(로컬→월드)을 적용합니다.</summary>
    public sealed class MeshBuilder
    {
        public List<Vector3> Positions { get; } = new List<Vector3>();
        public List<Vector3> Normals { get; } = new List<Vector3>();
        public List<int> Indices { get; } = new List<int>();

        private Matrix4x4 _transform = Matrix4x4.Identity;
        private Matrix4x4 _normalTransform = Matrix4x4.Identity;

        public int VertexCount => Positions.Count;
        public int TriangleCount => Indices.Count / 3;

        public void SetTransform(Matrix4x4 m)
        {
            _transform = m;
            // 비균등 스케일 대응: 법선은 역전치 행렬로 변환
            Matrix4x4 inv;
            _normalTransform = Matrix4x4.Invert(m, out inv) ? Matrix4x4.Transpose(inv) : m;
        }

        public int AddVertex(Vector3 localPosition, Vector3 localNormal)
        {
            Positions.Add(Vector3.Transform(localPosition, _transform));
            var n = Vector3.TransformNormal(localNormal, _normalTransform);
            float len = n.Length();
            Normals.Add(len > 1e-20f ? n / len : Vector3.UnitZ);
            return Positions.Count - 1;
        }

        public void AddTriangle(int a, int b, int c)
        {
            Indices.Add(a);
            Indices.Add(b);
            Indices.Add(c);
        }

        public void AddQuad(int a, int b, int c, int d)
        {
            AddTriangle(a, b, c);
            AddTriangle(a, c, d);
        }

        /// <summary>데이터를 비우고 메모리도 반환합니다.</summary>
        public void Clear()
        {
            Positions.Clear();
            Normals.Clear();
            Indices.Clear();
            Positions.TrimExcess();
            Normals.TrimExcess();
            Indices.TrimExcess();
        }

        public bool TryComputeBounds(out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.MaxValue);
            max = new Vector3(float.MinValue);
            foreach (var p in Positions)
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            return Positions.Count > 0;
        }
    }
}
