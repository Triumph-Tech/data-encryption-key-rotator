using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Profiles;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json;

using RockSamples;

namespace DataEncryptionKeyRotator.Tests
{
    /// <summary>
    /// Compares the tool with values made by real Rock releases. Every sample file in <c>test-data</c> is tested.
    /// </summary>
    [TestClass]
    public class RockSampleTests
    {
        private static readonly string _folder = Path.Combine( AppDomain.CurrentDomain.BaseDirectory, "test-data" );

        public static IEnumerable<object[]> Releases => Directory
            .GetFiles( _folder, "encryption.json", SearchOption.AllDirectories )
            .Select( path => new object[] { path.Substring( _folder.Length + 1 ) } );

        /// <summary>
        /// Purpose-specific encryption arrived in 17.11.0, 18.7.0 and 19.7.0.
        /// </summary>
        public static IEnumerable<object[]> ReleasesWithPurpose => Releases.Where( r => !new[] { "18.1.0", "18.2.4", "18.3.5", "18.4.1", "18.5.0", "18.6.0", "19.1.8", "19.2.0", "19.3.4", "19.4.4", "19.5.0", "19.6.0" }.Contains( Path.GetFileName( Path.GetDirectoryName( ( string ) r[0] ) ) ) );

        [TestMethod]
        public void SampleFiles_IncludeEverySupportedRelease()
        {
            CollectionAssert.AreEquivalent( Profile.SupportedReleases.Select( r => $@"v{r.Split( '.' )[0]}\{r}\encryption.json" ).ToArray(), Releases.Select( r => r[0] ).ToArray() );
        }

        [TestMethod]
        [DynamicData( nameof( Releases ) )]
        public void Normal_ReadsWhatRockWrote( string release )
        {
            ForEach( release, k => k.Normal, ( key, sample ) =>
            {
                Assert.IsTrue( NormalEncryption.TryDecrypt( sample.Encrypted, key, out var plainBytes, out var format ), sample.Name );
                Assert.AreEqual( sample.Format, format, sample.Name );
                CollectionAssert.AreEqual( Encoding.UTF8.GetBytes( sample.Text ), plainBytes, sample.Name );
            } );
        }

        [TestMethod]
        [DynamicData( nameof( Releases ) )]
        public void Normal_WritesExactlyWhatRockWrote( string release )
        {
            ForEach( release, k => k.Normal, ( key, sample ) =>
            {
                var stored = NormalEncryption.EncryptWithIv( Encoding.UTF8.GetBytes( sample.Text ), key.EncryptionKey, sample.Format, Convert.FromBase64String( sample.Iv ) );

                Assert.AreEqual( sample.Encrypted, Convert.ToBase64String( stored ), sample.Name );
            } );
        }

        [TestMethod]
        [DynamicData( nameof( Releases ) )]
        public void Normal_NeverWritesAV1ValueEndingInV2( string release )
        {
            var keySamples = Load( release ).Keys[0];
            var key = new RockKey( keySamples.Key );
            var sample = keySamples.Normal.Single( s => s.Name == "stored bytes end in V2" );
            var plainBytes = Encoding.UTF8.GetBytes( sample.Text );
            var goodIv = new byte[16];
            var ivs = new Queue<byte[]>( new[] { Convert.FromBase64String( sample.Iv ), goodIv } );

            var encrypted = NormalEncryption.Encrypt( plainBytes, key.EncryptionKey, EncryptionFormat.V1, ivs.Dequeue );

            Assert.AreEqual( Convert.ToBase64String( NormalEncryption.EncryptWithIv( plainBytes, key.EncryptionKey, EncryptionFormat.V1, goodIv ) ), encrypted );
        }

        [TestMethod]
        [DynamicData( nameof( ReleasesWithPurpose ) )]
        public void Purpose_ReadsWhatRockWrote( string release )
        {
            ForEach( release, k => k.ForPurpose, ( key, sample ) =>
            {
                Assert.IsTrue( PurposeEncryption.TryDecrypt( sample.Encrypted, key, sample.Purpose, out var plainBytes, out var format ), sample.Name );
                Assert.AreEqual( sample.Format, format, sample.Name );
                CollectionAssert.AreEqual( Encoding.UTF8.GetBytes( sample.Text ), plainBytes, sample.Name );
            } );
        }

        [TestMethod]
        [DynamicData( nameof( ReleasesWithPurpose ) )]
        public void Purpose_WritesExactlyWhatRockWrote( string release )
        {
            ForEach( release, k => k.ForPurpose, ( key, sample ) =>
            {
                var encrypted = PurposeEncryption.Encrypt( Encoding.UTF8.GetBytes( sample.Text ), key, sample.Purpose, sample.Format, () => Convert.FromBase64String( sample.Iv ) );

                Assert.AreEqual( sample.Encrypted, encrypted, sample.Name );
            } );
        }

        [TestMethod]
        [DynamicData( nameof( ReleasesWithPurpose ) )]
        public void Purpose_RejectsAnotherKeyOrPurpose( string release )
        {
            var otherKey = new RockKey( "another made-up key" );

            ForEach( release, k => k.ForPurpose, ( key, sample ) =>
            {
                Assert.IsFalse( PurposeEncryption.TryDecrypt( sample.Encrypted, otherKey, sample.Purpose, out _, out _ ), sample.Name );
                Assert.IsFalse( PurposeEncryption.TryDecrypt( sample.Encrypted, key, "Another.Purpose", out _, out _ ), sample.Name );
            } );
        }

        [TestMethod]
        [DynamicData( nameof( Releases ) )]
        public void IdKeys_MatchRockInBothDirections( string release )
        {
            ForEach( release, k => k.IdKeys, ( key, sample ) =>
            {
                Assert.AreEqual( sample.IdKey, key.GetIdKey( sample.Id ) );
                Assert.IsTrue( key.TryGetId( sample.IdKey, out var id ) );
                Assert.AreEqual( sample.Id, id );
            } );
        }

        [TestMethod]
        [DynamicData( nameof( Releases ) )]
        public void Damaged_IsRejectedWithEveryKey( string release )
        {
            var file = Load( release );

            Assert.AreNotEqual( 0, file.Damaged.Count );

            foreach ( var key in file.Keys.Select( k => new RockKey( k.Key ) ) )
            {
                foreach ( var sample in file.Damaged )
                {
                    Assert.IsFalse( NormalEncryption.TryDecrypt( sample.Encrypted, key, out _, out _ ), sample.Name );
                }
            }
        }

        private static void ForEach<T>( string release, Func<KeySamples, List<T>> getSamples, Action<RockKey, T> test )
        {
            foreach ( var keySamples in Load( release ).Keys )
            {
                var key = new RockKey( keySamples.Key );
                var samples = getSamples( keySamples );

                Assert.AreNotEqual( 0, samples.Count, "The sample file has nothing to test." );
                samples.ForEach( s => test( key, s ) );
            }
        }

        private static SampleFile Load( string release ) => JsonConvert.DeserializeObject<SampleFile>( File.ReadAllText( Path.Combine( _folder, release ) ) );
    }
}
