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
    public class ObservableProjectItem : ObservableBase<ProjectItem>
    {
        #region --- Properties ---

        [Required(ErrorMessageResourceType = typeof(ValidationMessages), ErrorMessageResourceName = nameof(ValidationMessages.Required))]
        public string Name
        {
            get => entity.Name;
            set => SetProperty(entity.Name, value, entity, (u, n) => u.Name = n, true);
        }

        private readonly string _icon;
        public string Icon
        {
            get => _icon;
        }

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
                if (projectItem.GetType().GetCustomAttributes(typeof(ProjectItemInfoAttribute), true).FirstOrDefault() is ProjectItemInfoAttribute attribute)
                {
                    this._icon = attribute.Icon;
                }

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
