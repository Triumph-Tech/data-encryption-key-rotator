# Shared helpers for the v17 test data scripts. PowerShell 7.
# The DataEncryptionKey is read from the site's web.config into memory. It is never printed or written.
# -RockWeb is the test site's RockWeb folder.
param( [Parameter( Mandatory )][string]$RockWeb )
$ErrorActionPreference = 'Stop'
$SiteUrl = 'http://localhost:6229'
$ExpectedDatabase = 'Rock-v17'
$OutDir = Split-Path $PSScriptRoot -Parent
$StatePath = Join-Path $PSScriptRoot 'state.json'

function New-RockConnection {
    $c = [System.Data.SqlClient.SqlConnection]::new("Server=localhost;Database=$ExpectedDatabase;Integrated Security=true;TrustServerCertificate=true")
    $c.Open()
    return $c
}

# Runs parameterized SQL and returns the rows as objects.
function Invoke-Sql( [string]$Sql, [hashtable]$P = @{} ) {
    $c = New-RockConnection
    try {
        $cmd = $c.CreateCommand(); $cmd.CommandText = "SET QUOTED_IDENTIFIER ON; $Sql"; $cmd.CommandTimeout = 60
        foreach ( $k in $P.Keys ) { [void]$cmd.Parameters.AddWithValue( "@$k", $(if ( $null -eq $P[$k] ) { [DBNull]::Value } else { $P[$k] }) ) }
        $r = $cmd.ExecuteReader()
        $rows = [System.Collections.Generic.List[object]]::new()
        do {
            while ( $r.Read() ) {
                $o = [ordered]@{}
                for ( $i = 0; $i -lt $r.FieldCount; $i++ ) { $n = $( if ( $r.GetName( $i ) ) { $r.GetName( $i ) } else { "Column$i" } ); $o[$n] = $(if ( $r.IsDBNull( $i ) ) { $null } else { $r.GetValue( $i ) }) }
                $rows.Add( [pscustomobject]$o )
            }
        } while ( $r.NextResult() )
        $r.Close()
        return $rows
    }
    finally { $c.Dispose() }
}
function Get-SqlValue( [string]$Sql, [hashtable]$P = @{} ) {
    $row = Invoke-Sql $Sql $P | Select-Object -First 1
    if ( $row ) { return @( $row.PSObject.Properties )[0].Value }
}

