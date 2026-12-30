using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Media3D;
using HelixToolkit.Wpf.SharpDX;
using Microsoft.Win32;
using RvmViewer.Core.Geometry;
using RvmViewer.Core.Model;
using RvmViewer.Core.Parsing;
using RvmViewer.Wpf.Rendering;
using SharpDX;
using Camera = HelixToolkit.Wpf.SharpDX.Camera;
using Geometry3D = HelixToolkit.Wpf.SharpDX.Geometry3D;
using MeshGeometry3D = HelixToolkit.Wpf.SharpDX.MeshGeometry3D;
using PerspectiveCamera = HelixToolkit.Wpf.SharpDX.PerspectiveCamera;
using OrthographicCamera = HelixToolkit.Wpf.SharpDX.OrthographicCamera;
using ProjectionCamera = HelixToolkit.Wpf.SharpDX.ProjectionCamera;

namespace RvmViewer.Wpf.ViewModels
{
    public sealed class MainViewModel : ObservableObject, IDisposable
    {
        /// <summary>선택 하이라이트를 만들 최대 프리미티브 수 (상위 노드 선택 시 과부하 방지).</summary>
        private const int MaxHighlightPrimitives = 200000;

        private readonly Dictionary<RvmGroup, NodeViewModel> _nodes = new Dictionary<RvmGroup, NodeViewModel>();
        private readonly Dictionary<Element3D, MeshBatch> _batchByModel = new Dictionary<Element3D, MeshBatch>();
        private readonly string _logFile;
        private readonly object _logLock = new object();
        private RvmFile _file;
        private SceneData _scene;
        private CancellationTokenSource _highlightCts;

        private EncodingOption _selectedEncoding;
        private QualityOption _selectedQuality;
        private TextMatrixLayout _selectedMatrixLayout = TextMatrixLayout.Auto;
        private Geometry3D _highlightGeometry;
        private NodeViewModel _selectedNode;
        private string _statusText = "RVM 파일을 열거나 창에 끌어다 놓으세요.";
        private string _title = "RVM Viewer";
        private bool _isBusy;
        private double _progress;

        public MainViewModel()
        {
            EffectsManager = new DefaultEffectsManager();
            _camera = new PerspectiveCamera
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

            Encodings = new[]
            {
                new EncodingOption("CP949 (한글)", "949"),
                new EncodingOption("UTF-8", "utf-8"),
                new EncodingOption("Latin-1", "iso-8859-1"),
            };
            Qualities = new[]
            {
                new QualityOption("낮음 (빠름)", 1e-4f),
                new QualityOption("보통", 2e-5f),
                new QualityOption("높음", 5e-6f),
            };
            _selectedEncoding = Encodings[0];
            _selectedQuality = Qualities[1];

            OpenRvmCommand = new AsyncRelayCommand(OpenRvmAsync);
            OpenAttCommand = new AsyncRelayCommand(OpenAttAsync);
            ZoomExtentsCommand = new RelayCommand(ZoomExtents);
            ZoomSelectedCommand = new RelayCommand(ZoomSelected);
            ClearSelectionCommand = new RelayCommand(ClearSelection);
            ToggleProjectionCommand = new RelayCommand(() => IsOrthographic = !IsOrthographic);
            CopyDiagnosticsCommand = new RelayCommand(CopyDiagnostics);
            OpenLogFolderCommand = new RelayCommand(OpenLogFolder);
            ExitCommand = new RelayCommand(() => Application.Current.Shutdown());

            string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RvmViewer", "logs");
            Directory.CreateDirectory(logDir);
            _logFile = Path.Combine(logDir, DateTime.Now.ToString("yyyyMMdd") + ".log");

            Log(string.Format("RvmViewer 시작 (.NET Framework {0}, {1}), 로그: {2}",
                Environment.Version, Environment.Is64BitProcess ? "x64" : "x86", _logFile));
        }

        // ------------------------------------------------------------------ bindable state

        public IEffectsManager EffectsManager { get; }
        private Camera _camera;
        private bool _isOrthographic;

