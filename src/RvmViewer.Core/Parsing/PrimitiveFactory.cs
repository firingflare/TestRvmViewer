using System.Numerics;
using RvmViewer.Core.Model;

namespace RvmViewer.Core.Parsing
{
    /// <summary>프리미티브 매개변수를 순서대로 공급하는 원천 (바이너리/텍스트 공용).</summary>
    internal interface IPrimitiveSource
    {
        float ReadFloat();
        uint ReadUInt();

        /// <summary>FacetGroup 개수 값이 비정상인지 검사 (포맷 어긋남 감지).</summary>
        void CheckCount(uint n, string what);
    }

    internal static class PrimitiveFactory
    {
        /// <summary>종류별 매개변수 개수 (FacetGroup 제외).</summary>
        public static int ParameterCount(RvmPrimitiveKind kind)
        {
            switch (kind)
            {
                case RvmPrimitiveKind.Pyramid: return 7;
                case RvmPrimitiveKind.Box: return 3;
                case RvmPrimitiveKind.RectangularTorus: return 4;
                case RvmPrimitiveKind.CircularTorus: return 3;
                case RvmPrimitiveKind.EllipticalDish: return 2;
                case RvmPrimitiveKind.SphericalDish: return 2;
                case RvmPrimitiveKind.Snout: return 9;
                case RvmPrimitiveKind.Cylinder: return 2;
                case RvmPrimitiveKind.Sphere: return 1;
                case RvmPrimitiveKind.Line: return 2;
                default: return -1;
            }
        }

        /// <summary>종류에 맞는 매개변수를 읽어 프리미티브를 만듭니다. 알 수 없는 종류면 null.</summary>
        public static RvmPrimitive Create(RvmPrimitiveKind kind, IPrimitiveSource s)
        {
            switch (kind)
            {
                case RvmPrimitiveKind.Pyramid:
                    return new RvmPyramid
                    {
                        Bottom = V2(s),
                        Top = V2(s),
                        Offset = V2(s),
                        Height = s.ReadFloat(),
                    };
                case RvmPrimitiveKind.Box:
                    return new RvmBox { Lengths = V3(s) };
                case RvmPrimitiveKind.RectangularTorus:
                    return new RvmRectangularTorus
                    {
                        InnerRadius = s.ReadFloat(),
                        OuterRadius = s.ReadFloat(),
                        Height = s.ReadFloat(),
                        Angle = s.ReadFloat(),
                    };
                case RvmPrimitiveKind.CircularTorus:
                    return new RvmCircularTorus { Offset = s.ReadFloat(), Radius = s.ReadFloat(), Angle = s.ReadFloat() };
                case RvmPrimitiveKind.EllipticalDish:
                    return new RvmEllipticalDish { BaseRadius = s.ReadFloat(), Height = s.ReadFloat() };
                case RvmPrimitiveKind.SphericalDish:
                    return new RvmSphericalDish { BaseRadius = s.ReadFloat(), Height = s.ReadFloat() };
                case RvmPrimitiveKind.Snout:
                    return new RvmSnout
                    {
                        RadiusBottom = s.ReadFloat(),
                        RadiusTop = s.ReadFloat(),
                        Height = s.ReadFloat(),
                        Offset = V2(s),
                        BottomShear = V2(s),
                        TopShear = V2(s),
                    };
                case RvmPrimitiveKind.Cylinder:
                    return new RvmCylinder { Radius = s.ReadFloat(), Height = s.ReadFloat() };
                case RvmPrimitiveKind.Sphere:
                    return new RvmSphere { Diameter = s.ReadFloat() };
                case RvmPrimitiveKind.Line:
                    return new RvmLine { A = s.ReadFloat(), B = s.ReadFloat() };
                case RvmPrimitiveKind.FacetGroup:
                    return FacetGroup(s);
                default:
                    return null;
            }
        }

        private static RvmFacetGroup FacetGroup(IPrimitiveSource s)
        {
            var fg = new RvmFacetGroup();
            uint polygons = s.ReadUInt();
            s.CheckCount(polygons, "polygon");
            for (uint p = 0; p < polygons; p++)
            {
                var poly = new RvmPolygon();
                uint contours = s.ReadUInt();
                s.CheckCount(contours, "contour");
                for (uint c = 0; c < contours; c++)
                {
                    var contour = new RvmContour();
                    uint vertices = s.ReadUInt();
                    s.CheckCount(vertices, "vertex");
                    for (uint v = 0; v < vertices; v++)
                    {
                        contour.Positions.Add(V3(s));
                        contour.Normals.Add(V3(s));
                    }
                    poly.Contours.Add(contour);
                }
                fg.Polygons.Add(poly);
            }
            return fg;
        }

        private static Vector2 V2(IPrimitiveSource s) => new Vector2(s.ReadFloat(), s.ReadFloat());

        private static Vector3 V3(IPrimitiveSource s)
        {
            float x = s.ReadFloat(), y = s.ReadFloat(), z = s.ReadFloat();
            return new Vector3(x, y, z);
        }
    }
}
