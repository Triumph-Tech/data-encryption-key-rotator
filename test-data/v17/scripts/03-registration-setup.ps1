# Creates the templates, matrix and attributes that the registration data needs. None of these rows hold encrypted values, except the
# matrix item values. Rock's own block creates the attributes. Emails are blank and Notify is 0, so a registration sends nothing.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
Connect-Rock
$s = Read-State
if ( -not $s.reg ) { $s.reg = @{} }
$g = $s.reg
function New-Row( [string]$Key, [string]$Sql, [hashtable]$P = @{} ) {
    if ( -not $g[$Key] ) { $g[$Key] = [int]( Get-SqlValue $Sql $P ); Save-State $s }
    return $g[$Key]
}
$mt = New-Row matrixTemplate "INSERT INTO [AttributeMatrixTemplate] ([Name],[IsActive],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES ('Key Rotation Test Matrix',1,NEWID(),GETDATE())"
$drawn = New-Row drawnTemplate "INSERT INTO [SignatureDocumentTemplate] ([Name],[IsActive],[SignatureType],[IsValidInFuture],[BinaryFileTypeId],[DocumentTerm],[LavaTemplate],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES ('Key Rotation Test Drawn',1,1,0,12,'Release','<html><body><h1>Made-up release</h1><p>Nothing here is real.</p></body></html>',NEWID(),GETDATE())"
$typed = New-Row typedTemplate "INSERT INTO [SignatureDocumentTemplate] ([Name],[IsActive],[SignatureType],[IsValidInFuture],[BinaryFileTypeId],[DocumentTerm],[LavaTemplate],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES ('Key Rotation Test Typed',1,0,0,12,'Release','<html><body><h1>Made-up typed release</h1></body></html>',NEWID(),GETDATE())"
$gw = New-Row redirectGateway "INSERT INTO [FinancialGateway] ([Name],[EntityTypeId],[IsActive],[BatchTimeOffsetTicks],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES ('Key Rotation Test Redirect (local only)',1223,1,0,NEWID(),GETDATE())"
$tpl = "INSERT INTO [RegistrationTemplate] ([Name],[GroupMemberStatus],[Cost],[MinimumInitialPayment],[LoginRequired],[RegistrantsSameFamily],[AllowMultipleRegistrants],[MaxRegistrants],[IsActive],[Notify],[AddPersonNote],[AllowGroupPlacement],[AllowExternalRegistrationUpdates],[SignatureDocumentAction],[ShowCurrentFamilyMembers],[WaitListEnabled],[RegistrarOption],[Description],[IsRegistrationMeteringEnabled],[ShowSmsOptIn],[IsPaymentPlanAllowed],[RequiredSignatureDocumentTemplateId],[FinancialGatewayId],[SetCostOnInstance],[RegistrationTerm],[RegistrantTerm],[FeeTerm],[DiscountCodeTerm],[SuccessTitle],[SuccessText],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES (@n,1,@c,@c,0,2,1,10,1,0,0,0,1,1,0,0,0,'Made-up test data',0,0,0,@d,@g,0,'Registration','Registrant','Fee','Code','Done','Done',NEWID(),GETDATE())"
$t1 = New-Row freeTemplate $tpl @{ n = 'Key Rotation Test Free Event'; c = 0; d = $drawn; g = $null }
$t2 = New-Row paidTemplate $tpl @{ n = 'Key Rotation Test Paid Event'; c = 50; d = $typed; g = $gw }
$inst = "INSERT INTO [RegistrationInstance] ([Name],[RegistrationTemplateId],[IsActive],[ReminderSent],[TimeoutIsEnabled],[AccountId],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES (@n,@t,1,1,0,4,NEWID(),GETDATE())"
$i1 = New-Row freeInstance $inst @{ n = 'Key Rotation Test Free 2026'; t = $t1 }
$i2 = New-Row paidInstance $inst @{ n = 'Key Rotation Test Paid 2026'; t = $t2 }

$et = @{}; foreach ( $r in Invoke-Sql "SELECT Name,Guid FROM EntityType WHERE Name IN ('Rock.Model.Person','Rock.Model.Registration','Rock.Model.RegistrationRegistrant','Rock.Model.AttributeMatrixItem')" ) { $et[$r.Name] = "$( $r.Guid )" }
$text = '9C204CD0-1233-41C5-818A-C5DA439445AA'; $enc = '36167F3E-8CB2-44F9-9022-102F171FBC9A'; $ssn = '4722C99A-C078-464A-968F-13AB5E8E318F'; $matrix = 'F16FC460-DC1E-4821-9012-5F21F974C677'
function New-Attr( [string]$StateKey, [string]$Entity, [string]$Col, [string]$Val, [string]$Key, [string]$Type, [hashtable]$Config = @{} ) {
    if ( -not $s.attributes[$StateKey] ) {
        $bag = @{ name = "Key Rotation Test $Key"; key = $Key; description = 'Made-up test attribute'; isActive = $true; isPublic = $true; fieldTypeGuid = $Type; realFieldTypeGuid = $Type; configurationValues = $Config; defaultValue = ''; categories = @() }
        $null = Invoke-BlockAction $s.pageGuid $s.blocks.attributes.guid 'SaveEditAttribute' @{ entityTypeGuid = $et["Rock.Model.$Entity"]; entityTypeQualifierColumn = $Col; entityTypeQualifierValue = $Val; attribute = $bag }
        $s.attributes[$StateKey] = [int]( Get-SqlValue 'SELECT TOP 1 Id FROM Attribute WHERE [Key]=@k ORDER BY Id DESC' @{ k = $Key } ); Save-State $s
    }
    return $s.attributes[$StateKey]
}
$aItem = New-Attr itemText AttributeMatrixItem AttributeMatrixTemplateId "$mt" 'KrtItemText' $text
$aItemS = New-Attr itemSecret AttributeMatrixItem AttributeMatrixTemplateId "$mt" 'KrtItemSecret' $enc
# The block takes the matrix template's Guid here and saves its Id.
$mtGuidConfig = @{ attributematrixtemplate = "$( Get-SqlValue 'SELECT Guid FROM AttributeMatrixTemplate WHERE Id=@i' @{ i = $mt } )" }
$aPm = New-Attr personMatrix Person '' '' 'KrtMatrix' $matrix $mtGuidConfig
$aRm = New-Attr registrationMatrix Registration RegistrationTemplateId "$t1" 'KrtRegMatrix' $matrix $mtGuidConfig
$aRs = New-Attr registrantSecret RegistrationRegistrant RegistrationTemplateId "$t1" 'KrtRegistrantSecret' $enc
$aRn = New-Attr registrantSsn RegistrationRegistrant RegistrationTemplateId "$t1" 'KrtRegistrantSsn' $ssn

