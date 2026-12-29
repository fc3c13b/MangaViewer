using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MangaViewer
{
    public partial class Form1 : Form, INavigationActions
    {
        private bool CanNavigateCbz()
        {
            return _cbzManager != null && _navigationHandler.CanNavigateCbx(_cbzManager.CbxFiles.Count);
        }

        private void RefreshFromCbzManager(bool resetIndex = true)
        {
            _imagePaths = _cbzManager!.CurrentImagePaths;
            if (resetIndex)
                _currentIndex = 0;
            _displayManager.ImagePaths = _imagePaths;
        }

        internal async Task<bool> SwitchToNextCbxAsync()
        {
            if (!CanNavigateCbz())
                return false;
            int loadGeneration = BeginCbzLoadGeneration();
            RememberCurrentPlaybackPosition();
            await VolumeTransitionGate.WaitAsync().ConfigureAwait(false);
            string? nextCbx;
            try
            {
                if (!IsLatestCbzLoadGeneration(loadGeneration))
                    return false;
                nextCbx = await Task.Run(() => _cbzManager!.SwitchToNextCbx()).ConfigureAwait(false);
            }
            finally
            {
                VolumeTransitionGate.Release();
            }
            if (!IsLatestCbzLoadGeneration(loadGeneration))
                return false;
            if (nextCbx == null)
                return false;
            RefreshFromCbzManager();
            return true;
        }

        internal async Task<bool> SwitchToPreviousCbxAsync()
        {
            if (!CanNavigateCbz())
                return false;
            int loadGeneration = BeginCbzLoadGeneration();
            RememberCurrentPlaybackPosition();
            await VolumeTransitionGate.WaitAsync().ConfigureAwait(false);
            string? prevCbx;
            try
            {
                if (!IsLatestCbzLoadGeneration(loadGeneration))
                    return false;
                prevCbx = await Task.Run(() => _cbzManager!.SwitchToPreviousCbx()).ConfigureAwait(false);
            }
            finally
            {
                VolumeTransitionGate.Release();
            }
            if (!IsLatestCbzLoadGeneration(loadGeneration))
                return false;
            if (prevCbx == null)
                return false;
            RefreshFromCbzManager();
            return true;
        }

        internal void ScheduleNavigationCbzPreload()
        {
            if (_cbzManager == null) return;
            if (_folderList == null || _folderList.Count == 0) return;
            if (_currentFolderIndex < 0 || _currentFolderIndex >= _folderList.Count) return;

            string currentFolder = _folderList[_currentFolderIndex];
            string? nextFolder = (_currentFolderIndex + 1 < _folderList.Count)
                ? _folderList[_currentFolderIndex + 1]
                : null;
            string? nextNextFolder = (_currentFolderIndex + 2 < _folderList.Count)
                ? _folderList[_currentFolderIndex + 2]
                : null;

            _cbzManager.PreloadForNavigationContext(currentFolder, 3, nextFolder);

            if (!string.IsNullOrWhiteSpace(nextNextFolder))
                _cbzManager.PreloadFirstCbxForFolder(nextNextFolder);

            // 起動完了後、かつフォルダが変わった時のみ BG-PRELOAD を（再）起動する
            // 巻切替（同一フォルダ内の volume 切替）による重複起動を防ぐ
            if (_initTask?.IsCompleted != false
                && _currentFolderIndex + 1 < _folderList.Count
                && !_cbzManager.IsBgPreloadRunningFor(_currentFolderIndex))
            {
                var folderListSnapshot = _folderList.ToList();
                int currentIdx = _currentFolderIndex;
                _cbzManager.StartBackgroundListPreloadAsync(
                    folderListSnapshot,
                    currentIdx,
                    minFreeSpaceBytes: 50L * 1024 * 1024,
                    startFromLastViewed: _settings.StartFromLastViewedPosition);
            }
        }

        internal int BeginCbzLoadGeneration()
        {
            return System.Threading.Interlocked.Increment(ref _cbzLoadGeneration);
        }

        internal bool IsLatestCbzLoadGeneration(int generation)
        {
            return generation == System.Threading.Volatile.Read(ref _cbzLoadGeneration);
        }

        internal System.Threading.SemaphoreSlim VolumeTransitionGate => _volumeTransitionGate;
    }
}
