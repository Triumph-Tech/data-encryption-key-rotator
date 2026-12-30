# Adds the rows Rock wrote as a side effect (history, defaults copied to other rows, session contents), records the state of every
# display copy, and writes manifest.json. Reads the database only.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
Add-Type -AssemblyName System.Web
$s = Read-State
$note17 = 'Not in the v17 inventory. Needs a decision.'

# ---- Registration sessions, one item for each value inside the saved object
$sigRx = '"SignatureData":\s*"(?<v>[^"]+)"'; $keyRx = '\\"attributeMatrixKey\\":\s*\\"(?<v>[^\\"]+)\\"'
foreach ( $n in $s.reg.sessions.Keys ) {
    $x = $s.reg.sessions[$n]; $d = Get-SqlValue 'SELECT RegistrationData FROM RegistrationSession WHERE Id=@i' @{ i = $x.id }
    $b = @{ Table = 'RegistrationSession'; Column = 'RegistrationData'; RowId = $x.id; Method = $x.method; How = $x.how }
    if ( [string]::IsNullOrEmpty( $d ) ) { Add-Item "session/$n" @b -Format $( if ( $null -eq $d ) { 'null' } else { 'empty' } ) -Expected $( if ( $null -ne $d ) { '' } ) -Action leaveAlone; continue }
    if ( $x.problem ) { Add-Item "session/$n" @b -Path '(whole row)' -Format text -Expected $d -Action report -Reason $x.problem -Note 'The whole row must stay as it was, including any good values in it.'; continue }
    $count = 0; $j = $d | ConvertFrom-Json -Depth 30
    $matrix = { param( $fv, $p ) foreach ( $f in $fv.PSObject.Properties ) { if ( "$( $f.Value )" -match '^\{.*attributeMatrixKey' ) { $k = ( $f.Value | ConvertFrom-Json -Depth 30 ).attributeMatrixKey; if ( $k ) { , @( "$p.$( $f.Name ) > attributeMatrixKey", $k, $PurposeMatrix ) } } } }
    $vals = @( & $matrix $j.FieldValues 'FieldValues' )
    for ( $i = 0; $i -lt $j.Registrants.Count; $i++ ) { $r = $j.Registrants[$i]; if ( $r.SignatureData ) { $vals += , @( "Registrants[$i].SignatureData", $r.SignatureData, $PurposeSignature ) }; $vals += @( & $matrix $r.FieldValues "Registrants[$i].FieldValues" ) }
    foreach ( $v in $vals ) {
        $t = Unprotect-ForPurpose $v[1] $v[2]; $fmt = 'purpose'; if ( -not $t ) { $t = Unprotect-Value $v[1]; $fmt = 'normal' }
        if ( -not $t ) { throw "$n $( $v[0] ) can't be decrypted." }
        $count++; Add-Item "session/$n/$count" @b -Path $v[0] -Format $fmt -Purpose $( if ( $fmt -eq 'purpose' ) { $v[2] } ) -Expected $t -Action convert
    }
    if ( -not $count ) { Add-Item "session/$n" @b -Path '(whole row)' -Format text -Expected $d -Action leaveAlone -Note 'No encrypted values.' }
}

# ---- Signature documents from real submissions
foreach ( $k in 'free', 'paid' ) {
    $id = $s.reg["${k}Submitted"].signatureDocumentId; $v = Get-SqlValue 'SELECT SignatureDataEncrypted FROM SignatureDocument WHERE Id=@i' @{ i = $id }
    Add-Item "signatureDocument/$( if ( $k -eq 'free' ) { 'drawn' } else { 'typed' } )" SignatureDocument SignatureDataEncrypted $id -Format $( if ( $v ) { 'normal' } elseif ( $null -eq $v ) { 'null' } else { 'empty' } ) -Expected $( if ( $v ) { Unprotect-Value $v } else { $v } ) -Action $( if ( $v ) { 'convert' } else { 'leaveAlone' } ) -Method rock -How 'Registration Entry block, SubmitRegistration' -Note $( if ( -not $v ) { 'Typed signatures have no drawing.' } )
}

