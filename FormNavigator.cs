using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
// duplicates removed

namespace MangaViewer
{
    /// <summary>
    /// Form1 から分離した「ナビゲーション＋表示＋設定変更」のビジネスロジック。
    /// UI直結は最小限（Form1 の public メンバ経由）に留める。
    /// </summary>
    public class FormNavigator
    {
        private readonly SettingsManager _settingsManager;
        private readonly NavigationHandler _navigationHandler;

        public FormNavigator(SettingsManager settingsManager, NavigationHandler navigationHandler)
        {
            _settingsManager = settingsManager;
            _navigationHandler = navigationHandler;
        }

        // ===== DBList 再構築 =====

        public void BuildRankFiltered(Form1 form)
        {
            if (!form.IsRankDisplayMode || form._activeCjData == null) return;

            var filteredFolders = DbListBuilder.BuildFromActiveCj(
                form._activeCjData,
                form._activeDbFile,
                form._settings);

            form._folderList.Clear();
            form.listBoxFolders.DataSource = null;
            form.listBoxFolders.Items.Clear();

            PlaybackHistoryService.EnsureLoaded(form._settings);

            foreach (var folderPath in filteredFolders)
            {
                if (string.IsNullOrEmpty(folderPath)) continue;
                form._folderList.Add(folderPath);

                if (form._activeCjData.Folders.TryGetValue(folderPath, out var entry))
                {
                    string folderName = Path.GetFileName(folderPath);
                    int cbz = entry.CbzZipCount ?? 0;
                    int displayCount = cbz > 0 ? cbz : (entry.ImageCount ?? 0);
                    string ratingStr = entry.Rating >= 0 ? $"{entry.Rating}" : "-";

                    var pb = PlaybackHistoryService.GetWithVolClamp(folderPath, cbz > 0 ? cbz : (entry.ImageCount ?? 0));
                    string readStr;
                    if (pb != null && pb.MaxReadVolIndex >= 0)
                        readStr = $"{pb.MaxReadVolIndex + 1}巻";
                    else if (pb != null && pb.MaxReachedIndex > 0)
                        readStr = $"{pb.MaxReachedIndex + 1}P";
                    else
                        readStr = "-";

                    form.listBoxFolders.Items.Add($"{ratingStr}-{displayCount}-{readStr} {folderName}");
                }
            }

            form.ScheduleWindowTitleUpdate();

            if (form._folderList.Count > 0)
            {
                int idx = form._folderList.IndexOf(form._currentFolder);
                form._currentFolderIndex = idx >= 0 ? idx : 0;
                form.listBoxFolders.SelectedIndex = form._currentFolderIndex;
            }
        }

        // ===== RootFolder / ChangeRootFolder =====

        public void ChangeRootFolder(Form1 form, string rootPath)
        {
            if (form.InvokeRequired)
            {
                form.BeginInvoke(new Action<string>(root => ChangeRootFolder(form, root)), rootPath);
                return;
            }

            form._settings.LastRootFolder = rootPath;
            _settingsManager.Save(form._settings);
            form.LoadCjForParent(rootPath);
            form._displayManager.UpdateSettings(form._settings);
            form.ScheduleWindowTitleUpdate();

            if (form._folderList.Count > 0 && form._currentFolderIndex >= 0)
            {
                form.LoadAndSortImages(form._folderList[form._currentFolderIndex]);
                DisplayImagesCore(form, form._currentIndex);
                form.listBoxFolders.SelectedIndex = form._currentFolderIndex;
            }
            else if (form._folderList.Count == 0)
            {
                form._folderList.Clear();
                form._currentFolderIndex = -1;

                if (!string.IsNullOrEmpty(rootPath) && Directory.Exists(rootPath))
                {
                    form.LoadAndSortImages(rootPath);
                    DisplayImagesCore(form, form._currentIndex);
                }
                else
                {
                    form._imagePaths.Clear();
                    form._currentFolder = "";
                    form._currentIndex = 0;
                    DisplayImagesCore(form, 0);
                }

                form.UpdateInfoLabelBase("表示可能なフォルダがありません。", "navigator:no-folders");
            }
        }

