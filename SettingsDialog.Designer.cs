using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MangaViewer
{
    public partial class SettingsDialog : Form
    {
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
                ForeColor = Color.White,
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
                ForeColor = Color.White,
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
    }
}

