using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using RvmViewer.Core.Model;

namespace RvmViewer.Core.Geometry
{
    /// <summary>
    /// 같은 색상의 그룹들을 하나로 합친 메시. draw call 을 줄이기 위한 단위입니다.
    /// 선택(picking)을 위해 정점 범위 → 그룹 인덱스 매핑을 함께 보관합니다.
    /// </summary>
    public sealed class MeshBatch
    {
        public MeshBatch(uint color)
        {
            Color = color;
        }

        public uint Color { get; }
        public MeshBuilder Mesh { get; } = new MeshBuilder();

        // 정점 시작 위치(오름차순)와 그 범위를 소유한 그룹 인덱스
        private readonly List<int> _rangeStart = new List<int>();
        private readonly List<int> _rangeGroup = new List<int>();

        internal void BeginGroup(int groupIndex)
        {
            int start = Mesh.VertexCount;
            if (_rangeStart.Count > 0 && _rangeStart[_rangeStart.Count - 1] == start)
            {
                _rangeGroup[_rangeGroup.Count - 1] = groupIndex; // 이전 그룹이 정점을 하나도 안 만든 경우 덮어쓰기
                return;
            }
            _rangeStart.Add(start);
            _rangeGroup.Add(groupIndex);
        }

        /// <summary>정점 인덱스 → 그 정점을 만든 그룹 인덱스 (없으면 -1).</summary>
        public int FindGroup(int vertexIndex)
        {
            int i = _rangeStart.BinarySearch(vertexIndex);
            if (i < 0) i = ~i - 1;
            return i >= 0 ? _rangeGroup[i] : -1;
        }

        public int RangeCount => _rangeStart.Count;
    }

    public sealed class SceneBuildOptions
    {
        public TessellationOptions Tessellation { get; set; } = new TessellationOptions();

        /// <summary>자동 허용오차 = 모델 대각선 길이 × 이 비율 (Tolerance 가 0 이하일 때).</summary>
        public float AutoToleranceRatio { get; set; } = 2e-5f;

        /// <summary>배치 하나의 최대 정점 수. 넘으면 같은 색상이라도 새 배치를 만듭니다.</summary>
        public int MaxVerticesPerBatch { get; set; } = 2000000;

        public bool IncludeObstructions { get; set; } = true;
        public bool IncludeInsulation { get; set; } = true;

        public ColorTable Colors { get; set; } = new ColorTable();
    }

    public sealed class SceneData
    {
        public List<MeshBatch> Batches { get; } = new List<MeshBatch>();
        public Vector3 BoundsMin { get; set; }
        public Vector3 BoundsMax { get; set; }
        public float Tolerance { get; set; }
        public TessellationStats Stats { get; set; } = new TessellationStats();
    }

    public static class SceneBuilder
    {
        /// <summary>프리미티브 로컬 bbox 를 월드로 변환해 모델 전체 범위를 구합니다.</summary>
        public static void ComputeBounds(RvmFile file, out Vector3 min, out Vector3 max)
        {
            min = new Vector3(float.MaxValue);
            max = new Vector3(float.MinValue);
            foreach (var p in file.AllPrimitives)
            {
                var a = p.LocalBoundsMin;
                var b = p.LocalBoundsMax;
                for (int i = 0; i < 8; i++)
                {
                    var c = new Vector3((i & 1) == 0 ? a.X : b.X, (i & 2) == 0 ? a.Y : b.Y, (i & 4) == 0 ? a.Z : b.Z);
                    var w = Vector3.Transform(c, p.Transform);
                    if (!Compat.IsFinite(w.X) || !Compat.IsFinite(w.Y) || !Compat.IsFinite(w.Z)) continue;
                    min = Vector3.Min(min, w);
                    max = Vector3.Max(max, w);
                }
            }
            if (min.X > max.X)
            {
                min = Vector3.Zero;
                max = Vector3.Zero;
            }
        }

        public static SceneData Build(RvmFile file, SceneBuildOptions options = null,
                                      IProgress<double> progress = null, CancellationToken ct = default(CancellationToken))
        {
            options = options ?? new SceneBuildOptions();
            var scene = new SceneData();

            Vector3 min, max;
            ComputeBounds(file, out min, out max);
            scene.BoundsMin = min;
            scene.BoundsMax = max;

            var tessOptions = new TessellationOptions
            {
                Tolerance = options.Tessellation.Tolerance,
                MinSegments = options.Tessellation.MinSegments,
                MaxSegments = options.Tessellation.MaxSegments,
            };
            if (tessOptions.Tolerance <= 0)
            {
                float diag = (max - min).Length();
                tessOptions.Tolerance = diag > 0 ? diag * options.AutoToleranceRatio : 0;
            }
            scene.Tolerance = tessOptions.Tolerance;

            var tess = new Tessellator(tessOptions);
            var current = new Dictionary<uint, MeshBatch>();

            int total = file.AllGroups.Count;
            for (int gi = 0; gi < total; gi++)
            {
                ct.ThrowIfCancellationRequested();
                if ((gi & 0x3FF) == 0) progress?.Report((double)gi / Math.Max(total, 1));

                var g = file.AllGroups[gi];
                if (g.Primitives.Count == 0) continue;

                uint color = options.Colors.Resolve(g.MaterialId, file);
                MeshBatch batch;
                if (!current.TryGetValue(color, out batch) || batch.Mesh.VertexCount > options.MaxVerticesPerBatch)
                {
                    batch = new MeshBatch(color);
                    current[color] = batch;
                    scene.Batches.Add(batch);
                }

                batch.BeginGroup(g.Index);
                foreach (var p in g.Primitives)
                {
                    if (!options.IncludeObstructions && p.ChunkId == "OBST") continue;
                    if (!options.IncludeInsulation && p.ChunkId == "INSU") continue;
                    tess.Tessellate(p, batch.Mesh);
                }
            }

            scene.Batches.RemoveAll(b => b.Mesh.VertexCount == 0);
            scene.Stats = tess.Stats;
            progress?.Report(1.0);
            return scene;
        }

        /// <summary>그룹(및 하위 그룹)만의 메시를 만듭니다. 선택 하이라이트·줌 용도.</summary>
        public static MeshBuilder BuildGroupMesh(RvmGroup group, float tolerance, bool includeDescendants = true)
        {
            var mb = new MeshBuilder();
            var tess = new Tessellator(new TessellationOptions { Tolerance = tolerance });
            var groups = includeDescendants ? group.SelfAndDescendants() : new[] { group };
            foreach (var g in groups)
            foreach (var p in g.Primitives)
                tess.Tessellate(p, mb);
            return mb;
        }
    }
}
