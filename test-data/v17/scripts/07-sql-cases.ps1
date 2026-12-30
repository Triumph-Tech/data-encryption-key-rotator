# Cases Rock can't produce, or that would contact an outside service if saved through the site. All SQL.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
$s = Read-State
if ( -not $s.sql ) { $s.sql = @{} }
$q = $s.sql
$random = [byte[]]::new( 32 ); [Security.Cryptography.RandomNumberGenerator]::Fill( $random )
function Rock-Encrypt( [string[]]$Texts ) { $r = Invoke-RockCrypto @( $Texts | ForEach-Object { @{ op = "encrypt"; text = $_ } } ); return , [string[]]$r }
function New-Id( [string]$Key, [string]$Sql, [hashtable]$P = @{} ) { if ( -not $q[$Key] ) { $q[$Key] = [int]( Get-SqlValue $Sql $P ); Save-State $s }; return $q[$Key] }
$viaDll = "Encrypted by the site's Rock.dll, written with SQL"

# ---- System settings. Saving the store key in Rock calls the Rock Shop, and the address settings may hold real shared keys, so SQL writes fakes.
if ( -not $q.settingsDone ) {
    $c = Rock-Encrypt 'fake-smarty-auth-id-0001', 'fake-smarty-auth-token-that-is-long-enough-to-be-shortened-0002', 'fake-store-organization-key-0003', 'fake-older-store-organization-key-0000'
    function Get-Short( [string]$T ) { if ( $T.Length -gt 100 ) { return $T.Substring( 0, 97 ) + '...' }; return $T }
    $upd = 'UPDATE [Attribute] SET [DefaultValue]=@v,[DefaultPersistedTextValue]=@v,[DefaultPersistedHtmlValue]=@v,[DefaultPersistedCondensedTextValue]=@c,[DefaultPersistedCondensedHtmlValue]=@v WHERE [Id]=@i'
    Invoke-Sql $upd @{ v = $c[0]; c = ( Get-Short $c[0] ); i = 7471 } | Out-Null
    Invoke-Sql $upd @{ v = $c[1]; c = ( Get-Short $c[1] ); i = 7472 } | Out-Null
    $null = New-Id storeKey "INSERT INTO [Attribute] ([IsSystem],[FieldTypeId],[EntityTypeId],[EntityTypeQualifierColumn],[EntityTypeQualifierValue],[Key],[Name],[Order],[IsGridColumn],[DefaultValue],[IsMultiValue],[IsRequired],[AllowSearch],[IsIndexEnabled],[IsAnalytic],[IsAnalyticHistory],[IsActive],[EnableHistory],[ShowOnBulk],[IsPublic],[IsDefaultPersistedValueDirty],[IsSuppressHistoryLogging],[Guid],[CreatedDateTime],[DefaultPersistedTextValue],[DefaultPersistedHtmlValue],[DefaultPersistedCondensedTextValue],[DefaultPersistedCondensedHtmlValue]) OUTPUT INSERTED.[Id] VALUES (0,1,NULL,'SystemSetting','','StoreOrganizationKey','Store Organization Key',0,0,@v,0,0,0,0,0,0,1,0,0,0,0,0,NEWID(),GETDATE(),@o,@o,@o,@o)" @{ v = $c[2]; o = $c[3] }
    $q.settingsDone = $true; Save-State $s
}
Add-Item 'systemSetting/core_SmartyStreetsAuthID' Attribute DefaultValue 7471 -Format normal -Expected 'fake-smarty-auth-id-0001' -Action convert -Method sql -How $viaDll -Note "This replaced Rock's shipped value."
Add-Item 'systemSetting/core_SmartyStreetsAuthToken' Attribute DefaultValue 7472 -Format normal -Expected 'fake-smarty-auth-token-that-is-long-enough-to-be-shortened-0002' -Action convert -Method sql -How $viaDll -Note "This replaced Rock's shipped value. The condensed text copy is shortened."
Add-Item 'systemSetting/StoreOrganizationKey' Attribute DefaultValue $q.storeKey -Format normal -Expected 'fake-store-organization-key-0003' -Action convert -Method sql -How $viaDll -Note 'Its display copies hold an older encrypted value, as on sites that saved this setting before 17.12.0.'
$rsa = Unprotect-Value ( Get-SqlValue 'SELECT DefaultValue FROM Attribute WHERE Id=6799' )
Add-Item 'systemSetting/OpenIdConnectRsaKeys' Attribute DefaultValue 6799 -Format normal -Expected $rsa -HideText -Action convert -Method rock -How 'Rock created this itself before any test data was added' -Note "The text is this site's private signing key, so only its length and hash are recorded. The condensed text copy is shortened."

