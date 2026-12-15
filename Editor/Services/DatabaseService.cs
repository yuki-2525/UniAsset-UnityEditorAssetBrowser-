// Copyright (c) 2025-2026 sakurayuki
// This code is borrowed from AETools(https://github.com/puk06/AE-Tools)
// AETools is licensed under the MIT License. https://github.com/puk06/AE-Tools/blob/master/LICENSE.txt

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using UnityEngine;
using UnityEditor;
using UnityEditorAssetBrowser.Helper;
using UnityEditorAssetBrowser.Interfaces;
using UnityEditorAssetBrowser.Models;
using UnityEditorAssetBrowser.ViewModels;

namespace UnityEditorAssetBrowser.Services
{
    /// <summary>
    /// データベース操作を支援するサービスクラス
    /// AvatarExplorerとKonoAssetのデータベースの読み込み、保存、更新を管理する
    /// </summary>
    public static class DatabaseService
    {
        public static event Action? OnPathChanged = null;
        
        /// <summary>
        /// AvatarExplorerデータベースパスのEditorPrefsキー
        /// </summary>
        private const string AE_DATABASE_PATH_KEY = "UnityEditorAssetBrowser_AEDatabasePath";

        /// <summary>
        /// AvatarExplorer V2のデータ保存先を自動検出するかどうかのEditorPrefsキー
        /// </summary>
        private const string AES_V2_USE_PREFS_PATH_KEY = "UnityEditorAssetBrowser_AEV2UsePrefsPath";

        /// <summary>
        /// KonoAssetデータベースパスのEditorPrefsキー
        /// </summary>
        private const string KA_DATABASE_PATH_KEY = "UnityEditorAssetBrowser_KADatabasePath";

        /// <summary>
        /// KonoAssetデータパスをpreference.jsonから自動取得するかどうかのEditorPrefsキー
        /// </summary>
        private const string KA_USE_PREFS_PATH_KEY = "UnityEditorAssetBrowser_KAUsePrefsPath";

        /// <summary>
        /// BOOTHLMデータベースパスのEditorPrefsキー
        /// </summary>
        private const string BOOTHLM_DATABASE_PATH_KEY = "UnityEditorAssetBrowser_BOOTHLMDatabasePath";

        /// <summary>
        /// BOOTHLMデータパスをpreferences(data.db)から自動取得するかどうかのEditorPrefsキー
        /// </summary>
        private const string BOOTHLM_USE_PREFS_PATH_KEY = "UnityEditorAssetBrowser_BOOTHLMUsePrefsPath";

        /// <summary>
        /// AvatarExplorerデータベースのパス
        /// </summary>
        private static string _aeDatabasePath = "";

        /// <summary>
        /// AvatarExplorerのデータルートパス（V2互換用）
        /// </summary>
        private static string _aeDataRootPath = "";

        /// <summary>
        /// AEv2のruntimeSettingsからから自動取得するかどうか
        /// </summary>
        private static bool _aeV2UsePrefsPath;
        private static bool _aeV4TreatEmptyAsAll;

        /// <summary>
        /// KonoAssetデータベースのパス
        /// </summary>
        private static string _kaDatabasePath = "";

        /// <summary>
        /// preference.jsonから自動取得するかどうか
        /// </summary>
        private static bool _kaUsePrefsPath;

        /// <summary>
        /// BOOTHLMデータベースのパス（データ保存先）
        /// </summary>
        private static string _boothlmDatabasePath = "";

        /// <summary>
        /// data.dbのpreferencesから自動取得するかどうか
        /// </summary>
        private static bool _boothlmUsePrefsPath;

        /// <summary>
        /// AvatarExplorerのデータベース
        /// </summary>
        private static AvatarExplorerDatabase? _aeDatabase;

        /// <summary>
        /// KonoAssetのアバターデータベース
        /// </summary>
        private static KonoAssetAvatarsDatabase? _kaAvatarsDatabase;

        /// <summary>
        /// KonoAssetのウェアラブルデータベース
        /// </summary>
        private static KonoAssetWearablesDatabase? _kaWearablesDatabase;

