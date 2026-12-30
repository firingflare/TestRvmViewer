using System;
using System.Linq;
using System.Text;
using RvmViewer.Core.Export;
using RvmViewer.Core.Geometry;
using RvmViewer.Core.Model;
using RvmViewer.Core.Parsing;
using Xunit;

namespace RvmViewer.Core.Tests
{
    public class FormatTests
    {
        // TRIBON 텍스트 RVM 형식 (앞부분은 실제 파일 머리와 동일)
        private static string TextRvm(string boxMatrix, string cylMatrix) =>
            "HEAD\r\n" +
            "     1     1\r\n" +
            "TRIBON DESIGN\r\n" +
            "    \r\n" +
            "Date\r\n" +
            "UserId\r\n" +
            "MODL\r\n" +
            "     1     1\r\n" +
            "HULL\r\n" +
            "/Model\r\n" +
            "CNTB\r\n" +
            "     1     1\r\n" +
            "/ROOT\r\n" +
            "      0.00      0.00      0.00\r\n" +
            "     1\r\n" +
            "CNTB\r\n" +
            "     1     1\r\n" +
            "/BLOCK-01\r\n" +
            "      0.00      0.00      0.00\r\n" +
            "     5\r\n" +
            "PRIM\r\n" +
            "     1     1\r\n" +
            "     2\r\n" +
            boxMatrix +
            "     -1.0     -2.0     -3.0\r\n" +
            "      1.0      2.0      3.0\r\n" +
            "      2.0      4.0      6.0\r\n" +
            "PRIM\r\n" +
            "     1     1\r\n" +
            "     8\r\n" +
            cylMatrix +
            "     -1.0     -1.0     -2.5\r\n" +
            "      1.0      1.0      2.5\r\n" +
            "      1.0      5.0\r\n" +
            "CNTE\r\n" +
            "     1     1\r\n" +
            "CNTE\r\n" +
            "     1     1\r\n" +
            "END:\r\n" +
            "     1     1\r\n";

        // 상자: 이동 (10, 20, 30). 원기둥: Z 축을 X 축으로 눕힘 (90° 회전) + 이동 (0, 0, 100)
        private const string BoxRowMajor =
            "      1.0      0.0      0.0     10.0\r\n" +
            "      0.0      1.0      0.0     20.0\r\n" +
            "      0.0      0.0      1.0     30.0\r\n";

        private const string CylRowMajor = // 월드 = R·p + t, R 의 열 = (0,0,-1), (0,1,0), (1,0,0)
            "      0.0      0.0      1.0      0.0\r\n" +
            "      0.0      1.0      0.0      0.0\r\n" +
            "     -1.0      0.0      0.0    100.0\r\n";

        private const string BoxColumnMajor =
            "      1.0      0.0      0.0\r\n" +
            "      0.0      1.0      0.0\r\n" +
            "      0.0      0.0      1.0\r\n" +
            "     10.0     20.0     30.0\r\n";

        private const string CylColumnMajor =
            "      0.0      0.0     -1.0\r\n" +
            "      0.0      1.0      0.0\r\n" +
            "      1.0      0.0      0.0\r\n" +
            "      0.0      0.0    100.0\r\n";

        private static RvmFile ReadText(string text)
            => new RvmReader().Read(Encoding.ASCII.GetBytes(text), "test.rvm");

        [Fact]
        public void Detects_formats()
        {
            Assert.Equal(RvmFileFormat.BinaryBigEndian, RvmReader.DetectFormat(new RvmWriter().Head().ToArray()));
            Assert.Equal(RvmFileFormat.BinaryLittleEndian, RvmReader.DetectFormat(new RvmWriter(true).Head().ToArray()));
            Assert.Equal(RvmFileFormat.Text, RvmReader.DetectFormat(Encoding.ASCII.GetBytes(TextRvm(BoxRowMajor, CylRowMajor))));
            Assert.Equal(RvmFileFormat.Unknown, RvmReader.DetectFormat(new byte[32]));
        }

        [Fact]
        public void Reads_little_endian_binary()
        {
            var data = new RvmWriter(true).Head().Modl().Cntb("/A").Prim(2, 10).F32(2, 4, 6).Cnte().End().ToArray();
            var file = new RvmReader().Read(data);
            Assert.Equal(RvmFileFormat.BinaryLittleEndian, file.Format);
            Assert.Empty(file.Warnings);
            var box = Assert.IsType<RvmBox>(file.AllGroups[0].Primitives[0]);
            Assert.Equal(6f, box.Lengths.Z);
            Assert.Equal(10f, box.Transform.M41);
        }

