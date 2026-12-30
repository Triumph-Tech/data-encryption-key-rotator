# Removes the temporary permissions that 01-setup.ps1 added. Rock keeps permissions in memory, so restart the site afterwards.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
$s = Read-State
$ids = @( $s.authIds | ForEach-Object { [int]$_ } )
if ( $ids ) { "Removed $( Get-SqlValue "DELETE FROM [Auth] WHERE [Id] IN ( $( $ids -join ',' ) ) AND [Action] IN ('ExecuteUnrestrictedRead','ExecuteUnrestrictedWrite','ExecuteRead','ExecuteWrite'); SELECT @@ROWCOUNT" ) of $( $ids.Count ) temporary permissions."; $s.Remove( 'authIds' ); Save-State $s }
