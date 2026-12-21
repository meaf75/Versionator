using UnityEditor;

namespace Versionator.Editor
{
    public class VersionatorPostprocessor : AssetPostprocessor
    {
        private static bool _refreshQueued;

        static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths, bool didDomainReload)
        {
            if (didDomainReload)
                return;

            // Remove moved paths from ignore cache
            foreach (var moved in movedAssets)
            {
                string guid = AssetDatabase.AssetPathToGUID(moved);
                if (!string.IsNullOrEmpty(guid))
                    Versionator.cachedIgnoredPaths.Remove(guid);
            }

            if (_refreshQueued || !Versionator.HasGitCommandLineInstalled())
                return;

            // Debounce refresh to once per editor tick (avoids lag & console spam on bulk imports)
            _refreshQueued = true;
            EditorApplication.delayCall += () =>
            {
                _refreshQueued = false;
                if (!Versionator.HasGitCommandLineInstalled())
                    return;

                Versionator.RefreshFilesStatus();
                if (VersionatorWindow.window != null)
                    VersionatorWindow.window.DrawWindow(false);
            };
        }
    }
}
