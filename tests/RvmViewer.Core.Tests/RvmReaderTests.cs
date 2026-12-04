using System;
using System.Linq;
using System.Numerics;
using RvmViewer.Core.Export;
using RvmViewer.Core.Geometry;
using RvmViewer.Core.Model;
using RvmViewer.Core.Parsing;
using Xunit;

namespace RvmViewer.Core.Tests
{
    public class RvmReaderTests
    {
        private static byte[] SampleFile()
        {
            var w = new RvmWriter().Head().Modl()
                .Cntb("/SITE")
                .Cntb("/ZONE", 5)
                .Prim(2, 10).F32(2, 4, 6)                // Box
                .Prim(8).F32(1, 5)                       // Cylinder r=1 h=5
                .Prim(9).F32(3)                          // Sphere d=3
                .Prim(7).F32(2, 1, 4, 0, 0, 0, 0, 0, 0)  // Snout
                .Prim(4).F32(5, 1, Compat.PI / 2)        // CircularTorus 90°
                .Prim(3).F32(4, 6, 2, Compat.PI)         // RectangularTorus 180°
                .Prim(5).F32(3, 1)                       // EllipticalDish
                .Prim(6).F32(3, 1)                       // SphericalDish
                .Prim(1).F32(2, 2, 1, 1, 0, 0, 3)        // Pyramid
                .Prim(10).F32(0, 1)                      // Line
                .Prim(11).U32(1).U32(1).U32(4)           // FacetGroup: 사각형 1개
                    .F32(0, 0, 0, 0, 0, 1).F32(1, 0, 0, 0, 0, 1).F32(1, 1, 0, 0, 0, 1).F32(0, 1, 0, 0, 0, 1)
                .Cnte()
                .Cntb("/EQUI", 7).Prim(2, chunk: "OBST").F32(1, 1, 1).Cnte()
                .Cnte()
                .End();
            return w.ToArray();
        }

        [Fact]
        public void Parses_hierarchy_and_all_primitive_kinds()
        {
            var file = new RvmReader().Read(SampleFile());

            Assert.Empty(file.Warnings);
            Assert.Equal("TESTMODEL", file.ModelName);
            Assert.Equal("Unicode UTF-8", file.Header.Encoding);
            Assert.Single(file.Roots);
            Assert.Equal("/SITE", file.Roots[0].Name);
            Assert.Equal(new[] { "/ZONE", "/EQUI" }, file.Roots[0].Children.Select(c => c.Name));
            Assert.Equal(3, file.AllGroups.Count);

            var zone = file.Roots[0].Children[0];
            Assert.Equal(5u, zone.MaterialId);
            Assert.Equal(11, zone.Primitives.Count);
            Assert.Equal(Enumerable.Range(1, 11).Select(i => (RvmPrimitiveKind)i).OrderBy(k => k),
                         zone.Primitives.Select(p => p.Kind).OrderBy(k => k));

            var box = Assert.IsType<RvmBox>(zone.Primitives[0]);
            Assert.Equal(new Vector3(2, 4, 6), box.Lengths);
            Assert.Equal(10f, box.Transform.M41);

            var fg = zone.Primitives.OfType<RvmFacetGroup>().Single();
            Assert.Equal(4, fg.Polygons[0].Contours[0].Positions.Count);

            Assert.Equal("OBST", file.Roots[0].Children[1].Primitives[0].ChunkId);
        }

        [Fact]
        public void Header_version1_without_encoding()
        {
            var data = new RvmWriter().Head(1).Modl().Cntb("/A").Prim(2).F32(1, 1, 1).Cnte().End().ToArray();
            var file = new RvmReader().Read(data);
            Assert.Empty(file.Warnings);
            Assert.Equal("", file.Header.Encoding);
            Assert.Single(file.AllGroups[0].Primitives);
        }

        [Fact]
        public void Resyncs_when_cntb_has_extra_fields()
        {
            // CNTB v3 처럼 뒤에 추가 필드가 붙은 경우
            var data = new RvmWriter().Head().Modl()
                .Cntb("/A", version: 3).U32(12345)
                .Prim(2).F32(1, 1, 1)
                .Cnte().End().ToArray();

            var file = new RvmReader().Read(data);
            Assert.Single(file.Warnings);
            Assert.Contains("4 바이트", file.Warnings[0]);
            Assert.Single(file.AllGroups[0].Primitives);
        }

        [Fact]
        public void Skips_unknown_chunk_with_warning()
        {
            var data = new RvmWriter().Head().Modl()
                .Chunk("XXXX").U32(1).U32(2).U32(3)
                .Cntb("/A").Prim(8).F32(1, 1).Cnte().End().ToArray();

            var file = new RvmReader().Read(data);
            Assert.Contains(file.Warnings, w => w.Contains("XXXX"));
            Assert.Single(file.AllGroups);
        }

        [Fact]
        public void Rejects_non_rvm()
        {
            Assert.Throws<RvmFormatException>(() => new RvmReader().Read(new byte[64]));
        }

        [Fact]
        public void Tessellates_and_maps_vertices_back_to_groups()
        {
            var file = new RvmReader().Read(SampleFile());
            var scene = SceneBuilder.Build(file);

            Assert.Equal(2, scene.Batches.Count); // material 5, 7
            Assert.Equal(1, scene.Stats.SkippedLines);
            Assert.Equal(0, scene.Stats.DegeneratePrimitives);
            Assert.True(scene.Stats.Triangles > 100);

            foreach (var b in scene.Batches)
            {
                var m = b.Mesh;
                Assert.Equal(m.Positions.Count, m.Normals.Count);
                Assert.All(m.Indices, i => Assert.InRange(i, 0, m.VertexCount - 1));
                Assert.All(m.Positions, p => Assert.True(Compat.IsFinite(p.X) && Compat.IsFinite(p.Y) && Compat.IsFinite(p.Z)));
            }

            var zoneBatch = scene.Batches.Single(b => b.Color == new ColorTable().Resolve(5));
            Assert.Equal(1, zoneBatch.FindGroup(0));
            Assert.Equal(1, zoneBatch.FindGroup(zoneBatch.Mesh.VertexCount - 1));

            // Box 는 tx=10 에 크기 2x4x6 → x 범위 9..11
            var box = SceneBuilder.BuildGroupMesh(file.AllGroups[1], scene.Tolerance, false);
            Assert.Contains(box.Positions, p => Math.Abs(p.X - 11f) < 1e-5f);
        }

        [Fact]
        public void Sample_model_round_trips()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rvmviewer_sample_test.rvm");
            SampleModel.Write(path);
            var file = RvmReader.ReadFile(path);
            Assert.Empty(file.Warnings);
            Assert.Equal(7, file.AllGroups.Count);

            var att = AttReader.ReadFile(System.IO.Path.ChangeExtension(path, ".att"), System.Text.Encoding.UTF8);
            var match = AttReader.Apply(att, file);
            Assert.Equal(7, match.Matched);

            var scene = SceneBuilder.Build(file);
            Assert.Equal(0, scene.Stats.DegeneratePrimitives);
        }
    }
}
