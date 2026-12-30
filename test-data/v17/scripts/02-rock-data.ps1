# Creates model columns, attributes, component settings and system settings by calling Rock itself.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
Connect-Rock
$s = Read-State
$unicode = 'Zoë Ñandú, 日本語, Привет, 🔑👪 (made up)'
$multi = "first line`r`nsecond line`n`tthird line with a tab`r`n`r`nlast line after a blank line"
$long = ( 1..600 | ForEach-Object { "Made-up long text block $_ with an accent é." } ) -join ' '
function Add-Attr( [string]$StateKey, [string]$EntityTypeGuid, [string]$QualCol, [string]$QualVal, [string]$Key, [string]$FieldType, [string]$Default, [hashtable]$Config = @{}, [switch]$History ) {
    if ( -not $s.attributes ) { $s.attributes = @{} }
    if ( -not $s.attributes[$StateKey] ) {
        $bag = @{ name = "Key Rotation Test $Key"; key = $Key; description = 'Made-up test attribute'; isActive = $true; isEnableHistory = [bool]$History; fieldTypeGuid = $FieldType; realFieldTypeGuid = $FieldType; configurationValues = $Config; defaultValue = $Default; categories = @() }
        $null = Invoke-BlockAction $s.pageGuid $s.blocks.attributes.guid 'SaveEditAttribute' @{ entityTypeGuid = $EntityTypeGuid; entityTypeQualifierColumn = $QualCol; entityTypeQualifierValue = $QualVal; attribute = $bag }
        $s.attributes[$StateKey] = [int]( Get-SqlValue 'SELECT TOP 1 Id FROM Attribute WHERE [Key]=@k ORDER BY Id DESC' @{ k = $Key } )
        Save-State $s
    }
    if ( $Default -and $FieldType -in $EncText, $Ssn ) {
        Add-Item "attributeDefault/$Key" 'Attribute' 'DefaultValue' $s.attributes[$StateKey] -Format normal -Expected $Default -Action convert -Method rock -How 'Attributes block, SaveEditAttribute'
    }
}
# So that every stored value is known to be encrypted, the site's Rock.dll encrypts each one first,
# and the API then saves it, builds the display copies and writes the history. Calls are queued so that one batch does the encryption.
$queue = [System.Collections.Generic.List[hashtable]]::new()
function Set-Attr( [string]$Model, [int]$Id, [string]$Key, [int]$AttributeId, [string]$Value, [string]$Name, [string]$Note, [switch]$Plain ) {
    $queue.Add( @{ model = $Model; id = $Id; key = $Key; attributeId = $AttributeId; value = $Value; name = $Name; note = $Note; plain = [bool]$Plain } )
}
function Invoke-Queue {
    foreach ( $q in $queue ) { $q.old = Get-SqlValue 'SELECT Value FROM AttributeValue WHERE AttributeId=@a AND EntityId=@e' @{ a = $q.attributeId; e = $q.id } }
    # A named value that is already right is left as it is, so a rerun adds no history rows.
    $todo = @( $queue | Where-Object { -not $_.name -or $null -eq $_.old -or ( $( if ( $_.plain -or $_.value -eq '' ) { $_.old } else { Unprotect-Value $_.old } ) -cne $_.value ) } )
    if ( $todo.Count ) {
        $cipher = Invoke-RockCrypto @( $todo | ForEach-Object { @{ op = 'encrypt'; text = $_.value } } )
        for ( $n = 0; $n -lt $todo.Count; $n++ ) {
            $q = $todo[$n]
            Invoke-Rock Patch "/api/v2/models/$( $q.model )/$( $q.id )/attributevalues" @{ $q.key = $( if ( $q.plain ) { $q.value } else { $cipher[$n] } ) } | Out-Null
        }
    }
    foreach ( $q in $queue | Where-Object name ) {
        $row = Get-SqlValue 'SELECT Id FROM AttributeValue WHERE AttributeId=@a AND EntityId=@e' @{ a = $q.attributeId; e = $q.id }
        $f = if ( $q.value -eq '' ) { 'empty' } elseif ( $q.plain ) { 'plain' } else { 'normal' }
        Add-Item $q.name 'AttributeValue' 'Value' $row -Format $f -Expected $q.value -Action $( if ( $f -eq 'normal' ) { 'convert' } else { 'leaveAlone' } ) -Method rock -How $( if ( $f -eq 'normal' ) { "Encrypted by the site's Rock.dll, saved with REST v2 PATCH $( $q.model )/{id}/attributevalues" } else { "REST v2 PATCH $( $q.model )/{id}/attributevalues" } ) -Note $q.note
    }
    $queue.Clear()
}
$EncText = '36167F3E-8CB2-44F9-9022-102F171FBC9A'; $Ssn = '4722C99A-C078-464A-968F-13AB5E8E318F'
$etGuid = @{}; foreach ( $r in Invoke-Sql "SELECT Name,Guid FROM EntityType WHERE Name IN ('Rock.Model.Person','Rock.Model.Group','Rock.Model.Campus','Rock.Model.Registration','Rock.Model.RegistrationRegistrant','Rock.Model.AttributeMatrixItem')" ) { $etGuid[$r.Name] = "$( $r.Guid )" }

