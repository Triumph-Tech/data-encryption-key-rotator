<%@ WebHandler Language="C#" Class="KeyRotationTestData" %>
using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Reflection;
using System.Web;

using Newtonsoft.Json.Linq;

using Rock;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Utility;
using Rock.Web.Cache;

/// <summary>
/// Adds example data to a test site using Rock's own classes, and returns what it saved as JSON.
/// 01-add-data.ps1 copies this into RockWeb and removes it again. It must never be on a real site.
/// </summary>
public class KeyRotationTestData : IHttpHandler
{
    private const string SignaturePurpose = "Rock.Blocks.Event.RegistrationEntry.SignedDocumentData";
    private const string MatrixPurpose = "Rock.Field.Types.MatrixFieldType.AttributeMatrixKey";

    private static readonly MethodInfo _encryptForPurpose = typeof( Encryption ).GetMethod( "EncryptStringForPurpose", BindingFlags.Static | BindingFlags.NonPublic );

    private static readonly bool _writesV2 = IsV2( Encryption.EncryptString( "x" ) );

    private static readonly Version _release = Version.Parse( System.Diagnostics.FileVersionInfo.GetVersionInfo( System.IO.Path.Combine( HttpRuntime.BinDirectory, "Rock.Version.dll" ) ).FileVersion );

    private readonly JArray _items = new JArray();

    public bool IsReusable { get { return false; } }

    public void ProcessRequest( HttpContext context )
    {
        if ( !context.Request.IsLocal )
        {
            context.Response.StatusCode = 404;
            return;
        }

        using ( var rockContext = new RockContext() )
        {
            var database = rockContext.Database.Connection.Database;

            if ( !System.Text.RegularExpressions.Regex.IsMatch( database, @"^Rock-v1[89][\d.]*-rotation$" ) )
            {
                throw new InvalidOperationException( "Unexpected database: " + database );
            }

            switch ( context.Request.QueryString["step"] )
            {
                case "beforeRestart":
                    GlobalAttributesCache.Get().SetValue( "GoogleApiKeyServer", "fake-google-server-key", true );
                    break;
                case "add":
                    AddPayments( rockContext );
                    AddSignature( rockContext );
                    AddAttributes( rockContext );
                    AddSystemSettings( rockContext );
                    AddRegistrationSessions( rockContext );
                    AddIdKeys( rockContext );
                    break;
                case "mentions":
                    AddMentions( rockContext );
                    break;
                case "sideEffects":
                    AddSideEffects( rockContext, context.Request.QueryString["historyAfter"].AsIntegerOrNull() );
                    break;
                case "displayCopies":
                    var job = new Rock.Jobs.UpdatePersistedAttributeValues();
                    typeof( Rock.Jobs.RockJob ).GetMethod( "ExecuteInternal", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof( Dictionary<string, string> ) }, null )
                        .Invoke( job, new object[] { new Dictionary<string, string>() } );
                    Add( "displayCopies", null, null, 0, job.Result );
                    break;
                case "read":
                    Read( rockContext );
                    break;
                default:
                    throw new InvalidOperationException( "Unknown step." );
            }
        }