# ---- Encryption, written from docs/data-inventory/v17.md so it checks that document independently of Rock.dll.
[xml]$script:webConfig = Get-Content "$RockWeb\web.config" -Raw
$script:dek = ( $webConfig.configuration.appSettings.add | Where-Object key -eq 'DataEncryptionKey' ).value
$script:webConfig = $null
$script:rockSalt = [Text.Encoding]::ASCII.GetBytes( 'rsduYVC2leenXKTLYLkO9qsWU95HGCvWlbXcBTjtrj5dBJ7RPeGYiw7U3lZE+LWkT+jGrLP9deRMc8sUHJtc/wu2l4vANBx5f+p1zpRwQ2bB/E6Ta8k7haPiTRc4wYhrmWMrg8VfQ4MhAsSlijIfT9u+DszEkB2ba2k0FIPMSWk=' )
$script:strictUtf8 = [Text.UTF8Encoding]::new( $false, $true )
function Get-DerivedKey( [string]$KeyText ) {
    # The unary comma keeps the byte array whole when it is returned.
    return , [Security.Cryptography.Rfc2898DeriveBytes]::new( $KeyText, $rockSalt, 1000, [Security.Cryptography.HashAlgorithmName]::SHA1 ).GetBytes( 32 )
}
$script:keyBytes = Get-DerivedKey $dek
function Get-Hmac( [byte[]]$Key, [string]$Text ) {
    return , [Security.Cryptography.HMACSHA256]::HashData( $Key, [Text.Encoding]::UTF8.GetBytes( $Text ) )
}
function Protect-Value( [string]$Plain, [byte[]]$Key = $keyBytes ) {
    if ( [string]::IsNullOrEmpty( $Plain ) ) { return '' }
    $aes = [Security.Cryptography.Aes]::Create(); $aes.Key = $Key; $aes.GenerateIV()
    $ct = $aes.EncryptCbc( $strictUtf8.GetBytes( $Plain ), $aes.IV, 'PKCS7' )
    return [Convert]::ToBase64String( [byte[]]( [BitConverter]::GetBytes( 16 ) + $aes.IV + $ct ) )
}
# Returns the text, or $null if the format, padding or UTF-8 check fails.
function Unprotect-Value( [string]$Cipher, [byte[]]$Key = $keyBytes ) {
    try {
        $b = [Convert]::FromBase64String( $Cipher )
        if ( $b.Length -lt 36 -or [BitConverter]::ToInt32( $b, 0 ) -ne 16 -or ( $b.Length - 20 ) % 16 -ne 0 ) { return $null }
        $aes = [Security.Cryptography.Aes]::Create(); $aes.Key = $Key
        return $strictUtf8.GetString( $aes.DecryptCbc( [byte[]]$b[20..( $b.Length - 1 )], [byte[]]$b[4..19], 'PKCS7' ) )
    }
    catch { return $null }
}
function Protect-ForPurpose( [string]$Plain, [string]$Purpose ) {
    $ct = Protect-Value $Plain ( Get-Hmac $keyBytes "Rock.Encryption.Purpose.Encryption:$Purpose" )
    return $ct + '.' + [Convert]::ToBase64String( ( Get-Hmac ( Get-Hmac $keyBytes "Rock.Encryption.Purpose.Authentication:$Purpose" ) $ct ) )
}
function Unprotect-ForPurpose( [string]$Cipher, [string]$Purpose ) {
    $i = "$Cipher".LastIndexOf( '.' )
    if ( $i -le 0 ) { return $null }
    $ct = $Cipher.Substring( 0, $i )
    $mac = [Convert]::ToBase64String( ( Get-Hmac ( Get-Hmac $keyBytes "Rock.Encryption.Purpose.Authentication:$Purpose" ) $ct ) )
    if ( $mac -cne $Cipher.Substring( $i + 1 ) ) { return $null }
    return Unprotect-Value $ct ( Get-Hmac $keyBytes "Rock.Encryption.Purpose.Encryption:$Purpose" )
}
$PurposeSignature = 'Rock.Blocks.Event.RegistrationEntry.SignedDocumentData'
$PurposeMatrix = 'Rock.Field.Types.MatrixFieldType.AttributeMatrixKey'

# ---- IdKeys, using the same Hashids.net library file that the site uses.
Add-Type -Path "$RockWeb\Bin\Hashids.net.dll"
$script:hashids = [HashidsNet.Hashids]::new( $dek.Substring( 0, 40 ), 10 )
$script:dek = $null
function Get-IdKey( [int]$Id ) { return $hashids.Encode( [int[]]@( $Id ) ) }
function Get-IdFromKey( [string]$Key ) { $r = $hashids.Decode( $Key ); if ( $r.Length -eq 1 ) { return $r[0] } }

# ---- Rock session (admin on the local test site).
$script:web = [Microsoft.PowerShell.Commands.WebRequestSession]::new()
function Connect-Rock {
    $null = Invoke-WebRequest "$SiteUrl/api/Auth/Login" -Method Post -ContentType 'application/json' -Body '{"Username":"admin","Password":"admin","Persisted":false}' -WebSession $web
}
function Invoke-Rock( [string]$Method, [string]$Path, $Body, [switch]$AllowError ) {
    $a = @{ Uri = "$SiteUrl$Path"; Method = $Method; WebSession = $web; SkipHttpErrorCheck = $true; TimeoutSec = 25 }
    if ( $null -ne $Body ) {
        $json = if ( $Body -is [string] ) { $Body } else { ConvertTo-Json $Body -Depth 30 -Compress }
        $a.Body = [Text.Encoding]::UTF8.GetBytes( $json ); $a.ContentType = 'application/json; charset=utf-8'
    }
    try { $r = Invoke-WebRequest @a } catch { throw "$Method $Path failed: $( $_.Exception.Message )" }
    if ( $r.StatusCode -ge 400 -and -not $AllowError ) {
        $t = "$( $r.Content )"; throw "$Method $Path returned $( $r.StatusCode ): $( $t.Substring( 0, [Math]::Min( 600, $t.Length ) ) )"
    }
    $text = if ( $r.Content -is [byte[]] ) { [Text.Encoding]::UTF8.GetString( $r.Content ) } else { $r.Content }
    if ( $AllowError ) { return [pscustomobject]@{ Status = $r.StatusCode; Text = $text } }
    if ( $text -and "$( $r.Headers.'Content-Type' )" -match 'json' ) { return $text | ConvertFrom-Json -Depth 50 }
    return $text
}
function Invoke-BlockAction( $PageGuid, $BlockGuid, [string]$Action, [hashtable]$Data = @{}, [hashtable]$PageParameters = @{}, [switch]$AllowError ) {
    $Data['__context'] = @{ pageParameters = $PageParameters }
    return Invoke-Rock Post "/api/v2/BlockActions/$PageGuid/$BlockGuid/$Action" $Data -AllowError:$AllowError
}

