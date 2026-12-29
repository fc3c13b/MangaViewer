using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MangaViewer
{
    public partial class Form1 : Form, INavigationActions
    {
        // INavigationActions implementation (exact signature required)
        public void LoadCjForParent(string parentFolder)
        {
            // キー3経由: 既存 CJ を読み込んだ後に差分同期を行う
            LoadCjForParentInternal(parentFolder, autoCreate: true, syncOnLoad: true);
        }

        // 起動時用: 差分同期を行わず、CJ をそのまま読み込む
        internal void LoadCjForParentForStartup(string parentFolder)
        {
            LoadCjForParentInternal(parentFolder, autoCreate: true, syncOnLoad: false, isStartup: true);
        }

        private void LoadCjForParentInternal(string parentFolder, bool autoCreate, bool syncOnLoad, bool isStartup = false)
        {
            try
            {
                StartupHandler.WriteStartupLog($"[Form1] LoadCjForParent called: {parentFolder}, autoCreate={autoCreate}, syncOnLoad={syncOnLoad}");

                if (string.IsNullOrEmpty(parentFolder))
                {
                    StartupHandler.WriteStartupLog("[Form1] LoadCjForParent: empty parentFolder, returning.");
                    return;
                }

                if (_activeCjParentFolder == parentFolder && _activeCjData != null && !syncOnLoad)
                {
                    StartupHandler.WriteStartupLog($"[Form1] LoadCjForParent: already loaded for {parentFolder}, skipping.");
                    return;
                }

                var result = CjService.FindAndLoadCj(parentFolder);

                if (result.HasValue)
                {
                    _activeCjParentFolder = parentFolder;
                    _activeCjData = result.Value.data;
                    _activeDbFile = result.Value.cjFile;
                    StartupHandler.WriteStartupLog($"[KEY3] create from scratch=no parent={parentFolder}");

                    StartupHandler.WriteStartupLog(
                        $"[Form1] LoadCjForParent OK: cjFile={_activeDbFile}, " +
                        $"FoldersMapCount={_activeCjData.Folders.Count}");

                    // キー3経由: 読み込んだ CJ を基準に差分同期してからリストを再構築
                    if (syncOnLoad)
                    {
                        _ = SyncCjForParentAsync(parentFolder, _activeCjData);
                        return;
                    }

                    if (IsRankDisplayMode)
                        BuildRankFilteredListFromActiveCj();

                    // Load and display images if folders exist and not during startup background init
                    if (!isStartup && IsRankDisplayMode && _folderList.Count > 0 && _currentFolderIndex >= 0 && _initTask?.IsCompleted != false)
                    {
                        LoadAndSortImages(_folderList[_currentFolderIndex]);
                        _displayManager.ImagePaths = _imagePaths;
                        _displayManager.DisplayImages(_currentIndex);
                    }

                    _settings.LastRootFolder = parentFolder;
                    SettingsManager.Save(_settings);
                    ScheduleWindowTitleUpdate();
                }
                else if (autoCreate)
                {
                    StartupHandler.WriteStartupLog($"[KEY3] create from scratch=yes parent={parentFolder}");
                    StartupHandler.WriteStartupLog($"[Form1] LoadCjForParent: no CJ found for {parentFolder}, creating new.");
                    CreateCjForParent(parentFolder);
                }
                else
                {
                    // autoCreate=false → DB not found, do nothing so caller can handle.
                    StartupHandler.WriteStartupLog($"[Form1] LoadCjForParent: no CJ found for {parentFolder}, autoCreate=false.");
                }
            }
            catch (Exception ex)
            {
                StartupHandler.WriteErrorLog($"[Form1] LoadCjForParent error: {ex}");
            }
        }

        /// <summary>
        /// 共通CJ（ratings_common_cache.json）を現在の _activeCjData から更新・保存する。
        /// SyncCjForParentAsync / CreateCjForParentAsync から呼び出す。
        /// </summary>
        private void UpdateAndSaveCommonCache()
        {
            try
            {
                if (_activeCjData?.Folders == null) return;

                var commonCache = CjService.LoadCommonCache() ?? new Dictionary<string, CjService.CommonCacheEntry>();

                foreach (var kvp in _activeCjData.Folders)
                {
                    string folderName = System.IO.Path.GetFileName(kvp.Key);
                    var cjEntry = kvp.Value;

                    // 評価値が未設定の場合は共通CJを更新しない（既存値を保持）
                    if (cjEntry.Rating == -1)
                        continue;

                    commonCache[folderName] = new CjService.CommonCacheEntry
                    {
                        MaxReadVolIndex = cjEntry.MaxReadVolIndex,
                        MaxReadIndex = cjEntry.MaxReadIndex,
                        Rating = cjEntry.Rating,
                        UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    };
                }

                bool ok = CjService.SaveCommonCache(commonCache);
                StartupHandler.WriteStartupLog(
                    $"[CommonCache] Updated and saved: count={commonCache.Count}, success={ok}");
            }
            catch (Exception ex)
            {
                StartupHandler.WriteErrorLog($"[CommonCache] Failed to update: {ex}");
            }
        }

        private async Task SyncCjForParentAsync(string parentFolder, CjRoot existing)
        {
            var progressDialog = new CjProgressDialog(parentFolder);
            var progress = new Progress<(int current, int total, string folderName)>(
                p => progressDialog.ReportProgress(p.current, p.total, p.folderName));

            try
            {
                UpdateInfoLabelBase("CJ同期中…", "sync-cj:start");
                progressDialog.Show(this);

                var (cjPath, cjData, updated, added, removed) = await Task.Run(
                    () => CjService.SyncForParent(parentFolder, existing, progress));

                _activeCjParentFolder = parentFolder;
                _activeCjData = cjData;
                _activeDbFile = cjPath;

                StartupHandler.WriteStartupLog(
                    $"[Form1] SyncCjForParent done: updated={updated}, added={added}, removed={removed}, FoldersMapCount={cjData.Folders.Count}");

                // Track newly added folders for yellow highlight
                if (added > 0 && cjData.Folders != null)
                {
                    _syncAddedFolders.Clear();
                    foreach (var kvp in cjData.Folders.Where(kvp => kvp.Value.IsNew))
                        _syncAddedFolders.Add(System.IO.Path.GetFileName(kvp.Key));
                }

                if (IsRankDisplayMode)
                    BuildRankFilteredListFromActiveCj();

                if (IsRankDisplayMode && _folderList.Count > 0 && _currentFolderIndex >= 0)
                {
                    LoadAndSortImages(_folderList[_currentFolderIndex]);
                    _displayManager.ImagePaths = _imagePaths;
                    _displayManager.DisplayImages(_currentIndex);
                }

                // 共通CJを更新・保存
                UpdateAndSaveCommonCache();

                _settings.LastRootFolder = parentFolder;
                SettingsManager.Save(_settings);
                // Apply startup selection after list is ready
                ApplyStartupSelection();

                ScheduleWindowTitleUpdate();
                UpdateInfoLabelBase($"CJ同期完了: 更新{updated} 追加{added} 削除{removed}", "sync-cj:done");
            }
            catch (Exception ex)
            {
                StartupHandler.WriteErrorLog($"[Form1] SyncCjForParent error: {ex}");
                MessageBox.Show(this, "CJ同期エラー:\n" + ex.Message, "CJ エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
                UpdateInfoLabelBase("CJ同期に失敗しました。", "sync-cj:error");
            }
            finally
            {
                progressDialog.Close();
                progressDialog.Dispose();
            }
        }

        public void CreateCjForParent(string parentFolder)
        {
            if (string.IsNullOrWhiteSpace(parentFolder)) return;
            if (!Directory.Exists(parentFolder)) return;

            _ = CreateCjForParentAsync(parentFolder);
        }

        private async Task CreateCjForParentAsync(string parentFolder)
        {
            var progressDialog = new CjProgressDialog(parentFolder);
            var progress = new Progress<(int current, int total, string folderName)>(
                p => progressDialog.ReportProgress(p.current, p.total, p.folderName));

            try
            {
                UpdateInfoLabelBase("CJ作成中…", "create-cj:start");
                progressDialog.Show(this);

                var (cjPath, cjData) = await Task.Run(
                    () => CjService.CreateForParent(parentFolder, progress));

                _activeCjParentFolder = parentFolder;
                _activeCjData = cjData;
                _activeDbFile = cjPath;

                if (IsRankDisplayMode)
                    BuildRankFilteredListFromActiveCj();

                // Load and display images for the first folder if CJ was created successfully.
                if (IsRankDisplayMode && _folderList.Count > 0 && _currentFolderIndex >= 0)
                {
                    LoadAndSortImages(_folderList[_currentFolderIndex]);
                    _displayManager.ImagePaths = _imagePaths;
                    _displayManager.DisplayImages(_currentIndex);
                }

                // 共通CJを更新・保存
                UpdateAndSaveCommonCache();

                _settings.LastRootFolder = parentFolder;
                SettingsManager.Save(_settings);

                ScheduleWindowTitleUpdate();
                UpdateInfoLabelBase($"CJ作成完了: {parentFolder}", "create-cj:done");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "CJ作成エラー:\n" + ex.Message, "CJ エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
                UpdateInfoLabelBase("CJ作成に失敗しました。", "create-cj:error");
            }
            finally
            {
                progressDialog.Close();
                progressDialog.Dispose();
            }
        }

        private void SafeInvokeUI(Action action)
        {
            if (this.InvokeRequired)
                this.BeginInvoke(action);
            else
                action();
        }

        /// <summary>
        /// DBList モード用：アクティブ CJ から評価値フィルタリストを構築（FormNavigator 委譲）。
        /// </summary>
        internal void BuildRankFilteredListFromActiveCj()
        {
            FormNavigator.BuildRankFiltered(this);
        }
    }
}
