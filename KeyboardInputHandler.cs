using System;
using System.IO;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace MangaViewer
{
    /// <summary>
    /// キーボ�Eド�E力�E処琁E��拁E��する静皁E��ラス、E
    /// INavigationActions インターフェース経由でナビゲーション操作を実行し、E
    /// Form1 の冁E��実裁E��依存しなぁE��ぁE��刁E��されてぁE��す、E
    /// </summary>
    public class KeyboardInputHandler
    {
        private readonly SettingsManager _settingsManager;

        public KeyboardInputHandler(SettingsManager settingsManager)
        {
            _settingsManager = settingsManager;
        }

        // 公開されたエントリーポインチE Form1/ListBox から呼び出す用
        public void HandleKeyDown(KeyEventArgs e, INavigationActions nav)
        {
            if (nav is Form form)
            {
                HandleKeyDownInternal(e, nav, form);
            }
            else
            {
                // Form が不�Eな場合�E基本処琁E�Eみ
                HandleBasicKeys(e, nav, listBoxFocused: false);
            }
        }

        private void HandleKeyDownInternal(KeyEventArgs e, INavigationActions nav, Form form)
        {
            // ListBox がフォーカスを持ってぁE��かを確誁E
            bool listBoxFocused = IsListBoxFoldersFocused(form);
            HandleBasicKeys(e, nav, listBoxFocused);
        }

        // 基本キー処琁E��矢印キー、Esc、主要ショートカチE���E�E
        private void HandleBasicKeys(KeyEventArgs e, INavigationActions nav, bool listBoxFocused)
        {
            Keys key = e.KeyCode;
            bool ctrl = (e.Control && !e.Alt);
            bool alt = e.Alt && !e.Control;

            LogWriter.WriteStartupLog($"[KEY] source=KeyboardInputHandler key={key} ctrl={ctrl} alt={alt} listBoxFocused={listBoxFocused}");

            // Ctrl / Alt + 数字�EチE��キー・�E�E∁Eで評価値を設宁E
            if ((ctrl || alt) && IsRatingKey(e))
            {
                // CTRL: 評価のみ�E�リスト位置維持E��E
                // ALT: 評価後、次の未評価タイトルへ移勁E
                HandleRatingInput(e, nav, autoAdvance: alt);
                return;
            }

            // Alt + 左右: CBZファイル間�Eり替ぁE/ 上丁E フォルダジャンチE
            if (alt)
            {
                switch (key)
                {
                    case Keys.Left:
                        LogWriter.WriteStartupLog("[KEY] action=NavigateCbzNext via Alt+Left");
                        e.Handled = true;
                        nav.NavigateCbzNext();
                        return;
                    case Keys.Right:
                        LogWriter.WriteStartupLog("[KEY] action=NavigateCbzPrev via Alt+Right");
                        e.Handled = true;
                        nav.NavigateCbzPrev();
                        return;
                    case Keys.Up:
                        e.Handled = true;
                        nav.NavigateFolders(-10);
                        return;
                    case Keys.Down:
                        e.Handled = true;
                        nav.NavigateFolders(10);
                        return;
                }
            }

            // Ctrl + 左右: DisplayCountÁE ペ�Eジ移勁E
            if (ctrl)
            {
                switch (key)
                {
                    case Keys.Left:
                        e.Handled = true;
                        nav.NavigateForward(nav.DisplayCount * 4);
                        return;
                    case Keys.Right:
                        e.Handled = true;
                        nav.NavigateBackward(nav.DisplayCount * 4);
                        return;
                }

                // Ctrl + 上丁E フォルダ移動（±1�E�E
                switch (key)
                {
                    case Keys.Up:
                        e.Handled = true;
                        nav.NavigateFolderUp();
                        return;
                    case Keys.Down:
                        e.Handled = true;
                        nav.NavigateFolderDown();
                        return;
                }
            }

            // Esc: フルスクリーン刁E��
            if (key == Keys.Escape)
            {
                e.Handled = true;
                nav.ToggleFullScreen();
                return;
            }

         // 数字キー�E�Etrlなし！E
             // - 1 : ルートフォルダ選択ダイアログ
             // - 2,8 : 表示枚数 (DisplayCount) を設宁E
             // - 9 : フルスクリーン ⇁Eノ�Eマル刁E��
             // - 3、E : なし（何もしなぁE��\n              // - 7 : 現在マンガのタイトル・巻数を表示�E�ダイアログ�E�E
             // - 0   : 設定ダイアログを表示
             if (!ctrl && !alt)
             {
                 switch (key)
                 {
                     case Keys.D1:
                         e.SuppressKeyPress = true;
                         nav.SetDisplayCount(1);
                         return;

                    case Keys.D2:
                        e.SuppressKeyPress = true;
                        nav.SetDisplayCount(2);
                        return;

                    case Keys.D8:
                        e.SuppressKeyPress = true;
                        nav.SetDisplayCount(8);
                        return;

                    case Keys.D9:
                        e.SuppressKeyPress = true;
                        nav.ToggleFullScreen();
                        return;

                    // 3 : モード別動佁E
                    // - 通常モーチE ルートフォルダ変更
                    // - DBモーチE FolderBrowserDialog ↁECreateCjForParent ↁEフィルタ再構篁E
                    case Keys.D3:
                        e.SuppressKeyPress = true;
                        HandleD3Key(nav);
                        return;

                    // 4,5,6 は何もしなぁE
                    case Keys.D4:
                    case Keys.D5:
                    case Keys.D6:
                        return;

                    // 7 : 現在マンガのタイトル・巻数を表示�E�ダイアログ�E�E
                    case Keys.D7:
                        if (!listBoxFocused)
                        {
                            ShowMangaInfoDialog(nav);
                        }
                        return;

                    case Keys.D0:
                        e.SuppressKeyPress = true;
                        nav.ShowSettingsDialog();
                        return;
                }
            }

            // A キー: 2ペ�Eジ表示時に先頭を空白のダミ�Eペ�Eジにする調整トグル�E�Edjust�E�E
            if (!ctrl && !alt && key == Keys.A && !listBoxFocused)
            {
                e.Handled = true;
                nav.ToggleLeadingBlankPage();
                return;
            }

            // S キー: スライドショーの開姁E停止�E�EistBoxフォーカス時�E無効化！E
            if (!ctrl && !alt && key == Keys.S && !listBoxFocused)
            {
                e.Handled = true;
                ToggleSlideshow(nav);
                return;
            }

            // R キー: RAR分割処理ダイアログ表示
            if (!ctrl && !alt && key == Keys.R && !listBoxFocused)
            {
                e.Handled = true;
                if (nav is Form1 form1)
                {
                    form1.ShowRarProcessDialog();
                }
                return;
            }

            // C キー: 共通CJキャッシュ管理ダイアログ表示
            if (!ctrl && !alt && key == Keys.C && !listBoxFocused)
            {
                e.Handled = true;
                nav.ShowCommonCacheDialog();
                return;
            }

            // 左右矢印キー: DisplayCount刁E��動（常にペ�Eジ送り�E�E
            if (!ctrl && !alt)
            {
                switch (key)
                {
                    case Keys.Left:
                        e.Handled = true;
                        nav.NavigateForward(nav.DisplayCount);
                        return;
                    case Keys.Right:
                        e.Handled = true;
                        nav.NavigateBackward(nav.DisplayCount);
                        return;
                }
            }
        }

        private bool IsListBoxFoldersFocused(Form form)
        {
            // Form1 のコントロール冁E��めElistBoxFolders を探ぁE
            foreach (var c in form.Controls)
            {
                if (c is Panel panel)
                {
                    foreach (var pc in panel.Controls)
                    {
                        if (pc is ListBox lb && lb.Focused)
                            return true;
                    }
                }
            }
            return false;
        }

        // D3 キー�E�DBList モード固定（フォルダ選抁EↁECJ Load/Create�E�E
        private void HandleD3Key(INavigationActions nav)
        {
            var owner = nav as IWin32Window;
            var pickerResult = IsolatedFolderPicker.ShowDialog(owner, _settingsManager);
            if (pickerResult.Status == IsolatedFolderPickerStatus.Selected)
            {
                string selectedPath = pickerResult.SelectedPath;
                LogWriter.WriteStartupLog($"[KEY3] path selected={selectedPath}");
                LogWriter.WriteStartupLog("[KEY3] flow=load-or-create");

                // キー3は常に LoadCjForParent を通し、
                // LoadCjForParentInternal(autoCreate:true) に既存読込/新規作成を委譲する。
                nav.LoadCjForParent(selectedPath);
                return;
            }

            if (pickerResult.Status == IsolatedFolderPickerStatus.Failed)
            {
                LogWriter.WriteErrorLog(
                    $"[KEY3] isolated folder picker failed: exitCode={pickerResult.ExitCode} error={pickerResult.ErrorOutput}");

                nav.ShowMessage("フォルダー選択ダイアログが異常終了しました。外部シェル拡張の影響が疑われます。",
                    "フォルダー選択エラー",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        // 後方互換用�E�外部から呼ばれてぁE��可能性のため残す�E�E
        private void HandleRootFolderChange(INavigationActions nav)
        {
            var owner = nav as IWin32Window;
            var pickerResult = IsolatedFolderPicker.ShowDialog(owner, _settingsManager);
            if (pickerResult.Status == IsolatedFolderPickerStatus.Selected)
            {
                string rootPath = pickerResult.SelectedPath;
                nav.ChangeRootFolder(rootPath);
                return;
            }

            if (pickerResult.Status == IsolatedFolderPickerStatus.Failed)
            {
                LogWriter.WriteErrorLog(
                    $"[RootFolderChange] isolated folder picker failed: exitCode={pickerResult.ExitCode} error={pickerResult.ErrorOutput}");

                nav.ShowMessage("フォルダー選択ダイアログが異常終了しました。外部シェル拡張の影響が疑われます。",
                    "フォルダー選択エラー",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private async void HandleRatingInput(KeyEventArgs e, INavigationActions nav, bool autoAdvance)
        {
            // Ctrl/Alt + (数字キー / チE��キー / �E�E/ ∁E で評価値保存、E
            int rating = e.KeyCode switch
            {
                // チE��キー
                Keys.NumPad0 => 0,
                Keys.NumPad1 => 1,
                Keys.NumPad2 => 2,
                Keys.NumPad3 => 3,
                Keys.NumPad4 => 4,
                Keys.NumPad5 => 5,
                Keys.NumPad6 => 6,
                Keys.NumPad7 => 7,
                Keys.NumPad8 => 8,
                Keys.NumPad9 => 9,
                // 上部数字キー
                Keys.D0 => 0,
                Keys.D1 => 1,
                Keys.D2 => 2,
                Keys.D3 => 3,
                Keys.D4 => 4,
                Keys.D5 => 5,
                Keys.D6 => 6,
                Keys.D7 => 7,
                Keys.D8 => 8,
                Keys.D9 => 9,
                // �E�E/ ∁E�E�テンキーおよびメインキーボ�Eド！E
                Keys.Add      => 10,
                Keys.Oemplus  => 10,     // = / + キー (メインキーボ�EチE
                Keys.Subtract  => -1,
                Keys.OemMinus  => -1,    // メインキーボ�Eド�Eー
                _               => int.MinValue
            };

            if (rating != int.MinValue)
            {
                e.Handled = true;
                RatingService.SaveRating(nav.CurrentFolder, rating);
                  // 10 も評価値として扱う場合は 0〜10 の範囲を含める
                  if ((rating >= 0 && rating <= 10) || rating == -1)
                 {
                     await nav.NavigateToNextUnrated();
                 }
            }
        }

        private bool IsRatingKey(KeyEventArgs e)
        {
            Keys k = e.KeyCode;
            if (k >= Keys.D0 && k <= Keys.D9) return true;
            if ((int)k >= (int)Keys.NumPad0 && (int)k <= (int)Keys.NumPad9) return true;
            switch (k)
            {
                case Keys.Add:
                case Keys.Subtract:
                case Keys.Oemplus:
                case Keys.OemMinus:
                    return true;
                default:
                    return false;
            }
        }

        private void ToggleSlideshow(INavigationActions nav)
        {
            if (nav.IsSlideshowRunning)
            {
                nav.StopSlideshow();
            }
            else
            {
                nav.StartSlideshow();
            }
        }

        // キー7�E�現在のマンガのタイトルと巻数を表示
        private void ShowMangaInfoDialog(INavigationActions nav)
        {
            string folderPath = nav.CurrentFolder;
            if (string.IsNullOrEmpty(folderPath))
            {
                 nav.ShowMessage("フォルダがありません、表示", "現在表示中のマンガ", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // フォルダ名を取得（フルパスから最後�E要素�E�E
            string folderName = Path.GetFileName(folderPath);
            if (string.IsNullOrEmpty(folderName))
            {
                 nav.ShowMessage("フォルダ名取得に失敗しました、表示", "現在表示中のマンガ", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // [作老E��] を削除してタイトルを抽出
            string title = folderName;
            int bracketEnd = folderName.IndexOf(']');
            if (folderName.StartsWith('[') && bracketEnd >= 0)
            {
                title = folderName.Substring(bracketEnd + 1).Trim();
            }

            // 巻数を検�E
            string volume = "";
            int? detectedVolume = null;

            // 第一優允E 「xx巻」「Vol.xx」「Volxx」パターンを検索
            var explicitMatch = System.Text.RegularExpressions.Regex.Match(title, @"(\d+)巻|Vol\.?\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (explicitMatch.Success)
            {
                detectedVolume = int.Parse(explicitMatch.Groups[1].Value ?? explicitMatch.Groups[2].Value);
            }

            // 第二優允E タイトル末尾から数字を検索�E�フォルダ名末尾の巻番号�E�E
            if (!detectedVolume.HasValue)
            {
                var endMatch = System.Text.RegularExpressions.Regex.Match(title, @"(\d+)(?:\s*[A-Za-z]*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (endMatch.Success && endMatch.Groups[1].Value.Length > 0)
                {
                    detectedVolume = int.Parse(endMatch.Groups[1].Value);
                }
            }

            // フォルダ冁E�E最大巻数を検�E
            int maxVolume = GetMaxVolumeInFolder(folderPath);
            string totalInfo = maxVolume > 0 ? $" / 全{maxVolume}巻" : "";

            // メチE��ージに全巻惁E��を追加
            if (detectedVolume.HasValue)
            {
                 volume = $"第{detectedVolume.Value}巻{totalInfo}";
            }

            string message = $"タイトル: {title}{volume}";
            nav.ShowMessage(message, "現在表示中のマンガ", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // フォルダ冁E�E最大巻数を検�E
        private int GetMaxVolumeInFolder(string folderPath)
        {
            try
            {
                string? parentDir = Path.GetDirectoryName(folderPath);
                if (string.IsNullOrEmpty(parentDir) || !Directory.Exists(parentDir))
                    return 0;

                int maxVol = 0;
                var volumeRegex = new System.Text.RegularExpressions.Regex(@"(\d+)巻|Vol\.?\s*(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

                foreach (var subDir in Directory.EnumerateDirectories(parentDir))
                {
                    string name = Path.GetFileName(subDir);
                    var match = volumeRegex.Match(name);
                    if (match.Success)
                    {
                        int vol = 0;
                        if (!string.IsNullOrEmpty(match.Groups[1].Value))
                            vol = int.Parse(match.Groups[1].Value);
                        else if (!string.IsNullOrEmpty(match.Groups[2].Value))
                            vol = int.Parse(match.Groups[2].Value);

                        if (vol > maxVol)
                            maxVol = vol;
                    }
                }

                return maxVol;
            }
            catch { return 0; }
        }
    }
}
