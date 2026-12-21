using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Versionator.Editor
{
    /// <summary> Short Git track status </summary>
    public enum StatusType
    {
        UNKNOWN = 0,
        NEW = 1,
        MODIFIED = 2,
        DELETED = 3,
        TYPE_CHANGED = 4,
        RENAMED = 5,
        COPIED = 6,
        MERGE_ERROR = 7
    }

    /// <summary> Contain each git tracked file summary </summary>
    public struct GitFileStatus
    {
        public bool isMergeError;
        /// <summary> Is this file selected on the Versionator window list? </summary>
        public bool isSelected;
        /// <summary> Long name for the status of the file </summary>
        public string statusName;
        /// <summary> 2 letter git status </summary>
        public string trackedPathStatus;
        public Color statusColor;
        public StatusType statusType;
        /// <summary> File path </summary>
        public string path;
        /// <summary> Unity asset guid </summary>
        public string guid;
    }

    /// <summary> Class in charge of all git operations </summary>
    [InitializeOnLoad]
    public static class Versionator
    {
        private const string EMPTY_GUI = "00000000000000000000000000000000";
        public const string NEW_BRANCH_OPTION = "New branch...";
        public const string ORIGIN_NAME = "origin";
        public const string PREF_KEY_COMMIT_MESSAGE = "versionator_commit_msg_backup";

        private static readonly string[] StatusIcons =
        {
            "d_CollabCreate Icon",  // Unknown
            "d_CollabCreate Icon",  // New
            "d_CollabEdit Icon",    // Modified
            "d_CollabDeleted Icon", // Deleted
            "d_CollabMoved Icon",   // Type changed
            "d_CollabMoved Icon",   // Renamed
            "d_CollabMoved Icon",   // Copied
            "d_CollabConflict Icon" // Merge_error
        };

        private const string MODIFIED_FOLDER_ICON_NAME = "sv_icon_dot1_pix16_gizmo";
        private const string ICON_NAME_IGNORED = "CollabExclude Icon";

        public static List<GitFileStatus> filesStatus = new List<GitFileStatus>();

        public static string pluginPath = "Packages/com.meaf75.versionator";
        public static string currentBranchName = "";
        public static string detachedHeadSha = "";
        public static bool isDetachedHead;

        public static List<string> branches = new List<string>();

        private static readonly List<string> pathsRegistered = new List<string>();
        private static readonly List<string> pathsGuidRegistered = new List<string>();

        public static Dictionary<string, bool> cachedIgnoredPaths = new Dictionary<string, bool>();

        private static string[] ignoredPatterns = Array.Empty<string>();
        private static List<(Regex regex, bool negated)> ignoredRegexPatterns = new();

        public static int currentBranchOptionIdx;
        public static int newBranchOptionIdx = -1;

        public static bool isGitRepository;

        public static string lastStatusMessage = "";
        public static bool lastStatusIsError;

        private static bool? _hasGitInstalled;

        public static string ProjectRootPath => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        public static string RootGitIgnoreFilePath => Path.Combine(ProjectRootPath, ".gitignore");

        private static readonly Dictionary<string, string> UnmergedStatus = new()
        {
            {"DD", "unmerged, both deleted"},
            {"AU", "unmerged, added by us"},
            {"UD", "unmerged, deleted by them"},
            {"UA", "unmerged, added by them"},
            {"DU", "unmerged, deleted by us"},
            {"AA", "unmerged, both added"},
            {"UU", "unmerged, both modified"},
        };

        static Versionator()
        {
            if (!HasGitCommandLineInstalled())
                return;

            RefreshFilesStatus();
            ProcessIgnoredFiles();
            EditorApplication.projectWindowItemOnGUI += ProjectWindowItemOnGUI;
        }

        public static void SetStatus(string message, bool isError = false)
        {
            lastStatusMessage = message ?? "";
            lastStatusIsError = isError;
        }

        /// <summary> Draw git status icon over the project window items </summary>
        private static void ProjectWindowItemOnGUI(string guid, Rect rect)
        {
            if (guid == EMPTY_GUI || filesStatus == null)
                return;

            var versionedItemIdx = filesStatus.FindIndex(f => f.guid == guid);
            int modifiedFolderIdx = pathsGuidRegistered.IndexOf(guid);
            string assetPath = AssetDatabase.GUIDToAssetPath(guid);
            string iconName = "";

            if (!string.IsNullOrWhiteSpace(assetPath))
            {
                if (cachedIgnoredPaths.TryGetValue(guid, out var ignored))
                {
                    if (ignored)
                        iconName = ICON_NAME_IGNORED;
                }
                else
                {
                    bool isIgnored = false;
                    foreach (var p in ignoredRegexPatterns)
                    {
                        if (p.regex.IsMatch(assetPath))
                        {
                            if (p.negated)
                                break;

                            isIgnored = true;
                            break;
                        }
                    }

                    cachedIgnoredPaths[guid] = isIgnored;
                }
            }

            if (versionedItemIdx == -1 && modifiedFolderIdx == -1 && iconName.Length == 0)
                return;

            bool isSmallItem = rect.width > rect.height;
            float size = isSmallItem ? 10 : rect.width * 0.4f;
            var iconSize = new Rect(rect.x, rect.y, size, size);

            if (iconName.Length == 0)
            {
                iconName = versionedItemIdx != -1
                    ? StatusIcons[(int)filesStatus[versionedItemIdx].statusType]
                    : MODIFIED_FOLDER_ICON_NAME;
            }

            var icon = EditorGUIUtility.IconContent(iconName);
            if (icon != null && icon.image != null)
                GUI.DrawTexture(iconSize, icon.image);
        }

        /// <summary> Returns list of local branches excluding UI sentinel entries </summary>
        public static List<string> GetLocalBranchesOnly()
        {
            return branches.Where(b => !string.IsNullOrWhiteSpace(b) && b != NEW_BRANCH_OPTION).ToList();
        }

        /// <summary> Pull & parse all branch data safely (never includes remotes/origin/*) </summary>
        public static void LoadData(VersionatorWindow window)
        {
            if (window != null)
                pluginPath = GetPluginPath(window);

            // Detect current branch (empty means detached HEAD or unborn branch)
            var currBranchExec = ExecuteProcessTerminal("branch --show-current", "git");
            string detectedBranch = (currBranchExec.result ?? "").Trim();

            isDetachedHead = string.IsNullOrEmpty(detectedBranch);
            detachedHeadSha = "";

            if (isDetachedHead)
            {
                var shaExec = ExecuteProcessTerminal("rev-parse --short HEAD", "git");
                detachedHeadSha = shaExec.status == 0 ? (shaExec.result ?? "").Trim() : "";
                currentBranchName = string.IsNullOrEmpty(detachedHeadSha)
                    ? "DETACHED"
                    : $"DETACHED ({detachedHeadSha})";
            }
            else
            {
                currentBranchName = detectedBranch;
            }

            // Local branches only — avoids selecting remotes/origin/* and detaching HEAD
            var branchesExec = ExecuteProcessTerminal("branch --format=\"%(refname:short)\"", "git");
            var localBranches = new List<string>();

            if (branchesExec.status == 0 && !string.IsNullOrEmpty(branchesExec.result))
            {
                foreach (var raw in branchesExec.result.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var name = raw.Trim();
                    if (!string.IsNullOrEmpty(name) && !localBranches.Contains(name))
                        localBranches.Add(name);
                }
            }

            if (!isDetachedHead && !localBranches.Contains(currentBranchName))
                localBranches.Insert(0, currentBranchName);

            branches = localBranches;
            currentBranchOptionIdx = isDetachedHead ? -1 : branches.IndexOf(currentBranchName);

            branches.Add(NEW_BRANCH_OPTION);
            newBranchOptionIdx = branches.Count - 1;
        }

        /// <summary> Returns (ahead, behind, upstream) for current branch </summary>
        public static (int ahead, int behind, string upstream) GetAheadBehind()
        {
            int ahead = 0;
            int behind = 0;
            string upstream = "";

            var statusBranchExec = ExecuteProcessTerminal("status -b --porcelain=v2", "git");
            if (statusBranchExec.status != 0 || string.IsNullOrEmpty(statusBranchExec.result))
                return (0, 0, "");

            foreach (var raw in statusBranchExec.result.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw.StartsWith("# branch.upstream "))
                {
                    upstream = raw.Substring("# branch.upstream ".Length).Trim();
                }
                else if (raw.StartsWith("# branch.ab "))
                {
                    var parts = raw.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 4)
                    {
                        int.TryParse(parts[2].TrimStart('+'), out ahead);
                        int.TryParse(parts[3].TrimStart('-'), out behind);
                    }
                }
            }

            return (ahead, behind, upstream);
        }

        /// <summary> Cache and parse "git status -u -s" safely </summary>
        public static void RefreshFilesStatus()
        {
            // Preserve selection state across refreshes
            var previouslySelected = new HashSet<string>(
                filesStatus?.Where(f => f.isSelected).Select(f => f.path) ?? Enumerable.Empty<string>()
            );

            var statusExec = ExecuteProcessTerminal2("status -u -s", "git");
            isGitRepository = statusExec.status == 0;

            filesStatus = new List<GitFileStatus>();
            pathsRegistered.Clear();
            pathsGuidRegistered.Clear();

            if (!isGitRepository || string.IsNullOrEmpty(statusExec.result))
                return;

            var lines = statusExec.result.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                if (line.Length < 4)
                    continue;

                var trackStatus = GetFileStatus(line);
                if (previouslySelected.Contains(trackStatus.path))
                    trackStatus.isSelected = true;

                AddNewTrackedPath(trackStatus);
                filesStatus.Add(trackStatus);
            }
        }

        public static async void ProcessIgnoredFiles()
        {
            if (!File.Exists(RootGitIgnoreFilePath))
                return;

            try
            {
                var gitIgnoreFile = await File.ReadAllLinesAsync(RootGitIgnoreFilePath);
                ignoredPatterns = Array.FindAll(gitIgnoreFile, line => !line.StartsWith("#") && line.Trim().Length > 0);
                cachedIgnoredPaths.Clear();
                ignoredRegexPatterns.Clear();

                for (int i = 0; i < ignoredPatterns.Length; i++)
                {
                    string rawPattern = ignoredPatterns[i].Trim();
                    bool negated = rawPattern.StartsWith("!");
                    if (negated)
                        rawPattern = rawPattern.Substring(1);

                    string pattern = Regex.Escape(rawPattern).Replace(@"\*", "*").Replace(@"\?", "?");
                    pattern = pattern.Replace("**/", "(.*/)?");
                    pattern = pattern.Replace("**", ".*");
                    pattern = pattern.Replace("*", "[^/]*");
                    pattern = pattern.Replace(@"\?", ".");

                    if (!pattern.StartsWith("/"))
                        pattern = ".*" + pattern;
                    else
                        pattern = pattern.Substring(1);

                    if (pattern.EndsWith("/"))
                    {
                        var dirRegex = new Regex("^" + pattern.TrimEnd('/') + "$", RegexOptions.Compiled);
                        ignoredRegexPatterns.Add((dirRegex, negated));
                        pattern += ".*";
                    }

                    var regex = new Regex("^" + pattern + "$", RegexOptions.Compiled);
                    ignoredRegexPatterns.Add((regex, negated));
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Versionator: Could not parse .gitignore: {e.Message}");
            }
        }

        public static string GetPluginPath(EditorWindow target)
        {
            if (target == null)
                return pluginPath;

            var script = MonoScript.FromScriptableObject(target);
            var assetPath = AssetDatabase.GetAssetPath(script);
            if (string.IsNullOrEmpty(assetPath))
                return pluginPath;

            var parts = assetPath.Split("/Editor");
            return parts.Length > 0 ? parts[0] : pluginPath;
        }

        private static GitFileStatus GetFileStatus(string fileStatusWithPath)
        {
            GitFileStatus trackStatus = default;
            trackStatus.path = DecodeGitEscapedPath(fileStatusWithPath.Substring(3));
            trackStatus.isSelected = false;
            trackStatus.isMergeError = false;

            if (trackStatus.path.Contains("\""))
                trackStatus.path = trackStatus.path.Replace("\"", "");

            if (trackStatus.path.Contains(" -> "))
                trackStatus.path = trackStatus.path.Split(new[] { " -> " }, StringSplitOptions.None)[1];

            trackStatus.trackedPathStatus = fileStatusWithPath.Substring(0, 2);

            string fileGuidPath = trackStatus.path;
            if (trackStatus.path.EndsWith(".meta"))
            {
                string pathWithoutExtension = trackStatus.path.Substring(0, trackStatus.path.Length - 5);
                if (AssetDatabase.IsValidFolder(pathWithoutExtension))
                    fileGuidPath = pathWithoutExtension;
            }

            trackStatus.guid = AssetDatabase.GUIDFromAssetPath(fileGuidPath).ToString();

            if (trackStatus.trackedPathStatus == "??")
            {
                trackStatus.statusName = "New";
                trackStatus.statusColor = new Color(0.18f, 0.58f, 0.28f);
                trackStatus.statusType = StatusType.NEW;
                return trackStatus;
            }

            if (UnmergedStatus.TryGetValue(trackStatus.trackedPathStatus, out var conflictReason))
            {
                trackStatus.isMergeError = true;
                trackStatus.statusName = $"Conflict;{conflictReason}";
                trackStatus.statusColor = new Color(0.78f, 0.18f, 0.18f);
                trackStatus.statusType = StatusType.MERGE_ERROR;
                return trackStatus;
            }

            string cleared = trackStatus.trackedPathStatus.Replace(" ", "");
            char statusChar = cleared.Length > 0 ? cleared[0] : '?';
            var statusData = GetLabelWithColorByStatus(statusChar);

            trackStatus.statusColor = statusData.statusColor;
            trackStatus.statusName = statusData.status;
            trackStatus.statusType = statusData.statusType;
            return trackStatus;
        }

        private static void AddNewTrackedPath(GitFileStatus gitFileStatus)
        {
            if (string.IsNullOrEmpty(gitFileStatus.path) || !gitFileStatus.path.Contains("Assets/"))
                return;

            string pathToTrack;
            if (AssetDatabase.IsValidFolder(gitFileStatus.path))
            {
                pathToTrack = gitFileStatus.path;
            }
            else
            {
                var segs = gitFileStatus.path.Split('/');
                if (segs.Length <= 1)
                    return;
                pathToTrack = string.Join("/", segs.Take(segs.Length - 1));
            }

            if (pathsRegistered.Contains(pathToTrack))
                return;

            var parts = pathToTrack.Split('/');
            for (int i = parts.Length; i >= 1; i--)
            {
                string path = string.Join("/", parts.Take(i));
                if (pathsRegistered.Contains(path))
                    continue;

                pathsRegistered.Add(path);
                string guid = AssetDatabase.GUIDFromAssetPath(path).ToString();
                if (guid != EMPTY_GUI)
                    pathsGuidRegistered.Add(guid);
            }
        }

        private static (string status, Color statusColor, StatusType statusType) GetLabelWithColorByStatus(char status)
        {
            return status switch
            {
                'D' => ("Deleted", new Color(0.75f, 0.25f, 0.18f), StatusType.DELETED),
                'M' => ("Modified", new Color(0.14f, 0.48f, 0.74f), StatusType.MODIFIED),
                'T' => ("Type", new Color(0.14f, 0.62f, 0.66f), StatusType.TYPE_CHANGED),
                'R' => ("Renamed", new Color(0.58f, 0.26f, 0.68f), StatusType.RENAMED),
                'C' => ("Copied", new Color(0.68f, 0.56f, 0.12f), StatusType.COPIED),
                'A' => ("Added", new Color(0.18f, 0.58f, 0.28f), StatusType.NEW),
                _ => ($"Changed ({status})", new Color(0.45f, 0.45f, 0.45f), StatusType.UNKNOWN)
            };
        }

        /// <summary> Run a git/CLI command synchronously with full UTF-8 encoding support </summary>
        public static (string result, int status) ExecuteProcessTerminal(string argument, string term, string standardInput = null)
        {
            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = term,
                    Arguments = argument,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                    CreateNoWindow = true,
                    WorkingDirectory = ProjectRootPath
                };

                using var process = new Process { StartInfo = startInfo };
                process.Start();

                if (standardInput != null)
                {
                    byte[] utf8Bytes = Encoding.UTF8.GetBytes(standardInput);
                    process.StandardInput.BaseStream.Write(utf8Bytes, 0, utf8Bytes.Length);
                    process.StandardInput.BaseStream.Flush();
                    process.StandardInput.Close();
                }

                string output = process.StandardOutput.ReadToEnd();
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();

                if (process.ExitCode != 0 && !string.IsNullOrEmpty(error))
                {
                    string combined = string.IsNullOrEmpty(output) ? error : $"{error}\n{output}";
                    return (combined.Trim(), process.ExitCode);
                }

                return (output, process.ExitCode);
            }
            catch (Exception e)
            {
                Debug.LogError($"Versionator OS error running {term} {argument}: {e.Message}");
                return (e.Message, 1);
            }
        }

        /// <summary> Kept for API compatibility — UTF-8 safe async-streamed execution </summary>
        public static (string result, int status) ExecuteProcessTerminal2(string argument, string term)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = term,
                Arguments = argument,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                CreateNoWindow = true,
                WorkingDirectory = ProjectRootPath
            };

            var stdOutput = new StringBuilder();
            string stdError = "";

            using var process = new Process { StartInfo = startInfo };
            process.OutputDataReceived += (_, args) =>
            {
                if (args.Data != null)
                    stdOutput.AppendLine(args.Data);
            };

            try
            {
                process.Start();
                process.BeginOutputReadLine();
                stdError = process.StandardError.ReadToEnd();
                process.WaitForExit();
            }
            catch (Exception e)
            {
                return ($"OS error while executing {term} {argument}: {e.Message}", 1);
            }

            if (process.ExitCode == 0)
                return (stdOutput.ToString(), process.ExitCode);

            var message = new StringBuilder();
            if (!string.IsNullOrEmpty(stdError))
                message.AppendLine(stdError.Trim());
            if (stdOutput.Length > 0)
                message.AppendLine(stdOutput.ToString().Trim());

            return (message.ToString().Trim(), process.ExitCode);
        }

        #region Git actions

        public static void SaveProject()
        {
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();
        }

        public static bool AddFilesToStage(GitFileStatus[] files)
        {
            if (files == null || files.Length == 0)
            {
                SetStatus("No files selected to stage.", true);
                return false;
            }

            string[] paths = files.Select(f => $"\"{f.path.Replace("\"", "\\\"")}\"").ToArray();
            var exec = ExecuteProcessTerminal2($"add -A -- {string.Join(" ", paths)}", "git");

            if (exec.status == 0)
                return true;

            SetStatus($"Stage failed: {FirstLine(exec.result)}", true);
            Debug.LogWarning("Versionator git add failed: " + exec.result);
            return false;
        }

        /// <summary> Commit staged files using UTF-8 stdin (-F -) so quotes & Turkish chars always work </summary>
        public static bool CommitStagedFiles(string message)
        {
            string trimmed = (message ?? "").Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                SetStatus("Please enter a commit message.", true);
                EditorUtility.DisplayDialog("Commit message required", "Please write a short commit message before committing.", "OK");
                return false;
            }

            var exec = ExecuteProcessTerminal("commit -F -", "git", trimmed + "\n");

            if (exec.status != 0)
            {
                SetStatus($"Commit failed: {FirstLine(exec.result)}", true);
                Debug.LogWarning("Versionator git commit failed: " + exec.result);
                return false;
            }

            PlayerPrefs.DeleteKey(PREF_KEY_COMMIT_MESSAGE);
            SetStatus($"Committed: {FirstLine(trimmed)}");
            return true;
        }

        public static bool PushCommits()
        {
            if (isDetachedHead)
            {
                SetStatus("Detached HEAD — switch to a local branch before pushing.", true);
                EditorUtility.DisplayDialog("Detached HEAD", "You are not on a branch. Switch to a local branch before pushing.", "OK");
                return false;
            }

            var (_, _, upstream) = GetAheadBehind();
            string pushArg = !string.IsNullOrEmpty(upstream)
                ? "push"
                : $"push -u {ORIGIN_NAME} {currentBranchName}";

            var exec = ExecuteProcessTerminal(pushArg, "git");
            if (exec.status == 0)
            {
                SetStatus($"Pushed to {ORIGIN_NAME}/{currentBranchName} successfully.");
                return true;
            }

            SetStatus($"Push failed: {FirstLine(exec.result)}", true);
            Debug.LogWarning("Versionator git push failed: " + exec.result);
            return false;
        }

        public static (bool ok, string message) PullCurrentBranch()
        {
            if (isDetachedHead)
            {
                const string msg = "Detached HEAD — switch to a local branch before pulling.";
                SetStatus(msg, true);
                return (false, msg);
            }

            var exec = ExecuteProcessTerminal($"pull --ff-only {ORIGIN_NAME} {currentBranchName}", "git");
            if (exec.status == 0)
            {
                AssetDatabase.Refresh();
                string okMsg = string.IsNullOrWhiteSpace(exec.result) || exec.result.Contains("Already up to date")
                    ? "Already up to date."
                    : $"Pulled latest changes from {ORIGIN_NAME}/{currentBranchName}.";
                SetStatus(okMsg);
                return (true, okMsg);
            }

            // Friendly explanation instead of dangerous --allow-unrelated-histories
            string err = FirstLine(exec.result);
            if (exec.result != null && exec.result.Contains("Not possible to fast-forward"))
            {
                err = "Local and remote diverged. Pull/merge in terminal or GitHub Desktop.";
            }
            SetStatus($"Pull failed: {err}", true);
            Debug.LogWarning("Versionator git pull failed: " + exec.result);
            return (false, err);
        }

        public static (bool ok, string message) FetchAll()
        {
            var exec = ExecuteProcessTerminal("fetch --all --prune", "git");
            if (exec.status == 0)
            {
                SetStatus("Fetched latest status from remote.");
                return (true, "Fetched.");
            }

            string err = FirstLine(exec.result);
            SetStatus($"Fetch failed: {err}", true);
            Debug.LogWarning("Versionator git fetch failed: " + exec.result);
            return (false, err);
        }

        public static bool BranchExist(string branchName)
        {
            if (string.IsNullOrWhiteSpace(branchName))
                return false;

            var exec = ExecuteProcessTerminal2($"rev-parse --verify \"refs/heads/{branchName}\"", "git");
            return exec.status == 0;
        }

        public static bool CreateBranch(string branchName, string fromBranch, bool checkoutToBranch)
        {
            string safeName = (branchName ?? "").Trim();
            if (string.IsNullOrEmpty(safeName))
                return false;

            string arg = checkoutToBranch
                ? $"checkout -b \"{safeName}\" \"{fromBranch}\""
                : $"branch \"{safeName}\" \"{fromBranch}\"";

            var exec = ExecuteProcessTerminal2(arg, "git");
            if (exec.status != 0)
            {
                SetStatus($"Create branch failed: {FirstLine(exec.result)}", true);
                Debug.LogWarning($"Versionator create branch failed: {exec.result}");
                return false;
            }

            SetStatus(checkoutToBranch ? $"Created & switched to {safeName}." : $"Created branch {safeName}.");
            return true;
        }

        /// <summary> Revert tracked and/or untracked files (fixes untracked-only revert bug) </summary>
        public static bool RevertFiles(GitFileStatus[] files)
        {
            if (files == null || files.Length == 0)
                return false;

            var trackedPaths = new List<string>();
            var untrackedPaths = new List<string>();

            foreach (var file in files)
            {
                string quoted = $"\"{file.path.Replace("\"", "\\\"")}\"";
                if (file.trackedPathStatus == "??")
                    untrackedPaths.Add(quoted);
                else
                    trackedPaths.Add(quoted);
            }

            if (trackedPaths.Count > 0)
            {
                var exec = ExecuteProcessTerminal2($"checkout -- {string.Join(" ", trackedPaths)}", "git");
                if (exec.status != 0)
                {
                    SetStatus($"Revert failed: {FirstLine(exec.result)}", true);
                    Debug.LogWarning("Versionator revert tracked failed: " + exec.result);
                    return false;
                }
            }

            if (untrackedPaths.Count > 0)
            {
                var exec = ExecuteProcessTerminal2($"clean -f -q -- {string.Join(" ", untrackedPaths)}", "git");
                if (exec.status != 0)
                {
                    SetStatus($"Clean failed: {FirstLine(exec.result)}", true);
                    Debug.LogWarning("Versionator clean untracked failed: " + exec.result);
                    return false;
                }
            }

            AssetDatabase.Refresh();
            SetStatus($"Reverted {files.Length} {(files.Length == 1 ? "file" : "files")}.");
            return true;
        }

        public static bool SwitchToBranch(int branchIdx)
        {
            if (branchIdx < 0 || branchIdx >= branches.Count)
                return false;

            string branchName = branches[branchIdx];
            return SwitchToBranchByName(branchName);
        }

        public static bool SwitchToBranchByName(string branchName)
        {
            if (string.IsNullOrWhiteSpace(branchName) || branchName == NEW_BRANCH_OPTION)
                return false;

            var exec = ExecuteProcessTerminal2($"checkout \"{branchName}\"", "git");
            if (exec.status == 0)
            {
                AssetDatabase.Refresh();
                SetStatus($"Switched to {branchName}.");
                return true;
            }

            SetStatus($"Checkout failed: {FirstLine(exec.result)}", true);
            Debug.LogWarning("Versionator checkout failed: " + exec.result);
            return false;
        }

        #endregion

        public static string GetFullPath(this GitFileStatus gitFileStatus)
        {
            return Path.Combine(ProjectRootPath, gitFileStatus.path);
        }

        /// <summary> Cached check for git CLI availability (avoids spawning git on every asset import) </summary>
        public static bool HasGitCommandLineInstalled()
        {
            if (_hasGitInstalled.HasValue)
                return _hasGitInstalled.Value;

            try
            {
                var res = ExecuteProcessTerminal("--version", "git");
                _hasGitInstalled = res.status == 0;
            }
            catch
            {
                _hasGitInstalled = false;
            }

            if (!_hasGitInstalled.Value)
                Debug.LogError("\"git\" was not detected on PATH. Please install Git: https://git-scm.com/download");

            return _hasGitInstalled.Value;
        }

        public static string DecodeGitEscapedPath(string input)
        {
            return Regex.Replace(input, @"(?:\\\d{3})+", match =>
            {
                string[] octalValues = Regex.Matches(match.Value, @"\\(\d{3})")
                    .Select(m => m.Groups[1].Value)
                    .ToArray();

                byte[] bytes = Array.ConvertAll(octalValues, val => Convert.ToByte(val, 8));
                return Encoding.UTF8.GetString(bytes);
            });
        }

        private static string FirstLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "Unknown error";

            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return lines.Length > 0 ? lines[0].Trim() : "Unknown error";
        }
    }
}
