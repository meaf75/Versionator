using System.Threading.Tasks;
using UnityEditor;
using UnityEngine.UIElements;

namespace Versionator.Editor.Tabs
{
    public static class TabGitLocks
    {
        private static ListView listViewLocks;
        private static Label labelEmpty;
        private static Label labelSummary;
        private static Button buttonRefresh;
        private static Button buttonLockSelected;

        public static VisualElement RenderTemplate(VersionatorWindow versionatorWindow, VisualElement container)
        {
            var uiAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                $"{Versionator.GetPluginPath(versionatorWindow)}/Templates/TabGitLocks.uxml");
            var template = uiAsset.Instantiate();
            container.Add(template);

            RegisterElements(template);
            SetupTemplateElements();
            RefreshUI();

            if (Versionator.HasGitLfsInstalled() && !Versionator.isBusy)
                _ = RefreshAsync();

            return template;
        }

        private static void RegisterElements(VisualElement root)
        {
            buttonRefresh = root.Q<Button>("button-refresh-locks");
            buttonLockSelected = root.Q<Button>("button-lock-selected");
            labelSummary = root.Q<Label>("label-locks-summary");
            listViewLocks = root.Q<ListView>("list-view-locks");
            labelEmpty = root.Q<Label>("label-locks-empty");
        }

        private static void SetupTemplateElements()
        {
            buttonRefresh?.RegisterCallback<ClickEvent>(_ => OnClickRefresh());
            buttonLockSelected?.RegisterCallback<ClickEvent>(_ => OnClickLockSelectedAsset());

            if (listViewLocks != null)
            {
                listViewLocks.makeItem = VersionatorLockTemplate.MakeItem;
                listViewLocks.bindItem = (e, i) =>
                {
                    if (i < 0 || i >= Versionator.lfsLocks.Count)
                        return;

                    VersionatorLockTemplate.BindItem(e, Versionator.lfsLocks[i], Versionator.isBusy, OnClickUnlock);
                };
            }

            if (labelEmpty != null)
            {
                labelEmpty.text = Versionator.HasGitLfsInstalled()
                    ? "No active Git LFS locks.\nSelect an asset in Project window and click 'Lock Selected Asset'."
                    : "Git LFS is not installed on this machine.";
            }
        }

        private static void RefreshUI()
        {
            bool busy = Versionator.isBusy;
            bool hasLfs = Versionator.HasGitLfsInstalled();

            buttonRefresh?.SetEnabled(hasLfs && !busy);
            buttonLockSelected?.SetEnabled(hasLfs && !busy);

            int count = Versionator.lfsLocks?.Count ?? 0;
            if (labelSummary != null)
                labelSummary.text = $"{count} active {(count == 1 ? "lock" : "locks")}";

            if (labelEmpty != null)
                labelEmpty.EnableInClassList(VersionatorWindow.Classes.DisplayNoneClass, count > 0);

            if (listViewLocks != null)
            {
                listViewLocks.itemsSource = Versionator.lfsLocks;
                listViewLocks.Rebuild();
            }

            VersionatorWindow.UpdateHeaderSyncAndStatus();
        }

        private static async Task RefreshAsync()
        {
            await Versionator.RefreshLfsLocksAsync();
            RefreshUI();
        }

        private static async void OnClickRefresh()
        {
            await RefreshAsync();
        }

        private static async void OnClickLockSelectedAsset()
        {
            var selected = Selection.activeObject;
            if (selected == null)
            {
                Versionator.SetStatus("Select an asset (scene/prefab/texture) in Project window first.", true);
                VersionatorWindow.UpdateHeaderSyncAndStatus();
                return;
            }

            string assetPath = AssetDatabase.GetAssetPath(selected);
            if (string.IsNullOrEmpty(assetPath) || AssetDatabase.IsValidFolder(assetPath))
            {
                Versionator.SetStatus("Please select a single file (not a folder) to lock.", true);
                VersionatorWindow.UpdateHeaderSyncAndStatus();
                return;
            }

            await Versionator.LockFileAsync(assetPath);
            RefreshUI();
        }

        private static async void OnClickUnlock(GitLfsLock entry)
        {
            if (!entry.isMine)
            {
                bool confirm = EditorUtility.DisplayDialog(
                    "Force Unlock",
                    $"'{entry.path}' is locked by {entry.owner}.\n\nForce unlocking could cause a conflict. Continue?",
                    "Force Unlock",
                    "Cancel");
                if (!confirm)
                    return;
            }

            await Versionator.UnlockFileAsync(entry.path, !entry.isMine);
            RefreshUI();
        }
    }
}