        /// <summary>
        /// KonoAssetのワールドオブジェクトデータベース
        /// </summary>
        private static KonoAssetWorldObjectsDatabase? _kaWorldObjectsDatabase;

        /// <summary>
        /// KonoAssetのその他アセットデータベース
        /// </summary>
        private static KonoAssetOtherAssetsDatabase? _kaOtherAssetsDatabase;
        private static UnifiedKonoAssetDatabase? _unifiedKADatabase;
        private static readonly Dictionary<int, IDatabaseItem> ItemsByBoothId = new Dictionary<int, IDatabaseItem>();
        private static readonly Dictionary<string, IDatabaseItem> ItemsByImagePath = new Dictionary<string, IDatabaseItem>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, IDatabaseItem> ItemsByImageName = new Dictionary<string, IDatabaseItem>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, BOOTHLMItem> BOOTHLMItemsByRegisteredId = new Dictionary<string, BOOTHLMItem>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// BOOTHLMのデータベース
        /// </summary>
        private static BOOTHLMDatabase? _boothlmDatabase;

        [Serializable]
        private class KAPreferenceRoot
        {
            public int version;
            public KAPreferenceData? data;
        }

        [Serializable]
        private class KAPreferenceData
        {
            public string? dataDirPath;
        }

        private static AssetBrowserViewModel? _assetBrowserViewModel;
        private static SearchViewModel? _searchViewModel;
        private static PaginationViewModel? _paginationViewModel;

        /// <summary>
        /// ViewModelの参照を設定する
        /// </summary>
        public static void SetViewModels(
            AssetBrowserViewModel assetBrowserViewModel,
            SearchViewModel searchViewModel,
            PaginationViewModel paginationViewModel
        )
        {
            _assetBrowserViewModel = assetBrowserViewModel;
            _searchViewModel = searchViewModel;
            _paginationViewModel = paginationViewModel;
        }

        /// <summary>
        /// データベースの設定を読み込む
        /// 保存されたパスからデータベースを読み込み、更新する
        /// </summary>
        public static void LoadSettings()
        {
            DebugLogger.Log("Loading database settings...");
            _aeDatabasePath = EditorPrefs.GetString(AE_DATABASE_PATH_KEY, "");
            _kaDatabasePath = EditorPrefs.GetString(KA_DATABASE_PATH_KEY, "");
            _boothlmDatabasePath = EditorPrefs.GetString(BOOTHLM_DATABASE_PATH_KEY, "");

            var aeDefaultPath = GetDefaultAEv2DatabasePath();
            var aeDefaultExists = File.Exists(aeDefaultPath);
            _aeV2UsePrefsPath = EditorPrefs.GetBool(AES_V2_USE_PREFS_PATH_KEY, false); // Default to false to preserve V1 behavior unless configured

            var kaPrefPath = GetKAPreferenceFilePath();
            var kaPrefExists = File.Exists(kaPrefPath);
            _kaUsePrefsPath = EditorPrefs.GetBool(KA_USE_PREFS_PATH_KEY, kaPrefExists);

            var boothlmDbFilePath = GetDefaultBOOTHLMDbFilePath();
            var boothlmDbExists = File.Exists(boothlmDbFilePath);
            _boothlmUsePrefsPath = EditorPrefs.GetBool(BOOTHLM_USE_PREFS_PATH_KEY, boothlmDbExists);

            if (_aeV2UsePrefsPath)
            {
                RefreshAEv2PathsFromSettings();
            }

            if (_kaUsePrefsPath)
            {
                RefreshKADatabasePathFromPreference();
            }

            if (_boothlmUsePrefsPath)
            {
                RefreshBOOTHLMDataPathFromPreferences();
            }

            DebugLogger.Log($"AE Path: {_aeDatabasePath}");
            DebugLogger.Log($"KA Path: {_kaDatabasePath}");
            DebugLogger.Log($"BOOTHLM Path: {_boothlmDatabasePath}");

            if (!string.IsNullOrEmpty(_aeDatabasePath)) LoadAEDatabase();
            if (!string.IsNullOrEmpty(_kaDatabasePath)) LoadKADatabase();
            if (!string.IsNullOrEmpty(_boothlmDatabasePath)) LoadBOOTHLMDatabase();
        }

