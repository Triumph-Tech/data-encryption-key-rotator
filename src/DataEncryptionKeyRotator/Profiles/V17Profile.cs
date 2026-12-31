using System.Collections.Generic;
using System.Linq;

using DataEncryptionKeyRotator.Conversion;

namespace DataEncryptionKeyRotator.Profiles
{
    /// <summary>
    /// Rock 17.x. The reasons for each entry are in <c>docs/data-inventory/v17.md</c>.
    /// </summary>
    internal static class V17Profile
    {
        // Rock 17.12.0 changed signatures from normal to purpose-specific, so older sessions can have either.
        private static readonly Shape _registrationSession = Shape.Json(
            new JsonPath( "Registrants[].SignatureData", Encrypted.Normal, Encrypted.ForPurpose( "Rock.Blocks.Event.RegistrationEntry.SignedDocumentData" ) ),
            new JsonPath( "FieldValues.* > attributeMatrixKey", Encrypted.ForPurpose( MatrixPurpose ) ),
            new JsonPath( "Registrants[].FieldValues.* > attributeMatrixKey", Encrypted.ForPurpose( MatrixPurpose ) ) );

        private static readonly Shape _checkInConfiguration = Shape.Json(
            new JsonPath( "TemplateId", new IdKeyKind( "GroupType" ) ),
            new JsonPath( "AreaIds[]", new IdKeyKind( "GroupType" ) ) );

        // Rock looks up the person of every mention it finds, and ignores the ones it can't find.
        private static readonly Shape _mentions = Shape.Mentions( new IdKeyKind( "PersonAlias", canBeDead: true ) );

        private const string MatrixPurpose = "Rock.Field.Types.MatrixFieldType.AttributeMatrixKey";

        private const string ChatConfiguration = "core_ChatConfiguration";

        private static readonly string[] _systemSettings =
        {
            "OpenIdConnectRsaKeys",
            "StoreOrganizationKey",
            "core_SmartyStreetsAuthID",
            "core_SmartyStreetsAuthToken",
            "core_ObservabilityEndpointHeaders",
            ChatConfiguration
        };

        private static readonly SkippedColumns[] _skipped =
        {
            new SkippedColumns( "email text, where links in sent messages stop working anyway", "Communication", "Message" ),
            new SkippedColumns( "copies of sent messages, where links stop working anyway", "CommunicationRecipient", "SentMessage" ),
            new SkippedColumns( "error details", "ExceptionLog", "Description", "StackTrace", "PageUrl", "ServerVariables", "QueryString", "Form", "Cookies" )
        };

        /// <summary>
        /// Attributes that hold encrypted values: two field types, the Power BI
        /// attributes, the Google server key added in Rock 18, and the settings
        /// Rock encrypts at startup.
        /// </summary>
        private const string EncryptedAttributeIds = @"
SELECT a.[Id]
FROM [Attribute] a
INNER JOIN [FieldType] f ON f.[Id] = a.[FieldTypeId]
LEFT JOIN [EntityType] e ON e.[Id] = a.[EntityTypeId]
LEFT JOIN [EntityType] q ON a.[EntityTypeQualifierColumn] = 'EntityTypeId' AND a.[EntityTypeQualifierValue] = CAST( q.[Id] AS VARCHAR(20) )
WHERE f.[Guid] IN ( '36167F3E-8CB2-44F9-9022-102F171FBC9A', '4722C99A-C078-464A-968F-13AB5E8E318F' )
    OR a.[Guid] IN ( '7DEF24AA-C538-88BB-4781-10E161FE448C', '61D179A4-122A-99AF-4FA3-F21618E48CEE', '6693F13D-54A3-408C-4CFE-3F57AF8BBD52', 'B2CAB2A1-BFFD-ADB4-4DEC-7D762BC2793F' )
    OR ( ISNULL( a.[EntityTypeQualifierColumn], '' ) = '' AND (
        ( e.[Name] = 'Rock.Communication.Transport.MailgunHttp' AND a.[Key] IN ( 'APIKey', 'HTTPWebhookSigningKey' ) )
        OR ( e.[Name] = 'Rock.Communication.Transport.Twilio' AND a.[Key] = 'Token' )
        OR ( e.[Name] = 'Rock.Communication.Transport.Firebase' AND a.[Key] IN ( 'ServerKey', 'ServiceAccountJson' ) )
        OR ( e.[Name] = 'Rock.Communication.Transport.RockMobilePush' AND a.[Key] IN ( 'ServerKey', 'ServiceAccountJson' ) )
        OR ( e.[Name] = 'Rock.Communication.Transport.SMTP' AND a.[Key] = 'Password' )
        OR ( e.[Name] = 'Rock.Communication.Transport.MandrillSmtp' AND a.[Key] = 'Password' )
        OR ( e.[Name] = 'Rock.Communication.Transport.SendGridHttp' AND a.[Key] = 'APIKey' )
        OR ( e.[Name] = 'Rock.Security.Authentication.Auth0.Auth0Authentication' AND a.[Key] = 'ClientSecret' )
        OR ( e.[Name] = 'Rock.Address.SmartyStreets' AND a.[Key] = 'AuthToken' )
        OR ( e.[Name] = 'Rock.IpAddress.IpRegistry' AND a.[Key] = 'APIKey' )
        OR ( e.[Name] = 'Rock.Storage.Provider.AzureBlobStorage' AND a.[Key] = 'AccountKey' )
        OR ( e.[Name] = 'Rock.UniversalSearch.IndexComponents.Elasticsearch' AND a.[Key] = 'Password' ) ) )
    OR ( e.[Name] = 'Rock.Model.AssetStorageProvider' AND q.[Name] = 'Rock.Storage.AssetStorage.AmazonS3Component' AND a.[Key] = 'AWSSecretKey' )
    OR ( e.[Name] = 'Rock.Model.FinancialGateway' AND q.[Name] = 'Rock.NMI.Gateway' AND a.[Key] IN ( 'SecurityKey', 'AdminPassword' ) )
    OR ( e.[Name] = 'Rock.Model.FinancialGateway' AND q.[Name] = 'Rock.PayFlowPro.Gateway' AND a.[Key] = 'Password' )
    OR ( e.[Name] = 'Rock.Model.ServiceJob' AND a.[EntityTypeQualifierColumn] = 'Class' AND a.[EntityTypeQualifierValue] = 'Rock.Jobs.IndexRockSite' AND a.[Key] = 'Password' )";

