using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MangaViewer
{
    public partial class SettingsDialog : Form
    {
        private string RootFolder => GetRootFolder();

        private string GetRootFolder()
        {
            try
            {
                if (File.Exists(SettingsFilePath))
                {
                    var json = File.ReadAllText(SettingsFilePath);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("LastRootFolder", out var prop)
                        && prop.ValueKind == JsonValueKind.String)
                    {
                        string path = prop.ToString();
                        // Directory.Exists は NAS パスで長時間ブロックする可能性があるため省略し、
                        // パスが空でなければそのまま返す（ComputeDisplayStats 内で安全に処理される）
                        if (!string.IsNullOrEmpty(path))
                            return path;
                    }
                }
            }
            catch { }
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        /// <summary>
        /// フィルター統計を更新してUIに表示。
        /// UI値はUIスレッドで取得してからバックグラウンドで計算し、
        /// ダイアログ破棄済みの場合は Invoke をスキップする。
        /// </summary>
        private void UpdateFilterStats()
        {
            // UI値はUIスレッドで取得する（クロススレッドアクセス防止）
            string root = RootFolder;
            int minImages = (int)numMinDisplayCount.Value;
            int maxImages = (int)numMaxDisplayCount.Value;
            int minRating = (int)numMinEvaluation.Value;

            Task.Run(() =>
            {
                try
                {
                    var (imagePass, total, ratingPass) = _folderService.ComputeDisplayStats(root, minImages, maxImages, minRating);

                    // ダイアログが既に破棄されていれば Invoke しない
                    if (IsDisposed || !IsHandleCreated) return;

                    try
                    {
                        this.Invoke(new Action(() =>
                        {
                            if (IsDisposed) return;
                            lblImageFilterStats.Text = $"[{imagePass}/{total}]";
                            lblRatingFilterStats.Text = $"[{ratingPass}/{imagePass}]";
                        }));
                    }
                    catch (ObjectDisposedException) { }
                    catch (InvalidOperationException) { }
                }
                catch
                {
                    // 統計計算失敗はサイレントに無視
                }
            });
        }
    }
}

