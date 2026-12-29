using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace MangaViewer
{
    internal sealed class CbzCacheTrimmer
    {
        private readonly CbzManager _m;
        private readonly CbzPreloadCoordinator _preload;
        internal CbzCacheTrimmer(CbzManager m, CbzPreloadCoordinator preload) { _m = m; _preload = preload; }

        internal static void ClearAllCache() => CbzCacheCoordinator.ClearAllCache();

        internal bool TryAcquireCache(string cbzPath, string trigger, params string?[] protectedCacheDirs) =>
            TryAcquireCacheCore(cbzPath, trigger, CancellationToken.None, protectedCacheDirs);

        internal bool TryAcquireCache(string cbzPath, string trigger, CancellationToken ct, params string?[] protectedCacheDirs) =>
            TryAcquireCacheCore(cbzPath, trigger, ct, protectedCacheDirs);

        private bool TryAcquireCacheCore(string cbzPath, string trigger, CancellationToken ct, string?[] protectedCacheDirs)
        {
            string cacheDir = _m.GetArea1CacheDirectory(cbzPath);
            if (CbzCacheHelper.IsCacheReady(cacheDir))
                return false;

            if (string.Equals(trigger, "current", StringComparison.OrdinalIgnoreCase))
            {
                if (_preload.IsExtractionPending(cacheDir))
                {
                    LogWriter.WriteStartupLog($"[CBZ] CancelPendingPreload for current: {Path.GetFileName(cbzPath)}");
                    _preload.CancelPendingPreloadFor(cacheDir);
                }
                if (CbzCacheHelper.IsCacheReady(cacheDir))
                    return false;
            }

            Action<string>? statusCallback = message => _m.NotifyCacheStatus(cbzPath, message);
            if (!CbzCacheHelper.EnsureCacheExtracted(cacheDir, cbzPath, statusCallback, ct))
                return false;

            CbzStatusHelper.WriteCacheCreateLog(_m.CacheRootArea2, cbzPath, cacheDir, trigger);
            var allProtected = new List<string?> { cacheDir };
            if (protectedCacheDirs != null && protectedCacheDirs.Length > 0)
                allProtected.AddRange(protectedCacheDirs);
            TrimCacheDirectories(allProtected.ToArray());
            _m.NotifyCacheChanged();
            return true;
        }

        internal void TrimCacheDirectories(params string?[] protectedCacheDirs) =>
            _m.CacheCoordinator.TrimCacheDirectories(protectedCacheDirs);

        internal bool IsExtractionPending(string cacheDir) => _preload.IsExtractionPending(cacheDir);
    }
}