        public Camera Camera
        {
            get { return _camera; }
            private set { SetProperty(ref _camera, value); }
        }

        /// <summary>
        /// 직교 투영 여부. 원근 투영에서는 팬할 때 가까운/먼 부재가 다르게 움직여(시차)
        /// 회전하는 것처럼 보이므로, CAD 처럼 평행 이동을 원하면 직교 투영을 사용합니다.
        /// </summary>
        public bool IsOrthographic
        {
            get { return _isOrthographic; }
            set
            {
                if (SetProperty(ref _isOrthographic, value)) SwitchProjection(value);
            }
        }
        public ObservableElement3DCollection SceneModels { get; } = new ObservableElement3DCollection();
        public ObservableCollection<NodeViewModel> RootNodes { get; } = new ObservableCollection<NodeViewModel>();
        public ObservableCollection<PropertyItem> Properties { get; } = new ObservableCollection<PropertyItem>();
        public ObservableCollection<string> LogLines { get; } = new ObservableCollection<string>();
        public PhongMaterial HighlightMaterial { get; }
        public IReadOnlyList<EncodingOption> Encodings { get; }
        public IReadOnlyList<QualityOption> Qualities { get; }

        public IReadOnlyList<TextMatrixLayout> MatrixLayouts { get; } =
            new[] { TextMatrixLayout.Auto, TextMatrixLayout.RowMajor, TextMatrixLayout.ColumnMajor };

        /// <summary>텍스트 RVM 의 행렬 표기 방식. 형상 위치/방향이 엉뚱하면 바꾼 뒤 다시 여세요.</summary>
        public TextMatrixLayout SelectedMatrixLayout
        {
            get { return _selectedMatrixLayout; }
            set { SetProperty(ref _selectedMatrixLayout, value); }
        }

        public EncodingOption SelectedEncoding
        {
            get { return _selectedEncoding; }
            set { SetProperty(ref _selectedEncoding, value); }
        }

        public QualityOption SelectedQuality
        {
            get { return _selectedQuality; }
            set { SetProperty(ref _selectedQuality, value); }
        }

        public Geometry3D HighlightGeometry
        {
            get { return _highlightGeometry; }
            set { SetProperty(ref _highlightGeometry, value); }
        }

        public NodeViewModel SelectedNode
        {
            get { return _selectedNode; }
            set { SetProperty(ref _selectedNode, value); }
        }

        public string StatusText
        {
            get { return _statusText; }
            set { SetProperty(ref _statusText, value); }
        }

        public string Title
        {
            get { return _title; }
            set { SetProperty(ref _title, value); }
        }

        public bool IsBusy
        {
            get { return _isBusy; }
            set { SetProperty(ref _isBusy, value); }
        }

        public double Progress
        {
            get { return _progress; }
            set { SetProperty(ref _progress, value); }
        }

        /// <summary>뷰에 '전체 보기'를 요청합니다.</summary>
        public event EventHandler ZoomExtentsRequested;

        /// <summary>뷰에 특정 범위로 카메라 이동을 요청합니다.</summary>
        public event EventHandler<Rect3D> ZoomToRequested;

        // ------------------------------------------------------------------ commands

        public AsyncRelayCommand OpenRvmCommand { get; }
        public AsyncRelayCommand OpenAttCommand { get; }
        public RelayCommand ZoomExtentsCommand { get; }
        public RelayCommand ZoomSelectedCommand { get; }
        public RelayCommand ClearSelectionCommand { get; }
        public RelayCommand ToggleProjectionCommand { get; }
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
            if (_file == null)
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
                string path = dlg.FileName;
                await Task.Run(() => ApplyAtt(file, path, encoding));
                if (SelectedNode != null) UpdateProperties(SelectedNode.Group);
            }
            catch (Exception ex)
            {
                Log("[오류] ATT 읽기 실패: " + ex);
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
            var g = HighlightGeometry as MeshGeometry3D;
            if (g != null && g.Positions != null && g.Positions.Count > 0)
                ZoomToRequested?.Invoke(this, GeometryConverter.ToRect3D(g.Bound));
        }

