using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media.Media3D;
using HelixToolkit.SharpDX.Core;
using HelixToolkit.Wpf.SharpDX;
using Microsoft.Win32;
using RvmViewer.Core.Geometry;
using RvmViewer.Core.Model;
using RvmViewer.Core.Parsing;
using RvmViewer.Wpf.Rendering;
using SharpDX;
using Camera = HelixToolkit.Wpf.SharpDX.Camera;
using Geometry3D = HelixToolkit.SharpDX.Core.Geometry3D;
using MeshGeometry3D = HelixToolkit.SharpDX.Core.MeshGeometry3D;
using PerspectiveCamera = HelixToolkit.Wpf.SharpDX.PerspectiveCamera;

namespace RvmViewer.Wpf.ViewModels;

public sealed record EncodingOption(string Name, string Code);
public sealed record QualityOption(string Name, float ToleranceRatio);

public sealed class MainViewModel : ObservableObject, IDisposable
{
    /// <summary>선택 하이라이트를 만들 최대 프리미티브 수 (상위 노드 선택 시 과부하 방지).</summary>
    private const int MaxHighlightPrimitives = 200_000;

    private readonly Dictionary<RvmGroup, NodeViewModel> _nodes = new();
    private readonly Dictionary<Element3D, MeshBatch> _batchByModel = new();
    private RvmFile? _file;
    private SceneData? _scene;
    private CancellationTokenSource? _highlightCts;
    private readonly string _logFile;

    public MainViewModel()
    {
        EffectsManager = new DefaultEffectsManager();
        Camera = new PerspectiveCamera
        {
            Position = new Point3D(10, -10, 10),
            LookDirection = new Vector3D(-10, 10, -10),
            UpDirection = new Vector3D(0, 0, 1),
            NearPlaneDistance = 0.1,
            FarPlaneDistance = 1e7,
        };

        HighlightMaterial = new PhongMaterial
        {
            DiffuseColor = new Color4(1f, 0.55f, 0f, 1f),
            EmissiveColor = new Color4(0.6f, 0.3f, 0f, 1f),
            AmbientColor = new Color4(0.3f, 0.15f, 0f, 1f),
        };

        string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RvmViewer", "logs");
        Directory.CreateDirectory(logDir);
        _logFile = Path.Combine(logDir, $"{DateTime.Now:yyyyMMdd}.log");

        OpenRvmCommand = new AsyncRelayCommand(OpenRvmAsync);
        OpenAttCommand = new AsyncRelayCommand(OpenAttAsync);
        ZoomExtentsCommand = new RelayCommand(ZoomExtents);
        ZoomSelectedCommand = new RelayCommand(ZoomSelected);
        ClearSelectionCommand = new RelayCommand(ClearSelection);
        CopyDiagnosticsCommand = new RelayCommand(CopyDiagnostics);
        OpenLogFolderCommand = new RelayCommand(OpenLogFolder);
        ExitCommand = new RelayCommand(Exit);

        SelectedEncoding = Encodings[0];
        SelectedQuality = Qualities[1];
        Log($"RvmViewer 시작 (.NET {Environment.Version}, {(Environment.Is64BitProcess ? "x64" : "x86")}), 로그: {_logFile}");
    }

    // ------------------------------------------------------------------ bindable state

    public IEffectsManager EffectsManager { get; }
    public Camera Camera { get; }
    public ObservableElement3DCollection SceneModels { get; } = new();
    public ObservableCollection<NodeViewModel> RootNodes { get; } = new();
    public ObservableCollection<PropertyItem> Properties { get; } = new();
    public ObservableCollection<string> LogLines { get; } = new();
    public PhongMaterial HighlightMaterial { get; }

    public IReadOnlyList<EncodingOption> Encodings { get; } = new[]
    {
        new EncodingOption("CP949 (한글)", "949"),
        new EncodingOption("UTF-8", "utf-8"),
        new EncodingOption("Latin-1", "iso-8859-1"),
    };

    public IReadOnlyList<QualityOption> Qualities { get; } = new[]
    {
        new QualityOption("낮음 (빠름)", 1e-4f),
        new QualityOption("보통", 2e-5f),
        new QualityOption("높음", 5e-6f),
    };


