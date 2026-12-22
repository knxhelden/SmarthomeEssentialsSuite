using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;

namespace KnxHelden.SHES.Models.Entities
{
    public class ProjectItem : EntityBase
    {
        public string EtsSpaceKey { get; set; }
        public bool EtsInactive { get; set; }
        public Guid ProjectId { get; set; }
        public virtual Project Project { get; set; }

        [Required]
        public string Name { get; set; }

        public string Description { get; set; }

        public string Comment { get; set; }

        public Guid? ParentId { get; set; }

        public virtual ProjectItem Parent { get; set; }

        public virtual ICollection<ProjectItem> Children { get; set; } = new Collection<ProjectItem>();

        public override string ToString()
        {
            return $"{this.GetType().Name} ({this.Id}): {this.Name}";
        }
    }
}
