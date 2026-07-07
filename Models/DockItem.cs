using System;
using System.Collections.Generic;

namespace deskdock.Models
{
    public enum DockItemType
    {
        File,
        Folder,
        Shortcut,
        WebUrl
    }

    public class DockItem
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty; // original target path
        public string? LinkPath { get; set; } // path of the .lnk/.url file in our DockRoot
        public DockItemType Type { get; set; }
        public string? IconPath { get; set; } // Path to cached favicon/logo, if any

        // Children for folder items (stored in JSON, supports nesting up to 10 levels)
        public List<DockItem>? Children { get; set; }

        // In-memory icon image for WPF UI binding (not serialized)
        [System.Text.Json.Serialization.JsonIgnore]
        public System.Windows.Media.ImageSource? Icon { get; set; }

        // Helper: get children safely
        [System.Text.Json.Serialization.JsonIgnore]
        public List<DockItem> SafeChildren => Children ??= new List<DockItem>();

        // Helper: is virtual folder (to preserve XAML bindings)
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsVirtualFolder => Type == DockItemType.Folder;
    }
}
