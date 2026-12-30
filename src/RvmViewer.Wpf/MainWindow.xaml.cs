using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using HelixToolkit.Wpf.SharpDX;
using RvmViewer.Wpf.ViewModels;

namespace RvmViewer.Wpf
{
    public partial class MainWindow : Window
    {
        private Point _mouseDownPosition;

        public MainWindow()
        {
            InitializeComponent();
            ConfigureViewportGestures();
            ViewModel = new MainViewModel();
            DataContext = ViewModel;

            ViewModel.ZoomExtentsRequested += (s, e) => Viewport.ZoomExtents(300);
            ViewModel.ZoomToRequested += (s, rect) => Viewport.ZoomExtents(rect, 300);

            // 속성 그리드를 Category 로 그룹화
            var view = CollectionViewSource.GetDefaultView(ViewModel.Properties);
            view.GroupDescriptions.Add(new PropertyGroupDescription("Category"));

            // 로그 자동 스크롤
            ((INotifyCollectionChanged)ViewModel.LogLines).CollectionChanged += (s, e) =>
            {
                if (e.Action == NotifyCollectionChangedAction.Add && LogList.Items.Count > 0)
                    LogList.ScrollIntoView(LogList.Items[LogList.Items.Count - 1]);
            };

            Closing += OnClosing;
            Loaded += (s, e) => Viewport_CameraChanged(Viewport, null);
        }

        public MainViewModel ViewModel { get; }

        private void OnClosing(object sender, CancelEventArgs e) => ViewModel.Dispose();

        // ------------------------------------------------------------------ 마우스/키보드 조작

        /// <summary>
        /// Helix 기본값(우클릭 회전, Shift+우클릭 이동 …)에는 휠 버튼 이동이 없어서
        /// CAD 프로그램에 익숙한 조작으로 다시 지정합니다.
        /// </summary>
        private void ConfigureViewportGestures()
        {
            Viewport.UseDefaultGestures = false; // 기본 바인딩 제거
            var b = Viewport.InputBindings;
            b.Clear();

            // 마우스
            b.Add(new MouseBinding(ViewportCommands.Rotate, new MouseGesture(MouseAction.RightClick)));
            b.Add(new MouseBinding(ViewportCommands.Pan, new MouseGesture(MouseAction.MiddleClick)));
            b.Add(new MouseBinding(ViewportCommands.Pan, new MouseGesture(MouseAction.RightClick, ModifierKeys.Shift)));
            b.Add(new MouseBinding(ViewportCommands.Zoom, new MouseGesture(MouseAction.RightClick, ModifierKeys.Control)));
            b.Add(new MouseBinding(ViewportCommands.ZoomRectangle, new MouseGesture(MouseAction.RightClick, ModifierKeys.Control | ModifierKeys.Shift)));
            b.Add(new MouseBinding(ViewportCommands.ZoomExtents, new MouseGesture(MouseAction.MiddleDoubleClick)));
            b.Add(new MouseBinding(ViewportCommands.SetTarget, new MouseGesture(MouseAction.RightDoubleClick, ModifierKeys.Control)));

            // 키보드 (F 는 '선택 보기'에 사용하므로 정면도는 메뉴/Ctrl+F 로)
            b.Add(Shortcut(ViewportCommands.TopView, Key.U));
            b.Add(Shortcut(ViewportCommands.BottomView, Key.D));
            b.Add(Shortcut(ViewportCommands.FrontView, Key.F, ModifierKeys.Control));
            b.Add(Shortcut(ViewportCommands.BackView, Key.B));
            b.Add(Shortcut(ViewportCommands.LeftView, Key.L));
            b.Add(Shortcut(ViewportCommands.RightView, Key.R));
            b.Add(Shortcut(ViewportCommands.ZoomExtents, Key.E, ModifierKeys.Control));
        }

        /// <summary>
        /// 키 바인딩 생성. new KeyBinding(cmd, key, modifiers) 는 내부에서 KeyGesture 를 만드는데,
        /// KeyGesture 는 수정자 없는 문자 키(U, D …)를 허용하지 않아 NotSupportedException 이 납니다.
        /// Key/Modifiers 속성을 직접 설정하면 이 검사를 거치지 않습니다 (Helix 기본 바인딩과 같은 방식).
        /// </summary>
        private void Viewport_CameraChanged(object sender, RoutedEventArgs e)
        {
            var cam = ViewModel?.Camera as HelixToolkit.Wpf.SharpDX.ProjectionCamera;
            if (cam == null) return;
            var look = cam.LookDirection;
            if (look.LengthSquared > 0)
            {
                look.Normalize();
                if (HeadLight.Direction != look) HeadLight.Direction = look;
                var back = -look;
                if (BackLight.Direction != back) BackLight.Direction = back;
            }
            ViewModel.UpdateClipPlanes();
        }

        private static KeyBinding Shortcut(ICommand command, Key key, ModifierKeys modifiers = ModifierKeys.None)
            => new KeyBinding { Command = command, Key = key, Modifiers = modifiers };

        // ------------------------------------------------------------------ 3D 선택

        private void Viewport_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _mouseDownPosition = e.GetPosition(Viewport);
        }

        private void Viewport_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var pos = e.GetPosition(Viewport);
            if ((pos - _mouseDownPosition).Length > 4) return; // 드래그는 선택으로 보지 않음

            var hits = Viewport.FindHits(pos);
            var hit = hits?.FirstOrDefault(h => h.IsValid && h.TriangleIndices != null);
            if (hit == null)
            {
                ViewModel.ClearSelectionCommand.Execute(null);
                return;
            }
            ViewModel.Pick(hit.ModelHit, hit.TriangleIndices.Item1);
        }

        // ------------------------------------------------------------------ 트리

        private void TreeViewItem_Selected(object sender, RoutedEventArgs e)
        {
            var item = e.OriginalSource as TreeViewItem;
            if (item != null)
            {
                item.BringIntoView();
                e.Handled = true;
            }
        }

        private void ModelTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ViewModel.ZoomSelectedCommand.Execute(null);
        }

        // ------------------------------------------------------------------ 끌어다 놓기

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = GetDroppedRvm(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private async void Window_Drop(object sender, DragEventArgs e)
        {
            string path = GetDroppedRvm(e);
            if (path != null) await ViewModel.LoadAsync(path);
        }

        private static string GetDroppedRvm(DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            return files?.FirstOrDefault(f => string.Equals(Path.GetExtension(f), ".rvm", StringComparison.OrdinalIgnoreCase));
        }
    }
}
