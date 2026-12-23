using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace MangaViewer
{
    internal class CommonCacheDialog : Form
    {
        private readonly Dictionary<string, CjService.CommonCacheEntry> _data;
        private DataGridView _grid;
        private Label _labelInfo;

        public CommonCacheDialog(Dictionary<string, CjService.CommonCacheEntry> data)
        {
            _data = data;
            this.Text = "共通CJ キャッシュ一覧";
            this.Size = new Size(700, 450);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.BackColor = Color.FromArgb(30, 30, 30);
            this.ForeColor = Color.White;

            _labelInfo = new Label
            {
                Text = $"共通CJ エントリ数: {_data.Count}",
                AutoSize = true,
                ForeColor = Color.White,
                Location = new Point(12, 12),
            };

            _grid = new DataGridView
            {
                Location = new Point(12, 40),
                Size = new Size(670, 350),
                BackgroundColor = Color.FromArgb(40, 40, 40),
                ForeColor = Color.White,
                GridColor = Color.FromArgb(60, 60, 60),
                BorderStyle = BorderStyle.None,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                ReadOnly = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                EnableHeadersVisualStyles = false,
                ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = Color.FromArgb(50, 50, 50),
                    ForeColor = Color.White,
                    Font = new Font("Meiryo UI", 9F, FontStyle.Bold),
                },
                DefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = Color.FromArgb(40, 40, 40),
                    ForeColor = Color.White,
                    SelectionBackColor = Color.FromArgb(0, 100, 200),
                    SelectionForeColor = Color.White,
                },
            };
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "タイトル", FillWeight = 40 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaxReadVolIndex", HeaderText = "最大読了巻", FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "MaxReadIndex", HeaderText = "最大読了話", FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Rating", HeaderText = "評価", FillWeight = 10 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "UpdatedAt", HeaderText = "更新日時", FillWeight = 30 });

            var btnRefresh = new Button { Text = "再読み込み", Location = new Point(12, 405), Size = new Size(110, 30), FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(60, 60, 60) };
            btnRefresh.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 100);
            var btnClose = new Button { Text = "閉じる", Location = new Point(580, 405), Size = new Size(110, 30), FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(0, 120, 60) };
            btnClose.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 100);

            btnRefresh.Click += (s, e) => RefreshData();
            btnClose.Click += (s, e) => { this.DialogResult = DialogResult.OK; this.Close(); };

            this.Controls.AddRange(new Control[] { _labelInfo, _grid, btnRefresh, btnClose });
            PopulateGrid();
        }

        private void PopulateGrid()
        {
            _grid.Rows.Clear();
            var sorted = _data.OrderByDescending(kvp => kvp.Value.UpdatedAt).ToList();

            foreach (var kvp in sorted)
            {
                string title = kvp.Key;
                int maxVol = kvp.Value.MaxReadVolIndex;
                int maxIdx = kvp.Value.MaxReadIndex;
                int rating = kvp.Value.Rating;
                long updated = kvp.Value.UpdatedAt;

                string updatedStr = updated > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(updated).ToLocalTime().ToString("yyyy/MM/dd HH:mm:ss")
                    : "-";
                string ratingStr = rating >= 0 ? rating.ToString() : "-";

                _grid.Rows.Add(title,
                    maxVol >= 0 ? maxVol.ToString() : "-",
                    maxIdx >= 0 ? maxIdx.ToString() : "-",
                    ratingStr,
                    updatedStr);
            }

            _labelInfo.Text = $"共通CJ エントリ数: {_data.Count}";
        }

        private void RefreshData()
        {
            var newData = CjService.LoadCommonCache();
            if (newData != null)
            {
                _data.Clear();
                foreach (var kvp in newData)
                {
                    _data[kvp.Key] = kvp.Value;
                }
                PopulateGrid();
            }
            else
            {
                MessageBox.Show(this, "キャッシュの再読み込みに失敗しました。", "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}