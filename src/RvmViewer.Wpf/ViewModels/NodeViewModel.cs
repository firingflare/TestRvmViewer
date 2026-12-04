using System.Collections.ObjectModel;
using RvmViewer.Core.Model;

namespace RvmViewer.Wpf.ViewModels
{
    /// <summary>
    /// 트리 노드. 대형 모델(수십만 그룹)을 위해 자식 노드는 펼칠 때 생성합니다(lazy loading).
    /// </summary>
    public sealed class NodeViewModel : ObservableObject
    {
        private static readonly NodeViewModel Placeholder = new NodeViewModel();
        private readonly MainViewModel _owner;
        private bool _childrenLoaded;
        private bool _isExpanded;
        private bool _isSelected;

        private NodeViewModel()
        {
            Group = new RvmGroup { Name = "…" };
        }

        public NodeViewModel(RvmGroup group, NodeViewModel parent, MainViewModel owner)
        {
            Group = group;
            Parent = parent;
            _owner = owner;
            if (group.Children.Count > 0) Children.Add(Placeholder);
        }

        public RvmGroup Group { get; }
        public NodeViewModel Parent { get; }
        public ObservableCollection<NodeViewModel> Children { get; } = new ObservableCollection<NodeViewModel>();

        public string DisplayName => Group.Children.Count > 0
            ? Group.Name + "  (" + Group.Children.Count.ToString("N0") + ")"
            : Group.Name;

        public bool HasGeometry => Group.Primitives.Count > 0;

        public bool IsExpanded
        {
            get { return _isExpanded; }
            set
            {
                if (SetProperty(ref _isExpanded, value) && value) EnsureChildren();
            }
        }

        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (SetProperty(ref _isSelected, value) && value && _owner != null) _owner.OnNodeSelected(this);
            }
        }

        public void EnsureChildren()
        {
            if (_childrenLoaded || _owner == null) return;
            _childrenLoaded = true;
            Children.Clear();
            foreach (var c in Group.Children)
                Children.Add(_owner.GetOrCreateNode(c, this));
        }
    }
}
