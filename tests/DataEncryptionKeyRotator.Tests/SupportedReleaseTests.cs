using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using DataEncryptionKeyRotator.Profiles;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataEncryptionKeyRotator.Tests
{
    [TestClass]
    public class SupportedReleaseTests
    {
        [TestMethod]
        public void Changelog_NewestVersionListsEverySupportedRelease()
        {
            var newest = Regex.Match( Read( "CHANGELOG.md" ), @"^\*\*Supported Rock versions:\*\* (.+?)\r?$", RegexOptions.Multiline ).Groups[1].Value;

            Assert.AreEqual( string.Join( ", ", Profile.SupportedReleases ), newest );
        }

        [TestMethod]
        public void Readme_ListsEverySupportedRelease()
        {
            var listed = Regex.Matches( Read( "README.md" ), @"^\| (\d+\.\d+\.\d+) \|", RegexOptions.Multiline ).Cast<Match>().Select( m => m.Groups[1].Value ).ToArray();

            CollectionAssert.AreEqual( Profile.SupportedReleases.ToArray(), listed );
        }

        private static string Read( string name ) => File.ReadAllText( Path.Combine( AppDomain.CurrentDomain.BaseDirectory, name ) );
    }
}
