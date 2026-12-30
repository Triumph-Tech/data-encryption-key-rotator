# Adds examples to a 19.1.8 or 19.11.0 test site whose database was upgraded from the v17 test database. Rock's own classes save them.
# Run it with -Step beforeRestart, restart the site, then run it with -Step add, -Step mentions and -Step sideEffects. Step "read" shows what the running site reads, and "displayCopies" runs the job that rebuilds display copies.
param(
    [Parameter( Mandatory )][string]$RockWeb,
    [Parameter( Mandatory )][ValidateSet( 'beforeRestart', 'add', 'mentions', 'sideEffects', 'read', 'displayCopies' )][string]$Step,
    [string]$SiteUrl = 'http://localhost:6239',
    [string]$OutFile
)
$ErrorActionPreference = 'Stop'
$handler = Join-Path $RockWeb 'KeyRotationTestData.ashx'
Copy-Item ( Join-Path $PSScriptRoot 'KeyRotationTestData.ashx' ) $handler
try { $response = Invoke-WebRequest "$SiteUrl/KeyRotationTestData.ashx?step=$Step" -TimeoutSec 300 -SkipHttpErrorCheck }
finally { Remove-Item $handler }
if ( $response.StatusCode -ne 200 -or "$( $response.Headers.'Content-Type' )" -notmatch 'json' ) {
    $text = [Net.WebUtility]::HtmlDecode( ( $response.Content -replace '(?s)<style.*?</style>' -replace '<[^>]+>', ' ' -replace '\s+', ' ' ) )
    throw "Step $Step returned $( $response.StatusCode ): $( $text.Substring( 0, [Math]::Min( 1500, $text.Length ) ) )"
}
if ( $OutFile ) { [IO.File]::WriteAllText( $OutFile, $response.Content ) }
"$Step finished: $( @( $response.Content | ConvertFrom-Json ).Count ) items"
