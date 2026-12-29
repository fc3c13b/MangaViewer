using System.Collections.Generic;

namespace MangaViewer
{
    /// <summary>
    /// CJ エントリのデータ構造。
    /// </summary>
    public class CjFolderEntry
    {
        public string FolderName { get; set; } = "";
        public int? CbzZipCount { get; set; } // null=省略（0の場合）
        public int? ImageCount { get; set; }  // null=省略（0の場合）
        public int Rating { get; set; } = -1;
        public long UpdatedAt { get; set; } = 0;
        public bool IsNew { get; set; } = false;              // Key3検索で新規/更新されたフォルダ
        public bool IsReadComplete { get; set; } = false;     // 全ページ表示完了済み
        public int MaxReadVolIndex { get; set; } = -1;        // 最後に読んだ巻インデックス（0から、-1=未読）
        public int MaxReadIndex { get; set; } = -1;           // 最後に読んだページインデックス（0から、-1=未読）
    }

    /// <summary>
    /// CJ のルート構造。
    /// </summary>
    public class CjRoot
    {
        public string ParentFolder { get; set; } = "";
        public Dictionary<string, CjFolderEntry> Folders { get; set; } = new();
        public string LastWriter { get; set; } = "";
        public long SavedAtUtcMs { get; set; } = 0;
        public long SharedFileTimestampUtcMs { get; set; } = 0;
        public long LocalFileTimestampUtcMs { get; set; } = 0;
    }
    /// <summary>
    /// フォルダエントリ（パス、画像数、CBZファイル数、評価値を保持）
    /// </summary>
    public struct FolderEntry
    {
        public string Path;
        public int ImageCount;
        public int CbzFileCount; // CBZ ファイルの数
        public int Rating; // -1: 評価未設定
        public bool IsNew;                                    // Key3検索で新規/更新されたフォルダ
        public bool IsReadComplete;                          // 全ページ表示完了済み
    }
}
