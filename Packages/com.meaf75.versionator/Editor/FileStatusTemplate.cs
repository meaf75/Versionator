using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Versionator.Editor
{
    public static class FileStatusTemplate
    {
        private struct Elements
        {
            public Label labelFilePath;
            public Label labelFileStatus;
            public Toggle toggleFileStatus;
            public Button buttonResolveMerge;
        }

        public struct BindProperties
        {
            public VisualElement Target;
            public int Idx;
            public GitFileStatus gitFileStatus;
            public Action<ChangeEvent<bool>> OnClickToogleFile;
            public Action<int> OnClickShowInExplorer;
            public Action<DropdownMenuAction> OnClickPingFile;
            public Action<DropdownMenuAction> OnClickRevertFiles;
            public Action<int> OnClickResolveMergeError;
        }

        private static class StyleSheet
        {
            public const string HIDE = "hide";
        }

        private static VisualTreeAsset template;
        private static Dictionary<VisualElement, EventCallback<ChangeEvent<bool>>> registeredElements;
        private static Dictionary<VisualElement, EventCallback<ClickEvent>> registeredResolveButtonCallbacks;
        private static Dictionary<VisualElement, IManipulator> registeredRightClickManipulators;

        private static void Cast(VisualElement visualElement, out Elements elements)
        {
            elements.labelFilePath = visualElement.Q<Label>("file-path");
            elements.labelFileStatus = visualElement.Q<Label>("status-label");
            elements.toggleFileStatus = visualElement.Q<Toggle>("toggle-file-status");
            elements.buttonResolveMerge = visualElement.Q<Button>("button-resolve-merge");
        }

        public static TemplateContainer MakeItem()
        {
            return GetTemplate().CloneTree();
        }

        public static void BindItem(BindProperties bindProperties)
        {
            registeredElements ??= new Dictionary<VisualElement, EventCallback<ChangeEvent<bool>>>();
            registeredResolveButtonCallbacks ??= new Dictionary<VisualElement, EventCallback<ClickEvent>>();
            registeredRightClickManipulators ??= new Dictionary<VisualElement, IManipulator>();

            Cast(bindProperties.Target, out var elements);

            var status = (bindProperties.gitFileStatus.statusName ?? "").Split(';');

            HandleRightClick(bindProperties);

            void Callback(ChangeEvent<bool> evt)
            {
                bindProperties.OnClickToogleFile?.Invoke(evt);
            }

            if (registeredElements.TryGetValue(bindProperties.Target, out var prevToggleCb))
                elements.toggleFileStatus.UnregisterValueChangedCallback(prevToggleCb);

            // Fixed bug: was unregistering from registeredElements instead of registeredResolveButtonCallbacks
            if (registeredResolveButtonCallbacks.TryGetValue(bindProperties.Target, out var prevResolveCb))
            {
                elements.buttonResolveMerge.UnregisterCallback(prevResolveCb);
                registeredResolveButtonCallbacks.Remove(bindProperties.Target);
            }

            registeredElements[bindProperties.Target] = Callback;
            elements.toggleFileStatus.RegisterValueChangedCallback(Callback);
            elements.toggleFileStatus.SetValueWithoutNotify(bindProperties.gitFileStatus.isSelected);

            elements.labelFilePath.text = bindProperties.gitFileStatus.path;
            elements.labelFilePath.tooltip = bindProperties.gitFileStatus.path;
            elements.labelFileStatus.text = status[0];
            elements.labelFileStatus.tooltip = status.Length > 1 ? status[1] : bindProperties.gitFileStatus.trackedPathStatus;

            var borderColor = new StyleColor(Color.Lerp(bindProperties.gitFileStatus.statusColor, Color.black, 0.55f));
            elements.labelFileStatus.style.backgroundColor = new StyleColor(bindProperties.gitFileStatus.statusColor);
            elements.labelFileStatus.style.color = Color.white;
            elements.labelFileStatus.style.borderBottomColor = borderColor;
            elements.labelFileStatus.style.borderRightColor = borderColor;
            elements.labelFileStatus.style.borderTopLeftRadius = 3;
            elements.labelFileStatus.style.borderTopRightRadius = 3;
            elements.labelFileStatus.style.borderBottomLeftRadius = 3;
            elements.labelFileStatus.style.borderBottomRightRadius = 3;
            elements.labelFileStatus.style.paddingLeft = 4;
            elements.labelFileStatus.style.paddingRight = 4;

            if (bindProperties.gitFileStatus.isMergeError)
            {
                void OnClickResolve(ClickEvent evt)
                {
                    bindProperties.OnClickResolveMergeError?.Invoke(bindProperties.Idx);
                }

                elements.buttonResolveMerge.RemoveFromClassList(StyleSheet.HIDE);
                elements.buttonResolveMerge.RegisterCallback<ClickEvent>(OnClickResolve);
                registeredResolveButtonCallbacks[bindProperties.Target] = OnClickResolve;
            }
            else
            {
                elements.buttonResolveMerge.AddToClassList(StyleSheet.HIDE);
            }
        }

        private static VisualTreeAsset GetTemplate()
        {
            if (!template)
                template = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>($"{Versionator.pluginPath}/Templates/{nameof(FileStatusTemplate)}.uxml");

            return template;
        }

        private static void HandleRightClick(BindProperties bindProperties)
        {
            int idx = bindProperties.Idx;

            void OnClickShowInExplorer(DropdownMenuAction _)
            {
                bindProperties.OnClickShowInExplorer?.Invoke(idx);
            }

            void OpenDiffWindowForFile(DropdownMenuAction _)
            {
                if (idx < 0 || idx >= Versionator.filesStatus.Count)
                    return;

                var windowDiff = ScriptableObject.CreateInstance<VersionatorDiffWindow>();
                windowDiff.titleContent = new GUIContent($"Diff — {Versionator.filesStatus[idx].path}");
                windowDiff.OpenForFile(Versionator.filesStatus[idx]);
                windowDiff.Show();
            }

            void MenuBuilder(ContextualMenuPopulateEvent evtMenu)
            {
                if (idx < 0 || idx >= Versionator.filesStatus.Count)
                    return;

                var activeActionState = Versionator.filesStatus[idx].statusType == StatusType.DELETED
                    ? DropdownMenuAction.Status.Disabled
                    : DropdownMenuAction.Status.Normal;

                evtMenu.menu.AppendAction("Show in Explorer", OnClickShowInExplorer, _ => activeActionState, idx);
                evtMenu.menu.AppendAction("View Changes (Diff)", OpenDiffWindowForFile, _ => activeActionState, idx);
                evtMenu.menu.AppendAction("Ping in Project", bindProperties.OnClickPingFile, _ => activeActionState, idx);
                evtMenu.menu.AppendSeparator();
                evtMenu.menu.AppendAction("Revert...", bindProperties.OnClickRevertFiles, _ => DropdownMenuAction.Status.Normal, idx);
            }

            if (registeredRightClickManipulators.TryGetValue(bindProperties.Target, out var prevManipulator))
            {
                bindProperties.Target.RemoveManipulator(prevManipulator);
                registeredRightClickManipulators.Remove(bindProperties.Target);
            }

            var mb = new ContextualMenuManipulator(MenuBuilder);
            registeredRightClickManipulators[bindProperties.Target] = mb;
            bindProperties.Target.AddManipulator(mb);
        }
    }
}
