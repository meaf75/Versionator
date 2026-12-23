using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Versionator.Editor.Tabs;

namespace Versionator.Editor
{
    public class VersionatorWindow : EditorWindow, IHasCustomMenu
    {
        public static class Classes
        {
            public const string SelectedTabClass = "selected-tab";
            public const string DisplayNoneClass = "display-none";
            public const string FullHeightClass = "full-height";
            public const string StatusErrorClass = "status-error";
            public const string StatusOkClass = "status-ok";
        }

        public static VersionatorWindow window;
        private VisualElement currentTabTemplate;
        private int currentTab;

        [MenuItem("Tools/Versionator/Versionator window")]
        public static void Init()
        {
            window = GetWindow<VersionatorWindow>(typeof(VersionatorWindow));
            Texture icon = AssetDatabase.LoadAssetAtPath<Texture>($"{Versionator.GetPluginPath(window)}/Icons/git-48.png");
            window.titleContent = new GUIContent("Versionator", icon);
            window.minSize = new Vector2(680, 340);
        }

        private void OnEnable()
        {
            window = this;
            Versionator.OnBusyStateChanged -= HandleBusyChanged;
            Versionator.OnBusyStateChanged += HandleBusyChanged;
            DrawWindow(true);
        }

        private void OnDisable()
        {
            Versionator.OnBusyStateChanged -= HandleBusyChanged;
        }

        private static void HandleBusyChanged()
        {
            UpdateHeaderSyncAndStatus();
        }

        void IHasCustomMenu.AddItemsToMenu(GenericMenu menu)
        {
            menu.AddItem(new GUIContent("Reload"), false, () =>
            {
                Versionator.RefreshFilesStatus();
                DrawWindow(true);
            });
            menu.AddItem(new GUIContent("Open Versionator config window"), false, VersionatorConfigWindow.Init);
        }

        private void OnLostFocus()
        {
            if (!Versionator.isGitRepository || currentTab != 0 || currentTabTemplate == null)
                return;

            string userCommit = TabGitChangesTemplate.GetCommitMessage(currentTabTemplate);
            if (userCommit != null)
                PlayerPrefs.SetString(Versionator.PREF_KEY_COMMIT_MESSAGE, userCommit);
        }

