using System;
using UnityEditor;
using UnityEngine.UIElements;

namespace Versionator.Editor
{
    public static class VersionatorLockTemplate
    {
        private const string BadgeMineClass = "lock-badge-mine";
        private const string BadgeOtherClass = "lock-badge-other";

        private struct Elements
        {
            public Label labelBadge;
            public Label labelPath;
            public Label labelOwner;
            public Button buttonUnlock;
        }

        private static VisualTreeAsset template;

        private static void Cast(VisualElement visualElement, out Elements elements)
        {
            elements.labelBadge = visualElement.Q<Label>("lock-badge");
            elements.labelPath = visualElement.Q<Label>("lock-path");
            elements.labelOwner = visualElement.Q<Label>("lock-owner");
            elements.buttonUnlock = visualElement.Q<Button>("lock-unlock");
        }

        /// <summary> UIElements → ListView → MakeItem </summary>
        public static TemplateContainer MakeItem()
        {
            return GetTemplate().CloneTree();
        }

        private static VisualTreeAsset GetTemplate()
        {
            if (!template)
                template = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>($"{Versionator.pluginPath}/Templates/{nameof(VersionatorLockTemplate)}.uxml");

            return template;
        }

        public static void BindItem(VisualElement e, GitLfsLock entry, bool isBusy, Action<GitLfsLock> onUnlock)
        {
            Cast(e, out var elements);

            if (elements.labelBadge != null)
            {
                elements.labelBadge.text = entry.isMine ? "YOU" : "LOCKED";
                elements.labelBadge.EnableInClassList(BadgeMineClass, entry.isMine);
                elements.labelBadge.EnableInClassList(BadgeOtherClass, !entry.isMine);
            }

            if (elements.labelPath != null)
            {
                elements.labelPath.text = entry.path;
                elements.labelPath.tooltip = string.IsNullOrEmpty(entry.lockedAt)
                    ? entry.path
                    : $"{entry.path}\nLocked at: {entry.lockedAt}";
            }

            if (elements.labelOwner != null)
                elements.labelOwner.text = entry.owner;

            if (elements.buttonUnlock != null)
            {
                elements.buttonUnlock.text = entry.isMine ? "Unlock" : "Force Unlock";
                elements.buttonUnlock.SetEnabled(!isBusy);

                if (elements.buttonUnlock.userData is Action prev)
                    elements.buttonUnlock.clicked -= prev;

                Action handler = () => onUnlock?.Invoke(entry);
                elements.buttonUnlock.userData = handler;
                elements.buttonUnlock.clicked += handler;
            }
        }
    }
}
