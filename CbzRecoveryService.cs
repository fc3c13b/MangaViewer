using System;

namespace MangaViewer
{
    internal sealed class CbzRecoveryService
    {
        private readonly CbzManager _m;
        private readonly CbzExtractionService _extraction;
        internal CbzRecoveryService(CbzManager m, CbzExtractionService extraction)
        { _m = m; _extraction = extraction; }

        internal void Reset()
        {
            _extraction.CancelCurrentProgressive();
            _m.CurrentFolder = null;
            _m.CbxFiles.Clear();
            _m.ActiveCbxIndex = 0;
            _m.CurrentImagePaths = new System.Collections.Generic.List<string>();
            _m.LoadedCbzFile = null;
            // CurrentImagePaths can reference an entry in _imagePathsByCbz.
            // Do not clear that shared list when changing folders; only detach
            // the current-view reference so the cached image paths remain valid.
            _m.CurrentImagePaths = new System.Collections.Generic.List<string>();
        }

        internal void ShowRecoveryWarning(string message)
        {
            try
            {
                System.Windows.Forms.MessageBox.Show(
                    message, "注意",
                    System.Windows.Forms.MessageBoxButtons.OK,
                    System.Windows.Forms.MessageBoxIcon.Warning);
            }
            catch { /* UI が不可能な環境では通知を抑止する */ }
        }

        internal void NotifyCacheStatus(string cbzPath, string message) =>
            CbzStatusHelper.NotifyCacheStatus(_m.CacheStatusCallback, cbzPath, message);
    }
}
