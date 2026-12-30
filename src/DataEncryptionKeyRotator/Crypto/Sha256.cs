using System;
using System.Security.Cryptography;

namespace DataEncryptionKeyRotator.Crypto
{
    internal static class Sha256
    {
        public static string GetHex( byte[] bytes )
        {
            using ( var sha = SHA256.Create() )
            {
                return BitConverter.ToString( sha.ComputeHash( bytes ) ).Replace( "-", string.Empty );
            }
        }
    }
}
