# Has the site's own Rock.dll read every item marked "convert", with the key in web.config, and compares the results with the manifests.
# Works before and after a rotation. Reads only. Exit code 1 if anything is wrong.
param( [Parameter( Mandatory )][string]$RockWeb, [ValidateSet( '18.1.0', '18.2.4', '18.3.5', '18.10.1', '19.1.8', '19.11.0' )][string]$Release = '19.11.0' )
$ErrorActionPreference = 'Stop'
$data = Split-Path ( Split-Path $PSScriptRoot )
$manifest = Get-Content "$data\v$( $Release.Split( '.' )[0] )\$Release\manifest.json" -Raw | ConvertFrom-Json -Depth 30
$v19 = $manifest.items
$replaced = @{}; $v19 | ForEach-Object { $replaced["$( $_.table )|$( $_.column )|$( $_.rowId )"] = 1 }
$v17 = ( Get-Content "$data\v17\manifest.json" -Raw | ConvertFrom-Json -Depth 30 ).items | Where-Object { -not $replaced["$( $_.table )|$( $_.column )|$( $_.rowId )"] }
$items = @( @( $v17 ) + $v19 | Where-Object action -eq 'convert' )
$fail = [System.Collections.Generic.List[string]]::new()

function Invoke-RockDll( [object[]]$Operations ) {
    $in = New-TemporaryFile; $out = New-TemporaryFile
    try {
        [IO.File]::WriteAllText( $in, ( ConvertTo-Json @( $Operations ) -Depth 5 ) )
        powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$data\v17\scripts\rock-crypto.ps1" -RockWeb $RockWeb -InFile $in -OutFile $out | Out-Host
        if ( $LASTEXITCODE ) { throw 'Rock.dll could not be used.' }
        return , @( Get-Content $out -Raw | ConvertFrom-Json )
    }
    finally { Remove-Item $in, $out }
}

function Get-Part( $Text, [string]$Path ) {
    if ( $Path -eq 'mentions' ) { return , @( [regex]::Matches( $Text, 'data-identifier="([^"]*)"' ) | ForEach-Object { $_.Groups[1].Value } ) }
    foreach ( $piece in $Path -split ' > ' | Where-Object { $_ } ) {
        $Text = $Text | ConvertFrom-Json -Depth 30
        foreach ( $name in $piece -split '\.' | Where-Object { $_ -and $_ -ne '[]' } ) {
            if ( $name -match '^(\w+)\[(\d+)\]$' ) { $Text = $Text.( $Matches[1] )[[int]$Matches[2]] } else { $Text = $Text.( $name -replace '\[\]$' ) }
        }
    }
    return $Text
}

$connection = [System.Data.SqlClient.SqlConnection]::new( "Server=localhost;Database=$( $manifest.database );Integrated Security=true;TrustServerCertificate=true" )
$connection.Open()
$checks = foreach ( $item in $items ) {
    $command = $connection.CreateCommand(); $command.CommandText = "SELECT [$( $item.column )] FROM [$( $item.table )] WHERE [Id] = $( [int]$item.rowId )"
    $value = Get-Part $command.ExecuteScalar() $item.path
    if ( $item.format -like 'idkey*' ) {
        $keys = @( if ( $value -is [string] ) { $value -split ',' } else { $value } )
        if ( $keys.Count -ne $item.expectedIds.Count ) { $fail.Add( "$( $item.name ): found $( $keys.Count ) IdKeys" ); continue }
        for ( $i = 0; $i -lt $keys.Count; $i++ ) { [pscustomobject]@{ item = $item; layer = 1; expected = "$( $item.expectedIds[$i] )"; operation = @{ op = 'id'; text = $keys[$i].Trim() } } }
    }
    else { [pscustomobject]@{ item = $item; layer = [int]( $item.layers ?? 1 ); expected = $item.expectedSha256; operation = @{ op = 'decrypt'; text = $value; purpose = $item.purpose } } }
}
$connection.Close()

# Rock 19 doesn't read purpose-specific values that Rock 17 saved in v1, so a null result is right for those.
$unreadable = @( $checks | Where-Object { $_.operation.purpose -and $_.operation.text -and [Convert]::FromBase64String( ( $_.operation.text -split '\.' )[0] ).Length % 16 -eq 4 } )
$unreadable | ForEach-Object { $_.expected = '' }
$count = @( $checks ).Count; $formats = @{ v1 = 0; v2 = 0 }
foreach ( $check in $checks | Where-Object { $_.operation.op -eq 'decrypt' } ) { $formats[$( if ( [Convert]::FromBase64String( ( $check.operation.text -split '\.' )[0] ).Length % 16 -eq 6 ) { 'v2' } else { 'v1' } )]++ }
while ( $checks ) {
    $results = Invoke-RockDll @( $checks.operation )
    $next = for ( $i = 0; $i -lt @( $checks ).Count; $i++ ) {
        $check = @( $checks )[$i]; $result = $results[$i]
        if ( $check.layer -gt 1 ) { $check.layer--; $check.operation.text = $result; $check; continue }
        if ( $check.operation.op -eq 'decrypt' -and $null -ne $result ) { $result = [Convert]::ToHexString( [Security.Cryptography.SHA256]::HashData( [Text.Encoding]::UTF8.GetBytes( $result ) ) ) }
        if ( "$result" -ne $check.expected ) { $fail.Add( "$( $check.item.name ): Rock.dll reads something else" ) }
    }
    $checks = @( $next | Where-Object { $_ } )
}
"Rock.dll read $count values in $( $items.Count ) items ($( $formats.v1 ) in v1, $( $formats.v2 ) in v2). $( $unreadable.Count ) can only be read by Rock 17. Problems: $( $fail.Count )"
$fail
exit [int]( $fail.Count -gt 0 )
