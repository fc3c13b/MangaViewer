using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace MangaViewer
{
    internal static class VolumeNameParser
    {
        private static readonly Regex[] VolumeFolderPatterns = new[]
        {
            new Regex(@"第\s*(\d+)\s*巻", RegexOptions.Compiled),
            new Regex(@"_第\s*(\d+)\s*巻", RegexOptions.Compiled),
            new Regex(@"Vol\.?\s*(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase),
            new Regex(@"第\s*(\d+)\s*話", RegexOptions.Compiled),
        };

        private static readonly Regex RangePattern = new Regex(
            @"第\s*(\d+)\s*[-〜~]\s*(\d+)\s*巻",
            RegexOptions.Compiled);

        private static readonly Regex SingleVolumePattern = new Regex(
            @"第\s*(\d+)\s*巻",
            RegexOptions.Compiled);

        private static readonly Regex VolumeKanPattern = new Regex(@"第?\s*(\d+)(?:[bBwWsS])?\s*巻", RegexOptions.Compiled);
        private static readonly Regex VolumeLatinPattern = new Regex(@"(?:vol(?:ume)?\.?\s*)(\d+)(?:[bBwWsS])?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex VolumeParenPattern = new Regex(@"[\(\（]\s*(\d+)(?:[bBwWsS])?\s*[\)）]", RegexOptions.Compiled);
        private static readonly Regex VolumeTailNumberPattern = new Regex(@"(\d+)(?:[bBwWsS])?\s*$", RegexOptions.Compiled);
        private static readonly Regex VolumeHeadNumberPattern = new Regex(@"^(\d+)(?:[bBwWsS])?\b", RegexOptions.Compiled);

        public static string NormalizeFullWidthDigits(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            var sb = new StringBuilder(input.Length);
            foreach (char c in input)
                sb.Append(c >= '０' && c <= '９' ? (char)(c - '０' + '0') : c);
            return sb.ToString();
        }

        public static int ExtractVolumeNumber(string filePath)
        {
            string name = NormalizeFullWidthDigits(Path.GetFileNameWithoutExtension(filePath));
            foreach (var pattern in new[] { VolumeKanPattern, VolumeLatinPattern, VolumeParenPattern, VolumeTailNumberPattern, VolumeHeadNumberPattern })
            {
                var m = pattern.Match(name);
                if (m.Success && int.TryParse(m.Groups[1].Value, out var v))
                    return v;
            }
            return int.MaxValue;
        }

        public static int? TryParseVolumeNumber(string folderName)
        {
            if (string.IsNullOrWhiteSpace(folderName))
                return null;

            foreach (var pattern in VolumeFolderPatterns)
            {
                var match = pattern.Match(folderName);
                if (match.Success && int.TryParse(match.Groups[1].Value, out int vol))
                    return vol;
            }
            return null;
        }

        public static (int? startVol, int? endVol) TryParseVolumeRange(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                return (null, null);

            var rangeMatch = RangePattern.Match(fileName);
            if (rangeMatch.Success)
            {
                int start = int.Parse(rangeMatch.Groups[1].Value);
                int end = int.Parse(rangeMatch.Groups[2].Value);
                return (start, end);
            }

            var singleMatch = SingleVolumePattern.Match(fileName);
            if (singleMatch.Success)
            {
                int vol = int.Parse(singleMatch.Groups[1].Value);
                return (vol, vol);
            }

            return (null, null);
        }

        public static string RemoveVolumeRange(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                return fileName;

            string result = RangePattern.Replace(fileName, "").Trim();
            result = SingleVolumePattern.Replace(result, "").Trim();

            result = Regex.Replace(result, @"\s{2,}", " ").Trim();
            result = result.Trim('_', '-', ' ', '、', '。', '　');
            return result;
        }

        public static string BuildVolumeZipName(string baseName, int volumeNumber)
        {
            string cleanBase = RemoveVolumeRange(baseName);
            return $"{cleanBase} 第{volumeNumber:D2}巻.zip";
        }

        public static List<(string folderPath, int volumeNumber)> FindVolumeFolders(string rootPath, bool recursive = false)
        {
            var result = new List<(string, int)>();
            if (!System.IO.Directory.Exists(rootPath))
                return result;

            var searchOption = recursive ? System.IO.SearchOption.AllDirectories : System.IO.SearchOption.TopDirectoryOnly;
            var dirs = System.IO.Directory.GetDirectories(rootPath, "*", searchOption);
            
            foreach (var dir in dirs)
            {
                string folderName = System.IO.Path.GetFileName(dir);
                int? vol = TryParseVolumeNumber(folderName);
                if (vol.HasValue)
                {
                    result.Add((dir, vol.Value));
                }
            }

            result.Sort((a, b) => a.Item2.CompareTo(b.Item2));
            return result;
        }
    }
}