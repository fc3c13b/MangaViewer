using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace MangaViewer
{
    public class FolderIndexBuilder
    {
        private readonly Settings Settings;
        private readonly Action<string> StatusAction;
        internal List<FolderEntry> entries = new List<FolderEntry>();
        private CancellationTokenSource? _cts;
        public FolderIndexBuilder(Settings settings, Action<string> statusAction) { Settings = settings; StatusAction = statusAction; }
        public void StartTimeout() => _cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        public List<FolderEntry> BuildFolderIndex(string rootPath)
        {
            var entries = new List<FolderEntry>();

            if (string.IsNullOrWhiteSpace(rootPath)) return entries;
            if (!Directory.Exists(rootPath)) return entries;

            // 30秒タイムアウト機構
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

            try
            {
                var dirs = Directory.GetDirectories(rootPath);
                var sorted = dirs
                    .Select(d => d.Replace("\\", "/"))
                    .OrderBy(d => Path.GetFileName(d), NaturalSortComparer.Default)
                    .ToList();

                foreach (var dir in sorted)
                {
                    // タイムアウトチェック
                    if (cts.IsCancellationRequested)
                    {
                        StatusAction("30秒経過のためフォルダスキャンを中止します（既存のデータで続行）");
                        break;
                    }

                    try
                    {
                        bool writeFailed = false;

                        string folderName = Path.GetFileName(dir);
                        string jsonPath = Path.Combine(dir, $"{folderName}.json");
                        var (imageCount, cbzFileCount, djRating) = FolderJsonCache.ReadFolderJson(jsonPath);

                        // DJにRがあるか、GC（画像数またはCBZ数）があるかで判定
                        bool hasDjRating = djRating != -1;
                        bool hasDjGc = imageCount > 0 || cbzFileCount > 0;
                        int cachedRating = RatingService.GetCachedRating(dir);
                        bool hasCjRating = cachedRating != -1;

                        // ルール判定：スキャンするかどうか
                        if (hasDjRating && hasCjRating)
                        {
                            // 規則1: DJにRあり + CJにRあり → スキャンスキップ
                            djRating = cachedRating; // キャッシュの評価値を優先
                        }
                        else if (hasDjRating && !hasCjRating)
                        {
                            // 規則2: DJにRあり + CJにRなし → RをCJにコピー、スキャンスキップ
                            RatingService.SetReadOnlyCacheRating(dir, djRating, imageCount, folderName);
                        }
                        else if (!hasDjRating && hasDjGc)
                        {
                            // 規則3: DJにRなし + DJにGCあり
                            // READ ONLY 運用では評価は ratings_cache.json 側にのみ存在するため、
                            // キャッシュ評価があればそれを採用してスキャンはスキップする。
                            if (hasCjRating)
                                djRating = cachedRating;
                        }
                        else
                        {
                            // 規則4: DJにRなし + DJにGCなし → フォルダをスキャン
                            cbzFileCount = FolderStatsCalculator.CountCbzFiles(dir);
                            // CBZ内の画像カウントは行わない（単体画像ファイルのみで十分）

                            try
                            {
                                FolderJsonCache.SaveFolderMetaJson(jsonPath, imageCount, cbzFileCount, djRating);
                            }
                            catch
                            {
                                writeFailed = true;
                            }
                        }

                        // 1段目: 画像数フィルタまたはCBZあり判定
                        bool imageConditionOk;
                        if (Settings.MinDisplayCount > 0 || Settings.MaxDisplayCount > 0)
                        {
                            bool inRange = true;
                            if (Settings.MinDisplayCount > 0 && imageCount < Settings.MinDisplayCount)
                                inRange = false;
                            if (Settings.MaxDisplayCount > 0 && imageCount > Settings.MaxDisplayCount)
                                inRange = false;

                            // （（最小画像数以上かつ最大画像数以下）または（CBZファイル数が1以上））
                            imageConditionOk = inRange || (cbzFileCount >= 1);
                        }
                        else
                        {
                            // 設定されていない場合は無条件通過
                            imageConditionOk = true;
                        }

                        if (!imageConditionOk)
                            continue;

                        // 2段目: 最小評価値（MinEvaluation > 0 の場合に有効）
                        // djRating == -1（未設定）は通過する
                        if (Settings.MinEvaluation > 0 && djRating >= 0 && djRating < Settings.MinEvaluation)
                            continue;

                        entries.Add(new FolderEntry
                        {
                            Path = dir,
                            ImageCount = imageCount,
                            CbzFileCount = cbzFileCount,
                            Rating = djRating
                        });

                        // インクリメンタルJSON更新（書き込み可能時のみ）
                        if (!writeFailed)
                        {
                            try
                            {
                                FolderJsonCache.SaveFolderMetaJson(jsonPath, imageCount, cbzFileCount, djRating);
                            }
                            catch
                            {
                                writeFailed = true;
                            }
                        }
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // アクセス不可のフォルダはスキップ（全体を落とさない）
                    }
                    catch
                    {
                        // その他エラーもそのフォルダのみスキップ
                    }
                }
            }
            catch { /* ディレクトリ読み取り失敗時は空リストを返す */ }

            this.entries = entries;

            // スキャン完了後、キャッシュされた評価値をratings_cache.jsonに保存
            RatingService.FlushReadOnlyCache();

            return entries;
        }

        public List<FolderEntry> LoadCachedFolderMeta(string rootPath)
        {
            var entries = new List<FolderEntry>();

            if (string.IsNullOrWhiteSpace(rootPath)) return entries;
            if (!Directory.Exists(rootPath)) return entries;

            try
            {
                var dirs = Directory.GetDirectories(rootPath);
                var sorted = dirs
                    .Select(d => d.Replace("\\", "/"))
                    .OrderBy(d => Path.GetFileName(d), NaturalSortComparer.Default)
                    .ToList();

                foreach (var dir in sorted)
                {
                    try
                    {
                        string folderName = Path.GetFileName(dir);
                        string jsonPath = Path.Combine(dir, $"{folderName}.json");
                        var (imageCount, cbzFileCount, rating) = FolderJsonCache.ReadFolderJson(jsonPath);

                        // キャッシュにデータがあればそのまま使用
                        if (imageCount == 0 && cbzFileCount == 0)
                            continue;

                        entries.Add(new FolderEntry
                        {
                            Path = dir,
                            ImageCount = imageCount,
                            CbzFileCount = cbzFileCount,
                            Rating = rating
                        });
                    }
                    catch { /* スキップ */ }
                }
            }
            catch { /* 失敗時は空リストを返す */ }

            return entries;
        }

        public List<FolderEntry> BuildFolderIndexWithCj(string rootPath)
        {
            var entries = new List<FolderEntry>();

            if (string.IsNullOrWhiteSpace(rootPath)) return entries;
            if (!Directory.Exists(rootPath)) return entries;

            // 30秒タイムアウト機構
            StartTimeout();

            // playback-history.json を読み込み
            PlaybackHistoryService.EnsureLoaded(Settings);

            // 共通CJ読み込み
            var commonCache = CjService.LoadCommonCache();
            if (commonCache == null)
            {
                // 初回または読み込み失敗時は空の辞書を使用
                commonCache = new Dictionary<string, CjService.CommonCacheEntry>();
                // 読み込み失敗時はダイアログで警告
                System.Windows.Forms.MessageBox.Show(
                    "共通CJの読み込みに失敗しました。\n\nQ:\\MangaViewerCache\\ratings_common_cache.json\n\nネットワーク接続を確認してください。",
                    "共通CJ読み込みエラー",
                    System.Windows.Forms.MessageBoxButtons.OK,
                    System.Windows.Forms.MessageBoxIcon.Warning);
                LogWriter.WriteStartupLog("[CommonCache] load failed, using empty cache");
            }
            else
            {
                // 読み込み成功時の確認（エラーログ用）
                LogWriter.WriteStartupLog($"[CommonCache] loaded entries={commonCache.Count}");
            }

            // CJ読み込み（なしなら新規作成）
            CjRoot cjRoot = FolderJsonCache.LoadCj(rootPath) ?? new CjRoot { ParentFolder = rootPath, Folders = new Dictionary<string, CjFolderEntry>() };

            try
            {
                var dirs = Directory.GetDirectories(rootPath);
                var sorted = dirs
                    .Select(d => d.Replace("\\", "/"))
                    .OrderBy(d => Path.GetFileName(d), StringComparer.Create(CultureInfo.CurrentCulture, true))
                    .ToList();

                // ディスク上に実際に存在する子フォルダの集合
                var existingPaths = new HashSet<string>(sorted, StringComparer.Create(CultureInfo.CurrentCulture, true));

                foreach (var dir in sorted)
                {
                    // タイムアウトチェック
                    if (_cts != null && _cts.IsCancellationRequested)
                    {
                        _cts.Dispose();
                        _cts = null;

                        var result = System.Windows.Forms.MessageBox.Show(
                            "30秒経過しました。フォルダスキャンを続行しますか？",
                            "スキャンタイムアウト",
                            System.Windows.Forms.MessageBoxButtons.YesNo,
                            System.Windows.Forms.MessageBoxIcon.Question);

                        if (result == System.Windows.Forms.DialogResult.No)
                        {
                            StatusAction("30秒経過のためフォルダスキャンを中止します（既存のデータで続行）");
                            break;
                        }
                        else
                        {
                            // 続行を選択：新しい30秒タイマーを開始
                            StartTimeout();
                            StatusAction("スキャンを続行します");
                        }
                    }

                    try
                    {
                        string folderName = Path.GetFileName(dir);
                        string jsonPath = Path.Combine(dir, $"{folderName}.json");
                        bool djExists = File.Exists(jsonPath);

                        // フォルダ自体の最終更新時刻（TASK09.22: ディレクトリ基準）
                        DateTime folderWriteTime;
                        try { folderWriteTime = Directory.GetLastWriteTime(dir); }
                        catch { folderWriteTime = DateTime.MinValue; }
                        long folderMs = new DateTimeOffset(folderWriteTime).ToUnixTimeMilliseconds();

                        // --- CJにエントリーがあるか？---
                        if (cjRoot.Folders.TryGetValue(dir, out var cjEntry))
                        {
                            // ケースA: CJ に存在
                            // updatedAt とフォルダ最終更新時刻を比較
                            bool needsRescan = folderMs > cjEntry.UpdatedAt;

                            if (!needsRescan)
                            {
                                // 変更なし → そのまま使用
                                int imageCount = cjEntry.ImageCount ?? 0;
                                int cbzFileCount = cjEntry.CbzZipCount ?? 0;
                                int rating = cjEntry.Rating;

                                // playback-history.json から既読情報をマージ（CJに未登録の場合）
                                if (cjEntry.MaxReadVolIndex < 0 || cjEntry.MaxReadIndex < 0)
                                {
                                    var playbackEntry = PlaybackHistoryService.Get(dir);
                                    if (playbackEntry != null)
                                    {
                                        cjEntry.MaxReadVolIndex = Math.Max(cjEntry.MaxReadVolIndex, playbackEntry.MaxReadVolIndex);
                                        cjEntry.MaxReadIndex = Math.Max(cjEntry.MaxReadIndex, playbackEntry.MaxReachedIndex);
                                    }
                                }

                                // 共通CJにデータ追加・更新（後勝ち）
                                UpdateCommonCache(commonCache, folderName, cjEntry);

                                bool inRange = true;
                                if (Settings.MinDisplayCount > 0 && imageCount < Settings.MinDisplayCount)
                                    inRange = false;
                                if (Settings.MaxDisplayCount > 0 && imageCount > Settings.MaxDisplayCount)
                                    inRange = false;
                                bool imageConditionOk = inRange || (cbzFileCount >= 1);

                                if (!imageConditionOk) continue;
                                if (Settings.MinEvaluation > 0 && rating >= 0 && rating < Settings.MinEvaluation)
                                    continue;

                                entries.Add(new FolderEntry { Path = dir, ImageCount = imageCount, CbzFileCount = cbzFileCount, Rating = rating, IsNew = false, IsReadComplete = cjEntry.IsReadComplete });
                            }
                            else
                            {
                                // updatedAt が古い → この子フォルダを再スキャン（DJ ベースの特殊ルール）
                                var (ic, cc, r) = RescanFolderUsingRules(dir, folderName, jsonPath);

                                cjEntry.FolderName = folderName;
                                if (cc > 0) { cjEntry.CbzZipCount = cc; cjEntry.ImageCount = null; }
                                else { cjEntry.ImageCount = ic; cjEntry.CbzZipCount = null; }
                                cjEntry.Rating = r;
                                cjEntry.UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                                ApplyCommonCacheSeeds(cjEntry, commonCache, folderName);

                                // playback-history.json から既読情報をマージ
                                var playbackEntry = PlaybackHistoryService.Get(dir);
                                if (playbackEntry != null)
                                {
                                    cjEntry.MaxReadVolIndex = Math.Max(cjEntry.MaxReadVolIndex, playbackEntry.MaxReadVolIndex);
                                    cjEntry.MaxReadIndex = Math.Max(cjEntry.MaxReadIndex, playbackEntry.MaxReachedIndex);
                                }

                                // 共通CJにデータ追加・更新（後勝ち）
                                UpdateCommonCache(commonCache, folderName, cjEntry);

                                // 前回imageCountとの比較でisNew/isReadCompleteを判定
                                int prevImageCount = cjEntry.ImageCount ?? 0;
                                bool imageIncreased = ic > prevImageCount;
                                if (imageIncreased)
                                {
                                    cjEntry.IsNew = true;
                                    cjEntry.IsReadComplete = false; // 更新されたら読了フラグをリセット
                                }
                                else
                                {
                                    cjEntry.IsNew = false;
                                    // IsReadComplete は維持（変更しない）
                                }

                                // フィルタ適用
                                bool inRange2 = true;
                                if (Settings.MinDisplayCount > 0 && ic < Settings.MinDisplayCount) inRange2 = false;
                                if (Settings.MaxDisplayCount > 0 && ic > Settings.MaxDisplayCount) inRange2 = false;
                                bool imageConditionOk2 = inRange2 || (cc >= 1);

                                if (!imageConditionOk2) continue;
                                if (Settings.MinEvaluation > 0 && r >= 0 && r < Settings.MinEvaluation)
                                    continue;

                                entries.Add(new FolderEntry { Path = dir, ImageCount = ic, CbzFileCount = cc, Rating = r, IsNew = cjEntry.IsNew, IsReadComplete = cjEntry.IsReadComplete });
                            }
                        }
                        else
                        {
                            // ケースB: CJ に存在しない（新規追加）→ スキャンして作成
                            var (ic, cc, r) = RescanFolderUsingRules(dir, folderName, jsonPath);

                            var newEntry = new CjFolderEntry
                            {
                                FolderName = folderName,
                                Rating = r,
                                UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                            };
                            if (cc > 0) { newEntry.CbzZipCount = cc; newEntry.ImageCount = null; }
                            else { newEntry.ImageCount = ic; newEntry.CbzZipCount = null; }

                            // playback-history.json から既読情報をマージ
                            var playbackEntry = PlaybackHistoryService.Get(dir);
                            if (playbackEntry != null)
                            {
                                newEntry.MaxReadVolIndex = playbackEntry.MaxReadVolIndex;
                                newEntry.MaxReadIndex = playbackEntry.MaxReachedIndex;
                            }

                            ApplyCommonCacheSeeds(newEntry, commonCache, folderName);
                            cjRoot.Folders[dir] = newEntry;

                            // 共通CJにデータ追加・更新（後勝ち）
                            UpdateCommonCache(commonCache, folderName, newEntry);

                            // フィルタ適用
                            bool inRange3 = true;
                            if (Settings.MinDisplayCount > 0 && ic < Settings.MinDisplayCount) inRange3 = false;
                            if (Settings.MaxDisplayCount > 0 && ic > Settings.MaxDisplayCount) inRange3 = false;
                            bool imageConditionOk3 = inRange3 || (cc >= 1);

                            if (!imageConditionOk3) continue;
                            if (Settings.MinEvaluation > 0 && r >= 0 && r < Settings.MinEvaluation)
                                continue;

                            entries.Add(new FolderEntry { Path = dir, ImageCount = ic, CbzFileCount = cc, Rating = r, IsNew = true, IsReadComplete = false });
                        }
                    }
                    catch (UnauthorizedAccessException) { }
                    catch { }
                }

                // ディスク上に存在しないフォルダのエントリを CJ から削除
                var toRemove = cjRoot.Folders.Keys
                    .Where(p => !existingPaths.Contains(p))
                    .ToList();
                foreach (var p in toRemove)
                    cjRoot.Folders.Remove(p);

                // CJを保存
                FolderJsonCache.SaveCj(rootPath, cjRoot);

                // 共通CJを保存
                bool commonCacheOk = CjService.SaveCommonCache(commonCache);
                if (!commonCacheOk)
                {
                    // 保存失敗時はダイアログ表示
                    System.Windows.Forms.MessageBox.Show(
                        "共通CJの保存に失敗しました。\n\nQ:\\MangaViewerCache\ratings_common_cache.json\n\nネットワーク接続を確認してください。",
                        "共通CJ保存エラー",
                        System.Windows.Forms.MessageBoxButtons.OK,
                        System.Windows.Forms.MessageBoxIcon.Warning);
                    LogWriter.WriteStartupLog("[CommonCache] save failed");
                }
                else
                {
                    LogWriter.WriteStartupLog($"[CommonCache] saved entries={commonCache.Count}");
                }
            }
            catch { /* スキャン失敗時は既存entriesを返す */ }

            this.entries = entries;
            RatingService.FlushReadOnlyCache();

            return entries;
        }

        private static void UpdateCommonCache(
            Dictionary<string, CjService.CommonCacheEntry> commonCache,
            string titleName, CjFolderEntry cjEntry)
        {
            var entry = new CjService.CommonCacheEntry
            {
                MaxReadVolIndex = cjEntry.MaxReadVolIndex,
                MaxReadIndex = cjEntry.MaxReadIndex,
                Rating = cjEntry.Rating,
                UpdatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            commonCache[titleName] = entry;
        }

        private static void ApplyCommonCacheSeeds(
            CjFolderEntry cjEntry,
            Dictionary<string, CjService.CommonCacheEntry> commonCache,
            string titleName)
        {
            if (!commonCache.TryGetValue(titleName, out var seed))
                return;

            if (cjEntry.Rating == -1 && seed.Rating >= 0)
                cjEntry.Rating = seed.Rating;
            if (cjEntry.MaxReadVolIndex < 0 && seed.MaxReadVolIndex >= 0)
                cjEntry.MaxReadVolIndex = seed.MaxReadVolIndex;
            if (cjEntry.MaxReadIndex < 0 && seed.MaxReadIndex >= 0)
                cjEntry.MaxReadIndex = seed.MaxReadIndex;
        }

        private (int imageCount, int cbzFileCount, int rating) RescanFolderUsingRules(string dir, string folderName, string jsonPath)
        {
            bool djExists = File.Exists(jsonPath);

            // DJ ベースの特殊ルール（BuildFolderIndex と同等）
            if (djExists)
            {
                var (ic, cc, r) = FolderJsonCache.ReadFolderJson(jsonPath);
                bool hasDjRating = r != -1;
                bool hasDjGc = ic > 0 || cc > 0;
                int cachedRating = RatingService.GetCachedRating(dir);
                bool hasCjRating = cachedRating != -1;

                // 規則1: DJにRあり + CJにRあり → スキャンスキップ、キャッシュの評価値を優先
                if (hasDjRating && hasCjRating)
                {
                    r = cachedRating;
                }
                // 規則2: DJにRあり + CJにRなし → RをCJにコピー、スキャンスキップ
                else if (hasDjRating && !hasCjRating)
                {
                    RatingService.SetReadOnlyCacheRating(dir, r, ic, folderName);
                }
                // 規則3: DJにRなし + DJにGCあり → スキャンスキップ（値そのままでOK）
                // else (規則4): DJにRなし + DJにGCなし → フォルダをスキャン
                else if (!hasDjRating && !hasDjGc)
                {
                    cc = FolderStatsCalculator.CountCbzFiles(dir);
                    // imageCount は0（CBZ内の画像カウントを行わないため）
                    ic = 0;

                    try { FolderJsonCache.SaveFolderMetaJson(jsonPath, ic, cc, r); } catch { }
                }

                return (ic, cc, r);
            }
            else
            {
                // DJ が存在しない場合：画像数・CBZ/ZIP数を直接カウント
                int scanCbzCount = FolderStatsCalculator.CountCbzFiles(dir); // CBZ内の画像カウントは行わない（単体画像ファイルのみで十分）

                try { FolderJsonCache.SaveFolderMetaJson(jsonPath, 0, scanCbzCount, -1); } catch { }

                return (0, scanCbzCount, -1);
            }
        }
    }
}
