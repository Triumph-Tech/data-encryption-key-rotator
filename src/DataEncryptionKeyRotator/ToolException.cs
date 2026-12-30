using System;

namespace DataEncryptionKeyRotator
{
    /// <summary>
    /// A problem the operator can act on. Only the message is shown.
    /// </summary>
    internal sealed class ToolException : Exception
    {
        public ToolException( string message ) : base( message )
        {
        }
    }
}
