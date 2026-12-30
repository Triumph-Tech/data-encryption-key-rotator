using System.IO;

namespace DataEncryptionKeyRotator
{
    internal static class Prompt
    {
        /// <returns><c>true</c> only if the operator types yes.</returns>
        public static bool Confirm( TextReader input, TextWriter output, string question )
        {
            output.WriteLine();
            output.Write( $"{question} Type yes to continue: " );

            var isYes = input.ReadLine()?.Trim().ToLowerInvariant() == "yes";

            output.WriteLine();

            return isYes;
        }
    }
}
