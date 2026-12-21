using UnityEditor;
using UnityEngine;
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
            var root = new VisualElement();
            root.style.flexGrow = 1;

            // Toolbar
            var toolbar = new VisualElement();
            toolbar.AddToClassList("toolbar-row");

            var left = new VisualElement();
            left.AddToClassList("toolbar-left");

            buttonRefresh = new Button(OnClickRefresh) { text = "Refresh Locks" };
            buttonRefresh.AddToClassList("small-btn");

            buttonLockSelected = new Button(OnClickLockSelectedAsset) { text = "Lock Selected Asset" };
            buttonLockSelected.AddToClassList("small-btn");
            buttonLockSelected.tooltip = "Lock the currently selected asset in Unity's Project window via Git LFS";

            left.Add(buttonRefresh);
            left.Add(buttonLockSelected);

            labelSummary = new Label("0 active locks");
            labelSummary.AddToClassList("count-label");

            toolbar.Add(left);
            toolbar.Add(labelSummary);
            root.Add(toolbar);

            // List wrapper
            var wrapper = new VisualElement();
            wrapper.AddToClassList("list-wrapper");

            listViewLocks = new ListView
            {
                fixedItemHeight = 26,
                selectionType = SelectionType.Single,
                showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly
            };
            listViewLocks.AddToClassList("files-list");
            listViewLocks.makeItem = MakeLockRow;
            listViewLocks.bindItem = BindLockRow;

            labelEmpty = new Label(Versionator.HasGitLfsInstalled()
                ? "No active Git LFS locks.\nSelect an asset in Project window and click 'Lock Selected Asset'."
                : "Git LFS is not installed on this machine.");
            labelEmpty.AddToClassList("empty-state");

            wrapper.Add(listViewLocks);
            wrapper.Add(labelEmpty);
            root.Add(wrapper);

            container.Add(root);

            RefreshUI();
            if (Versionator.HasGitLfsInstalled() && !Versionator.isBusy)
                _ = RefreshAsync();

            return root;
        }

        private static VisualElement MakeLockRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.paddingLeft = 8;
            row.style.paddingRight = 6;
            row.style.height = 26;

            var left = new VisualElement();
            left.style.flexDirection = FlexDirection.Row;
            left.style.alignItems = Align.Center;
            left.style.flexShrink = 1;

            var badge = new Label("LOCKED") { name = "lock-badge" };
            badge.style.fontSize = 9;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.paddingLeft = 5;
            badge.style.paddingRight = 5;
            badge.style.paddingTop = 1;
            badge.style.paddingBottom = 1;
            badge.style.borderTopLeftRadius = 3;
            badge.style.borderTopRightRadius = 3;
            badge.style.borderBottomLeftRadius = 3;
            badge.style.borderBottomRightRadius = 3;
            badge.style.marginRight = 6;
            badge.style.color = Color.white;

            var pathLabel = new Label { name = "lock-path" };
            pathLabel.style.flexShrink = 1;
            pathLabel.style.unityTextAlign = TextAnchor.MiddleLeft;

            left.Add(badge);
            left.Add(pathLabel);

            var right = new VisualElement();
            right.style.flexDirection = FlexDirection.Row;
            right.style.alignItems = Align.Center;
            right.style.flexShrink = 0;

            var ownerLabel = new Label { name = "lock-owner" };
            ownerLabel.style.fontSize = 11;
            ownerLabel.style.color = new Color(0.78f, 0.78f, 0.78f);
            ownerLabel.style.marginRight = 8;

            var unlockBtn = new Button { name = "lock-unlock", text = "Unlock" };
            unlockBtn.AddToClassList("small-btn");

            right.Add(ownerLabel);
            right.Add(unlockBtn);

            row.Add(left);
            row.Add(right);
            return row;
        }

        private static void BindLockRow(VisualElement e, int index)
        {
            if (index < 0 || index >= Versionator.lfsLocks.Count)
                return;

            var entry = Versionator.lfsLocks[index];
            var badge = e.Q<Label>("lock-badge");
            var pathLabel = e.Q<Label>("lock-path");
            var ownerLabel = e.Q<Label>("lock-owner");
            var unlockBtn = e.Q<Button>("lock-unlock");

            badge.text = entry.isMine ? "YOU" : "LOCKED";
            badge.style.backgroundColor = entry.isMine
                ? new Color(0.18f, 0.56f, 0.30f)
                : new Color(0.80f, 0.48f, 0.10f);

            pathLabel.text = entry.path;
            pathLabel.tooltip = string.IsNullOrEmpty(entry.lockedAt) ? entry.path : $"{entry.path}\nLocked at: {entry.lockedAt}";
            ownerLabel.text = entry.owner;

            unlockBtn.text = entry.isMine ? "Unlock" : "Force Unlock";
            unlockBtn.SetEnabled(!Versionator.isBusy);

            // Clean old click handler safely using userData
            if (unlockBtn.userData is System.Action prev)
                unlockBtn.clicked -= prev;

            System.Action handler = () => OnClickUnlock(entry);
            unlockBtn.userData = handler;
            unlockBtn.clicked += handler;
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

        private static async System.Threading.Tasks.Task RefreshAsync()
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
