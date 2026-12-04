using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace RvmViewer.Core.Model
{
    public enum RvmFileFormat
    {
        Unknown,
        BinaryBigEndian,
        BinaryLittleEndian,
        Text,
        GZip,
        Zip,
    }

    /// <summary>RVM 파일 전체를 표현합니다.</summary>
    public sealed class RvmFile
    {
        public string FilePath { get; set; } = "";
        public RvmFileFormat Format { get; set; }
        public RvmHeader Header { get; } = new RvmHeader();
        public string ModelProject { get; set; } = "";
        public string ModelName { get; set; } = "";
        public uint ModelVersion { get; set; }

        /// <summary>최상위 그룹 (보통 SITE / Tribon 블록 단위).</summary>
        public List<RvmGroup> Roots { get; } = new List<RvmGroup>();

        /// <summary>모든 그룹을 깊이 우선 순서로 담은 평면 리스트. 그룹의 <see cref="RvmGroup.Index"/>가 이 리스트의 인덱스입니다.</summary>
        public List<RvmGroup> AllGroups { get; } = new List<RvmGroup>();

        /// <summary>COLR 청크로 정의된 색상 (colorIndex → 0xRRGGBB).</summary>
        public Dictionary<uint, uint> Colors { get; } = new Dictionary<uint, uint>();

        /// <summary>파싱 중 발생한 경고/진단 메시지.</summary>
        public List<string> Warnings { get; } = new List<string>();

        /// <summary>청크 종류별 개수 (진단용).</summary>
        public Dictionary<string, int> ChunkCounts { get; } = new Dictionary<string, int>();

        public IEnumerable<RvmPrimitive> AllPrimitives => AllGroups.SelectMany(g => g.Primitives);
    }

    public sealed class RvmHeader
    {
        public uint Version { get; set; }
        public string Info { get; set; } = "";
        public string Note { get; set; } = "";
        public string Date { get; set; } = "";
        public string User { get; set; } = "";
        public string Encoding { get; set; } = "";
    }

    /// <summary>CNTB ~ CNTE 로 둘러싸인 계층 노드.</summary>
    public sealed class RvmGroup
    {
        public int Index { get; set; }
        public string Name { get; set; } = "";
        public uint Version { get; set; }
        public Vector3 Translation { get; set; }
        public uint MaterialId { get; set; }
        public RvmGroup Parent { get; set; }
        public List<RvmGroup> Children { get; } = new List<RvmGroup>();
        public List<RvmPrimitive> Primitives { get; } = new List<RvmPrimitive>();

        /// <summary>ATT 파일에서 읽어 연결된 속성. 키 순서를 유지하기 위해 리스트로 보관합니다.</summary>
        public List<KeyValuePair<string, string>> Attributes { get; } = new List<KeyValuePair<string, string>>();

        public int Depth => Parent == null ? 0 : Parent.Depth + 1;

        public string FullPath => Parent == null ? Name : Parent.FullPath + " / " + Name;

        public IEnumerable<RvmGroup> SelfAndDescendants()
        {
            var stack = new Stack<RvmGroup>();
            stack.Push(this);
            while (stack.Count > 0)
            {
                var g = stack.Pop();
                yield return g;
                for (int i = g.Children.Count - 1; i >= 0; i--) stack.Push(g.Children[i]);
            }
        }

        public override string ToString() => Name;
    }

    public enum RvmPrimitiveKind
    {
        Pyramid = 1,
        Box = 2,
        RectangularTorus = 3,
        CircularTorus = 4,
        EllipticalDish = 5,
        SphericalDish = 6,
        Snout = 7,
        Cylinder = 8,
        Sphere = 9,
        Line = 10,
        FacetGroup = 11,
    }

    /// <summary>PRIM / OBST / INSU 청크 공통부.</summary>
    public abstract class RvmPrimitive
    {
        public abstract RvmPrimitiveKind Kind { get; }

        /// <summary>"PRIM", "OBST", "INSU" 중 하나.</summary>
        public string ChunkId { get; set; } = "PRIM";
        public uint Version { get; set; }

        /// <summary>로컬 → 월드 변환. System.Numerics 규약(행벡터, p' = p * M)으로 저장합니다.</summary>
        public Matrix4x4 Transform { get; set; } = Matrix4x4.Identity;

        public Vector3 LocalBoundsMin { get; set; }
        public Vector3 LocalBoundsMax { get; set; }

        public RvmGroup Owner { get; set; }
    }

    public sealed class RvmPyramid : RvmPrimitive
    {
        public override RvmPrimitiveKind Kind => RvmPrimitiveKind.Pyramid;
        public Vector2 Bottom { get; set; }
        public Vector2 Top { get; set; }
        public Vector2 Offset { get; set; }
        public float Height { get; set; }
    }

    public sealed class RvmBox : RvmPrimitive
    {
        public override RvmPrimitiveKind Kind => RvmPrimitiveKind.Box;
        public Vector3 Lengths { get; set; }
    }

    public sealed class RvmRectangularTorus : RvmPrimitive
    {
        public override RvmPrimitiveKind Kind => RvmPrimitiveKind.RectangularTorus;
        public float InnerRadius { get; set; }
        public float OuterRadius { get; set; }
        public float Height { get; set; }
        public float Angle { get; set; }
    }

    public sealed class RvmCircularTorus : RvmPrimitive
    {
        public override RvmPrimitiveKind Kind => RvmPrimitiveKind.CircularTorus;
        /// <summary>토러스 중심에서 튜브 중심까지 거리.</summary>
        public float Offset { get; set; }
        /// <summary>튜브 반지름.</summary>
        public float Radius { get; set; }
        public float Angle { get; set; }
    }

    public sealed class RvmEllipticalDish : RvmPrimitive
    {
        public override RvmPrimitiveKind Kind => RvmPrimitiveKind.EllipticalDish;
        public float BaseRadius { get; set; }
        public float Height { get; set; }
    }

    public sealed class RvmSphericalDish : RvmPrimitive
    {
        public override RvmPrimitiveKind Kind => RvmPrimitiveKind.SphericalDish;
        public float BaseRadius { get; set; }
        public float Height { get; set; }
    }

    public sealed class RvmSnout : RvmPrimitive
    {
        public override RvmPrimitiveKind Kind => RvmPrimitiveKind.Snout;
        public float RadiusBottom { get; set; }
        public float RadiusTop { get; set; }
        public float Height { get; set; }
        public Vector2 Offset { get; set; }
        public Vector2 BottomShear { get; set; }
        public Vector2 TopShear { get; set; }
    }

    public sealed class RvmCylinder : RvmPrimitive
    {
        public override RvmPrimitiveKind Kind => RvmPrimitiveKind.Cylinder;
        public float Radius { get; set; }
        public float Height { get; set; }
    }

    public sealed class RvmSphere : RvmPrimitive
    {
        public override RvmPrimitiveKind Kind => RvmPrimitiveKind.Sphere;
        public float Diameter { get; set; }
    }

    public sealed class RvmLine : RvmPrimitive
    {
        public override RvmPrimitiveKind Kind => RvmPrimitiveKind.Line;
        public float A { get; set; }
        public float B { get; set; }
    }

    public sealed class RvmFacetGroup : RvmPrimitive
    {
        public override RvmPrimitiveKind Kind => RvmPrimitiveKind.FacetGroup;
        public List<RvmPolygon> Polygons { get; } = new List<RvmPolygon>();
    }

    public sealed class RvmPolygon
    {
        public List<RvmContour> Contours { get; } = new List<RvmContour>();
    }

    public sealed class RvmContour
    {
        public List<Vector3> Positions { get; } = new List<Vector3>();
        public List<Vector3> Normals { get; } = new List<Vector3>();
    }
}
