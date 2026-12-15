// Copyright (c) 2025-2026 sakurayuki
// This code is borrowed from AETools(https://github.com/puk06/AE-Tools)
// AETools is licensed under the MIT License. https://github.com/puk06/AE-Tools/blob/master/LICENSE.txt

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditorAssetBrowser.Models;
using UnityEditorAssetBrowser.Services;

namespace UnityEditorAssetBrowser.Helper
{
    /// <summary>
    /// AEデータベースのバージョンが対応範囲外であることを表す例外
    /// </summary>
    public sealed class AEV2DatabaseVersionMismatchException : Exception
    {
        public AEV2DatabaseVersionMismatchException(int? databaseVersion, int supportedVersion)
            : this(databaseVersion, new[] { supportedVersion })
        {
        }

        internal AEV2DatabaseVersionMismatchException(int? databaseVersion, int[] supportedVersions)
            : base(CreateMessage(databaseVersion, supportedVersions))
        {
        }

        private static string CreateMessage(int? databaseVersion, int[] supportedVersions)
            => $"Avatar Explorer V2のデータベースバージョンが一致しません。\n\n"
                + $"データベースのバージョン: {databaseVersion?.ToString() ?? "不明"}\n"
                + $"UniAssetの対応バージョン: {string.Join(", ", supportedVersions)}\n\n"
                + "Avatar ExplorerとUniAssetを最新版にアップデートしてください。";
    }

    /// <summary>
    /// AvatarExplorer V2のデータベース読み込みを支援するヘルパークラス
    /// </summary>
    public static class AEV2DatabaseHelper
    {
        private const int LegacyItemsVersion = 4;
        private const int CurrentItemsVersion = 5;
        private const int SupportedCommonAvatarVersion = 1;
        private const int SupportedTempAvatarVersion = 0;
        private const int ItemTypeMigrationOffset = 1;

        private const string ItemPrefix = "item:";
        private const string TempAvatarPrefix = "tempavatar:";
        private const string CommonAvatarPrefix = "commonavatar:";

        public static AvatarExplorerDatabase? LoadAEDatabaseFile(string path)
            => LoadAEDatabaseFile(path, treatEmptyAsAllV4: false);

        /// <summary>
        /// AvatarExplorer V2のデータベースファイルを読み込む
        /// </summary>
        /// <param name="path">データベースディレクトリ</param>
        /// <param name="treatEmptyAsAllV4">v4で対応リストが空のときに全アバター対応とするか</param>
        /// <returns>読み込んだデータベース。読み込みに失敗した場合はnull</returns>
        public static AvatarExplorerDatabase? LoadAEDatabaseFile(string path, bool treatEmptyAsAllV4)
        {
            DebugLogger.Log($"Starting to load AE database from: {path}");

            try
            {
                if (!Directory.Exists(path))
                {
                    DebugLogger.LogWarning($"AE database path is not a valid directory: {path}");
                    return null;
                }

                var dataDir = path;
                var itemsPath = Path.Combine(dataDir, "items.json");
                if (!File.Exists(itemsPath))
                {
                    DebugLogger.LogWarning($"AEV2 database file (items.json) not found in directory: {path}");
                    return null;
                }

                var settings = new JsonSerializerSettings
                {
                    Converters = new List<JsonConverter> { new CustomDateTimeConverter() },
                };

                var v2Database = ReadVersionedDatabase<AvatarExplorerV2Database>(
                    itemsPath,
                    settings,
                    LegacyItemsVersion, CurrentItemsVersion
                );

                var commonAvatarDefinitions = LoadCommonAvatarDefinitions(
                    Path.Combine(dataDir, "commonAvatars.json"),
                    settings
                );
                var tempAvatarDefinitions = LoadTempAvatarDefinitions(
                    Path.Combine(dataDir, "tempAvatars.json"),
                    settings
                );

                var v2Items = (v2Database.Items ?? new List<AvatarExplorerV2Item>()).ToArray();
                var itemsById = v2Items
                    .Where(x => !string.IsNullOrEmpty(x.Id))
                    .GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
                var tempAvatarsById = tempAvatarDefinitions
                    .Where(x => !string.IsNullOrEmpty(x.Id))
                    .GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
                var commonAvatarsById = commonAvatarDefinitions
                    .Where(x => !string.IsNullOrEmpty(x.Id))
                    .GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
                DebugLogger.Log($"Loaded {v2Items.Length} items from AEV2 database.");

                foreach (var item in v2Items)
                {
                    // Avatar Explorer V2のマイグレーション後のTypeは1始まりだが、
                    // UniAsset側のカテゴリ enum は0始まりのため正規化する。
                    item.Category ??= new AvatarExplorerV2Category();
                    item.Category.Type = NormalizeItemType(item.Category.Type);
                    // 解決できない参照を「指定なし」と誤判定しないよう、IDを名前に変換する前に判定する。
                    if (v2Database.Version == LegacyItemsVersion)
                        item.SupportsAllAvatars = treatEmptyAsAllV4 && (item.SupportedAvatars?.Length ?? 0) == 0;

                    item.SupportedAvatars = MergeSupportedAvatarsWithCommon(
                        item.SupportedAvatars ?? Array.Empty<string>(),
                        itemsById,
                        commonAvatarsById,
                        tempAvatarsById
                    );
                }

                return new AvatarExplorerDatabase(v2Items.Select(x => x.ToBaseModel()).ToArray());
            }
            catch (AEV2DatabaseVersionMismatchException)
            {
                throw;
            }
            catch (Exception ex)
            {
                DebugLogger.LogError($"Failed to load AE database: {ex.Message}");
                return null;
            }
        }