        private void ClearSelection()
        {
            if (SelectedNode != null) SelectedNode.IsSelected = false;
            SelectedNode = null;
            HighlightGeometry = null;
            Properties.Clear();
        }

        private void CopyDiagnostics()
        {
            var sb = new StringBuilder();
            sb.AppendLine("==== RvmViewer 진단 정보 ====");
            sb.AppendLine("OS: " + Environment.OSVersion + ", CLR " + Environment.Version);
            foreach (var line in LogLines) sb.AppendLine(line);
            Clipboard.SetText(sb.ToString());
            StatusText = "진단 정보를 클립보드에 복사했습니다.";
        }

        private void OpenLogFolder()
        {
            Process.Start(new ProcessStartInfo { FileName = Path.GetDirectoryName(_logFile), UseShellExecute = true });
        }

        // ------------------------------------------------------------------ loading

        private sealed class LoadedBatch
        {
            public MeshBatch Batch;
            public MeshGeometry3D Geometry;
        }

        private sealed class LoadResult
        {
            public RvmFile File;
            public SceneData Scene;
            public List<LoadedBatch> Batches;
        }

        public async Task LoadAsync(string path)
        {
            if (IsBusy) return;
            IsBusy = true;
            Progress = 0;
            ClearScene();
            Log(string.Format("---- 열기: {0} ({1:N0} bytes)", path, new FileInfo(path).Length));
            StatusText = "읽는 중…";

            var encoding = TextEncodings.Get(SelectedEncoding.Code);
            float toleranceRatio = SelectedQuality.ToleranceRatio;
            var progress = new Progress<double>(p => Progress = p * 100);

            try
            {
                var layout = SelectedMatrixLayout;
            var result = await Task.Run(() => LoadCore(path, encoding, toleranceRatio, layout, progress));
                ShowResult(path, result);
            }
            catch (RvmFormatException ex)
            {
                Log("[오류] RVM 형식 오류: " + ex.Message);
                StatusText = "RVM 형식 오류 - 로그를 확인하세요.";
                MessageBox.Show(ex.Message + "\n\n'진단 정보 복사'로 로그를 확인할 수 있습니다.", "RVM 읽기 실패",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                Log("[오류] " + ex);
                StatusText = "읽기 실패 - 로그를 확인하세요.";
                MessageBox.Show(ex.Message, "읽기 실패", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsBusy = false;
                Progress = 0;
            }
        }

        private LoadResult LoadCore(string path, Encoding encoding, float toleranceRatio, TextMatrixLayout layout,
                                    IProgress<double> progress)
        {
            var sw = Stopwatch.StartNew();
            var file = RvmReader.ReadFile(path, new RvmReaderOptions { Encoding = encoding, TextMatrixLayout = layout });
            Log(string.Format("파싱 {0:N0} ms - 형식 {1}, HEAD v{2} '{3}', MODL '{4}' / '{5}'", sw.ElapsedMilliseconds,
                file.Format, file.Header.Version, file.Header.Info, file.ModelProject, file.ModelName));
            Log("청크: " + string.Join(", ", file.ChunkCounts.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value.ToString("N0"))));
            Log(string.Format("그룹 {0:N0}, 루트 {1}, CNTB 버전 [{2}], PRIM 버전 [{3}]",
                file.AllGroups.Count, file.Roots.Count,
                string.Join(",", file.AllGroups.Select(g => g.Version).Distinct()),
                string.Join(",", file.AllPrimitives.Select(p => p.Version).Distinct())));
            foreach (var w in file.Warnings) Log("[경고] " + w);

            // 같은 이름의 .att 파일이 있으면 자동으로 읽습니다. (Windows 는 대소문자 구분 없음)
            foreach (var ext in new[] { ".att", ".txt" })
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
            Log(string.Format("테셀레이션 {0:N0} ms - 삼각형 {1:N0}, 정점 {2:N0}, 배치 {3}, 허용오차 {4:G4}",
                sw.ElapsedMilliseconds, st.Triangles, st.Vertices, scene.Batches.Count, scene.Tolerance));
            Log("프리미티브: " + string.Join(", ", st.PrimitivesByKind.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value.ToString("N0"))));
            if (st.DegeneratePrimitives + st.PolygonsWithHoles + st.TriangulationFallbacks + st.SkippedLines > 0)
                Log(string.Format("형상 참고: Line 생략 {0:N0}, 퇴화 {1:N0}, 구멍 폴리곤 {2:N0}, 삼각분할 대체 {3:N0}",
                    st.SkippedLines, st.DegeneratePrimitives, st.PolygonsWithHoles, st.TriangulationFallbacks));

            sw.Restart();
            var batches = new List<LoadedBatch>(scene.Batches.Count);
            for (int i = 0; i < scene.Batches.Count; i++)
            {
                var batch = scene.Batches[i];
                batches.Add(new LoadedBatch { Batch = batch, Geometry = GeometryConverter.ToGeometry(batch.Mesh) });
                batch.Mesh.Clear(); // GPU 용 사본만 남기고 메모리 해제 (선택은 정점 범위 표로 처리)
                progress.Report(0.8 + 0.2 * (i + 1) / scene.Batches.Count);
            }
            Log(string.Format("GPU 지오메트리 준비 {0:N0} ms, 메모리 {1:N0} MB",
                sw.ElapsedMilliseconds, GC.GetTotalMemory(false) / (1024 * 1024)));

            return new LoadResult { File = file, Scene = scene, Batches = batches };
        }

