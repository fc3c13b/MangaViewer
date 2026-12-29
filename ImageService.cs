using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
#if USE_SKIA
using SkiaSharp;
#endif
using LibHeifSharp;

namespace MangaViewer
{
    /// <summary>
    /// 画像の読み込み・キャッシュ・リソース管理を担当するサービス。
    /// LRU（Least Recently Used）方式でキャッシュを管理。
    /// </summary>
    public class ImageService : IDisposable
    {
        // ----- デバッグログ用設定 -----
        // ここを true にすれば、画像ロード・キャッシュ操作時に詳細ログが
        // bin\Debug\debug-image-service.log に出力されます。
        // 必要がなくなったら false に戻して削除可能。
        // キャッシュの詳細を確認するため、デフォルトでデバッグログを有効化。
        // 本番環境では外部から SetDebugLogging(false) を呼び出して無効化できる。
        private static bool _debugLoggingEnabled = true;
        private static readonly string _debugLogPath = System.IO.Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "debug-image-service.log");

        private static void DebugLog(string message)
        {
            if (!_debugLoggingEnabled) return;
            try
            {
                var entry = $"{DateTime.UtcNow:O} {message}{Environment.NewLine}";
                System.IO.File.AppendAllText(_debugLogPath, entry);
            }
            catch
            {
                // ログファイル書き込み失敗は無視する
            }
        }

