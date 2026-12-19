using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MangaViewer
{
    /// <summary>
    /// RARファイル名 → NAS上の親フォルダパス のマッピングを保持するキャッシュ。
    /// 次回同じRARファイルを処理するときは、キャッシュされたパスを使う。
    /// </summary>
    internal static class RarPathCache
    {
        private static readonly string CacheFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MangaViewer",
            "cache",
            "rar_path_cache.json");

        private static readonly Dictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);
        private static bool _isLoaded = false;

        /// <summary>
        /// RARファイル名から、NAS上の親フォルダパスを取得する。
        /// </summary>
        public static string? GetFolderPath(string rarFileName)
        {
            if (!_isLoaded)
            {
                LoadCache();
            }

            return _cache.TryGetValue(rarFileName, out var path) ? path : null;
        }

        /// <summary>
        /// RARファイル名と、NAS上の親フォルダパスを登録する。
        /// バッチ処理で登録後、FlushCache で一度に保存する。
        /// </summary>
        public static void RegisterRarPath(string rarFileName, string parentFolderPath)
        {
            _cache[rarFileName] = parentFolderPath;
        }

        /// <summary>
        /// バッチ登録したキャッシュを一度に保存する。
        /// </summary>
        public static void FlushCache()
        {
            SaveCache();
        }

        /// <summary>
        /// RARファイル名を削除する。
        /// </summary>
        public static void RemoveRarPath(string rarFileName)
        {
            if (_cache.Remove(rarFileName))
            {
                SaveCache();
            }
        }

        /// <summary>
        /// キャッシュをクリアする。
        /// </summary>
        public static void Clear()
        {
            _cache.Clear();
            SaveCache();
        }

        private static void LoadCache()
        {
            // 既に読み込み済みならスキップ
            if (_isLoaded)
            {
                return;
            }

            if (!File.Exists(CacheFilePath))
            {
                _isLoaded = true;
                return;
            }

            try
            {
                var json = File.ReadAllText(CacheFilePath);
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (dict != null)
                {
                    foreach (var kvp in dict)
                    {
                        _cache[kvp.Key] = kvp.Value;
                    }
                }
            }
            catch
            {
                // キャッシュ読み込み失敗はスルー
            }
            finally
            {
                _isLoaded = true;
            }
        }

        private static void SaveCache()
        {
            try
            {
                string cacheDir = Path.GetDirectoryName(CacheFilePath)!;
                if (!Directory.Exists(cacheDir))
                {
                    Directory.CreateDirectory(cacheDir);
                }

                var json = JsonSerializer.Serialize(_cache);
                File.WriteAllText(CacheFilePath, json);
            }
            catch
            {
                // キャッシュ保存失敗はスルー
            }
        }
    }
}