# ---- Everything else in the known columns that no item covers yet
function Add-Rest( [string]$Prefix, [string]$Table, [string]$Column, [string]$How, [switch]$HideText ) {
    $have = @{}; foreach ( $i in $items.Values ) { if ( $i.table -eq $Table -and $i.column -eq $Column ) { $have["$( $i.rowId )"] = 1 } }
    foreach ( $r in Invoke-Sql "SELECT Id,[$Column] V FROM [$Table] WHERE [$Column] LIKE 'EAAAA%'" ) {
        if ( $have["$( $r.Id )"] ) { continue }
        $t = Unprotect-Value $r.V; if ( $null -eq $t ) { throw "$Table $( $r.Id ) can't be decrypted." }
        Add-Item "$Prefix/$( $r.Id )/$Column" $Table $Column $r.Id -Format normal -Expected $t -Action convert -Method rock -How $How -HideText:$HideText
    }
}
Add-Rest history AttributeValueHistorical Value 'Rock wrote this history row when the value was saved'
Add-Rest otherValue AttributeValue Value 'Rock wrote this while saving another value: a default copied to the entity, or an answer from a registration'
foreach ( $c in 'CheckMicrEncrypted', 'CheckMicrParts' ) { Add-Rest existingCheck FinancialTransaction $c "In Rock's sample data before any test data was added" -HideText }
foreach ( $c in 'NameOnCardEncrypted', 'ExpirationMonthEncrypted', 'ExpirationYearEncrypted' ) { Add-Rest otherPaymentDetail FinancialPaymentDetail $c 'REST v2 POST financialpaymentdetails, while testing the method' }
Add-Rest otherSignature SignatureDocument SignatureDataEncrypted 'Rock'
Add-Rest otherDefault Attribute DefaultValue 'Rock'
foreach ( $r in Invoke-Sql 'SELECT Id,Value,ValueFormatted F FROM AttributeValueHistorical WHERE AttributeValueId=@i' @{ i = $s.checkin.weekend } ) {
    $j = $r.Value | ConvertFrom-Json
    $h = @{ Table = 'AttributeValueHistorical'; RowId = $r.Id; Format = 'idkeyList'; RefersTo = 'GroupType'; Action = 'leaveAlone'; Method = 'rock'; How = 'Check-in Kiosk Setup block, SaveConfiguration, with history on'; Note = "$note17 This history row holds IdKeys." }
    Add-Item "idKeyHistory/$( $r.Id )/Value" @h -Column Value -Path 'TemplateId, AreaIds[]' -Expected @( @( $j.TemplateId ) + $j.AreaIds | ForEach-Object { Get-IdFromKey $_ } )
    Add-Item "idKeyHistory/$( $r.Id )/ValueFormatted" @h -Column ValueFormatted -Path '(shortened JSON)' -Expected @( [regex]::Matches( $r.F, '"([A-Za-z0-9]{10})"' ) | ForEach-Object { Get-IdFromKey $_.Groups[1].Value } | Where-Object { $_ } )
}

# ---- Display copies
function Get-CopyState( $Value, $Copy ) {
    if ( $null -eq $Copy ) { return 'null' }; if ( $Copy -eq 'Attribute not supported' ) { return 'placeholder' }
    if ( $Copy -cmatch '^xxx-xx-\d{4}$' ) { return 'maskedSsn' }
    if ( "$Copy" -ceq "$Value" ) { return 'same' }
    $short = $Value; if ( "$Value".Length -gt 100 ) { $short = $Value.Substring( 0, 97 ); $i = $short.LastIndexOf( ' ' ); if ( $i -gt 0 ) { $short = $short.Substring( 0, $i ) }; $short += '...' }
    if ( $Copy -ceq $short ) { return 'shortened' }
    if ( $Copy -ceq [Web.HttpUtility]::HtmlEncode( $Value ) ) { return 'htmlEncoded' }
    if ( $Copy -ceq [Web.HttpUtility]::HtmlEncode( $short ) ) { return 'shortenedThenHtmlEncoded' }
    if ( $Copy -eq '' ) { return 'empty' }
    if ( $Copy -clike 'EAAAA*' ) { return 'olderEncryptedValue' }
    return 'different'
}
$kinds = @{}
foreach ( $i in $items.Values ) {
    $i.Remove( 'displayCopies' )
    if ( -not ( ( $i.table -eq 'AttributeValue' -and $i.column -eq 'Value' ) -or ( $i.table -eq 'Attribute' -and $i.column -eq 'DefaultValue' ) ) ) { continue }
    $p = if ( $i.table -eq 'Attribute' ) { 'DefaultPersisted' } else { 'Persisted' }; $names = 'TextValue', 'HtmlValue', 'CondensedTextValue', 'CondensedHtmlValue' | ForEach-Object { "$p$_" }
    $r = Invoke-Sql "SELECT [$( $i.column )] V,$( $names -join ',' ) FROM [$( $i.table )] WHERE Id=@i" @{ i = $i.rowId }
    $o = [ordered]@{}; foreach ( $n in $names ) { $o[$n] = Get-CopyState $r.V $r.$n; $kinds["$( $n -replace '^Default' ): $( $o[$n] )"]++ }
    $i.displayCopies = $o
}
Save-Items
$commit = '54123e3320'
$out = [ordered]@{
    description = 'Expected results for the Rock v17 test database. All people, values and credentials are made up, except items that say otherwise.'
    server = 'localhost (default SQL Server instance)'; database = $ExpectedDatabase; rockVersion = "$( ( Get-Item "$RockWeb\Bin\Rock.Version.dll" ).VersionInfo.FileVersion )"; sourceCommit = $commit
    actions = [ordered]@{ convert = 'Encrypt or encode again with the new key. The decrypted text or the Ids stay the same.'; leaveAlone = 'Do not change.'; report = 'Do not change, and list it for a person to look at.' }
    displayCopyStates = [ordered]@{ same = 'Equals the main value'; shortened = 'First 97 characters, cut back to the last space if there is one, then ...'; htmlEncoded = 'The main value, HTML encoded'; shortenedThenHtmlEncoded = 'Shortened as above, then HTML encoded'; olderEncryptedValue = 'An encrypted value that differs from the main one'; placeholder = 'The text "Attribute not supported"'; maskedSsn = 'xxx-xx- and the last four digits'; empty = 'Empty'; null = 'NULL'; different = 'Some other text' }
    items = @( $items.Values | Sort-Object { $_.table }, { $_.column }, { "$( $_.rowId )".PadLeft( 12 ) }, { $_.name } )
}
$out | ConvertTo-Json -Depth 20 | Set-Content ( Join-Path $OutDir 'manifest.json' ) -Encoding utf8
"Items: $( $items.Count )"; $items.Values | Group-Object { $_.action } | ForEach-Object { "$( $_.Name ): $( $_.Count )" }
$kinds.Keys | Sort-Object | ForEach-Object { "$( $_ ) = $( $kinds[$_] )" }
