using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Reflection;
using System.Security;
using System.Text;

namespace RockSamples
{
    /// <summary>
    /// Calls the encryption and IdKey code in a real <c>Rock.dll</c>.
    /// </summary>
    /// <remarks>
    /// Rock reads its keys from the configuration file once and keeps them, so
    /// each set of keys gets its own application domain and temporary file.
    /// </remarks>
    internal sealed class RockSite : IDisposable
    {
        private readonly AppDomain _domain;

        private readonly string _configPath;

        public RockSite( string binPath, string currentKey, params string[] oldKeys )
        {
            _configPath = Path.Combine( Path.GetTempPath(), $"RockSamples-{Guid.NewGuid():N}.config" );
            File.WriteAllText( _configPath, CreateConfig( currentKey, oldKeys ), Encoding.UTF8 );

            _domain = AppDomain.CreateDomain( "Rock", null, new AppDomainSetup
            {
                ApplicationBase = AppDomain.CurrentDomain.BaseDirectory,
                ConfigurationFile = _configPath
            } );

            Rock = ( RockWorker ) _domain.CreateInstanceAndUnwrap( typeof( RockWorker ).Assembly.FullName, typeof( RockWorker ).FullName );
            Rock.Load( binPath, currentKey );
        }

        public RockWorker Rock { get; }

        public void Dispose()
        {
            AppDomain.Unload( _domain );
            File.Delete( _configPath );
        }

        private static string CreateConfig( string currentKey, IReadOnlyList<string> oldKeys )
        {
            var settings = new StringBuilder( $"<add key=\"DataEncryptionKey\" value=\"{SecurityElement.Escape( currentKey )}\" />" );

            for ( var i = 0; i < oldKeys.Count; i++ )
            {
                settings.Append( $"<add key=\"OldDataEncryptionKey{( i == 0 ? string.Empty : i.ToString() )}\" value=\"{SecurityElement.Escape( oldKeys[i] )}\" />" );
            }

            return $"<?xml version=\"1.0\" encoding=\"utf-8\"?><configuration><appSettings>{settings}</appSettings></configuration>";
        }
    }

    internal sealed class RockWorker : MarshalByRefObject
    {
        private Func<string, string> _encrypt;
        private Func<string, string> _encryptV1;
        private Func<string, string> _decrypt;
        private Func<string, string, string> _encryptForPurpose;
        private Func<string, string, string> _decryptForPurpose;
        private Func<int, string> _getHash;
        private Func<string, int?> _getId;
        private Func<string, List<string>> _findMentions;
        private Func<string, string> _cleanNote;

        public string HashidsVersion { get; private set; }

        /// <summary>
        /// Whether this release writes the v2 format, added in 18.2.0.
        /// </summary>
        public bool HasV2 { get; private set; }

        /// <summary>
        /// Whether this release has purpose-specific encryption, added in 17.11.0.
        /// </summary>
        public bool HasPurposeEncryption => _encryptForPurpose != null;

