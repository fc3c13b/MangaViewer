using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
namespace MangaViewer
{
    internal sealed class CbzExtractionService
    {
        private readonly CbzManager _m;
        private readonly Dictionary<string, List<string>> _imagePathsByCbz = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _cbzByCacheDirectory = new(StringComparer.OrdinalIgnoreCase);
        private long _imagePathCacheHits;
        private long _imagePathCacheMisses;
        private CancellationTokenSource? _currentProgressiveCts;
        private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".avif" };
        internal CbzExtractionService(CbzManager m) { _m = m; }
        internal void CancelCurrentProgressive()
        {
            var cts = _currentProgressiveCts; _currentProgressiveCts = null;
            if (cts != null) { try { cts.Cancel(); } catch { } try { cts.Dispose(); } catch { } }
        }
        internal void ClearCaches() { _imagePathsByCbz.Clear(); _cbzByCacheDirectory.Clear(); }
        internal void SetCurrentImagePaths(string cbzFile, List<string> imagePaths)
        {
            _m.CurrentImagePaths = imagePaths;
            _m.LoadedCbzFile = cbzFile;
            LogWriter.WriteStartupLog($"[CBZ] set-current file={System.IO.Path.GetFileName(cbzFile)} activeIndex={_m.ActiveCbxIndex} imageCount={imagePaths.Count}");
        }
        internal void RefreshCurrentImagePaths(bool extractEvenIfEmpty, bool preloadNext = true, bool showWarnings = true)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (!_m.CbxFiles.Any())
            {
                _m.CurrentImagePaths.Clear();
                _m.LoadedCbzFile = null;
                return;
            }

            if (_m.ActiveCbxIndex < 0 || _m.ActiveCbxIndex >= _m.CbxFiles.Count)
            {
                // Clamp index
                _m.ActiveCbxIndex = Math.Clamp(_m.ActiveCbxIndex, 0, _m.CbxFiles.Count - 1);
            }

            var cbzFile = _m.CbxFiles[_m.ActiveCbxIndex];

            // Never block the current-volume display behind neighbor preloads.
            // Once the required cache is ready, the current image list should be
            // unveiled immediately; +1/+2 preloads are opportunistic and should
            // start only after the active volume has been served.

            // The common path: callers frequently ask for the already-selected
            // volume. Avoid both disk enumeration and list allocation.
            if (_m.LoadedCbzFile == cbzFile && _imagePathsByCbz.TryGetValue(cbzFile, out var cached))
            {
                _m.CurrentImagePaths = cached;
                LogWriter.WriteStartupLog($"[CBZ-STARTUP] Cache HIT: {cbzFile}");
                return;
            }


            string cacheDir;
            string primaryCacheDir;

            try
            {
                primaryCacheDir = _m.GetArea1CacheDirectory(cbzFile);
                cacheDir = _m.GetPreferredCacheDirectory(cbzFile);
                _m.ProtectCacheDirectory(primaryCacheDir);
            }
            catch (UnauthorizedAccessException)
            {
                _m.SetCurrentImagePaths(cbzFile, new List<string>());
                return;
            }
            catch
            {
                _m.SetCurrentImagePaths(cbzFile, new List<string>());
                return;
            }

            if (_imagePathsByCbz.TryGetValue(cbzFile, out var cachedPaths) && CbzCacheHelper.IsCacheReady(cacheDir))
            {
                if (cachedPaths.Count > 0)
                {
                    _imagePathCacheHits++;
                    CbzStatusHelper.NotifyCacheStatus(_m.CacheStatusCallback, cbzFile, $"Cache読込中: {Path.GetFileName(cbzFile)}");
                    _m.SetCurrentImagePaths(cbzFile, cachedPaths);
                    _cbzByCacheDirectory[cacheDir] = cbzFile;
                    LogWriter.WriteStartupLog($"[PROF] CbzManager.ImagePaths cbz={Path.GetFileName(cbzFile)} source=memory images={cachedPaths.Count} total={sw.ElapsedMilliseconds}ms");
                    if (preloadNext)
                    {
                        _m.ScheduleNeighborPreloads(_m.ActiveCbxIndex);
                        _ = _m.PreloadNextCbzIfAvailableAsync();
                    }
                    return;
                }

                LogWriter.WriteStartupLog($"[CBZ-STARTUP] Empty cached list detected; reloading cbz={Path.GetFileName(cbzFile)} cacheDir={cacheDir}");
                if (showWarnings)
                    _m.ShowRecoveryWarning("画像データが空でした。次の巻へ移動します。");
                _imagePathsByCbz.Remove(cbzFile);
                _cbzByCacheDirectory.Remove(cacheDir);
                _cbzByCacheDirectory.Remove(primaryCacheDir);
                _cbzByCacheDirectory.Remove(_m.GetArea2CacheDirectory(cbzFile));
            }

