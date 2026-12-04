using System.Diagnostics;
using RvmViewer.Core.Export;
using RvmViewer.Core.Geometry;
using RvmViewer.Core.Model;
using RvmViewer.Core.Parsing;

// 사용법:
//   RvmDump <file.rvm> [--att file.att] [--obj out.obj] [--tree 3] [--encoding 949]
//   RvmDump --make-sample <out.rvm>
// 실제 RVM 파일을 외부로 보낼 수 없을 때, 이 출력(구조/통계/경고)만으로 문제를 진단하기 위한 도구입니다.

if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("RvmDump <file.rvm> [--att file.att] [--obj out.obj] [--tree depth] [--encoding 949|utf-8]");
    Console.WriteLine("RvmDump --make-sample <out.rvm>   (뷰어 동작 확인용 샘플 RVM/ATT 생성)");
    return 1;
}

if (args[0] == "--make-sample")
{
    string outPath = args.Length > 1 ? args[1] : "sample.rvm";
    SampleModel.Write(outPath);
    Console.WriteLine($"샘플 생성: {outPath}, {Path.ChangeExtension(outPath, ".att")}");
    return 0;
}

string rvmPath = args[0];
string? attPath = Arg("--att");
string? objPath = Arg("--obj");
int treeDepth = int.TryParse(Arg("--tree"), out int d) ? d : 2;
var options = new RvmReaderOptions();
if (Arg("--encoding") is { } enc) options.Encoding = TextEncodings.Get(enc);

if (attPath is null)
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
    Console.WriteLine($"[파싱 실패] {ex.Message}");
    DumpBytes(rvmPath, ex.Offset);
    return 2;
}
long parseMs = sw.ElapsedMilliseconds;

Console.WriteLine($"== {Path.GetFileName(rvmPath)} ({new FileInfo(rvmPath).Length:N0} bytes, 파싱 {parseMs:N0} ms)");
Console.WriteLine($"HEAD  v{file.Header.Version}  info='{file.Header.Info}'  date='{file.Header.Date}'  user='{file.Header.User}'  encoding='{file.Header.Encoding}'");
Console.WriteLine($"MODL  v{file.ModelVersion}  project='{file.ModelProject}'  name='{file.ModelName}'");
Console.WriteLine("청크 개수: " + string.Join(", ", file.ChunkCounts.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value:N0}")));
Console.WriteLine($"그룹 {file.AllGroups.Count:N0}개, 루트 {file.Roots.Count}개, 최대 깊이 {file.AllGroups.Select(g => g.Depth).DefaultIfEmpty().Max()}");
Console.WriteLine("CNTB 버전: " + string.Join(", ", file.AllGroups.GroupBy(g => g.Version).Select(g => $"v{g.Key}={g.Count():N0}")));
Console.WriteLine("PRIM 버전: " + string.Join(", ", file.AllPrimitives.GroupBy(p => p.Version).Select(g => $"v{g.Key}={g.Count():N0}")));
Console.WriteLine("재질 번호: " + string.Join(", ", file.AllGroups.Where(g => g.Primitives.Count > 0)
    .GroupBy(g => g.MaterialId).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count():N0}")));

var (min, max) = SceneBuilder.ComputeBounds(file);
Console.WriteLine($"월드 범위: min=({min.X:F1}, {min.Y:F1}, {min.Z:F1})  max=({max.X:F1}, {max.Y:F1}, {max.Z:F1})  크기=({max.X - min.X:F1}, {max.Y - min.Y:F1}, {max.Z - min.Z:F1})");

PrintWarnings("RVM 경고", file.Warnings);

if (attPath is not null)
{
    sw.Restart();
    var att = AttReader.ReadFile(attPath, options.Encoding);
    var match = AttReader.Apply(att, file);
    Console.WriteLine($"\n== ATT {Path.GetFileName(attPath)}: 노드 {att.NodeCount:N0}개, 매칭 {match.Matched:N0} (이름만 {match.MatchedByNameOnly:N0}), 미매칭 {match.Unmatched:N0}  ({sw.ElapsedMilliseconds:N0} ms)");
    PrintWarnings("ATT 경고", att.Warnings);
    if (match.UnmatchedSamples.Count > 0)
        Console.WriteLine("미매칭 예시: " + string.Join(" | ", match.UnmatchedSamples.Take(5).Select(s => s.Replace('\u001F', '/'))));
}

sw.Restart();
var scene = SceneBuilder.Build(file);
var st = scene.Stats;
Console.WriteLine($"\n== 테셀레이션 ({sw.ElapsedMilliseconds:N0} ms, 허용오차 {scene.Tolerance:G4})");
Console.WriteLine("프리미티브: " + string.Join(", ", st.PrimitivesByKind.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value:N0}")));
Console.WriteLine($"삼각형 {st.Triangles:N0}, 정점 {st.Vertices:N0}, 배치 {scene.Batches.Count}");
Console.WriteLine($"Line 생략 {st.SkippedLines:N0}, 퇴화 {st.DegeneratePrimitives:N0}, 구멍 있는 폴리곤 {st.PolygonsWithHoles:N0}, 삼각분할 대체 {st.TriangulationFallbacks:N0}");

if (treeDepth > 0)
{
    Console.WriteLine($"\n== 트리 (깊이 {treeDepth}까지)");
    foreach (var r in file.Roots) PrintTree(r, 0);
}

if (objPath is not null)
{
    ObjExporter.Write(scene, objPath);
    Console.WriteLine($"\nOBJ 저장: {objPath}");
}
return 0;

void PrintTree(RvmGroup g, int depth)
{
    Console.WriteLine($"{new string(' ', depth * 2)}{g.Name}  [mat {g.MaterialId}, prim {g.Primitives.Count}, child {g.Children.Count}, attr {g.Attributes.Count}]");
    if (depth + 1 >= treeDepth) return;
    foreach (var c in g.Children.Take(20)) PrintTree(c, depth + 1);
    if (g.Children.Count > 20) Console.WriteLine($"{new string(' ', (depth + 1) * 2)}… 외 {g.Children.Count - 20}개");
}

void PrintWarnings(string title, List<string> warnings)
{
    if (warnings.Count == 0) return;
    Console.WriteLine($"\n{title} {warnings.Count}개:");
    foreach (var w in warnings.Take(30)) Console.WriteLine("  - " + w);
    if (warnings.Count > 30) Console.WriteLine($"  … 외 {warnings.Count - 30}개");
}

static void DumpBytes(string path, long offset)
{
    // 문제 위치 앞뒤를 16진수로 출력 (형상 데이터 몇 바이트뿐이라 공유 부담이 적습니다)
    using var fs = File.OpenRead(path);
    long start = Math.Max(0, (offset & ~15L) - 64);
    fs.Position = start;
    var buf = new byte[160];
    int n = fs.Read(buf, 0, buf.Length);
    for (int i = 0; i < n; i += 16)
    {
        var row = buf.AsSpan(i, Math.Min(16, n - i));
        string hex = string.Join(" ", row.ToArray().Select(b => b.ToString("X2")));
        string asc = new(row.ToArray().Select(b => b is >= 32 and < 127 ? (char)b : '.').ToArray());
        Console.WriteLine($"  {start + i:X8}  {hex,-47}  {asc}");
    }
}

string? Arg(string name)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}
