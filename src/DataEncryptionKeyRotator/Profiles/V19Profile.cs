using System.Linq;

using DataEncryptionKeyRotator.Conversion;

namespace DataEncryptionKeyRotator.Profiles
{
    /// <summary>
    /// Rock 19.x: everything in v18, plus what Rock 19 added. The reasons for each entry are in <c>docs/data-inventory/v19.md</c>.
    /// </summary>
    internal static class V19Profile
    {
        public static Profile Create( Profile v18 )
        {
            var added = new[]
            {
                V17Profile.SystemSetting( "core_ConnectedServicesAuth" ),
                V17Profile.SystemSetting( "core_ConnectedServicesManifestEncrypted" ),
                V17Profile.SystemSetting( "core_ConnectedServicesConfigurationEncrypted" ),
                V18Profile.BlockPreference( "Notes filter", "D87B84DC-7AD9-42A2-B18D-88B7E71DADA8", "selected-note-type", Shape.Whole( new IdKeyKind( "NoteType" ) ) )
            };

            return new Profile( "v19", new[] { "19.1.8", "19.2.0", "19.3.4", "19.4.4", "19.5.0", "19.6.0", "19.7.0", "19.8.1", "19.9.0", "19.10.0", "19.11.0", "19.12.0" }, v18.Locations.Concat( added ).ToList(), v18.Skipped );
        }
    }
}