        /// <summary>
        /// データベースの設定を保存する
        /// 現在のパスをEditorPrefsに保存する
        /// </summary>
        public static void SaveSettings()
        {
            EditorPrefs.SetString(AE_DATABASE_PATH_KEY, _aeDatabasePath);
            EditorPrefs.SetString(KA_DATABASE_PATH_KEY, _kaDatabasePath);
            EditorPrefs.SetString(BOOTHLM_DATABASE_PATH_KEY, _boothlmDatabasePath);
            EditorPrefs.SetBool(AES_V2_USE_PREFS_PATH_KEY, _aeV2UsePrefsPath);
            EditorPrefs.SetBool(KA_USE_PREFS_PATH_KEY, _kaUsePrefsPath);
            EditorPrefs.SetBool(BOOTHLM_USE_PREFS_PATH_KEY, _boothlmUsePrefsPath);
        }

        /// <summary>
        /// AvatarExplorerデータベースを読み込み、更新する
        /// パスが無効な場合はエラーメッセージを表示し、パスをリセットする
        /// </summary>
        public static void LoadAEDatabase()
        {
            DebugLogger.Log($"LoadAEDatabase path: {_aeDatabasePath}");

            // データベースをクリア
            ClearAEDatabase();

            if (!string.IsNullOrEmpty(_aeDatabasePath))
            {
                try
                {
                    _aeDatabase = _aeV2UsePrefsPath
                        ? AEV2DatabaseHelper.LoadAEDatabaseFile(_aeDatabasePath, _aeV4TreatEmptyAsAll)
                        : AEDatabaseHelper.LoadAEDatabaseFile(_aeDatabasePath);
                }
                catch (AEV2DatabaseVersionMismatchException ex)
                {
                    DebugLogger.LogError(ex.Message);
                    OnAEDatabasePathChanged("");
                    return;
                }

                if (_aeDatabase == null)
                {
                    OnAEDatabasePathChanged("");
                    ShowErrorDialog(
                        LocalizationService.Instance.GetString("error_path_title"),
                        LocalizationService.Instance.GetString("error_ae_path_message")
                    );
                    return;
                }
            }

            UpdateViewModels();
        }

        /// <summary>
        /// KonoAssetデータベースを読み込み、更新する
        /// パスが無効な場合はエラーメッセージを表示し、パスをリセットする
        /// </summary>
        public static void LoadKADatabase()
        {
            DebugLogger.Log($"LoadKADatabase path: {_kaDatabasePath}");

            // データベースをクリア
            ClearKADatabase();

            if (!string.IsNullOrEmpty(_kaDatabasePath))
            {
                var metadataPath = Path.Combine(_kaDatabasePath, "metadata");
                if (!Directory.Exists(metadataPath))
                {
                    OnKADatabasePathChanged("");
                    ShowErrorDialog(
                        LocalizationService.Instance.GetString("error_path_title"),
                        LocalizationService.Instance.GetString("error_ka_path_message")
                    );
                    return;
                }

                var result = KADatabaseHelper.LoadKADatabaseFiles(metadataPath);
                _kaAvatarsDatabase = result.AvatarsDatabase;
                _kaWearablesDatabase = result.WearablesDatabase;
                _kaWorldObjectsDatabase = result.WorldObjectsDatabase;
                _kaOtherAssetsDatabase = result.OtherAssetsDatabase;
            }

            UpdateViewModels();
        }

