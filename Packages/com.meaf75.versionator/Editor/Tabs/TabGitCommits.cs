using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine.UIElements;

namespace Versionator.Editor
{
    public static class TabGitCommits
    {
        public struct UGCommit
        {
            public string shortCommitHash;
            public string longCommitHash;
            public string ownerUserName;
            public string ownerEmail;
            public string date;
            public string description;
        }

        private struct Data
        {
            public UGCommit[] Commits;
        }

        private static ListView listViewCommits;
        private static DropdownField dropdownBranches;
        private static EventCallback<ChangeEvent<string>> branchChangedCallback;

        public static VisualElement RenderTemplate(VersionatorWindow versionatorWindow, VisualElement container)
        {
            var uiAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                $"{Versionator.GetPluginPath(versionatorWindow)}/Templates/TabCommits.uxml");
            var template = uiAsset.Instantiate();
            container.Add(template);

            RegisterElements(template);

            var validBranches = Versionator.GetLocalBranchesOnly();
            string activeRef = Versionator.isDetachedHead
                ? "HEAD"
                : (validBranches.Contains(Versionator.currentBranchName)
                    ? Versionator.currentBranchName
                    : (validBranches.Count > 0 ? validBranches[0] : "HEAD"));

            if (dropdownBranches != null)
            {
                if (branchChangedCallback != null)
                    dropdownBranches.UnregisterValueChangedCallback(branchChangedCallback);

                var choices = validBranches.Count > 0 ? validBranches : new List<string> { "HEAD" };
                dropdownBranches.choices = choices;
                dropdownBranches.SetValueWithoutNotify(activeRef);

                branchChangedCallback = OnChangeDropdownOptionValue;
                dropdownBranches.RegisterValueChangedCallback(branchChangedCallback);
            }

            SetupTemplateElements(LoadData(activeRef));
            return template;
        }

        private static void RegisterElements(VisualElement root)
        {
            listViewCommits = root.Q<ListView>("list-view-commits");
            dropdownBranches = root.Q<DropdownField>("dropdown-branches");
        }

        private static Data LoadData(string branchName)
        {
            if (string.IsNullOrWhiteSpace(branchName) || branchName == Versionator.NEW_BRANCH_OPTION)
                return new Data { Commits = Array.Empty<UGCommit>() };

            var commitsExec = Versionator.ExecuteProcessTerminal(
                $"log --format=\"%H #UG# %h #UG# %an #UG# %ae #UG# %ai #UG# %s\" --max-count=300 --date-order \"{branchName}\" --",
                "git");

            if (commitsExec.status != 0 || string.IsNullOrEmpty(commitsExec.result))
                return new Data { Commits = Array.Empty<UGCommit>() };

            var lines = commitsExec.result.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var parsed = new List<UGCommit>(lines.Length);

            foreach (var line in lines)
            {
                var info = line.Split(new[] { " #UG# " }, 6, StringSplitOptions.None);
                if (info.Length < 6)
                    continue;

                parsed.Add(new UGCommit
                {
                    longCommitHash = info[0],
                    shortCommitHash = info[1],
                    ownerUserName = info[2],
                    ownerEmail = info[3],
                    date = info[4],
                    description = info[5]
                });
            }

            return new Data { Commits = parsed.ToArray() };
        }

        private static void SetupTemplateElements(Data data)
        {
            if (listViewCommits == null)
                return;

            listViewCommits.fixedItemHeight = 20;
            listViewCommits.makeItem = VersionatorCommitTemplate.MakeItem;
            listViewCommits.bindItem = (e, i) =>
            {
                if (i >= 0 && i < data.Commits.Length)
                    VersionatorCommitTemplate.BindItem(e, data.Commits[i]);
            };
            listViewCommits.itemsSource = data.Commits;
            listViewCommits.Rebuild();
        }

        private static void OnChangeDropdownOptionValue(ChangeEvent<string> evt)
        {
            if (listViewCommits == null || string.IsNullOrWhiteSpace(evt.newValue))
                return;

            listViewCommits.itemsSource = Array.Empty<UGCommit>();
            SetupTemplateElements(LoadData(evt.newValue));
        }
    }
}
