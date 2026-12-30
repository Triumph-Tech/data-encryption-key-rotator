# Builds, tests and packages a release. The release workflow runs this, and it also works on your own computer.
# Creates DataEncryptionKeyRotator-<version>.zip and release-notes.md in the output folder. Publishes nothing.
param(
    [Parameter( Mandatory )][string]$Version,
    [string]$OutputFolder = 'artifacts'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$name = 'DataEncryptionKeyRotator'

function Invoke-DotNet { dotnet @args; if ( $LASTEXITCODE ) { throw "dotnet $( $args[0] ) failed." } }

if ( $Version -notmatch '^\d+\.\d+\.\d+$' ) { throw "'$Version' isn't a version such as 1.2.0." }

$section = [regex]::Match( ( Get-Content "$root/CHANGELOG.md" -Raw ), ( '(?ms)^## ' + [regex]::Escape( $Version ) + '\s*?$(.*?)(?=^## |\z)' ) )
if ( -not $section.Success ) { throw "CHANGELOG.md has no section for $Version." }
$notes = $section.Groups[1].Value.Trim()
if ( $notes -notmatch '\*\*Supported Rock versions:\*\*\s+\* v\d+: \d' ) { throw "The CHANGELOG.md section for $Version doesn't list the supported Rock versions." }

Invoke-DotNet build "$root/$name.sln" -c Release "-p:Version=$Version"
Invoke-DotNet test "$root/tests/$name.Tests" -c Release --no-build --filter 'TestCategory!=RockDatabase'

$zip = Join-Path $OutputFolder "$name-$Version.zip"
$bin = "$root/src/$name/bin/Release/net472"
New-Item $OutputFolder -ItemType Directory -Force | Out-Null
Compress-Archive "$bin/$name.exe", "$bin/$name.exe.config" $zip -Force
Set-Content "$OutputFolder/release-notes.md" $notes

# Run the program that is in the ZIP, on its own in an empty folder, as an operator will.
$check = Join-Path ( [IO.Path]::GetTempPath() ) ( [guid]::NewGuid() )
try {
    Expand-Archive $zip $check
    $shown = & "$check/$name.exe" --version
    if ( $shown -ne $Version ) { throw "The packaged program says it is version '$shown', not $Version." }
}
finally { Remove-Item $check -Recurse -Force -ErrorAction SilentlyContinue }

"Created $zip"
