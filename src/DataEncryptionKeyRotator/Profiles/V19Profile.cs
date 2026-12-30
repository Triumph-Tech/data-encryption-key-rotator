using System.Linq;

using DataEncryptionKeyRotator.Conversion;

namespace DataEncryptionKeyRotator.Profiles
{
    /// <summary>
    /// Rock 19.x: everything in v17, plus what Rock 18 and 19 added. The reasons for each entry are in <c>docs/data-inventory/v19.md</c>.
    /// </summary>
    internal static class V19Profile
    {
        public static Profile Create( Profile v17 )
        {
            var added = new[]
            {
                V17Profile.SystemSetting( "core_ConnectedServicesAuth" ),
                V17Profile.SystemSetting( "core_ConnectedServicesManifestEncrypted" ),
                V17Profile.SystemSetting( "core_ConnectedServicesConfigurationEncrypted" ),
                AIAgentAnchor( "Person" ),
                AIAgentAnchor( "Group" ),
                BlockPreference( "Notes filter", "D87B84DC-7AD9-42A2-B18D-88B7E71DADA8", "selected-note-type", Shape.Whole( new IdKeyKind( "NoteType" ) ) ),
                BlockPreference( "Notification Message List filter", "2E4292B9-CD68-41E9-86BD-356ACCD54F36", "message-filter-component", Shape.Json( new JsonPath( "[]", new IdKeyKind( "EntityType" ) ) ) )
            };

            return new Profile( "v19", new[] { "19.1.8", "19.2.0", "19.3.4", "19.4.4", "19.5.0", "19.6.0", "19.7.0", "19.8.1", "19.9.0", "19.10.0", "19.11.0" }, v17.Locations.Concat( added ).ToList(), v17.Skipped );
        }

        private static Location AIAgentAnchor( string entity )
        {
            return new Location(
                $"AI chat anchors for {entity}",
                "AIAgentSessionAnchor",
                "PayloadJson",
                $"t.[EntityTypeId] IN ( SELECT e.[Id] FROM [EntityType] e WHERE e.[Name] = 'Rock.Model.{entity}' )",
                Shape.Json( new JsonPath( "EntityKey", new IdKeyKind( entity ) ) ) );
        }

        /// <summary>
        /// A setting that a block saves for each person.
        /// </summary>
        private static Location BlockPreference( string name, string blockTypeGuid, string key, Shape shape )
        {
            return new Location( name, "PersonPreference", "Value", $@"t.[Key] IN (
SELECT 'block-' + CAST( b.[Id] AS VARCHAR(20) ) + '-{key}'
FROM [Block] b
INNER JOIN [BlockType] y ON y.[Id] = b.[BlockTypeId]
WHERE y.[Guid] = '{blockTypeGuid}' )", shape );
        }
    }
}