# ---- Problem rows. A random key that is never saved makes the values that no key can decrypt.
function Add-Value( [string]$Key, [int]$AttributeId, [int]$EntityId, [string]$Value ) {
    return New-Id $Key "INSERT INTO [AttributeValue] ([IsSystem],[AttributeId],[EntityId],[Value],[Guid],[CreatedDateTime],[IsPersistedValueDirty],[PersistedTextValue],[PersistedHtmlValue],[PersistedCondensedTextValue],[PersistedCondensedHtmlValue]) OUTPUT INSERTED.[Id] VALUES (0,@a,@e,@v,NEWID(),GETDATE(),0,'Attribute not supported','Attribute not supported','Attribute not supported','Attribute not supported')" @{ a = $AttributeId; e = $EntityId; v = $Value }
}
$aes = [Security.Cryptography.Aes]::Create(); $aes.Key = $keyBytes; $aes.GenerateIV()
$badUtf8 = [Convert]::ToBase64String( [byte[]]( [BitConverter]::GetBytes( 16 ) + $aes.IV + $aes.EncryptCbc( [byte[]]( 0x66, 0xC3, 0x28, 0xFF ), $aes.IV, 'PKCS7' ) ) )
$good = Protect-Value 'a value that gets cut short'
$lost = Protect-Value 'nobody can read this' $random
$a = $s.attributes
$bad = @(
    @{ k = 'badRandomKey'; a = $a.personSecret; e = 19; v = $lost; why = 'No key decrypts the value' }
    @{ k = 'badInvalidUtf8'; a = $a.personSecret; e = 20; v = $badUtf8; why = 'The current key decrypts it, but the result is not valid UTF-8 text' }
    @{ k = 'badCutShort'; a = $a.personSecret; e = 21; v = $good.Substring( 0, 40 ); why = 'Damaged value: cut short' }
    @{ k = 'badSsn'; a = $a.personSsn; e = 22; v = ( Protect-Value '000-99-9999' $random ); why = 'No key decrypts the value' }
)
foreach ( $b in $bad ) { $null = Add-Value $b.k $b.a $b.e $b.v; Add-Item "problem/$( $b.k )" AttributeValue Value $q[$b.k] -Format text -Expected ( Get-SqlValue 'SELECT Value FROM AttributeValue WHERE Id=@i' @{ i = $q[$b.k] } ) -Action report -Method sql -How 'SQL insert' -Reason $b.why -Note 'expectedText is the stored value, which must stay the same.' }
$null = New-Id badHistory "INSERT INTO [AttributeValueHistorical] ([AttributeValueId],[Value],[EffectiveDateTime],[ExpireDateTime],[CurrentRowIndicator],[Guid]) OUTPUT INSERTED.[Id] VALUES (@a,@v,GETDATE(),'9999-01-01',1,NEWID())" @{ a = $q.badRandomKey; v = $lost }
$null = New-Id badCard "INSERT INTO [FinancialPaymentDetail] ([AccountNumberMasked],[NameOnCardEncrypted],[ExpirationMonthEncrypted],[ExpirationYearEncrypted],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES ('x0000',@n,@m,@y,NEWID(),GETDATE())" @{ n = $lost; m = ( Protect-Value '5' ); y = ( Protect-Value '2030' ) }
$x = 'SQL insert'
Add-Item 'problem/historyRandomKey' AttributeValueHistorical Value $q.badHistory -Format text -Expected ( Get-SqlValue 'SELECT Value FROM AttributeValueHistorical WHERE Id=@i' @{ i = $q.badHistory } ) -Action report -Method sql -How $x -Reason 'No key decrypts the value'
Add-Item 'problem/cardName' FinancialPaymentDetail NameOnCardEncrypted $q.badCard -Format text -Expected ( Get-SqlValue 'SELECT NameOnCardEncrypted FROM FinancialPaymentDetail WHERE Id=@i' @{ i = $q.badCard } ) -Action report -Method sql -How $x -Reason 'No key decrypts the value' -Note 'The month and year in the same row are good. Decide in the design whether good columns beside a bad one are converted.'
Add-Item 'problem/cardMonth' FinancialPaymentDetail ExpirationMonthEncrypted $q.badCard -Format normal -Expected '5' -Action convert -Method sql -How $x -Note 'Same row as problem/cardName.'
Add-Item 'problem/cardYear' FinancialPaymentDetail ExpirationYearEncrypted $q.badCard -Format normal -Expected '2030' -Action convert -Method sql -How $x -Note 'Same row as problem/cardName.'

