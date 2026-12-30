# Writes a release's manifest.json from the files 01-add-data.ps1 saved with -OutFile. -Added takes the files for the steps "add" and "mentions".
param( [Parameter( Mandatory )][ValidateSet( '18.1.0', '18.2.4', '18.3.5', '18.10.1', '19.1.8', '19.11.0' )][string]$Release, [Parameter( Mandatory )][string[]]$Added, [Parameter( Mandatory )][string]$SideEffects )
$ErrorActionPreference = 'Stop'
$found = @( $Added | ForEach-Object { Get-Content $_ -Raw | ConvertFrom-Json } )
$rows = @{}; $found | ForEach-Object { $rows["$( $_.table )|$( $_.column )|$( $_.rowId )"] = 1 }
$found += @( Get-Content $SideEffects -Raw | ConvertFrom-Json ) | Where-Object { -not $rows["$( $_.table )|$( $_.column )|$( $_.rowId )"] }
$items = foreach ( $group in $found | Group-Object { if ( $_.format -eq 'idKey' ) { "$( $_.table ) $( $_.rowId )" } else { $_.name } } ) {
    $first = $group.Group[0]
    $item = [ordered]@{ name = $first.name; table = $first.table; column = $first.column; rowId = $first.rowId }
    if ( $first.format -eq 'idKey' ) {
        $list = $first.path -match '\[\d+\]$'
        if ( $list ) { $item.name = $first.name -replace '/\d+$'; $item.path = $first.path -replace '\[\d+\]$' -replace '^$', '[]' } elseif ( $first.path ) { $item.path = $first.path }
        $item.format = if ( $list ) { 'idkeyList' } else { 'idkey' }
        $item.expectedIds = @( $group.Group | ForEach-Object { [int]( $_.text -split ':' )[1] } )
        $item.refersTo = ( $first.text -split ':' )[0]
    }
    else {
        # The inner value is encrypted again too, so only the innermost text stays the same.
        if ( $first.text -like 'EAAAA*' ) { $first.text = 'v19 encrypted twice'; $item.layers = 2 }
        $bytes = [Text.Encoding]::UTF8.GetBytes( $first.text )
        if ( $first.path ) { $item.path = $first.path }
        $item.format = $first.format
        if ( $first.purpose ) { $item.purpose = $first.purpose }
        $item.expectedLength = $first.text.Length
        $item.expectedSha256 = [Convert]::ToHexString( [Security.Cryptography.SHA256]::HashData( $bytes ) ).ToLowerInvariant()
        if ( $first.text.Length -le 300 ) { $item.expectedText = $first.text }
    }
    $item.action = if ( $first.format -eq 'plain' ) { 'leaveAlone' } else { 'convert' }; $item.method = 'rock'; $item.how = $first.how
    $item
}
$out = [ordered]@{
    description = "Expected results for the Rock $Release test database: the v17 items, plus these. An item here replaces every v17 item for the same row. All values are made up."
    database = if ( $Release -eq '19.11.0' ) { 'Rock-v19-rotation' } else { "Rock-v$Release-rotation" }; rockVersion = $Release
    items = @( $items | Sort-Object { $_.table }, { $_.column }, { $_.rowId }, { $_.name } )
}
$out | ConvertTo-Json -Depth 10 | Set-Content ( Join-Path $PSScriptRoot "..\..\v$( $Release.Split( '.' )[0] )\$Release\manifest.json" ) -Encoding utf8
"Items: $( $out.items.Count )"
