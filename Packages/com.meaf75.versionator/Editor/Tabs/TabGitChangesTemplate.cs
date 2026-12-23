using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Versionator.Editor.Tabs
{
    public static class TabGitChangesTemplate
    {
        private static readonly List<string> FilterOptions = new List<string>
        {
            "All",
            "Modified",
            "New",
            "Deleted",
            "Conflicts",
            "Scenes (.unity)",
            "Scripts (.cs)",
            "Prefabs (.prefab)"
        };

        private static Button buttonAll;
        private static Button buttonNone;
        private static Button buttonPull;
        private static Button buttonFetch;
        private static Button buttonSave;
        private static Button buttonStash;
        private static Button buttonPopStash;
        private static Button buttonUndoCommit;
        private static Button buttonCommitSelected;
        private static Button buttonCommitAndPush;
        private static Button buttonPushCommits;

        private static TextField textFieldCommit;
        private static TextField textFieldSearch;
        private static DropdownField dropdownFilter;
        private static Toggle toggleGroupMeta;

        private static Label labelSelectedCount;
        private static Label labelEmptyState;
        private static ListView listViewContainer;

        private static bool isFocusedTextField;

        private static int commitsAhead;
        private static int commitsBehind;
        private static int stashCount;
        private static string branchUpstream = "";

        private static string searchQuery = "";
        private static string activeFilter = "All";
        private static bool groupMeta = true;

        private static List<int> filteredSourceIndices = new List<int>();
        private static List<GitFileStatus> visibleItems = new List<GitFileStatus>();

        private const string TextfieldCommitId = "textfield-commit";

        public static VisualElement RenderTemplate(VersionatorWindow versionatorWindow, VisualElement container)
        {
            var uiAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                $"{Versionator.GetPluginPath(versionatorWindow)}/Templates/TabGitChanges.uxml");
            var template = uiAsset.Instantiate();
            container.Add(template);

            groupMeta = EditorPrefs.GetBool(Versionator.PREF_KEY_GROUP_META, true);

            LoadData();
            RegisterElements(template);
            SetupTemplateElements(template);
            RebuildFilteredList();
            UpdateElementsBySelections();

            return template;
        }

        private static void LoadData()
        {
            commitsAhead = 0;
            commitsBehind = 0;
            stashCount = 0;
            branchUpstream = "";

            if (Versionator.isDetachedHead)
                return;

            var ab = Versionator.GetAheadBehind();
            commitsAhead = ab.ahead;
            commitsBehind = ab.behind;
            branchUpstream = ab.upstream;
            stashCount = Versionator.GetStashCount();
        }

        private static void RegisterElements(VisualElement root)
        {
            textFieldCommit = root.Q<TextField>(TextfieldCommitId);
            textFieldSearch = root.Q<TextField>("textfield-search");
            dropdownFilter = root.Q<DropdownField>("dropdown-filter");
            toggleGroupMeta = root.Q<Toggle>("toggle-group-meta");

            labelSelectedCount = root.Q<Label>("label-selected-count");
            labelEmptyState = root.Q<Label>("label-empty-state");

            buttonAll = root.Q<Button>("button-all");
            buttonNone = root.Q<Button>("button-none");
            buttonSave = root.Q<Button>("button-save");
            buttonStash = root.Q<Button>("button-stash");
            buttonPopStash = root.Q<Button>("button-pop-stash");
            buttonUndoCommit = root.Q<Button>("button-undo-commit");
            buttonPushCommits = root.Q<Button>("button-push-staged");
            buttonCommitSelected = root.Q<Button>("button-commit");
            buttonCommitAndPush = root.Q<Button>("button-commit-push");
            buttonPull = root.Q<Button>("button-pull");
            buttonFetch = root.Q<Button>("button-fetch");
            listViewContainer = root.Q<ListView>("files-status-container");
        }

        private static void SetupTemplateElements(VisualElement container)
        {
            buttonAll?.RegisterCallback<ClickEvent>(_ => SelectVisibleElements(true));
            buttonNone?.RegisterCallback<ClickEvent>(_ => SelectVisibleElements(false));
            buttonSave?.RegisterCallback<ClickEvent>(_ => OnPressSaveAndRefresh());
            buttonStash?.RegisterCallback<ClickEvent>(_ => OnPressStash());
            buttonPopStash?.RegisterCallback<ClickEvent>(_ => OnPressPopStash());
            buttonUndoCommit?.RegisterCallback<ClickEvent>(_ => OnPressUndoLastCommit());
            buttonPull?.RegisterCallback<ClickEvent>(_ => OnPressPull());
            buttonFetch?.RegisterCallback<ClickEvent>(_ => OnPressFetch());
            buttonCommitSelected?.RegisterCallback<ClickEvent>(_ => OnPressCommitSelected(false));
            buttonCommitAndPush?.RegisterCallback<ClickEvent>(_ => OnPressCommitSelected(true));
            buttonPushCommits?.RegisterCallback<ClickEvent>(_ => PushCommits());

            if (textFieldCommit != null)
            {
                textFieldCommit.RegisterCallback<FocusInEvent>(_ => isFocusedTextField = true);
                textFieldCommit.RegisterCallback<FocusOutEvent>(_ => isFocusedTextField = false);
                textFieldCommit.RegisterCallback<KeyDownEvent>(evt =>
                {
                    if ((evt.ctrlKey || evt.commandKey) && (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter))
                    {
                        evt.StopPropagation();
                        OnPressCommitSelected(false);
                    }
                }, TrickleDown.TrickleDown);

                string savedDraft = PlayerPrefs.GetString(Versionator.PREF_KEY_COMMIT_MESSAGE, "");
                if (!string.IsNullOrEmpty(savedDraft))
                    textFieldCommit.SetValueWithoutNotify(savedDraft);
            }

            if (textFieldSearch != null)
            {
                textFieldSearch.SetValueWithoutNotify(searchQuery);
                textFieldSearch.RegisterCallback<FocusInEvent>(_ => isFocusedTextField = true);
                textFieldSearch.RegisterCallback<FocusOutEvent>(_ => isFocusedTextField = false);
                textFieldSearch.RegisterValueChangedCallback(evt =>
                {
                    searchQuery = evt.newValue ?? "";
                    RebuildFilteredList();
                    UpdateElementsBySelections();
                });
            }

            if (dropdownFilter != null)
            {
                dropdownFilter.choices = FilterOptions;
                if (!FilterOptions.Contains(activeFilter))
                    activeFilter = "All";
                dropdownFilter.SetValueWithoutNotify(activeFilter);
                dropdownFilter.RegisterValueChangedCallback(evt =>
                {
                    activeFilter = evt.newValue ?? "All";
                    RebuildFilteredList();
                    UpdateElementsBySelections();
                });
            }

            if (toggleGroupMeta != null)
            {
                toggleGroupMeta.SetValueWithoutNotify(groupMeta);
                toggleGroupMeta.RegisterValueChangedCallback(evt =>
                {
                    groupMeta = evt.newValue;
                    EditorPrefs.SetBool(Versionator.PREF_KEY_GROUP_META, groupMeta);
                    RebuildFilteredList();
                    UpdateElementsBySelections();
                });
            }

            container.RegisterCallback<KeyDownEvent>(UpdateSelections, TrickleDown.TrickleDown);

            if (listViewContainer != null)
            {
                listViewContainer.fixedItemHeight = 23;
                listViewContainer.makeItem = FileStatusTemplate.MakeItem;
                listViewContainer.bindItem = (e, visibleIdx) =>
                {
                    if (visibleIdx < 0 || visibleIdx >= filteredSourceIndices.Count)
                        return;

                    int sourceIdx = filteredSourceIndices[visibleIdx];
                    if (sourceIdx < 0 || sourceIdx >= Versionator.filesStatus.Count)
                        return;

                    FileStatusTemplate.BindProperties properties;
                    void Callback(ChangeEvent<bool> evt) => OnClickFileToggle(sourceIdx);
                    void OnClickResolve(int idx)
                    {
                        if (idx >= 0 && idx < Versionator.filesStatus.Count)
                            OnClickResolveMergeError(Versionator.filesStatus[idx]);
                    }

                    properties.Target = e;
                    properties.Idx = sourceIdx;
                    properties.gitFileStatus = Versionator.filesStatus[sourceIdx];
                    properties.OnClickToogleFile = Callback;
                    properties.OnClickShowInExplorer = ShowInExplorer;
                    properties.OnClickPingFile = PingFile;
                    properties.OnClickRevertFiles = RevertFiles;
                    properties.OnClickResolveMergeError = OnClickResolve;
                    properties.OnClickCopyPath = CopyPath;
                    properties.OnClickToggleLock = ToggleLock;

                    FileStatusTemplate.BindItem(properties);
                };
                listViewContainer.itemsSource = visibleItems;
            }

            Versionator.OnBusyStateChanged -= RefreshSyncButtons;
            Versionator.OnBusyStateChanged += RefreshSyncButtons;

            RefreshSyncButtons();
        }

        private static void RebuildFilteredList()
        {
            filteredSourceIndices.Clear();
            visibleItems.Clear();

            var all = Versionator.filesStatus ?? new List<GitFileStatus>();
            var presentPaths = new HashSet<string>(all.Select(f => f.path), StringComparer.OrdinalIgnoreCase);
            string query = (searchQuery ?? "").Trim();

            for (int i = 0; i < all.Count; i++)
            {
                var item = all[i];

                // Group .meta: hide redundant .meta row if its parent asset is also in the list
                if (groupMeta && item.path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                {
                    string parentPath = item.path.Substring(0, item.path.Length - 5);
                    if (presentPaths.Contains(parentPath))
                        continue;
                }

                if (!MatchesFilter(item, activeFilter))
                    continue;

                if (!string.IsNullOrEmpty(query) && item.path.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                filteredSourceIndices.Add(i);
                visibleItems.Add(item);
            }

            if (listViewContainer != null)
            {
                listViewContainer.itemsSource = visibleItems;
                listViewContainer.Rebuild();
            }
        }

        private static bool MatchesFilter(GitFileStatus item, string filter)
        {
            return filter switch
            {
                "Modified" => item.statusType == StatusType.MODIFIED,
                "New" => item.statusType == StatusType.NEW,
                "Deleted" => item.statusType == StatusType.DELETED,
                "Conflicts" => item.isMergeError,
                "Scenes (.unity)" => item.path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) || item.path.EndsWith(".unity.meta", StringComparison.OrdinalIgnoreCase),
                "Scripts (.cs)" => item.path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || item.path.EndsWith(".cs.meta", StringComparison.OrdinalIgnoreCase),
                "Prefabs (.prefab)" => item.path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) || item.path.EndsWith(".prefab.meta", StringComparison.OrdinalIgnoreCase),
                _ => true
            };
        }

        private static void RefreshSyncButtons()
        {
            bool busy = Versionator.isBusy;

            if (buttonPull != null)
            {
                buttonPull.text = commitsBehind > 0 ? $"Pull ({commitsBehind})" : "Pull";
                buttonPull.tooltip = Versionator.isDetachedHead
                    ? "Switch to a local branch before pulling"
                    : commitsBehind > 0
                        ? $"{commitsBehind} {(commitsBehind == 1 ? "commit" : "commits")} behind {branchUpstream}"
                        : "Pull latest changes from remote";
                buttonPull.SetEnabled(!Versionator.isDetachedHead && !busy);
            }

            if (buttonFetch != null)
                buttonFetch.SetEnabled(!busy);

            if (buttonPushCommits != null)
            {
                bool showPush = commitsAhead > 0 || (string.IsNullOrEmpty(branchUpstream) && !Versionator.isDetachedHead);
                buttonPushCommits.EnableInClassList(VersionatorWindow.Classes.DisplayNoneClass, !showPush);
                buttonPushCommits.text = commitsAhead > 0 ? $"Push ({commitsAhead})" : "Push";
                buttonPushCommits.tooltip = commitsAhead > 0
                    ? $"Push {commitsAhead} local {(commitsAhead == 1 ? "commit" : "commits")} to remote"
                    : "Publish branch to remote";
                buttonPushCommits.SetEnabled(!busy && !Versionator.isDetachedHead);
            }

            if (buttonUndoCommit != null)
            {
                bool canUndo = commitsAhead > 0 && !Versionator.isDetachedHead;
                buttonUndoCommit.EnableInClassList(VersionatorWindow.Classes.DisplayNoneClass, !canUndo);
                buttonUndoCommit.SetEnabled(canUndo && !busy);
            }

            if (buttonStash != null)
            {
                int total = Versionator.filesStatus?.Count ?? 0;
                buttonStash.SetEnabled(total > 0 && !busy);
            }

            if (buttonPopStash != null)
            {
                buttonPopStash.EnableInClassList(VersionatorWindow.Classes.DisplayNoneClass, stashCount == 0);
                buttonPopStash.text = $"Pop ({stashCount})";
                buttonPopStash.SetEnabled(stashCount > 0 && !busy);
            }

            bool hasSelected = visibleItems.Any(f => f.isSelected);
            buttonCommitSelected?.SetEnabled(hasSelected && !Versionator.isDetachedHead && !busy);
            buttonCommitAndPush?.SetEnabled(hasSelected && !Versionator.isDetachedHead && !busy);
        }

        private static void UpdateSelections(KeyDownEvent evt)
        {
            if (listViewContainer == null)
                return;

            var selectedRows = listViewContainer.selectedIndices.ToArray();
            if (evt.keyCode != KeyCode.Space || isFocusedTextField || selectedRows.Length == 0)
                return;

            var filesStatus = Versionator.filesStatus;
            var sourceIds = selectedRows
                .Where(r => r >= 0 && r < filteredSourceIndices.Count)
                .Select(r => filteredSourceIndices[r])
                .Where(id => id >= 0 && id < filesStatus.Count)
                .ToArray();

            if (sourceIds.Length == 0)
                return;

            if (sourceIds.Length > 1)
            {
                int checkedCount = sourceIds.Count(id => filesStatus[id].isSelected);
                bool targetState = checkedCount != sourceIds.Length;
                foreach (var id in sourceIds)
                {
                    var item = filesStatus[id];
                    item.isSelected = targetState;
                    filesStatus[id] = item;
                }
            }
            else
            {
                int id = sourceIds[0];
                var item = filesStatus[id];
                item.isSelected = !item.isSelected;
                filesStatus[id] = item;
            }

            RebuildFilteredList();
            UpdateElementsBySelections();
        }

        private static void UpdateElementsBySelections()
        {
            int visibleCount = visibleItems.Count;
            int totalCount = Versionator.filesStatus?.Count ?? 0;
            int selectedCount = visibleItems.Count(f => f.isSelected);

            string selWord = selectedCount == 1 ? "file" : "files";
            if (labelSelectedCount != null)
            {
                labelSelectedCount.text = visibleCount == totalCount
                    ? $"{selectedCount} {selWord} selected  •  {totalCount} changed"
                    : $"{selectedCount} selected  •  {visibleCount}/{totalCount} shown";
            }

            if (labelEmptyState != null)
            {
                labelEmptyState.EnableInClassList(VersionatorWindow.Classes.DisplayNoneClass, visibleCount > 0);
                labelEmptyState.text = totalCount == 0
                    ? "Working tree clean — no local changes."
                    : "No files match your current search/filter.";
            }

            buttonAll?.SetEnabled(visibleCount > 0 && !Versionator.isBusy);
            buttonNone?.SetEnabled(selectedCount > 0 && !Versionator.isBusy);
            RefreshSyncButtons();
        }

        private static void SelectVisibleElements(bool select)
        {
            var filesStatus = Versionator.filesStatus;
            foreach (int sourceIdx in filteredSourceIndices)
            {
                if (sourceIdx < 0 || sourceIdx >= filesStatus.Count)
                    continue;

                var item = filesStatus[sourceIdx];
                item.isSelected = select;
                filesStatus[sourceIdx] = item;
            }

            RebuildFilteredList();
            UpdateElementsBySelections();
        }

        public static string GetCommitMessage(VisualElement source)
        {
            if (source == null)
                return null;

            return source.Q<TextField>(TextfieldCommitId)?.value;
        }

        #region Git operations

        private static void OnPressSaveAndRefresh()
        {
            Versionator.SaveProject();
            Versionator.SetStatus("Saved scenes & assets.");
            RefreshTemplate();
        }

        private static async void OnPressPull()
        {
            if (Versionator.isBusy) return;
            await Versionator.PullCurrentBranchAsync();
            RefreshTemplate();
        }

        private static async void OnPressFetch()
        {
            if (Versionator.isBusy) return;
            await Versionator.FetchAllAsync();
            RefreshTemplate();
        }

        private static async void OnPressStash()
        {
            if (Versionator.isBusy) return;
            string note = textFieldCommit != null && !string.IsNullOrWhiteSpace(textFieldCommit.value)
                ? textFieldCommit.value.Trim()
                : $"WIP {DateTime.Now:yyyy-MM-dd HH:mm}";

            bool confirm = EditorUtility.DisplayDialog(
                "Stash Changes",
                $"Save all current changes (including untracked files) to stash as:\n\n\"{note}\"\n\nYour working tree will become clean.",
                "Stash",
                "Cancel");
            if (!confirm) return;

            if (await Versionator.StashSaveAsync(note) && textFieldCommit != null)
                textFieldCommit.SetValueWithoutNotify("");

            RefreshTemplate();
        }

        private static async void OnPressPopStash()
        {
            if (Versionator.isBusy) return;
            await Versionator.StashPopAsync();
            RefreshTemplate();
        }

        private static async void OnPressUndoLastCommit()
        {
            if (Versionator.isBusy) return;
            bool confirm = EditorUtility.DisplayDialog(
                "Undo Last Commit (soft)",
                "This undoes your latest unpushed commit.\n\nAll file changes remain intact in your Changes list.",
                "Undo Commit",
                "Cancel");
            if (!confirm) return;

            await Versionator.UndoLastCommitSoftAsync();
            RefreshTemplate();
        }

        private static async void OnPressCommitSelected(bool pushAfter)
        {
            if (Versionator.isBusy) return;

            if (Versionator.isDetachedHead)
            {
                EditorUtility.DisplayDialog("Detached HEAD", "Please switch to a local branch before committing.", "OK");
                return;
            }

            var visibleSelected = visibleItems.Where(f => f.isSelected).ToArray();
            if (visibleSelected.Length == 0)
            {
                Versionator.SetStatus("Select at least one file to commit.", true);
                VersionatorWindow.UpdateHeaderSyncAndStatus();
                return;
            }

            string commitMsg = textFieldCommit != null ? textFieldCommit.value : "";
            if (string.IsNullOrWhiteSpace(commitMsg))
            {
                Versionator.SetStatus("Write a commit message first.", true);
                VersionatorWindow.UpdateHeaderSyncAndStatus();
                textFieldCommit?.Focus();
                return;
            }

            // Auto-include sibling .meta files when Group .meta is enabled
            var filesToStage = Versionator.ExpandWithSiblingMeta(visibleSelected, groupMeta);

            if (pushAfter)
                Versionator.SaveProject();

            if (!Versionator.AddFilesToStage(filesToStage))
            {
                VersionatorWindow.UpdateHeaderSyncAndStatus();
                return;
            }

            if (!Versionator.CommitStagedFiles(commitMsg))
            {
                VersionatorWindow.UpdateHeaderSyncAndStatus();
                return;
            }

            if (textFieldCommit != null)
                textFieldCommit.SetValueWithoutNotify("");

            if (pushAfter)
                await Versionator.PushCommitsAsync();

            RefreshTemplate();
        }

        private static async void PushCommits()
        {
            if (Versionator.isBusy) return;
            await Versionator.PushCommitsAsync();
            RefreshTemplate();
        }

        private static void RefreshTemplate()
        {
            Versionator.RefreshFilesStatus();
            LoadData();
            RebuildFilteredList();
            UpdateElementsBySelections();
            VersionatorWindow.UpdateHeaderSyncAndStatus();
        }

        #endregion

        #region FileStatusTemplateCallbacks

        private static void OnClickFileToggle(int sourceIdx)
        {
            if (sourceIdx < 0 || sourceIdx >= Versionator.filesStatus.Count)
                return;

            var item = Versionator.filesStatus[sourceIdx];
            item.isSelected = !item.isSelected;
            Versionator.filesStatus[sourceIdx] = item;

            int visibleIdx = filteredSourceIndices.IndexOf(sourceIdx);
            if (visibleIdx >= 0 && visibleIdx < visibleItems.Count)
            {
                visibleItems[visibleIdx] = item;
                listViewContainer?.RefreshItem(visibleIdx);
            }

            UpdateElementsBySelections();
        }

        private static void OnClickResolveMergeError(GitFileStatus gitFileStatus)
        {
            EditorUtility.OpenWithDefaultApp(gitFileStatus.GetFullPath());
            var asset = EditorGUIUtility.Load(gitFileStatus.path);
            if (asset != null)
                EditorGUIUtility.PingObject(asset);
        }

        private static void ShowInExplorer(int sourceIdx)
        {
            if (sourceIdx < 0 || sourceIdx >= Versionator.filesStatus.Count)
                return;

            EditorUtility.RevealInFinder(Versionator.filesStatus[sourceIdx].GetFullPath());
        }

        private static void CopyPath(int sourceIdx)
        {
            if (sourceIdx < 0 || sourceIdx >= Versionator.filesStatus.Count)
                return;

            GUIUtility.systemCopyBuffer = Versionator.filesStatus[sourceIdx].path;
            Versionator.SetStatus($"Copied path: {Versionator.filesStatus[sourceIdx].path}");
            VersionatorWindow.UpdateHeaderSyncAndStatus();
        }

        private static async void ToggleLock(int sourceIdx)
        {
            if (Versionator.isBusy || sourceIdx < 0 || sourceIdx >= Versionator.filesStatus.Count)
                return;

            string path = Versionator.filesStatus[sourceIdx].path;
            if (Versionator.TryGetLock(path, out var existing))
            {
                if (!existing.isMine)
                {
                    bool force = EditorUtility.DisplayDialog(
                        "Force Unlock",
                        $"'{path}' is locked by {existing.owner}.\n\nForce unlocking could cause a conflict. Continue?",
                        "Force Unlock",
                        "Cancel");
                    if (!force) return;
                }

                await Versionator.UnlockFileAsync(path, !existing.isMine);
            }
            else
            {
                await Versionator.LockFileAsync(path);
            }

            RefreshTemplate();
        }

        private static void PingFile(DropdownMenuAction aStatus)
        {
            var sourceIdx = (int)aStatus.userData;
            if (sourceIdx < 0 || sourceIdx >= Versionator.filesStatus.Count)
                return;

            var obj = EditorGUIUtility.Load(Versionator.filesStatus[sourceIdx].path);
            if (obj != null)
                EditorGUIUtility.PingObject(obj);
        }

        private static async void RevertFiles(DropdownMenuAction aStatus)
        {
            int clickedSourceIdx = (int)aStatus.userData;
            var selectedSourceIds = new List<int>();

            if (listViewContainer != null)
            {
                foreach (int visIdx in listViewContainer.selectedIndices)
                {
                    if (visIdx >= 0 && visIdx < filteredSourceIndices.Count)
                        selectedSourceIds.Add(filteredSourceIndices[visIdx]);
                }
            }

            if (!selectedSourceIds.Contains(clickedSourceIdx))
            {
                selectedSourceIds.Clear();
                if (clickedSourceIdx >= 0 && clickedSourceIdx < Versionator.filesStatus.Count)
                {
                    selectedSourceIds.Add(clickedSourceIdx);
                    int visIdx = filteredSourceIndices.IndexOf(clickedSourceIdx);
                    if (visIdx >= 0)
                    {
                        listViewContainer?.SetSelection(new[] { visIdx });
                        await Task.Yield();
                    }
                }
            }

            if (selectedSourceIds.Count == 0)
                return;

            var files = selectedSourceIds.Select(i => Versionator.filesStatus[i]).ToArray();
            files = Versionator.ExpandWithSiblingMeta(files, groupMeta);

            string msg = $"Revert {files.Length} {(files.Length == 1 ? "file" : "files")}? Local changes will be lost:\n\n{string.Join("\n", files.Select(f => f.path))}";
            if (!EditorUtility.DisplayDialog("Revert files", msg, "Revert", "Cancel"))
                return;

            Versionator.RevertFiles(files);
            RefreshTemplate();
        }

        #endregion
    }
}
