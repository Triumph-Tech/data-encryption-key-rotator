namespace DataEncryptionKeyRotator.Crypto
{
    /// <summary>
    /// The formats Rock has used for encrypted values. A site can have both.
    /// </summary>
    public enum EncryptionFormat
    {
        /// <summary>The only format before Rock 18.2.0. Later releases still read it.</summary>
        V1,

        /// <summary>What Rock 18.2.0 and later write. It has an authentication code, so a wrong key is always detected.</summary>
        V2
    }
}