        private static int NormalizeItemType(int type)
            => type > 0 ? type - ItemTypeMigrationOffset : 0;

        private static T ReadVersionedDatabase<T>(
            string filePath,
            JsonSerializerSettings settings,
            params int[] supportedVersions
        ) where T : class
        {
            var root = JToken.Parse(File.ReadAllText(filePath)) as JObject;
            if (root == null || root["Items"] is not JArray)
                throw new AEV2DatabaseVersionMismatchException(null, supportedVersions);

            var versionToken = root["Version"];
            int? databaseVersion = versionToken != null && versionToken.Type == JTokenType.Integer
                ? versionToken.Value<int>()
                : null;
            if (!databaseVersion.HasValue || !supportedVersions.Contains(databaseVersion.Value))
                throw new AEV2DatabaseVersionMismatchException(databaseVersion, supportedVersions);

            var database = root.ToObject<T>(JsonSerializer.Create(settings));
            if (database == null)
                throw new AEV2DatabaseVersionMismatchException(databaseVersion, supportedVersions);

            return database;
        }

        private static string[] ConvertSupportedAvatarIds(
            string[] supportedAvatarReferences,
            IReadOnlyDictionary<string, AvatarExplorerV2Item> items,
            IReadOnlyDictionary<string, TempAvatarV2Definition> tempAvatars
        )
        {
            var supportedAvatarNames = new List<string>();

            foreach (var avatarReference in supportedAvatarReferences)
            {
                if (TryGetAvatarTitle(items, tempAvatars, avatarReference, out var title))
                    supportedAvatarNames.Add(title);
            }

            return supportedAvatarNames.ToArray();
        }

        private static bool TryGetAvatarTitle(
            IReadOnlyDictionary<string, AvatarExplorerV2Item> items,
            IReadOnlyDictionary<string, TempAvatarV2Definition> tempAvatars,
            string avatarReference,
            out string title
        )
        {
            title = "";

            if (avatarReference.StartsWith(TempAvatarPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var tempId = avatarReference[TempAvatarPrefix.Length..];
                if (tempAvatars.TryGetValue(tempId, out var tempData) && !string.IsNullOrEmpty(tempData.AvatarName))
                {
                    title = tempData.AvatarName;
                    return true;
                }

                return false;
            }

            if (!avatarReference.StartsWith(ItemPrefix, StringComparison.OrdinalIgnoreCase))
                return false;

            var itemId = avatarReference[ItemPrefix.Length..];
            if (items.TryGetValue(itemId, out var avatarData) && !string.IsNullOrEmpty(avatarData.Title))
            {
                title = avatarData.Title;
                return true;
            }

            return false;
        }

        private static string[] MergeSupportedAvatarsWithCommon(
            string[] supportedAvatars,
            IReadOnlyDictionary<string, AvatarExplorerV2Item> items,
            IReadOnlyDictionary<string, CommonAvatarV2Definition> commonDefinitions,
            IReadOnlyDictionary<string, TempAvatarV2Definition> tempAvatars
        )
        {
            if (commonDefinitions.Count == 0)
                return ConvertSupportedAvatarIds(supportedAvatars, items, tempAvatars);

            var merged = new List<string>();
            var emittedCommonAvatarIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var avatarReference in supportedAvatars)
            {
                if (avatarReference.StartsWith(CommonAvatarPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    var commonAvatarId = avatarReference[CommonAvatarPrefix.Length..];
                    if (!emittedCommonAvatarIds.Add(commonAvatarId))
                        continue;

                    if (!commonDefinitions.TryGetValue(commonAvatarId, out var definition) ||
                        definition.Avatars == null || definition.Avatars.Count == 0)
                        continue;

                    var titles = new List<string>();
                    foreach (var avatarId in definition.Avatars)
                    {
                        if (TryGetAvatarTitle(items, tempAvatars, avatarId, out var title))
                            titles.Add(title);
                    }

                    if (titles.Count > 0)
                        merged.Add($"{definition.Name}({string.Join(",", titles)})");

                    continue;
                }

                if (TryGetAvatarTitle(items, tempAvatars, avatarReference, out var avatarTitle))
                    merged.Add(avatarTitle);
            }

            return merged.ToArray();
        }

        private static IReadOnlyList<TempAvatarV2Definition> LoadTempAvatarDefinitions(
            string tempAvatarPath,
            JsonSerializerSettings settings
        )
        {
            if (!File.Exists(tempAvatarPath))
            {
                DebugLogger.Log("tempAvatars.json not found. Skipping temp avatar resolution.");
                return Array.Empty<TempAvatarV2Definition>();
            }

            var database = ReadVersionedDatabase<TempAvatarV2Database>(
                tempAvatarPath,
                settings,
                SupportedTempAvatarVersion
            );
            return database.Items ?? new List<TempAvatarV2Definition>();
        }

        private static IReadOnlyList<CommonAvatarV2Definition> LoadCommonAvatarDefinitions(
            string commonAvatarPath,
            JsonSerializerSettings settings
        )
        {
            if (!File.Exists(commonAvatarPath))
            {
                DebugLogger.Log("commonAvatars.json not found. Skipping Common Avatar aggregation.");
                return Array.Empty<CommonAvatarV2Definition>();
            }

            var database = ReadVersionedDatabase<CommonAvatarV2Database>(
                commonAvatarPath,
                settings,
                SupportedCommonAvatarVersion
            );
            return database.Items ?? new List<CommonAvatarV2Definition>();
        }
    }
}
