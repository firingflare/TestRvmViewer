using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using RvmViewer.Core.Export;
using RvmViewer.Core.Geometry;
using RvmViewer.Core.Model;
using RvmViewer.Core.Parsing;

namespace RvmDump
{
    /// <summary>
    /// 사용법:
    ///   RvmDump &lt;file.rvm&gt; [--att file.att] [--obj out.obj] [--tree 3] [--encoding 949]
    ///   RvmDump --make-sample &lt;out.rvm&gt;
    /// 실제 RVM 파일을 외부로 보낼 수 없을 때, 이 출력(구조/통계/경고)만으로 문제를 진단하기 위한 도구입니다.
    /// </summary>
    internal static class Program
    {
        private static string[] _args;

        private static int Main(string[] args)
        {
            _args = args;
            if (args.Length == 0 || args[0] == "-h" || args[0] == "--help")
            {
                Console.WriteLine("RvmDump <file.rvm> [--att file.att] [--obj out.obj] [--tree depth] [--encoding 949|utf-8] [--matrix auto|rowmajor|columnmajor]");
                Console.WriteLine("RvmDump --make-sample <out.rvm>   (뷰어 동작 확인용 샘플 RVM/ATT 생성)");
                return 1;
            }

            if (args[0] == "--make-sample")
            {
                string outPath = args.Length > 1 ? args[1] : "sample.rvm";
                SampleModel.Write(outPath);
                Console.WriteLine("샘플 생성: " + outPath + ", " + Path.ChangeExtension(outPath, ".att"));
                return 0;
            }

            string rvmPath = args[0];
            string attPath = Arg("--att");
            string objPath = Arg("--obj");
            int treeDepth;
            if (!int.TryParse(Arg("--tree"), out treeDepth)) treeDepth = 2;
            var options = new RvmReaderOptions();
            string enc = Arg("--encoding");
            if (enc != null) options.Encoding = TextEncodings.Get(enc);
            string layout = Arg("--matrix");
            if (layout != null) options.TextMatrixLayout = (TextMatrixLayout)Enum.Parse(typeof(TextMatrixLayout), layout, true);

            if (attPath == null)
            {
                string guess = Path.ChangeExtension(rvmPath, ".att");
                if (File.Exists(guess)) attPath = guess;
            }

            var sw = Stopwatch.StartNew();
            RvmFile file;
            try
            {
                file = RvmReader.ReadFile(rvmPath, options);
            }
            catch (RvmFormatException ex)
            {
                Console.WriteLine("[파싱 실패] " + ex.Message);
                DumpBytes(rvmPath, ex.Offset);
                return 2;
            }
            long parseMs = sw.ElapsedMilliseconds;

            Console.WriteLine("== {0} ({1:N0} bytes, 파싱 {2:N0} ms)", Path.GetFileName(rvmPath), new FileInfo(rvmPath).Length, parseMs);
            Console.WriteLine("형식  " + file.Format);
            Console.WriteLine("HEAD  v{0}  info='{1}'  date='{2}'  user='{3}'  encoding='{4}'",
                file.Header.Version, file.Header.Info, file.Header.Date, file.Header.User, file.Header.Encoding);
            Console.WriteLine("MODL  v{0}  project='{1}'  name='{2}'", file.ModelVersion, file.ModelProject, file.ModelName);
            Console.WriteLine("청크 개수: " + string.Join(", ", file.ChunkCounts.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value.ToString("N0"))));
            Console.WriteLine("그룹 {0:N0}개, 루트 {1}개, 최대 깊이 {2}", file.AllGroups.Count, file.Roots.Count,
                file.AllGroups.Select(g => g.Depth).DefaultIfEmpty().Max());
            Console.WriteLine("CNTB 버전: " + string.Join(", ", file.AllGroups.GroupBy(g => g.Version).Select(g => "v" + g.Key + "=" + g.Count().ToString("N0"))));
            Console.WriteLine("PRIM 버전: " + string.Join(", ", file.AllPrimitives.GroupBy(p => p.Version).Select(g => "v" + g.Key + "=" + g.Count().ToString("N0"))));
            Console.WriteLine("재질 번호: " + string.Join(", ", file.AllGroups.Where(g => g.Primitives.Count > 0)
                .GroupBy(g => g.MaterialId).OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Count().ToString("N0"))));

            Vector3 min, max;
            SceneBuilder.ComputeBounds(file, out min, out max);
            Console.WriteLine("월드 범위: min=({0:F1}, {1:F1}, {2:F1})  max=({3:F1}, {4:F1}, {5:F1})  크기=({6:F1}, {7:F1}, {8:F1})",
                min.X, min.Y, min.Z, max.X, max.Y, max.Z, max.X - min.X, max.Y - min.Y, max.Z - min.Z);