            // The disk cache may have been evicted while this manager was kept
            // alive. Do not return file paths for a directory that no longer exists.
            _imagePathsByCbz.Remove(cbzFile);
            _cbzByCacheDirectory.Remove(cacheDir);
            _cbzByCacheDirectory.Remove(primaryCacheDir);
            _cbzByCacheDirectory.Remove(_m.GetArea2CacheDirectory(cbzFile));

            _imagePathCacheMisses++;
            bool cacheDirectoryExisted = CbzCacheHelper.IsCacheReady(cacheDir);
            long extractMs = 0;

            if (!cacheDirectoryExisted)
            {
                cacheDir = primaryCacheDir;
                LogWriter.WriteStartupLog($"[CBZ-STARTUP] Cache MISS: {cbzFile}");

                // 案A': 進捗展開。予測パスを即時に返し、ページは出現し次第/
                // オンデマンドで表示する。全展開完了時のみ .complete を書く。
                // 設定 _m.WaitForFullCbzDownload=true の場合はこの経路を使わず、
                // 従来のブロッキング展開（完全展開後に表示）にフォールバックする。
                var predicted = _m.WaitForFullCbzDownload
                    ? new List<string>()
                    : CbzProgressiveCache.Begin(cacheDir, cbzFile);
                if (predicted.Count > 0)
                {
                    CancelCurrentProgressive();
                    var cts = new CancellationTokenSource();
                    _currentProgressiveCts = cts;
                    var token = cts.Token;
                    string cbzForTask = cbzFile;
                    string cacheForTask = cacheDir;

                    Task.Run(() =>
                    {
                        var extractLock = CbzCacheHelper.GetExtractionLock(cacheForTask);
                        bool acquired = false;
                        try
                        {
                            extractLock.Wait(token);
                            acquired = true;
                            CbzProgressiveCache.RunFullExtraction(cacheForTask, cbzForTask,
                                (done, total) =>
                                {
                                    try
                                    {
                                        _m.NotifyCacheStatus(cbzForTask,
                                            CbzStatusHelper.BuildDownloadStatus(cbzForTask, done, total, TimeSpan.Zero));
                                    }
                                    catch { }
                                }, token);

                            if (CbzCacheHelper.IsCacheReady(cacheForTask))
                            {
                                CbzStatusHelper.WriteCacheCreateLog(_m.CacheRootArea2, cbzForTask, cacheForTask, "current-progressive");
                                _m.TrimCacheDirectories(cacheForTask);
                                _m.NotifyCacheChanged();
                            }
                        }
                        catch (OperationCanceledException) { CbzProgressiveCache.End(cacheForTask); }
                        catch { CbzProgressiveCache.End(cacheForTask); }
                        finally { if (acquired) extractLock.Release(); }
                    }, token);

                    _imagePathsByCbz[cbzFile] = predicted;
                    _cbzByCacheDirectory[cacheDir] = cbzFile;
                    _m.SetCurrentImagePaths(cbzFile, predicted);
                    if (preloadNext)
                    {
                        _m.ScheduleNeighborPreloads(_m.ActiveCbxIndex);
                        _ = _m.PreloadNextCbzIfAvailableAsync();
                    }
                    LogWriter.WriteStartupLog($"[PROF] CbzManager.ImagePaths cbz={Path.GetFileName(cbzFile)} source=progressive images={predicted.Count} total={sw.ElapsedMilliseconds}ms");
                    return;
                }

                // フォールバック: 予測不可（zip 読取失敗等）→ 従来のブロッキング展開
                try
                {
                    CbzStatusHelper.NotifyCacheStatus(_m.CacheStatusCallback, cbzFile, CbzStatusHelper.BuildDownloadStatus(cbzFile, 0, 0, TimeSpan.Zero));
                    var extractSw = System.Diagnostics.Stopwatch.StartNew();
                    LogWriter.WriteStartupLog($"[CBZ-STARTUP] Extracting(fallback): {cbzFile} → {cacheDir}");
                    bool extractedNow = _m.TryAcquireCache(cbzFile, "current");
                    extractMs = extractSw.ElapsedMilliseconds;
                    LogWriter.WriteStartupLog($"[CBZ] Extract {Path.GetFileName(cbzFile)}: {extractMs}ms, result={(extractedNow ? "success" : "already-existed")}");
                    if (extractedNow)
                    {
                        cacheDir = primaryCacheDir;
                    }
                    else
                    {
                        cacheDirectoryExisted = true;
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    // 展開不可→空扱い
                    _m.SetCurrentImagePaths(cbzFile, new List<string>());
                    if (TryRecoverToPlayableCbx(preferNext: true))
                        return;
                    return;
                }
                catch
                {
                    // その他エラー→空扱い
                    _m.SetCurrentImagePaths(cbzFile, new List<string>());
                    if (TryRecoverToPlayableCbx(preferNext: true))
                        return;
                    return;
                }
            }
            else
            {
                // キャッシュヒット
                System.Diagnostics.Debug.WriteLine($"[CBZ] Cache HIT: {Path.GetFileName(cbzFile)}");
                CbzStatusHelper.NotifyCacheStatus(_m.CacheStatusCallback, cbzFile, $"Cache読込中: {Path.GetFileName(cbzFile)}");
            }

            if (!CbzCacheHelper.IsCacheReady(cacheDir))
            {
                if (showWarnings)
                    _m.ShowRecoveryWarning("画像データを再取得できませんでした。次の巻へ移動します。");
                _m.SetCurrentImagePaths(cbzFile, new List<string>());
                if (TryRecoverToPlayableCbx(preferNext: true))
                    return;
                return;
            }

            try
            {
                var enumerateSw = System.Diagnostics.Stopwatch.StartNew();
                var imagePaths = ImageExtensions
                    .SelectMany(extension => Directory.EnumerateFiles(cacheDir, "*" + extension, SearchOption.AllDirectories))
                    .OrderBy(Path.GetFileName)
                    .ToList();
                long enumerateMs = enumerateSw.ElapsedMilliseconds;
                _imagePathsByCbz[cbzFile] = imagePaths;
                _cbzByCacheDirectory[cacheDir] = cbzFile;
                _m.SetCurrentImagePaths(cbzFile, imagePaths);
                if (preloadNext)
                {
                    _m.ScheduleNeighborPreloads(_m.ActiveCbxIndex);
                    _ = _m.PreloadNextCbzIfAvailableAsync();
                }
                string source = cacheDirectoryExisted ? "disk-cache" : "extracted";
                LogWriter.WriteStartupLog($"[CBZ-STARTUP] Refresh result: count={imagePaths.Count}, cacheDir={cacheDir}");
                LogWriter.WriteStartupLog($"[PROF] CbzManager.ImagePaths cbz={Path.GetFileName(cbzFile)} source={source} images={imagePaths.Count} extract={extractMs}ms enumerate={enumerateMs}ms total={sw.ElapsedMilliseconds}ms");
            }
            catch (UnauthorizedAccessException)
            {
                // 権限不足→このCBZは表示不可として扱う
                if (showWarnings)
                    _m.ShowRecoveryWarning("画像データの再取得に失敗しました。次の巻へ移動します。");
                _m.SetCurrentImagePaths(cbzFile, new List<string>());
                if (TryRecoverToPlayableCbx(preferNext: true))
                    return;
            }
            catch
            {
                // その他エラー→空扱い
                if (showWarnings)
                    _m.ShowRecoveryWarning("画像データの再取得に失敗しました。次の巻へ移動します。");
                _m.SetCurrentImagePaths(cbzFile, new List<string>());
                if (TryRecoverToPlayableCbx(preferNext: true))
                    return;
            }

            // 次のCBZがあれば自動的に展開（連続プリロード）
            if (preloadNext)
            {
                _m.ScheduleNeighborPreloads(_m.ActiveCbxIndex);
                _ = _m.PreloadNextCbzIfAvailableAsync();
            }
        }
        internal bool TryRecoverToPlayableCbx(bool preferNext)
        {
            if (_m.CbxFiles.Count <= 1)
                return false;
            int originalIndex = _m.ActiveCbxIndex;
            IEnumerable<int> candidateIndexes = preferNext
                ? Enumerable.Range(originalIndex + 1, _m.CbxFiles.Count - originalIndex - 1)
                    .Concat(Enumerable.Range(0, originalIndex).Reverse())
                : Enumerable.Range(0, originalIndex).Reverse()
                    .Concat(Enumerable.Range(originalIndex + 1, _m.CbxFiles.Count - originalIndex - 1));
            foreach (int candidateIndex in candidateIndexes)
            {
                if (candidateIndex < 0 || candidateIndex >= _m.CbxFiles.Count)
                    continue;
                _m.ActiveCbxIndex = candidateIndex;
                _m.RefreshCurrentImagePaths(extractEvenIfEmpty: true, preloadNext: false, showWarnings: false);
                if (_m.CurrentImagePaths.Count > 0)
                {
                    LogWriter.WriteStartupLog($"[CBZ] recovery skip from={originalIndex} to={candidateIndex} file={Path.GetFileName(_m.CbxFiles[candidateIndex])} images={_m.CurrentImagePaths.Count}");
                    return true;
                }
            }
            _m.ActiveCbxIndex = originalIndex;
            _m.RefreshCurrentImagePaths(extractEvenIfEmpty: false, preloadNext: false, showWarnings: false);
            return false;
        }
        internal bool TryResolveCacheArea(string cacheDir, out string rootPath, out int maxCount)
        {
            return _m.CacheCoordinator.TryResolveCacheArea(cacheDir, out rootPath, out maxCount);
        }
    }
}
