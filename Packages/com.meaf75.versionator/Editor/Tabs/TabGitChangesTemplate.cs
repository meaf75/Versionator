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
        private static Button buttonAll;
        private static Button buttonNone;
        private static Button buttonPull;
        private static Button buttonFetch;
        private static Button buttonSave;
        private static Button buttonCommitSelected;
        private static Button buttonCommitAndPush;
        private static Button buttonPushCommits;

        private static TextField textFieldCommit;
        private static Label labelSelectedCount;
        private static Label labelEmptyState;

        private static ListView listViewContainer;

        private static bool isFocusedTextField;

        private static int commitsAhead;
        private static int commitsBehind;
        private static string branchUpstream = "";

        private const string TextfieldCommitId = "textfield-commit";

        public static VisualElement RenderTemplate(VersionatorWindow versionatorWindow, VisualElement container)
        {
            var uiAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                $"{Versionator.GetPluginPath(versionatorWindow)}/Templates/TabGitChanges.uxml");
            var template = uiAsset.Instantiate();
            container.Add(template);

            LoadData();
            RegisterElements(template);
            SetupTemplateElements(template);
            UpdateElementsBySelections();

            return template;
        }

        private static void LoadData()
        {
            // Always reset before parsing (fixes stale Pull/Push counts)
            commitsAhead = 0;
            commitsBehind = 0;
            branchUpstream = "";

            if (Versionator.isDetachedHead)
                return;

            var ab = Versionator.GetAheadBehind();
            commitsAhead = ab.ahead;
            commitsBehind = ab.behind;
            branchUpstream = ab.upstream;
        }

        private static void RegisterElements(VisualElement root)
        {
            textFieldCommit = root.Q<TextField>(TextfieldCommitId);
            labelSelectedCount = root.Q<Label>("label-selected-count");
            labelEmptyState = root.Q<Label>("label-empty-state");
            buttonAll = root.Q<Button>("button-all");
            buttonNone = root.Q<Button>("button-none");
            buttonSave = root.Q<Button>("button-save");
            buttonPushCommits = root.Q<Button>("button-push-staged");
            buttonCommitSelected = root.Q<Button>("button-commit");
            buttonCommitAndPush = root.Q<Button>("button-commit-push");
            buttonPull = root.Q<Button>("button-pull");
            buttonFetch = root.Q<Button>("button-fetch");
            listViewContainer = root.Q<ListView>("files-status-container");
        }

        private static void SetupTemplateElements(VisualElement container)
        {
            buttonAll?.RegisterCallback<ClickEvent>(_ => SelectAllListElements(true));
            buttonNone?.RegisterCallback<ClickEvent>(_ => SelectAllListElements(false));
            buttonSave?.RegisterCallback<ClickEvent>(_ => OnPressSaveAndRefresh());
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

            container.RegisterCallback<KeyDownEvent>(UpdateSelections, TrickleDown.TrickleDown);

            if (listViewContainer != null)
            {
                listViewContainer.fixedItemHeight = 23;
                listViewContainer.makeItem = FileStatusTemplate.MakeItem;
                listViewContainer.bindItem = (e, i) =>
                {
                    if (i < 0 || i >= Versionator.filesStatus.Count)
                        return;

                    FileStatusTemplate.BindProperties properties;
                    void Callback(ChangeEvent<bool> evt) => OnClickFileToggle(i);
                    void OnClickResolve(int idx)
                    {
                        if (idx >= 0 && idx < Versionator.filesStatus.Count)
                            OnClickResolveMergeError(Versionator.filesStatus[idx]);
                    }

                    properties.Target = e;
                    properties.Idx = i;
                    properties.gitFileStatus = Versionator.filesStatus[i];
                    properties.OnClickToogleFile = Callback;
                    properties.OnClickShowInExplorer = ShowInExplorer;
                    properties.OnClickPingFile = PingFile;
                    properties.OnClickRevertFiles = RevertFiles;
                    properties.OnClickResolveMergeError = OnClickResolve;

                    FileStatusTemplate.BindItem(properties);
                };
                listViewContainer.itemsSource = Versionator.filesStatus;
            }

            RefreshSyncButtons();
        }

        private static void RefreshSyncButtons()
        {
            if (buttonPull != null)
            {
                buttonPull.text = commitsBehind > 0 ? $"Pull ({commitsBehind})" : "Pull";
                buttonPull.tooltip = Versionator.isDetachedHead
                    ? "Switch to a local branch before pulling"
                    : commitsBehind > 0
                        ? $"{commitsBehind} {(commitsBehind == 1 ? "commit" : "commits")} behind {branchUpstream}"
                        : "Pull latest changes from remote";
                buttonPull.SetEnabled(!Versionator.isDetachedHead);
            }

            if (buttonPushCommits != null)
            {
                bool showPush = commitsAhead > 0 || (string.IsNullOrEmpty(branchUpstream) && !Versionator.isDetachedHead);
                buttonPushCommits.EnableInClassList(VersionatorWindow.Classes.DisplayNoneClass, !showPush);
                buttonPushCommits.text = commitsAhead > 0 ? $"Push ({commitsAhead})" : "Push";
                buttonPushCommits.tooltip = commitsAhead > 0
                    ? $"Push {commitsAhead} local {(commitsAhead == 1 ? "commit" : "commits")} to remote"
                    : "Publish branch to remote";
            }
        }

        private static void UpdateSelections(KeyDownEvent evt)
        {
            if (listViewContainer == null)
                return;

            var selectedIndices = listViewContainer.selectedIndices.ToArray();
            if (evt.keyCode != KeyCode.Space || isFocusedTextField || selectedIndices.Length == 0)
                return;

            var filesStatus = Versionator.filesStatus;
            if (selectedIndices.Length > 1)
            {
                int selectedCount = selectedIndices
                    .Where(idx => idx >= 0 && idx < filesStatus.Count)
                    .Count(idx => filesStatus[idx].isSelected);
                bool targetState = selectedCount != selectedIndices.Length;

                foreach (var idx in selectedIndices)
                {
                    if (idx < 0 || idx >= filesStatus.Count) continue;
                    var item = filesStatus[idx];
                    item.isSelected = targetState;
                    filesStatus[idx] = item;
                }
            }
            else
            {
                int idx = selectedIndices[0];
                if (idx >= 0 && idx < filesStatus.Count)
                {
                    var item = filesStatus[idx];
                    item.isSelected = !item.isSelected;
                    filesStatus[idx] = item;
                }
            }

            listViewContainer.RefreshItems();
            UpdateElementsBySelections();
        }

        private static void UpdateElementsBySelections()
        {
            var filesStatus = Versionator.filesStatus ?? new List<GitFileStatus>();
            int selectedCount = filesStatus.Count(f => f.isSelected);
            int totalCount = filesStatus.Count;

            string selWord = selectedCount == 1 ? "file" : "files";
            string totWord = totalCount == 1 ? "file" : "files";

            if (labelSelectedCount != null)
                labelSelectedCount.text = $"{selectedCount} {selWord} selected  •  {totalCount} {totWord} changed";

            if (labelEmptyState != null)
                labelEmptyState.EnableInClassList(VersionatorWindow.Classes.DisplayNoneClass, totalCount > 0);

            bool canCommit = selectedCount > 0 && !Versionator.isDetachedHead;
            buttonCommitSelected?.SetEnabled(canCommit);
            buttonCommitAndPush?.SetEnabled(canCommit);
            buttonAll?.SetEnabled(totalCount > 0);
            buttonNone?.SetEnabled(selectedCount > 0);

            RefreshSyncButtons();
        }

        private static void SelectAllListElements(bool select)
        {
            var filesStatus = Versionator.filesStatus;
            for (var i = 0; i < filesStatus.Count; i++)
            {
                var item = filesStatus[i];
                item.isSelected = select;
                filesStatus[i] = item;
            }

            listViewContainer?.RefreshItems();
            UpdateElementsBySelections();
        }

        public static string GetCommitMessage(VisualElement source)
        {
            if (source == null)
                return null;

            TextField txtField = source.Q<TextField>(TextfieldCommitId);
            return txtField?.value;
        }

        #region Git operations

        private static void OnPressSaveAndRefresh()
        {
            Versionator.SaveProject();
            Versionator.SetStatus("Saved scenes & assets.");
            RefreshTemplate();
        }

        private static void OnPressPull()
        {
            Versionator.PullCurrentBranch();
            RefreshTemplate();
        }

        private static void OnPressFetch()
        {
            Versionator.FetchAll();
            RefreshTemplate();
        }

        private static void OnPressCommitSelected(bool pushAfter)
        {
            if (Versionator.isDetachedHead)
            {
                EditorUtility.DisplayDialog("Detached HEAD", "Please switch to a local branch before committing.", "OK");
                return;
            }

            var filesSelected = Versionator.filesStatus.Where(f => f.isSelected).ToArray();
            if (filesSelected.Length == 0)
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

            if (pushAfter)
                Versionator.SaveProject();

            if (!Versionator.AddFilesToStage(filesSelected))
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
                Versionator.PushCommits();

            RefreshTemplate();
        }

        private static void PushCommits()
        {
            Versionator.PushCommits();
            RefreshTemplate();
        }

        private static void RefreshTemplate()
        {
            Versionator.RefreshFilesStatus();
            LoadData();
            if (listViewContainer != null)
            {
                listViewContainer.itemsSource = Versionator.filesStatus;
                listViewContainer.Rebuild();
            }
            UpdateElementsBySelections();
            VersionatorWindow.UpdateHeaderSyncAndStatus();
        }

        #endregion

        #region FileStatusTemplateCallbacks

        private static void OnClickFileToggle(int idx)
        {
            if (idx < 0 || idx >= Versionator.filesStatus.Count)
                return;

            var item = Versionator.filesStatus[idx];
            item.isSelected = !item.isSelected;
            Versionator.filesStatus[idx] = item;

            listViewContainer?.RefreshItem(idx);
            UpdateElementsBySelections();
        }

        private static void OnClickResolveMergeError(GitFileStatus gitFileStatus)
        {
            EditorUtility.OpenWithDefaultApp(gitFileStatus.GetFullPath());
            var asset = EditorGUIUtility.Load(gitFileStatus.path);
            if (asset != null)
                EditorGUIUtility.PingObject(asset);
        }

        private static void ShowInExplorer(int idx)
        {
            if (idx < 0 || idx >= Versionator.filesStatus.Count)
                return;

            EditorUtility.RevealInFinder(Versionator.filesStatus[idx].GetFullPath());
        }

        private static void PingFile(DropdownMenuAction aStatus)
        {
            var idx = (int)aStatus.userData;
            if (idx < 0 || idx >= Versionator.filesStatus.Count)
                return;

            var obj = EditorGUIUtility.Load(Versionator.filesStatus[idx].path);
            if (obj != null)
                EditorGUIUtility.PingObject(obj);
        }

        private static async void RevertFiles(DropdownMenuAction aStatus)
        {
            int selectedIdx = (int)aStatus.userData;
            var selectedIndices = listViewContainer != null
                ? listViewContainer.selectedIndices.Where(i => i >= 0 && i < Versionator.filesStatus.Count).ToList()
                : new List<int>();

            if (!selectedIndices.Contains(selectedIdx))
            {
                selectedIndices.Clear();
                if (selectedIdx >= 0 && selectedIdx < Versionator.filesStatus.Count)
                {
                    selectedIndices.Add(selectedIdx);
                    listViewContainer?.SetSelection(selectedIndices);
                    await Task.Yield();
                }
            }

            if (selectedIndices.Count == 0)
                return;

            var files = selectedIndices.Select(i => Versionator.filesStatus[i]).ToArray();
            string msg = $"Revert {files.Length} {(files.Length == 1 ? "file" : "files")}? Local changes will be lost:\n\n{string.Join("\n", files.Select(f => f.path))}";
            if (!EditorUtility.DisplayDialog("Revert files", msg, "Revert", "Cancel"))
                return;

            Versionator.RevertFiles(files);
            RefreshTemplate();
        }

        #endregion
    }
}
