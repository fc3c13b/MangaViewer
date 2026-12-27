using System.Collections.Generic;

namespace MangaViewer
{
    internal static class StartupFolderSelector
    {
        internal static int FindFirstUnrated(IReadOnlyList<string> folders, CjRoot? cjData)
        {
            if (cjData?.Folders == null) return 0;

            for (int i = 0; i < folders.Count; i++)
            {
                if (cjData.Folders.TryGetValue(folders[i], out var entry) && entry.Rating == -1)
                    return i;
            }

            return 0;
        }
    }
}
