using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MangaViewer
{
    internal class RarProcessDialog : Form
    {
        private readonly List<RarProcessItem> _items;
        private readonly RarProcessor _rarProcessor;
        private DataGridView _grid = null!;
        private Label _labelInfo = null!;
        private Button _btnOk = null!;
        private Button _btnCancel = null!;
        private Button _btnSelectAll = null!;
        private Button _btnDeselectAll = null!;
        private CancellationTokenSource? _cts;
        private Task? _processTask;

        public RarProcessDialog(List<RarProcessItem> items, RarProcessor rarProcessor)
        {
            _items = items;
            _rarProcessor = rarProcessor;
            InitializeComponent();
            PopulateGrid();
        }

        private void InitializeComponent()
        {
            this.Text = "RAR 分割処理";
            this.Size = new Size(900, 500);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.BackColor = Color.FromArgb(30, 30, 30);
            this.ForeColor = Color.White;

            _labelInfo = new Label
            {
                Text = "処理する RAR ファイルを選択してください（フォルダ2つ以上含むもののみ表示）",
                AutoSize = true,
                ForeColor = Color.White,
                Location = new Point(12, 12)
            };

            _grid = new DataGridView
            {
                Location = new Point(12, 40),
                Size = new Size(860, 350),
                BackgroundColor = Color.FromArgb(40, 40, 40),
                ForeColor = Color.White,
                GridColor = Color.FromArgb(60, 60, 60),
                BorderStyle = BorderStyle.None,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                ReadOnly = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                EnableHeadersVisualStyles = false,
                VirtualMode = true,
                ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = Color.FromArgb(50, 50, 50),
                    ForeColor = Color.White,
                    Font = new Font("Meiryo UI", 9F, FontStyle.Bold)
                },
                DefaultCellStyle = new DataGridViewCellStyle
                {
                    BackColor = Color.FromArgb(40, 40, 40),
                    ForeColor = Color.White,
                    SelectionBackColor = Color.FromArgb(0, 100, 200),
                    SelectionForeColor = Color.White
                }
            };

            _grid.Columns.Add(new DataGridViewCheckBoxColumn
            {
                Name = "Selected",
                HeaderText = "✓",
                Width = 40,
                FillWeight = 5
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "FileName",
                HeaderText = "ファイル名",
                FillWeight = 40,
                ReadOnly = true
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "VolumeRange",
                HeaderText = "巻数範囲",
                Width = 80,
                FillWeight = 10,
                ReadOnly = true
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "FolderCount",
                HeaderText = "フォルダ数",
                Width = 80,
                FillWeight = 10,
                ReadOnly = true
            });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Status",
                HeaderText = "状態",
                FillWeight = 35,
                ReadOnly = true
            });

            _grid.CellContentClick += (s, e) =>
            {
                if (e.ColumnIndex == 0 && e.RowIndex >= 0)
                {
                    _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                    _items[e.RowIndex].Selected = (bool)_grid.Rows[e.RowIndex].Cells[0].Value;
                }
            };

            _grid.CellValueNeeded += (s, e) =>
            {
                if (e.RowIndex < 0 || e.RowIndex >= _items.Count) return;
                var item = _items[e.RowIndex];
                switch (e.ColumnIndex)
                {
                    case 0: e.Value = item.Selected; break;
                    case 1: e.Value = item.FileName; break;
                    case 2: 
                        e.Value = item.StartVolume.HasValue && item.EndVolume.HasValue
                            ? (item.StartVolume == item.EndVolume ? $"第{item.StartVolume}巻" : $"第{item.StartVolume}-{item.EndVolume}巻")
                            : "不明"; 
                        break;
                    case 3: e.Value = item.FolderCount; break;
                    case 4: e.Value = item.Status; break;
                }
            };

            var panelButtons = new Panel
            {
                Location = new Point(12, 400),
                Size = new Size(860, 50),
                BackColor = Color.Transparent
            };

            _btnSelectAll = CreateButton("全選択", new Point(10, 10), (s, e) => SetAllSelection(true));
            _btnDeselectAll = CreateButton("全解除", new Point(110, 10), (s, e) => SetAllSelection(false));
            _btnOk = CreateButton("OK (実行)", new Point(620, 10), BtnOk_Click);
            _btnCancel = CreateButton("キャンセル", new Point(750, 10), (s, e) => 
            {
                if (_processTask != null && !_processTask.IsCompleted)
                {
                    _cts?.Cancel();
                    _btnCancel.Text = "キャンセル中...";
                    _btnCancel.Enabled = false;
                }
                else
                {
                    this.DialogResult = DialogResult.Cancel;
                    this.Close();
                }
            });

            _btnOk.BackColor = Color.FromArgb(0, 120, 60);
            _btnCancel.BackColor = Color.FromArgb(180, 60, 60);

            panelButtons.Controls.AddRange(new Control[] { _btnSelectAll, _btnDeselectAll, _btnOk, _btnCancel });
            this.Controls.AddRange(new Control[] { _labelInfo, _grid, panelButtons });
        }

        private Button CreateButton(string text, Point location, EventHandler click)
        {
            var btn = new Button
            {
                Text = text,
                Location = location,
                Size = new Size(110, 35),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White,
                Font = new Font("Meiryo UI", 9F),
                BackColor = Color.FromArgb(60, 60, 60)
            };
            btn.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 100);
            btn.Click += click;
            return btn;
        }

        private void PopulateGrid()
        {
            _grid.RowCount = _items.Count;
        }

        private void SetAllSelection(bool select)
        {
            foreach (var item in _items)
                item.Selected = select;
            _grid.Invalidate();
        }

        private async void BtnOk_Click(object? sender, EventArgs e)
        {
            if (!_items.Any(i => i.Selected))
            {
                MessageBox.Show(this, "処理するファイルが選択されていません。", "確認", 
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _btnOk.Enabled = false;
            _btnSelectAll.Enabled = false;
            _btnDeselectAll.Enabled = false;
            _btnCancel.Text = "中断";
            _grid.Enabled = false;

            _cts = new CancellationTokenSource();
            var progress = new Progress<(int current, int total, string fileName, string status)>(p =>
            {
                if (p.current > 0 && p.current <= _items.Count)
                {
                    var item = _items[p.current - 1];
                    item.Status = p.status;
                    _grid.Invalidate();
                }
                _labelInfo.Text = $"[{p.current}/{p.total}] {p.fileName} - {p.status}";
            });

            try
            {
                _processTask = _rarProcessor.ProcessSelectedAsync(_items, progress, _cts.Token);
                await _processTask;
                
                _grid.Invalidate();
                
                if (!_cts.Token.IsCancellationRequested)
                {
                    _labelInfo.Text = "すべて完了しました。";
                    
                    // 処理完了したアイテムのRARファイルを削除するか確認
                    var successItems = _items.Where(i => i.Status == "完了").ToList();
                    if (successItems.Any())
                    {
                        var result = MessageBox.Show(
                            $"処理が完了しました。\n\n元のRARファイル（{successItems.Count}個）を削除しますか？",
                            "RARファイルの削除",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Question);
                        
                        if (result == DialogResult.Yes)
                        {
                            foreach (var item in successItems)
                            {
                                try
                                {
                                    if (File.Exists(item.RarPath))
                                    {
                                        File.Delete(item.RarPath);
                                        LogWriter.WriteStartupLog($"[RarProcessDialog] RAR削除完了: {item.RarPath}");
                                    }
                                }
                                catch (Exception ex)
                                {
                                    LogWriter.WriteErrorLog($"[RarProcessDialog] RAR削除失敗: {item.RarPath} - {ex.Message}");
                                }
                            }
                        }
                    }
                    
                    _btnCancel.Text = "閉じる";
                    _btnCancel.Click -= (s, ev) => { };
                    _btnCancel.Click += (s, ev) => { this.DialogResult = DialogResult.OK; this.Close(); };
                }
            }
            catch (OperationCanceledException)
            {
                _labelInfo.Text = "ユーザーにより中断されました。";
                _btnCancel.Text = "閉じる";
                _btnCancel.Click -= (s, ev) => { };
                _btnCancel.Click += (s, ev) => { this.DialogResult = DialogResult.Cancel; this.Close(); };
            }
            catch (Exception ex)
            {
                _labelInfo.Text = $"エラー: {ex.Message}";
                LogWriter.WriteErrorLog($"[RarProcessDialog] Process error: {ex}");
                _btnCancel.Text = "閉じる";
                _btnCancel.Click -= (s, ev) => { };
                _btnCancel.Click += (s, ev) => { this.DialogResult = DialogResult.Cancel; this.Close(); };
            }
            finally
            {
                _cts?.Dispose();
                _cts = null;
            }
        }
    }
}