        // デバッグログを有効化／無効化するための公開メソッド（削除も容易）
        public static void SetDebugLogging(bool enabled)
        {
            _debugLoggingEnabled = enabled;
        }
        // キャッシュエントリ定義。Bitmap と最後アクセス時刻を保持。
        private class CacheEntry
        {
            public Bitmap Bitmap { get; set; } = null!;
            public DateTime LastAccessed { get; set; }
        }
        // Skia を優先してデコードしたい画像拡張子のリスト。
        private static readonly HashSet<string> SkiaPreferredExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".webp",
            ".png",
            ".jpg",
            ".jpeg"
        };
        private readonly ConcurrentDictionary<string, CacheEntry> _imageCache = new();
        // 単体画像専用キャッシュ（バイト数制限付き）
        private readonly ConcurrentDictionary<string, CacheEntry> _singleImageCache = new();
        private readonly LinkedList<string> _usageOrder = new LinkedList<string>();
        private long _currentCacheSize = 0;
        private readonly object _cacheLock = new();
        private bool _disposed = false;

        /// <summary>
        /// デコード時にダウンスケールする際の長辺上限ピクセル数（0 以下で無効＝原寸デコード）。
        /// 表示（PictureBox Zoom）では画面解像度以上の画素は見えないため、画面高さ程度に
        /// 制限するとデコード＋メモリコピー量が減り、特にネットワークドライブ上の大きな
        /// webp/jpg の読み込みが高速化する。
        /// </summary>
        public int MaxDecodeEdge { get; set; } = 0;

        // 現在 PictureBox に表示中（＝まだ参照されている）画像パスの集合。
        // キャッシュ eviction でこれらの Bitmap を Dispose すると、表示中の画像が破壊され
        // 描画時に "Parameter is not valid" で落ちるため、eviction 対象から除外する。
        private volatile HashSet<string> _protectedPaths = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 現在表示中の画像パス集合を設定する（これらは eviction で破棄されない）。
        /// </summary>
        public void SetProtectedPaths(IEnumerable<string>? paths)
        {
            _protectedPaths = paths == null
                ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        }

        private bool IsProtected(string key) => _protectedPaths.Contains(key);

        public Bitmap? LoadOrGetCachedImage(string imagePath)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ImageService));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool hit = false;
            Bitmap? result = null;
            try
            {
                // Cache hit: return cached bitmap directly (no clone) to avoid expensive copy
                if (_imageCache.TryGetValue(imagePath, out var entry))
                {
                    hit = true;
                    entry.LastAccessed = DateTime.UtcNow;
                    _imageCache[imagePath] = entry;
                    result = entry.Bitmap;
                    DebugLog($"Cache hit (CBZ) for {imagePath}");
                }
                // Single image cache hit
                else if (_singleImageCache.TryGetValue(imagePath, out var singleEntry))
                {
                    lock (_cacheLock)
                    {
                        singleEntry.LastAccessed = DateTime.UtcNow;
                        _singleImageCache[imagePath] = singleEntry;
                        _usageOrder.Remove(imagePath);
                        _usageOrder.AddLast(imagePath);
                    }
                    result = singleEntry.Bitmap;
                    DebugLog($"Cache hit (standalone) for {imagePath}");
                }
                else
                {
                    DebugLog($"Cache miss for {imagePath}");
                    string ext = Path.GetExtension(imagePath).ToLowerInvariant();
                    byte[] fileBytes;
                    try
                    {
                        fileBytes = File.ReadAllBytes(imagePath);
                    }
                    catch (IOException)
                    {
                        if (CbzProgressiveCache.TryMaterializePage(imagePath))
                        {
                            try
                            {
                                fileBytes = File.ReadAllBytes(imagePath);
                            }
                            catch (IOException)
                            {
                                try { Console.WriteLine($"[ImageService] *** LOAD FAILED (IO retry): {imagePath} ***"); } catch { }
                                return null;
                            }
                        }
                        else
                        {
                            try { Console.WriteLine($"[ImageService] *** LOAD FAILED (IO): {imagePath} ***"); } catch { }
                            return null;
                        }
                    }

                    string actualFormat = DetectImageFormatFromBytes(fileBytes);
                    bool useSkiaPreferred = SkiaPreferredExtensions.Contains(ext) || actualFormat == "webp";
                    Bitmap? bitmap = null;
                    // AVIF は Skia/GDI+ では読めないため、両者より前に LibHeif でデコードする。
                    // USE_SKIA と独立（常に参照）。失敗時は null のまま Skia/GDI+ へフォールスルーし、
                    // 最終的に DECODE FAILED ログ＋ null 返却になる。
                    if (ext == ".avif" || actualFormat == "avif")
                    {
                        try
                        {
                            bitmap = DecodeWithLibHeif(imagePath, MaxDecodeEdge);
                        }
                        catch (HeifException) { bitmap = null; }
                        catch (TypeLoadException) { bitmap = null; }
                        catch (FileNotFoundException) { bitmap = null; }
                        catch (OutOfMemoryException) { bitmap = null; }
                    }
                    #if USE_SKIA
                    if (useSkiaPreferred && bitmap == null)
                    {
                        try
                        {
                            bitmap = DecodeWithSkiaDirect(fileBytes, MaxDecodeEdge);
                        }
                        catch (TypeLoadException) { }
                        catch (FileNotFoundException) { }
                    }
                    #endif
                    if (bitmap == null)
                    {
                        try
                        {
                            // GDI+ は PNG など一部フォーマットのメタデータをストリームから
                            // 遅延読み込みするため、using でストリームを即 Dispose すると
                            // CanAnimate 等で ArgumentException が発生する。
                            // ストリームが生きている間に 32bpp ARGB の独立コピーを作成し、
                            // ストリームへの依存をなくす。
                            using var ms = new MemoryStream(fileBytes);
                            using var raw = new Bitmap(ms);
                            if (raw.Width > 0 && raw.Height > 0)
                            {
                                bitmap = new Bitmap(raw.Width, raw.Height,
                                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                                using var g = Graphics.FromImage(bitmap);
                                g.DrawImage(raw, 0, 0, raw.Width, raw.Height);
                            }
                        }
                        catch (ArgumentException) { bitmap = null; }
                        catch (OutOfMemoryException) { bitmap = null; }
                    }
                    if (bitmap == null)
                    {
                        try { Console.WriteLine($"[ImageService] *** DECODE FAILED: {imagePath} (format={actualFormat}) ***"); } catch { }
                        return null;
                    }
                 AddToCache(imagePath, bitmap);
                 DebugLog($"Added to cache: {imagePath} ({bitmap.Width}x{bitmap.Height})");
                    result = bitmap;
                }
            }
            finally
            {
                 sw.Stop();
                 DebugLog($"[ImageService] LoadOrGetCachedImage {imagePath} elapsed={sw.ElapsedMilliseconds}ms hit={hit}");
            }
            return result;
        }

        /// <summary>
        /// LibHeif（libheif 1.20.2）で AVIF を 32bpp ARGB の Bitmap にデコードする。
        /// アニメーション AVIF は主画像（1コマ目）を表示する。HeifDecodingOptions に
        /// 縮小デコード相当の指定がないため、MaxDecodeEdge 超はデコード後に縮小する。
        /// 失敗時は例外を投げる（呼び出し側で null 化してフォールスルーさせる）。
        /// </summary>
        private static Bitmap DecodeWithLibHeif(string imagePath, int maxEdge)
        {
            using var ctx = new HeifContext(imagePath);
            using var handle = ctx.GetPrimaryImageHandle();
            using var image = handle.Decode(HeifColorspace.Rgb, HeifChroma.InterleavedRgba32, new HeifDecodingOptions());
            if (image.Width <= 0 || image.Height <= 0)
                throw new HeifException("Invalid AVIF dimensions.");
            var plane = image.GetPlane(HeifChannel.Interleaved);
            var bitmap = new Bitmap(image.Width, image.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
            var data = bitmap.LockBits(rect, System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                unsafe
                {
                    for (int y = 0; y < bitmap.Height; y++)
                        Buffer.MemoryCopy((void*)(plane.Scan0 + y * plane.Stride),
                                          (void*)(data.Scan0 + y * data.Stride),
                                          bitmap.Width * 4, bitmap.Width * 4);
                }
            }
            finally { bitmap.UnlockBits(data); }
            if (maxEdge > 0 && Math.Max(bitmap.Width, bitmap.Height) > maxEdge)
            {
                double s = (double)maxEdge / Math.Max(bitmap.Width, bitmap.Height);
                var dst = new Bitmap(Math.Max(1, (int)Math.Round(bitmap.Width * s)),
                                      Math.Max(1, (int)Math.Round(bitmap.Height * s)),
                                      System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(dst))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(bitmap, 0, 0, dst.Width, dst.Height);
                }
                bitmap.Dispose();
                return dst;
            }
            return bitmap;
        }

