using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace MangaViewer
{
    /// <summary>
    /// Manages dynamic PictureBox array for displaying 2 or 8 images.
    /// </summary>
    public class DisplayManager : IDisposable
    {
        private Form _ownerForm;
        internal Settings _settings;
        private ImageService _imageService;

        /// <summary>PictureBox array</summary>
        internal PictureBox[] pictureBoxes;

        /// <summary>Current images displayed in each PictureBox</summary>
        private System.Threading.CancellationTokenSource? _renderCts;
        private int _renderGeneration;

        // ---- 先読み（プリフェッチ）管理（残課題C/D）----
        // 先読みは描画のキャンセル（ページ送りのたびに起きる）とは切り離して管理する。
        // ページ送りでは先読みを止めず、リスト（フォルダ/巻）切替時のみキャンセルする。
        private System.Threading.CancellationTokenSource _prefetchCts = new();
        private readonly object _prefetchLock = new();
        private int _latestPrefetchStart = -1;
        private bool _prefetchWorkerRunning = false;
        private const int PrefetchParallelism = 3;

        /// <summary>Number of images to display (2 or 8)</summary>
        public int DisplayCount => _settings.DisplayCount;

        /// <summary>Image paths for current folder</summary>
        internal List<string> ImagePaths
        {
            get => _imagePaths;
            set
            {
                // 別リスト（フォルダ/巻切替）に差し替わる場合は、旧リスト向けの先読みを破棄する。
                if (!ReferenceEquals(_imagePaths, value))
                    CancelPrefetch();
                _imagePaths = value ?? new List<string>();
            }
        }
        private List<string> _imagePaths = new List<string>();

        /// <summary>Current start index for display</summary>
        public int CurrentIndex { get; private set; } = 0;

        public DisplayManager(Form ownerForm, Settings settings, ImageService imageService)
        {
            _ownerForm = ownerForm;
            _settings = settings;
            _imageService = imageService;
            pictureBoxes = new PictureBox[0];
        }

        /// <summary>
        /// Initialize PictureBox array based on DisplayCount setting.
        /// Call this when first loading or when DisplayCount changes.
        /// </summary>
        public void InitializePictureBoxes()
        {
            DisposePictureBoxes();
            int count = DisplayCount;
            pictureBoxes = new PictureBox[count];

            for (int i = 0; i < count; i++)
            {
                var pb = new PictureBox
                {
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = Color.Black,
                };
                pictureBoxes[i] = pb;
                _ownerForm.Controls.Add(pb);
            }
        }

        /// <summary>
        /// Dispose existing PictureBoxes and clear Controls.
        /// </summary>
        public void DisposePictureBoxes()
        {
            if (pictureBoxes == null) return;
            foreach (var pb in pictureBoxes)
            {
                // pb.Image は ImageService のキャッシュと Bitmap を共有しているため、
                // ここで Dispose するとキャッシュ側（および他の PictureBox）の画像まで
                // 破壊される。参照を外すだけにし、破棄はキャッシュ側に一任する。
                pb.Image = null;
                _ownerForm.Controls.Remove(pb);
                pb.Dispose();
            }
            pictureBoxes = new PictureBox[0];
        }

        private void CancelRender()
        {
            try
            {
                _renderCts?.Cancel();
            }
            catch
            {
                // ignore cancellation failures
            }
        }

        private void ClearPictureBoxes()
        {
            if (pictureBoxes == null) return;
            // NOTE: 以前は pb.Image を Dispose してキャッシュから画像を削除していた。
            // しかし ImageService が同じ Bitmap をキャッシュで共有しているため、
            // Dispose するとキャッシュ側の Bitmap が破棄され、再表示時に画像が
            // 表示できなくなるケースが発生していた。
            // ここでは単に PictureBox の Image を null にして画像の参照を外すだけに
            // 変更し、キャッシュは ImageService に残すようにする。
            foreach (var pb in pictureBoxes)
            {
                if (pb == null) continue;
                pb.Image = null;
            }
        }

        private void QueueAssignImage(int generation, int index, Image? image)
        {
            // image は ImageService のキャッシュと共有している Bitmap のため、ここでは
            // 決して Dispose しない（破棄するとキャッシュや他の PictureBox の画像を壊し、
            // 表示継続中に "Parameter is not valid" で描画が落ちる）。破棄はキャッシュの
            // eviction / ClearCache に一任する。表示中のパスは SetProtectedPaths で保護済み。
            if (_ownerForm.IsDisposed || !_ownerForm.IsHandleCreated)
            {
                return;
            }

            try
            {
                _ownerForm.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (generation != System.Threading.Volatile.Read(ref _renderGeneration) ||
                            index < 0 || index >= pictureBoxes.Length)
                        {
                            return;
                        }

                        var pb = pictureBoxes[index];
                        if (pb == null || pb.IsDisposed)
                        {
                            return;
                        }

                        pb.Image = image;
                    }
                    catch (Exception ex)
                    {
                        StartupHandler.WriteStartupLog($"[DisplayManager] assign image failed index={index} error={ex.GetType().Name}");
                    }
                }));
            }
            catch
            {
                // BeginInvoke 失敗時も Dispose しない（キャッシュ共有のため）
            }
        }

        private void RenderImagesAsync(int generation, int startIndex, System.Threading.CancellationToken token)
        {
            int count = DisplayCount;
            int cols = count == 8 ? 4 : (count == 1 ? 1 : 2);

            for (int i = 0; i < count; i++)
            {
                if (token.IsCancellationRequested || generation != System.Threading.Volatile.Read(ref _renderGeneration))
                    return;

                int col = i % cols;
                int row = i / cols;
                // 画面上で画像を左から右へ、上から下へ表示するため、ページオフセットは
                // 行列位置に従って計算する。ページ番号は左側が偶数、右側が奇数
                // になるように列を逆順に扱う。これにより偶数ページが左側、奇数ページが
                // 右側に正しく配置される。
                int pageOffset = row * cols + (cols - 1 - col);
                int imgIdx = startIndex + pageOffset;
                string? imagePath = (imgIdx >= 0 && imgIdx < ImagePaths.Count) ? ImagePaths[imgIdx] : null;

                Image? loadedImage = null;
                try
                {
                    // 進捗展開(案A')で未展開のページは File.Exists=false だが、
                    // LoadOrGetCachedImage 内でオンデマンド展開されるため呼び出す。
                    if (!string.IsNullOrEmpty(imagePath)
                        && (File.Exists(imagePath) || CbzProgressiveCache.IsPendingPage(imagePath)))
                        loadedImage = _imageService.LoadOrGetCachedImage(imagePath);
                }
                catch (Exception ex)
                {
                    StartupHandler.WriteStartupLog($"[DisplayManager] render load failed imagePath={imagePath} error={ex.GetType().Name}");
                    loadedImage = null;
                }

                if (token.IsCancellationRequested || generation != System.Threading.Volatile.Read(ref _renderGeneration))
                {
                    // loadedImage はキャッシュ共有の Bitmap のため Dispose しない（破棄で破損する）。
                    return;
                }

                QueueAssignImage(generation, i, loadedImage);
            }
        }

        /// <summary>
        /// 先読み要求を登録する。描画トークンとは独立しており、ページ送りではキャンセルされない。
        /// 最新の開始位置を記録し、ワーカーが未稼働なら起動する。稼働中なら最新位置を拾って継続する。
        /// </summary>
        private void SchedulePrefetch(int startIndex)
        {
            System.Threading.CancellationToken token;
            lock (_prefetchLock)
            {
                _latestPrefetchStart = startIndex;
                if (_prefetchWorkerRunning)
                    return;
                _prefetchWorkerRunning = true;
                token = _prefetchCts.Token;
            }

            System.Threading.Tasks.Task.Run(() => PrefetchWorker(token));
        }

        /// <summary>
        /// 先読みをキャンセルして次回用に CTS を作り直す（リスト切替時に呼ぶ）。
        /// </summary>
        private void CancelPrefetch()
        {
            lock (_prefetchLock)
            {
                try { _prefetchCts.Cancel(); } catch { }
                _prefetchCts.Dispose();
                _prefetchCts = new System.Threading.CancellationTokenSource();
                _latestPrefetchStart = -1;
                // ワーカーは token のキャンセルで自然終了するが、新規起動を許可するためフラグを下ろす。
                _prefetchWorkerRunning = false;
            }
        }

        /// <summary>
        /// 先読みワーカー本体。最新要求位置から前方の未キャッシュ画像を、限定並列でキャッシュに充填する。
        /// 作業中に要求位置が更新されたら、続けて新しい位置を処理する。
        /// </summary>
        private void PrefetchWorker(System.Threading.CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    int start;
                    List<string> snapshot;
                    lock (_prefetchLock)
                    {
                        start = _latestPrefetchStart;
                        snapshot = _imagePaths;
                    }

                    if (start < 0 || snapshot == null || snapshot.Count == 0)
                        break;

                    int count = DisplayCount;
                    int prefetchCount = count == 2 ? 8 : (count == 1 ? 6 : 16);
                    int nextIdx = start + count;

                    var targets = new List<string>(prefetchCount);
                    for (int i = 0; i < prefetchCount && (nextIdx + i) < snapshot.Count; i++)
                        targets.Add(snapshot[nextIdx + i]);

                    if (targets.Count > 0)
                    {
                        var options = new System.Threading.Tasks.ParallelOptions
                        {
                            MaxDegreeOfParallelism = PrefetchParallelism,
                            CancellationToken = token
                        };
                        try
                        {
                            System.Threading.Tasks.Parallel.ForEach(targets, options, path =>
                            {
                                if (token.IsCancellationRequested) return;
                                try
                                {
                                    if (!string.IsNullOrEmpty(path)
                                        && (File.Exists(path) || CbzProgressiveCache.IsPendingPage(path)))
                                        _imageService.LoadOrGetCachedImage(path);
                                }
                                catch
                                {
                                    // 先読み失敗は無視（表示時に再試行される）
                                }
                            });
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                    }

                    // 作業中に新しい要求が来ていなければ終了。来ていれば続けて処理する。
                    lock (_prefetchLock)
                    {
                        if (_latestPrefetchStart == start)
                        {
                            _prefetchWorkerRunning = false;
                            return;
                        }
                    }
                }
            }
            catch
            {
                // 予期しない例外でもワーカーを確実に終了状態へ戻す
            }
            finally
            {
                lock (_prefetchLock)
                {
                    _prefetchWorkerRunning = false;
                }
            }
        }

        /// <summary>
        /// Display images starting from the given index.
        /// </summary>
        public void DisplayImages(int startIndex)
        {
            var imagePaths = ImagePaths ?? new List<string>();
            // Guard against negative or overflow indices that can occur if
            // navigation logic changes.  This keeps the UI stable and
            // prevents attempts to render out‑of‑range images.
            if (startIndex < 0)
                startIndex = 0;
            if (startIndex >= imagePaths.Count)
                startIndex = Math.Max(0, imagePaths.Count - 1);
            StartupHandler.WriteStartupLog(string.Format("[DisplayManager] DisplayImages(startIndex={0}, DisplayCount={1}, ImagePaths.Count={2})",
                startIndex, DisplayCount, imagePaths.Count));

            CurrentIndex = startIndex;
            int count = DisplayCount;

            // Ensure PictureBox array is ready – guard against null
            if (pictureBoxes == null || pictureBoxes.Length != count)
            {
                InitializePictureBoxes();
            }

            // 先に PictureBox の Image を null にして古い Bitmap への参照を外す。
            // これにより、次の SetProtectedPaths で古いパスが保護解除されるより前に
            // pb.Image が確実にクリアされ、タスクスレッドの eviction との競合を防ぐ。
            ClearPictureBoxes();

            // 現在表示する範囲の画像パスを eviction 保護対象として登録する。
            // これにより、先読み等でキャッシュが回転しても表示中の Bitmap が
            // 破棄されず、描画中の "Parameter is not valid" を防ぐ。
            var displayed = new List<string>(count);
            for (int i = 0; i < count && (startIndex + i) < imagePaths.Count; i++)
                displayed.Add(imagePaths[startIndex + i]);
            _imageService.SetProtectedPaths(displayed);

            StartupHandler.WriteStartupLog($"[DisplayManager] pictureBoxes.Length={pictureBoxes?.Length ?? 0}, count={count}");

            CancelRender();
            var renderCts = new System.Threading.CancellationTokenSource();
            _renderCts = renderCts;
            int generation = System.Threading.Interlocked.Increment(ref _renderGeneration);

            if (imagePaths.Count == 0)
            {
                // No images – simply exit after clearing
                return;
            }

            StartupHandler.WriteStartupLog($"[DisplayManager] render generation={generation} cols={(count == 8 ? 4 : (count == 1 ? 1 : 2))}");
            _ = System.Threading.Tasks.Task.Run(() => RenderImagesAsync(generation, startIndex, renderCts.Token), renderCts.Token);

            // 先読みは描画トークンと独立して起動する（ページ送りではキャンセルしない）。
            SchedulePrefetch(startIndex);
        }

        /// <summary>
        /// Get info text for the label based on current display.
        /// </summary>
        public string GetInfoText(string currentFolder, int folderIndex, List<FolderEntry>? folderList)
        {
            var imagePaths = ImagePaths ?? new List<string>();
            if (imagePaths.Count == 0) return "";

            int count = DisplayCount;

            var pageNumbers = new List<int>();
            for (int i = 0; i < count; i++)
            {
                int imgIdx = CurrentIndex + i;
                if (imgIdx >= 0 && imgIdx < imagePaths.Count)
                    pageNumbers.Add(FolderService.ExtractNumberFromFileName(imagePaths[imgIdx]));
            }

            string pagesText;
            if (count == 2 && pageNumbers.Count >= 2)
                pagesText = $"右: {pageNumbers[0]} | 左: {pageNumbers[1]}";
            else if (count == 2 && pageNumbers.Count > 0)
                pagesText = $"右: {pageNumbers[0]}";
            else
                pagesText = string.Join(" / ", pageNumbers);

            int spreadIndex = (CurrentIndex < 0) ? 1 : (CurrentIndex / count + 1);
            int totalSpreads = (imagePaths.Count + count - 1) / count;

            return $"{pagesText} | {spreadIndex}/{totalSpreads}";
        }

        /// <summary>
        /// Calculate bounds for all PictureBoxes and the folder list panel.
        /// </summary>
        private (int imageTotalWidth, int listWidth) ComputeLayoutWidths(int clientWidth, bool fullScreenMode, int count)
        {
            int ratioPercent = fullScreenMode
                ? _settings.FullScreenModeImageAreaPercent
                : _settings.NormalModeImageAreaPercent;

            ratioPercent = Math.Clamp(ratioPercent, 50, 99);
            int imageTotalWidth = (int)Math.Round(clientWidth * (ratioPercent / 100.0));
            int listWidth = Math.Max(0, clientWidth - imageTotalWidth);

            StartupHandler.WriteStartupLog($"[Layout] mode={(fullScreenMode ? "full" : "normal")} count={count} ratio={ratioPercent}% imageWidth={imageTotalWidth} listWidth={listWidth} clientWidth={clientWidth}");
            return (imageTotalWidth, listWidth);
        }

        public Rectangle[] CalculatePictureBoxBounds(int clientWidth, int clientHeight, out Rectangle listPanelBounds, bool fullScreenMode = false)
        {
            // フルサイズモード時はgap=0、画像領域比率を最大に
            int gap = fullScreenMode ? 0 : 2;
            int count = DisplayCount;

            var (imageTotalWidth, listW) = ComputeLayoutWidths(clientWidth, fullScreenMode, count);
            int height = clientHeight - 30;

            int rows, cols;
            if (count == 8) { rows = 2; cols = 4; }
            else if (count == 1) { rows = 1; cols = 1; }
            else { rows = 1; cols = 2; }

            int pbWidth = (imageTotalWidth - gap * (cols + 1)) / cols;
            int pbHeight = (height - gap * (rows + 1)) / rows;

            var bounds = new Rectangle[count];
            for (int i = 0; i < count; i++)
            {
                int col = i % cols;
                int row = i / cols;
                int x = gap * (col + 1) + col * pbWidth;
                int y = gap * (row + 1) + row * pbHeight;
                bounds[i] = new Rectangle(x, y, pbWidth, pbHeight);
            }

            listPanelBounds = new Rectangle(imageTotalWidth, 0, listW, clientHeight);
            return bounds;
        }

        /// <summary>
        /// Get the step size for navigation (forward/backward).
        /// </summary>
        public int NavigationStep => DisplayCount;

        /// <summary>
        /// Update settings reference (called after SettingsDialog OK).
        /// </summary>
        public void UpdateSettings(Settings settings)
        {
            _settings = settings;
        }

        public void Dispose()
        {
            CancelRender();
            CancelPrefetch();
            if (pictureBoxes != null)
                DisposePictureBoxes();
            _renderCts?.Dispose();
            _renderCts = null;
        }
    }
}
