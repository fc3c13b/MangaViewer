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
        /// <summary>
        /// 最小表示枚数の値
        /// </summary>
        public int MinDisplayCountValue => (int)numMinDisplayCount.Value;

        /// <summary>
        /// 最大表示画像数の値
        /// </summary>
        public int MaxDisplayCountValue => (int)numMaxDisplayCount.Value;

        /// <summary>
        /// 最小評価値の値（0-10, デフォルト8）
        /// </summary>
        public int MinEvaluationValue => (int)numMinEvaluation.Value;

        /// <summary>
        /// ノーマル表示時の画像領域幅比率（%）
        /// </summary>
        public int NormalModeImageAreaPercent => (int)numNormalLayoutRatio.Value;

        /// <summary>
        /// 全画面表示時の画像領域幅比率（%）
        /// </summary>
        public int FullScreenModeImageAreaPercent => (int)numFullScreenLayoutRatio.Value;

        /// <summary>
        /// 評価値フィルタ有効/無効（デフォルト true）
        /// </summary>
        public bool MinEvaluationFilterEnabledValue => cbMinEvalFilterEnabled.Checked;

        /// <summary>
        /// 評価値フィルタの比較モード（true=等しい, false=以上）
        /// </summary>
        public bool MinEvaluationEqualFilterValue => cbMinEvalEqualFilter.Checked;

        /// <summary>
        /// 読了位置から読み始めるかどうか
        /// </summary>
        public bool StartFromLastViewedPositionValue => cbStartFromLastViewedPosition.Checked;

        /// <summary>
        /// CBZファイルのDL完了後に画像表示するか（true=完全展開を待つ, false=進捗展開で即表示）
        /// </summary>
        public bool WaitForFullCbzDownloadValue => cbWaitForFullCbzDownload.Checked;

        // デフォルト値
        private const int DefaultMinDisplayCount = 20;
        private const int DefaultMaxDisplayCount = 1000;
        private const int DefaultMinEvaluation = 8;
        private const int DefaultDisplayCountVal = 2;
        private const int DefaultNormalModeImageAreaPercent = 72;
        private const int DefaultFullScreenModeImageAreaPercent = 85;

        // 新フィルタ用コントロール
        private CheckBox cbMinEvalFilterEnabled = null!;
        private CheckBox cbMinEvalEqualFilter = null!;
        private CheckBox cbStartFromLastViewedPosition = null!;
        private CheckBox cbWaitForFullCbzDownload = null!;

        // 起動時に表示するコンテンツの選択メニュー
        private ComboBox cmbStartupDisplayMode = null!;

        /// <summary>
        /// 起動時に表示するコンテンツ（0=リスト先頭, 1=前回表示, 2=未評価）
        /// </summary>
        public int StartupDisplayModeValue => Math.Max(0, cmbStartupDisplayMode.SelectedIndex);
        private void LoadSettings()
        {
            int count = DefaultMinDisplayCount;
            int maxCount = DefaultMaxDisplayCount;
            int minEval = DefaultMinEvaluation;
            int displayCnt = DefaultDisplayCountVal;
            int normalPercent = DefaultNormalModeImageAreaPercent;
            int fullScreenPercent = DefaultFullScreenModeImageAreaPercent;

            bool startFromLastViewedPosition = true;
            bool minEvalFilterEnabled = true;
            bool minEvalEqualFilter = false;
            bool waitForFullCbzDownload = false;
            int startupDisplayMode = 0;

            if (File.Exists(SettingsFilePath))
            {
                try
                {
                    var json = File.ReadAllText(SettingsFilePath);
                    using var doc = JsonDocument.Parse(json);

                    if (doc.RootElement.TryGetProperty("MinDisplayCount", out var countProp)
                        && countProp.ValueKind == JsonValueKind.Number)
                    {
                        int val = countProp.GetInt32();
                        if (val >= 2 && val <= 99999)
                            count = val;
                    }

                    if (doc.RootElement.TryGetProperty("MaxDisplayCount", out var maxCountProp)
                        && maxCountProp.ValueKind == JsonValueKind.Number)
                    {
                        int val = maxCountProp.GetInt32();
                        if (val > count)
                            maxCount = val;
                    }

                    if (doc.RootElement.TryGetProperty("MinEvaluation", out var evalProp)
                        && evalProp.ValueKind == JsonValueKind.Number)
                    {
                        int val = evalProp.GetInt32();
                        if (val >= 0 && val <= 10)
                            minEval = val;
                    }

                    if (doc.RootElement.TryGetProperty("DisplayCount", out var displayProp)
                        && displayProp.ValueKind == JsonValueKind.Number)
                    {
                        int val = displayProp.GetInt32();
                        if (val == 2 || val == 8)
                            displayCnt = val;
                    }

                    // レイアウト比率：存在すれば使用、なければデフォルト
                    if (doc.RootElement.TryGetProperty("NormalModeImageAreaPercent", out var normalProp)
                        && normalProp.ValueKind == JsonValueKind.Number)
                    {
                        int val = normalProp.GetInt32();
                        if (val >= 50 && val <= 95)
                            normalPercent = val;
                    }

                    if (doc.RootElement.TryGetProperty("FullScreenModeImageAreaPercent", out var fullScreenProp)
                        && fullScreenProp.ValueKind == JsonValueKind.Number)
                    {
                        int val = fullScreenProp.GetInt32();
                        if (val >= 70 && val <= 98)
                            fullScreenPercent = val;
                    }

                    if (doc.RootElement.TryGetProperty("StartFromLastViewedPosition", out var startFromProp)
                        && (startFromProp.ValueKind == JsonValueKind.True || startFromProp.ValueKind == JsonValueKind.False))
                    {
                        startFromLastViewedPosition = startFromProp.GetBoolean();
                    }

                    // 評価値フィルタ設定読み込み（旧 DbFilterGreaterOrEqual から移行）
                    if (doc.RootElement.TryGetProperty("MinEvaluationFilterEnabled", out var mefProp) && (mefProp.ValueKind == JsonValueKind.True || mefProp.ValueKind == JsonValueKind.False))
                    {
                        minEvalFilterEnabled = mefProp.GetBoolean();
                    }
                    else if (doc.RootElement.TryGetProperty("DbFilterGreaterOrEqual", out var oldProp) && (oldProp.ValueKind == JsonValueKind.True || oldProp.ValueKind == JsonValueKind.False))
                    {
                        // 旧キーからの移行：DbFilterGreaterOrEqual=false → MinEvaluationEqualFilter=true
                        minEvalFilterEnabled = true;
                        minEvalEqualFilter = !oldProp.GetBoolean();
                    }

                    if (doc.RootElement.TryGetProperty("MinEvaluationEqualFilter", out var meqProp) && (meqProp.ValueKind == JsonValueKind.True || meqProp.ValueKind == JsonValueKind.False))
                    {
                        minEvalEqualFilter = meqProp.GetBoolean();
                    }

                    if (doc.RootElement.TryGetProperty("WaitForFullCbzDownload", out var wffdProp) && (wffdProp.ValueKind == JsonValueKind.True || wffdProp.ValueKind == JsonValueKind.False))
                    {
                        waitForFullCbzDownload = wffdProp.GetBoolean();
                    }

                    if (doc.RootElement.TryGetProperty("StartupDisplayMode", out var sdmProp)
                        && sdmProp.ValueKind == JsonValueKind.Number)
                    {
                        int val = sdmProp.GetInt32();
                        if (val >= 0 && val <= 2)
                            startupDisplayMode = val;
                    }

                    // 設定値が存在しなかった場合はデフォルト値を保存（新旧互換対応）
                    bool countExists = doc.RootElement.TryGetProperty("MinDisplayCount", out _);
                    bool maxCountExists = doc.RootElement.TryGetProperty("MaxDisplayCount", out _);
                    bool evalExists = doc.RootElement.TryGetProperty("MinEvaluation", out _);
                    bool displayExists = doc.RootElement.TryGetProperty("DisplayCount", out _);

                    if (!countExists || !maxCountExists || !evalExists || !displayExists)
                    {
                        SaveSettingsToFile(
                            count,
                            maxCount,
                            minEval,
                            displayCnt,
                            normalPercent,
                            fullScreenPercent,
                            startFromLastViewedPosition,
                            waitForFullCbzDownload);
                    }
                }
                catch
                {
                    // 読み込み失敗時はデフォルト値を使用 + デフォルト保存
                    SaveSettingsToFile(
                        DefaultMinDisplayCount,
                        DefaultMaxDisplayCount,
                        DefaultMinEvaluation,
                        DefaultDisplayCountVal,
                        DefaultNormalModeImageAreaPercent,
                        DefaultFullScreenModeImageAreaPercent,
                        true,
                        false);
                }
            }

            // UI に反映
            numMinDisplayCount.Value = count;
            numMaxDisplayCount.Minimum = count + 1;
            numMaxDisplayCount.Value = Math.Max(maxCount, count + 1);
            numMinEvaluation.Value = minEval;

            // レイアウト比率を反映（範囲制限付き）
            if (normalPercent >= (int)numNormalLayoutRatio.Minimum && normalPercent <= (int)numNormalLayoutRatio.Maximum)
                numNormalLayoutRatio.Value = normalPercent;

            if (fullScreenPercent >= (int)numFullScreenLayoutRatio.Minimum && fullScreenPercent <= (int)numFullScreenLayoutRatio.Maximum)
                numFullScreenLayoutRatio.Value = fullScreenPercent;

            cbStartFromLastViewedPosition.Checked = startFromLastViewedPosition;
            cbWaitForFullCbzDownload.Checked = waitForFullCbzDownload;

            // 評価値フィルタ設定を反映
            cbMinEvalFilterEnabled.Checked = minEvalFilterEnabled;
            cbMinEvalEqualFilter.Checked = minEvalEqualFilter;

            // 起動時の表示設定を反映
            if (startupDisplayMode >= 0 && startupDisplayMode < cmbStartupDisplayMode.Items.Count)
                cmbStartupDisplayMode.SelectedIndex = startupDisplayMode;

            // 初期値でフィルター統計を表示
            UpdateFilterStats();
        }

        /// <summary>
        /// OK ボタン押下処理：新しい設定を保存
        /// </summary>
        private void BtnOk_Click(object? sender, EventArgs e)
        {
            int minDisplayCount = (int)numMinDisplayCount.Value;
            int maxDisplayCount = MaxDisplayCountValue;
            int minEvaluation = (int)numMinEvaluation.Value;

            // DisplayCount は UI に表示しないが JSON には保存
            int displayCount = DefaultDisplayCountVal;

            int normalPercent = NormalModeImageAreaPercent;
            int fullScreenPercent = FullScreenModeImageAreaPercent;
            bool startFromLastViewedPosition = StartFromLastViewedPositionValue;
            bool waitForFullCbzDownload = WaitForFullCbzDownloadValue;

            SaveSettingsToFile(
                minDisplayCount, maxDisplayCount, minEvaluation, displayCount,
                normalPercent, fullScreenPercent, startFromLastViewedPosition, waitForFullCbzDownload);

            this.DialogResult = DialogResult.OK;
        }

        /// <summary>
        /// 設定を JSON ファイルに保存（既存キーを保持、必要に応じて上書き）
        /// </summary>
        private void SaveSettingsToFile(
            int minDisplayCount,
            int maxDisplayCount,
            int minEvaluation,
            int displayCount,
            int normalPercent,
            int fullScreenPercent,
            bool startFromLastViewedPosition,
            bool waitForFullCbzDownload)
        {
            try
            {
                var existing = new Dictionary<string, JsonElement>();

                if (File.Exists(SettingsFilePath))
                {
                    var json = File.ReadAllText(SettingsFilePath);
                    using (var doc = JsonDocument.Parse(json))
                    {
                        foreach (var prop in doc.RootElement.EnumerateObject())
                        {
                            existing[prop.Name] = prop.Value.Clone();
                        }
                    }
                }

                // 設定値を保存（DisplayCount は UI に表示しないが JSON キーは維持）
                existing["MinDisplayCount"] = JsonSerializer.SerializeToElement(minDisplayCount);
                existing["MaxDisplayCount"] = JsonSerializer.SerializeToElement(maxDisplayCount);
                existing["MinEvaluation"] = JsonSerializer.SerializeToElement(minEvaluation);
                existing["DisplayCount"] = JsonSerializer.SerializeToElement(displayCount);
                existing["NormalModeImageAreaPercent"] = JsonSerializer.SerializeToElement(normalPercent);
                existing["FullScreenModeImageAreaPercent"] = JsonSerializer.SerializeToElement(fullScreenPercent);
                existing["StartFromLastViewedPosition"] = JsonSerializer.SerializeToElement(startFromLastViewedPosition);
                existing["WaitForFullCbzDownload"] = JsonSerializer.SerializeToElement(waitForFullCbzDownload);

                // 評価値フィルタ設定
                existing["MinEvaluationFilterEnabled"] = JsonSerializer.SerializeToElement(cbMinEvalFilterEnabled.Checked);
                existing["MinEvaluationEqualFilter"] = JsonSerializer.SerializeToElement(cbMinEvalEqualFilter.Checked);

                // 起動時の表示設定
                existing["StartupDisplayMode"] = JsonSerializer.SerializeToElement(Math.Max(0, cmbStartupDisplayMode.SelectedIndex));
                // フォルダー選択方式の切り替えUIは廃止し、分離したExplorer風を固定で保存する。
                existing["FolderPickerMode"] = JsonSerializer.SerializeToElement((int)FolderPickerMode.IsolatedExplorer);

                // 旧キーの削除（RatingOneKeywords, DbFilterGreaterOrEqual, DbMinDisplayCount, etc.）
                existing.Remove("RatingOneKeywords");
                existing.Remove("DbFilterGreaterOrEqual");
                existing.Remove("DbMinDisplayCount");
                existing.Remove("DbMaxDisplayCount");
                existing.Remove("DbMinEvaluation");

                var options = new JsonSerializerOptions { WriteIndented = true };
                string resultJson = JsonSerializer.Serialize(existing, options);
                File.WriteAllText(SettingsFilePath, resultJson);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"設定の保存に失敗しました：{ex.Message}", "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}