# Signature documents Rock doesn't normally write
$sd = "INSERT INTO [SignatureDocument] ([SignatureDocumentTemplateId],[Name],[Status],[InviteCount],[SignatureDataEncrypted],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES (@t,@n,0,0,@v,NEWID(),GETDATE())"
$c = $null; if ( -not $q.sdShort ) { $c = Rock-Encrypt 'data:image/png;base64,ZmFrZQ==' }
$null = New-Id sdNull $sd @{ t = $s.reg.drawnTemplate; n = 'Key Rotation Test unsigned'; v = $null }
$null = New-Id sdShort $sd @{ t = $s.reg.drawnTemplate; n = 'Key Rotation Test short'; v = $( if ( $c ) { $c[0] } ) }
$null = New-Id sdBad $sd @{ t = $s.reg.drawnTemplate; n = 'Key Rotation Test unreadable'; v = ( Protect-Value 'lost signature' $random ) }
$col = 'SignatureDataEncrypted'
Add-Item 'signatureDocument/unsigned' SignatureDocument $col $q.sdNull -Format null -Action leaveAlone -Method sql -How $x
Add-Item 'signatureDocument/short' SignatureDocument $col $q.sdShort -Format normal -Expected 'data:image/png;base64,ZmFrZQ==' -Action convert -Method sql -How $viaDll
Add-Item 'signatureDocument/unreadable' SignatureDocument $col $q.sdBad -Format text -Expected ( Get-SqlValue 'SELECT SignatureDataEncrypted FROM SignatureDocument WHERE Id=@i' @{ i = $q.sdBad } ) -Action report -Method sql -How $x -Reason 'No key decrypts the value'

