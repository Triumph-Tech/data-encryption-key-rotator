# Saved check-in configurations, Mobile Check-in block settings and saved filters. Rock's own block actions and API save all of them.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
Connect-Rock
$s = Read-State
$kiosk = @{ p = '7D1732D5-3957-475F-A259-4DB8261C2049'; b = 'CE181DB5-483B-4BA0-AF2F-7CD847B7CF2D' }
# Rock supplies these IdKeys. They must match the ones made by the helper script.
$conf = Invoke-BlockAction $kiosk.p $kiosk.b GetConfiguration @{ kioskId = ( Get-IdKey 2 ) } @{} -AllowError
foreach ( $id in 14, 30, 34 ) { if ( $conf.Text -cnotmatch [regex]::Escape( ( Get-IdKey $id ) ) ) { throw "Rock did not return the expected IdKey for check-in template $id." } }
$missing = 99999999
function Save-Config( [string]$Name, $TemplateKey, $AreaKeys, [string]$Title ) {
    if ( -not $s.checkin ) { $s.checkin = @{} }
    if ( -not $s.checkin[$Name] ) {
        $bag = @{ id = ''; name = $Title; description = 'Made-up test data'; campuses = @(); settings = @{ templateId = $TemplateKey; areaIds = @( $AreaKeys ); themeName = 'CheckinElectric' } }
        Invoke-BlockAction $kiosk.p $kiosk.b SaveConfiguration @{ box = @{ bag = $bag; validProperties = @( 'name', 'description', 'campuses', 'settings' ) } } | Out-Null
        $s.checkin[$Name] = [int]( Get-SqlValue "SELECT v.Id FROM AttributeValue v JOIN DefinedValue d ON d.Id=v.EntityId WHERE v.AttributeId=5951 AND d.Value=@t" @{ t = $Title } ); Save-State $s
    }
    return $s.checkin[$Name]
}
$how = 'Check-in Kiosk Setup block, SaveConfiguration'
function Add-Config( [string]$Name, [int]$Template, [int[]]$Areas, [string]$Problem ) {
    $row = Save-Config $Name ( Get-IdKey $Template ) @( $Areas | ForEach-Object { Get-IdKey $_ } ) "Key Rotation Test $Name"
    $act = if ( $Problem ) { 'report' } else { 'convert' }
    Add-Item "checkinConfig/$Name/TemplateId" AttributeValue Value $row -Path 'TemplateId' -Format idkey -Expected $Template -RefersTo GroupType -Action $act -Method rock -How $how -Reason $Problem
    if ( $Areas ) { Add-Item "checkinConfig/$Name/AreaIds" AttributeValue Value $row -Path 'AreaIds[]' -Format idkeyList -Expected $Areas -RefersTo GroupType -Action $act -Method rock -How $how -Reason $Problem }
}
Add-Config weekend 14 @( 15, 16, 17, 18 )
Add-Config volunteer 30 @( 23 )
Add-Config noAreas 34 @()
Add-Config missingTemplate $missing @( 15 ) 'IdKey for a record that does not exist'
Add-Config missingArea 14 @( 15, $missing ) 'IdKey for a record that does not exist'
# A value that isn't an IdKey, and damaged JSON.
$row = Save-Config notAnIdKey '14' @( Get-IdKey 15 ) 'Key Rotation Test notAnIdKey'
Add-Item 'checkinConfig/notAnIdKey' AttributeValue Value $row -Path 'TemplateId' -Format text -Expected '14' -Action report -Method rock -How $how -Reason 'Not a valid IdKey' -Note 'The template is saved as the plain Id 14. AreaIds in the same row is good, so the whole row must stay unchanged.'
$row = Save-Config damagedJson ( Get-IdKey 14 ) @( Get-IdKey 15 ) 'Key Rotation Test damagedJson'
$v = Get-SqlValue 'SELECT Value FROM AttributeValue WHERE Id=@i' @{ i = $row }
if ( $v.EndsWith( '}' ) ) { $v = $v.Substring( 0, $v.Length - 25 ); Get-SqlValue 'UPDATE [AttributeValue] SET [Value]=@v WHERE [Id]=@i' @{ v = $v; i = $row } | Out-Null }
Add-Item 'checkinConfig/damagedJson' AttributeValue Value $row -Path '(whole value)' -Format text -Expected $v -Action report -Method sql -How "$how, then SQL cut off the end" -Reason 'Damaged JSON'

