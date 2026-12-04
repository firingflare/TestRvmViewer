using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RvmViewer.Core.Model;

namespace RvmViewer.Wpf.ViewModels;

/// <summary>
/// 트리 노드. 대형 모델(수십만 그룹)을 위해 자식 노드는 펼칠 때 생성합니다(lazy loading).
/// </summary>
public sealed partial class NodeViewModel : ObservableObject
{
    private static readonly NodeViewModel Placeholder = new();
    private readonly MainViewModel? _owner;
    private bool _childrenLoaded;

    private NodeViewModel()
    {
        Group = new RvmGroup { Name = "…" };
    }

    public NodeViewModel(RvmGroup group, NodeViewModel? parent, MainViewModel owner)
    {
        Group = group;
        Parent = parent;
        _owner = owner;
        if (group.Children.Count > 0) Children.Add(Placeholder);
    }

    public RvmGroup Group { get; }
    public NodeViewModel? Parent { get; }
    public ObservableCollection<NodeViewModel> Children { get; } = new();

    public string DisplayName => Group.Children.Count > 0
        ? $"{Group.Name}  ({Group.Children.Count:N0})"
        : Group.Name;

    public bool HasGeometry => Group.Primitives.Count > 0;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isSelected;

    partial void OnIsExpandedChanged(bool value)
    {
        if (value) EnsureChildren();
    }

    partial void OnIsSelectedChanged(bool value)
    {
        if (value) _owner?.OnNodeSelected(this);
    }

    public void EnsureChildren()
    {
        if (_childrenLoaded || _owner is null) return;
        _childrenLoaded = true;
        Children.Clear();
        foreach (var c in Group.Children)
            Children.Add(_owner.GetOrCreateNode(c, this));
    }
}