        // ===== SettingsDialog / filter change handling =====

        public void ApplySettingsChanges(Form1 form)
        {
            int prevDisplayCount = form._settings.DisplayCount;
            int prevMinEvaluation = form._settings.MinEvaluation;
            int prevMinDisplayCount = form._settings.MinDisplayCount;
            int prevMaxDisplayCount = form._settings.MaxDisplayCount;

            using (var dialog = new SettingsDialog())
            {
                if (dialog.ShowDialog(form) == DialogResult.OK)
                {
                    (form._settings, _) = _settingsManager.LoadWithValidation();
                    form._displayManager.UpdateSettings(form._settings);

                    bool displayCountChanged = form._settings.DisplayCount != prevDisplayCount;

                    // DBList mode filters changed?
                    bool dbFilterChanged =
                        form._settings.MinEvaluation != prevMinEvaluation ||
                        form._settings.MinDisplayCount != prevMinDisplayCount ||
                        form._settings.MaxDisplayCount != prevMaxDisplayCount;

                    if (form.IsRankDisplayMode && dbFilterChanged)
                    {
                        BuildRankFiltered(form);

                        int newIdx = -1;
                        for (int i = 0; i < form._folderList.Count; i++)
                        {
                            if (form._folderList[i] == form._currentFolder) { newIdx = i; break; }
                        }

                        if (newIdx >= 0)
                        {
                            form._currentFolderIndex = newIdx;
                            form.listBoxFolders.SelectedIndex = newIdx;
                        }
                        else if (form._folderList.Count > 0)
                        {
                            form._currentFolderIndex = 0;
                            form.LoadAndSortImages(form._folderList[0]);
                            DisplayImagesCore(form, form._currentIndex);
                            form.listBoxFolders.SelectedIndex = 0;
                        }
                    }

                    if (displayCountChanged)
                    {
                        form._displayManager.InitializePictureBoxes();
                        form.UpdateLayout();
                        form._currentIndex = 0;
                        DisplayImagesCore(form, 0);
                    }
                }
            }
        }

        public void ShowSettingsDialog(Form1 form)
        {
            ApplySettingsChanges(form);
            form.UpdateInfoLabelBase($"[設定] 反映済み: {Path.GetFileName(form._currentFolder)}", "settings:applied");
        }

        // ===== Display / InfoText helpers =====

        public void DisplayImages(Form1 form, int startIndex)
        {
            form._displayManager.ImagePaths = form._imagePaths;
            form._displayManager.DisplayImages(startIndex);
            PlaybackStateService.OnPageDisplayed(form, startIndex);

            string infoText = BuildInfoText(form, startIndex);
            if (!string.IsNullOrEmpty(infoText))
                form.UpdateInfoLabelBase(infoText);
            else
                form.UpdateInfoLabelBase($"[{GetFolderDisplay(form)}] 表示可能な画像がありません。");

            // CBZ preload when near end
            if (form._cbzManager != null && form._imagePaths.Count > 0)
            {
                int remainingPages = form._imagePaths.Count - startIndex;
                if (remainingPages <= 16)
                {
                    System.Threading.Tasks.Task.Run(() => form._cbzManager.PreloadNextCbx());
                }
            }

            form.RememberCurrentPlaybackPosition();
        }

        public string BuildInfoText(Form1 form, int startIndex)
        {
            string folderDisplay = GetFolderDisplay(form);
            string infoText = form._displayManager.GetInfoText(
                form._currentFolder,
                form._currentFolderIndex,
                form._folderService?.entries);

            if (!string.IsNullOrEmpty(infoText))
                return $"[{folderDisplay}] {infoText.TrimStart()}";
            return "";
        }