        private void ApplyAtt(RvmFile file, string attPath, Encoding encoding)
        {
            var sw = Stopwatch.StartNew();
            var att = AttReader.ReadFile(attPath, encoding);
            var match = AttReader.Apply(att, file);
            Log(string.Format("ATT '{0}' {1:N0} ms - 노드 {2:N0}, 매칭 {3:N0} (이름만 {4:N0}), 미매칭 {5:N0}",
                Path.GetFileName(attPath), sw.ElapsedMilliseconds, att.NodeCount, match.Matched, match.MatchedByNameOnly, match.Unmatched));
            foreach (var w in att.Warnings.Take(20)) Log("[ATT 경고] " + w);
            if (match.UnmatchedSamples.Count > 0)
                Log("미매칭 예시: " + string.Join(" | ", match.UnmatchedSamples.Take(5)));
        }

        private void ShowResult(string path, LoadResult result)
        {
            _file = result.File;
            _scene = result.Scene;

            foreach (var item in result.Batches)
            {
                var color = GeometryConverter.ToColor4(item.Batch.Color);
                var model = new MeshGeometryModel3D
                {
                    Geometry = item.Geometry,
                    Material = new PhongMaterial
                    {
                        DiffuseColor = color,
                        AmbientColor = color * 0.35f,
                        SpecularColor = new Color4(0.15f, 0.15f, 0.15f, 1f),
                        SpecularShininess = 30f,
                    },
                    // RVM 형상은 열린 면(디시 등)과 일관되지 않은 감김 방향이 섞여 있어 양면 렌더링
                    CullMode = SharpDX.Direct3D11.CullMode.None,
                };
                _batchByModel[model] = item.Batch;
                SceneModels.Add(model);
            }

            foreach (var root in _file.Roots) RootNodes.Add(GetOrCreateNode(root, null));
            if (RootNodes.Count == 1) RootNodes[0].IsExpanded = true;

            // 클리핑 평면은 카메라가 움직일 때마다 UpdateClipPlanes()에서 다시 맞춥니다.
            var c = (_scene.BoundsMin + _scene.BoundsMax) * 0.5f;
            _sceneCenter = new Point3D(c.X, c.Y, c.Z);
            _sceneRadius = (_scene.BoundsMax - _scene.BoundsMin).Length() * 0.5;
            UpdateClipPlanes();

            Title = "RVM Viewer - " + Path.GetFileName(path);
            StatusText = string.Format("{0} | 그룹 {1:N0} | 삼각형 {2:N0} | 경고 {3}",
                Path.GetFileName(path), _file.AllGroups.Count, _scene.Stats.Triangles, _file.Warnings.Count);
            Log("표시 완료");
            ZoomExtentsRequested?.Invoke(this, EventArgs.Empty);
        }

