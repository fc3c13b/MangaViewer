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
        internal DisplayManager _displayManager = null!;
        internal Panel panelList = null!;
        internal ListBox listBoxFolders = null!;
        internal Label labelInfo = null!;
        internal Label labelCacheStatus = null!;

        internal List<string> _imagePaths = new List<string>();
        internal CbzManager? _cbzManager;
        internal int _currentIndex = 0;
        internal string _currentFolder = "";
        internal List<string> _folderList = new List<string>();
        internal int _currentFolderIndex = -1;
        internal bool _fullScreenMode = false;

        // DBList モード固定（モード切替廃止）
        public bool IsRankDisplayMode => true;

        private string _rootFolder = "";
        internal string RootFolder => _rootFolder;
        internal string? _activeDbFile = null;

        // オンメモリ CJ 保持 (FormNavigator からアクセス)
        // 「起動時に1回だけ」DB(JSON)を読み込み、以降は再読込しない（TASK09.29）。
        internal CjRoot? _activeCjData;
        internal string? _activeCjParentFolder;
        internal bool _dbLoadedOnce = false;  // 起動時のDB読み込みが完了したか（TASK09.29）

        // Startup background task (for graceful shutdown)
        internal Task? _initTask;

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

        private FormWindowState _savedWindowState = FormWindowState.Normal;
        private FormBorderStyle _savedFormBorderStyle = FormBorderStyle.Sizable;
        private Size _savedSize = new Size(Constants.InitialWidth, Constants.InitialHeight);

        internal Settings _settings = new Settings();
        
        /// <summary>
        /// 起動時に表示すべきコンテンツのフォルダリスト上のインデックスを解決して返す。
        /// 未評価を優先する設定では表示リスト内の最初の未評価フォルダを選ぶ。
        /// </summary>
        internal int ResolveStartupFolderIndex()
        {
            if (_folderList.Count == 0) return 0;

            if (_settings.StartupDisplayMode == 2)
                return StartupFolderSelector.FindFirstUnrated(_folderList, _activeCjData);

            PlaybackHistoryService.EnsureLoaded(_settings);

            string? recentFromHistory = PlaybackHistoryService.GetMostRecentFolderPath(_folderList);
            int idx = FindFolderIndexIgnoreCase(recentFromHistory);
            if (idx >= 0)
                return idx;

            idx = FindFolderIndexIgnoreCase(_settings.LastViewedFolderPath);
            if (idx >= 0)
                return idx;

            var diskSettings = SettingsManager.Load();
            idx = FindFolderIndexIgnoreCase(diskSettings.LastViewedFolderPath);
            return idx >= 0 ? idx : 0;
        }

        private int FindFolderIndexIgnoreCase(string? targetPath)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
                return -1;

            string normalizedTarget = Path.TrimEndingDirectorySeparator(targetPath.Trim());
            for (int i = 0; i < _folderList.Count; i++)
            {
                string candidate = Path.TrimEndingDirectorySeparator((_folderList[i] ?? string.Empty).Trim());
                if (string.Equals(candidate, normalizedTarget, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return -1;
        }

        /// <summary>
        /// 設定（StartupDisplayMode）に応じて、起動時に表示するコンテンツの
        /// リスト上の位置を決定し、画像を読み込んで表示する。
        /// </summary>
        private void ApplyStartupSelection()
        {
            if (_folderList.Count == 0) return;

            int index = ResolveStartupFolderIndex();
            if (index < 0 || index >= _folderList.Count) index = 0;
            _currentFolderIndex = index;
            _currentFolder = _folderList[_currentFolderIndex];
            LoadAndSortImages(_currentFolder);
            _displayManager.ImagePaths = _imagePaths;
            _displayManager.DisplayImages(_currentIndex);
        }
        internal readonly ImageService _imageService = new ImageService();
        internal FolderService? _folderService;
        internal System.Windows.Forms.Timer? _slideshowTimer = null;
        private System.Windows.Forms.Timer? _folderDebounceTimer;
        internal System.Windows.Forms.Timer? _cacheStatusTimer = null;
        private int _folderLoadGeneration;
        private int _cbzLoadGeneration;
        // Serializes volume transitions so concurrent key presses cannot corrupt ActiveCbxIndex.
        private readonly System.Threading.SemaphoreSlim _volumeTransitionGate = new(1, 1);
        private long _arrowNavSequence;
        private long _pendingArrowNavSequence;
        private long _pendingArrowNavScheduledAtMs;
        internal string _baseInfoLabelText = "フォルダを選択してください (キー1)";
        internal string? _cacheStatusLabelText;
        internal DateTime _cacheStatusExpiresAtUtc = DateTime.MinValue;
        internal string? _lastRenderedInfoLabelText;

        // ListBox scroll/draw helper (TASK09.25)
        private ListBoxScrollHelper? _listBoxScrollHelper;

        // Newly synced folder tracking for yellow highlight
        private HashSet<string> _syncAddedFolders = new HashSet<string>();

        // CBZ List overlay dialog (TASK09.31)
        private Panel? panelCbzListOverlay;
        private ListBox? listBoxCbzFiles;

        public bool IsSlideshowRunning => _slideshowTimer?.Enabled ?? false;
        public bool IsLeadingBlankPageEnabled { get; private set; }

        // -----------------------------------------------------------------
        // 先頭に空白ページを挿入/除外するサポート
        // -----------------------------------------------------------------
        /// <summary>
        /// 先頭に空白ページを入れるかどうかを切り替える。
        /// UiLayoutService.ToggleLeadingBlankPage から呼ばれる想定。
        /// </summary>
        /// <param name="enabled">true で空白ページを表示</param>
        public void SetLeadingBlankPageEnabled(bool enabled)
        {
            // 既に状態が同じなら何もしない
            if (IsLeadingBlankPageEnabled == enabled) return;
            IsLeadingBlankPageEnabled = enabled;
            // 空白ページを挿入する場合はインデックスを -1 に、除外する場合は 0 に設定
            _currentIndex = enabled ? -1 : 0;
            // 画像表示をリフレッシュ
            if (_imagePaths.Count > 0)
                _displayManager.DisplayImages(_currentIndex);
            else
                UpdateInfoLabelAfterToggle();
        }

        /// <summary>
        /// 空白ページの表示設定を切り替える。
        /// KeyboardInputHandler から呼び出す想定。
        /// </summary>
        // 既に別ファイルで実装されているため、ここでは不要

        public Form1()
        {
            InitializeComponent();
            this.Load += Form1_Load;

            this.KeyPreview = true;
            this.KeyDown += (s, e) =>
            {
                // L キー: CBZ/ZIP ファイル選択ダイアログの表示/非表示（TASK09.31）
                // CBZリストがフォーカスされていても、ここで優先的に処理して閉じる。
                if (!e.Control && !e.Alt && e.KeyCode == Keys.L)
                {
                    e.Handled = true;
                    if (IsCbzListVisible)
                        HideCbzSelectDialog();
                    else
                        ShowCbzSelectDialog();
                    return;
                }

                // ダイアログ表示中の Esc: ダイアログを閉じる（フルスクリーン切替を行わない）
                if (e.KeyCode == Keys.Escape && IsCbzListVisible)
                {
                    e.Handled = true;
                    this.HideCbzSelectDialog();
                    return;
                }

                // CBZ List 表示中の Enter: 選択確定（TASK09.31 バグ修正）
                if (IsCbzListVisible && e.KeyCode == Keys.Enter)
                {
                    e.Handled = true;
                    CbzListOnOk();
                    return;
                }

                // 上下キー：CBZ List 非表示時のみフォルダリスト操作（TASK09.31）
                // Alt/Ctrl 修飾付きの上下キーは、ナビゲーションの一元処理に委譲する。
                // ここで拾うと、同じキーが複数入口で処理される重複発火の原因になる。
                if ((e.KeyCode == Keys.Up || e.KeyCode == Keys.Down) && !IsCbzListVisible && !e.Alt && !e.Control)
                {
                    HandleFolderListArrowKey(e);
                    return;
                }

                KeyboardInputHandler.HandleKeyDown(e, this);
            };

            this.PreviewKeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down ||
                    e.KeyCode == Keys.Left || e.KeyCode == Keys.Right ||
                    e.KeyCode == Keys.Escape)
                    e.IsInputKey = true;
            };
        }

        private void HandleFolderListArrowKey(KeyEventArgs e)
        {
            if (_folderList == null || _folderList.Count == 0) return;

            // 上下キーのリスト移動を最優先にする。
            // 進行中のフォルダ読込結果は世代不一致で破棄し、入力応答を優先する。
            int canceledGeneration = System.Threading.Interlocked.Increment(ref _folderLoadGeneration);
            long seq = System.Threading.Interlocked.Increment(ref _arrowNavSequence);

            int current = listBoxFolders.SelectedIndex;
            if (current < 0)
                current = _currentFolderIndex >= 0 ? _currentFolderIndex : 0;

            int next = e.KeyCode switch
            {
                Keys.Up   => Math.Max(0, current - 1),
                Keys.Down => Math.Min(_folderList.Count - 1, current + 1),
                _         => current
            };

            StartupHandler.WriteStartupLog($"[KEY-NAV] phase=key seq={seq} key={e.KeyCode} from={current} to={next} cancelGen={canceledGeneration}");

            if (next == current)
            {
                StartupHandler.WriteStartupLog($"[KEY-NAV] phase=boundary seq={seq} index={current}");
                return;
            }

            _currentFolderIndex = next;
            listBoxFolders.SelectedIndex = next;

            if (string.IsNullOrEmpty(_folderList[next])) return;

            // デバウンスタイマーをリセット（1秒間キー操作がない場合に画像を表示）
            _folderDebounceTimer?.Stop();
            if (_folderDebounceTimer == null)
            {
                _folderDebounceTimer = new System.Windows.Forms.Timer { Interval = 1000 };
                _folderDebounceTimer.Tick += OnFolderDebounceTimerTick;
            }
            _folderDebounceTimer.Start();
            _pendingArrowNavSequence = seq;
            _pendingArrowNavScheduledAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            StartupHandler.WriteStartupLog($"[KEY-NAV] phase=debounce-start seq={seq} waitMs=1000 targetIndex={next}");
            e.Handled = true;
            e.SuppressKeyPress = true;
        }

        private async void OnFolderDebounceTimerTick(object? sender, EventArgs e)
        {
            if (_folderDebounceTimer == null) return;
            _folderDebounceTimer.Stop();

            long seq = System.Threading.Volatile.Read(ref _pendingArrowNavSequence);
            long scheduledAt = System.Threading.Volatile.Read(ref _pendingArrowNavScheduledAtMs);
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long waitedMs = scheduledAt > 0 ? Math.Max(0, nowMs - scheduledAt) : -1;
            StartupHandler.WriteStartupLog($"[KEY-NAV] phase=debounce-fire seq={seq} waitedMs={waitedMs} currentIndex={_currentFolderIndex}");

            if (_currentFolderIndex < 0 || _currentFolderIndex >= _folderList.Count)
                return;

            string folderPath = _folderList[_currentFolderIndex];
            StartupHandler.WriteStartupLog($"[KEY-NAV] phase=load-request seq={seq} folder={folderPath}");

            try
            {
                if (!await LoadAndSortImagesAsync(folderPath))
                {
                    StartupHandler.WriteStartupLog($"[KEY-NAV] phase=load-discarded seq={seq} reason=generation-mismatch folder={folderPath}");
                    return;
                }
            }
            catch (Exception ex)
            {
                StartupHandler.WriteStartupLog($"[KEY-NAV] phase=load-error seq={seq} error={ex.GetType().Name}");
                StartupHandler.WriteErrorLog($"[Form1] folder load failed: {ex}");
                UpdateInfoLabelBase("画像読み込みに失敗しました。", "folder-load-error");
                return;
            }

            StartupHandler.WriteStartupLog($"[KEY-NAV] phase=load-applied seq={seq} index={_currentFolderIndex}");
            DisplayImages(_currentIndex);
            ScheduleNavigationCbzPreload();
            ScheduleWindowTitleUpdate();
        }

        protected override bool ProcessCmdKey(ref Message m, Keys keyData)
        {
            // Ctrl/Alt の矢印は KeyboardInputHandler で一元処理する。
            // ここで重複すると、1 回のキー押下で同じナビゲーションが 2 回実行される。

            // 上下キーはフォームの Folder List への移動のみを担う（CBZ List 非表示時のみ）
            if (!IsCbzListVisible && (keyData == Keys.Up || keyData == Keys.Down))
            {
                var e = new KeyEventArgs(keyData);
                HandleFolderListArrowKey(e);
                return e.Handled;
            }

            return base.ProcessCmdKey(ref m, keyData);
        }

        private void Form1_Load(object? sender, EventArgs e)
        {
            StartupHandler.Initialize(this);
        }

        internal void EnsureBasicLayout()
        {
            UiLayoutService.EnsureBasicLayout(this);
        }


        internal void LoadAndSortImages(string folderPath, bool isStartup = false)
        {
            // フォルダ移動開始時に即キャンセル（古い currentIndex での遅延起動を防ぐ）
            _cbzManager?.CancelBackgroundListPreload();
            RememberCurrentPlaybackPosition();
            _currentFolder = folderPath;
            ImageLoader.Load(this, forceRestoreFromHistory: isStartup);
            ApplyPlaybackStartPosition(forceRestore: isStartup);
        }

        internal async Task<bool> LoadAndSortImagesAsync(string folderPath, bool isStartup = false)
        {
            int loadGeneration = System.Threading.Interlocked.Increment(ref _folderLoadGeneration);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            StartupHandler.WriteStartupLog($"[KEY-NAV] phase=load-start gen={loadGeneration} folder={folderPath}");

            // フォルダ移動開始時に即キャンセル（古い currentIndex での遅延起動を防ぐ）
            _cbzManager?.CancelBackgroundListPreload();

            RememberCurrentPlaybackPosition();
            _currentFolder = folderPath;

            await Task.Run(() => ImageLoader.Load(this, forceRestoreFromHistory: isStartup)).ConfigureAwait(false);

            sw.Stop();

            int latestGeneration = System.Threading.Volatile.Read(ref _folderLoadGeneration);
            if (loadGeneration != latestGeneration)
            {
                StartupHandler.WriteStartupLog($"[KEY-NAV] phase=load-finish gen={loadGeneration} result=discarded latestGen={latestGeneration} elapsedMs={sw.ElapsedMilliseconds}");
                return false;
            }

            StartupHandler.WriteStartupLog($"[KEY-NAV] phase=load-finish gen={loadGeneration} result=applied elapsedMs={sw.ElapsedMilliseconds}");

            ApplyPlaybackStartPosition(forceRestore: isStartup);
            return true;
        }

        internal async Task<bool> SwitchToNextCbxAsync()
        {
            return await CbzFormBridge.SwitchToNextAsync(this).ConfigureAwait(false);
        }

        internal async Task<bool> SwitchToPreviousCbxAsync()
        {
            return await CbzFormBridge.SwitchToPreviousAsync(this).ConfigureAwait(false);
        }

        internal void ScheduleNavigationCbzPreload()
        {
            CbzFormBridge.ScheduleNavigationPreload(this);
        }

        internal void ScheduleWindowTitleUpdate()
        {
            WindowTitleBuilder.ScheduleUpdate(this);
        }

        internal void UpdateWindowTitle()
        {
            WindowTitleBuilder.Update(this);
        }

        private void InitializeComponent()
        {
            this.Text = Constants.AppTitle;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Size = new Size(Constants.InitialWidth, Constants.InitialHeight);
            this.MinimumSize = new Size(Constants.MinWidth, Constants.MinHeight);
            this.BackColor = Color.Black;

            labelInfo = new Label { Text = "フォルダを選択してください (キー1)", AutoSize = true, ForeColor = Color.White, BackColor = Color.FromArgb(64, 64, 64) };
            this.Controls.Add(labelInfo);

            labelCacheStatus = new Label { Text = "", AutoSize = true, ForeColor = Color.Yellow, BackColor = Color.FromArgb(64, 64, 64) };
            this.Controls.Add(labelCacheStatus);

            panelList = new Panel { BackColor = Color.FromArgb(30, 30, 30), BorderStyle = BorderStyle.FixedSingle };
            this.Controls.Add(panelList);

            listBoxFolders = new ListBox
            {
                BackColor = Color.FromArgb(40, 40, 40), ForeColor = Color.White,
                BorderStyle = BorderStyle.None, Font = new Font("Meiryo UI", 9F),
                SelectionMode = SelectionMode.One, HorizontalScrollbar = true, TabStop = false,
                DrawMode = DrawMode.OwnerDrawFixed
            };

            listBoxFolders.KeyDown += (s, e) =>
            {
                if (!IsCbzListVisible && !e.Control && !e.Alt && (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down))
                {
                    HandleFolderListArrowKey(e);
                    return;
                }

                KeyboardInputHandler.HandleKeyDown(e, this);
            };

            // リストにフォーカスがある時の文字キー入力によるインクリメンタルサーチジャンプを無効化
            listBoxFolders.KeyPress += (s, e) =>
            {
                e.Handled = true;
            };

            // TASK09.25: ListBoxScrollHelper handles DrawItem + scroll animation
            _listBoxScrollHelper = new ListBoxScrollHelper(listBoxFolders, panelList, ResolveItemColor);

            listBoxFolders.SelectedIndexChanged += (s, e) =>
            {
                if (listBoxFolders.SelectedIndex >= 0 && _folderList.Count > 0)
                {
                    _currentFolderIndex = listBoxFolders.SelectedIndex;
                    // Start scroll animation for newly selected row
                    ResetScrollAnimation();
                    // 上下キー移動中はフォーカス移動のみ行う。
                    // 先読み/タイトル更新をここで走らせると、1秒デバウンス前にI/Oが発生する。
                }
            };

            listBoxFolders.PreviewKeyDown += (s, e) =>
            {
                Keys code = e.KeyCode;
                if (code == Keys.Up || code == Keys.Down ||
                    code == Keys.Left || code == Keys.Right)
                {
                    e.IsInputKey = true;
                }
            };

            panelList.Controls.Add(listBoxFolders);

            UpdateLayout();
            this.Resize += (s, e) => UpdateLayout();
        }

        internal int BeginCbzLoadGeneration()
        {
            return System.Threading.Interlocked.Increment(ref _cbzLoadGeneration);
        }

        internal bool IsLatestCbzLoadGeneration(int generation)
        {
            return generation == System.Threading.Volatile.Read(ref _cbzLoadGeneration);
        }

        internal System.Threading.SemaphoreSlim VolumeTransitionGate => _volumeTransitionGate;

        internal void UpdateInfoLabelBase(string text, string source = "base")
        {
            UiStateService.UpdateInfoLabelBase(this, text, source);
        }

        internal void UpdateCacheStatusLabel(string cbzPath, string status)
        {
            void Apply()
            {
                UiStateService.UpdateCacheStatusLabel(this, cbzPath, status);
            }

            if (InvokeRequired)
                BeginInvoke((Action)Apply);
            else
                Apply();
        }

        internal void DisplayImages(int startIndex)
        {
            _displayManager.ImagePaths = _imagePaths;
            _displayManager.DisplayImages(startIndex);

            PlaybackStateService.OnPageDisplayed(this, startIndex);

            UpdateInfoLabelBase(UiStateService.BuildDisplayInfoText(this));

            CbzFormBridge.TriggerPreloadNearEnd(this, startIndex);

            // Alternate trigger path: if normal navigation hook was missed,
            // enforce focused/next title warmup from display path as well.
            ScheduleNavigationCbzPreload();
        }

        internal void UpdateLayout()
        {
            UiLayoutService.UpdateLayout(this);
        }

        // Color resolver for folder list items (green > yellow > white priority)
        private Color ResolveItemColor(string displayText)
        {
            // Extract the folder name from display text like "[120][-](5) Title"
            int lastSpace = displayText.LastIndexOf(' ');
            string folderName = lastSpace >= 0 ? displayText.Substring(lastSpace + 1) : displayText;

            // Priority 1: Green for read-complete folders (check via _activeCjData if possible)
            if (_activeCjData?.Folders != null)
            {
                // スナップショットを取得（スレッドセーフな列挙）
                var folders = _activeCjData.Folders;
                var snapshot = new Dictionary<string, CjFolderEntry>(folders, folders.Comparer);
                
                foreach (var kvp in snapshot)
                {
                    string entryName = System.IO.Path.GetFileName(kvp.Key);
                    if (entryName == folderName && kvp.Value.IsReadComplete)
                        return Color.LimeGreen;
                }
            }

            // Priority 2: Yellow/Goldenrod for newly synced folders
            if (_syncAddedFolders.Contains(folderName))
                return Color.Goldenrod;

            // Default: use ListBox's ForeColor (typically white)
            return listBoxFolders.ForeColor;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Save playback position for next launch.
            try
            {
                RememberCurrentPlaybackPosition();
                PlaybackHistoryService.Save();
                SettingsManager.Save(_settings);
            }
            catch
            {
                // 保存失敗時も終了は継続
            }

            // Flush all pending logs and copy to app-live.log (AI reading).
            LogWriter.Shutdown();

            // Stop timers to prevent further UI operations.
            _folderDebounceTimer?.Stop();
            _slideshowTimer?.Stop();
            _cacheStatusTimer?.Stop();

            // Wait for startup background task with a simple timeout so Windows doesn't hang.
            var initTask = _initTask;
            if (initTask != null && !initTask.IsCompleted)
            {
                try { initTask.Wait(5000); } catch { /* ignore */ }
            }

            // Clean up resources.
            // DisplayManager を先に Dispose して PictureBox.Image を null にしてから
            // ImageService の Bitmap を破棄する（逆順だと表示中の Bitmap が破棄されて
            // OnPaint で ArgumentException が発生する）。
            try { _displayManager?.Dispose(); } catch { }
            try { _imageService?.Dispose(); } catch { }

            base.OnFormClosing(e);
        }

        public void ToggleFullScreen()
        {
            UiLayoutService.ToggleFullScreen(this);
        }

        public void ToggleLeadingBlankPage()
        {
            UiLayoutService.ToggleLeadingBlankPage(this);
        }

        // Shared label update for DisplayImages/ToggleFullScreen.
        internal void UpdateInfoLabelAfterToggle()
        {
            UiStateService.UpdateInfoLabelAfterToggle(this);
        }

        internal void SetFullScreenMode(bool enabled)
        {
            _fullScreenMode = enabled;

            if (_fullScreenMode)
            {
                _savedFormBorderStyle = this.FormBorderStyle;
                _savedWindowState = this.WindowState;
                _savedSize = this.Size;
                this.FormBorderStyle = FormBorderStyle.None;
                this.WindowState = FormWindowState.Maximized;
            }
            else
            {
                this.FormBorderStyle = _savedFormBorderStyle;
                this.WindowState = _savedWindowState;
                this.Size = _savedSize;
            }
        }

        // 先頭空白ページフラグ（既存の実装がある場合はここで保持）
        private bool _isLeadingBlankPageEnabled = false;

        /// <summary>
        /// 先頭空白ページの有無を取得するヘルパー。
        /// </summary>
        public bool GetLeadingBlankPageEnabled() => _isLeadingBlankPageEnabled;
        // 先頭空白ページの有無取得メソッドは別ファイルに実装されているため、ここでは削除

        #region INavigationActions implementation (thin wrappers → FormNavigator)

        public int ImageCount => _imagePaths.Count;
        public int DisplayCount => _settings.DisplayCount;
        public int FolderListCount => _folderList.Count;
        public string CurrentFolder => _currentFolder;

        internal string GetPlaybackTitleKey()
        {
            return PlaybackStateService.GetTitleKey(this);
        }

        internal int GetRememberedPlaybackIndex()
        {
            return PlaybackStateService.GetRememberedIndex(this);
        }

        internal void ApplyPlaybackStartPosition(bool forceRestore = false)
        {
            PlaybackStateService.ApplyStartPosition(this, forceRestore);
        }

        internal void RememberCurrentPlaybackPosition()
        {
            PlaybackStateService.RememberCurrent(this);
        }

        // Root folder dialog + ChangeRootFolder delegated.
        public void ShowRootFolderDialog()
        {
            var pickerResult = IsolatedFolderPicker.ShowDialog(this);
            if (pickerResult.Status == IsolatedFolderPickerStatus.Selected)
            {
                FormNavigator.ChangeRootFolder(this, pickerResult.SelectedPath);
                return;
            }

            if (pickerResult.Status == IsolatedFolderPickerStatus.Failed)
            {
                StartupHandler.WriteErrorLog(
                    $"[ShowRootFolderDialog] isolated folder picker failed: exitCode={pickerResult.ExitCode} error={pickerResult.ErrorOutput}");

                MessageBox.Show(
                    this,
                    "フォルダー選択ダイアログが異常終了しました。外部シェル拡張の影響が疑われます。",
                    "フォルダー選択エラー",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        public void ChangeRootFolder(string rootPath)
        {
            FormNavigator.ChangeRootFolder(this, rootPath);
        }

        // Navigation: delegate to FormNavigator.
        public void NavigateBackwardTwoPages()
        {
            if (_imagePaths.Count > 0)
            {
                _currentIndex -= _displayManager.NavigationStep;
                if (_currentIndex < 0) _currentIndex = 0;
                DisplayImages(_currentIndex);
            }
        }

        public void NavigateForwardTwoPages()
        {
            FormNavigator.NavigateForward(this, 2);
        }

        public void NavigateFolderUp()
        {
            HandleFolderListArrowKey(new KeyEventArgs(Keys.Up));
        }

        public void NavigateFolderDown()
        {
            HandleFolderListArrowKey(new KeyEventArgs(Keys.Down));
        }

        public async Task NavigateFolderBy(int delta)
        {
            await FormNavigator.NavigateFolderBy(this, delta);
        }

        public async Task NavigateFolders(int delta)
        {
            await FormNavigator.NavigateFolderBy(this, delta);
        }

        public async Task NavigateToNextUnrated()
        {
            await FormNavigator.NavigateToNextUnrated(this);
        }

        public void SetDisplayCount(int count)
        {
            FormNavigator.SetDisplayCount(this, count);
        }

        // CBZ List overlay dialog (TASK09.31)
        public void ToggleCbzListDialog()
        {
            if (IsCbzListVisible)
            {
                HideCbzSelectDialog();
            }
            else
            {
                ShowCbzSelectDialog();
            }
        }

        public void ShowCbzSelectDialog()
        {
            if (panelCbzListOverlay == null)
            {
                panelCbzListOverlay = CbzDialogLayout.CreateOverlay(this);
                listBoxCbzFiles = panelCbzListOverlay.Controls.OfType<ListBox>().FirstOrDefault();
            }

            if (listBoxCbzFiles != null)
            {
                CbzSelectionBridge.PopulateSelectionList(this, _cbzManager, listBoxCbzFiles);
            }

            if (panelCbzListOverlay != null && listBoxCbzFiles != null)
            {
                CbzDialogLayout.Layout(this, panelCbzListOverlay, listBoxCbzFiles);
                panelCbzListOverlay.Visible = true;
                panelCbzListOverlay.BringToFront();
                listBoxCbzFiles.Focus();
            }
        }

        private void ListBoxCbzFiles_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (listBoxCbzFiles != null && listBoxCbzFiles.SelectedIndex >= 0)
            {
                string? selectedFile = listBoxCbzFiles.SelectedItem?.ToString();
                CbzSelectionBridge.LoadSelectedCbz(this, selectedFile, RememberCurrentPlaybackPosition);
            }
        }

        public void HideCbzSelectDialog()
        {
            if (panelCbzListOverlay != null)
            {
                panelCbzListOverlay.Visible = false;
            }

            if (listBoxCbzFiles != null)
            {
                listBoxCbzFiles.SelectedIndex = -1;
            }

            this.Select();
            this.Focus();
        }

        public bool IsCbzListVisible => panelCbzListOverlay?.Visible ?? false;

        #endregion

        // Implementing missing methods from INavigationActions
        public void ShowSettingsDialog()
        {
            FormNavigator.ShowSettingsDialog(this);
        }

        public void NavigateForward(int pageCount)
        {
            FormNavigator.NavigateForward(this, pageCount);
        }

        public void NavigateBackward(int pageCount)
        {
            FormNavigator.NavigateBackward(this, pageCount);
        }

        public void StartSlideshow()
        {
            UiBehaviorService.StartSlideshow(this);
        }

        public void StopSlideshow()
        {
            UiBehaviorService.StopSlideshow(this);
        }

        public void NavigateCbzNext()
        {
            FormNavigator.NavigateCbzNext(this);
        }

        public void NavigateCbzPrev()
        {
            FormNavigator.NavigateCbzPrev(this);
        }

        public void CopyCurrentNameToClipboard()
        {
            UiBehaviorService.CopyCurrentNameToClipboard(this);
        }

        private void CbzListOnOk()
        {
            if (listBoxCbzFiles != null && listBoxCbzFiles.SelectedItem != null)
            {
                string? selectedFile = listBoxCbzFiles.SelectedItem?.ToString();
                CbzSelectionBridge.LoadSelectedCbz(this, selectedFile, RememberCurrentPlaybackPosition);
            }
        }

        private void ResetScrollAnimation()
        {
            _listBoxScrollHelper?.ResetScrollAnimation();
        }

        public void ShowRarProcessDialog()
        {
            StartupHandler.WriteStartupLog($"[RarProcess] ShowRarProcessDialog called, _currentFolder={_currentFolder}");
            if (string.IsNullOrEmpty(_currentFolder) || !Directory.Exists(_currentFolder))
            {
                StartupHandler.WriteStartupLog($"[RarProcess] Folder invalid or empty");
                MessageBox.Show(this, "フォルダが選択されていません。", "RAR分割処理", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var items = RarProcessor.ScanRarFiles(_currentFolder);
            StartupHandler.WriteStartupLog($"[RarProcess] ScanRarFiles returned {items.Count} items");
            if (items.Count == 0)
            {
                MessageBox.Show(this, "処理対象の RAR ファイルが見つかりません。\n（フォルダを2つ以上含む RAR ファイルのみ対象）", "RAR分割処理", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dialog = new RarProcessDialog(items))
            {
                var result = dialog.ShowDialog(this);
                if (result == DialogResult.OK)
                {
                    // RAR処理完了後、CJデータベースを再同期してフォルダリストを更新
                    if (IsRankDisplayMode && _activeCjData != null && !string.IsNullOrEmpty(_activeCjParentFolder))
                    {
                        // CJを再同期（差分更新）
                        var (cjPath, syncedData, updated, added, removed) = CjService.SyncForParent(
                            _activeCjParentFolder,
                            _activeCjData,
                            null // progressは使用しない
                        );

                        StartupHandler.WriteStartupLog(
                            $"[RarProcess] CJ再同期完了: updated={updated}, added={added}, removed={removed}");

                        // メモリ内のCJデータを更新
                        _activeCjData = syncedData;

                        // フォルダリストを再構築
                        FormNavigator.BuildRankFiltered(this);

                        // 現在のフォルダの画像を再読み込み
                        if (_folderList.Count > 0 && _currentFolderIndex >= 0)
                        {
                            LoadAndSortImages(_folderList[_currentFolderIndex]);
                            _displayManager.ImagePaths = _imagePaths;
                            _displayManager.DisplayImages(_currentIndex);
                        }
                    }
                    ScheduleWindowTitleUpdate();
                }
            }
        }

        public void ShowCommonCacheDialog()
        {
            var data = CjService.LoadCommonCache() ?? new Dictionary<string, CjService.CommonCacheEntry>();
            
            using (var dialog = new CommonCacheDialog(data))
            {
                dialog.ShowDialog(this);
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
        }
    }
}