# ---- Made-up plugin tables
if ( -not $q.pluginDone ) {
    Invoke-Sql @"
CREATE TABLE [_com_example_KeyRotation_Kiosk] ( [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL, [ApiToken] NVARCHAR(500) NULL, [ApiTokenAnsi] VARCHAR(200) NULL );
CREATE TABLE [_com_example_KeyRotation_SyncLog] ( [Id] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY, [LoggedDateTime] DATETIME NOT NULL, [Payload] NVARCHAR(MAX) NULL );
CREATE TABLE [_com_example_KeyRotation_CompositeKey] ( [KioskCode] NVARCHAR(20) NOT NULL, [Slot] INT NOT NULL, [Secret] NVARCHAR(500) NULL, PRIMARY KEY ( [KioskCode], [Slot] ) );
CREATE TABLE [_com_example_KeyRotation_GuidKey] ( [RowGuid] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY, [Secret] NVARCHAR(500) NULL );
CREATE TABLE [_com_example_KeyRotation_NoKey] ( [Name] NVARCHAR(50) NULL, [Secret] NVARCHAR(500) NULL );
CREATE TABLE [_com_example_KeyRotation_Note] ( [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY, [Body] NVARCHAR(MAX) NULL );
CREATE TABLE [_com_example_KeyRotation_Purpose] ( [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY, [Token] NVARCHAR(500) NULL );
CREATE TABLE [_com_example_KeyRotation_Hidden] ( [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY, [XmlData] XML NULL, [BinaryData] VARBINARY(MAX) NULL );
"@ | Out-Null
    $q.pluginDone = $true; Save-State $s
}
$pre = '_com_example_KeyRotation_'
if ( -not $q.pluginRows ) {
    foreach ( $t in "Kiosk","SyncLog","CompositeKey","GuidKey","NoKey","Note","Purpose","Hidden" ) { Invoke-Sql "TRUNCATE TABLE [${pre}$t]" | Out-Null }
    $c = Rock-Encrypt 'fake-kiosk-token-1', 'fake kiosk token 2 with é and 日本', 'fake-ansi-token-1', 'fake-log-payload-1', 'fake-log-payload-2', 'fake-composite-secret-1', 'fake-composite-secret-2', 'fake-guid-row-secret', 'fake-no-key-secret', 'fake-embedded-secret-1', 'fake-embedded-secret-2', 'fake-xml-secret', 'fake-binary-secret'
    Invoke-Sql "INSERT INTO [${pre}Kiosk] ([Name],[ApiToken],[ApiTokenAnsi]) VALUES ('Lobby',@a,@b),('Unicode',@c,NULL),('Empty','',''),('Null',NULL,NULL)" @{ a = $c[0]; b = $c[2]; c = $c[1] } | Out-Null
    Invoke-Sql "INSERT INTO [${pre}SyncLog] ([LoggedDateTime],[Payload]) VALUES (GETDATE(),@a),(GETDATE(),@b),(GETDATE(),'Nothing sent')" @{ a = $c[3]; b = $c[4] } | Out-Null
    Invoke-Sql "INSERT INTO [${pre}CompositeKey] VALUES ('LOBBY',1,@a),('LOBBY',2,@b)" @{ a = $c[5]; b = $c[6] } | Out-Null
    Invoke-Sql "INSERT INTO [${pre}GuidKey] VALUES ('6B1F0E52-9C53-4C0E-8D7B-0B7A5D1E2F33',@a)" @{ a = $c[7] } | Out-Null
    Invoke-Sql "INSERT INTO [${pre}NoKey] VALUES ('Only row',@a)" @{ a = $c[8] } | Out-Null
    Invoke-Sql "INSERT INTO [${pre}Note] ([Body]) VALUES (@a),(@b),('EAAAA-1234 is the made-up part number for the lobby printer.'),('EAAAAlooksLikeBase64ButIsNot')" @{ a = "Token=$( $c[9] );Server=kiosk.example.invalid"; b = "{`"token`":`"$( $c[10] )`",`"other`":1}" } | Out-Null
    Invoke-Sql "INSERT INTO [${pre}Purpose] ([Token]) VALUES (@a)" @{ a = ( Protect-ForPurpose 'fake purpose token' 'com.example.KeyRotation.Token' ) } | Out-Null
    Invoke-Sql "INSERT INTO [${pre}Hidden] ([XmlData],[BinaryData]) VALUES (@a,CONVERT(VARBINARY(MAX),@b))" @{ a = "<settings><token>$( $c[11] )</token></settings>"; b = $c[12] } | Out-Null
    $q.pluginRows = $true; Save-State $s
}
Add-Item 'plugin/kiosk/1' "${pre}Kiosk" ApiToken 1 -Format normal -Expected 'fake-kiosk-token-1' -Action convert -Method sql -How $viaDll -Note 'Unknown location. Choose convert for this column.'
Add-Item 'plugin/kiosk/2' "${pre}Kiosk" ApiToken 2 -Format normal -Expected 'fake kiosk token 2 with é and 日本' -Action convert -Method sql -How $viaDll -Note 'Unknown location. Choose convert for this column.'
Add-Item 'plugin/kiosk/3' "${pre}Kiosk" ApiToken 3 -Format empty -Expected '' -Action leaveAlone -Method sql -How $x
Add-Item 'plugin/kiosk/4' "${pre}Kiosk" ApiToken 4 -Format null -Action leaveAlone -Method sql -How $x
Add-Item 'plugin/kioskAnsi/1' "${pre}Kiosk" ApiTokenAnsi 1 -Format normal -Expected 'fake-ansi-token-1' -Action convert -Method sql -How $viaDll -Note 'Unknown location in a VARCHAR column. Choose convert for this column.'
foreach ( $i in 1, 2 ) { Add-Item "plugin/syncLog/$i" "${pre}SyncLog" Payload $i -Format normal -Expected "fake-log-payload-$i" -Action leaveAlone -Method sql -How $viaDll -Reason 'Log table' -Note 'Unknown location. Choose ignore for this column. The key is BIGINT.' }
$np = 'No single whole-number primary key'
foreach ( $i in 1, 2 ) { Add-Item "plugin/compositeKey/$i" "${pre}CompositeKey" Secret "KioskCode=LOBBY,Slot=$i" -Format normal -Expected "fake-composite-secret-$i" -Action report -Method sql -How $viaDll -Reason $np }
Add-Item 'plugin/guidKey' "${pre}GuidKey" Secret 'RowGuid=6B1F0E52-9C53-4C0E-8D7B-0B7A5D1E2F33' -Format normal -Expected 'fake-guid-row-secret' -Action report -Method sql -How $viaDll -Reason $np
Add-Item 'plugin/noKey' "${pre}NoKey" Secret 'Name=Only row' -Format normal -Expected 'fake-no-key-secret' -Action report -Method sql -How $viaDll -Reason $np
Add-Item 'plugin/embedded/1' "${pre}Note" Body 1 -Path 'after "Token="' -Format normal -Expected 'fake-embedded-secret-1' -Action report -Method sql -How $viaDll -Reason 'Encrypted text inside longer text'
Add-Item 'plugin/embedded/2' "${pre}Note" Body 2 -Path 'token' -Format normal -Expected 'fake-embedded-secret-2' -Action report -Method sql -How $viaDll -Reason 'Encrypted text inside longer text'
Add-Item 'plugin/harmless/sentence' "${pre}Note" Body 3 -Format text -Expected 'EAAAA-1234 is the made-up part number for the lobby printer.' -Action leaveAlone -Method sql -How $x -Reason 'Likely false match'
Add-Item 'plugin/harmless/word' "${pre}Note" Body 4 -Format text -Expected 'EAAAAlooksLikeBase64ButIsNot' -Action leaveAlone -Method sql -How $x -Reason 'Likely false match'
Add-Item 'plugin/purpose' "${pre}Purpose" Token 1 -Format purpose -Purpose 'com.example.KeyRotation.Token' -Expected 'fake purpose token' -Action report -Method sql -How 'Encrypted by lib.ps1, inserted with SQL' -Reason 'Purpose-encrypted value in an unknown location'
Add-Item 'plugin/xml' "${pre}Hidden" XmlData 1 -Path '/settings/token' -Format normal -Expected 'fake-xml-secret' -Action leaveAlone -Method sql -How $viaDll -Note 'Blind spot: the scan does not read XML columns.'
Add-Item 'plugin/binary' "${pre}Hidden" BinaryData 1 -Path '(UTF-16 bytes)' -Format normal -Expected 'fake-binary-secret' -Action leaveAlone -Method sql -How $viaDll -Note 'Blind spot: the scan does not read binary columns.'
Save-Items
"Items: $( $items.Count )"
