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
            var newest = Regex.Match( Read( "CHANGELOG.md" ).Replace( "\r\n", "\n" ), @"^\*\*Supported Rock versions:\*\*\n\n((?:\* .+\n)+)", RegexOptions.Multiline ).Groups[1].Value;
            var expected = Profile.SupportedReleases.GroupBy( r => r.Split( '.' )[0] ).Select( g => $"* v{g.Key}: {string.Join( ", ", g )}\n" );

            Assert.AreEqual( string.Concat( expected ), newest );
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