# Mobile Check-in blocks
$long = @( 15, 16, 17, 18, 19, 20, 21, 22, 23, 35, 30 )
$blocks = @(
    @{ n = 'mobileComplete'; t = 14; a = $long; k = 2 }
    @{ n = 'mobileKioskOnly'; t = $null; a = @(); k = 11 }
    @{ n = 'mobileMissingArea'; t = 30; a = @( 23, $missing ); k = $missing }
)
foreach ( $b in $blocks ) {
    $x = $s.blocks[$b.n]
    if ( -not $x.saved ) {
        $set = @{ checkInConfiguration = $( if ( $b.t ) { Get-IdKey $b.t } else { '' } ); checkInAreas = @( $b.a | ForEach-Object { Get-IdKey $_ } ); kiosk = ( Get-IdKey $b.k ) }
        Invoke-BlockAction $s.pageGuid $x.guid SaveCustomSettings @{ box = @{ settings = $set; validProperties = @( 'checkInConfiguration', 'checkInAreas', 'kiosk' ) } } | Out-Null
        $x.saved = $true; Save-State $s
    }
    foreach ( $p in @( @( 6269, 'ConfigurationTemplate', $b.t, 'GroupType' ), @( 6270, 'Areas', $b.a, 'GroupType' ), @( 6271, 'Kiosk', $b.k, 'Device' ) ) ) {
        $r = Invoke-Sql 'SELECT Id,Value V FROM AttributeValue WHERE AttributeId=@a AND EntityId=@e' @{ a = $p[0]; e = $x.id }
        $h = @{ Method = 'rock'; How = 'Mobile Check-in block, SaveCustomSettings' }
        if ( -not $r ) { continue }
        if ( -not $r.V ) { Add-Item "$( $b.n )/$( $p[1] )" AttributeValue Value $r.Id -Format empty -Expected '' -Action leaveAlone @h; continue }
        $isBad = @( $p[2] ) -contains $missing
        Add-Item "$( $b.n )/$( $p[1] )" AttributeValue Value $r.Id -Format $( if ( $p[1] -eq 'Areas' ) { 'idkeyList' } else { 'idkey' } ) -Expected $p[2] -RefersTo $p[3] -Action $( if ( $isBad ) { 'report' } else { 'convert' } ) -Reason $( if ( $isBad ) { 'IdKey for a record that does not exist' } ) -Note $( if ( $b.n -eq 'mobileComplete' -and $p[1] -eq 'Areas' ) { 'More than 100 characters, so Rock shortens the condensed text copy.' } ) @h
    }
}

# Saved filters whose names contain an IdKey. Rock saves them through the same call the blocks use.
$filters = @(
    @{ b = 'workflowList'; id = 10; of = 'WorkflowType'; k = 'filter-activated-date-range-lower-value'; v = '2026-01-01' }
    @{ b = 'workflowList'; id = 11; of = 'WorkflowType'; k = 'filter-completed-date-range-upper-value'; v = '2026-12-31' }
    @{ b = 'stepTypeList'; id = 1; of = 'StepProgram'; k = 'filter-active-status'; v = 'Active' }
    @{ b = 'calendarItemList'; id = 1; of = 'EventCalendar'; k = 'filter-campus'; v = '1' }
    @{ b = 'linkageList'; id = $s.reg.freeTemplate; of = 'RegistrationTemplate'; k = 'filter-campuses'; v = '1' }
)
foreach ( $f in $filters ) {
    $name = "$( Get-IdKey $f.id )-$( $f.k )"; $block = $s.blocks[$f.b].id
    Invoke-Rock Post "/api/v2/Utilities/PersonPreferences/d89555ca-9ae4-4d62-8af1-e5e463c1ef65/$( Get-IdKey $block )" @{ Preferences = @{ $name = $f.v } } | Out-Null
    $r = Invoke-Sql 'SELECT Id,[Key] K FROM PersonPreference WHERE [Key] LIKE @k AND EntityId=@b' @{ k = "%$name"; b = $block }
    if ( -not $r ) { throw "The saved filter $( $f.b ) was not found." }
    Add-Item "savedFilter/$( $f.b )/$( $f.id )" PersonPreference Key $r.Id -Path '(part of the name)' -Format idkey -Expected $f.id -RefersTo $f.of -Action leaveAlone -Method rock -How 'REST v2 POST Utilities/PersonPreferences, the call the blocks make' -Note 'Decision 12: these filters go back to their defaults after a rotation.'
}
Save-Items
Invoke-Sql "SELECT p.Id,p.[Key],p.Value,p.EntityId FROM PersonPreference p WHERE p.EntityId IN ( $( ( $filters | ForEach-Object { $s.blocks[$_.b].id } ) -join ',' ) )" | Format-Table | Out-String