# ---- FinancialPaymentDetail
if ( -not $s.fpd ) {
    $s.fpd = @()
    $cards = @(
        @{ n = 'normal'; NameOnCard = 'Testy McTestface'; ExpirationMonth = 1; ExpirationYear = 2031 }
        @{ n = 'unicode'; NameOnCard = $unicode; ExpirationMonth = 12; ExpirationYear = 2029 }
        @{ n = 'longest'; NameOnCard = 'N' * 159; ExpirationMonth = 9; ExpirationYear = 2099; note = '159 bytes is the longest name that fits. It encrypts to 240 characters. One more byte needs 264, and the column holds 256.' }
        @{ n = 'twoDigitYear'; NameOnCard = 'Two Digit Year'; ExpirationMonth = 7; ExpirationYear = 30 }
        @{ n = 'emptyName'; NameOnCard = ''; ExpirationMonth = 4; ExpirationYear = 2028 }
        @{ n = 'noCardData' }
    )
    foreach ( $c in $cards ) {
        $body = @{}; foreach ( $k in 'NameOnCard','ExpirationMonth','ExpirationYear' ) { if ( $c.ContainsKey( $k ) ) { $body[$k] = $c[$k] } }
        $body.AccountNumberMasked = '************0000'
        $r = Invoke-Rock Post '/api/v2/models/financialpaymentdetails' $body
        $s.fpd += @{ name = $c.n; id = $r.id; note = $c.note; values = $body }; Save-State $s
    }
}
foreach ( $f in $s.fpd ) {
    foreach ( $k in 'NameOnCard','ExpirationMonth','ExpirationYear' ) {
        $has = $f.values.ContainsKey( $k ); $v = "$( $f.values[$k] )"
        # Rock saves a two-digit year as four digits.
        if ( $k -eq 'ExpirationYear' -and $v.Length -eq 2 ) { $v = "20$v" }
        $fmt = if ( -not $has ) { 'null' } elseif ( $v -eq '' ) { 'empty' } else { 'normal' }
        Add-Item "paymentDetail/$( $f.name )/$k" 'FinancialPaymentDetail' "${k}Encrypted" $f.id -Format $fmt -Expected $( if ( $has ) { $v } ) -Action $( if ( $fmt -eq 'normal' ) { 'convert' } else { 'leaveAlone' } ) -Method rock -How 'REST v2 POST financialpaymentdetails' -Note $( if ( $k -eq 'NameOnCard' ) { $f.note } )
    }
}

