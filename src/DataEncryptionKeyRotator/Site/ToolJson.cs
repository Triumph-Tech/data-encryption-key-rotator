using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace DataEncryptionKeyRotator.Site
{
    /// <summary>
    /// How the tool writes its own files.
    /// </summary>
    internal static class ToolJson
    {
        public static JsonSerializerSettings Settings { get; } = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            MissingMemberHandling = MissingMemberHandling.Error,
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            Converters = { new StringEnumConverter( new CamelCaseNamingStrategy() ) }
        };
    }
}
