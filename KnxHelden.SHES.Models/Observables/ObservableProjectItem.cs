using KnxHelden.SHES.Models.Attributes;
using KnxHelden.SHES.Models.Entities;
using KnxHelden.SHES.Models.Strings;
using KnxHelden.SHES.Shared.Extensions;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace KnxHelden.SHES.Models.Observables
{
    public class ObservableProjectItem : ObservableBase<ProjectItem>, IStructureNode
    {
        #region --- Properties ---

        [Required(ErrorMessageResourceType = typeof(ValidationMessages), ErrorMessageResourceName = nameof(ValidationMessages.Required))]
        public string Name
        {
            get => entity.Name;
            set => SetProperty(entity.Name, value, entity, (u, n) => u.Name = n, true);
        }

        public string Icon => entity?.GetType().GetCustomAttributes(typeof(ProjectItemInfoAttribute), true)
            .OfType<ProjectItemInfoAttribute>().FirstOrDefault()?.Icon;

        public void ReplaceContainer(ProjectItem updated)
        {
            if (updated.Id != Id || updated is Device || entity is Device)
                throw new ArgumentException(nameof(updated));
            entity = updated;
            OnPropertyChanged(nameof(Icon));
        }

        private ObservableDevice _device;
        public ObservableDevice DeviceDetails => entity is Device device ? _device ??= new ObservableDevice(device) : null;

        public bool IsInactive => entity.EtsInactive;

        public string Description
        {
            get => entity.Description;
            set => SetProperty(entity.Description, value, entity, (u, n) => u.Description = n);
        }

        public string Comment
        {
            get => entity.Comment;
            set => SetProperty(entity.Comment, value, entity, (u, n) => u.Comment = n);
        }

        public ObservableCollection<ObservableProjectItem> Children = new();

        // Function leaves belong to the view only, never to the editable hierarchy.
        private ObservableCollection<IStructureNode> _treeChildren;
        public ObservableCollection<IStructureNode> TreeChildren
        {
            get
            {
                if (_treeChildren == null)
                {
                    _treeChildren = new(Children);
                    Children.CollectionChanged += (_, change) =>
                    {
                        if (change.OldItems != null)
                            foreach (ObservableProjectItem oldItem in change.OldItems)
                                _treeChildren.Remove(oldItem);
                        if (change.NewItems != null)
                        {
                            int index = change.NewStartingIndex;
                            foreach (ObservableProjectItem newItem in change.NewItems)
                                _treeChildren.Insert(index++, newItem);
                        }
                        if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                            while (_treeChildren.FirstOrDefault() is ObservableProjectItem)
                                _treeChildren.RemoveAt(0);
                    };
                }
                return _treeChildren;
            }
        }

        public void SetFunctions(System.Collections.Generic.IReadOnlyList<StructureFunction> functions)
        {
            if (TreeChildren.OfType<StructureFunction>().SequenceEqual(functions)) return;
            while (TreeChildren.Count > Children.Count)
                TreeChildren.RemoveAt(TreeChildren.Count - 1);
            foreach (var function in functions) TreeChildren.Add(function);
        }

        public ObservableProjectItem Parent
        {
            get => new(entity.Parent);
        }

        #endregion

        #region --- Constructors ---

        public ObservableProjectItem()
            : this(new ProjectItem())
        { }

        public ObservableProjectItem(ProjectItem projectItem)
            : base(projectItem)
        {
            if (projectItem != null)
            {
                this.Children.AddRange(projectItem.Children.Select(pi => new ObservableProjectItem(pi)));
            }
        }

        #endregion

        public override string ToString()
        {
            return $"{this.GetType().Name} ({this.Id}): {this.Name}";
        }
    }
}
