using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using HelixToolkit.Wpf.SharpDX;
using RvmViewer.Wpf.ViewModels;

namespace RvmViewer.Wpf;

public partial class MainWindow : Window
{
    private Point _mouseDownPosition;

    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new MainViewModel();
        DataContext = ViewModel;

        ViewModel.ZoomExtentsRequested += (_, _) => Viewport.ZoomExtents(300);
        ViewModel.ZoomToRequested += (_, rect) => Viewport.ZoomExtents(rect, 300);

        // 속성 그리드를 Category 로 그룹화
        var view = CollectionViewSource.GetDefaultView(ViewModel.Properties);
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(PropertyItem.Category)));

        // 로그 자동 스크롤
        ((INotifyCollectionChanged)ViewModel.LogLines).CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add && LogList.Items.Count > 0)
                LogList.ScrollIntoView(LogList.Items[^1]);
        };

        Closing += OnClosing;
    }

    public MainViewModel ViewModel { get; }

    private void OnClosing(object? sender, CancelEventArgs e) => ViewModel.Dispose();

    // ------------------------------------------------------------------ 3D 선택

    private void Viewport_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => _mouseDownPosition = e.GetPosition(Viewport);

    private void Viewport_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(Viewport);
        if ((pos - _mouseDownPosition).Length > 4) return; // 드래그는 선택으로 보지 않음

        var hits = Viewport.FindHits(pos);
        var hit = hits?.FirstOrDefault(h => h.IsValid && h.TriangleIndices is not null);
        if (hit is null)
        {
            ViewModel.ClearSelectionCommand.Execute(null);
            return;
        }
        ViewModel.Pick(hit.ModelHit, hit.TriangleIndices.Item1);
    }

    // ------------------------------------------------------------------ 트리

    private void TreeViewItem_Selected(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is TreeViewItem item)
        {
            item.BringIntoView();
            e.Handled = true;
        }
    }

    private void ModelTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        => ViewModel.ZoomSelectedCommand.Execute(null);

    // ------------------------------------------------------------------ 끌어다 놓기

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = GetDroppedRvm(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (GetDroppedRvm(e) is { } path) await ViewModel.LoadAsync(path);
    }

    private static string? GetDroppedRvm(DragEventArgs e)
        => e.Data.GetData(DataFormats.FileDrop) is string[] files
            ? files.FirstOrDefault(f => string.Equals(Path.GetExtension(f), ".rvm", StringComparison.OrdinalIgnoreCase))
            : null;
}
