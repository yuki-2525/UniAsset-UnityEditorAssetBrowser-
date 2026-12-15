// Copyright (c) 2026 sakurayuki

using System;
using System.IO;
using NUnit.Framework;
using UnityEditorAssetBrowser.Helper;
using UnityEditorAssetBrowser.Models;
using UnityEditorAssetBrowser.Services;

namespace UnityEditorAssetBrowser.Tests
{
    public class AEV2DatabaseTests
    {
        private string _directory;

        [SetUp]
        public void SetUp()
        {
            _directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_directory, true);

        private void WriteDatabase(string name, int version, string items = "")
        {
            File.WriteAllText(Path.Combine(_directory, name),
                $@"{{""Version"":{version},""Items"":[{items}]}}");
        }

        [TestCase(true)]
        [TestCase(false)]
        public void V4UsesLegacySettingBeforeResolvingReferences(bool treatEmptyAsAll)
        {
            WriteDatabase("items.json", 4, @"{""SupportedAvatars"":[]},
                {""SupportedAvatars"":[""item:missing""]}");
            var items = AEV2DatabaseHelper.LoadAEDatabaseFile(_directory, treatEmptyAsAll).Items;
            Assert.AreEqual(treatEmptyAsAll, items[0].SupportsAllAvatars);
            Assert.IsFalse(items[1].SupportsAllAvatars);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void V5UsesPerItemFlagsAndKeepsExplicitAvatars(bool treatEmptyAsAll)
        {
            WriteDatabase("items.json", 5, @"{""SupportsAllAvatars"":true,""SupportedAvatars"":[]},
                {""SupportsAllAvatars"":false,""SupportedAvatars"":[]},
                {""SupportedAvatars"":[""item:a""]},
                {""Id"":""a"",""Title"":""Alice""}");
            var db = AEV2DatabaseHelper.LoadAEDatabaseFile(_directory, treatEmptyAsAll);
            var search = new ItemSearchService(db);
            var criteria = new SearchCriteria { ShowAdvancedSearch = true, SupportedAvatarsSearch = "Alice" };
            Assert.IsTrue(db.Items[0].SupportsAllAvatars);
            Assert.IsFalse(db.Items[1].SupportsAllAvatars);
            Assert.IsFalse(db.Items[2].SupportsAllAvatars);
            Assert.IsTrue(search.IsItemMatchSearch(db.Items[0], criteria, 1));
            Assert.IsFalse(search.IsItemMatchSearch(db.Items[1], criteria, 1));
            Assert.IsTrue(search.IsItemMatchSearch(db.Items[2], criteria, 1));
            criteria.SupportedAvatarsSearch = "Alice Bob";
            Assert.IsTrue(search.IsItemMatchSearch(db.Items[0], criteria, 1));
            Assert.IsFalse(search.IsItemMatchSearch(db.Items[2], criteria, 1));
            criteria.SupportedAvatarsSearch = "-Bob";
            Assert.IsFalse(search.IsItemMatchSearch(db.Items[0], criteria, 1));
            Assert.IsTrue(search.IsItemMatchSearch(db.Items[2], criteria, 1));
            criteria.SupportedAvatarsSearch = "";
            criteria.SearchQuery = "Bob";
            Assert.IsFalse(search.IsItemMatchSearch(db.Items[0], criteria, 1));
        }

        [TestCase("items.json", 3, "4, 5")]
        [TestCase("items.json", 6, "4, 5")]
        [TestCase("commonAvatars.json", 5, "1")]
        [TestCase("tempAvatars.json", 5, "0")]
        public void RejectsUnsupportedVersionsPerFile(string name, int version, string expected)
        {
            WriteDatabase("items.json", 5);
            WriteDatabase(name, version);
            var ex = Assert.Throws<AEV2DatabaseVersionMismatchException>(
                () => AEV2DatabaseHelper.LoadAEDatabaseFile(_directory));
            StringAssert.Contains($"UniAssetの対応バージョン: {expected}\n", ex.Message);
        }
    }
}