            PrintWarnings("RVM 경고", file.Warnings);

            if (attPath != null)
            {
                sw.Restart();
                var att = AttReader.ReadFile(attPath, options.Encoding);
                var match = AttReader.Apply(att, file);
                Console.WriteLine();
                Console.WriteLine("== ATT {0}: 노드 {1:N0}개, 매칭 {2:N0} (이름만 {3:N0}), 미매칭 {4:N0}  ({5:N0} ms)",
                    Path.GetFileName(attPath), att.NodeCount, match.Matched, match.MatchedByNameOnly, match.Unmatched, sw.ElapsedMilliseconds);
                PrintWarnings("ATT 경고", att.Warnings);
                if (match.UnmatchedSamples.Count > 0)
                    Console.WriteLine("미매칭 예시: " + string.Join(" | ", match.UnmatchedSamples.Take(5)));
            }

            sw.Restart();
            var scene = SceneBuilder.Build(file);
            var st = scene.Stats;
            Console.WriteLine();
            Console.WriteLine("== 테셀레이션 ({0:N0} ms, 허용오차 {1:G4})", sw.ElapsedMilliseconds, scene.Tolerance);
            Console.WriteLine("프리미티브: " + string.Join(", ", st.PrimitivesByKind.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value.ToString("N0"))));
            Console.WriteLine("삼각형 {0:N0}, 정점 {1:N0}, 배치 {2}", st.Triangles, st.Vertices, scene.Batches.Count);
            Console.WriteLine("Line 생략 {0:N0}, 퇴화 {1:N0}, 구멍 있는 폴리곤 {2:N0}, 삼각분할 대체 {3:N0}",
                st.SkippedLines, st.DegeneratePrimitives, st.PolygonsWithHoles, st.TriangulationFallbacks);

            if (treeDepth > 0)
            {
                Console.WriteLine();
                Console.WriteLine("== 트리 (깊이 {0}까지)", treeDepth);
                foreach (var r in file.Roots) PrintTree(r, 0, treeDepth);
            }

            if (objPath != null)
            {
                ObjExporter.Write(scene, objPath);
                Console.WriteLine();
                Console.WriteLine("OBJ 저장: " + objPath);
            }
            return 0;
        }

        private static void PrintTree(RvmGroup g, int depth, int maxDepth)
        {
            string indent = new string(' ', depth * 2);
            Console.WriteLine("{0}{1}  [mat {2}, prim {3}, child {4}, attr {5}]",
                indent, g.Name, g.MaterialId, g.Primitives.Count, g.Children.Count, g.Attributes.Count);
            if (depth + 1 >= maxDepth) return;
            foreach (var c in g.Children.Take(20)) PrintTree(c, depth + 1, maxDepth);
            if (g.Children.Count > 20) Console.WriteLine("{0}  … 외 {1}개", indent, g.Children.Count - 20);
        }

        private static void PrintWarnings(string title, List<string> warnings)
        {
            if (warnings.Count == 0) return;
            Console.WriteLine();
            Console.WriteLine("{0} {1}개:", title, warnings.Count);
            foreach (var w in warnings.Take(30)) Console.WriteLine("  - " + w);
            if (warnings.Count > 30) Console.WriteLine("  … 외 {0}개", warnings.Count - 30);
        }

        /// <summary>문제 위치 앞뒤를 16진수로 출력 (형상 데이터 몇 바이트뿐이라 공유 부담이 적습니다).</summary>
        private static void DumpBytes(string path, long offset)
        {
            using (var fs = File.OpenRead(path))
            {
                long start = Math.Max(0, (offset & ~15L) - 64);
                fs.Position = start;
                var buf = new byte[160];
                int n = fs.Read(buf, 0, buf.Length);
                for (int i = 0; i < n; i += 16)
                {
                    var row = buf.Skip(i).Take(Math.Min(16, n - i)).ToArray();
                    string hex = string.Join(" ", row.Select(b => b.ToString("X2")));
                    string asc = new string(row.Select(b => b >= 32 && b < 127 ? (char)b : '.').ToArray());
                    Console.WriteLine("  {0:X8}  {1,-47}  {2}", start + i, hex, asc);
                }
            }
        }

        private static string Arg(string name)
        {
            int i = Array.IndexOf(_args, name);
            return i >= 0 && i + 1 < _args.Length ? _args[i + 1] : null;
        }
    }
}
