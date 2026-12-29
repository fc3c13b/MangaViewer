using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace MangaViewer
{
    internal class CbzVolumeComparer : IComparer<string>
    {
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int StrCmpLogicalW(string psz1, string psz2);

        public int Compare(string? xFile, string? yFile)
        {
            if (xFile == null && yFile == null) return 0;
            if (xFile == null) return -1;
            if (yFile == null) return 1;

            int vx = VolumeNameParser.ExtractVolumeNumber(xFile);
            int vy = VolumeNameParser.ExtractVolumeNumber(yFile);
            bool hasVx = vx != int.MaxValue;
            bool hasVy = vy != int.MaxValue;

            if (hasVx && hasVy && vx != vy)
                return vx.CompareTo(vy);

            if (hasVx != hasVy)
                return hasVx ? -1 : 1;

            string nx = VolumeNameParser.NormalizeFullWidthDigits(Path.GetFileName(xFile));
            string ny = VolumeNameParser.NormalizeFullWidthDigits(Path.GetFileName(yFile));
            try
            {
                int res = StrCmpLogicalW(nx, ny);
                if (res != 0) return res;
            }
            catch
            {
                // Fallback below.
            }

            return string.Compare(nx, ny, StringComparison.OrdinalIgnoreCase);
        }
    }
}