        public void DrawWindow(bool reloadData)
        {
            if (!Versionator.HasGitCommandLineInstalled() || !Versionator.isGitRepository)
                return;

            if (reloadData)
                Versionator.LoadData(this);

            VisualTreeAsset uiAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>($"{Versionator.pluginPath}/Templates/VersionatorWindow.uxml");
            if (uiAsset == null)
                return;

            var templateContainer = uiAsset.Instantiate();
            templateContainer.AddToClassList(Classes.FullHeightClass);

            rootVisualElement.Clear();
            rootVisualElement.Add(templateContainer);

            VersionatorWindowTemplate.RegisterElements(rootVisualElement);

            // Tabs (Changes / Commits / Locks)
            for (int i = 0; i < VersionatorWindowTemplate.tabs.Length; i++)
            {
                int idx = i;
                var tab = VersionatorWindowTemplate.tabs[i];
                if (tab == null) continue;
                tab.RemoveFromClassList(Classes.SelectedTabClass);
                if (idx == currentTab)
                    tab.AddToClassList(Classes.SelectedTabClass);
                tab.RegisterCallback<ClickEvent>(_ => SwitchTab(idx));
            }

            if (VersionatorWindowTemplate.labelBranch != null)
                VersionatorWindowTemplate.labelBranch.text = Versionator.currentBranchName;

            if (VersionatorWindowTemplate.dropdownBranches != null)
            {
                VersionatorWindowTemplate.dropdownBranches.choices = Versionator.branches;
                if (!Versionator.isDetachedHead && Versionator.currentBranchOptionIdx >= 0 && Versionator.currentBranchOptionIdx < Versionator.branches.Count)
                    VersionatorWindowTemplate.dropdownBranches.SetValueWithoutNotify(Versionator.branches[Versionator.currentBranchOptionIdx]);
                else
                    VersionatorWindowTemplate.dropdownBranches.SetValueWithoutNotify("Select branch...");

                VersionatorWindowTemplate.dropdownBranches.RegisterValueChangedCallback(OnChangeDropdownOptionValue);
            }

            if (VersionatorWindowTemplate.detachedBanner != null)
            {
                bool showBanner = Versionator.isDetachedHead;
                VersionatorWindowTemplate.detachedBanner.EnableInClassList(Classes.DisplayNoneClass, !showBanner);

                if (showBanner && VersionatorWindowTemplate.buttonFixDetached != null)
                {
                    var localBranches = Versionator.GetLocalBranchesOnly();
                    string target = localBranches.Contains("main")
                        ? "main"
                        : (localBranches.Contains("master")
                            ? "master"
                            : (localBranches.Count > 0 ? localBranches[0] : ""));
                    VersionatorWindowTemplate.buttonFixDetached.SetEnabled(!string.IsNullOrEmpty(target));
                    VersionatorWindowTemplate.buttonFixDetached.text = string.IsNullOrEmpty(target) ? "No local branch" : $"Switch to {target}";
                    VersionatorWindowTemplate.buttonFixDetached.RegisterCallback<ClickEvent>(_ =>
                    {
                        if (Versionator.SwitchToBranchByName(target))
                        {
                            Versionator.RefreshFilesStatus();
                            DrawWindow(true);
                            EditorApplication.RepaintProjectWindow();
                        }
                    });
                }
            }

            if (VersionatorWindowTemplate.refreshButton != null)
            {
                VersionatorWindowTemplate.refreshButton.RegisterCallback<ClickEvent>(_ =>
                {
                    Versionator.ProcessIgnoredFiles();
                    Versionator.RefreshFilesStatus();
                    Versionator.SetStatus("Refreshed.");
                    DrawWindow(true);
                    EditorApplication.RepaintProjectWindow();
                });
            }

            LoadTab(currentTab);
            UpdateHeaderSyncAndStatus();
        }

        public static void UpdateHeaderSyncAndStatus()
        {
            if (VersionatorWindowTemplate.labelBusyIndicator != null)
            {
                VersionatorWindowTemplate.labelBusyIndicator.EnableInClassList(Classes.DisplayNoneClass, !Versionator.isBusy);
                VersionatorWindowTemplate.labelBusyIndicator.text = Versionator.isBusy ? $"⏳ {Versionator.busyLabel}" : "";
            }

            if (VersionatorWindowTemplate.labelSyncBadge != null)
            {
                var (ahead, behind, upstream) = Versionator.GetAheadBehind();
                if (Versionator.isDetachedHead)
                    VersionatorWindowTemplate.labelSyncBadge.text = "Detached HEAD";
                else if (string.IsNullOrEmpty(upstream))
                    VersionatorWindowTemplate.labelSyncBadge.text = "Local only";
                else if (ahead == 0 && behind == 0)
                    VersionatorWindowTemplate.labelSyncBadge.text = "Up to date";
                else
                    VersionatorWindowTemplate.labelSyncBadge.text = $"↑{ahead}  ↓{behind}";
            }

            if (VersionatorWindowTemplate.labelStatusBar != null)
            {
                var bar = VersionatorWindowTemplate.labelStatusBar;
                bar.RemoveFromClassList(Classes.StatusErrorClass);
                bar.RemoveFromClassList(Classes.StatusOkClass);

                if (Versionator.isBusy)
                {
                    bar.text = Versionator.busyLabel;
                }
                else if (string.IsNullOrEmpty(Versionator.lastStatusMessage))
                {
                    bar.text = Versionator.isDetachedHead
                        ? "Warning: Detached HEAD — switch back to a local branch."
                        : $"Ready on {Versionator.currentBranchName}";
                }
                else
                {
                    bar.text = Versionator.lastStatusMessage;
                    bar.AddToClassList(Versionator.lastStatusIsError ? Classes.StatusErrorClass : Classes.StatusOkClass);
                }
            }
        }