# ---- FinancialTransaction check scans
if ( -not $s.checks ) {
    $s.checks = @()
    $type = Get-SqlValue "SELECT Id FROM DefinedValue WHERE Guid='2D607262-52D6-4724-910D-5C6E8FB89ACC'"
    $n = 0
    foreach ( $c in @( @{ n = 'normal'; m = 'd000000000d0000000001c 1001'; p = '000000000_0000000001_1001' }, @{ n = 'second'; m = 'd000000000d0000000002c 1002'; p = '000000000_0000000002_1002' }, @{ n = 'badRead'; m = 'd0000!0000d00!0c'; p = ''; status = 1 }, @{ n = 'empty'; m = ''; p = '' } ) ) {
        $n++
        $pd = Invoke-Rock Post '/api/v2/models/financialpaymentdetails' @{ AccountNumberMasked = 'x0000' }
        $id = Invoke-Rock Post '/api/FinancialTransactions/PostScanned' @{ FinancialTransaction = @{ TransactionDateTime = '2026-12-01T10:00:00'; TransactionTypeValueId = $type; FinancialPaymentDetailId = $pd.id; Summary = 'Key rotation test check'; MICRStatus = [int]$c.status }; ScannedCheckMicrData = $c.m; ScannedCheckMicrParts = $c.p }
        $s.checks += @{ name = $c.n; id = [int]$id; m = $c.m; p = $c.p }; Save-State $s
    }
}
foreach ( $c in $s.checks ) {
    foreach ( $x in @( @( 'CheckMicrEncrypted', $c.m ), @( 'CheckMicrParts', $c.p ) ) ) {
        $fmt = if ( $x[1] ) { 'normal' } else { 'empty' }
        Add-Item "check/$( $c.name )/$( $x[0] )" 'FinancialTransaction' $x[0] $c.id -Format $fmt -Expected $x[1] -Action $( if ( $x[1] ) { 'convert' } else { 'leaveAlone' } ) -Method rock -How 'REST v1 POST FinancialTransactions/PostScanned'
    }
}

# ---- Attributes with encrypted field types, on several entity types
Add-Attr personSecret $etGuid['Rock.Model.Person'] '' '' 'KrtSecret' $EncText '' -History
Add-Attr personPassword $etGuid['Rock.Model.Person'] '' '' 'KrtPassword' $EncText 'fake-default-password' @{ ispassword = 'True' }
Add-Attr personSsn $etGuid['Rock.Model.Person'] '' '' 'KrtSsn' $Ssn '' -History
Add-Attr groupSecret $etGuid['Rock.Model.Group'] '' '' 'KrtGroupSecret' $EncText "$unicode`r`n$multi" @{ numberofrows = '4' }
Add-Attr campusSecret $etGuid['Rock.Model.Campus'] '' '' 'KrtCampusSecret' $EncText $long
Add-Attr campusSsn $etGuid['Rock.Model.Campus'] '' '' 'KrtCampusSsn' $Ssn '000-00-1234'
Add-Attr globalSecret '00000000-0000-0000-0000-000000000000' '' '' 'KrtGlobalSecret' $EncText 'fake global default secret'
$a = $s.attributes

$cases = [ordered]@{ 5 = @( 'normal', 'fake-api-key-ABC123' ); 6 = @( 'oneCharacter', 'x' ); 7 = @( 'fifteenBytes', 'fifteen-bytes-x' ); 8 = @( 'sixteenBytes', 'sixteen-bytes-xx' ); 9 = @( 'unicode', $unicode ); 10 = @( 'multiLine', $multi ); 11 = @( 'long', $long ); 12 = @( 'edgeSpaces', '  spaces at both ends  ' ); 13 = @( 'json', '{"client":"fake","secret":"fake<&>\"quoted\""}' ); 14 = @( 'empty', '' ); 15 = @( 'spacesOnly', '   ' ); 16 = @( 'plusSlash', 'fake+secret/with==symbols' ) }
foreach ( $id in $cases.Keys ) {
    $c = $cases[[object]$id]
    if ( $c[0] -eq 'empty' -and -not $s.historyDone ) { Set-Attr people $id 'KrtSecret' $a.personSecret 'cleared afterwards' }
    Set-Attr people $id 'KrtSecret' $a.personSecret $c[1] "personEncryptedText/$( $c[0] )"
}
Set-Attr people 5 'KrtPassword' $a.personPassword 'fake-person-password' 'personPassword/normal'
$ssns = [ordered]@{ 5 = '000-12-3456'; 6 = '000987654'; 9 = '666-00-0000' }
foreach ( $id in $ssns.Keys ) { Set-Attr people $id 'KrtSsn' $a.personSsn $ssns[[object]$id] "personSsn/$id" 'Made-up number in a range that is never issued.' }