        /// <summary>
        /// BOOTHLMデータベースを読み込み、更新する
        /// data.dbのパスは固定
        /// </summary>
        public static void LoadBOOTHLMDatabase()
        {
            // データベースをクリア
            ClearBOOTHLMDatabase();

            // 自動取得が有効なら毎回最新のpreferencesを読む
            if (_boothlmUsePrefsPath)
            {
                RefreshBOOTHLMDataPathFromPreferences();
            }

            // BOOTHLMデータパスが存在しない場合は読み込みをスキップ
            if (string.IsNullOrEmpty(_boothlmDatabasePath) || !Directory.Exists(_boothlmDatabasePath))
            {
                DebugLogger.Log($"Skip loading BOOTHLM items because data path is missing: '{_boothlmDatabasePath}'");
                UpdateViewModels();
                return;
            }

            // data.dbのパスは固定
            string dbPath = GetDefaultBOOTHLMDbFilePath();
            DebugLogger.Log($"LoadBOOTHLMDatabase path: {dbPath}");

            if (File.Exists(dbPath))
            {
                _boothlmDatabase = BOOTHLMDatabaseHelper.LoadBOOTHLMDatabase(dbPath);
            }
            
            UpdateViewModels();
        }

        private static void UpdateViewModels()
        {
            RebuildDatabaseCaches();
            if (
                _assetBrowserViewModel != null
                && _searchViewModel != null
                && _paginationViewModel != null
            )
            {
                _assetBrowserViewModel.UpdateDatabases(
                    GetAEDatabase(),
                    GetKAAvatarsDatabase(),
                    GetKAWearablesDatabase(),
                    GetKAWorldObjectsDatabase(),
                    GetKAOtherAssetsDatabase(),
                    GetBOOTHLMDatabase()
                );
                _searchViewModel.SetCurrentTab(_paginationViewModel.SelectedTab);
            }
        }

        private static void RebuildDatabaseCaches()
        {
            _unifiedKADatabase = null;
            ItemsByBoothId.Clear();
            ItemsByImagePath.Clear();
            ItemsByImageName.Clear();
            BOOTHLMItemsByRegisteredId.Clear();

            if (_kaAvatarsDatabase != null || _kaWearablesDatabase != null ||
                _kaWorldObjectsDatabase != null || _kaOtherAssetsDatabase != null)
            {
                _unifiedKADatabase = new UnifiedKonoAssetDatabase();
                if (_kaAvatarsDatabase != null) _unifiedKADatabase.Items.AddRange(_kaAvatarsDatabase.Data);
                if (_kaWearablesDatabase != null) _unifiedKADatabase.Items.AddRange(_kaWearablesDatabase.Data);
                if (_kaWorldObjectsDatabase != null) _unifiedKADatabase.Items.AddRange(_kaWorldObjectsDatabase.Data);
                if (_kaOtherAssetsDatabase != null) _unifiedKADatabase.Items.AddRange(_kaOtherAssetsDatabase.Data);
            }

            IndexItems(_aeDatabase?.Items);
            IndexItems(_unifiedKADatabase?.Items);
            IndexItems(_boothlmDatabase?.Items);

            if (_boothlmDatabase != null)
                foreach (var item in _boothlmDatabase.Items)
                    if (!string.IsNullOrEmpty(item.RegisteredId)) BOOTHLMItemsByRegisteredId[item.RegisteredId] = item;
        }

        private static void IndexItems<T>(IEnumerable<T>? items) where T : IDatabaseItem
        {
            if (items == null) return;
            foreach (var item in items)
            {
                int boothId = item.GetBoothId();
                if (boothId > 0 && !ItemsByBoothId.ContainsKey(boothId)) ItemsByBoothId[boothId] = item;

                string imagePath = item.GetImagePath();
                if (string.IsNullOrEmpty(imagePath)) continue;
                string normalized = NormalizeIndexPath(imagePath);
                if (!ItemsByImagePath.ContainsKey(normalized)) ItemsByImagePath[normalized] = item;
                string imageName = Path.GetFileNameWithoutExtension(imagePath);
                if (!string.IsNullOrEmpty(imageName) && !ItemsByImageName.ContainsKey(imageName)) ItemsByImageName[imageName] = item;
            }
        }

