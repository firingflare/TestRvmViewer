using System.Numerics;

namespace RvmViewer.Core.Geometry;

/// <summary>삼각형 메시 누적기. 추가되는 정점에 현재 변환(로컬→월드)을 적용합니다.</summary>
public sealed class MeshBuilder
{
    public List<Vector3> Positions { get; } = new();
    public List<Vector3> Normals { get; } = new();
    public List<int> Indices { get; } = new();

    private Matrix4x4 _transform = Matrix4x4.Identity;
    private Matrix4x4 _normalTransform = Matrix4x4.Identity;

    public int VertexCount => Positions.Count;
    public int TriangleCount => Indices.Count / 3;

    public void SetTransform(Matrix4x4 m)
    {
        _transform = m;
        // 비균등 스케일 대응: 법선은 역전치 행렬로 변환
        if (Matrix4x4.Invert(m, out var inv)) _normalTransform = Matrix4x4.Transpose(inv);
        else _normalTransform = m;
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

    public void Clear()
    {
        Positions.Clear();
        Normals.Clear();
        Indices.Clear();
    }

    public (Vector3 min, Vector3 max) ComputeBounds()
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in Positions)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return (min, max);
    }
}
