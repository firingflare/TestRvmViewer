using System.Windows.Media.Media3D;
using HelixToolkit.SharpDX.Core;
using RvmViewer.Core.Geometry;
using SharpDX;
using MeshBuilder = RvmViewer.Core.Geometry.MeshBuilder;
using MeshGeometry3D = HelixToolkit.SharpDX.Core.MeshGeometry3D;

namespace RvmViewer.Wpf.Rendering;

/// <summary>Core 의 메시(System.Numerics) → Helix Toolkit SharpDX 지오메트리 변환.</summary>
public static class GeometryConverter
{
    public static MeshGeometry3D ToGeometry(MeshBuilder mesh, bool buildOctree = true)
    {
        var positions = new Vector3Collection(mesh.VertexCount);
        foreach (var p in mesh.Positions) positions.Add(new Vector3(p.X, p.Y, p.Z));

        var normals = new Vector3Collection(mesh.VertexCount);
        foreach (var n in mesh.Normals) normals.Add(new Vector3(n.X, n.Y, n.Z));

        var indices = new IntCollection(mesh.Indices.Count);
        indices.AddRange(mesh.Indices);

        var geometry = new MeshGeometry3D
        {
            Positions = positions,
            Normals = normals,
            Indices = indices,
        };

        // 선택(hit test)을 빠르게 하기 위한 공간 분할 트리. 백그라운드 스레드에서 미리 만듭니다.
        if (buildOctree) geometry.UpdateOctree();
        return geometry;
    }

    public static Color4 ToColor4(uint rgb, float alpha = 1f)
        => new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);

    public static Rect3D ToRect3D(System.Numerics.Vector3 min, System.Numerics.Vector3 max)
        => new(min.X, min.Y, min.Z, max.X - min.X, max.Y - min.Y, max.Z - min.Z);
}