        context.Response.ContentType = "application/json";
        context.Response.Write( _items.ToString() );
    }

    private void Add( string name, string table, string column, int rowId, string text, string path = null, string purpose = null, string how = null, string format = null )
    {
        // The name shows the format, and Rock 18.1.0 still writes v1.
        if ( name.StartsWith( "v2/" ) && !_writesV2 )
        {
            name = "v1/" + name.Substring( 3 );
        }

        _items.Add( new JObject
        {
            { "name", name }, { "table", table }, { "column", column }, { "rowId", rowId }, { "path", path },
            { "format", format ?? ( purpose == null ? "normal" : "purpose" ) }, { "purpose", purpose }, { "text", text }, { "how", how }
        } );
    }

    private void AddPayments( RockContext rockContext )
    {
        // With v2, 124 bytes is the longest name that fits in the column.
        foreach ( var name in new[] { "Riley Fakename", "Zo\u00eb \u0416\u0443\u043a\u043e\u0432\u0430", new string( 'N', 124 ) } )
        {
            var detail = new FinancialPaymentDetail { NameOnCard = name, ExpirationMonth = 7, ExpirationYear = 2031 };
            new FinancialPaymentDetailService( rockContext ).Add( detail );
            rockContext.SaveChanges();

            var prefix = "v2/paymentDetail/" + detail.Id + "/";
            Add( prefix + "NameOnCard", "FinancialPaymentDetail", "NameOnCardEncrypted", detail.Id, name, how: "FinancialPaymentDetail.NameOnCard" );
            Add( prefix + "ExpirationMonth", "FinancialPaymentDetail", "ExpirationMonthEncrypted", detail.Id, "7", how: "FinancialPaymentDetail.ExpirationMonth" );
            Add( prefix + "ExpirationYear", "FinancialPaymentDetail", "ExpirationYearEncrypted", detail.Id, "2031", how: "FinancialPaymentDetail.ExpirationYear" );
        }

        const string micr = "d000000000d123456789c1001";
        const string parts = "000000000_123456789_1001";
        var transaction = new FinancialTransaction
        {
            TransactionTypeValueId = DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.TRANSACTION_TYPE_CONTRIBUTION.AsGuid() ).Value,
            TransactionDateTime = RockDateTime.Now,
            Summary = "Key Rotation Test v19",
            CheckMicrEncrypted = Encryption.EncryptString( micr ),
            CheckMicrParts = Encryption.EncryptString( parts )
        };
        new FinancialTransactionService( rockContext ).Add( transaction );
        rockContext.SaveChanges();

        Add( "v2/check/CheckMicrEncrypted", "FinancialTransaction", "CheckMicrEncrypted", transaction.Id, micr, how: "FinancialTransaction with Encryption.EncryptString, as the mobile and REST check scanners do" );
        Add( "v2/check/CheckMicrParts", "FinancialTransaction", "CheckMicrParts", transaction.Id, parts, how: "FinancialTransaction with Encryption.EncryptString, as the mobile and REST check scanners do" );
    }

    private void AddSignature( RockContext rockContext )
    {
        var service = new SignatureDocumentService( rockContext );
        var text = "data:image/png;base64," + Convert.ToBase64String( Enumerable.Range( 0, 6000 ).Select( i => ( byte ) ( i * 7 ) ).ToArray() );
        var document = new SignatureDocument
        {
            SignatureDocumentTemplateId = service.Queryable().Select( d => d.SignatureDocumentTemplateId ).First(),
            Name = "Key Rotation Test v19",
            SignatureData = text
        };
        service.Add( document );
        rockContext.SaveChanges();

        Add( "v2/signatureDocument", "SignatureDocument", "SignatureDataEncrypted", document.Id, text, how: "SignatureDocument.SignatureData" );
    }

    private void AddAttributes( RockContext rockContext )
    {
        // Encrypted Text and SSN values are encrypted by the field types, like a value from the browser.
        SaveAttribute( rockContext, "KrtSecret", "v19 secret \u6771\u4eac \ud83d\ude4f", true );
        SaveAttribute( rockContext, "KrtSsn", "000123456", true );

        var secret = AttributeCache.All().First( a => a.Key == "KrtSecret" );
        var person = new PersonService( rockContext ).Get( FindPersonId( rockContext, secret.Id ) );
        var once = Encryption.EncryptString( "v19 encrypted twice" );
        Rock.Attribute.Helper.SaveAttributeValue( person, secret, Encryption.EncryptString( once ), rockContext );
        Add( "v2/attribute/encryptedTwice", "AttributeValue", "Value", FindValueId( rockContext, secret.Id, person.Id ), once, how: "Rock's encryption method, called twice" );

        var campusSecret = new AttributeService( rockContext ).Queryable().First( a => a.Key == "KrtCampusSecret" );
        campusSecret.DefaultValue = Encrypt( campusSecret.Id, "v19 default" );
        rockContext.SaveChanges();
        Add( "v2/attributeDefault", "Attribute", "DefaultValue", campusSecret.Id, "v19 default", how: "Attribute.DefaultValue, encrypted by the field type" );
    }

    private void SaveAttribute( RockContext rockContext, string key, string text, bool saveTwice )
    {
        var attribute = AttributeCache.All().First( a => a.Key == key );
        var person = new PersonService( rockContext ).Get( FindPersonId( rockContext, attribute.Id ) );

        // The second save gives the attribute history an older value.
        Rock.Attribute.Helper.SaveAttributeValue( person, attribute, Encrypt( attribute.Id, "1" + text.Substring( 1 ) ), rockContext );
        Rock.Attribute.Helper.SaveAttributeValue( person, attribute, Encrypt( attribute.Id, text ), rockContext );

        Add( "v2/attribute/" + key, "AttributeValue", "Value", FindValueId( rockContext, attribute.Id, person.Id ), text, how: "Encrypted by the field type and saved with Rock.Attribute.Helper" );
    }

    private static string Encrypt( int attributeId, string text )
    {
        var attribute = AttributeCache.Get( attributeId );

        return attribute.FieldType.Field.GetPrivateEditValue( text, attribute.ConfigurationValues );
    }

    private static int FindPersonId( RockContext rockContext, int attributeId )
    {
        var used = new AttributeValueService( rockContext ).Queryable().Where( v => v.AttributeId == attributeId ).Select( v => v.EntityId );

        return new PersonService( rockContext ).Queryable().Where( p => !used.Contains( p.Id ) ).OrderBy( p => p.Id ).Select( p => p.Id ).First();
    }

    private static int FindValueId( RockContext rockContext, int attributeId, int entityId )
    {
        return new AttributeValueService( rockContext ).Queryable().Where( v => v.AttributeId == attributeId && v.EntityId == entityId ).Select( v => v.Id ).First();
    }

    private void AddSystemSettings( RockContext rockContext )
    {
        Rock.Store.StoreService.SetOrganizationKey( "fake-v19-store-key" );
        AddSetting( rockContext, "StoreOrganizationKey", "fake-v19-store-key", "StoreService.SetOrganizationKey" );

        // Linking an organization needs Spark's server, so this calls the method that saves the result.
        var write = GetConnectedServicesMethod( "WriteEncryptedSetting" );

        if ( write == null )
        {
            return;
        }

        const string configuration = "{\"apiKey\":\"fake-connected-services-key\",\"organizationIdentifier\":\"fake\"}";
        const string manifest = "{\"organizationName\":\"Fake Church\",\"note\":\"a+b/c==\"}";
        const string auth = "{\"verifier\":\"fake-verifier\",\"requestId\":\"fake-request\"}";

        write.Invoke( null, new object[] { "core_ConnectedServicesConfigurationEncrypted", "core_ConnectedServicesConfiguration", configuration } );
        write.Invoke( null, new object[] { "core_ConnectedServicesManifestEncrypted", "core_ConnectedServicesManifest", manifest } );
        Rock.Web.SystemSettings.SetValue( "core_ConnectedServicesAuth", Encryption.EncryptString( auth ) );

        AddSetting( rockContext, "core_ConnectedServicesConfigurationEncrypted", configuration, "ConnectedServicesProvider.WriteEncryptedSetting" );
        AddSetting( rockContext, "core_ConnectedServicesManifestEncrypted", manifest, "ConnectedServicesProvider.WriteEncryptedSetting" );
        AddSetting( rockContext, "core_ConnectedServicesAuth", auth, "SystemSettings.SetValue with Encryption.EncryptString, as StartLinkOrganizationAsync does" );
    }

    /// <summary>
    /// Returns <c>null</c> before Rock 19.8.1, which first encrypted these settings.
    /// </summary>
    private static MethodInfo GetConnectedServicesMethod( string name )
    {
        var provider = typeof( Encryption ).Assembly.GetType( "Rock.Configuration.ConnectedServices.ConnectedServicesProvider" );

        return provider == null ? null : provider.GetMethod( name, BindingFlags.Static | BindingFlags.NonPublic );
    }

    private void AddSetting( RockContext rockContext, string key, string text, string how )
    {
        Add( "v2/systemSetting/" + key, "Attribute", "DefaultValue", FindSettingId( rockContext, key ), text, how: how );
    }

    private static int FindSettingId( RockContext rockContext, string key )
    {
        return new AttributeService( rockContext ).Queryable().Where( a => a.EntityTypeQualifierColumn == "SystemSetting" && a.Key == key ).Select( a => a.Id ).First();
    }

    private void AddRegistrationSessions( RockContext rockContext )
    {
        // Uses sessions that Rock 17.14.1 saved, with their signature and matrix keys encrypted again by this release.
        // Before 19.8.1, signatures use normal encryption and matrix answers have no key.
        var service = new RegistrationSessionService( rockContext );

        foreach ( var id in new[] { 1, 5 } )
        {
            var old = service.Get( id );
            var data = JObject.Parse( old.RegistrationData );
            var found = new List<Tuple<string, string, string>>();

            Reencrypt( data["FieldValues"] as JObject, "FieldValues", found );

            for ( var i = 0; i < ( ( JArray ) data["Registrants"] ).Count; i++ )
            {
                var registrant = ( JObject ) data["Registrants"][i];
                var signature = ( string ) registrant["SignatureData"];

                if ( !string.IsNullOrEmpty( signature ) )
                {
                    var text = "v19 signature " + i;
                    registrant["SignatureData"] = _encryptForPurpose == null ? Encryption.EncryptString( text ) : EncryptForPurpose( text, SignaturePurpose );
                    found.Add( Tuple.Create( "Registrants[" + i + "].SignatureData", text, _encryptForPurpose == null ? null : SignaturePurpose ) );
                }

                Reencrypt( registrant["FieldValues"] as JObject, "Registrants[" + i + "].FieldValues", found );
            }

            if ( found.Count == 0 )
            {
                continue;
            }

            var session = new RegistrationSession
            {
                RegistrationInstanceId = old.RegistrationInstanceId,
                RegistrationData = data.ToString( Newtonsoft.Json.Formatting.None ),
                SessionStartDateTime = RockDateTime.Now,
                ExpirationDateTime = RockDateTime.Now.AddDays( 1 ),
                RegistrationCount = 1
            };
            service.Add( session );
            rockContext.SaveChanges();

            for ( var i = 0; i < found.Count; i++ )
            {
                Add( "v2/session/" + id + "/" + ( i + 1 ), "RegistrationSession", "RegistrationData", session.Id, found[i].Item2, found[i].Item1, found[i].Item3, "A copy of session " + id + " with its values encrypted by Encryption." + ( _encryptForPurpose == null ? "EncryptString" : "EncryptStringForPurpose" ) );
            }
        }
    }

    /// <summary>
    /// For IdKeys, the text is the table and Id they refer to.
    /// </summary>
    private void AddIdKeys( RockContext rockContext )
    {
        var person = new PersonService( rockContext ).Queryable().First( p => p.LastName == "Decker" && p.NickName == "Ted" );
        var group = new GroupService( rockContext ).Queryable().First( g => g.IsActive && !g.IsArchived );

        var agent = new AIAgent { Name = "Key Rotation Test" };
        new AIAgentService( rockContext ).Add( agent );
        rockContext.SaveChanges();

        var session = new AIAgentSession { AIAgentId = agent.Id, PersonAliasId = person.PrimaryAliasId, Name = "Key Rotation Test", StartDateTime = RockDateTime.Now, LastMessageDateTime = RockDateTime.Now };
        new AIAgentSessionService( rockContext ).Add( session );
        rockContext.SaveChanges();

        var update = typeof( AIAgentSessionAnchorService ).GetMethod( "UpdateFromEntity", BindingFlags.Static | BindingFlags.NonPublic );

        foreach ( var entity in new IEntity[] { person, group } )
        {
            var name = entity is Person ? "Person" : "Group";
            var anchor = new AIAgentSessionAnchor
            {
                AIAgentSessionId = session.Id,
                EntityTypeId = entity is Person ? EntityTypeCache.Get<Person>().Id : EntityTypeCache.Get<Group>().Id,
                EntityId = entity.Id,
                AddedDateTime = RockDateTime.Now,
                IsActive = true
            };
            update.Invoke( null, new object[] { anchor, rockContext } );
            new AIAgentSessionAnchorService( rockContext ).Add( anchor );
            rockContext.SaveChanges();

            Add( "v2/aiAnchor/" + name, "AIAgentSessionAnchor", "PayloadJson", anchor.Id, name + ":" + entity.Id, "EntityKey", format: "idKey", how: "AIAgentSessionAnchorService.UpdateFromEntity" );
        }

        // Rock 18 doesn't save this filter.
        if ( _release.Major >= 19 )
        {
            var noteType = NoteTypeCache.All().First( n => n.UserSelectable );
            AddPreference( rockContext, person, "D87B84DC-7AD9-42A2-B18D-88B7E71DADA8", "selected-note-type", noteType.IdKey );
            Add( "v2/preference/notes", "PersonPreference", "Value", FindPreferenceId( rockContext, "-selected-note-type" ), "NoteType:" + noteType.Id, format: "idKey", how: "PersonPreferenceCollection" );
        }

        // Rock 18 first saved this one in 18.3.
        if ( _release < new Version( 18, 3 ) )
        {
            return;
        }

        var components = EntityTypeCache.All().Where( e => e.Name.StartsWith( "Rock.Core.NotificationMessageTypes." ) ).OrderBy( e => e.Id ).Take( 2 ).ToList();
        AddPreference( rockContext, person, "2E4292B9-CD68-41E9-86BD-356ACCD54F36", "message-filter-component", components.Select( e => e.IdKey ).ToJson() );

        for ( var i = 0; i < components.Count; i++ )
        {
            Add( "v2/preference/messages/" + i, "PersonPreference", "Value", FindPreferenceId( rockContext, "-message-filter-component" ), "EntityType:" + components[i].Id, "[" + i + "]", format: "idKey", how: "PersonPreferenceCollection" );
        }
    }

    /// <summary>
    /// Mentions of two people in a note with the usual Unknown format and a note with the Structured format.
    /// </summary>
    private void AddMentions( RockContext rockContext )
    {
        var decker = new PersonService( rockContext ).Queryable().Where( p => p.LastName == "Decker" ).ToList();
        var ted = decker.First( p => p.NickName == "Ted" );
        var ids = new[] { ted.PrimaryAliasId.Value, decker.First( p => p.NickName == "Cindy" ).PrimaryAliasId.Value };
        var html = " Hi <span class=\"mention\" data-identifier=\"" + IdHasher.Instance.GetHash( ids[0] ) + "\">@Ted Decker</span>,\r\n\n1 &lt; 2 &amp; \u00e9 \ud83d\ude00<br><span class=\"mention\" data-identifier=\"" + IdHasher.Instance.GetHash( ids[1] ) + "\">@Cindy Decker</span>\n ";
        var sanitize = typeof( NoteService ).GetMethod( "SanitizeNoteText", BindingFlags.Static | BindingFlags.NonPublic );
        var text = sanitize == null ? html : ( string ) sanitize.Invoke( null, new object[] { html } );

        var usual = NoteTypeCache.All().First( t => t.UserSelectable && t.EntityTypeId == EntityTypeCache.Get<Person>().Id );
        var structured = new NoteType { Name = "Key Rotation Structured", EntityTypeId = EntityTypeCache.Get<Person>().Id, FormatType = Rock.Enums.Core.NoteFormatType.Structured, IsMentionEnabled = true };
        new NoteTypeService( rockContext ).Add( structured );
        rockContext.SaveChanges();

        foreach ( var type in new[] { Tuple.Create( "unknown", usual.Id ), Tuple.Create( "structured", structured.Id ) } )
        {
            var note = new Note { NoteTypeId = type.Item2, EntityId = ted.Id, Text = text };
            new NoteService( rockContext ).Add( note );
            rockContext.SaveChanges();

            for ( var i = 0; i < ids.Length; i++ )
            {
                Add( "v2/mentions/" + type.Item1 + "/" + i, "Note", "Text", note.Id, "PersonAlias:" + ids[i], "mentions[" + i + "]", format: "idKey", how: sanitize == null ? "Note.Text" : "NoteService.SanitizeNoteText" );
            }
        }
    }

    private static void AddPreference( RockContext rockContext, Person person, string blockTypeGuid, string key, string value )
    {
        var blockTypeId = BlockTypeCache.GetId( blockTypeGuid.AsGuid() ).Value;
        var service = new BlockService( rockContext );
        var block = service.Queryable().FirstOrDefault( b => b.BlockTypeId == blockTypeId );

        if ( block == null )
        {
            block = new Block { BlockTypeId = blockTypeId, PageId = PageCache.All().First().Id, Zone = "Main", Name = "Key Rotation Test" };
            service.Add( block );
            rockContext.SaveChanges();
        }

        var preferences = Rock.Web.Cache.PersonPreferenceCache.GetPersonPreferenceCollection( person, BlockCache.Get( block.Id ) );
        preferences.SetValue( key, value );
        preferences.Save();
    }

    private static int FindPreferenceId( RockContext rockContext, string keyEnding )
    {
        return new PersonPreferenceService( rockContext ).Queryable().Where( p => p.Key.EndsWith( keyEnding ) ).OrderByDescending( p => p.Id ).Select( p => p.Id ).First();
    }

    private static string EncryptForPurpose( string text, string purpose )
    {
        return ( string ) _encryptForPurpose.Invoke( null, new object[] { text, purpose } );
    }

    private static void Reencrypt( JObject fieldValues, string path, List<Tuple<string, string, string>> found )
    {
        foreach ( var property in fieldValues == null ? new List<JProperty>() : fieldValues.Properties().ToList() )
        {
            if ( property.Value.Type != JTokenType.String || !( ( string ) property.Value ).Contains( "attributeMatrixKey" ) )
            {
                continue;
            }

            var matrix = JObject.Parse( ( string ) property.Value );

            if ( string.IsNullOrEmpty( ( string ) matrix["attributeMatrixKey"] ) )
            {
                continue;
            }

            if ( _encryptForPurpose == null )
            {
                matrix.Remove( "attributeMatrixKey" );
                property.Value = matrix.ToString( Newtonsoft.Json.Formatting.None );
                continue;
            }

            var text = "{\"v19\":\"" + path + "\"}";
            matrix["attributeMatrixKey"] = EncryptForPurpose( text, MatrixPurpose );
            property.Value = matrix.ToString( Newtonsoft.Json.Formatting.None );
            found.Add( Tuple.Create( path + "." + property.Name + " > attributeMatrixKey", text, MatrixPurpose ) );
        }
    }

    /// <summary>
    /// Values that Rock saved itself: attribute history, and plain settings encrypted at startup.
    /// </summary>
    /// <param name="historyAfter">The last history row before this release added any. Without it, history in the v2 format is new.</param>
    private void AddSideEffects( RockContext rockContext, int? historyAfter )
    {
        foreach ( var history in new AttributeValueHistoricalService( rockContext ).Queryable().AsNoTracking().Where( h => h.Value.StartsWith( "EAAAA" ) ).ToList().Where( h => historyAfter.HasValue ? h.Id > historyAfter : IsV2( h.Value ) ) )
        {
            Add( "v2/history/" + history.Id, "AttributeValueHistorical", "Value", history.Id, Encryption.DecryptString( history.Value ), how: "Rock wrote this history row when the value was saved" );
        }

        foreach ( var value in new AttributeValueService( rockContext ).Queryable().AsNoTracking().Where( v => v.Value.StartsWith( "EAAAA" ) ).ToList().Where( v => IsV2( v.Value ) ) )
        {
            Add( "v2/startup/" + AttributeCache.Get( value.AttributeId ).Key, "AttributeValue", "Value", value.Id, Encryption.DecryptString( value.Value ), how: "Saved as plain text, then encrypted when Rock started" );
        }

        foreach ( var value in new AttributeValueService( rockContext ).Queryable().AsNoTracking().Where( v => v.Attribute.Key == "GoogleApiKeyServer" ).ToList().Where( v => !IsV2( v.Value ) ) )
        {
            Add( "plainText/GoogleApiKeyServer", "AttributeValue", "Value", value.Id, value.Value, format: "plain", how: "GlobalAttributesCache.SetValue. This release doesn't encrypt it" );
        }
    }

    private static bool IsV2( string value )
    {
        try
        {
            return Convert.FromBase64String( value ).Length % 16 == 6;
        }
        catch ( FormatException )
        {
            return false;
        }
    }

    /// <summary>
    /// Returns what the running site reads through its own classes, to compare before and after a rotation.
    /// </summary>
    private void Read( RockContext rockContext )
    {
        foreach ( var detail in new FinancialPaymentDetailService( rockContext ).Queryable().AsNoTracking().OrderByDescending( d => d.Id ).Take( 12 ).ToList() )
        {
            Add( "read/paymentDetail", "FinancialPaymentDetail", "NameOnCardEncrypted", detail.Id, detail.NameOnCard + "|" + detail.ExpirationMonth + "|" + detail.ExpirationYear );
        }

        foreach ( var note in new NoteService( rockContext ).Queryable().AsNoTracking().Where( n => n.Text.Contains( "data-identifier" ) ).ToList() )
        {
            Add( "read/mentions", "Note", "Text", note.Id, string.Join( ",", NoteService.GetMentionIdKeysFromContent( note.Text ).Select( k => IdHasher.Instance.GetId( k ) ) ) );
        }

        foreach ( var document in new SignatureDocumentService( rockContext ).Queryable().AsNoTracking().ToList() )
        {
            Add( "read/signature", "SignatureDocument", "SignatureDataEncrypted", document.Id, document.SignatureData );
        }

        Add( "read/storeKey", "Attribute", "DefaultValue", FindSettingId( rockContext, "StoreOrganizationKey" ), Rock.Store.StoreService.GetOrganizationKey() );

        var google = GlobalAttributesCache.Get().GetValue( "GoogleApiKeyServer" );
        Add( "read/google", "AttributeValue", "Value", 0, Encryption.DecryptString( google ) ?? google );

        var read = GetConnectedServicesMethod( "ReadEncryptedSetting" );

        if ( read == null )
        {
            return;
        }

        foreach ( var key in new[] { "core_ConnectedServicesConfiguration", "core_ConnectedServicesManifest" } )
        {
            Add( "read/connectedServices", "Attribute", "DefaultValue", FindSettingId( rockContext, key + "Encrypted" ), ( string ) read.Invoke( null, new object[] { key + "Encrypted", key, null } ) );
        }

        Add( "read/connectedServices", "Attribute", "DefaultValue", FindSettingId( rockContext, "core_ConnectedServicesAuth" ), Encryption.DecryptString( Rock.Web.SystemSettings.GetValue( "core_ConnectedServicesAuth" ) ) );
    }
}