        private string GetFolderDisplay(Form1 form)
        {
            string folderName = Path.GetFileName(form._currentFolder);
            string cbzInfo = "";

            if (form._cbzManager != null && form._cbzManager.CbxFiles.Count > 0)
            {
                int idx = Math.Clamp(form._cbzManager.ActiveCbxIndex, 0, form._cbzManager.CbxFiles.Count - 1);
                string cbzFileName = Path.GetFileNameWithoutExtension(form._cbzManager.CbxFiles[idx]);
                int volNum = FolderService.ExtractNumberFromFileName(cbzFileName);
                if (volNum > 0)
                    cbzInfo = $" [{cbzFileName}]";
            }

            return $"{folderName}{cbzInfo}";
        }

        // ===== Navigation helpers (Ctrl/Alt arrows, etc.) =====

        public async void NavigateForward(Form1 form, int pageCount)
        {
            if (pageCount <= 0) return;

            int maxIndex = _navigationHandler.ComputeMaxPageIndex(
                form._imagePaths.Count, form._displayManager.DisplayCount);

            bool atEnd = form._imagePaths.Count == 0 || form._currentIndex >= maxIndex;

            // 巻末での前進は次巻への切替となり、CBZ展開I/Oが発生し得る。
            // UIスレッドを塞がないよう、境界遷移だけ非同期コマンドに委譲する。
            if (atEnd && form._cbzManager != null)
            {
                await CrossVolumeAsync(form, forward: true);
                return;
            }

            if (atEnd)
                return;

            form._currentIndex = _navigationHandler.ComputeForwardIndex(
                form._currentIndex, pageCount, form._imagePaths.Count, form._displayManager.DisplayCount);

            DisplayImages(form, form._currentIndex);
        }

        public async void NavigateBackward(Form1 form, int pageCount)
        {
            if (pageCount <= 0) return;

            bool atStart = form._imagePaths.Count == 0 || form._currentIndex <= 0;

            // 巻頭での後退は前巻への切替となり、CBZ展開I/Oが発生し得る。
            // 境界遷移のみ非同期化し、UIスレッドの停止を防ぐ。
            if (atStart && form._cbzManager != null)
            {
                await CrossVolumeAsync(form, forward: false);
                return;
            }

            if (atStart)
                return;

            form._currentIndex = _navigationHandler.ComputeBackwardIndex(
                form._currentIndex, pageCount, form._imagePaths.Count, form._displayManager.DisplayCount);

            DisplayImages(form, form._currentIndex);
        }

        /// <summary>
        /// 巻境界（次巻/前巻）への遷移を非同期で実行する。
        /// - 重いCBZ展開はワーカースレッドで実行し、UIを塞がない。
        /// - 直列化ゲートで同時遷移を防ぎ、ActiveCbxIndex の競合を回避する。
        /// - 世代トークンで最新要求のみUI反映し、古い結果は破棄する。
        /// - 失敗・隣接巻なしの場合は現在の端で表示を維持する。
        /// </summary>
        private async Task CrossVolumeAsync(Form1 form, bool forward)
        {
            var mgr = form._cbzManager;
            if (mgr == null) return;

            // Remember current playback before potentially heavy I/O.
            form.RememberCurrentPlaybackPosition();

            await form.VolumeTransitionGate.WaitAsync().ConfigureAwait(true);
            try
            {
                int beforeIndex = mgr.ActiveCbxIndex;
                List<string> paths;
                try
                {
                    paths = await Task.Run(() => forward
                        ? mgr.MoveToNextCbxIfEndReached()
                        : mgr.MoveToPreviousCbxIfAtStart()).ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    LogWriter.WriteErrorLog($"[FormNavigator] CrossVolume failed forward={forward}: {ex}");
                    return; // 失敗時は現ページ維持
                }

                bool advanced = mgr.ActiveCbxIndex != beforeIndex && paths.Count > 0;
                if (advanced)
                {
                    form._imagePaths = paths;
                    form._currentIndex = forward
                        ? 0
                        : _navigationHandler.ComputeMaxPageIndex(paths.Count, form._displayManager.DisplayCount);
                }
                else
                {
                    // 隣接巻がない場合は現在の端に留まる。
                    form._currentIndex = forward
                        ? _navigationHandler.ComputeMaxPageIndex(form._imagePaths.Count, form._displayManager.DisplayCount)
                        : 0;
                    // 前方遷移で次巻がなかった場合 → 読了判定
                    if (forward && !string.IsNullOrEmpty(form._currentFolder) && form._activeCjData != null)
                    {
                        if (form._activeCjData.Folders.TryGetValue(form._currentFolder, out var entry))
                        {
                            entry.IsReadComplete = true;
                            form.ScheduleWindowTitleUpdate();
                            LogWriter.WriteStartupLog($"[READ-COMPLETE] marked {form._currentFolder}");
                        }
                    }
                }

                LogWriter.WriteStartupLog($"[NAV-CROSS] applied forward={forward} advanced={advanced} index={form._currentIndex}");
                DisplayImages(form, form._currentIndex);
            }
            finally
            {
                form.VolumeTransitionGate.Release();
            }
        }

