using System;
using System.IO;
using System.Linq;

namespace MangaViewer
{
    /// <summary>
    /// �A�v���P�[�V�����̃t�@�C���p�X�֘A�̒萔�E���[�e�B���e�B���ꌳ�Ǘ�����ÓI�N���X�B
    /// </summary>
    public static class AppPaths
    {
        /// <summary>
        /// �ݒ�t�@�C�� (setting.json) �̃t���p�X�B
        /// </summary>
        public static string SettingsFilePath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "setting.json");

        /// <summary>
        /// �^�C�g�����Ƃ̊��Ǘ����t�@�C���p�X�B
        /// </summary>
        public static string PlaybackHistoryFilePath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "playback-history.json");

        /// <summary>
        /// �G���[���O�t�@�C���̃t���p�X�B
        /// </summary>
        public static string ErrorLogPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "error.log");

        /// <summary>
        /// READ ONLY �t�H���_�����̕]���L���b�V��JSON �̐��{�p�X�B
        /// �������݉\�ȃ��[�U�[�̈���g�p���A�ċN����̕������Ƃ��Ĉ����B
        /// </summary>
        public static string RatingsCacheDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MangaViewer");

        public static string RatingsCacheFilePath => Path.Combine(RatingsCacheDir, "ratings_cache.json");

        /// <summary>
        /// �����̃r���h�o�͔z�u���݊��p�Ƃ��ēǂݍ��ނ��߂̃p�X�B
        /// �������݂͍s�킸�A���ݎ��݈̂ڍs���Ƃ��Ĉ����B
        /// </summary>
        public static string LegacyRatingsCacheFilePath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ratings_cache.json");

        /// <summary>
        /// READ ONLY �t�H���_�����̃t�H���_���^�f�[�^���[�J���ۑ��f�B���N�g���B
        /// </summary>
        public static string FolderMetaLocalDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MangaViewer",
            "folder_meta");

        /// <summary>
        /// CJ�i�A�v��?��JSON�j�Isave directory�B
        /// Parent folder eachCJ filesave here�B
        /// </summary>
        public static string CacheDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MangaViewer",
            "cache");

        /// <summary>
        /// ���LCJ�L���b�V���ۑ���iWindows���j�B
        /// Android���͓�����SMB URI�𗘗p����B
        /// </summary>
        /// <summary>
        /// 共有キャッシュディレクトリ（ネットワーク共有用）。
        /// 共通CJ（ratings_common_cache.json）などを保存する。
        /// </summary>
        public static string SharedCacheDir => "Q:\\MangaViewerCache";

        /// <summary>
        /// 共通CJ（タイトルをキーに統合したキャッシュ）のパス。
        /// フォルダ依存性を持たず、Q:\MangaViewerCache\ratings_common_cache.json を使用。
        /// </summary>
        public static string CommonCacheFilePath => Path.Combine(SharedCacheDir, "ratings_common_cache.json");

        /// <summary>
        /// �[�����ʎq�̕ۑ���B
        /// </summary>
        public static string WriterIdFilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MangaViewer",
            "writer_id.txt");

        /// <summary>
        /// CJ�i�A�v��?��JSON�j�Isave file path for specified parent folder.
        /// e.g. "O:\NEW" �� "%APPDATA%\MangaViewer\cache\ratings_cache_O__New.json"
        /// </summary>
        public static string GetCacheFilePath(string parentFolder)
        {
            string escapedName = EscapeForFileName(parentFolder);
            return Path.Combine(CacheDir, $"ratings_cache_{escapedName}.json");
        }

        private static readonly System.Text.RegularExpressions.Regex _safeCharRegex =
            new System.Text.RegularExpressions.Regex(@"[^A-Za-z0-9_.\-]");

        private static string EscapeForFileName(string path)
        {
            // 1. Replace with "_"�B
            string escaped = _safeCharRegex.Replace(path, "_");
            // 2. Limit length to prevent excessively long filenames�B
            if (escaped.Length > 64)
                escaped = escaped.Substring(0, 64);
            return escaped;
        }
        /// <summary>
        /// NAS�������ݕs���̃t�H���_�X�L�������ʃ��[�J���L���b�V���t�@�C���B
        /// </summary>
        public static string FolderScanCacheFilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MangaViewer",
            "folder_scan_cache.json");

        /// <summary>
        /// rank_display_db.json �̃p�X (data/rank_display_db.json)�B
        /// </summary>
        public static string RankDisplayDbPath => Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory,
            "data",
            "rank_display_db.json");

    }
}
