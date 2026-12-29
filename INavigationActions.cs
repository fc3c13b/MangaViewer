using System.Threading.Tasks;

namespace MangaViewer
{
    /// <summary>
    /// ナビゲーション操作のインターフェース。
    /// KeyboardInputHandler が Form1 に直接依存しないようにするための抽象化レイヤー。
    /// </summary>
     public interface INavigationActions
     {
         void ShowSettingsDialog();
         void ShowMessage(string text, string caption, System.Windows.Forms.MessageBoxButtons buttons, System.Windows.Forms.MessageBoxIcon icon);
         // フォルダ選択ダイアログをモーダルで表示（Form1 で owner を指定）
         void ShowRootFolderDialog();
         // 直接パスを設定（内部用 / テスト用）
         void ChangeRootFolder(string rootPath);
        void NavigateBackwardTwoPages();
        void NavigateForwardTwoPages();
         void NavigateFolderUp();
         void NavigateFolderDown();
           // 一度に N フォルダ分移動（内部で画像の再読み込みは最後に1回のみ）
           Task NavigateFolderBy(int delta);
 
           // フォルダリストを指定量だけジャンプ移動（例: Alt+上下 ±50）
           Task NavigateFolders(int delta);
         Task NavigateToNextUnrated();
         void ToggleFullScreen();
          void SetDisplayCount(int count); // 2 or 8 (or other configured values)
          int DisplayCount { get; }

          // Nページ分移動（Ctrl/Alt/jump・矢印キー用）
         void NavigateForward(int pageCount);
         void NavigateBackward(int pageCount);

         int ImageCount { get; }
        int FolderListCount { get; }
        string CurrentFolder { get; }

         bool IsSlideshowRunning { get; }
         void StartSlideshow();
          void StopSlideshow();

          bool IsLeadingBlankPageEnabled { get; }
          void ToggleLeadingBlankPage();

           // CBZファイル間を切り替え（Alt+左右用）
           void NavigateCbzNext();
           void NavigateCbzPrev();

           // CBZ/ZIP ファイル選択ダイアログのトグル（キー L 用）
           void ToggleCbzListDialog();

             // 親フォルダー指定でCJを作成（キー3用、DBリストモード時）
           void CreateCjForParent(string parentFolder);

           // 既存 CJ を読み込んでオンメモリ保持（キー3用、DBリストモード時）
           void LoadCjForParent(string parentFolder);

            // 共通CJキャッシュ管理ダイアログ（キー C 用）
            void ShowCommonCacheDialog();
     }
}