        private Point3D _sceneCenter;
        private double _sceneRadius;

        /// <summary>
        /// 카메라 위치에 맞춰 near/far 평면을 조정합니다.
        /// 깊이 버퍼 정밀도는 near 값에 크게 좌우되므로, near가 지나치게 작으면 얇은 판재의
        /// 앞/뒷면이 번갈아 보이는 줄무늬(z-fighting)가 생깁니다. 모델 경계구에 꼭 맞게 잡습니다.
        /// </summary>
        public void UpdateClipPlanes()
        {
            var pc = Camera as ProjectionCamera;
            if (pc == null || !(_sceneRadius > 0)) return;

            double dist = (pc.Position - _sceneCenter).Length;
            double r = _sceneRadius * 1.05;
            double far = dist + r;
            // 모델 밖: 경계구 앞면까지, 모델 안: far의 1/5000 (24비트 깊이에서 수 mm 정밀도)
            // 직교 투영은 깊이 정밀도가 거리와 무관하게 일정하므로 같은 식을 써도 충분합니다.
            double near = Math.Max(dist - r, far / 5000.0);

            // 매 프레임 값을 바꾸면 CameraChanged가 연쇄 발생하므로 여유를 두고 범위를 벗어날 때만 갱신
            // (near는 잘리지 않게 작게, far는 넉넉하게)
            if (pc.NearPlaneDistance > near || pc.NearPlaneDistance < near * 0.7) pc.NearPlaneDistance = near * 0.85;
            if (pc.FarPlaneDistance < far || pc.FarPlaneDistance > far * 1.5) pc.FarPlaneDistance = far * 1.2;
        }

        private const double DefaultFieldOfView = 45.0;

