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
        internal void UpdateInfoLabelBase(string text, string source = "base")
        {
            UiStateService.UpdateInfoLabelBase(this, text, source);
        }

        internal void UpdateCacheStatusLabel(string cbzPath, string status)
        {
            void Apply()
            {
                UiStateService.UpdateCacheStatusLabel(this, cbzPath, status);
            }

            if (InvokeRequired)
                BeginInvoke((Action)Apply);
            else
                Apply();
        }

        internal void DisplayImages(int startIndex)
        {
            _displayManager.ImagePaths = _imagePaths;
            _displayManager.DisplayImages(startIndex);

            PlaybackStateService.OnPageDisplayed(this, startIndex);

            UpdateInfoLabelBase(UiStateService.BuildDisplayInfoText(this));

            if (_cbzManager != null && _imagePaths.Count > 0 && _imagePaths.Count - startIndex <= 16)
            {
                _ = Task.Run(() => _cbzManager.PreloadNextCbx());
            }

            // Alternate trigger path: if normal navigation hook was missed,
            // enforce focused/next title warmup from display path as well.
            ScheduleNavigationCbzPreload();
        }

        internal void UpdateLayout()
        {
            UiLayoutService.UpdateLayout(this);
        }

        // Color resolver for folder list items (green > yellow > white priority)
        private Color ResolveItemColor(string displayText)
        {
            // Extract the folder name from display text like "[120][-](5) Title"
            int lastSpace = displayText.LastIndexOf(' ');
            string folderName = lastSpace >= 0 ? displayText.Substring(lastSpace + 1) : displayText;

            // Priority 1: Green for read-complete folders (check via _activeCjData if possible)
            if (_activeCjData?.Folders != null)
            {
                // スナップショットを取得（スレッドセーフな列挙）
                var folders = _activeCjData.Folders;
                var snapshot = new Dictionary<string, CjFolderEntry>(folders, folders.Comparer);
                
                foreach (var kvp in snapshot)
                {
                    string entryName = System.IO.Path.GetFileName(kvp.Key);
                    if (entryName == folderName && kvp.Value.IsReadComplete)
                        return Color.LimeGreen;
                }
            }

            // Priority 2: Yellow/Goldenrod for newly synced folders
            if (_syncAddedFolders.Contains(folderName))
                return Color.Goldenrod;

            // Default: use ListBox's ForeColor (typically white)
            return listBoxFolders.ForeColor;
        }

        internal void UpdateInfoLabelAfterToggle()
        {
            UiStateService.UpdateInfoLabelAfterToggle(this);
        }

        internal void ApplyPlaybackStartPosition(bool forceRestore = false)
        {
            PlaybackStateService.ApplyStartPosition(this, forceRestore);
        }

        internal void RememberCurrentPlaybackPosition()
        {
            PlaybackStateService.RememberCurrent(this);
        }
    }
}