#if USE_SKIA
        /// <summary>
        /// Skia でデコードした画素を、PNG への再エンコード往復なしで直接 GDI+ Bitmap に
        /// コピーする。webp/jpg/png の未命中デコードを大幅に高速化する。
        /// maxEdge > 0 かつ元画像の長辺がそれを超える場合は、その場で縮小デコードする。
        /// </summary>
        private static Bitmap? DecodeWithSkiaDirect(byte[] fileBytes, int maxEdge)
        {
            using var skImage = SKImage.FromEncodedData(fileBytes);
            if (skImage == null)
                return null;

            int srcW = skImage.Width;
            int srcH = skImage.Height;
            if (srcW <= 0 || srcH <= 0)
                return null;

            // 表示に必要な解像度を超える場合は縮小先サイズを計算する（アスペクト比維持）。
            int dstW = srcW;
            int dstH = srcH;
            if (maxEdge > 0)
            {
                int longer = Math.Max(srcW, srcH);
                if (longer > maxEdge)
                {
                    double s = (double)maxEdge / longer;
                    dstW = Math.Max(1, (int)Math.Round(srcW * s));
                    dstH = Math.Max(1, (int)Math.Round(srcH * s));
                }
            }

            // GDI+ の Format32bppArgb は BGRA バイト順・ストレート（非プリマルチプライ）アルファ。
            // Skia 側を Bgra8888 / Unpremul に合わせることで、縮小先バッファへ直接書き込める。
            var info = new SKImageInfo(dstW, dstH, SKColorType.Bgra8888, SKAlphaType.Unpremul);

            var bitmap = new Bitmap(dstW, dstH, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var rect = new Rectangle(0, 0, dstW, dstH);
            var data = bitmap.LockBits(rect, System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            bool ok;
            try
            {
                using var pixmap = new SKPixmap(info, data.Scan0, data.Stride);
                if (dstW == srcW && dstH == srcH)
                    ok = skImage.ReadPixels(pixmap, 0, 0);
                else
                    ok = skImage.ScalePixels(pixmap, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            if (!ok)
            {
                bitmap.Dispose();
                return null;
            }

            return bitmap;
        }
#endif

        /// <summary>
        /// Wrapper that times <see cref="LoadOrGetCachedImage(string)"/> and logs elapsed time.
        /// This method is intended for diagnostic purposes and does not change behavior.
        /// </summary>
        public Bitmap? LoadOrGetCachedImageWithTiming(string imagePath)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool hit = false;
            Bitmap? result = null;
            try
            {
                // Reuse existing logic by calling the original method.
                result = LoadOrGetCachedImage(imagePath);
                // Determine if cache hit by checking if the returned image exists in cache.
                if (result != null && _imageCache.TryGetValue(imagePath, out var entry) && entry.Bitmap == result)
                {
                    hit = true;
                }
            }
            finally
            {
                 sw.Stop();
                 DebugLog($"[ImageService] LoadOrGetCachedImageWithTiming {imagePath} elapsed={sw.ElapsedMilliseconds}ms hit={hit}");
            }
            return result;
        }

        /// <summary>
        /// Static helper to dispose an image if not null.
        /// This mirrors the usage in DisplayManager where a static method is
        /// called: ImageService.DisposeImage(oldImage).
        /// </summary>
        // Duplicate DisposeImage removed; keep only the safe implementation above.

        /// <summary>
        /// キャッシュへ画像を追加。容量超過時は LRU で古いエントリを削除。
        /// </summary>
        private void AddToCache(string imagePath, Bitmap bitmap)
        {
            if (bitmap == null) return;
            // Determine if this image is from CBZ cache
            bool isCbzCache = imagePath.IndexOf("CBZCache", StringComparison.OrdinalIgnoreCase) >= 0;
 
            lock (_cacheLock)
            {
                if (isCbzCache)
                {
                    EnsureCacheSpace();
                    _imageCache[imagePath] = new CacheEntry
                    {
                        Bitmap = new Bitmap(bitmap),
                        LastAccessed = DateTime.UtcNow
                    };
                }
                else
                {
            // Single image cache with size limit
            EnsureSingleCacheSpace(bitmap);
            // Store the bitmap directly instead of making a copy. The original
            // bitmap is already decoded and ready for use, so cloning it only
            // adds unnecessary CPU and memory overhead.
            _singleImageCache[imagePath] = new CacheEntry
            {
                Bitmap = bitmap,
                LastAccessed = DateTime.UtcNow
            };
                    // サイズ計算時に無効な Bitmap が渡ってきた場合を防ぐ
                    try
                    {
                        _currentCacheSize += EstimateBitmapSize(bitmap);
                    }
                    catch (Exception ex)
                    {
                        DebugLog($"[AddToCache] EstimateBitmapSize failed for {imagePath}: {ex.Message}");
                        // 失敗した場合はキャッシュに入れない
                        _singleImageCache.TryRemove(imagePath, out _);
                        return;
                    }
                    _usageOrder.AddLast(imagePath);
                }
            }
        }

        /// <summary>
        /// キャッシュが一杯の場合、最も長くアクセスされていない画像を削除。
        /// </summary>
        private void EnsureCacheSpace()
        {
            lock (_cacheLock)
            {
                while (_imageCache.Count >= Constants.MaxCacheSize)
                {
                    var oldestKey = _imageCache.Keys
                        .Where(k => !IsProtected(k))
                        .OrderBy(k => _imageCache.TryGetValue(k, out var e) ? e.LastAccessed : DateTime.MaxValue)
                        .FirstOrDefault();
                    // 残りがすべて保護対象（表示中）の場合は eviction を諦める
                    if (oldestKey == null) break;
                    if (_imageCache.TryRemove(oldestKey, out var oldEntry))
                    {
                        oldEntry.Bitmap.Dispose();
                    }
                }
            }
        }

        /// <summary>
        /// 推定バイト数を返す（32bpp と仮定）。
        /// </summary>
        /// <summary>
        /// Bitmap のサイズ（ピクセル数 * 4 バイト）を推定します。
        /// 有効な Bitmap でない場合は 0 を返します。
        /// </summary>
        private long EstimateBitmapSize(Bitmap bmp)
        {
            if (bmp == null) return 0;
            try
            {
                return (long)bmp.Width * bmp.Height * 4;
            }
            catch
            {
                // 破損した Bitmap や Dispose された Bitmap の場合は 0 を返す
                return 0;
            }
        }

        /// <summary>
        /// 単体画像キャッシュの空き確保。
        /// </summary>
        private void EnsureSingleCacheSpace(Bitmap newBitmap)
        {
            // 何らかの理由で Bitmap が正しくロードできていない場合、Width/Height が 0 になる。
            // そのような画像はキャッシュに入れず、例外を投げるのを防ぐ。
            if (newBitmap == null || newBitmap.Width <= 0 || newBitmap.Height <= 0)
            {
                DebugLog("[EnsureSingleCacheSpace] Invalid bitmap size, skipping cache. Width=" + newBitmap?.Width + ", Height=" + newBitmap?.Height);
                return;
            }

            long newSize = 0;
            try
            {
                newSize = EstimateBitmapSize(newBitmap);
            }
            catch
            {
                // 破損した Bitmap の場合はキャッシュに入れない
                return;
            }
            while (_currentCacheSize + newSize > Constants.MaxStandaloneCacheBytes && _usageOrder.Count > 0)
            {
                // 保護対象（表示中）はスキップし、最も古い非保護エントリを探す
                var node = _usageOrder.First;
                while (node != null && IsProtected(node.Value))
                    node = node.Next;
                // 残りがすべて保護対象の場合は eviction を諦める
                if (node == null) break;
                var oldestKey = node.Value;
                _usageOrder.Remove(node);
                if (_singleImageCache.TryRemove(oldestKey, out var oldEntry))
                {
                    _currentCacheSize -= EstimateBitmapSize(oldEntry.Bitmap);
                    oldEntry.Bitmap.Dispose();
                }
            }
        }

        /// <summary>
        /// キャッシュを全クリアし、保持しているリソースを破棄する。
        /// </summary>
        public void ClearCache()
        {
            // CBZ cache
            foreach (var entry in _imageCache.Values)
                entry.Bitmap.Dispose();
            _imageCache.Clear();
            // Single image cache
            foreach (var entry in _singleImageCache.Values)
                entry.Bitmap.Dispose();
            _singleImageCache.Clear();
            _usageOrder.Clear();
            _currentCacheSize = 0;
        }

        /// <summary>
        /// 単体画像キャッシュだけをクリア。
        /// </summary>
        public void ClearSingleImageCache()
        {
            lock (_cacheLock)
            {
                foreach (var entry in _singleImageCache.Values)
                    entry.Bitmap.Dispose();
                _singleImageCache.Clear();
                _usageOrder.Clear();
                _currentCacheSize = 0;
            }
        }

        /// <summary>
        /// 既存の Image を安全に破棄する。
        /// </summary>
        public static void DisposeImage(Image? image)
        {
            image?.Dispose();
        }

        /// <summary>
        /// ファイルのマジックナンバーから実際の画像形式を判定する。
        /// </summary>
        private static string DetectImageFormatFromBytes(byte[] data)
        {
            if (data == null || data.Length < 16)
                return "unknown";

            // PNG: 89 50 4E 47 ...
            if (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
                return "png";

            // JPEG: FF D8 FF
            if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
                return "jpeg";

            // WebP: RIFF .... WEBP
            if (data.Length >= 12 &&
                data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' &&
                data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P')
            {
                return "webp";
            }

            // AVIF: ftyp box, brand "avif" (静止画) / "avis" (アニメーション)
            if (data.Length >= 12 &&
                data[4] == 'f' && data[5] == 't' && data[6] == 'y' && data[7] == 'p' &&
                ((data[8] == 'a' && data[9] == 'v' && data[10] == 'i' && data[11] == 'f') ||
                 (data[8] == 'a' && data[9] == 'v' && data[10] == 'i' && data[11] == 's')))
            {
                return "avif";
            }

            return "unknown";
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                ClearCache();
                _disposed = true;
            }
        }
    }
}