          public async Task NavigateToNextUnrated(Form1 form)
        {
            if (form._folderList.Count == 0)
                return;

            int startIndex = form._currentFolderIndex >= 0
                ? form._currentFolderIndex + 1
                : 0;

            for (int i = startIndex; i < form._folderList.Count; i++)
            {
                if (RatingService.ReadRating(form._folderList[i]) == -1)
                {
                    form._currentFolderIndex = i;
                    try
                    {
                        if (!await form.LoadAndSortImagesAsync(form._folderList[i]))
                            return;
                    }
                    catch (Exception ex)
                    {
                        LogWriter.WriteErrorLog($"[FormNavigator] NavigateToNextUnrated failed: {ex}");
                        return;
                    }

                    DisplayImagesCore(form, form._currentIndex);
                    form.ScheduleNavigationCbzPreload();
                    form.listBoxFolders.SelectedIndex = i;
                    return;
                }
            }
        }

        /// <summary>
        /// 指定フォルダの評価値を現在のDBList表示へ即時反映する。
        /// UI更新処理は RatingDisplayService に委譲する。
        /// </summary>
        public void RefreshFolderRatingDisplay(Form1 form, string folderPath)
        {
            RatingDisplayService.RefreshFolderRatingDisplay(form, folderPath);
        }

        // ====================== 追加: フォルダインクリメント移動 ======================
        public async Task NavigateFolderBy(Form1 form, int delta)
        {
            if (form._folderList.Count == 0) return;
            int newIndex = form._currentFolderIndex + delta;
            newIndex = Math.Max(0, Math.Min(newIndex, form._folderList.Count - 1));
            if (newIndex == form._currentFolderIndex) return;
            form._currentFolderIndex = newIndex;
            try
            {
                if (!await form.LoadAndSortImagesAsync(form._folderList[newIndex]))
                    return;
            }
            catch (Exception ex)
            {
                LogWriter.WriteErrorLog($"[FormNavigator] NavigateFolderBy failed: {ex}");
                return;
            }
            DisplayImagesCore(form, form._currentIndex);
            form.ScheduleNavigationCbzPreload();
            form.listBoxFolders.SetSelected(newIndex, true);
        }
        // ====================== ここまで ======================
        public void SetDisplayCount(Form1 form, int count)
        {
            if (count <= 0) return;

            int prevDisplayCount = form._settings.DisplayCount;
            form._settings.DisplayCount = count;
            _settingsManager.Save(form._settings);

            form._displayManager.UpdateSettings(form._settings);

            if (form._settings.DisplayCount != prevDisplayCount)
            {
                form._displayManager.InitializePictureBoxes();
                form.UpdateLayout();
                form._currentIndex = 0;
                DisplayImagesCore(form, 0);
            }

            form.Focus();
        }

