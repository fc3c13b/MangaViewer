using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MangaViewer
{
    /// <summary>
    /// UI と CbzManager との橋渡しクラス。
    /// フォルダ選択ダイアログで表示するファイルリストの色分けや選択時の処理を担当します。
    /// </summary>
    internal static class CbzSelectionBridge
    {
        /// <summary>
        /// 指定フォルダ内の CBZ/ZIP/RAR ファイルをリストに表示し、キャッシュ状態に応じて色分けします。
        /// </summary>
        internal static void PopulateSelectionList(Form1 form, CbzManager? manager, ListBox listBox)
        {
            if (form == null) throw new ArgumentNullException(nameof(form));
            if (listBox == null) throw new ArgumentNullException(nameof(listBox));

            if (manager == null)
                return;

            // 既存の項目をクリア
            listBox.Items.Clear();
            listBox.Items.AddRange(manager.CbxFiles.ToArray());
            if (manager.CbxFiles.Count > 0)
                listBox.SelectedIndex = Math.Clamp(manager.ActiveCbxIndex, 0, manager.CbxFiles.Count - 1);

            // カラリング：内部キャッシュにあるものは青、無いものは黄
            // 既に OwnerDrawFixed かどうにせよ、必ずハンドラを設定する
            listBox.DrawMode = DrawMode.OwnerDrawFixed;
            // 既存のハンドラを除去して重複登録を防止
            listBox.DrawItem -= CbzSelectionBridge.DrawItemHandler;
            listBox.DrawItem += CbzSelectionBridge.DrawItemHandler;
        }

        /// <summary>
        /// リストで選択されたファイルを読み込み、ダイアログを閉じます。
        /// </summary>
        internal static void LoadSelectedCbz(Form1 form, string? selectedFile, Action beforeLoad)
        {
            if (form == null) throw new ArgumentNullException(nameof(form));
            if (string.IsNullOrWhiteSpace(selectedFile)) return;

            var mgr = form._cbzManager;
            if (mgr == null) return;

            if (mgr.ActiveCbxIndex >= 0 && mgr.ActiveCbxIndex < mgr.CbxFiles.Count
                && string.Equals(mgr.CbxFiles[mgr.ActiveCbxIndex], selectedFile, StringComparison.OrdinalIgnoreCase))
            {
                if (form.IsCbzListVisible)
                    form.HideCbzSelectDialog();
                return;
            }

            beforeLoad?.Invoke();
            mgr.LoadCbx(selectedFile);
            CbzUiBridge.RefreshFromManager(form, mgr, resetIndex: true);
            form.DisplayImages(0);
            form.RememberCurrentPlaybackPosition();
            form.ScheduleWindowTitleUpdate();
            form.HideCbzSelectDialog();
        }

        /// <summary>
        /// ListBox の描画イベントハンドラ。キャッシュ状態に応じてテキスト色を切り替えます。
        /// </summary>
        internal static void DrawItemHandler(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var listBox = (ListBox)sender;
            var fullPath = listBox.Items[e.Index].ToString();
            if (string.IsNullOrWhiteSpace(fullPath)) return;

            var form = (Form1)listBox.FindForm();
            if (form == null || form._cbzManager == null) return;

            Color textColor = Color.Blue;
            try
            {
                var cacheDir = form._cbzManager.GetPreferredCacheDirectory(fullPath);
                if (!CbzCacheHelper.IsCacheReady(cacheDir))
                    textColor = Color.Yellow;
            }
            catch
            {
                textColor = Color.Yellow;
            }

            // 背景は通常のハイライト処理
            if ((e.State & DrawItemState.Selected) == DrawItemState.Selected)
                e.Graphics.FillRectangle(SystemBrushes.Highlight, e.Bounds);
            else
                e.Graphics.FillRectangle(SystemBrushes.Window, e.Bounds);

            // ファイル名のみを表示し、キャッシュがあるなら©を付加
            var fileName = Path.GetFileName(fullPath);
            // キャッシュの有無に関わらずファイル名をそのまま表示する
            var displayText = fileName;
            TextRenderer.DrawText(e.Graphics, displayText, listBox.Font, e.Bounds, textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }
    }
}