        public void Load( string binPath, string expectedKey )
        {
            if ( ConfigurationManager.AppSettings["DataEncryptionKey"] != expectedKey )
            {
                throw new InvalidOperationException( "Rock would not use the made-up key." );
            }

            AppDomain.CurrentDomain.AssemblyResolve += ( sender, args ) =>
            {
                var path = Path.Combine( binPath, new AssemblyName( args.Name ).Name + ".dll" );

                return File.Exists( path ) ? Assembly.LoadFrom( path ) : null;
            };

            // Rock's own copy, not the one the tool was built with.
            HashidsVersion = Assembly.LoadFrom( Path.Combine( binPath, "Hashids.net.dll" ) ).GetName().Version.ToString();

            var rock = Assembly.LoadFrom( Path.Combine( binPath, "Rock.dll" ) );
            var encryption = rock.GetType( "Rock.Security.Encryption", true );
            var idHasherType = rock.GetType( "Rock.Utility.IdHasher", true );
            var idHasher = idHasherType.GetProperty( "Instance" ).GetValue( null );

            _encrypt = Bind<Func<string, string>>( encryption, "EncryptString", typeof( string ) );
            _decrypt = Bind<Func<string, string>>( encryption, "DecryptString", typeof( string ) );
            _encryptV1 = _encrypt;

            // Rock keeps its old encryption method for its own tests.
            var encryptV1 = FindMethod( encryption, "EncryptStringV1ForTesting", typeof( string ), typeof( byte[] ) );

            if ( encryptV1 != null )
            {
                var keyBytes = encryption.GetProperty( "_dataEncryptionKeyBytes", BindingFlags.Static | BindingFlags.NonPublic ).GetValue( null );

                HasV2 = true;
                _encryptV1 = text => ( string ) encryptV1.Invoke( null, new[] { text, keyBytes } );
            }

            _getHash = ( Func<int, string> ) Delegate.CreateDelegate( typeof( Func<int, string> ), idHasher, idHasherType.GetMethod( "GetHash", new[] { typeof( int ) } ) );
            _getId = ( Func<string, int?> ) Delegate.CreateDelegate( typeof( Func<string, int?> ), idHasher, idHasherType.GetMethod( "GetId", new[] { typeof( string ) } ) );

            var noteService = rock.GetType( "Rock.Model.NoteService", true );

            _findMentions = Bind<Func<string, List<string>>>( noteService, "GetMentionIdKeysFromContent", typeof( string ) );

            // NoteService.SanitizeNoteText does the same, but only inside a running site. Releases without it save notes as they are.
            var sanitizerType = rock.GetType( "Rock.Utility.HtmlSanitization.HtmlAllowListSanitizer" );

            _cleanNote = note => note;

            if ( sanitizerType != null )
            {
                var sanitizer = Activator.CreateInstance( sanitizerType, nonPublic: true );
                var options = noteService.GetField( "NoteTextSanitizeOptions", BindingFlags.Static | BindingFlags.NonPublic ).GetValue( null );
                var sanitize = sanitizerType.GetMethod( "Sanitize" );

                _cleanNote = note => ( string ) sanitize.Invoke( sanitizer, new[] { note, options } );
            }

            if ( FindMethod( encryption, "EncryptStringForPurpose", typeof( string ), typeof( string ) ) != null )
            {
                _encryptForPurpose = Bind<Func<string, string, string>>( encryption, "EncryptStringForPurpose", typeof( string ), typeof( string ) );
                _decryptForPurpose = Bind<Func<string, string, string>>( encryption, "DecryptStringForPurpose", typeof( string ), typeof( string ) );
            }
        }

        public string Encrypt( string text ) => _encrypt( text );

        public string EncryptV1( string text ) => _encryptV1( text );

        public string Decrypt( string encrypted ) => _decrypt( encrypted );

        public string EncryptForPurpose( string text, string purpose ) => _encryptForPurpose( text, purpose );

        public string DecryptForPurpose( string encrypted, string purpose ) => _decryptForPurpose( encrypted, purpose );

        public string GetIdKey( int id ) => _getHash( id );

        public int? GetId( string idKey ) => _getId( idKey );

        /// <summary>
        /// Gets the IdKeys of the people a note mentions.
        /// </summary>
        public string[] FindMentions( string note ) => _findMentions( note ).ToArray();

        /// <summary>
        /// Cleans a note the way Rock does before saving it.
        /// </summary>
        public string CleanNote( string note ) => _cleanNote( note );

        /// <summary>
        /// Encrypts in the v1 format until the stored bytes happen to end in "V2", which takes about 65,000 tries.
        /// </summary>
        public string EncryptUntilEndsInV2( string text )
        {
            while ( true )
            {
                var encrypted = _encryptV1( text );
                var bytes = Convert.FromBase64String( encrypted );

                if ( bytes[bytes.Length - 2] == 'V' && bytes[bytes.Length - 1] == '2' )
                {
                    return encrypted;
                }
            }
        }

        public override object InitializeLifetimeService() => null;

        private static T Bind<T>( Type type, string name, params Type[] parameters ) where T : Delegate
        {
            var method = FindMethod( type, name, parameters ) ?? throw new MissingMethodException( type.FullName, name );

            return ( T ) Delegate.CreateDelegate( typeof( T ), method );
        }

        private static MethodInfo FindMethod( Type type, string name, params Type[] parameters )
        {
            return type.GetMethod( name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, parameters, null );
        }
    }
}