        /// <summary>현재 보이는 범위를 유지하면서 원근 ↔ 직교 카메라를 교체합니다.</summary>
        private void SwitchProjection(bool orthographic)
        {
            var old = Camera as ProjectionCamera;
            if (old == null) return;

            var look = old.LookDirection;
            double dist = look.Length;
            if (!(dist > 0)) return;
            look /= dist;
            var target = old.Position + old.LookDirection;   // Helix: Target = Position + LookDirection
            double halfFov = DefaultFieldOfView * 0.5 * Math.PI / 180.0;

            ProjectionCamera cam;
            if (orthographic)
            {
                var pc = old as PerspectiveCamera;
                double fov = pc != null ? pc.FieldOfView : DefaultFieldOfView;
                double width = 2.0 * dist * Math.Tan(fov * 0.5 * Math.PI / 180.0);
                // 직교 투영에서는 거리가 화면 크기에 영향을 주지 않으므로 카메라를 모델 밖으로 물려
                // 앞쪽이 잘리지 않게 합니다.
                double camDist = Math.Max(dist, _sceneRadius * 2.5);
                cam = new OrthographicCamera { Width = width, Position = target - look * camDist, LookDirection = look * camDist };
            }
            else
            {
                var oc = old as OrthographicCamera;
                double width = oc != null ? oc.Width : dist * 2 * Math.Tan(halfFov);
                double camDist = width / (2.0 * Math.Tan(halfFov));
                cam = new PerspectiveCamera { FieldOfView = DefaultFieldOfView, Position = target - look * camDist, LookDirection = look * camDist };
            }
            cam.UpDirection = old.UpDirection;
            cam.NearPlaneDistance = old.NearPlaneDistance;
            cam.FarPlaneDistance = old.FarPlaneDistance;
            Camera = cam;
            UpdateClipPlanes();
            Log(orthographic ? "직교 투영으로 전환" : "원근 투영으로 전환");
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

        internal NodeViewModel GetOrCreateNode(RvmGroup group, NodeViewModel parent)
        {
            NodeViewModel node;
            if (!_nodes.TryGetValue(group, out node))
            {
                node = new NodeViewModel(group, parent, this);
                _nodes[group] = node;
            }
            return node;
        }

        /// <summary>3D 뷰에서 클릭한 결과를 트리 선택으로 연결합니다.</summary>
        public void Pick(object modelHit, int vertexIndex)
        {
            var element = modelHit as Element3D;
            MeshBatch batch;
            if (_file == null || element == null || !_batchByModel.TryGetValue(element, out batch))
                return;

            int groupIndex = batch.FindGroup(vertexIndex);
            if (groupIndex < 0 || groupIndex >= _file.AllGroups.Count) return;
            SelectGroup(_file.AllGroups[groupIndex]);
        }

        public void SelectGroup(RvmGroup group)
        {
            // 루트부터 경로상의 노드를 펼쳐 트리에 보이게 함
            var chain = new Stack<RvmGroup>();
            for (var g = group; g != null; g = g.Parent) chain.Push(g);

            NodeViewModel node = null;
            foreach (var g in chain)
            {
                node = GetOrCreateNode(g, node);
                if (g != group) node.IsExpanded = true;
            }
            if (node == null) return;
            if (node.IsSelected) OnNodeSelected(node);
            else node.IsSelected = true;
        }

        internal void OnNodeSelected(NodeViewModel node)
        {
            if (SelectedNode != null && SelectedNode != node) SelectedNode.IsSelected = false;
            SelectedNode = node;
            UpdateProperties(node.Group);
            var _ = UpdateHighlightAsync(node.Group);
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
                StatusText = string.Format("'{0}' 하위 프리미티브 {1:N0}개 - 하이라이트 생략 (상한 {2:N0})",
                    group.Name, primCount, MaxHighlightPrimitives);
                return;
            }

            float tol = _scene != null ? _scene.Tolerance : 0;
            try
            {
                var geometry = await Task.Run(() =>
                    GeometryConverter.ToGeometry(SceneBuilder.BuildGroupMesh(group, tol), false));
                if (!cts.IsCancellationRequested) HighlightGeometry = geometry;
            }
            catch (Exception ex)
            {
                Log("[오류] 하이라이트 생성 실패: " + ex.Message);
            }
        }

        private void UpdateProperties(RvmGroup g)
        {
            Properties.Clear();
            const string info = "기본 정보";
            Properties.Add(new PropertyItem(info, "이름", g.Name));
            Properties.Add(new PropertyItem(info, "경로", g.FullPath));
            Properties.Add(new PropertyItem(info, "깊이", g.Depth.ToString()));
            Properties.Add(new PropertyItem(info, "재질 번호", g.MaterialId.ToString()));
            Properties.Add(new PropertyItem(info, "CNTB 버전", g.Version.ToString()));
            Properties.Add(new PropertyItem(info, "자식 그룹", g.Children.Count.ToString("N0")));
            Properties.Add(new PropertyItem(info, "프리미티브", g.Primitives.Count.ToString("N0")));
            Properties.Add(new PropertyItem(info, "하위 전체 프리미티브",
                g.SelfAndDescendants().Sum(x => x.Primitives.Count).ToString("N0")));

            foreach (var kind in g.Primitives.GroupBy(p => p.ChunkId == "PRIM" ? p.Kind.ToString() : p.Kind + " (" + p.ChunkId + ")"))
                Properties.Add(new PropertyItem("프리미티브 구성", kind.Key, kind.Count().ToString("N0")));

            foreach (var kv in g.Attributes)
                Properties.Add(new PropertyItem("속성 (ATT)", kv.Key, kv.Value));
        }

        // ------------------------------------------------------------------ logging

        public void Log(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + message;
            try
            {
                lock (_logLock) File.AppendAllText(_logFile, line + Environment.NewLine);
            }
            catch
            {
                // 로그 파일 실패는 무시
            }

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null || dispatcher.CheckAccess()) AddLogLine(line);
            else dispatcher.InvokeAsync(() => AddLogLine(line));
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
}
