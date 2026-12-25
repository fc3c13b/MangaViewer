using System;
using System.Collections.Generic;

namespace MangaViewer
{
    public enum FolderPickerMode
    {
        IsolatedExplorer = 0,
        CustomModal = 1
    }

    /// <summary>
    /// アプリケーション設定のデータモデル。
    /// setting.json に読み書きされる値を保持する。
    /// </summary>
    public class Settings
    {
        /// <summary>最小表示枚数フィルタの有効/無効</summary>
        public bool MinDisplayCountEnabled { get; set; } = false;

        /// <summary>フォルダに表示される最低画像数（2〜100）</summary>
        public int MinDisplayCount { get; set; } = 20;

        /// <summary>フォルダに表示される最大画像数（MinDisplayCount+1 以上、デフォルト1000）</summary>
        public int MaxDisplayCount { get; set; } = 1000;

        /// <summary>最小評価値（0〜10、これ未満のフォルダを非表示にする基準に使用）</summary>
        public int MinEvaluation { get; set; } = 8;

        /// <summary>評価値フィルタを有効にする</summary>
        public bool MinEvaluationFilterEnabled { get; set; } = true;

        /// <summary>評価値フィルタの比較モード（true=等しい, false=以上）</summary>
        public bool MinEvaluationEqualFilter { get; set; } = false;

        /// <summary>
        /// CBZファイルのDL（展開）完了後に画像表示するかどうか。
        /// true  = 完全展開を待ってから表示（案A'実装以前の従来動作）
        /// false = 進捗展開(案A')で展開中でも表示を開始する
        /// </summary>
        public bool WaitForFullCbzDownload { get; set; } = false;

        /// <summary>画面表示数（1, 2, または 8 のみ許可）</summary>
        public int DisplayCount
        {
            get => _displayCount;
            set => _displayCount = (value == 1 || value == 2 || value == 8) ? value : 2;
        }
        private int _displayCount = 2;

        /// <summary>最後に選択したルートフォルダのパス</summary>
        public string LastRootFolder { get; set; } = "";

        /// <summary>最後に表示していた作品フォルダのパス</summary>
        public string LastViewedFolderPath { get; set; } = "";

        /// <summary>最後に表示していたCBZファイルのフルパス</summary>
        public string LastViewedCbzFile { get; set; } = "";

        /// <summary>最後に表示していた画像インデックス</summary>
        public int LastViewedImageIndex { get; set; } = 0;

        /// <summary>タイトルごとの最後に表示していた画像インデックス</summary>
        public Dictionary<string, int> LastViewedImageIndexByTitle { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>タイトルごとの最後に表示していたCBZファイル</summary>
        public Dictionary<string, string> LastViewedCbzFileByTitle { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>読了位置から読み始めるかどうか</summary>
        public bool StartFromLastViewedPosition { get; set; } = true;

        /// <summary>スライドショーの間隔（ミリ秒）</summary>
        public int SlideshowIntervalMs { get; set; } = 2000;

        /// <summary>ノーマル表示時の画像領域幅比率（%、リスト=100-この値）。デフォルト 72%</summary>
        public int NormalModeImageAreaPercent { get; set; } = 72;

        /// <summary>全画面表示時の画像領域幅比率（%、リスト=100-この値）。デフォルト 85%</summary>
        public int FullScreenModeImageAreaPercent { get; set; } = 85;

        /// <summary>CBZの最後まで到達した際に、同じフォルダ内の次のCBZに自動切り替えるかどうか</summary>
        public bool AutoSwitchNextCbz { get; set; } = true;

        /// <summary>表示モード: 0=フォルダー階層順, 1=評価値ランク順</summary>
        public int DisplayMode { get; set; } = 0;

        /// <summary>
        /// 起動時に表示するコンテンツの選択:
        /// 0 = リストの先頭から表示する
        /// 1 = 前回最後に表示していたコンテンツを表示する（不明時はリスト先頭）
        /// 2 = 評価値がついていないコンテンツを表示する（リスト上位優先）
        /// </summary>
        public int StartupDisplayMode { get; set; } = 0;

        /// <summary>フォルダー選択ダイアログの方式（0=分離したExplorer風, 1=自前モーダル）</summary>
        public FolderPickerMode FolderPickerMode { get; set; } = FolderPickerMode.IsolatedExplorer;

        /// <summary>
        /// デフォルト設定（ファイルがない場合に使用）
        /// </summary>
        public static Settings Default => new Settings();
    }
}