Set-Attr people 17 'KrtSecret' $a.personSecret 'stored as plain text' 'personEncryptedText/plainText' 'An Encrypted Text field may hold a value that is not encrypted.' -Plain
Set-Attr people 18 'KrtSsn' $a.personSsn '000-77-7777' 'personSsn/plainText' 'An SSN field may hold a value that is not encrypted.' -Plain
Invoke-Queue

# Save more than once so Rock writes AttributeValueHistorical rows.
if ( -not $s.historyDone ) {
    foreach ( $v in 'fake-history-1', $unicode, $long, '', 'fake-api-key-ABC123' ) { Set-Attr people 5 'KrtSecret' $a.personSecret $v }
    foreach ( $v in '000-11-1111', '000-12-3456' ) { Set-Attr people 5 'KrtSsn' $a.personSsn $v }
    Invoke-Queue
    $s.historyDone = $true; Save-State $s
}
$group = Invoke-Sql "SELECT TOP 2 g.Id FROM [Group] g JOIN GroupType t ON t.Id=g.GroupTypeId WHERE t.Guid='50FCFB30-F51A-49DF-86F4-2B176EA1820B' ORDER BY g.Id"
if ( $group ) { Set-Attr groups $group[0].Id 'KrtGroupSecret' $a.groupSecret $multi 'groupEncryptedText/multiLine' }
Set-Attr campuses 1 'KrtCampusSecret' $a.campusSecret 'fake campus secret' 'campusEncryptedText/normal'

# Global attribute value: AttributeValue row with no EntityId.
Invoke-Rock Patch "/api/v2/models/blocks/$( $s.blocks.attributes.id )/attributevalues" @{ AllowSettingofValues = 'True' } | Out-Null
$gGuid = "$( Get-SqlValue 'SELECT Guid FROM Attribute WHERE Id=@i' @{ i = $a.globalSecret } )"
Invoke-BlockAction $s.pageGuid $s.blocks.attributes.guid 'SaveEditAttributeValue' @{ attributeGuid = $gGuid; value = 'fake global secret value' } | Out-Null
Add-Item 'globalAttribute/value' 'AttributeValue' 'Value' ( Get-SqlValue 'SELECT Id FROM AttributeValue WHERE AttributeId=@a' @{ a = $a.globalSecret } ) -Format normal -Expected 'fake global secret value' -Action convert -Method rock -How 'Attributes block, SaveEditAttributeValue' -Note 'EntityId is NULL.'

# Workflow with the SSN attribute that ships with Rock. Written with SQL, because the REST v2 "create workflow" call never returns on 17.14.1.
if ( -not $s.workflowId ) {
    $wt = [int]( Get-SqlValue 'SELECT EntityTypeQualifierValue FROM Attribute WHERE Id=1342' )
    $s.workflowId = [int]( Get-SqlValue "INSERT INTO [Workflow] ([WorkflowTypeId],[Name],[Status],[IsProcessing],[ActivatedDateTime],[CompletedDateTime],[WorkflowIdNumber],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES (@t,'Key Rotation Test (never processed)','Completed',0,GETDATE(),GETDATE(),1,NEWID(),GETDATE())" @{ t = $wt } )
    $s.workflowSsnValueId = [int]( Get-SqlValue "INSERT INTO [AttributeValue] ([IsSystem],[AttributeId],[EntityId],[Value],[Guid],[CreatedDateTime],[IsPersistedValueDirty],[PersistedTextValue],[PersistedHtmlValue],[PersistedCondensedTextValue],[PersistedCondensedHtmlValue]) OUTPUT INSERTED.[Id] VALUES (0,1342,@e,@v,NEWID(),GETDATE(),0,'xxx-xx-5555','xxx-xx-5555','xxx-xx-5555','xxx-xx-5555')" @{ e = $s.workflowId; v = ( Protect-Value '000-55-5555' ) } )
    Save-State $s
}
Add-Item 'workflowSsn/normal' 'AttributeValue' 'Value' $s.workflowSsnValueId -Format normal -Expected '000-55-5555' -Action convert -Method sql -How 'SQL insert'