foreach ( $t in @( @( 'free', $t1 ), @( 'paid', $t2 ) ) ) {
    $f = New-Row "$( $t[0] )Form" "INSERT INTO [RegistrationTemplateForm] ([Name],[RegistrationTemplateId],[Order],[Guid]) OUTPUT INSERTED.[Id] VALUES ('Form',@t,0,NEWID())" @{ t = $t[1] }
    $fields = @( @( 'First', 0, 0, $null ), @( 'Last', 0, 1, $null ), @( 'Email', 0, 4, $null ), @( 'Matrix', 1, 0, $aPm ) )
    if ( $t[0] -eq 'free' ) { $fields += , @( 'Secret', 4, 0, $aRs ); $fields += , @( 'Ssn', 4, 0, $aRn ) }
    $o = 0
    foreach ( $x in $fields ) {
        $null = New-Row "$( $t[0] )Field$( $x[0] )" "INSERT INTO [RegistrationTemplateFormField] ([RegistrationTemplateFormId],[FieldSource],[PersonFieldType],[AttributeId],[IsSharedValue],[ShowCurrentValue],[IsGridField],[IsRequired],[Order],[IsInternal],[ShowOnWaitlist],[IsLockedIfValuesExist],[Guid]) OUTPUT INSERTED.[Id] VALUES (@f,@s,@p,@a,0,1,0,0,@o,0,1,0,NEWID())" @{ f = $f; s = $x[1]; p = $x[2]; a = $x[3]; o = $o }
        $o++
    }
}

# A matrix with two rows for the admin person, so the registration page has a saved matrix to make a key for.
if ( -not $g.matrixId ) {
    $g.matrixId = [int]( Get-SqlValue 'INSERT INTO [AttributeMatrix] ([AttributeMatrixTemplateId],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES (@t,NEWID(),GETDATE())' @{ t = $mt } )
    $c = Invoke-RockCrypto @( @{ op = 'encrypt'; text = 'fake matrix secret 1' }, @{ op = 'encrypt'; text = 'fake matrix secret 2' } )
    $g.matrixValueIds = @()
    foreach ( $n in 0, 1 ) {
        $item = [int]( Get-SqlValue 'INSERT INTO [AttributeMatrixItem] ([AttributeMatrixId],[AttributeMatrixTemplateId],[Order],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES (@m,@t,@o,NEWID(),GETDATE())' @{ t = $mt; m = $g.matrixId; o = $n } )
        foreach ( $v in @( @( $aItem, "Matrix row $( $n + 1 )" ), @( $aItemS, $c[$n] ) ) ) {
            $id = [int]( Get-SqlValue 'INSERT INTO [AttributeValue] ([IsSystem],[AttributeId],[EntityId],[Value],[Guid],[CreatedDateTime],[IsPersistedValueDirty]) OUTPUT INSERTED.[Id] VALUES (0,@a,@e,@v,NEWID(),GETDATE(),1)' @{ a = $v[0]; e = $item; v = $v[1] } )
            if ( $v[0] -eq $aItemS ) { $g.matrixValueIds += $id }
        }
    }
    Save-State $s
}
if ( -not ( Get-SqlValue "SELECT Id FROM AttributeValue WHERE AttributeId=@a AND EntityId=1 AND Value<>''" @{ a = $aPm } ) ) {
    $guid = "$( Get-SqlValue 'SELECT Guid FROM AttributeMatrix WHERE Id=@i' @{ i = $g.matrixId } )"
    Invoke-Rock Patch '/api/v2/models/people/1/attributevalues' @{ KrtMatrix = $guid } | Out-Null
}
$k = 0; foreach ( $id in $g.matrixValueIds ) { $k++; Add-Item "matrixItem/secret$k" 'AttributeValue' 'Value' $id -Format normal -Expected "fake matrix secret $k" -Action convert -Method sql -How "Encrypted by the site's Rock.dll, inserted with SQL" }
Save-Items
"registration setup: $( ConvertTo-Json $g -Compress )"