        private static string NormalizeIndexPath(string path)
        {
            if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return path;
            try { return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch { return path; }
        }

        public static IDatabaseItem? FindItemByBoothId(int boothId)
            => ItemsByBoothId.TryGetValue(boothId, out var item) ? item : null;

        public static IDatabaseItem? FindItemByImagePath(string path)
            => ItemsByImagePath.TryGetValue(NormalizeIndexPath(path), out var item) ? item : null;

        public static IDatabaseItem? FindItemByImageName(string namePart)
        {
            if (ItemsByImageName.TryGetValue(namePart, out var exact)) return exact;
            foreach (var pair in ItemsByImageName)
                if (pair.Key.IndexOf(namePart, StringComparison.OrdinalIgnoreCase) >= 0) return pair.Value;
            return null;
        }

        /// <summary>
        /// エラーダイアログを表示する
        /// </summary>
        /// <param name="title">ダイアログのタイトル</param>
        /// <param name="message">表示するメッセージ</param>
        private static void ShowErrorDialog(string title, string message)
        {
            EditorUtility.DisplayDialog(title, message, "OK");
        }

        public static void OnAEDatabasePathChanged(string path)
        {
            SetAEDatabasePath(path);
            _aeV2UsePrefsPath = false;
            EditorPrefs.SetBool(AES_V2_USE_PREFS_PATH_KEY, false);

            if (string.IsNullOrEmpty(path))
            {
                // パスが空の場合は、データベースをクリアして即座に更新
                ClearAEDatabase();

                if (
                    _assetBrowserViewModel != null
                    && _searchViewModel != null
                    && _paginationViewModel != null
                )
                {
                    _assetBrowserViewModel.UpdateDatabases(
                        null,
                        GetKAAvatarsDatabase(),
                        GetKAWearablesDatabase(),
                        GetKAWorldObjectsDatabase(),
                        GetKAOtherAssetsDatabase(),
                        GetBOOTHLMDatabase()
                    );
                    // SetCurrentTabは呼ばない
                }
            }
            else
            {
                LoadAEDatabase();
            }

            SaveSettings();
            OnPathChanged?.Invoke();
        }

        public static void OnKADatabasePathChanged(string path)
        {
            SetKADatabasePath(path);
            _kaUsePrefsPath = false;
            EditorPrefs.SetBool(KA_USE_PREFS_PATH_KEY, false);

            if (string.IsNullOrEmpty(path))
            {
                // パスが空の場合は、データベースをクリアして即座に更新
                ClearKADatabase();
                if (
                    _assetBrowserViewModel != null
                    && _searchViewModel != null
                    && _paginationViewModel != null
                )
                {
                    _assetBrowserViewModel.UpdateDatabases(GetAEDatabase(), null, null, null, null, GetBOOTHLMDatabase());
                    // SetCurrentTabは呼ばない
                }
            }
            else
            {
                LoadKADatabase();
            }

            SaveSettings();
            OnPathChanged?.Invoke();
        }

        public static void OnBOOTHLMDatabasePathChanged(string path)
        {
            SetBOOTHLMDatabasePath(path);
            _boothlmUsePrefsPath = false;
            EditorPrefs.SetBool(BOOTHLM_USE_PREFS_PATH_KEY, false);
            
            // パスが変わってもDBの再読み込みは不要（DBパスは固定だから）
            // ただし、GetItemPathの結果が変わるため、ビューの更新は必要
            // LoadBOOTHLMDatabaseを呼ぶことでUpdateDatabasesが走り、ビューが更新される
            LoadBOOTHLMDatabase();

            SaveSettings();
            OnPathChanged?.Invoke();
        }

        /// <summary>
        /// AvatarExplorerデータベースのパスを取得する
        /// </summary>
        /// <returns>データベースのパス</returns>
        public static string GetAEDatabasePath()
        {
            if (string.IsNullOrEmpty(_aeDatabasePath)) return string.Empty;
            if (!_aeDatabasePath.EndsWith("Datas")) return Path.GetFullPath(Path.Combine(_aeDatabasePath, "Datas"));
            return Path.GetFullPath(_aeDatabasePath);
        }

        /// <summary>
        /// AvatarExplorerのデータルートパスを取得する
        /// </summary>
        public static string GetAEDataRootPath() => _aeDataRootPath;

        /// <summary>
        /// Avatar Explorerのデータベースに保存されたパスを実ファイルパスへ解決する。
        /// </summary>
        /// <param name="path">データベースに保存されたパス</param>
        /// <returns>解決された実ファイルパス。解決できない場合は空文字列</returns>
        public static string ResolveAEPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;

            try
            {
                const string rootPrefix = "<root>";
                if (path.Equals(rootPrefix, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(rootPrefix + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(rootPrefix + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrEmpty(_aeDataRootPath)) return string.Empty;

                    var relativePath = path.Substring(rootPrefix.Length)
                        .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    return Path.GetFullPath(Path.Combine(_aeDataRootPath, relativePath));
                }

                const string databasePrefix = "Datas\\";
                if (path.StartsWith(databasePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return Path.GetFullPath(Path.Combine(GetAEDatabasePath(), path.Substring(databasePrefix.Length)));
                }

                return Path.GetFullPath(path);
            }
            catch
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// AvatarExplorerのデータルートパスを設定する
        /// </summary>
        public static void SetAEDataRootPath(string path) => _aeDataRootPath = path;

        /// <summary>
        /// KonoAssetデータベースのパスを取得する
        /// </summary>
        /// <returns>データベースのパス</returns>
        public static string GetKADatabasePath()
            => _kaDatabasePath;

        /// <summary>
        /// BOOTHLMデータベースのパス（データ保存先）を取得する
        /// </summary>
        /// <returns>データベースのパス</returns>
        public static string GetBOOTHLMDataPath()
            => _boothlmDatabasePath;

        /// <summary>
        /// BOOTHLM data.dbの標準配置パスを取得する
        /// </summary>
        public static string GetDefaultBOOTHLMDbFilePath()
        {
            string appDataPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appDataPath, "pm.booth.library-manager", "data.db");
        }

        /// <summary>
        /// KonoAsset preference.json の標準パスを取得する
        /// </summary>
        public static string GetKAPreferenceFilePath()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "dev.konoasset.app", "preference.json");
        }

        /// <summary>
        /// preference.jsonからKonoAssetデータ保存先を読み取り反映する
        /// </summary>
        public static void RefreshKADatabasePathFromPreference()
        {
            var prefPath = GetKAPreferenceFilePath();
            if (!File.Exists(prefPath))
            {
                SetKADatabasePath("");
                return;
            }

            try
            {
                var json = File.ReadAllText(prefPath);
                var pref = JsonUtility.FromJson<KAPreferenceRoot>(json);
                var detected = pref?.data?.dataDirPath;
                if (!string.IsNullOrEmpty(detected))
                {
                    SetKADatabasePath(detected!);
                }
                else
                {
                    SetKADatabasePath("");
                }
            }
            catch (Exception ex)
            {
                DebugLogger.LogError($"Failed to read KA preference: {ex.Message}");
                SetKADatabasePath("");
            }
        }

        public static bool IsKAPreferencesAutoLoadEnabled()
            => _kaUsePrefsPath;

        public static void SetKAPreferencesAutoLoadEnabled(bool enabled)
        {
            _kaUsePrefsPath = enabled;
            EditorPrefs.SetBool(KA_USE_PREFS_PATH_KEY, enabled);

            if (enabled)
            {
                RefreshKADatabasePathFromPreference();
                LoadKADatabase();
            }
            else
            {
                SetKADatabasePath("");
                ClearKADatabase();
                UpdateViewModels();
            }

            SaveSettings();
            OnPathChanged?.Invoke();
        }

        /// <summary>
        /// preferences(data.db)からBOOTHLMデータ保存先を読み取り反映する
        /// </summary>
        public static void RefreshBOOTHLMDataPathFromPreferences()
        {
            var dbPath = GetDefaultBOOTHLMDbFilePath();
            var detected = BOOTHLMDatabaseHelper.GetItemDirectoryPathFromPreferences(dbPath);
            if (!string.IsNullOrEmpty(detected))
            {
                SetBOOTHLMDatabasePath(detected!);
            }
            else
            {
                SetBOOTHLMDatabasePath("");
            }
        }

        public static bool IsBOOTHLMPreferencesAutoLoadEnabled()
            => _boothlmUsePrefsPath;

        public static void SetBOOTHLMPreferencesAutoLoadEnabled(bool enabled)
        {
            _boothlmUsePrefsPath = enabled;
            EditorPrefs.SetBool(BOOTHLM_USE_PREFS_PATH_KEY, enabled);

            if (enabled)
            {
                RefreshBOOTHLMDataPathFromPreferences();
                LoadBOOTHLMDatabase();
            }
            else
            {
                SetBOOTHLMDatabasePath("");
                ClearBOOTHLMDatabase();
                UpdateViewModels();
            }

            SaveSettings();
            OnPathChanged?.Invoke();
        }

        public static string GetDefaultAEv2DatabasePath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Avatar Explorer V2", "database");
        }