# ---- Power BI accounts, gateways, AI provider
function New-Entity( [string]$StateKey, [string]$Model, [hashtable]$Body ) {
    if ( -not $s[$StateKey] ) { $s[$StateKey] = ( Invoke-Rock Post "/api/v2/models/$Model" $Body ).id; Save-State $s }
    return [int]$s[$StateKey]
}
$pbi = New-Entity powerBiId definedvalues @{ DefinedTypeId = 69; IsSystem = $false; Order = 0; Value = 'Key Rotation Test Power BI'; IsActive = $true }
Set-Attr definedvalues $pbi ClientSecret 2246 'fake-powerbi-client-secret' 'powerBi/ClientSecret'
Set-Attr definedvalues $pbi AccessToken 2247 ( 'fake.access.token.' + ( 'Ab9-' * 400 ) ) 'powerBi/AccessToken'
Set-Attr definedvalues $pbi RefreshToken 2248 ( 'fake.refresh.token.' + ( 'Zz0_' * 250 ) ) 'powerBi/RefreshToken'
$nmi = New-Entity nmiGatewayId financialgateways @{ Name = 'Key Rotation Test NMI (inactive)'; EntityTypeId = 262; IsActive = $false }
Set-Attr financialgateways $nmi SecurityKey 8023 'fake-nmi-security-key' 'gatewayNmi/SecurityKey'
Set-Attr financialgateways $nmi AdminPassword 8025 'fake-nmi-password' 'gatewayNmi/AdminPassword'
$ai = New-Entity aiProviderId aiproviders @{ Name = 'Key Rotation Test AI (inactive)'; ProviderComponentEntityTypeId = 1012; IsSystem = $false; Order = 0; IsActive = $false }
Set-Attr aiproviders $ai SecretKey 7932 'sk-fake-not-a-real-key' 'aiProvider/SecretKey'

Invoke-Queue
Save-Items

# ---- System settings. The chat API key stays blank, which keeps chat off, so Rock never calls the chat service.
$chat = @{ p = '03FA9A18-545E-4158-AEA8-2C78AE582C50'; b = '86E90886-01F5-4DA3-8162-0811A5A38F41' }
Invoke-BlockAction $chat.p $chat.b 'SaveChatConfiguration' @{ bag = @{ apiKey = ''; apiSecret = 'fake-chat-secret-0123456789'; areChatProfilesVisible = $true; isOpenDirectMessagingAllowed = $true; chatBadgeDataViews = @() } } | Out-Null
$chatId = Get-SqlValue "SELECT Id FROM Attribute WHERE [Key]='core_ChatConfiguration' AND EntityTypeQualifierColumn='SystemSetting'"
Add-Item 'chat/ApiSecret' 'Attribute' 'DefaultValue' $chatId -Path 'ApiSecret' -Format normal -Expected 'fake-chat-secret-0123456789' -Action convert -Method rock -How 'Chat Configuration block, SaveChatConfiguration' -Note 'ApiKey is blank on purpose, so chat stays off and Rock never calls the chat service.'
$cfg = @{ p = '7BFD28F2-6B90-4191-B7C1-2CDBFA23C3FA'; b = '9001B7E0-A26D-4ADE-9E7A-CA4DE3CA83CE' }
Invoke-BlockAction $cfg.p $cfg.b 'SaveObservabilityConfiguration' @{ bag = @{ enabledFeatures = 0; endpoint = ''; endpointProtocol = ''; traceLevel = 0; maximumAttributeLength = $null; spanCountLimit = $null; includeQueryStatements = $false; targetedQueries = @(); endpointHeaders = @( @{ value = 'api-key'; text = 'fake-observability-key' } ) } } | Out-Null
$obs = Invoke-Sql "SELECT Id,DefaultValue V FROM Attribute WHERE [Key]='core_ObservabilityEndpointHeaders' AND EntityTypeQualifierColumn='SystemSetting'"
$obsText = Unprotect-Value $obs.V
if ( $obsText -notmatch 'fake-observability-key' ) { throw 'The observability headers were not saved as expected.' }
Add-Item 'systemSetting/core_ObservabilityEndpointHeaders' 'Attribute' 'DefaultValue' $obs.Id -Format normal -Expected $obsText -Action convert -Method rock -How 'System Configuration block, SaveObservabilityConfiguration' -Note 'No endpoint is set, so nothing is sent.'
Save-Items
"Items so far: $( $items.Count )"
