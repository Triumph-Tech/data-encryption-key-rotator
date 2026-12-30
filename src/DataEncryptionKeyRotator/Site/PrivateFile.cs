using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace DataEncryptionKeyRotator.Site
{
    /// <summary>
    /// Files that hold keys. Only Administrators and the current user can open them.
    /// </summary>
    internal static class PrivateFile
    {
        /// <summary>
        /// Saves a new file, and returns only once it is on the disk. An existing file is never replaced.
        /// </summary>
        public static void Create( string path, byte[] contents )
        {
            var security = new FileSecurity();

            security.SetAccessRuleProtection( isProtected: true, preserveInheritance: false );

            foreach ( var identity in new IdentityReference[] { new SecurityIdentifier( WellKnownSidType.BuiltinAdministratorsSid, null ), WindowsIdentity.GetCurrent().User } )
            {
                security.AddAccessRule( new FileSystemAccessRule( identity, FileSystemRights.FullControl, AccessControlType.Allow ) );
            }

            try
            {
                using ( var stream = new FileStream( path, FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 4096, FileOptions.WriteThrough, security ) )
                {
                    stream.Write( contents, 0, contents.Length );
                    stream.Flush( flushToDisk: true );
                }
            }
            catch ( Exception ex ) when ( ex is IOException || ex is UnauthorizedAccessException )
            {
                throw new ToolException( $"{path} can't be saved: {ex.Message}" );
            }
        }
    }
}