        private void OnGUI()
        {
            if (!Versionator.HasGitCommandLineInstalled())
            {
                EditorGUILayout.HelpBox("Git CLI was not found on PATH. Please install Git.", MessageType.Error);
                return;
            }

            if (!Versionator.isGitRepository)
            {
                EditorGUILayout.HelpBox("Current project seems to not be a git repository.", MessageType.Warning);
                if (GUILayout.Button("Initialize repository"))
                    VersionatorConfigWindow.Init();
            }
        }

        private void SwitchTab(int tabIdx)
        {
            if (currentTab == tabIdx)
                return;

            if (currentTab == 0 && currentTabTemplate != null)
            {
                string draft = TabGitChangesTemplate.GetCommitMessage(currentTabTemplate);
                if (draft != null)
                    PlayerPrefs.SetString(Versionator.PREF_KEY_COMMIT_MESSAGE, draft);
            }

            if (currentTab >= 0 && currentTab < VersionatorWindowTemplate.tabs.Length)
                VersionatorWindowTemplate.tabs[currentTab]?.RemoveFromClassList(Classes.SelectedTabClass);

            currentTab = tabIdx;
            if (currentTab >= 0 && currentTab < VersionatorWindowTemplate.tabs.Length)
                VersionatorWindowTemplate.tabs[currentTab]?.AddToClassList(Classes.SelectedTabClass);

            LoadTab(currentTab);
        }

        private void LoadTab(int tabIdx)
        {
            if (VersionatorWindowTemplate.tabContent == null)
                return;

            VersionatorWindowTemplate.tabContent.Clear();
            currentTabTemplate = tabIdx switch
            {
                0 => TabGitChangesTemplate.RenderTemplate(this, VersionatorWindowTemplate.tabContent),
                1 => TabGitCommits.RenderTemplate(this, VersionatorWindowTemplate.tabContent),
                _ => TabGitLocks.RenderTemplate(this, VersionatorWindowTemplate.tabContent)
            };

            if (currentTabTemplate != null)
                currentTabTemplate.AddToClassList(Classes.FullHeightClass);
        }

        private void OnChangeDropdownOptionValue(ChangeEvent<string> evt)
        {
            int selectedIdx = VersionatorWindowTemplate.dropdownBranches.index;
            if (selectedIdx < 0 || selectedIdx >= Versionator.branches.Count)
                return;

            if (!Versionator.isDetachedHead && selectedIdx == Versionator.currentBranchOptionIdx)
                return;

            if (selectedIdx == Versionator.newBranchOptionIdx)
            {
                string baseBranch = Versionator.isDetachedHead ? "HEAD" : Versionator.currentBranchName;
                CreateBranchWindow.OpenPopUp(baseBranch, Versionator.GetLocalBranchesOnly());
                RestoreBranchDropdownSelection();
                return;
            }

            bool switched = Versionator.SwitchToBranch(selectedIdx);
            if (!switched)
            {
                EditorUtility.DisplayDialog(
                    "Error switching branch",
                    $"Could not switch to '{Versionator.branches[selectedIdx]}'.\n\n{Versionator.lastStatusMessage}",
                    "OK");
                RestoreBranchDropdownSelection();
                UpdateHeaderSyncAndStatus();
                return;
            }

            Versionator.RefreshFilesStatus();
            DrawWindow(true);
            EditorApplication.RepaintProjectWindow();
        }

        private static void RestoreBranchDropdownSelection()
        {
            if (VersionatorWindowTemplate.dropdownBranches == null)
                return;

            if (!Versionator.isDetachedHead && Versionator.currentBranchOptionIdx >= 0 && Versionator.currentBranchOptionIdx < Versionator.branches.Count)
                VersionatorWindowTemplate.dropdownBranches.SetValueWithoutNotify(Versionator.branches[Versionator.currentBranchOptionIdx]);
            else
                VersionatorWindowTemplate.dropdownBranches.SetValueWithoutNotify("Select branch...");
        }
    }
}
