using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace MangaViewer
{
    public class CbzManager : IDisposable
    {
        private List<string> _cbxFiles = new();
        private int _activeCbxIndex;
        private List<string> _currentImagePaths = new();
        private string? _currentFolder;
        private string? _loadedCbzFile;
        private readonly CbzCacheCoordinator _cacheCoordinator = new();

        private string _cacheRootArea1 => _cacheCoordinator.CacheRootArea1;
        private string _cacheRootArea2 => _cacheCoordinator.CacheRootArea2; internal string CacheRootArea2 => _cacheRootArea2;

        private const int CurrentTitleCacheTargetCount = 3;
        private const int NextTitleCacheTargetCount = 2;
        internal const string CacheCompleteMarkerFileName = ".complete";
        private static readonly SemaphoreSlim SlowSourceExtractionLock = new(1, 1);

        internal List<string> CbxFiles
        {
            get => _cbxFiles;
            set => _cbxFiles = value;
        }

        internal int ActiveCbxIndex
        {
            get => _activeCbxIndex;
            set => _activeCbxIndex = value;
        }

        internal List<string> CurrentImagePaths
        {
            get => _currentImagePaths;
            set => _currentImagePaths = value;
        }

        internal string? CurrentFolder
        {
            get => _currentFolder;
            set => _currentFolder = value;
        }

        internal string? LoadedCbzFile
        {
            get => _loadedCbzFile;
            set => _loadedCbzFile = value;
        }

        // A cache directory is immutable while the application is running.  Keep the
        // sorted file list in memory so repeated navigation never re-enumerates it.
        private readonly CbzPreloadCoordinator _preloadCoordinator = new();
        private readonly CbzExtractionService _extraction;
        private readonly CbzCacheTrimmer _trimmer;
        private readonly CbzRecoveryService _recovery;
        internal CbzCacheCoordinator CacheCoordinator => _cacheCoordinator;


        /// <summary>
        /// true = CBZの完全展開を待ってから表示（案A'実装以前の従来動作）。
        /// false = 進捗展開(案A')で展開中でも表示を開始する。
        /// </summary>
        internal bool WaitForFullCbzDownload { get; set; } = false;

        internal void CancelCurrentProgressive() => _extraction.CancelCurrentProgressive();

        /// <summary>展開キャッシュの追加・削除後に、UIへ表示更新を通知する。</summary>
        public event Action? CacheChanged;
        /// <summary>CBZ読み出し・展開中の状態をUIへ通知する。ファイル名とメッセージをセットする。</summary>
        public event Action<string, string>? CacheStatusChanged; internal Action<string, string>? CacheStatusCallback => CacheStatusChanged;


        public CbzManager()
        {
            _extraction = new CbzExtractionService(this);
            _trimmer = new CbzCacheTrimmer(this, _preloadCoordinator);
            _recovery = new CbzRecoveryService(this, _extraction);
        }

        /// <summary>
        /// アプリ起動時に全てのCBZ展開キャッシュを削除します。
        /// </summary>
        public static void ClearAllCache()
        {
            CbzCacheTrimmer.ClearAllCache();
        }

        /// <summary>
        /// Initialize for a folder with .cbz/.zip files. Returns true if CBZ mode is active.
        /// </summary>
        public bool InitializeForFolder(string folderPath, string? preferredCbzFile = null, bool forceReset = true)
        {
            LogWriter.WriteStartupLog($"[CBZ] InitializeForFolder START folder={folderPath} forceReset={forceReset}");

            if (!forceReset && string.Equals(CurrentFolder, folderPath, StringComparison.OrdinalIgnoreCase) && CbxFiles.Any())
            {
                RefreshCurrentImagePaths(extractEvenIfEmpty: false);
                return CurrentImagePaths.Any();
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            Reset();

            try
            {
                if (!Directory.Exists(folderPath))
                    return false;

                CurrentFolder = folderPath;
                long t0 = sw.ElapsedMilliseconds;
                var cbzs = Directory.GetFiles(folderPath, "*.*", SearchOption.TopDirectoryOnly)
                                    .Where(ArchiveExtensions.IsArchive)
                                    .OrderBy(f => f, new CbzVolumeComparer())
                                    .ToList();
                long tScanEnd = sw.ElapsedMilliseconds;

                return InitializeFromScannedFiles(folderPath, preferredCbzFile, cbzs, sw, tScanEnd - t0, tScanEnd);
            }
            catch
            {
                // If we can't read folder or scan files, treat as no CBZ.
                Reset();
                return false;
            }
        }

        /// <summary>
        /// スキャン済みの CBZ ファイルリストを渡して初期化する。
        /// ImageLoader が既に Directory.GetFiles を実行済みの場合に重複スキャンを防ぐ。
        /// </summary>
        public bool InitializeForFolder(string folderPath, string? preferredCbzFile, IReadOnlyList<string> preScannedCbzFiles, bool forceReset = true, int? preferredVolIndex = null)
        {
            LogWriter.WriteStartupLog($"[CBZ] InitializeForFolder START folder={folderPath} forceReset={forceReset} (pre-scanned={preScannedCbzFiles.Count})");

            if (!forceReset && string.Equals(CurrentFolder, folderPath, StringComparison.OrdinalIgnoreCase) && CbxFiles.Any())
            {
                RefreshCurrentImagePaths(extractEvenIfEmpty: false);
                return CurrentImagePaths.Any();
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            Reset();

            try
            {
                CurrentFolder = folderPath;
                var cbzs = preScannedCbzFiles
                    .Where(ArchiveExtensions.IsArchive)
                    .OrderBy(f => f, new CbzVolumeComparer())
                    .ToList();

                return InitializeFromScannedFiles(folderPath, preferredCbzFile, cbzs, sw, 0, sw.ElapsedMilliseconds, preferredVolIndex);
            }
            catch
            {
                Reset();
                return false;
            }
        }

        /// <summary>スキャン済みリストから初期化する共通処理。</summary>
        private bool InitializeFromScannedFiles(string folderPath, string? preferredCbzFile, List<string> cbzs,
            System.Diagnostics.Stopwatch sw, long scanMs, long tScanEnd, int? preferredVolIndex = null)
        {
            if (cbzs.Count == 0)
                return false;

            LogWriter.WriteStartupLog($"[CBZ] Scan complete: {cbzs.Count} CBZ files found in {folderPath}");
            CbxFiles = cbzs;
            ActiveCbxIndex = 0;

            int preferredIndex = -1;
            if (!string.IsNullOrWhiteSpace(preferredCbzFile))
            {
                preferredIndex = CbxFiles.FindIndex(x => string.Equals(x, preferredCbzFile, StringComparison.OrdinalIgnoreCase));
                if (preferredIndex < 0)
                {
                    string preferredFileName = Path.GetFileName(preferredCbzFile);
                    if (!string.IsNullOrWhiteSpace(preferredFileName))
                        preferredIndex = CbxFiles.FindIndex(x => string.Equals(Path.GetFileName(x), preferredFileName, StringComparison.OrdinalIgnoreCase));
                }
            }

            if (preferredIndex >= 0)
            {
                ActiveCbxIndex = preferredIndex;
            }
            else if (preferredVolIndex.HasValue && preferredVolIndex.Value >= 0)
            {
                ActiveCbxIndex = Math.Clamp(preferredVolIndex.Value, 0, CbxFiles.Count - 1);
                LogWriter.WriteStartupLog($"[CBZ] LastCbzFile not found; fallback to MaxReadVolIndex={preferredVolIndex.Value} -> activeIndex={ActiveCbxIndex} file={Path.GetFileName(CbxFiles[ActiveCbxIndex])}");
            }

            RefreshCurrentImagePaths(extractEvenIfEmpty: true);

            long tRefreshEnd = sw.ElapsedMilliseconds;
            LogWriter.WriteStartupLog($"[PROF] CbzManager.InitializeForFolder total={tRefreshEnd}ms scan={scanMs}ms refresh={tRefreshEnd - tScanEnd}ms cbzCount={cbzs.Count} folder={folderPath}");

            return CurrentImagePaths.Any();
        }

        /// <summary>
        /// Public accessor for current image paths (used by Form1).
        /// </summary>
        public List<string> GetCurrentImagePaths()
        {
            RefreshCurrentImagePaths(extractEvenIfEmpty: false);
            return CurrentImagePaths;
        }

        /// <summary>
        /// When user reaches the end of current images, try to switch to next CBZ.
        /// </summary>
        public List<string> MoveToNextCbxIfEndReached()
        {
            if (CbxFiles.Count <= 1) return CurrentImagePaths;

            ActiveCbxIndex++;
            if (ActiveCbxIndex >= CbxFiles.Count)
            {
                ActiveCbxIndex = CbxFiles.Count - 1;
                RefreshCurrentImagePaths(extractEvenIfEmpty: false);
                return CurrentImagePaths;
            }

            RefreshCurrentImagePaths(extractEvenIfEmpty: false);
            if (CurrentImagePaths.Count == 0 && TryRecoverToPlayableCbx(preferNext: true))
                return CurrentImagePaths;
            return CurrentImagePaths;
        }

        /// <summary>
        /// When user reaches the start of current images, try to switch to previous CBZ.
        /// </summary>
        public List<string> MoveToPreviousCbxIfAtStart()
        {
            if (CbxFiles.Count <= 1) return CurrentImagePaths;

            ActiveCbxIndex--;
            if (ActiveCbxIndex < 0)
            {
                ActiveCbxIndex = 0;
                RefreshCurrentImagePaths(extractEvenIfEmpty: false);
                return CurrentImagePaths;
            }

            RefreshCurrentImagePaths(extractEvenIfEmpty: false);
            if (CurrentImagePaths.Count == 0 && TryRecoverToPlayableCbx(preferNext: false))
                return CurrentImagePaths;
            return CurrentImagePaths;
        }

        /// <summary>
        /// 次のCBZに強制的に切り替えます。先頭画像のパスを返します（失敗時はnull）。
        /// </summary>
        public string? SwitchToNextCbx()
        {
            if (CbxFiles.Count <= 1) return null;

            int beforeIndex = ActiveCbxIndex;
            LogWriter.WriteStartupLog($"[CBZ] switchToNext before={beforeIndex} count={CbxFiles.Count} current={Path.GetFileName(CbxFiles[beforeIndex])}");

            ActiveCbxIndex++;
            if (ActiveCbxIndex >= CbxFiles.Count)
            {
                ActiveCbxIndex = CbxFiles.Count - 1;
                LogWriter.WriteStartupLog($"[CBZ] switchToNext clamp after={ActiveCbxIndex} file={Path.GetFileName(CbxFiles[ActiveCbxIndex])}");
                return null;
            }

            RefreshCurrentImagePaths(extractEvenIfEmpty: true);
            if (CurrentImagePaths.Count == 0 && TryRecoverToPlayableCbx(preferNext: true))
                return CurrentImagePaths.FirstOrDefault();
            LogWriter.WriteStartupLog($"[CBZ] switchToNext result after={ActiveCbxIndex} file={Path.GetFileName(CbxFiles[ActiveCbxIndex])} images={CurrentImagePaths.Count}");
            return CurrentImagePaths.FirstOrDefault();
        }

        /// <summary>
        /// 前のCBZに強制的に切り替えます。先頭画像のパスを返します（失敗時はnull）。
        /// </summary>
        public string? SwitchToPreviousCbx()
        {
            if (CbxFiles.Count <= 1) return null;

            int beforeIndex = ActiveCbxIndex;
            LogWriter.WriteStartupLog($"[CBZ] switchToPrev before={beforeIndex} count={CbxFiles.Count} current={Path.GetFileName(CbxFiles[beforeIndex])}");

            ActiveCbxIndex--;
            if (ActiveCbxIndex < 0)
            {
                ActiveCbxIndex = 0;
                LogWriter.WriteStartupLog($"[CBZ] switchToPrev clamp after={ActiveCbxIndex} file={Path.GetFileName(CbxFiles[ActiveCbxIndex])}");
                return null;
            }

            RefreshCurrentImagePaths(extractEvenIfEmpty: true);
            if (CurrentImagePaths.Count == 0 && TryRecoverToPlayableCbx(preferNext: false))
                return CurrentImagePaths.FirstOrDefault();
            LogWriter.WriteStartupLog($"[CBZ] switchToPrev result after={ActiveCbxIndex} file={Path.GetFileName(CbxFiles[ActiveCbxIndex])} images={CurrentImagePaths.Count}");
            return CurrentImagePaths.FirstOrDefault();
        }

        /// <summary>
        /// 次のCBZファイルをバックグラウンドで展開（プレロード）します。
        /// 既に展開済みの場合は何もしません。次のCBZのパスを返します（存在しない場合はnull）。
        /// </summary>
        public string? PreloadNextCbx()
        {
            return _preloadCoordinator.PreloadNextCbx(this);
        }

        /// <summary>
        /// 次のリスト項目用に、指定フォルダの先頭CBZだけを低優先度で展開する。
        /// 現在選択中のCBZ状態は変更しない。
        /// </summary>
        public void PreloadFirstCbxForFolder(string folderPath)
        {
            _preloadCoordinator.PreloadFirstCbxForFolder(this, folderPath);
        }

        /// <summary>
        /// フォルダ移動時の先読みを実行する。
        /// 1) 現在タイトル: 先頭3件をキャッシュ作成
        /// 2) 次タイトル: 先頭2件をキャッシュ作成
        /// すべてエリア1に保存する。
        /// </summary>
        public void PreloadForNavigationContext(string currentFolderPath, int area1Count, string? nextFolderPath)
        {
            _preloadCoordinator.PreloadForNavigationContext(this, currentFolderPath, area1Count, nextFolderPath);
        }

        /// <summary>
        /// フォルダ移動開始時に呼び出す。BG-PRELOAD を即キャンセルし、
        /// 古い currentIndex での遅延起動を防ぐ。
        /// </summary>
        /// <summary>
        /// フォルダ移動開始時に呼び出す。BG-PRELOAD を即キャンセルし、
        /// 古い currentIndex での遅延起動を防ぐ。
        /// </summary>
        public void CancelBackgroundListPreload() =>
            _preloadCoordinator.CancelBackgroundListPreload();

        /// <summary>
        /// 指定フォルダインデックスで既に BG-PRELOAD が起動済みか。
        /// true の場合は巻切替による重複起動を防ぐ。
        /// </summary>
        internal bool IsBgPreloadRunningFor(int folderIndex) =>
            _preloadCoordinator.IsBgPreloadRunningFor(folderIndex);

        /// <summary>指定キャッシュディレクトリの展開が RequestPreload 経由で進行中か。</summary>
        internal bool IsExtractionPending(string cacheDir) => _trimmer.IsExtractionPending(cacheDir);
        internal void CancelPendingPreloadFor(string cacheDir) => _preloadCoordinator.CancelPendingPreloadFor(cacheDir);

        /// <summary>
        /// 現在の高優先度先読みが全て完了した後、リスト下位コンテンツで
        /// 「次回表示時に実際に開く巻」を順次バックグラウンド先読みする。
        /// 対象巻の選定は表示ロジック(ImageLoader.Load)と一致させる。
        /// コンテンツ切替時は自動キャンセル。空き容量が minFreeSpaceBytes を下回ったら停止。
        /// </summary>
        public void StartBackgroundListPreloadAsync(
            IReadOnlyList<string> folderList,
            int currentIndex,
            long minFreeSpaceBytes,
            bool startFromLastViewed)
        {
            _preloadCoordinator.StartBackgroundListPreloadAsync(
                this, folderList, currentIndex, _cacheRootArea1, minFreeSpaceBytes, startFromLastViewed);
        }

        /// <summary>
        /// キャッシュ取得の唯一の入口。
        /// - 既存キャッシュはそのまま利用
        /// - 未作成なら展開して .complete を確定
        /// - 作成成功時のみ作成ログ/trim/更新イベントを一括発火
        /// </summary>
        internal bool TryAcquireCache(string cbzPath, string trigger, params string?[] protectedCacheDirs) => _trimmer.TryAcquireCache(cbzPath, trigger, protectedCacheDirs);
        internal bool TryAcquireCache(string cbzPath, string trigger, CancellationToken ct, params string?[] protectedCacheDirs) => _trimmer.TryAcquireCache(cbzPath, trigger, ct, protectedCacheDirs);

        internal void NotifyCacheStatus(string cbzPath, string message) => _recovery.NotifyCacheStatus(cbzPath, message);

        /// <summary>
        /// 指定されたインデックスのCBZに切り替え、画像リストを更新します（TASK09.30用）。
        /// </summary>
        public void SwitchToCbx(int index)
        {
            if (index < 0 || index >= CbxFiles.Count) return;
            ActiveCbxIndex = index;
            RefreshCurrentImagePaths(extractEvenIfEmpty: true);
        }

        private void Reset() => _recovery.Reset();

        internal void RefreshCurrentImagePaths(bool extractEvenIfEmpty, bool preloadNext = true, bool showWarnings = true)
        {
            _extraction.RefreshCurrentImagePaths(extractEvenIfEmpty, preloadNext, showWarnings);
        }

        internal void ShowRecoveryWarning(string message) => _recovery.ShowRecoveryWarning(message);

        internal void ScheduleNeighborPreloads(int activeIndex)
        {
            _preloadCoordinator.ScheduleNeighborPreloads(this, activeIndex);
        }

        internal void SetCurrentImagePaths(string cbzFile, List<string> imagePaths) =>
            _extraction.SetCurrentImagePaths(cbzFile, imagePaths);

        private bool TryRecoverToPlayableCbx(bool preferNext)
        {
            return _extraction.TryRecoverToPlayableCbx(preferNext);
        }

        /// <summary>
        /// キャッシュはアクセス順ではなく、展開された順（作成時刻）で保持する。
        /// エリア1は最大4件、エリア2は最大2件を維持する。
        /// 現在表示中のCBZだけは削除対象から除外する。
        /// 新規作成キャッシュ（30秒以内）も削除対象から除外する（先読み直後の削除を防ぐ）。
        /// </summary>
        internal void TrimCacheDirectories(params string?[] protectedCacheDirs) => _trimmer.TrimCacheDirectories(protectedCacheDirs);

        private bool TryResolveCacheArea(string cacheDir, out string rootPath, out int maxCount)
        {
            return _extraction.TryResolveCacheArea(cacheDir, out rootPath, out maxCount);
        }

        /// <summary>
        /// 現在巻・次巻・次リスト項目の先頭巻を、FIFO整理から保護する。
        /// 新しい候補を優先し、保持対象は対象エリアの上限件数までに限定する。
        /// </summary>
        internal void ProtectCacheDirectory(string cacheDir)
        {
            _cacheCoordinator.ProtectCacheDirectory(cacheDir);
        }

        /// <summary>先読みを一元管理する。完了済み・展開中の重複要求はスキップ。</summary>
        private void RequestPreload(string cbzPath, CbzPreloadCoordinator.PreloadPriority priority)
        {
            _preloadCoordinator.RequestPreload(this, cbzPath, priority);
        }

        internal async Task PreloadNextCbzIfAvailableAsync()
        {
            await _preloadCoordinator.PreloadNextCbzIfAvailableAsync(this);
        }

        internal string GetArea1CacheDirectory(string cbzFile) =>
            CbzCacheHelper.GetArea1CacheDirectory(_cacheRootArea1, cbzFile);

        internal string GetArea2CacheDirectory(string cbzFile) =>
            CbzCacheHelper.GetArea2CacheDirectory(_cacheRootArea2, cbzFile);

        internal string GetPreferredCacheDirectory(string cbzFile)
        {
            return CbzCacheHelper.GetPreferredCacheDirectory(_cacheRootArea1, cbzFile);
        }

        internal string GetPreloadCacheDirectory(string cbzFile, CbzPreloadCoordinator.PreloadPriority priority)
        {
            return GetArea1CacheDirectory(cbzFile);
        }

        public static IEnumerable<string> GetCacheSearchRoots()
        {
            string baseRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MangaViewer");

            yield return Path.Combine(baseRoot, "CBZCache");
        }

        private static bool RequiresSerializedDownload(string cbzFile)
        {
            if (string.IsNullOrWhiteSpace(cbzFile))
                return false;

            return cbzFile.StartsWith("O:\\", StringComparison.OrdinalIgnoreCase);
        }

        public void Dispose()
        {
            CancelCurrentProgressive();
            CbxFiles.Clear();
            CurrentImagePaths.Clear();
            _extraction.ClearCaches();
        }

        internal void NotifyCacheChanged()
        {
            try
            {
                CacheChanged?.Invoke();
            }
            catch
            {
                // タイトル更新の失敗でCBZ処理を中断しない。
            }
        }

        public void LoadCbx(string cbzFile)
        {
            if (string.IsNullOrEmpty(cbzFile)) return;

            int index = CbxFiles.FindIndex(x => string.Equals(x, cbzFile, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                ActiveCbxIndex = index;
                RefreshCurrentImagePaths(extractEvenIfEmpty: true);
            }
        }
    }
}
