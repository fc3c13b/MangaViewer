using System;
using System.IO;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace MangaViewer
{
    class Program
    {
        [STAThread]
        static void Main()
        {
            LogWriter.WriteStartupLog("=== MangaViewer Starting ===");

            // グローバル例外ハンドラ（UIスレッド以外）
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                try
                {
                    string msg = $"UnhandledException: {e.ExceptionObject}";
                    LogWriter.WriteErrorLog(msg);
                }
                catch { /* ログ書き込み失敗時は何もしない */ }
            };

            // グローバル例外ハンドラ（UIスレッド）
            Application.ThreadException += (s, e) =>
            {
                try
                {
                    string msg = $"ThreadException: {e.Exception}";
                    LogWriter.WriteErrorLog(msg);
                }
                catch { /* ログ書き込み失敗時は何もしない */ }
            };
            // タスクで発生した未観測例外を捕捉してログへ
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                try
                {
                    LogWriter.WriteErrorLog($"UnobservedTaskException: {e.Exception}");
                    e.SetObserved();
                }
                catch { }
            };

            // 起動時: ratings_cache.json をメモリにロード（READ ONLY フォルダ向け）
            try
            {
                LogWriter.WriteStartupLog("Loading rating cache...");
                RatingService.LoadReadOnlyCache();
                LogWriter.WriteStartupLog("Rating cache loaded OK");
            }
            catch (Exception ex)
            {
                LogWriter.WriteErrorLog($"Rating cache load failed: {ex}");
            }

            // アプリケーション終了時にratings_cache.jsonを保存
            Application.ApplicationExit += (s, e) => RatingService.FlushReadOnlyCache();

            // キャッシュは再起動後も維持するため、起動時削除を廃止（TASK09.32）

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Form1? form = null;
            try
            {
                LogWriter.WriteStartupLog("Creating Form1...");
                form = new Form1();
                // 画像ロードのデバッグログは本番では無効化（全ロードで同期ファイル追記が発生し、
                // 表示/先読みスレッドが競合してページ送りが遅くなるため）。調査時のみ true にする。
                ImageService.SetDebugLogging(false);
                // 縮小デコード（残課題E）: 表示（PictureBox Zoom）では画面解像度を超える画素は
                // 見えないため、デコード時の長辺を画面高さに制限してデコード/コピー量を減らす。
                try
                {
                    int screenHeight = Screen.PrimaryScreen?.Bounds.Height ?? 0;
                    if (screenHeight > 0)
                        form._imageService.MaxDecodeEdge = screenHeight;
                }
                catch { /* 画面情報取得失敗時は原寸デコード（無効）のまま */ }
                LogWriter.WriteStartupLog("Form1 created OK");
                // テスト用: エラーログにスタートアップ完了を出力してログ書き込み確認
                LogWriter.WriteErrorLog("[Test] Startup complete. ErrorLog should contain this line.");
            }
            catch (Exception ex)
            {
                LogWriter.WriteErrorLog($"Form1 constructor failed: {ex}");
                MessageBox.Show($"起動エラー: {ex.Message}", "MangaViewer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (form == null)
                return;

            try
            {
                LogWriter.WriteStartupLog("Running Application...");
                Application.Run(form);
                LogWriter.WriteStartupLog("Application exited normally");
            }
            catch (Exception ex)
            {
                LogWriter.WriteErrorLog($"Application.Run failed: {ex}");
                MessageBox.Show($"実行エラー: {ex.Message}", "MangaViewer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
