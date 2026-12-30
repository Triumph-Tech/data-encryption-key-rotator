# Puts plain text in settings that Rock 17.14.1 encrypts when it starts. Run this, restart the site, then run 09-startup-after.ps1.
# None of these settings has a server, account or active job behind it, so nothing can use them.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
$s = Read-State
if ( -not $s.startup ) { $s.startup = @{} }
$u = $s.startup
function Add-Plain( [string]$Key, [int]$AttributeId, [int]$EntityId, [string]$Value, [string]$Copy = 'Attribute not supported' ) {
    if ( $u[$Key] ) { return }
    if ( Get-SqlValue 'SELECT Id FROM AttributeValue WHERE AttributeId=@a AND EntityId=@e' @{ a = $AttributeId; e = $EntityId } ) { throw "$Key already has a value." }
    $id = [int]( Get-SqlValue 'INSERT INTO [AttributeValue] ([IsSystem],[AttributeId],[EntityId],[Value],[Guid],[CreatedDateTime],[IsPersistedValueDirty],[PersistedTextValue],[PersistedHtmlValue],[PersistedCondensedTextValue],[PersistedCondensedHtmlValue]) OUTPUT INSERTED.[Id] VALUES (0,@a,@e,@v,NEWID(),GETDATE(),0,@c,@c,@c,@c)' @{ a = $AttributeId; e = $EntityId; v = $Value; c = $Copy } )
    $u[$Key] = @{ id = $id; text = $Value }; Save-State $s
}
Add-Plain 'SMTP Password' 476 0 'fake-smtp-password'
Add-Plain 'Twilio Token' 8100 0 'fake-twilio-token'
Add-Plain 'SendGrid APIKey' 8082 0 'SG.fake-sendgrid-key'
Add-Plain 'SmartyStreets AuthToken' 3343 0 'fake-smarty-component-token'
if ( -not $u.powerBiAccount ) {
    $u.powerBiAccount = [int]( Get-SqlValue "INSERT INTO [DefinedValue] ([IsSystem],[DefinedTypeId],[Order],[Value],[IsActive],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES (0,69,1,'Key Rotation Test Power BI startup',1,NEWID(),GETDATE())" ); Save-State $s
}
Add-Plain 'Power BI AccessToken' 2247 $u.powerBiAccount ( 'fake.startup.token.' + ( 'Qw3-' * 300 ) )
if ( -not $u.job ) {
    $u.job = [int]( Get-SqlValue "INSERT INTO [ServiceJob] ([IsSystem],[IsActive],[Name],[Class],[CronExpression],[NotificationStatus],[EnableHistory],[HistoryCount],[Guid],[CreatedDateTime]) OUTPUT INSERTED.[Id] VALUES (0,0,'Key Rotation Test (inactive, never run)','Rock.Jobs.IndexRockSite','0 0 0 1 1 ? 2099',1,0,1,NEWID(),GETDATE())" ); Save-State $s
}
Add-Plain 'IndexRockSite Password' 2097 $u.job 'fake-index-password' 'fake-index-password'
if ( -not $u.observability ) {
    $r = Invoke-Sql "SELECT Id,DefaultValue V FROM Attribute WHERE [Key]='core_ObservabilityEndpointHeaders' AND EntityTypeQualifierColumn='SystemSetting'"
    $t = Unprotect-Value $r.V; if ( -not $t ) { throw 'The observability headers are not encrypted.' }
    Invoke-Sql 'UPDATE [Attribute] SET [DefaultValue]=@v,[DefaultPersistedTextValue]=@v,[DefaultPersistedHtmlValue]=@v,[DefaultPersistedCondensedTextValue]=@v,[DefaultPersistedCondensedHtmlValue]=@v WHERE [Id]=@i' @{ v = $t; i = $r.Id } | Out-Null
    $u.observability = @{ id = $r.Id; text = $t }; Save-State $s
}
# History on for saved check-in configurations, so the next save writes IdKeys to AttributeValueHistorical. 09 turns it off again.
Invoke-Sql 'UPDATE [Attribute] SET [EnableHistory]=1 WHERE [Id]=5951' | Out-Null
"Startup items: $( $u.Count )"