        private const string CheckInConfigurationAttributeIds = @"
SELECT a.[Id]
FROM [Attribute] a
INNER JOIN [DefinedType] d ON a.[EntityTypeQualifierColumn] = 'DefinedTypeId' AND a.[EntityTypeQualifierValue] = CAST( d.[Id] AS VARCHAR(20) )
WHERE d.[Guid] = 'F986008C-99BB-4C48-8A6E-38C8A121D75B'
    AND a.[Key] = 'SettingsJson'";

        public static Profile Create()
        {
            var locations = new List<Location>
            {
                new Location( "FinancialTransaction.CheckMicrEncrypted", "FinancialTransaction", "CheckMicrEncrypted" ),
                new Location( "FinancialTransaction.CheckMicrParts", "FinancialTransaction", "CheckMicrParts" ),
                new Location( "FinancialPaymentDetail.NameOnCardEncrypted", "FinancialPaymentDetail", "NameOnCardEncrypted" ),
                new Location( "FinancialPaymentDetail.ExpirationMonthEncrypted", "FinancialPaymentDetail", "ExpirationMonthEncrypted" ),
                new Location( "FinancialPaymentDetail.ExpirationYearEncrypted", "FinancialPaymentDetail", "ExpirationYearEncrypted" ),
                new Location( "SignatureDocument.SignatureDataEncrypted", "SignatureDocument", "SignatureDataEncrypted" ),
                new Location( "RegistrationSession.RegistrationData", "RegistrationSession", "RegistrationData", shape: _registrationSession ),
                new Location( "Encrypted attribute values", "AttributeValue", "Value", $"t.[AttributeId] IN ( {EncryptedAttributeIds} )" ),
                new Location( "Encrypted attribute history", "AttributeValueHistorical", "Value", $"t.[AttributeValueId] IN ( SELECT v.[Id] FROM [AttributeValue] v WHERE v.[AttributeId] IN ( {EncryptedAttributeIds} ) )" ),
                new Location( "Encrypted attribute defaults", "Attribute", "DefaultValue", $"t.[Id] IN ( {EncryptedAttributeIds} ) AND t.[Id] NOT IN ( {SystemSettingIds( _systemSettings )} )" ),
                new Location( "Saved check-in configurations", "AttributeValue", "Value", $"t.[AttributeId] IN ( {CheckInConfigurationAttributeIds} )", _checkInConfiguration ),
                MobileCheckInSetting( "ConfigurationTemplate", Shape.Whole( new IdKeyKind( "GroupType" ) ) ),
                MobileCheckInSetting( "Areas", Shape.CommaList( new IdKeyKind( "GroupType" ) ) ),
                MobileCheckInSetting( "Kiosk", Shape.Whole( new IdKeyKind( "Device" ) ) ),

                // FormatType 1 is Unstructured. Rock looks for mentions in the other two, and most note types are 0, Unknown.
                new Location( "Mentions in notes", "Note", "Text", "ISNULL( t.[Text], '' ) LIKE '%data-identifier%' AND t.[NoteTypeId] NOT IN ( SELECT n.[Id] FROM [NoteType] n WHERE n.[FormatType] = 1 )", _mentions )
            };

            locations.AddRange( _systemSettings.Select( key => SystemSetting( key, key == ChatConfiguration ? Shape.Json( new JsonPath( "ApiSecret", Encrypted.Normal ) ) : null ) ) );

            return new Profile( "v17", new[] { "17.13.0", "17.14.1", "17.15.0" }, locations, _skipped );
        }

        internal static Location SystemSetting( string key, Shape shape = null ) => new Location( $"System setting {key}", "Attribute", "DefaultValue", $"t.[Id] IN ( {SystemSettingIds( key )} )", shape );

        private static Location MobileCheckInSetting( string key, Shape shape )
        {
            return new Location( $"Mobile Check-in setting {key}", "AttributeValue", "Value", $@"t.[AttributeId] IN (
SELECT a.[Id]
FROM [Attribute] a
INNER JOIN [BlockType] b ON a.[EntityTypeQualifierColumn] = 'BlockTypeId' AND a.[EntityTypeQualifierValue] = CAST( b.[Id] AS VARCHAR(20) )
INNER JOIN [EntityType] e ON e.[Id] = a.[EntityTypeId]
WHERE e.[Name] = 'Rock.Model.Block'
    AND b.[Guid] = '85A9DDF0-D199-4D7B-887C-9AE8B3508444'
    AND a.[Key] = '{key}' )", shape );
        }

        private static string SystemSettingIds( params string[] keys )
        {
            return $"SELECT s.[Id] FROM [Attribute] s WHERE s.[EntityTypeQualifierColumn] = 'SystemSetting' AND s.[Key] IN ( '{string.Join( "', '", keys )}' )";
        }
    }
}
