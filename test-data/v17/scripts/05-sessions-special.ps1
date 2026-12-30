# Registration sessions that 17.14.1 can't write: the format from before 17.12.0, odd formatting, and damaged values. All SQL.
# Each one starts from JSON that Rock wrote, so everything around the changed value is real.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
$s = Read-State; $g = $s.reg
function Get-Data( [string]$Name ) { return Get-SqlValue 'SELECT RegistrationData FROM RegistrationSession WHERE Id=@i' @{ i = $g.sessions[$Name].id } }
$sigRx = '(?<="SignatureData":")[^"]+'; $keyRx = '(?<=\\"attributeMatrixKey\\":\\")[^\\"]+'
function Add-Session( [string]$Name, [string]$Data, [string]$How, [string]$Problem, [string]$Status = 1 ) {
    if ( $g.sessions[$Name] ) { return }
    $guid = [guid]::NewGuid()
    $Data = $Data -replace '(?<="RegistrationSessionGuid":\s?")[0-9a-f-]{36}', "$guid"
    $id = [int]( Get-SqlValue 'INSERT INTO [RegistrationSession] ([RegistrationInstanceId],[RegistrationCount],[SessionStartDateTime],[ExpirationDateTime],[RegistrationData],[SessionStatus],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES (@i,1,GETDATE(),DATEADD(DAY,1,GETDATE()),@d,@s,@g,GETDATE())' @{ i = $g.freeInstance; d = $Data; s = [int]$Status; g = $guid } )
    $g.sessions[$Name] = @{ id = $id; how = "SQL insert. $How"; method = 'sql'; problem = $Problem }; Save-State $s
}
$one = Get-Data drawnWithMatrix; $many = Get-Data severalRegistrants
$payload = Unprotect-ForPurpose ( [regex]::Match( $one, $sigRx ).Value ) $PurposeSignature
$keyPayload = Unprotect-ForPurpose ( [regex]::Match( $one, $keyRx ).Value ) $PurposeMatrix
if ( -not $payload -or -not $keyPayload ) { throw 'Could not read the session that Rock saved.' }
$normal = ( Invoke-RockCrypto @( @{ op = 'encrypt'; text = $payload }, @{ op = 'encrypt'; text = $payload }, @{ op = 'encrypt'; text = $payload } ) )
$random = [byte[]]::new( 32 ); [Security.Cryptography.RandomNumberGenerator]::Fill( $random )

# Before 17.12.0: normal format, and no attributeMatrixKey property at all.
$old = [regex]::Replace( $one, $sigRx, $normal[0] ) -replace '\\"attributeMatrixKey\\":\\"[^"]+\\",', ''
Add-Session preUpgradeNormalFormat $old 'Signature in the normal format and a matrix answer with no attributeMatrixKey, as written before 17.12.0.'
$script:n = 0; $oldMany = [regex]::Replace( $many, $sigRx, { $script:n++; $normal[$script:n] } ) -replace '\\"attributeMatrixKey\\":\\"[^"]+\\",', ''
Add-Session preUpgradeSeveralRegistrants $oldMany 'Two signatures in the normal format, as written before 17.12.0.'

# Valid JSON that is laid out differently, with properties Rock does not know. The tool must keep every other character.
$pretty = ( ConvertTo-Json ( ConvertFrom-Json $one ) -Depth 30 ) -replace '(?s)^\{', "{`r`n  `"PluginData`": { `"note`": `"caf\u00e9`", `"number`": 1.50, `"token`": `"EAAAAnot-a-real-value`" },"
$pretty = [regex]::Replace( $pretty, '(?<="SignatureData": ")[^"]+', { param( $m ) $m.Value.Replace( '+', '\u002B' ).Replace( '/', '\/' ) } )
Add-Session oddFormatting $pretty 'Indented JSON with an unknown property, a number written as 1.50, and the signature written with \u002B and \/ escapes.'

# Problems. The whole row must be left unchanged and reported.
$bad = ( Protect-Value $payload $random ) + '.' + [Convert]::ToBase64String( [byte[]]( 1..32 ) )
$script:n = 0; Add-Session oneBadSignature ( [regex]::Replace( $many, $sigRx, { param( $m ) $script:n++; if ( $script:n -eq 2 ) { $bad } else { $m.Value } } ) ) 'The second signature was made with a random key that nobody has. The first is good.' 'A signature that no key decrypts'
$script:n = 0; Add-Session oneTamperedMatrixKey ( [regex]::Replace( $many, $sigRx, { param( $m ) $m.Value } ) -replace $keyRx, { $c = $_.Value; $i = $c.IndexOf( '.' ); $c.Substring( 0, $i + 1 ) + 'AAAA' + $c.Substring( $i + 5 ) } ) 'The authentication code of the matrix key was changed. Both signatures are good.' 'A purpose-encrypted value whose authentication code is wrong'
Add-Session truncatedJson $one.Substring( 0, [int]( $one.Length * 0.8 ) ) 'The JSON is cut off after 80 percent of its length.' 'Damaged JSON'
Add-Session damagedMatrixJson ( $one -replace '\\"attributeMatrixGuid\\":', '\"attributeMatrixGuid\"' ) 'The outer JSON is good. The matrix answer inside it is not valid JSON.' 'Damaged JSON inside a matrix answer'
Add-Session emptyData '' 'RegistrationData is an empty string.'
if ( -not $g.sessions.nullData ) {
    Add-Session nullData 'x' 'RegistrationData is NULL.'
    Get-SqlValue 'UPDATE [RegistrationSession] SET [RegistrationData]=NULL WHERE [Id]=@i' @{ i = $g.sessions.nullData.id } | Out-Null
}
"Sessions: $( $g.sessions.Count )"