# ---- State shared between the scripts (Ids and Guids of what was created).
function Read-State {
    if ( Test-Path $StatePath ) { return Get-Content $StatePath -Raw | ConvertFrom-Json -AsHashtable }
    return @{}
}
function Save-State( [hashtable]$S ) { $S | ConvertTo-Json -Depth 20 | Set-Content $StatePath -Encoding utf8 }

if ( ( Get-SqlValue 'SELECT DB_NAME()' ) -ne $ExpectedDatabase ) { throw 'Unexpected database.' }

# ---- Expected results. Each item becomes one entry in manifest.json. Items are keyed by name, so scripts can be rerun.
$ItemsPath = Join-Path $PSScriptRoot 'items.json'
$script:items = if ( Test-Path $ItemsPath ) { Get-Content $ItemsPath -Raw | ConvertFrom-Json -AsHashtable } else { @{} }
function Get-Sha256( [string]$Text ) { return [Convert]::ToHexString( [Security.Cryptography.SHA256]::HashData( [Text.Encoding]::UTF8.GetBytes( $Text ) ) ).ToLower() }
<#  Format: normal, purpose, idkey, idkeyList, plain, empty, null, text
    Action: convert, leaveAlone, report
    Method: rock (Rock wrote it), rockStartup (Rock encrypted it while starting), sql (a script wrote it) #>
function Add-Item {
    param( [string]$Name, [string]$Table, [string]$Column, $RowId, [string]$Path, [string]$Format, $Expected, [string]$Action, [string]$Method, [string]$How, [string]$Purpose, [string]$RefersTo, [string]$Reason, [string]$Note, [switch]$HideText )
    $i = [ordered]@{ name = $Name; table = $Table; column = $Column; rowId = $RowId }
    if ( $Path ) { $i.path = $Path }
    $i.format = $Format
    if ( $Purpose ) { $i.purpose = $Purpose }
    if ( $Format -in 'idkey','idkeyList' ) { $i.expectedIds = @( $Expected ); $i.refersTo = $RefersTo }
    elseif ( $null -ne $Expected ) {
        $i.expectedLength = $Expected.Length; $i.expectedSha256 = Get-Sha256 $Expected
        if ( $Expected.Length -le 300 -and -not $HideText ) { $i.expectedText = $Expected }
    }
    $i.action = $Action
    if ( $Reason ) { $i.expectedReason = $Reason }
    $i.method = $Method; $i.how = $How
    if ( $Note ) { $i.note = $Note }
    $script:items[$Name] = $i
}
function Save-Items { $script:items | ConvertTo-Json -Depth 20 | Set-Content $ItemsPath -Encoding utf8 }

# Runs a batch of { op, text, purpose } through the site's own Rock.dll and returns the results in order.
function Invoke-RockCrypto( [object[]]$Ops ) {
    $f = [IO.Path]::GetTempFileName(); $g = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllText( $f, ( ConvertTo-Json -InputObject @( $Ops ) -Depth 4 ), [Text.UTF8Encoding]::new( $false ) )
        $e = & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\rock-crypto.ps1" -RockWeb $RockWeb -InFile $f -OutFile $g 2>&1
        if ( $LASTEXITCODE -ne 0 ) { throw "rock-crypto.ps1 failed: $e" }
        return , @( [Text.Json.JsonDocument]::Parse( [IO.File]::ReadAllText( $g ) ).RootElement.EnumerateArray() | ForEach-Object { $_.GetString() } )
    }
    finally { Remove-Item $f, $g -Force -ErrorAction SilentlyContinue }
}
