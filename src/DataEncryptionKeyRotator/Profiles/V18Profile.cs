using System.Linq;

using DataEncryptionKeyRotator.Conversion;

namespace DataEncryptionKeyRotator.Profiles
{
    /// <summary>
    /// Rock 18.x: everything in v17, plus what Rock 18 added. The reasons for each entry are in <c>docs/data-inventory/v18.md</c>.
    /// </summary>
    internal static class V18Profile
    {
        public static Profile Create( Profile v17 )
        {
            var added = new[]
            {
                AIAgentAnchor( "Person" ),
                AIAgentAnchor( "Group" ),
                BlockPreference( "Notification Message List filter", "2E4292B9-CD68-41E9-86BD-356ACCD54F36", "message-filter-component", Shape.Json( new JsonPath( "[]", new IdKeyKind( "EntityType" ) ) ) )
            };

            return new Profile( "v18", new[] { "18.1.0", "18.2.4", "18.3.5", "18.4.1", "18.5.0", "18.6.0", "18.7.0", "18.8.1", "18.9.0", "18.10.1", "18.11.0" }, v17.Locations.Concat( added ).ToList(), v17.Skipped );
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
        internal static Location BlockPreference( string name, string blockTypeGuid, string key, Shape shape )
        {
            return new Location( name, "PersonPreference", "Value", $@"t.[Key] IN (
SELECT 'block-' + CAST( b.[Id] AS VARCHAR(20) ) + '-{key}'
FROM [Block] b
INNER JOIN [BlockType] y ON y.[Id] = b.[BlockTypeId]
WHERE y.[Guid] = '{blockTypeGuid}' )", shape );
        }
    }
}