        public async void NavigateCbzNext(Form1 form)
        {
            if (form._cbzManager == null || !_navigationHandler.CanNavigateCbx(form._cbzManager.CbxFiles.Count)) return;

            int beforeIndex = form._cbzManager.ActiveCbxIndex;
            LogWriter.WriteStartupLog($"[NAV] action=NavigateCbzNext before={beforeIndex} count={form._cbzManager.CbxFiles.Count}");

            // ZipFile.OpenRead 等がバックグラウンドで数十秒かかる間も旧ページが表示され続けないよう
            // await 前に即座に画面をクリアして視覚フィードバックを与える。
            ClearDisplayForVolumeTransition(form);

            try
            {
                if (!await form.SwitchToNextCbxAsync())
                {
                    // 切替失敗（最終巻など）→ 現在ページを復元
                    DisplayImages(form, form._currentIndex);
                    return;
                }
            }
            catch (Exception ex)
            {
                LogWriter.WriteErrorLog($"[FormNavigator] NavigateCbzNext failed: {ex}");
                DisplayImages(form, form._currentIndex);
                return;
            }

            LogWriter.WriteStartupLog($"[NAV] after=NavigateCbzNext activeIndex={form._cbzManager.ActiveCbxIndex} file={Path.GetFileName(form._cbzManager.CbxFiles[form._cbzManager.ActiveCbxIndex])} imageCount={form._imagePaths.Count}");
            DisplayImages(form, 0);
            form.ScheduleWindowTitleUpdate();
        }

        public async void NavigateCbzPrev(Form1 form)
        {
            if (form._cbzManager == null || !_navigationHandler.CanNavigateCbx(form._cbzManager.CbxFiles.Count)) return;

            int beforeIndex = form._cbzManager.ActiveCbxIndex;
            LogWriter.WriteStartupLog($"[NAV] action=NavigateCbzPrev before={beforeIndex} count={form._cbzManager.CbxFiles.Count}");

            // ZipFile.OpenRead 等がバックグラウンドで数十秒かかる間も旧ページが表示され続けないよう
            // await 前に即座に画面をクリアして視覚フィードバックを与える。
            ClearDisplayForVolumeTransition(form);

            try
            {
                if (!await form.SwitchToPreviousCbxAsync())
                {
                    // 切替失敗（先頭巻など）→ 現在ページを復元
                    DisplayImages(form, form._currentIndex);
                    return;
                }
            }
            catch (Exception ex)
            {
                LogWriter.WriteErrorLog($"[FormNavigator] NavigateCbzPrev failed: {ex}");
                DisplayImages(form, form._currentIndex);
                return;
            }

            LogWriter.WriteStartupLog($"[NAV] after=NavigateCbzPrev activeIndex={form._cbzManager.ActiveCbxIndex} file={Path.GetFileName(form._cbzManager.CbxFiles[form._cbzManager.ActiveCbxIndex])} imageCount={form._imagePaths.Count}");
            DisplayImages(form, 0);
            form.ScheduleWindowTitleUpdate();
        }

        public void StartSlideshow(Form1 form)
        {
            UiBehaviorService.StartSlideshow(form);
        }

        public void StopSlideshow(Form1 form)
        {
            UiBehaviorService.StopSlideshow(form);
        }

        public void CopyCurrentNameToClipboard(Form1 form)
        {
            UiBehaviorService.CopyCurrentNameToClipboard(form);
        }

        // ===== FullScreen info-text refresh =====

        public void RefreshFullScreenInfo(Form1 form)
        {
            UiBehaviorService.RefreshFullScreenInfo(form);
        }

        // ===== Internal helper (no public caller) =====

        private void DisplayImagesCore(Form1 form, int index)
        {
            UiBehaviorService.DisplayImagesCore(form, index);
        }

        /// <summary>
        /// 巻切替の開始を即座に視覚フィードバックする。
        /// バックグラウンド処理（ZipFile.OpenRead 等）が完了するまでの間、
        /// 旧ページを表示し続けないよう空の画像リストで画面をクリアする。
        /// </summary>
        private void ClearDisplayForVolumeTransition(Form1 form)
        {
            form._displayManager.ImagePaths = new System.Collections.Generic.List<string>();
            form._displayManager.DisplayImages(0);
        }
    }
}
