# Run after the restart. Records what Rock encrypted while starting, then adds plain text that is still waiting.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
Connect-Rock
$s = Read-State; $u = $s.startup
foreach ( $k in $u.Keys | Where-Object { $_ -notin 'powerBiAccount', 'job', 'observability', 'late' } ) {
    if ( ( Unprotect-Value ( Get-SqlValue 'SELECT Value FROM AttributeValue WHERE Id=@i' @{ i = $u[$k].id } ) ) -cne $u[$k].text ) { throw "Rock did not encrypt $k. Restart the site first." }
    $note = if ( $k -like 'IndexRockSite*' ) { 'The attribute is a plain Text field, so a rule based on field type misses it. Its four display copies also hold the encrypted value.' }
    Add-Item "startup/$k" AttributeValue Value $u[$k].id -Format normal -Expected $u[$k].text -Action convert -Method rockStartup -How 'SQL wrote plain text, and Rock encrypted it while starting' -Note $note
}
$t = Unprotect-Value ( Get-SqlValue 'SELECT DefaultValue FROM Attribute WHERE Id=@i' @{ i = $u.observability.id } )
if ( $t -cne $u.observability.text ) { throw 'Rock did not encrypt the observability headers.' }
Add-Item 'systemSetting/core_ObservabilityEndpointHeaders' Attribute DefaultValue $u.observability.id -Format normal -Expected $t -Action convert -Method rockStartup -How 'SQL wrote plain text, and Rock encrypted it while starting' -Note 'No endpoint is set, so nothing is sent.'

if ( -not $u.late ) { $u.late = @{} }
$plain = @(
    @{ n = 'AzureServiceBus AccessKey'; a = 6785; v = 'fake-service-bus-key'; note = 'Not on the startup list, so it stays plain text even after a restart.' }
    @{ n = 'RabbitMq Password'; a = 6792; v = 'fake-rabbit-password'; note = 'Not on the startup list, so it stays plain text even after a restart.' }
    @{ n = 'Mailgun APIKey'; a = [int]( Get-SqlValue "SELECT a.Id FROM Attribute a JOIN EntityType e ON e.Id=a.EntityTypeId WHERE e.Name='Rock.Communication.Transport.MailgunHttp' AND a.[Key]='APIKey'" ); v = 'fake-mailgun-key'; note = 'On the startup list. If Rock starts against this database before the tool runs, Rock encrypts it and the expected action becomes convert.' }
)
foreach ( $p in $plain ) {
    if ( -not $u.late[$p.n] ) {
        $u.late[$p.n] = [int]( Get-SqlValue "INSERT INTO [AttributeValue] ([IsSystem],[AttributeId],[EntityId],[Value],[Guid],[CreatedDateTime],[IsPersistedValueDirty],[PersistedTextValue],[PersistedHtmlValue],[PersistedCondensedTextValue],[PersistedCondensedHtmlValue]) OUTPUT INSERTED.[Id] VALUES (0,@a,0,@v,NEWID(),GETDATE(),0,@c,@c,@c,@c)" @{ a = $p.a; v = $p.v; c = 'Attribute not supported' } ); Save-State $s
    }
    Add-Item "plainText/$( $p.n )" AttributeValue Value $u.late[$p.n] -Format plain -Expected $p.v -Action leaveAlone -Method sql -How 'SQL insert' -Reason 'Plain text' -Note $p.note
}

# Save a check-in configuration twice while history is on, so AttributeValueHistorical holds IdKeys.
if ( -not $s.idKeyHistory ) {
    $dv = Get-SqlValue 'SELECT EntityId FROM AttributeValue WHERE Id=@i' @{ i = $s.checkin.weekend }
    foreach ( $areas in @( 15, 16 ), @( 15, 16, 17, 18 ) ) {
        $bag = @{ id = ( Get-IdKey $dv ); name = 'Key Rotation Test weekend'; description = 'Made-up test data'; campuses = @(); settings = @{ templateId = ( Get-IdKey 14 ); areaIds = @( $areas | ForEach-Object { Get-IdKey $_ } ); themeName = 'CheckinElectric' } }
        Invoke-BlockAction '7D1732D5-3957-475F-A259-4DB8261C2049' 'CE181DB5-483B-4BA0-AF2F-7CD847B7CF2D' SaveConfiguration @{ box = @{ bag = $bag; validProperties = @( 'name', 'description', 'campuses', 'settings' ) } } | Out-Null
    }
    $s.idKeyHistory = $true; Save-State $s
}
Invoke-Sql 'UPDATE [Attribute] SET [EnableHistory]=0 WHERE [Id]=5951' | Out-Null
Save-Items
"Items: $( $items.Count )"
Invoke-Sql 'SELECT h.Id,h.Value,h.ValueFormatted FROM AttributeValueHistorical h WHERE h.AttributeValueId=@i' @{ i = $s.checkin.weekend } | Format-List | Out-String
