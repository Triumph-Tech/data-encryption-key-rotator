using System.Collections.Generic;

using DataEncryptionKeyRotator.Crypto;

using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace RockSamples
{
    /// <summary>
    /// Example values made by a real Rock release, saved as <c>encryption.json</c>.
    /// </summary>
    public sealed class SampleFile
    {
        public string Description { get; set; }

        public string RockVersion { get; set; }

        public string RockDllSha256 { get; set; }

        public string HashidsVersion { get; set; }

        public List<KeySamples> Keys { get; set; } = new List<KeySamples>();

        public List<DamagedSample> Damaged { get; set; } = new List<DamagedSample>();
    }

    /// <summary>
    /// Everything made with one key.
    /// </summary>
    public sealed class KeySamples
    {
        public string Name { get; set; }

        public string Key { get; set; }

        public List<EncryptedSample> Normal { get; set; } = new List<EncryptedSample>();

        public List<EncryptedSample> ForPurpose { get; set; } = new List<EncryptedSample>();

        public List<IdKeySample> IdKeys { get; set; } = new List<IdKeySample>();
    }

    public sealed class EncryptedSample
    {
        public string Name { get; set; }

        public string Purpose { get; set; }

        /// <summary>
        /// Files from releases that have only v1 leave this out.
        /// </summary>
        [JsonProperty( DefaultValueHandling = DefaultValueHandling.Ignore )]
        [JsonConverter( typeof( StringEnumConverter ) )]
        public EncryptionFormat Format { get; set; }

        public string Text { get; set; }

        public string Iv { get; set; }

        public string Encrypted { get; set; }
    }

    public sealed class IdKeySample
    {
        public int Id { get; set; }

        public string IdKey { get; set; }
    }

    /// <summary>
    /// A value that Rock can't read with any of the keys in the file.
    /// </summary>
    public sealed class DamagedSample
    {
        public string Name { get; set; }

        public string Encrypted { get; set; }
    }
}
