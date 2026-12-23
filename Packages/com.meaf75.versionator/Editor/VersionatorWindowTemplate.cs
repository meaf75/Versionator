using UnityEngine.UIElements;

namespace Versionator.Editor
{
    public static class VersionatorWindowTemplate
    {
        public static Label labelBranch;
        public static Label labelSyncBadge;
        public static Label labelStatusBar;
        public static Label labelBusyIndicator;
        public static VisualElement detachedBanner;
        public static Button buttonFixDetached;
        public static VisualElement tabContent;
        public static DropdownField dropdownBranches;
        public static Button refreshButton;
        public static Button[] tabs;

        public static void RegisterElements(VisualElement root)
        {
            labelBranch = root.Q<Label>("label-branch");
            labelSyncBadge = root.Q<Label>("label-sync-badge");
            labelStatusBar = root.Q<Label>("label-status-bar");
            labelBusyIndicator = root.Q<Label>("label-busy-indicator");
            detachedBanner = root.Q<VisualElement>("detached-banner");
            buttonFixDetached = root.Q<Button>("button-fix-detached");
            tabContent = root.Q<VisualElement>("tab-content");
            refreshButton = root.Q<Button>("button-refresh");
            dropdownBranches = root.Q<DropdownField>("dropdown-branches");

            tabs = new[]
            {
                root.Q<Button>("tab-changes"),
                root.Q<Button>("tab-commits"),
                root.Q<Button>("tab-locks")
            };
        }
    }
}
