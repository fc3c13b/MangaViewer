using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace MangaViewer
{
    class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (IsolatedFolderPicker.IsHelperMode(args))
            {
                Environment.ExitCode = IsolatedFolderPicker.RunHelper();
                return;
            }

            LogWriter.WriteStartupLog("=== MangaViewer Starting ===");
            if (!ValidateRuntimeAgainstProject())
                return;
            WriteVersionGuardLog();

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

        private static void WriteVersionGuardLog()
        {
            try
            {
                var assembly = typeof(Constants).Assembly;
                string assemblyPath = assembly.Location;
                string informational = assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                    ?.InformationalVersion ?? "(none)";
                string assemblyVersion = assembly.GetName().Version?.ToString() ?? "(none)";
                string fileVersion = File.Exists(assemblyPath)
                    ? FileVersionInfo.GetVersionInfo(assemblyPath).FileVersion ?? "(none)"
                    : "(missing)";
                string appVersion = Constants.AppVersion;
                string tfm = AppContext.TargetFrameworkName ?? "(unknown)";

                LogWriter.WriteStartupLog(
                    $"[VERSION-GUARD] path={assemblyPath} tfm={tfm} appVersion={appVersion} informational={informational} assembly={assemblyVersion} file={fileVersion}");
            }
            catch (Exception ex)
            {
                LogWriter.WriteErrorLog($"[VERSION-GUARD] failed: {ex}");
            }
        }

        private static bool ValidateRuntimeAgainstProject()
        {
            try
            {
                var assembly = typeof(Constants).Assembly;
                string assemblyPath = assembly.Location;
                string runtimeVersion = Constants.AppVersion;
                string runtimeMoniker = AppContext.TargetFrameworkName ?? "(unknown)";

                string? projectPath = FindProjectFile(assemblyPath, "MangaViewer.csproj");
                if (string.IsNullOrEmpty(projectPath))
                    return true;

                var doc = XDocument.Load(projectPath);
                var root = doc.Root;
                if (root == null)
                    return true;

                XNamespace ns = root.Name.Namespace;
                string expectedTfm = root
                    .Descendants(ns + "TargetFramework")
                    .Select(x => x.Value.Trim())
                    .FirstOrDefault(x => !string.IsNullOrEmpty(x)) ?? string.Empty;
                string expectedVersion = root
                    .Descendants(ns + "Version")
                    .Select(x => x.Value.Trim())
                    .FirstOrDefault(x => !string.IsNullOrEmpty(x)) ?? string.Empty;

                string expectedMoniker = ConvertTfmToMoniker(expectedTfm);
                bool tfmMismatch = !string.IsNullOrEmpty(expectedMoniker) && !string.Equals(runtimeMoniker, expectedMoniker, StringComparison.OrdinalIgnoreCase);
                bool versionMismatch = !string.IsNullOrEmpty(expectedVersion) && !string.Equals(runtimeVersion, expectedVersion, StringComparison.OrdinalIgnoreCase);

                if (!tfmMismatch && !versionMismatch)
                    return true;

                string message =
                    "実行中バイナリがプロジェクト定義と一致しません。旧成果物が起動された可能性があります。" + Environment.NewLine +
                    $"実行TFM: {runtimeMoniker}" + Environment.NewLine +
                    $"期待TFM: {expectedMoniker} ({expectedTfm})" + Environment.NewLine +
                    $"実行Version: {runtimeVersion}" + Environment.NewLine +
                    $"期待Version: {expectedVersion}" + Environment.NewLine +
                    $"実行ファイル: {assemblyPath}" + Environment.NewLine +
                    $"プロジェクト: {projectPath}";

                LogWriter.WriteErrorLog("[VERSION-GUARD] mismatch detected. " + message);
                MessageBox.Show(message, "起動停止: 旧モジュール検知", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            catch (Exception ex)
            {
                LogWriter.WriteErrorLog($"[VERSION-GUARD] validate failed: {ex}");
                return true;
            }
        }

        private static string? FindProjectFile(string assemblyPath, string projectFileName)
        {
            string? baseDir = Path.GetDirectoryName(assemblyPath);
            if (string.IsNullOrEmpty(baseDir))
                return null;

            var dir = new DirectoryInfo(baseDir);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, projectFileName);
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            return null;
        }

        private static string ConvertTfmToMoniker(string tfm)
        {
            if (string.IsNullOrWhiteSpace(tfm))
                return string.Empty;

            string normalized = tfm.Trim().ToLowerInvariant();
            if (!normalized.StartsWith("net", StringComparison.Ordinal))
                return string.Empty;

            string versionPart = normalized.Substring(3);
            int dashIndex = versionPart.IndexOf('-');
            if (dashIndex >= 0)
                versionPart = versionPart.Substring(0, dashIndex);

            if (!Version.TryParse(versionPart, out var parsed))
                return string.Empty;

            return $".NETCoreApp,Version=v{parsed.Major}.{parsed.Minor}";
        }
    }
}
