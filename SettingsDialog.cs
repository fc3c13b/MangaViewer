using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MangaViewer
{
    /// <summary>
    /// 設定ダイアログ（Ctrl+0 で表示）
    /// setting.json の読み出し・保存を自動処理
    /// </summary>
    public partial class SettingsDialog : Form
    {
        private Label labelTitle = null!;
        private Label labelVersion = null!;
        private Button btnOk = null!;
        private Button btnCancel = null!;
        private Button btnCopyLatestCj = null!;

        // 最小表示枚数設定用コントロール
        private NumericUpDown numMinDisplayCount = null!;
        private Label labelMinDisplayUnit = null!;

        // 最大表示画像数設定用コントロール
        private NumericUpDown numMaxDisplayCount = null!;

        // 最小評価値設定用コントロール
        private NumericUpDown numMinEvaluation = null!;
        private Label labelMinEvaluation = null!;

        // フィルター統計表示ラベル
        private Label lblImageFilterStats = null!;
        private Label lblRatingFilterStats = null!;

        // レイアウト比率設定用コントロール（ノーマル）：数値入力
        private NumericUpDown numNormalLayoutRatio = null!;

        // レイアウト比率設定用コントロール（全画面）：数値入力
        private NumericUpDown numFullScreenLayoutRatio = null!;

        // ルートフォルダパス（統計計算用）
        private string RootFolder => GetRootFolder();

        private FolderService _folderService = null!;

        // 設定ファイルパス（Form1 と共通）
        private static string SettingsFilePath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "setting.json");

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
        private ComboBox cmbFolderPickerMode = null!;

        /// <summary>
        /// 起動時に表示するコンテンツ（0=リスト先頭, 1=前回表示, 2=未評価）
        /// </summary>
        public int StartupDisplayModeValue => Math.Max(0, cmbStartupDisplayMode.SelectedIndex);
        public FolderPickerMode FolderPickerModeValue =>
            cmbFolderPickerMode.SelectedIndex == 1 ? FolderPickerMode.CustomModal : FolderPickerMode.IsolatedExplorer;

        public SettingsDialog()
        {
            _folderService = new FolderService(new Settings());
            InitializeComponent();
        }

        private void InitializeComponent()
        {
            // ダイアログ基本設定
            this.Text = "設定";
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Size = new System.Drawing.Size(420, 820);
            this.MinimizeBox = false;
            this.MaximizeBox = false;
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.BackColor = Color.FromArgb(40, 40, 40);

            // タイトルラベル
            labelTitle = new Label
            {
                Text = "Manga Viewer 設定",
                AutoSize = true,
                ForeColor = Color.White,
                Font = new System.Drawing.Font("Meiryo UI", 12F, FontStyle.Bold),
            };
            labelTitle.Location = new System.Drawing.Point(20, 15);
            this.Controls.Add(labelTitle);

            // 最小表示枚数 ラベル
            Label labelMinDisplayCount = new Label
            {
                Text = "最小表示枚数：",
                AutoSize = true,
                ForeColor = Color.White,
                Font = new System.Drawing.Font("Meiryo UI", 10F),
                Location = new System.Drawing.Point(20, 55),
            };
            this.Controls.Add(labelMinDisplayCount);

            // 最小表示枚数 NumericUpDown
            numMinDisplayCount = new NumericUpDown
            {
                Minimum = 2,
                Maximum = 99999,
                Value = DefaultMinDisplayCount,
                Location = new System.Drawing.Point(140, 53),
                Size = new System.Drawing.Size(80, 25),
                BackColor = Color.FromArgb(60, 60, 60),
                ForeColor = Color.White,
            };
            this.Controls.Add(numMinDisplayCount);

            // 「枚」ラベル
            labelMinDisplayUnit = new Label
            {
                Text = "枚",
                AutoSize = true,
                ForeColor = Color.LightGray,
                Font = new System.Drawing.Font("Meiryo UI", 10F),
                Location = new System.Drawing.Point(225, 57),
            };
            this.Controls.Add(labelMinDisplayUnit);

            // 「枚」の右隣：統計表示
            lblImageFilterStats = new Label
            {
                Text = "",
                AutoSize = true,
                ForeColor = Color.Cyan,
                Font = new System.Drawing.Font("Meiryo UI", 9F),
                Location = new System.Drawing.Point(250, 57),
            };
            this.Controls.Add(lblImageFilterStats);

            // 最大表示画像数 ラベル
            Label labelMaxDisplayCount = new Label
            {
                Text = "最大表示画像数：",
                AutoSize = true,
                ForeColor = Color.White,
                Font = new System.Drawing.Font("Meiryo UI", 10F),
                Location = new System.Drawing.Point(20, 95),
            };
            this.Controls.Add(labelMaxDisplayCount);

            // 最大表示画像数 NumericUpDown
            numMaxDisplayCount = new NumericUpDown
            {
                Minimum = DefaultMinDisplayCount + 1,
                Maximum = 100000,
                Value = DefaultMaxDisplayCount,
                Location = new System.Drawing.Point(140, 93),
                Size = new System.Drawing.Size(80, 25),
                BackColor = Color.FromArgb(60, 60, 60),
                ForeColor = Color.White,
            };
            this.Controls.Add(numMaxDisplayCount);

            Label labelMaxDisplayUnit = new Label
            {
                Text = "枚",
                AutoSize = true,
                ForeColor = Color.LightGray,
                Font = new System.Drawing.Font("Meiryo UI", 10F),
                Location = new System.Drawing.Point(225, 97),
            };
            this.Controls.Add(labelMaxDisplayUnit);

            // 最小評価値 ラベル
            labelMinEvaluation = new Label
            {
                Text = "最小評価値：",
                AutoSize = true,
                ForeColor = Color.White,
                Font = new System.Drawing.Font("Meiryo UI", 10F),
                Location = new System.Drawing.Point(20, 135),
            };
            this.Controls.Add(labelMinEvaluation);

            // 最小評価値 NumericUpDown
            numMinEvaluation = new NumericUpDown
            {
                Minimum = 0,
                Maximum = 10,
                Value = DefaultMinEvaluation,
                Location = new System.Drawing.Point(140, 133),
                Size = new System.Drawing.Size(80, 25),
                BackColor = Color.FromArgb(60, 60, 60),
                ForeColor = Color.White,
            };
            this.Controls.Add(numMinEvaluation);

            // numMinEvaluation の右隣：統計表示
            lblRatingFilterStats = new Label
            {
                Text = "",
                AutoSize = true,
                ForeColor = Color.Cyan,
                Font = new System.Drawing.Font("Meiryo UI", 9F),
                Location = new System.Drawing.Point(250, 137),
            };
            this.Controls.Add(lblRatingFilterStats);

            // セクション区切り（レイアウト比率）
            Label labelLayoutSection = new Label
            {
                Text = "画像領域の横幅比",
                AutoSize = true,
                ForeColor = Color.LimeGreen,
                Font = new System.Drawing.Font("Meiryo UI", 10F, FontStyle.Bold),
                Location = new System.Drawing.Point(20, 215),
            };
            this.Controls.Add(labelLayoutSection);

            // ノーマル表示：画像領域幅比率（数値入力）
            Label labelNormalLayoutRatioHint = new Label
            {
                Text = "ノーマル表示の画像領域幅:",
                AutoSize = true,
                ForeColor = Color.White,
                Font = new System.Drawing.Font("Meiryo UI", 9F),
                Location = new System.Drawing.Point(20, 240),
            };
            this.Controls.Add(labelNormalLayoutRatioHint);

            numNormalLayoutRatio = new NumericUpDown
            {
                Minimum = 50,
                Maximum = 95,
                Value = DefaultNormalModeImageAreaPercent,
                Location = new System.Drawing.Point(170, 238),
                Size = new System.Drawing.Size(80, 25),
                BackColor = Color.FromArgb(60, 60, 60),
                ForeColor = Color.White,
            };
            this.Controls.Add(numNormalLayoutRatio);

            Label labelNormalPercentUnit = new Label
            {
                Text = "%",
                AutoSize = true,
                ForeColor = Color.LightGray,
                Font = new System.Drawing.Font("Meiryo UI", 9F),
                Location = new System.Drawing.Point(255, 242),
            };
            this.Controls.Add(labelNormalPercentUnit);

            // ノーマル説明
            Label labelNormalHint = new Label
            {
                Text = "(残り % はフォルダリスト領域)",
                AutoSize = true,
                ForeColor = Color.LightGray,
                Font = new System.Drawing.Font("Meiryo UI", 8F),
                Location = new System.Drawing.Point(20, 270),
            };
            this.Controls.Add(labelNormalHint);

            // 全画面表示：画像領域幅比率（数値入力）
            Label labelFullScreenLayoutRatioHint = new Label
            {
                Text = "全画面表示の画像領域幅:",
                AutoSize = true,
                ForeColor = Color.White,
                Font = new System.Drawing.Font("Meiryo UI", 9F),
                Location = new System.Drawing.Point(20, 305),
            };
            this.Controls.Add(labelFullScreenLayoutRatioHint);

            numFullScreenLayoutRatio = new NumericUpDown
            {
                Minimum = 70,
                Maximum = 98,
                Value = DefaultFullScreenModeImageAreaPercent,
                Location = new System.Drawing.Point(170, 303),
                Size = new System.Drawing.Size(80, 25),
                BackColor = Color.FromArgb(60, 60, 60),
                ForeColor = Color.White,
            };
            this.Controls.Add(numFullScreenLayoutRatio);

            Label labelFullPercentUnit = new Label
            {
                Text = "%",
                AutoSize = true,
                ForeColor = Color.LightGray,
                Font = new System.Drawing.Font("Meiryo UI", 9F),
                Location = new System.Drawing.Point(255, 307),
            };
            this.Controls.Add(labelFullPercentUnit);

            // 読了位置から読み始める
            cbStartFromLastViewedPosition = new CheckBox
            {
                Text = "読了位置から読み始める",
                Location = new System.Drawing.Point(20, 340),
                AutoSize = true,
                ForeColor = Color.White,
                BackColor = Color.FromArgb(40, 40, 40),
                Checked = true,
            };
            this.Controls.Add(cbStartFromLastViewedPosition);

            // 評価値フィルタ設定セクション
            Label labelFilterSection = new Label
            {
                Text = "評価値フィルタ設定",
                AutoSize = true,
                ForeColor = Color.LimeGreen,
                Font = new System.Drawing.Font("Meiryo UI", 10F, FontStyle.Bold),
                Location = new System.Drawing.Point(20, 380),
            };
            this.Controls.Add(labelFilterSection);

            // 評価値フィルタ有効/無効
            cbMinEvalFilterEnabled = new CheckBox
            {
                Text = "評価値フィルタを有効にする",
                Location = new System.Drawing.Point(20, 410),
                AutoSize = true,
                ForeColor = Color.White,
                BackColor = Color.FromArgb(40, 40, 40),
                Checked = true, // デフォルト有効
            };
            this.Controls.Add(cbMinEvalFilterEnabled);

            // 評価値フィルタの比較モード（「以上」vs「等しい」）
            cbMinEvalEqualFilter = new CheckBox
            {
                Text = "評価値を『等しい』でフィルタする（OFF=「以上」）",
                Location = new System.Drawing.Point(20, 440),
                AutoSize = true,
                ForeColor = Color.White,
                BackColor = Color.FromArgb(40, 40, 40),
                Checked = false, // デフォルト「以上」
            };
            this.Controls.Add(cbMinEvalEqualFilter);

            // CBZ表示設定セクション
            Label labelCbzSection = new Label
            {
                Text = "CBZ表示設定",
                AutoSize = true,
                ForeColor = Color.LimeGreen,
                Font = new System.Drawing.Font("Meiryo UI", 10F, FontStyle.Bold),
                Location = new System.Drawing.Point(20, 475),
            };
            this.Controls.Add(labelCbzSection);

            // CBZファイルのDL完了後に画像表示する
            cbWaitForFullCbzDownload = new CheckBox
            {
                Text = "CBZファイルのDL完了後に画像表示する",
                Location = new System.Drawing.Point(20, 505),
                AutoSize = true,
                ForeColor = Color.White,
                BackColor = Color.FromArgb(40, 40, 40),
                Checked = false, // デフォルト：進捗展開(案A')で即表示
            };
            this.Controls.Add(cbWaitForFullCbzDownload);

            // 起動時の表示設定セクション
            Label labelStartupSection = new Label
            {
                Text = "起動時の表示",
                AutoSize = true,
                ForeColor = Color.LimeGreen,
                Font = new System.Drawing.Font("Meiryo UI", 10F, FontStyle.Bold),
                Location = new System.Drawing.Point(20, 545),
            };
            this.Controls.Add(labelStartupSection);

            // 起動時に表示するコンテンツの選択メニュー
            cmbStartupDisplayMode = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new System.Drawing.Point(20, 573),
                Size = new System.Drawing.Size(360, 28),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(60, 60, 60),
                FlatStyle = FlatStyle.Flat,
                Font = new System.Drawing.Font("Meiryo UI", 9F),
            };
            cmbStartupDisplayMode.Items.AddRange(new object[]
            {
                "リストの先頭から表示する",
                "前回最後に表示していたコンテンツを表示する",
                "評価値がついていないコンテンツを表示する",
            });
            cmbStartupDisplayMode.SelectedIndex = 0;
            this.Controls.Add(cmbStartupDisplayMode);

            Label labelFolderPickerSection = new Label
            {
                Text = "フォルダー選択ダイアログ",
                AutoSize = true,
                ForeColor = Color.LimeGreen,
                Font = new System.Drawing.Font("Meiryo UI", 10F, FontStyle.Bold),
                Location = new System.Drawing.Point(20, 615),
            };
            this.Controls.Add(labelFolderPickerSection);

            cmbFolderPickerMode = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new System.Drawing.Point(20, 643),
                Size = new System.Drawing.Size(360, 28),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(60, 60, 60),
                FlatStyle = FlatStyle.Flat,
                Font = new System.Drawing.Font("Meiryo UI", 9F),
            };
            cmbFolderPickerMode.Items.AddRange(new object[]
            {
                "分離したExplorer風ダイアログ（既定）",
                "自前フォルダー選択モーダル（安定優先）",
            });
            cmbFolderPickerMode.SelectedIndex = 0;
            this.Controls.Add(cmbFolderPickerMode);

            // 最新CJをコピーする
            btnCopyLatestCj = new Button
            {
                Text = "最新CJをコピーする",
                Size = new System.Drawing.Size(180, 30),
                Location = new System.Drawing.Point(20, 685),
            };
            this.Controls.Add(btnCopyLatestCj);

            // バージョン表示ラベル（下部：Constants から一元取得）
            labelVersion = new Label
            {
                Text = $"アプリバージョン: Ver{Constants.AppVersion}",
                AutoSize = true,
                ForeColor = Color.LightGray,
                Font = new System.Drawing.Font("Meiryo UI", 10F),
            };
            labelVersion.Location = new System.Drawing.Point(20, this.ClientSize.Height - 90);
            this.Controls.Add(labelVersion);

            // OK ボタン
            btnOk = new Button
            {
                Text = "OK",
                Size = new System.Drawing.Size(100, 30),
                Location = new System.Drawing.Point(this.ClientSize.Width / 2 - 120, this.ClientSize.Height - 45),
            };
            btnOk.Click += BtnOk_Click;
            this.Controls.Add(btnOk);

            // キャンセル ボタン
            btnCancel = new Button
            {
                Text = "キャンセル",
                Size = new System.Drawing.Size(100, 30),
                Location = new System.Drawing.Point(this.ClientSize.Width / 2 + 20, this.ClientSize.Height - 45),
                DialogResult = DialogResult.Cancel,
            };
            this.Controls.Add(btnCancel);

            // AcceptButton / CancelButton
            this.AcceptButton = btnOk;
            this.CancelButton = btnCancel;

            // ValueChanged イベントでリアルタイム統計更新
            numMinDisplayCount.ValueChanged += (_, __) =>
            {
                // 最大値の最小制限を最小値+1に連動させる
                numMaxDisplayCount.Minimum = numMinDisplayCount.Value + 1;
                if (numMaxDisplayCount.Value <= numMinDisplayCount.Value)
                    numMaxDisplayCount.Value = numMinDisplayCount.Value + 1;
                UpdateFilterStats();
            };
            numMaxDisplayCount.ValueChanged += (_, __) => UpdateFilterStats();
            numMinEvaluation.ValueChanged += (_, __) => UpdateFilterStats();

            // 起動時に設定値を読み込む
            LoadSettings();
        }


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

        /// <summary>
        /// setting.json から設定値を読み出してダイアログに反映する。
        /// 設定値が存在しない場合はデフォルト値を使用し、setting.json に保存する。
        /// </summary>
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
            int folderPickerMode = 0;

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

                    if (doc.RootElement.TryGetProperty("FolderPickerMode", out var fpmProp)
                        && fpmProp.ValueKind == JsonValueKind.Number)
                    {
                        int val = fpmProp.GetInt32();
                        if (val == 0 || val == 1)
                            folderPickerMode = val;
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

            if (folderPickerMode >= 0 && folderPickerMode < cmbFolderPickerMode.Items.Count)
                cmbFolderPickerMode.SelectedIndex = folderPickerMode;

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
                existing["FolderPickerMode"] = JsonSerializer.SerializeToElement(Math.Max(0, cmbFolderPickerMode.SelectedIndex));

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
