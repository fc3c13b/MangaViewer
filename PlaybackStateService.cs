using System;
using System.Collections.Generic;
using System.IO;

namespace MangaViewer
{
    internal static class PlaybackStateService
    {
        internal static string GetTitleKey(Form1 form)
        {
            return form._currentFolder ?? string.Empty;
        }

        internal static void EnsureHistoryLoaded(Form1 form)
        {
            PlaybackHistoryService.EnsureLoaded(form._settings);
        }

        internal static int GetRememberedIndex(Form1 form)
        {
            PlaybackHistoryService.EnsureLoaded(form._settings);
            string key = GetTitleKey(form);
            var entry = PlaybackHistoryService.Get(key);
            if (entry != null)
                return Math.Max(0, entry.LastImageIndex);

            // フォールバック: 旧 setting.json の値
            if (!string.IsNullOrWhiteSpace(key)
                && form._settings.LastViewedImageIndexByTitle.TryGetValue(key, out int savedIndex))
                return Math.Max(0, savedIndex);

            return Math.Max(0, form._settings.LastViewedImageIndex);
        }

        internal static void ApplyStartPosition(Form1 form, bool forceRestore = false)
        {
            if (!forceRestore && !form._settings.StartFromLastViewedPosition)
            {
                form._currentIndex = 0;
                return;
            }

            string key = GetTitleKey(form);
            if (string.IsNullOrWhiteSpace(key))
            {
                form._currentIndex = 0;
                return;
            }

            int maxIndex = Math.Max(0, form._imagePaths.Count - 1);

            PlaybackHistoryService.EnsureLoaded(form._settings);
            var entry = PlaybackHistoryService.Get(key);
            if (entry != null)
            {
                form._currentIndex = Math.Clamp(Math.Max(0, entry.LastImageIndex), 0, maxIndex);
                return;
            }

            // フォールバック: 旧 setting.json の値
            if (TryGetTitleSettingInt(form._settings.LastViewedImageIndexByTitle, key, out int savedIndex))
            {
                form._currentIndex = Math.Clamp(Math.Max(0, savedIndex), 0, maxIndex);
                return;
            }

            if (PathsEqual(key, form._settings.LastViewedFolderPath) && form._settings.LastViewedImageIndex > 0)
            {
                form._currentIndex = Math.Clamp(form._settings.LastViewedImageIndex, 0, maxIndex);
                return;
            }

            form._currentIndex = 0;
        }

        internal static (string? preferredCbzFile, int? preferredVolIndex) ResolveSavedVolume(Form1 form, string folderPath, bool forceRestore = false)
        {
            if ((!forceRestore && !form._settings.StartFromLastViewedPosition) || string.IsNullOrWhiteSpace(folderPath))
                return (null, null);

            PlaybackHistoryService.EnsureLoaded(form._settings);
            var entry = PlaybackHistoryService.Get(folderPath);

            string? preferredCbzFile = !string.IsNullOrWhiteSpace(entry?.LastCbzFile)
                ? entry!.LastCbzFile
                : null;

            if (string.IsNullOrWhiteSpace(preferredCbzFile)
                && TryGetTitleSettingString(form._settings.LastViewedCbzFileByTitle, folderPath, out string? settingsCbz))
            {
                preferredCbzFile = settingsCbz;
            }

            if (string.IsNullOrWhiteSpace(preferredCbzFile)
                && PathsEqual(folderPath, form._settings.LastViewedFolderPath)
                && !string.IsNullOrWhiteSpace(form._settings.LastViewedCbzFile))
            {
                preferredCbzFile = form._settings.LastViewedCbzFile;
            }

            int? preferredVolIndex = null;
            if (entry != null && entry.MaxReadVolIndex >= 0)
            {
                int maxVol = 0;
                if (form._cbzManager != null && form._cbzManager.CbxFiles.Count > 0)
                    maxVol = form._cbzManager.CbxFiles.Count;
                else if (form._activeCjData != null && form._activeCjData.Folders.TryGetValue(folderPath, out var cjEntry))
                    maxVol = cjEntry.CbzZipCount ?? 0;
                
                preferredVolIndex = Math.Min(entry.MaxReadVolIndex, Math.Max(0, maxVol - 1));
            }

            return (preferredCbzFile, preferredVolIndex);
        }

