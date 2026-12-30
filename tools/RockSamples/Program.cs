using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

using DataEncryptionKeyRotator.Conversion;
using DataEncryptionKeyRotator.Crypto;

using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace RockSamples
{
    /// <summary>
    /// Compares the tool's encryption with a real Rock release. Uses only made-up keys, and never needs a database.
    /// </summary>
    internal static class Program
    {
        private const string SampleFileName = "encryption.json";

        private const string ResultFileName = "rock-reads-tool.json";

        private const string SignaturePurpose = "Rock.Blocks.Event.RegistrationEntry.SignedDocumentData";

        private const string MatrixPurpose = "Rock.Field.Types.MatrixFieldType.AttributeMatrixKey";

        private const int RandomCheckCount = 2000;

        private const int NoteCheckCount = 1000;

        private const int HighestMentionId = 50;

        // Only ASCII in the file, so characters such as a byte order mark stay visible.
        private static readonly JsonSerializerSettings _json = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            StringEscapeHandling = StringEscapeHandling.EscapeNonAscii,
            ContractResolver = new CamelCasePropertyNamesContractResolver()
        };

        private const string EndsInV2 = "stored bytes end in V2";

        private const int HeaderLength = sizeof( int ) + 16;

        private static readonly (string Name, string Text)[] _texts =
        {
            ("one character", "x"),
            ("one byte less than a block", new string( 'a', 15 )),
            ("exactly one block", new string( 'b', 16 )),
            ("one byte more than a block", new string( 'c', 17 )),
            ("looks like an SSN", "000-12-3456"),
            ("accents and other alphabets", "Zo\u00eb \u0416\u0443\u043a \u6771\u4eac \u0645\u0631\u062d\u0628\u0627"),
            ("emoji", "\ud83d\ude4f\ud83c\udffd"),
            ("only spaces", "   "),
            ("spaces around it", "  padded  "),
            ("several lines", "first\r\nsecond\n\tthird"),
            ("starts with a byte order mark", "\ufeffmarked"),
            ("contains a null character", "a\0b"),
            ("JSON", "{\"token\":\"a+b/c==\",\"quote\":\"\\\"\"}"),
            ("long", string.Concat( Enumerable.Range( 0, 1500 ).Select( i => $"{i}," ) ))
        };

        private static readonly int[] _ids = { 0, 1, 2, 9, 10, 99, 100, 12345, 1000000, int.MaxValue - 1, int.MaxValue };

        private static int Main( string[] args )
        {
            if ( args.Length != 3 || ( args[0] != "create" && args[0] != "check" ) )
            {
                Console.Error.WriteLine( "RockSamples create <Rock bin folder> <release folder>   Has Rock make the sample file" );
                Console.Error.WriteLine( "RockSamples check  <Rock bin folder> <release folder>   Has Rock read what the tool makes" );
                return 2;
            }

            var binPath = Path.GetFullPath( args[1] );
            var folder = Path.GetFullPath( args[2] );
            var version = FileVersionInfo.GetVersionInfo( Path.Combine( binPath, "Rock.Version.dll" ) ).FileVersion;

            if ( Path.GetFileName( folder.TrimEnd( '\\' ) ) != version )
            {
                Console.Error.WriteLine( $"The Rock files are {version}, but the release folder is {folder}." );
                return 1;
            }

            return args[0] == "create" ? Create( binPath, folder, version ) : Check( binPath, folder, version );
        }

        private static int Create( string binPath, string folder, string version )
        {
            var path = Path.Combine( folder, SampleFileName );

            if ( File.Exists( path ) )
            {
                Console.Error.WriteLine( $"{path} already exists. Sample files are never replaced." );
                return 1;
            }

            var file = new SampleFile
            {
                Description = "Made by Rock's own code with made-up keys. Nothing here came from a real site.",
                RockVersion = version,
                RockDllSha256 = GetSha256( Path.Combine( binPath, "Rock.dll" ) )
            };

            file.Keys.Add( new KeySamples { Name = "current", Key = CreateInstallerKey() } );
            file.Keys.Add( new KeySamples { Name = "old", Key = CreateInstallerKey() } );
            file.Keys.Add( new KeySamples { Name = "older, typed by hand", Key = "Gr\u00e4ce & \"Peace\" 2014" } );

            foreach ( var key in file.Keys )
            {
                using ( var site = new RockSite( binPath, key.Key ) )
                {
                    file.HashidsVersion = site.Rock.HashidsVersion;
                    AddSamples( key, site.Rock );
                    ConfirmRockReads( key, site.Rock );
                }
            }

            using ( var site = new RockSite( binPath, file.Keys[0].Key, file.Keys.Skip( 1 ).Select( k => k.Key ).ToArray() ) )
            {
                AddDamaged( file, site.Rock );
            }

            Directory.CreateDirectory( folder );
            File.WriteAllText( path, JsonConvert.SerializeObject( file, _json ) );
            Console.WriteLine( $"Saved {file.Keys.Sum( k => k.Normal.Count + k.ForPurpose.Count + k.IdKeys.Count )} samples and {file.Damaged.Count} damaged values from Rock {version}." );
            return 0;
        }

        private static void AddSamples( KeySamples key, RockWorker rock )
        {
            var currentFormat = rock.HasV2 ? EncryptionFormat.V2 : EncryptionFormat.V1;

            foreach ( var (name, text) in _texts )
            {
                key.Normal.Add( CreateSample( name, text, rock.EncryptV1( text ), EncryptionFormat.V1 ) );

                if ( rock.HasV2 )
                {
                    key.Normal.Add( CreateSample( name, text, rock.Encrypt( text ), EncryptionFormat.V2 ) );
                }

                if ( rock.HasPurposeEncryption )
                {
                    foreach ( var purpose in new[] { SignaturePurpose, MatrixPurpose } )
                    {
                        var sample = CreateSample( name, text, rock.EncryptForPurpose( text, purpose ), currentFormat );

                        sample.Purpose = purpose;
                        key.ForPurpose.Add( sample );
                    }
                }
            }

            var inner = rock.Encrypt( "encrypted twice" );

            key.Normal.Add( CreateSample( "encrypted twice", inner, rock.Encrypt( inner ), currentFormat ) );
            key.Normal.Add( CreateSample( EndsInV2, "ends in V2", rock.EncryptUntilEndsInV2( "ends in V2" ), EncryptionFormat.V1 ) );
            key.IdKeys.AddRange( _ids.Select( id => new IdKeySample { Id = id, IdKey = rock.GetIdKey( id ) } ) );
        }

        private static EncryptedSample CreateSample( string name, string text, string encrypted, EncryptionFormat format )
        {
            var stored = Convert.FromBase64String( encrypted.Split( '.' )[0] );

            return new EncryptedSample
            {
                Name = name,
                Format = format,
                Text = text,
                Iv = Convert.ToBase64String( stored, sizeof( int ), 16 ),
                Encrypted = encrypted
            };
        }

        /// <summary>
        /// Confirms that Rock reads each sample back with the key that made it.
        /// </summary>
        /// <remarks>
        /// Don't check this with the key as an old key. Rock tries the current
        /// key first, and about 1 time in 250 it accepts garbage from it.
        /// </remarks>
        private static void ConfirmRockReads( KeySamples key, RockWorker rock )
        {
            foreach ( var sample in key.Normal.Concat( key.ForPurpose ) )
            {
                var text = sample.Purpose == null ? rock.Decrypt( sample.Encrypted ) : rock.DecryptForPurpose( sample.Encrypted, sample.Purpose );

                // Releases with v2 can't read a v1 value that happens to end in "V2". The tool can.
                var expected = rock.HasV2 && sample.Name == EndsInV2 ? null : AsReadByRock( sample.Text, sample.Format );

                if ( text != expected )
                {
                    throw new InvalidOperationException( $"Rock didn't read its own sample as expected: \"{sample.Name}\", made with the \"{key.Name}\" key." );
                }
            }
        }

        /// <summary>
        /// Rock drops a byte order mark from the start of the text when it reads a value. With v2, that is the one Rock added.
        /// </summary>
        private static string AsReadByRock( string text, EncryptionFormat format ) => format == EncryptionFormat.V1 && text.StartsWith( "\ufeff", StringComparison.Ordinal ) ? text.Substring( 1 ) : text;

        private static void AddDamaged( SampleFile file, RockWorker rock )
        {
            var good = file.Keys[0].Normal.Last( s => s.Name == "one byte more than a block" ).Encrypted;
            var bytes = Convert.FromBase64String( good );

            void Add( string name, string encrypted )
            {
                if ( rock.Decrypt( encrypted ) != null )
                {
                    throw new InvalidOperationException( $"Rock could read the damaged value \"{name}\". Run create again." );
                }

                file.Damaged.Add( new DamagedSample { Name = name, Encrypted = encrypted } );
            }

            Add( "only the prefix", NormalEncryption.Prefix );
            Add( "cut short, not valid Base64", good.Substring( 0, good.Length - 5 ) );
            Add( "cut short, part of a block missing", Convert.ToBase64String( bytes, 0, bytes.Length - 3 ) );
            Add( "last block missing", Convert.ToBase64String( bytes, 0, bytes.Length - 16 ) );
            Add( "not Base64", good.Substring( 0, 20 ) + "!" + good.Substring( 21 ) );
            Add( "encrypted with a key that isn't in this file", NormalEncryption.Encrypt( Encoding.UTF8.GetBytes( "unknown key" ), new RockKey( CreateInstallerKey() ), rock.HasV2 ? EncryptionFormat.V2 : EncryptionFormat.V1 ) );

            if ( rock.HasV2 )
            {
                bytes[HeaderLength] ^= 1;
                Add( "one bit changed in the encrypted text", Convert.ToBase64String( bytes ) );
            }
        }

        private static int Check( string binPath, string folder, string version )
        {
            var file = JsonConvert.DeserializeObject<SampleFile>( File.ReadAllText( Path.Combine( folder, SampleFileName ) ), _json );
            var newKeyText = CreateInstallerKey();
            var newKey = new RockKey( newKeyText );
            var failures = new List<string>();
            var normalCount = 0;
            var purposeCount = 0;
            var idKeyCount = 0;
            var mentionCount = 0;

            // Rock gets only the new key, as it will after a real rotation.
            using ( var site = new RockSite( binPath, newKeyText ) )
            {
                void CheckNormal( string name, string text, string encrypted, EncryptionFormat format )
                {
                    normalCount++;

                    if ( site.Rock.Decrypt( encrypted ) != AsReadByRock( text, format ) )
                    {
                        failures.Add( $"normal {format}: {name}" );
                    }
                }

                foreach ( var key in file.Keys )
                {
                    var oldKey = new RockKey( key.Key );

                    foreach ( var sample in key.Normal )
                    {
                        if ( NormalEncryption.TryDecrypt( sample.Encrypted, oldKey, out var plainBytes, out var format ) && format == sample.Format )
                        {
                            CheckNormal( sample.Name, sample.Text, NormalEncryption.Encrypt( plainBytes, newKey, format ), format );
                        }
                        else
                        {
                            failures.Add( $"the tool couldn't read normal: {sample.Name}" );
                        }
                    }

                    foreach ( var sample in key.ForPurpose )
                    {
                        purposeCount++;

                        if ( !PurposeEncryption.TryDecrypt( sample.Encrypted, oldKey, sample.Purpose, out var plainBytes, out var format )
                            || site.Rock.DecryptForPurpose( PurposeEncryption.Encrypt( plainBytes, newKey, sample.Purpose, format ), sample.Purpose ) != AsReadByRock( sample.Text, format ) )
                        {
                            failures.Add( $"purpose: {sample.Name}" );
                        }
                    }

                    foreach ( var sample in key.IdKeys )
                    {
                        idKeyCount++;

                        if ( !oldKey.TryGetId( sample.IdKey, out var id ) || site.Rock.GetId( newKey.GetIdKey( id ) ) != sample.Id )
                        {
                            failures.Add( $"IdKey: {sample.Id}" );
                        }
                    }
                }

                var random = new Random( 1 );

                for ( var i = 0; i < RandomCheckCount; i++ )
                {
                    var text = CreateRandomText( random );
                    var id = random.Next();

                    var format = site.Rock.HasV2 && i % 2 == 0 ? EncryptionFormat.V2 : EncryptionFormat.V1;

                    CheckNormal( $"random {i}", text, NormalEncryption.Encrypt( Encoding.UTF8.GetBytes( text ), newKey, format ), format );
                    idKeyCount++;

                    if ( site.Rock.GetIdKey( id ) != newKey.GetIdKey( id ) )
                    {
                        failures.Add( $"IdKey: {id}" );
                    }
                }

                var currentKey = new RockKey( file.Keys[0].Key );

                for ( var i = 0; i < NoteCheckCount; i++ )
                {
                    var note = CreateRandomNote( random, currentKey );

                    // Rock didn't clean notes in earlier releases, so check both ways.
                    if ( i % 2 == 0 )
                    {
                        note = site.Rock.CleanNote( note );
                    }

                    var found = CheckNote( site.Rock, note, currentKey, newKey );

                    mentionCount += found ?? 0;

                    if ( found == null )
                    {
                        failures.Add( $"note: {note}" );
                    }
                }
            }

            Console.WriteLine( $"Rock {version} read {normalCount} normal values, {purposeCount} purpose-specific values, {idKeyCount} IdKeys and {mentionCount} mentions from the tool. Failures: {failures.Count}" );
            failures.Take( 20 ).ToList().ForEach( Console.WriteLine );

            if ( failures.Count > 0 )
            {
                return 1;
            }

            File.WriteAllText( Path.Combine( folder, ResultFileName ), JsonConvert.SerializeObject( new
            {
                Description = "Rock read these values after the tool encrypted them with a new key. Rock had only the new key.",
                RockVersion = version,
                RockDllSha256 = GetSha256( Path.Combine( binPath, "Rock.dll" ) ),
                CheckedOn = DateTime.Today.ToString( "yyyy-MM-dd" ),
                NormalValues = normalCount,
                PurposeValues = purposeCount,
                IdKeys = idKeyCount,
                Mentions = mentionCount,
                Failures = failures.Count
            }, _json ) );
            return 0;
        }

        /// <summary>
        /// Converts a note, and confirms that Rock finds the same people in it and that nothing but their IdKeys changed.
        /// </summary>
        /// <returns>How many mentions Rock found, or <c>null</c> if something is wrong.</returns>
        private static int? CheckNote( RockWorker rock, string note, RockKey oldKey, RockKey newKey )
        {
            var result = RowConverter.Convert( note, Shape.Mentions( new IdKeyKind( "PersonAlias" ) ), null, new ConversionContext( new[] { oldKey }, newKey, ( table, id ) => true ) );
            var mentions = rock.FindMentions( note );

            if ( result.Outcome == RowOutcome.PlainText )
            {
                return mentions.Length == 0 ? 0 : ( int? ) null;
            }

            var ids = mentions.Select( m => oldKey.TryGetId( m, out var id ) ? id : -1 ).ToList();
            var changedBack = result.NewText ?? string.Empty;

            for ( var id = 1; id <= HighestMentionId; id++ )
            {
                changedBack = changedBack.Replace( newKey.GetIdKey( id ), oldKey.GetIdKey( id ) );
            }

            return changedBack == note && result.NewText != note && rock.FindMentions( result.NewText ).Select( rock.GetId ).SequenceEqual( ids.Cast<int?>() ) ? mentions.Length : ( int? ) null;
        }

        private static string CreateRandomNote( Random random, RockKey key )
        {
            var note = new StringBuilder();

            for ( var parts = random.Next( 1, 8 ); parts > 0; parts-- )
            {
                var idKey = key.GetIdKey( random.Next( 1, HighestMentionId + 1 ) );
                var mentions = new[]
                {
                    $"<span class=\"mention\" data-identifier=\"{idKey}\">@Zo\u00eb &amp; Ted</span>",
                    $"<span data-identifier='{idKey}' contenteditable=\"false\" class='mention'>@Ted</span>",
                    $"<div><span class=\"mention\" data-identifier=\"{idKey}\">@Ted</span><br></div>"
                };

                note.Append( random.Next( 2 ) == 0 ? mentions[random.Next( mentions.Length )] : CreateRandomText( random ) );
            }

            return note.ToString();
        }

        private static string CreateRandomText( Random random )
        {
            const string characters = "abc XYZ 0189 +/=.,'\"<>&{}\r\n\t\u00e9\u0416\u6771";

            return "r" + new string( Enumerable.Range( 0, random.Next( 1, 200 ) ).Select( _ => characters[random.Next( characters.Length )] ).ToArray() );
        }

        /// <summary>
        /// Creates a key the way Rock's installer does: 128 random non-zero bytes as Base64.
        /// </summary>
        private static string CreateInstallerKey()
        {
            var bytes = new byte[128];

            using ( var random = RandomNumberGenerator.Create() )
            {
                random.GetNonZeroBytes( bytes );
            }

            return Convert.ToBase64String( bytes );
        }

        private static string GetSha256( string path )
        {
            using ( var sha = SHA256.Create() )
            using ( var stream = File.OpenRead( path ) )
            {
                return BitConverter.ToString( sha.ComputeHash( stream ) ).Replace( "-", string.Empty ).ToLowerInvariant();
            }
        }
    }
}