        public static string GetAEv2SettingsFilePath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Avatar Explorer V2", "settings", "runtimeSettings.json");
        }

        public static void RefreshAEv2PathsFromSettings()
        {
            _aeV4TreatEmptyAsAll = false;
            var dbDirPath = GetDefaultAEv2DatabasePath();
            var dbFilePath = Path.Combine(dbDirPath, "items.json");

            if (File.Exists(dbFilePath))
            {
                SetAEDatabasePath(dbDirPath);
            
                var settingsPath = GetAEv2SettingsFilePath();
                if (File.Exists(settingsPath))
                {
                    try
                    {
                        var json = File.ReadAllText(settingsPath);
                        var settings = JsonUtility.FromJson<AERuntimeSettings>(json);
                        _aeV4TreatEmptyAsAll = settings?.TreatEmptySupportedAvatarAsNone == false;
                        var dataRootDirectory = settings?.DataRootDirectory;
                        if (dataRootDirectory != null && dataRootDirectory.Length > 0)
                        {
                            SetAEDataRootPath(dataRootDirectory);
                        }
                    }
                    catch (Exception ex)
                    {
                        DebugLogger.LogWarning($"Failed to load AEv2 runtime settings: {ex.Message}");
                    }
                }
            }
            else
            {
                SetAEDatabasePath("");
                SetAEDataRootPath("");
            }
        }