    private EncodingOption _selectedEncoding = null!;
    public EncodingOption SelectedEncoding { get => _selectedEncoding; set => SetProperty(ref _selectedEncoding, value); }

    private QualityOption _selectedQuality = null!;
    public QualityOption SelectedQuality { get => _selectedQuality; set => SetProperty(ref _selectedQuality, value); }

    private Geometry3D? _highlightGeometry;
    public Geometry3D? HighlightGeometry { get => _highlightGeometry; set => SetProperty(ref _highlightGeometry, value); }

    private NodeViewModel? _selectedNode;
    public NodeViewModel? SelectedNode { get => _selectedNode; set => SetProperty(ref _selectedNode, value); }

    private string _statusText = "RVM 파일을 열거나 창에 끌어다 놓으세요.";
    public string StatusText { get => _statusText; set => SetProperty(ref _statusText, value); }

    private string _title = "RVM Viewer";
    public string Title { get => _title; set => SetProperty(ref _title, value); }

    private bool _isBusy;
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }

    private double _progress;
    public double Progress { get => _progress; set => SetProperty(ref _progress, value); }

    /// <summary>뷰에 '전체 보기'를 요청합니다.</summary>
    public event EventHandler? ZoomExtentsRequested;

    /// <summary>뷰에 특정 범위로 카메라 이동을 요청합니다.</summary>
    public event EventHandler<Rect3D>? ZoomToRequested;

    // ------------------------------------------------------------------ commands

    public AsyncRelayCommand OpenRvmCommand { get; }
    public AsyncRelayCommand OpenAttCommand { get; }
    public RelayCommand ZoomExtentsCommand { get; }
    public RelayCommand ZoomSelectedCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public RelayCommand CopyDiagnosticsCommand { get; }
    public RelayCommand OpenLogFolderCommand { get; }
    public RelayCommand ExitCommand { get; }


    private async Task OpenRvmAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = "RVM 파일 열기",
            Filter = "RVM 파일 (*.rvm)|*.rvm|모든 파일 (*.*)|*.*",
        };
        if (dlg.ShowDialog() == true) await LoadAsync(dlg.FileName);
    }

    private async Task OpenAttAsync()
    {
        if (_file is null)
        {
            MessageBox.Show("먼저 RVM 파일을 여세요.", "RVM Viewer");
            return;
        }
        var dlg = new OpenFileDialog
        {
            Title = "속성(ATT) 파일 열기",
            Filter = "속성 파일 (*.att;*.txt)|*.att;*.txt|모든 파일 (*.*)|*.*",
        };
        if (dlg.ShowDialog() != true) return;

        IsBusy = true;
        try
        {
            var file = _file;
            var encoding = TextEncodings.Get(SelectedEncoding.Code);
            await Task.Run(() => ApplyAtt(file, dlg.FileName, encoding));
            if (SelectedNode is not null) UpdateProperties(SelectedNode.Group);
        }
        catch (Exception ex)
        {
            Log($"[오류] ATT 읽기 실패: {ex}");
            MessageBox.Show(ex.Message, "ATT 읽기 실패", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ZoomExtents() => ZoomExtentsRequested?.Invoke(this, EventArgs.Empty);

    private void ZoomSelected()
    {
        if (HighlightGeometry is MeshGeometry3D g && g.Positions?.Count > 0)
        {
            var b = g.Bound;
            ZoomToRequested?.Invoke(this, new Rect3D(b.Minimum.X, b.Minimum.Y, b.Minimum.Z,
                b.Maximum.X - b.Minimum.X, b.Maximum.Y - b.Minimum.Y, b.Maximum.Z - b.Minimum.Z));
        }
    }

    private void ClearSelection()
    {
        if (SelectedNode is not null) SelectedNode.IsSelected = false;
        SelectedNode = null;
        HighlightGeometry = null;
        Properties.Clear();
    }

    private void CopyDiagnostics()
    {
        var sb = new StringBuilder();
        sb.AppendLine("==== RvmViewer 진단 정보 ====");
        sb.AppendLine($"OS: {Environment.OSVersion}, .NET {Environment.Version}");
        foreach (var line in LogLines) sb.AppendLine(line);
        Clipboard.SetText(sb.ToString());
        StatusText = "진단 정보를 클립보드에 복사했습니다.";
    }

    private void OpenLogFolder()
    {
        Process.Start(new ProcessStartInfo { FileName = Path.GetDirectoryName(_logFile)!, UseShellExecute = true });
    }

    private void Exit() => Application.Current.Shutdown();

    // ------------------------------------------------------------------ loading

    private sealed record LoadResult(RvmFile File, SceneData Scene, List<(MeshBatch batch, MeshGeometry3D geometry)> Geometries);

    public async Task LoadAsync(string path)
    {
        if (IsBusy) return;
        IsBusy = true;
        Progress = 0;
        ClearScene();
        Log($"---- 열기: {path} ({new FileInfo(path).Length:N0} bytes)");
        StatusText = "읽는 중…";

        var encoding = TextEncodings.Get(SelectedEncoding.Code);
        float toleranceRatio = SelectedQuality.ToleranceRatio;
        var progress = new Progress<double>(p => Progress = p * 100);

        try
        {
            var result = await Task.Run(() => LoadCore(path, encoding, toleranceRatio, progress));
            ShowResult(path, result);
        }
        catch (RvmFormatException ex)
        {
            Log($"[오류] RVM 형식 오류: {ex.Message}");
            StatusText = "RVM 형식 오류 - 로그를 확인하세요.";
            MessageBox.Show($"{ex.Message}\n\n'진단 정보 복사'로 로그를 확인할 수 있습니다.", "RVM 읽기 실패",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            Log($"[오류] {ex}");
            StatusText = "읽기 실패 - 로그를 확인하세요.";
            MessageBox.Show(ex.Message, "읽기 실패", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
            Progress = 0;
        }
    }

    private LoadResult LoadCore(string path, Encoding encoding, float toleranceRatio, IProgress<double> progress)
    {
        var sw = Stopwatch.StartNew();
        var file = RvmReader.ReadFile(path, new RvmReaderOptions { Encoding = encoding });
        Log($"파싱 {sw.ElapsedMilliseconds:N0} ms - HEAD v{file.Header.Version} '{file.Header.Info}', MODL '{file.ModelName}'");
        Log("청크: " + string.Join(", ", file.ChunkCounts.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value:N0}")));
        Log($"그룹 {file.AllGroups.Count:N0}, 루트 {file.Roots.Count}, CNTB 버전 [{string.Join(",", file.AllGroups.Select(g => g.Version).Distinct())}], PRIM 버전 [{string.Join(",", file.AllPrimitives.Select(p => p.Version).Distinct())}]");
        foreach (var w in file.Warnings) Log("[경고] " + w);

        // 같은 이름의 .att 파일이 있으면 자동으로 읽습니다.
        foreach (var ext in new[] { ".att", ".ATT", ".txt" })
        {
            string attPath = Path.ChangeExtension(path, ext);
            if (File.Exists(attPath))
            {
                ApplyAtt(file, attPath, encoding);
                break;
            }
        }

        sw.Restart();
        var options = new SceneBuildOptions { AutoToleranceRatio = toleranceRatio };
        var scene = SceneBuilder.Build(file, options, new Progress<double>(p => progress.Report(p * 0.8)));
        var st = scene.Stats;
        Log($"테셀레이션 {sw.ElapsedMilliseconds:N0} ms - 삼각형 {st.Triangles:N0}, 정점 {st.Vertices:N0}, 배치 {scene.Batches.Count}, 허용오차 {scene.Tolerance:G4}");
        Log("프리미티브: " + string.Join(", ", st.PrimitivesByKind.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value:N0}")));
        if (st.DegeneratePrimitives + st.PolygonsWithHoles + st.TriangulationFallbacks + st.SkippedLines > 0)
            Log($"형상 참고: Line 생략 {st.SkippedLines:N0}, 퇴화 {st.DegeneratePrimitives:N0}, 구멍 폴리곤 {st.PolygonsWithHoles:N0}, 삼각분할 대체 {st.TriangulationFallbacks:N0}");

        sw.Restart();
        var geometries = new List<(MeshBatch, MeshGeometry3D)>(scene.Batches.Count);
        for (int i = 0; i < scene.Batches.Count; i++)
        {
            var batch = scene.Batches[i];
            geometries.Add((batch, GeometryConverter.ToGeometry(batch.Mesh)));
            batch.Mesh.Clear(); // GPU 용 사본만 남기고 메모리 해제 (선택은 정점 범위 표로 처리)
            progress.Report(0.8 + 0.2 * (i + 1) / scene.Batches.Count);
        }
        Log($"GPU 지오메트리 준비 {sw.ElapsedMilliseconds:N0} ms, 메모리 {GC.GetTotalMemory(false) / (1024 * 1024):N0} MB");

        return new LoadResult(file, scene, geometries);
    }

    private void ApplyAtt(RvmFile file, string attPath, Encoding encoding)
    {
        var sw = Stopwatch.StartNew();
        var att = AttReader.ReadFile(attPath, encoding);
        var match = AttReader.Apply(att, file);
        Log($"ATT '{Path.GetFileName(attPath)}' {sw.ElapsedMilliseconds:N0} ms - 노드 {att.NodeCount:N0}, 매칭 {match.Matched:N0} (이름만 {match.MatchedByNameOnly:N0}), 미매칭 {match.Unmatched:N0}");
        foreach (var w in att.Warnings.Take(20)) Log("[ATT 경고] " + w);
        if (match.UnmatchedSamples.Count > 0)
            Log("미매칭 예시: " + string.Join(" | ", match.UnmatchedSamples.Take(5).Select(s => s.Replace('\u001F', '/'))));
    }

    private void ShowResult(string path, LoadResult result)
    {
        _file = result.File;
        _scene = result.Scene;

        foreach (var (batch, geometry) in result.Geometries)
        {
            var model = new MeshGeometryModel3D
            {
                Geometry = geometry,
                Material = new PhongMaterial
                {
                    DiffuseColor = GeometryConverter.ToColor4(batch.Color),
                    AmbientColor = GeometryConverter.ToColor4(batch.Color) * 0.35f,
                    SpecularColor = new Color4(0.15f, 0.15f, 0.15f, 1f),
                    SpecularShininess = 30f,
                },
                // RVM 형상은 열린 면(디시 등)과 일관되지 않은 감김 방향이 섞여 있어 양면 렌더링
                CullMode = SharpDX.Direct3D11.CullMode.None,
            };
            _batchByModel[model] = batch;
            SceneModels.Add(model);
        }

        foreach (var root in _file.Roots) RootNodes.Add(GetOrCreateNode(root, null));
        if (RootNodes.Count == 1) RootNodes[0].IsExpanded = true;

        // 모델 크기에 맞춰 클리핑 평면 조정 (단위가 mm/m 어느 쪽이든 동작)
        float diag = (_scene.BoundsMax - _scene.BoundsMin).Length();
        if (diag > 0 && Camera is PerspectiveCamera pc)
        {
            pc.NearPlaneDistance = diag * 1e-4;
            pc.FarPlaneDistance = diag * 20;
        }

        Title = $"RVM Viewer - {Path.GetFileName(path)}";
        StatusText = $"{Path.GetFileName(path)} | 그룹 {_file.AllGroups.Count:N0} | 삼각형 {_scene.Stats.Triangles:N0} | 경고 {_file.Warnings.Count}";
        Log("표시 완료");
        ZoomExtentsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ClearScene()
    {
        _highlightCts?.Cancel();
        var old = SceneModels.ToList();
        SceneModels.Clear();
        foreach (var m in old) m.Dispose();
        _batchByModel.Clear();
        _nodes.Clear();
        RootNodes.Clear();
        Properties.Clear();
        HighlightGeometry = null;
        SelectedNode = null;
        _file = null;
        _scene = null;
        GC.Collect();
    }

    // ------------------------------------------------------------------ tree / selection

    internal NodeViewModel GetOrCreateNode(RvmGroup group, NodeViewModel? parent)
    {
        if (!_nodes.TryGetValue(group, out var node))
        {
            node = new NodeViewModel(group, parent, this);
            _nodes[group] = node;
        }
        return node;
    }

    /// <summary>3D 뷰에서 클릭한 결과를 트리 선택으로 연결합니다.</summary>
    public void Pick(object? modelHit, int vertexIndex)
    {
        if (_file is null || modelHit is not Element3D element || !_batchByModel.TryGetValue(element, out var batch))
            return;

        int groupIndex = batch.FindGroup(vertexIndex);
        if (groupIndex < 0 || groupIndex >= _file.AllGroups.Count) return;
        SelectGroup(_file.AllGroups[groupIndex]);
    }

    public void SelectGroup(RvmGroup group)
    {
        // 루트부터 경로상의 노드를 펼쳐 트리에 보이게 함
        var chain = new Stack<RvmGroup>();
        for (var g = group; g is not null; g = g.Parent) chain.Push(g);

        NodeViewModel? node = null;
        foreach (var g in chain)
        {
            node = GetOrCreateNode(g, node);
            if (g != group) node.IsExpanded = true;
        }
        if (node is null) return;
        if (node.IsSelected) OnNodeSelected(node);
        else node.IsSelected = true;
    }

    internal void OnNodeSelected(NodeViewModel node)
    {
        if (SelectedNode is not null && SelectedNode != node) SelectedNode.IsSelected = false;
        SelectedNode = node;
        UpdateProperties(node.Group);
        _ = UpdateHighlightAsync(node.Group);
    }

    private async Task UpdateHighlightAsync(RvmGroup group)
    {
        _highlightCts?.Cancel();
        var cts = _highlightCts = new CancellationTokenSource();
        HighlightGeometry = null;

        int primCount = group.SelfAndDescendants().Sum(g => g.Primitives.Count);
        if (primCount == 0) return;
        if (primCount > MaxHighlightPrimitives)
        {
            StatusText = $"'{group.Name}' 하위 프리미티브 {primCount:N0}개 - 하이라이트 생략 (상한 {MaxHighlightPrimitives:N0})";
            return;
        }

        float tol = _scene?.Tolerance ?? 0;
        var geometry = await Task.Run(() =>
        {
            var mesh = SceneBuilder.BuildGroupMesh(group, tol);
            return GeometryConverter.ToGeometry(mesh, buildOctree: false);
        });
        if (!cts.IsCancellationRequested) HighlightGeometry = geometry;
    }

    private void UpdateProperties(RvmGroup g)
    {
        Properties.Clear();
        const string info = "기본 정보";
        Properties.Add(new(info, "이름", g.Name));
        Properties.Add(new(info, "경로", g.FullPath));
        Properties.Add(new(info, "깊이", g.Depth.ToString()));
        Properties.Add(new(info, "재질 번호", g.MaterialId.ToString()));
        Properties.Add(new(info, "CNTB 버전", g.Version.ToString()));
        Properties.Add(new(info, "자식 그룹", g.Children.Count.ToString("N0")));
        Properties.Add(new(info, "프리미티브", g.Primitives.Count.ToString("N0")));
        Properties.Add(new(info, "하위 전체 프리미티브", g.SelfAndDescendants().Sum(x => x.Primitives.Count).ToString("N0")));

        foreach (var kind in g.Primitives.GroupBy(p => p.ChunkId == "PRIM" ? p.Kind.ToString() : $"{p.Kind} ({p.ChunkId})"))
            Properties.Add(new("프리미티브 구성", kind.Key, kind.Count().ToString("N0")));

        foreach (var kv in g.Attributes)
            Properties.Add(new("속성 (ATT)", kv.Key, kv.Value));
    }

    // ------------------------------------------------------------------ logging

    public void Log(string message)
    {
        string line = $"{DateTime.Now:HH:mm:ss.fff} {message}";
        try
        {
            File.AppendAllText(_logFile, line + Environment.NewLine);
        }
        catch
        {
            // 로그 파일 실패는 무시
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) AddLogLine(line);
        else dispatcher.BeginInvoke(() => AddLogLine(line));
    }

    private void AddLogLine(string line)
    {
        LogLines.Add(line);
        if (LogLines.Count > 2000) LogLines.RemoveAt(0);
    }

    public void Dispose()
    {
        ClearScene();
        (EffectsManager as IDisposable)?.Dispose();
    }
}
