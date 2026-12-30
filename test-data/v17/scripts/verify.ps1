# Checks every manifest item against the database, using both the site's own Rock.dll and the separate code in lib.ps1.
# Also checks that nothing encrypted in the database is missing from the manifest. Reads only. Exit code 1 if anything is wrong.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
$m = Get-Content ( Join-Path $OutDir 'manifest.json' ) -Raw | ConvertFrom-Json -Depth 30
$fail = [System.Collections.Generic.List[string]]::new(); $ops = @(); $want = @()
$cells = @{}
function Get-Cell( $I ) {
    $k = "$( $I.table )|$( $I.column )|$( $I.rowId )"
    if ( -not $cells.ContainsKey( $k ) ) {
        $w = if ( "$( $I.rowId )" -match '^\d+$' ) { "[Id]=$( $I.rowId )" } else { ( "$( $I.rowId )" -split ',' | ForEach-Object { $a, $b = $_ -split '=', 2; "[$a]=N'$b'" } ) -join ' AND ' }
        $c = switch ( $I.column ) { 'XmlData' { 'CONVERT(NVARCHAR(MAX),[XmlData])' } 'BinaryData' { 'CONVERT(NVARCHAR(MAX),[BinaryData])' } default { "[$_]" } }
        $r = @( Invoke-Sql "SELECT $c V FROM [$( $I.table )] WHERE $w" )
        $cells[$k] = @{ found = $r.Count -eq 1; value = $( if ( $r.Count ) { $r[0].V } ) }
    }
    return $cells[$k]
}
foreach ( $i in $m.items ) {
    $c = Get-Cell $i; $v = $c.value
    if ( -not $c.found ) { $fail.Add( "$( $i.name ): row not found" ); continue }
    if ( $i.format -eq 'null' ) { if ( $null -ne $v ) { $fail.Add( "$( $i.name ): expected NULL" ) }; continue }
    if ( $null -eq $v ) { $fail.Add( "$( $i.name ): is NULL" ); continue }
    if ( $i.format -eq 'empty' ) { if ( $v -ne '' ) { $fail.Add( "$( $i.name ): expected empty" ) }; continue }
    if ( $i.format -in 'idkey', 'idkeyList' ) {
        $keys = if ( $i.path -eq 'TemplateId' ) { ( $v | ConvertFrom-Json ).TemplateId } elseif ( $i.path -eq 'AreaIds[]' ) { ( $v | ConvertFrom-Json ).AreaIds } elseif ( $i.path ) { [regex]::Matches( $v, '(?<![A-Za-z0-9])[A-Za-z0-9]{10}(?![A-Za-z0-9])' ).Value | Where-Object { Get-IdFromKey $_ } } else { $v -split ',' }
        if ( ( @( $keys | ForEach-Object { Get-IdFromKey $_ } ) -join ',' ) -ne ( @( $i.expectedIds ) -join ',' ) ) { $fail.Add( "$( $i.name ): IdKeys don't match" ) }
        foreach ( $k in $keys ) { $ops += @{ op = 'id'; text = $k }; $want += , @( $i.name, "$( Get-IdFromKey $k )", $false ) }
        if ( $i.expectedReason -notlike '*does not exist*' ) { foreach ( $id in $i.expectedIds ) { if ( -not ( Get-SqlValue "SELECT 1 FROM [$( $i.refersTo )] WHERE Id=$id" ) ) { $fail.Add( "$( $i.name ): $( $i.refersTo ) $id does not exist" ) } } }
        continue
    }
    if ( $i.format -in 'text', 'plain' ) { $t = if ( $i.path -eq 'TemplateId' ) { ( $v | ConvertFrom-Json ).TemplateId } else { $v } }
    else {
        $e = $v
        if ( $i.table -eq 'RegistrationSession' ) {
            $j = $v | ConvertFrom-Json -Depth 30; $p, $inner = $i.path -split ' > '
            $e = $j; foreach ( $part in $p -split '\.' ) { if ( $part -match '^(\w+)\[(\d+)\]$' ) { $e = $e.( $Matches[1] )[[int]$Matches[2]] } else { $e = $e.$part } }
            if ( $inner ) { $e = ( $e | ConvertFrom-Json -Depth 30 ).$inner }
        }
        elseif ( $i.path -eq 'ApiSecret' -or $i.path -eq 'token' ) { $e = ( $v | ConvertFrom-Json ).( $i.path ) }
        elseif ( $i.path -like 'after*' -or $i.path -eq '/settings/token' ) { $e = [regex]::Match( $v, 'EAAAA[A-Za-z0-9+/]+=*' ).Value }
        $t = if ( $i.format -eq 'purpose' ) { Unprotect-ForPurpose $e $i.purpose } else { Unprotect-Value $e }
        $ops += @{ op = 'decrypt'; text = $e; purpose = $i.purpose }; $want += , @( $i.name, $i.expectedSha256, $true )
    }
    if ( $null -eq $t -or $t.Length -ne $i.expectedLength -or ( Get-Sha256 $t ) -ne $i.expectedSha256 ) { $fail.Add( "$( $i.name ): the text doesn't match" ) }
    if ( $i.action -eq 'report' -and $i.expectedReason -match 'No key|not valid UTF-8|cut short' -and $null -ne ( Unprotect-Value $v ) ) { $fail.Add( "$( $i.name ): should not be readable" ) }
}
$res = Invoke-RockCrypto $ops
for ( $n = 0; $n -lt $ops.Count; $n++ ) { $r = $res[$n]; if ( $want[$n][2] ) { $r = if ( $null -ne $r ) { Get-Sha256 $r } }; if ( $r -ne $want[$n][1] ) { $fail.Add( "$( $want[$n][0] ): Rock.dll reads something else" ) } }
# Nothing encrypted may be missing from the manifest.
$known = @{}; foreach ( $i in $m.items ) { $known["$( $i.table )|$( $i.column )|$( $i.rowId )"] = 1 }
$n = 0
foreach ( $c in Invoke-Sql "SELECT t.name T, c.name C, CASE WHEN EXISTS(SELECT 1 FROM sys.columns x WHERE x.object_id=t.object_id AND x.name='Id') THEN 1 ELSE 0 END H FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id WHERE c.name NOT LIKE '%Persisted%' AND c.is_computed=0 AND TYPE_NAME(c.user_type_id) IN ('nvarchar','varchar','nchar','char')" | Where-Object H ) {
    foreach ( $r in Invoke-Sql "SELECT Id FROM [$( $c.T )] WHERE [$( $c.C )] LIKE 'EAAAA%'" ) { $n++; if ( -not $known["$( $c.T )|$( $c.C )|$( $r.Id )"] ) { $fail.Add( "Not in the manifest: $( $c.T ).$( $c.C ) Id $( $r.Id )" ) } }
}
"Checked $( $m.items.Count ) items. Rock.dll read $( $ops.Count ) values. Found $n encrypted cells in the database. Problems: $( $fail.Count )"
$fail
exit [int]( $fail.Count -gt 0 )