        public static bool IsAEv2PreferencesAutoLoadEnabled() => _aeV2UsePrefsPath;

        public static void SetAEv2PreferencesAutoLoadEnabled(bool enabled)
        {
            _aeV2UsePrefsPath = enabled;
            EditorPrefs.SetBool(AES_V2_USE_PREFS_PATH_KEY, enabled);

            if (enabled)
            {
                RefreshAEv2PathsFromSettings();
                LoadAEDatabase();
            }
            else
            {
                SetAEDatabasePath("");
                SetAEDataRootPath(""); // Clear root path too
                ClearAEDatabase();
                UpdateViewModels();
            }

            SaveSettings();
            OnPathChanged?.Invoke();
        }

        [Serializable]
        private class AERuntimeSettings
        {
            public string DataRootDirectory = "";
            public bool TreatEmptySupportedAvatarAsNone = false;
        }

        /// <summary>
        /// AvatarExplorerデータベースのパスを設定する
        /// </summary>
        /// <param name="path">設定するパス</param>
        public static void SetAEDatabasePath(string path)
            => _aeDatabasePath = path;

        /// <summary>
        /// KonoAssetデータベースのパスを設定する
        /// </summary>
        /// <param name="path">設定するパス</param>
        public static void SetKADatabasePath(string path)
            => _kaDatabasePath = path;

        /// <summary>
        /// BOOTHLMデータベースのパス（データ保存先）を設定する
        /// </summary>
        /// <param name="path">設定するパス</param>
        public static void SetBOOTHLMDatabasePath(string path)
            => _boothlmDatabasePath = path;

        /// <summary>
        /// AvatarExplorerデータベースを取得する
        /// </summary>
        /// <returns>データベース（存在しない場合はnull）</returns>
        public static AvatarExplorerDatabase? GetAEDatabase()
            => _aeDatabase;

        /// <summary>
        /// KonoAssetアバターデータベースを取得する
        /// </summary>
        /// <returns>データベース（存在しない場合はnull）</returns>
        public static KonoAssetAvatarsDatabase? GetKAAvatarsDatabase()
            => _kaAvatarsDatabase;