        [Fact]
        public void Reads_tribon_text_rvm_header_and_hierarchy()
        {
            var file = ReadText(TextRvm(BoxRowMajor, CylRowMajor));

            Assert.Equal(RvmFileFormat.Text, file.Format);
            Assert.Equal("TRIBON DESIGN", file.Header.Info);
            Assert.Equal("Date", file.Header.Date);
            Assert.Equal("UserId", file.Header.User);
            Assert.Equal("HULL", file.ModelProject);
            Assert.Equal("/Model", file.ModelName);
            Assert.Single(file.Roots);
            Assert.Equal("/ROOT", file.Roots[0].Name);
            var block = file.Roots[0].Children.Single();
            Assert.Equal("/BLOCK-01", block.Name);
            Assert.Equal(5u, block.MaterialId);
            Assert.Equal(2, block.Primitives.Count);

            // 첫 줄은 요약 정보, 그 외 경고 없음
            Assert.Single(file.Warnings);
        }

        [Fact]
        public void Text_row_major_and_column_major_give_same_geometry()
        {
            var a = ReadText(TextRvm(BoxRowMajor, CylRowMajor));
            var b = ReadText(TextRvm(BoxColumnMajor, CylColumnMajor));

            for (int k = 0; k < 2; k++)
            {
                var pa = a.AllGroups[1].Primitives[k];
                var pb = b.AllGroups[1].Primitives[k];
                Assert.Equal(pa.Kind, pb.Kind);
                Assert.Equal(pa.Transform, pb.Transform);
            }

            var box = Assert.IsType<RvmBox>(a.AllGroups[1].Primitives[0]);
            Assert.Equal(new System.Numerics.Vector3(2, 4, 6), box.Lengths);
            Assert.Equal(10f, box.Transform.M41);
            Assert.Equal(20f, box.Transform.M42);
            Assert.Equal(30f, box.Transform.M43);

            // 원기둥 (r=1, h=5) 은 X 축 방향으로 누워 있어야 함 → 월드 X 범위 ±2.5
            var mesh = SceneBuilder.BuildGroupMesh(a.AllGroups[1], 0.01f, false);
            float minX = mesh.Positions.Min(p => p.X), maxZ = mesh.Positions.Max(p => p.Z);
            Assert.True(Math.Abs(minX + 2.5f) < 1e-3f, "minX=" + minX);
            Assert.True(Math.Abs(maxZ - 101f) < 0.02f, "maxZ=" + maxZ); // 다각형 근사 오차 허용
        }

        [Fact]
        public void FacetGroup_bad_normals_are_replaced_by_face_normal()
        {
            // XY 평면 사각형: 법선이 0, 뒤집힘, 면과 수직(잘못된 값)인 꼭짓점이 섞인 경우
            var c = new RvmContour();
            c.Positions.Add(new System.Numerics.Vector3(0, 0, 0));
            c.Positions.Add(new System.Numerics.Vector3(1, 0, 0));
            c.Positions.Add(new System.Numerics.Vector3(1, 1, 0));
            c.Positions.Add(new System.Numerics.Vector3(0, 1, 0));
            c.Normals.Add(System.Numerics.Vector3.Zero);
            c.Normals.Add(new System.Numerics.Vector3(0, 0, -1));
            c.Normals.Add(new System.Numerics.Vector3(1, 0, 0));
            c.Normals.Add(new System.Numerics.Vector3(0, 0, 1));
            var poly = new RvmPolygon();
            poly.Contours.Add(c);
            var fg = new RvmFacetGroup();
            fg.Polygons.Add(poly);

            var mb = new MeshBuilder();
            new Tessellator(new TessellationOptions { Tolerance = 0.01f }).Tessellate(fg, mb);

            Assert.Equal(4, mb.Normals.Count);
            foreach (var n in mb.Normals)
                Assert.True(Math.Abs(n.Z - 1f) < 1e-5f, "normal=" + n);
            Assert.Equal(6, mb.Indices.Count);
        }

        [Fact]
        public void Unknown_format_error_contains_hex_preview()
        {
            var ex = Assert.Throws<RvmFormatException>(() => new RvmReader().Read(Encoding.ASCII.GetBytes("HELLO WORLD, NOT AN RVM FILE....")));
            Assert.Contains("48 45 4C 4C 4F", ex.Message);
        }
    }
}
