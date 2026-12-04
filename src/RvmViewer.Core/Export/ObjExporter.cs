using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RvmViewer.Core.Geometry;

namespace RvmViewer.Core.Export
{
    /// <summary>테셀레이션 결과를 OBJ 로 내보냅니다 (다른 뷰어로 형상 검증용).</summary>
    public static class ObjExporter
    {
        public static void Write(SceneData scene, string path)
        {
            var ci = CultureInfo.InvariantCulture;
            string mtlPath = Path.ChangeExtension(path, ".mtl");
            var colors = new HashSet<uint>();

            using (var w = new StreamWriter(path, false, new UTF8Encoding(false), 1 << 20))
            {
                w.WriteLine("mtllib " + Path.GetFileName(mtlPath));
                int offset = 1;
                for (int b = 0; b < scene.Batches.Count; b++)
                {
                    var batch = scene.Batches[b];
                    var m = batch.Mesh;
                    colors.Add(batch.Color);
                    w.WriteLine("o batch_" + b);
                    w.WriteLine("usemtl c" + batch.Color.ToString("X6"));
                    foreach (var p in m.Positions) w.WriteLine(string.Format(ci, "v {0} {1} {2}", p.X, p.Y, p.Z));
                    foreach (var n in m.Normals) w.WriteLine(string.Format(ci, "vn {0:0.####} {1:0.####} {2:0.####}", n.X, n.Y, n.Z));
                    for (int i = 0; i < m.Indices.Count; i += 3)
                    {
                        int i1 = m.Indices[i] + offset, i2 = m.Indices[i + 1] + offset, i3 = m.Indices[i + 2] + offset;
                        w.WriteLine("f {0}//{0} {1}//{1} {2}//{2}", i1, i2, i3);
                    }
                    offset += m.VertexCount;
                }
            }

            using (var mw = new StreamWriter(mtlPath, false, new UTF8Encoding(false)))
            {
                foreach (var c in colors)
                {
                    mw.WriteLine("newmtl c" + c.ToString("X6"));
                    mw.WriteLine(string.Format(ci, "Kd {0:0.###} {1:0.###} {2:0.###}",
                        ((c >> 16) & 0xFF) / 255.0, ((c >> 8) & 0xFF) / 255.0, (c & 0xFF) / 255.0));
                }
            }
        }
    }
}