        /// <summary>
        /// KonoAssetウェアラブルデータベースを取得する
        /// </summary>
        /// <returns>データベース（存在しない場合はnull）</returns>
        public static KonoAssetWearablesDatabase? GetKAWearablesDatabase()
            => _kaWearablesDatabase;

        /// <summary>
        /// KonoAssetワールドオブジェクトデータベースを取得する
        /// </summary>
        /// <returns>データベース（存在しない場合はnull）</returns>
        public static KonoAssetWorldObjectsDatabase? GetKAWorldObjectsDatabase()
            => _kaWorldObjectsDatabase;

        /// <summary>
        /// KonoAssetその他アセットデータベースを取得する
        /// </summary>
        /// <returns>データベース（存在しない場合はnull）</returns>
        public static KonoAssetOtherAssetsDatabase? GetKAOtherAssetsDatabase()
            => _kaOtherAssetsDatabase;

        /// <summary>
        /// 全てのKonoAssetデータベースを統合して取得する
        /// </summary>
        /// <returns>統合データベース（全てのデータベースが存在しない場合はnull）</returns>
        public static UnifiedKonoAssetDatabase? GetKADatabase()
        {
            return _unifiedKADatabase;
        }

        /// <summary>
        /// BOOTHLMデータベースを取得する
        /// </summary>
        /// <returns>データベース（存在しない場合はnull）</returns>
        public static BOOTHLMDatabase? GetBOOTHLMDatabase()
            => _boothlmDatabase;

        public static List<BOOTHLMList> GetBOOTHLMLists()
        {
            return GetBOOTHLMDatabase()?.Lists ?? new List<BOOTHLMList>();
        }

        public static List<BOOTHLMItem> GetItemsForBOOTHLMList(BOOTHLMList list)
        {
            var ids = BOOTHLMDatabaseHelper.GetListItemRegisteredIds(list);
            var database = GetBOOTHLMDatabase();
            if (database == null) return new List<BOOTHLMItem>();

            // IDリストに含まれるアイテムを抽出
            var result = new List<BOOTHLMItem>(ids.Count);
            foreach (string id in ids)
                if (BOOTHLMItemsByRegisteredId.TryGetValue(id, out var item)) result.Add(item);
            return result;
        }

        public static (int TotalCount, List<BOOTHLMItem> PreviewItems) GetPreviewItemsForBOOTHLMList(BOOTHLMList list, int count = 5)
        {
            // 全IDを取得して総数を把握
            var allIds = BOOTHLMDatabaseHelper.GetListItemRegisteredIds(list);
            int totalCount = allIds.Count;
            
            // プレビュー用に指定数だけ取得
            var previewIds = allIds.Take(count).ToList();
            
            var database = GetBOOTHLMDatabase();
            if (database == null) return (0, new List<BOOTHLMItem>());

            // IDリストに含まれるアイテムを抽出
            var orderedItems = new List<BOOTHLMItem>(previewIds.Count);
            foreach (var id in previewIds)
            {
                if (BOOTHLMItemsByRegisteredId.TryGetValue(id, out var item)) orderedItems.Add(item);
            }
            
            return (totalCount, orderedItems);
        }


        /// <summary>
        /// AvatarExplorerデータベースをクリアする
        /// </summary>
        public static void ClearAEDatabase()
        {
            _aeDatabase = null;
            RebuildDatabaseCaches();
        }

        /// <summary>
        /// KonoAssetデータベースをクリアする
        /// </summary>
        public static void ClearKADatabase()
        {
            _kaAvatarsDatabase = null;
            _kaWearablesDatabase = null;
            _kaWorldObjectsDatabase = null;
            _kaOtherAssetsDatabase = null;
            RebuildDatabaseCaches();
        }

        /// <summary>
        /// BOOTHLMデータベースをクリアする
        /// </summary>
        public static void ClearBOOTHLMDatabase()
        {
            _boothlmDatabase = null;
            RebuildDatabaseCaches();
        }
    }
}
