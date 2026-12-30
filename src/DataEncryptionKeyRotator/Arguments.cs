using System.Collections.Generic;
using System.Linq;

namespace DataEncryptionKeyRotator
{
    /// <summary>
    /// The options typed after a command's name.
    /// </summary>
    internal sealed class Arguments
    {
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>();

        private readonly string _command;

        /// <param name="args">The whole command line, starting with the command's name.</param>
        /// <param name="names">The options that need a value.</param>
        public Arguments( string[] args, params string[] names )
        {
            _command = args[0];

            for ( var i = 1; i < args.Length; i += 2 )
            {
                if ( !names.Contains( args[i] ) )
                {
                    throw new ToolException( $"{args[i]} isn't an option for {_command}." );
                }

                _values[args[i]] = i + 1 < args.Length ? args[i + 1] : throw new ToolException( $"{args[i]} needs a value." );
            }
        }

        public string Get( string name ) => _values.TryGetValue( name, out var value ) ? value : null;

        public string GetRequired( string name ) => Get( name ) ?? throw new ToolException( $"{_command} needs {name}." );
    }
}
