# Creates the test page and blocks, and temporarily lets admins use the REST v2 model endpoints.
# 90-cleanup.ps1 removes the temporary permissions.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
Connect-Rock
$s = Read-State

$controllers = 'People','Groups','DefinedValues','Workflows','FinancialGateways','FinancialPaymentDetails','AssetStorageProviders','AIProviders','ServiceJobs',
    'SignatureDocuments','SignatureDocumentTemplates','RegistrationTemplates','RegistrationTemplateForms','RegistrationTemplateFormFields','RegistrationInstances',
    'RegistrationSessions','Registrations','Campuses','Blocks','Attributes'
if ( -not $s.authIds ) {
    $s.authIds = @()
    $et = Get-SqlValue "SELECT Id FROM EntityType WHERE Name='Rock.Model.RestController'"
    foreach ( $c in $controllers ) {
        $id = Get-SqlValue "SELECT Id FROM RestController WHERE ClassName=@n" @{ n = "Rock.Rest.v2.Models.${c}Controller" }
        if ( -not $id ) { Write-Host "No controller: $c"; continue }
        foreach ( $act in 'ExecuteUnrestrictedRead','ExecuteUnrestrictedWrite','ExecuteRead','ExecuteWrite' ) {
            $s.authIds += [int]( Invoke-Rock Post '/api/Auths' @{ EntityTypeId = $et; EntityId = $id; Order = 0; Action = $act; AllowOrDeny = 'A'; SpecialRole = 0; GroupId = 2 } )
        }
    }
    Save-State $s
}
if ( -not $s.pageId ) {
    $parent = Invoke-Sql "SELECT Id,LayoutId FROM Page WHERE Guid='5B6DBC42-8B03-4D15-8D92-AAFA28FD8616'"
    $s.pageId = [int]( Invoke-Rock Post '/api/Pages' @{ InternalName = 'Key Rotation Test Data'; PageTitle = 'Key Rotation Test Data'; BrowserTitle = 'Key Rotation Test Data'; ParentPageId = $parent.Id; LayoutId = $parent.LayoutId; Order = 99; DisplayInNavWhen = 0; EnableViewState = $true; IncludeAdminFooter = $true } )
    $s.pageGuid = "$( Get-SqlValue 'SELECT Guid FROM Page WHERE Id=@i' @{ i = $s.pageId } )"
    Save-State $s
}
if ( -not $s.blocks ) { $s.blocks = @{} }
$blocks = [ordered]@{
    attributes = '791DB49B-58A4-44E1-AEF5-ABFF2F37E197'; registrationEntry = '0252E237-0684-4426-9E5C-D454A13E152A'; workflowList = 'EA76C61F-AA94-4E8B-B105-1EFFC0FEA59A'
    stepTypeList = '6A7C7C71-4760-4E6C-9D6F-6926C81CAF8F'; calendarItemList = '20C68613-F253-4D2F-A465-62AFBB01DCD6'; linkageList = 'AAA65861-B711-4659-8E80-975C72A2AA52'
    mobileComplete = '85A9DDF0-D199-4D7B-887C-9AE8B3508444'; mobileKioskOnly = '85A9DDF0-D199-4D7B-887C-9AE8B3508444'; mobileMissingArea = '85A9DDF0-D199-4D7B-887C-9AE8B3508444'; mobileNeverConfigured = '85A9DDF0-D199-4D7B-887C-9AE8B3508444'
}
$order = 0
foreach ( $k in $blocks.Keys ) {
    $order++
    if ( $s.blocks[$k] ) { continue }
    $bt = Get-SqlValue 'SELECT Id FROM BlockType WHERE Guid=@g' @{ g = $blocks[$k] }
    $id = [int]( Invoke-Rock Post '/api/Blocks' @{ PageId = $s.pageId; BlockTypeId = $bt; Zone = 'Main'; Order = $order; Name = "Key Rotation Test: $k"; OutputCacheDuration = 0 } )
    $s.blocks[$k] = @{ id = $id; guid = "$( Get-SqlValue 'SELECT Guid FROM Block WHERE Id=@i' @{ i = $id } )" }
    Save-State $s
}
"Page $( $s.pageId ), blocks: " + ( ( $s.blocks.Keys | ForEach-Object { "$_=$( $s.blocks[$_].id )" } ) -join ', ' )
