using System.Collections.ObjectModel;
using RvmViewer.Core.Model;

namespace RvmViewer.Wpf.ViewModels;

/// <summary>
/// 트리 노드. 대형 모델(수십만 그룹)을 위해 자식 노드는 펼칠 때 생성합니다(lazy loading).
/// </summary>
public sealed class NodeViewModel : ObservableObject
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

    private bool _isExpanded;
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value) && value) EnsureChildren();
        }
    }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value) && value) _owner?.OnNodeSelected(this);
        }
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
