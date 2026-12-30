# Adds examples to an 18.x or 19.x test site whose database was upgraded from the v17 test database. Rock's own classes save them.
# Run it with -Step beforeRestart, restart the site, then run it with -Step add, -Step mentions and -Step sideEffects. Step "read" shows what the running site reads, and "displayCopies" runs the job that rebuilds display copies.
param(
    [Parameter( Mandatory )][string]$RockWeb,
    [Parameter( Mandatory )][ValidateSet( 'beforeRestart', 'add', 'mentions', 'sideEffects', 'read', 'displayCopies' )][string]$Step,
    [string]$SiteUrl = 'http://localhost:6239',
    [string]$OutFile,
    # For sideEffects on 18.1.0, whose history is in the same format as Rock 17's: the last history row's Id before the step "add".
    [int]$HistoryAfter = -1
)
$ErrorActionPreference = 'Stop'
$handler = Join-Path $RockWeb 'KeyRotationTestData.ashx'
Copy-Item ( Join-Path $PSScriptRoot 'KeyRotationTestData.ashx' ) $handler
try { $response = Invoke-WebRequest "$SiteUrl/KeyRotationTestData.ashx?step=$Step$( if ( $HistoryAfter -ge 0 ) { "&historyAfter=$HistoryAfter" } )" -TimeoutSec 300 -SkipHttpErrorCheck }
finally { Remove-Item $handler }
if ( $response.StatusCode -ne 200 -or "$( $response.Headers.'Content-Type' )" -notmatch 'json' ) {
    $text = [Net.WebUtility]::HtmlDecode( ( $response.Content -replace '(?s)<style.*?</style>' -replace '<[^>]+>', ' ' -replace '\s+', ' ' ) )
    throw "Step $Step returned $( $response.StatusCode ): $( $text.Substring( 0, [Math]::Min( 1500, $text.Length ) ) )"
}
if ( $OutFile ) { [IO.File]::WriteAllText( $OutFile, $response.Content ) }
"$Step finished: $( @( $response.Content | ConvertFrom-Json ).Count ) items"