        private static bool PathsEqual(string? left, string? right)
        {
            if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
                return false;

            return string.Equals(
                Path.TrimEndingDirectorySeparator(left.Trim()),
                Path.TrimEndingDirectorySeparator(right.Trim()),
                StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryGetTitleSettingInt(Dictionary<string, int> dict, string key, out int value)
        {
            if (dict.TryGetValue(key, out value))
                return true;

            string normalized = Path.TrimEndingDirectorySeparator(key.Trim());
            foreach (var kv in dict)
            {
                if (PathsEqual(kv.Key, normalized))
                {
                    value = kv.Value;
                    return true;
                }
            }

            value = 0;
            return false;
        }

        private static bool TryGetTitleSettingString(Dictionary<string, string> dict, string key, out string? value)
        {
            if (dict.TryGetValue(key, out value) && !string.IsNullOrWhiteSpace(value))
                return true;

            string normalized = Path.TrimEndingDirectorySeparator(key.Trim());
            foreach (var kv in dict)
            {
                if (PathsEqual(kv.Key, normalized) && !string.IsNullOrWhiteSpace(kv.Value))
                {
                    value = kv.Value;
                    return true;
                }
            }

            value = null;
            return false;
        }

        internal static void RememberCurrent(Form1 form)
        {
            string key = GetTitleKey(form);
            if (string.IsNullOrWhiteSpace(key))
                return;

            int index = Math.Max(0, form._currentIndex);
            int totalImages = form._imagePaths.Count;

            string lastCbzFile = string.Empty;
            int activeVolIndex = -1;

            if (form._cbzManager != null && form._cbzManager.CbxFiles.Count > 0)
            {
                int idx = Math.Clamp(form._cbzManager.ActiveCbxIndex, 0, form._cbzManager.CbxFiles.Count - 1);
                lastCbzFile = form._cbzManager.CbxFiles[idx] ?? string.Empty;
                activeVolIndex = idx;
            }

            // playback-history.json に保存
            PlaybackHistoryService.EnsureLoaded(form._settings);
            PlaybackHistoryService.OnFolderLeave(key, index, lastCbzFile, activeVolIndex, totalImages);

            // setting.json 側も後方互換のため維持
            form._settings.LastViewedImageIndexByTitle[key] = index;
            form._settings.LastViewedFolderPath = form._currentFolder ?? string.Empty;
            form._settings.LastViewedCbzFile = lastCbzFile;
            form._settings.LastViewedCbzFileByTitle[key] = lastCbzFile;
            form._settings.LastViewedImageIndex = index;
            form._settingsManager.Save(form._settings);
        }

        // ===== ページ表示時の既読記録 =====

        /// <summary>
        /// DisplayImages のたびに呼び出し、最大既読インデックスを更新する。
        /// </summary>
        internal static void OnPageDisplayed(Form1 form, int displayedIndex)
        {
            string key = GetTitleKey(form);
            if (string.IsNullOrWhiteSpace(key)) return;

            int activeVolIndex = -1;
            string? lastCbzFile = null;
            if (form._cbzManager != null && form._cbzManager.CbxFiles.Count > 0)
            {
                activeVolIndex = Math.Clamp(form._cbzManager.ActiveCbxIndex, 0, form._cbzManager.CbxFiles.Count - 1);
                lastCbzFile = form._cbzManager.CbxFiles[activeVolIndex];
            }

            PlaybackHistoryService.EnsureLoaded(form._settings);
            bool isFirstRead = PlaybackHistoryService.Get(key) == null;
            PlaybackHistoryService.OnPageDisplayed(
                key,
                displayedIndex,
                form._settings.DisplayCount,
                form._imagePaths.Count,
                activeVolIndex,
                lastCbzFile);
            if (isFirstRead)
                form.ScheduleWindowTitleUpdate();
        }
    }
}
