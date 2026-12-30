# Fills registration sessions and signature documents through the Registration Entry block, the same calls a browser makes.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
Connect-Rock
$s = Read-State; $g = $s.reg
if ( -not $g.sessions ) { $g.sessions = @{} }
function Get-Guid( [string]$Table, [int]$Id ) { return "$( Get-SqlValue "SELECT [Guid] FROM [$Table] WHERE [Id]=@i" @{ i = $Id } )" }
$ff = @{}; foreach ( $k in @( $g.Keys ) | Where-Object { $_ -match 'Field' } ) { $ff[$k] = Get-Guid RegistrationTemplateFormField $g[$k] }
$regMatrixAttr = Get-Guid Attribute $s.attributes.registrationMatrix
$adminGuid = Get-Guid Person 1
$blk = $s.blocks.registrationEntry.guid

# A made-up drawn signature: a real PNG image, about the size a signature pad sends.
Add-Type -AssemblyName System.Drawing
$bmp = [System.Drawing.Bitmap]::new( 400, 120 ); $gr = [System.Drawing.Graphics]::FromImage( $bmp ); $gr.Clear( 'White' ); $rnd = [Random]::new( 7 )
$pts = 0..90 | ForEach-Object { [System.Drawing.PointF]::new( 10 + $_ * 4, 60 + 45 * [Math]::Sin( $_ / 3 ) + $rnd.Next( -8, 8 ) ) }
$gr.DrawCurve( [System.Drawing.Pen]::new( 'Black', 2 ), [System.Drawing.PointF[]]$pts ); $ms = [IO.MemoryStream]::new(); $bmp.Save( $ms, [System.Drawing.Imaging.ImageFormat]::Png )
$drawnSig = 'data:image/png;base64,' + [Convert]::ToBase64String( $ms.ToArray() )

function Call( [string]$Kind, [string]$Action, [hashtable]$Data, [hashtable]$Extra = @{}, [switch]$AllowError ) {
    return Invoke-BlockAction $s.pageGuid $blk $Action $Data ( @{ RegistrationInstanceId = "$( $g["${Kind}Instance"] )" } + $Extra ) -AllowError:$AllowError
}
function New-Registrant( [string]$Kind, [string]$First, [string]$PersonGuid ) {
    $r = [ordered]@{ guid = "$( [guid]::NewGuid() )"; familyGuid = "$( [guid]::NewGuid() )"; personGuid = $( if ( $PersonGuid ) { $PersonGuid } ); isOnWaitList = $false; isNewFamily = $false; cost = 0; feeItemQuantities = @{}; existingSignatureDocumentGuid = $null; signatureData = $null
        fieldValues = @{ $ff["${Kind}FieldFirst"] = $First; $ff["${Kind}FieldLast"] = 'Rotationtest'; $ff["${Kind}FieldEmail"] = "$First@example.invalid".ToLower() } }
    if ( $PersonGuid ) { $r.fieldValues[$ff["${Kind}FieldFirst"]] = 'Admin'; $r.fieldValues[$ff["${Kind}FieldLast"]] = 'Admin'; $r.fieldValues[$ff["${Kind}FieldEmail"]] = 'admin@organization.com' }
    if ( $Kind -eq 'free' ) { $r.fieldValues[$ff.freeFieldSecret] = "fake answer from $First"; $r.fieldValues[$ff.freeFieldSsn] = '000-44-4444' }
    return $r
}
function New-Args( [string]$Kind, $Registrants ) {
    return @{ registrationSessionGuid = "$( [guid]::NewGuid() )"; registrationGuid = $null; registrants = @( $Registrants ); fieldValues = @{}; registrar = @{ nickName = 'Testy'; lastName = 'Rotationtest'; email = 'testy@example.invalid'; updateEmail = $false; familyGuid = $null }; gatewayToken = $null; savedAccountGuid = $null; discountCode = $null; amountToPayNow = $( if ( $Kind -eq 'paid' ) { 50 } else { 0 } ); paymentPlan = $null }
}
# Fills in the default answers, which gives a person with a saved matrix an attributeMatrixKey.
function Add-Defaults( [string]$Kind, $A, $R ) {
    $forms = @( @{ guid = ( Get-Guid RegistrationTemplateForm $g["${Kind}Form"] ); fields = @( @{ guid = $ff["${Kind}FieldMatrix"]; fieldSource = 1 } ) } )
    $d = Call $Kind GetDefaultAttributeFieldValues @{ args = $A; forms = $forms; registrantGuid = $R.guid }
    $R.fieldValues[$ff["${Kind}FieldMatrix"]] = $d.( $ff["${Kind}FieldMatrix"] )
}
function Add-Signature( [string]$Kind, $A, $R ) {
    $doc = Call $Kind GetSignatureDocumentData @{ args = $A; registrantGuid = $R.guid }
    $sig = if ( $Kind -eq 'free' ) { $drawnSig } else { '' }
    $R.signatureData = Call $Kind SignDocument @{ args = $A; registrantGuid = $R.guid; documentHtml = $doc.documentHtml; securityToken = $doc.securityToken; signature = @{ signatureData = $sig; signedByName = 'Testy Rotationtest'; signedByEmail = 'testy@example.invalid' } }
}
function Save-Session( [string]$Name, $A, [string]$How ) {
    $id = Get-SqlValue 'SELECT Id FROM RegistrationSession WHERE Guid=@g' @{ g = $A.registrationSessionGuid }
    if ( -not $id ) { throw "No session row for $Name" }
    $g.sessions[$Name] = @{ id = [int]$id; how = $How; method = 'rock' }; Save-State $s
}

if ( -not $g.sessions.drawnWithMatrix ) {
    $r = New-Registrant free Admin $adminGuid; $a = New-Args free $r; Add-Defaults free $a $r; Add-Signature free $a $r
    $null = Call free PersistSession @{ args = $a }; Save-Session drawnWithMatrix $a 'Registration Entry block, SignDocument then PersistSession'
}
if ( -not $g.sessions.severalRegistrants ) {
    $rs = @( ( New-Registrant free Admin $adminGuid ), ( New-Registrant free Zoë ), ( New-Registrant free Unsigned ) ); $a = New-Args free $rs
    foreach ( $r in $rs ) { Add-Defaults free $a $r }
    Add-Signature free $a $rs[0]; Add-Signature free $a $rs[1]
    $null = Call free PersistSession @{ args = $a }; Save-Session severalRegistrants $a 'Registration Entry block, SignDocument then PersistSession'
}
if ( -not $g.sessions.waitingOnPayment ) {
    $r = New-Registrant paid Admin $adminGuid; $a = New-Args paid $r; Add-Defaults paid $a $r; Add-Signature paid $a $r
    $u = Call paid GetPaymentRedirect @{ args = $a; returnUrl = "$SiteUrl/page/$( $s.pageId )?RegistrationInstanceId=$( $g.paidInstance )" }
    if ( "$u" -notmatch '^javascript:' ) { throw 'Unexpected payment redirect.' }
    Save-Session waitingOnPayment $a 'Registration Entry block, GetPaymentRedirect with the Test Redirection gateway'
}
if ( -not $g.sessions.noSignature ) {
    $r = New-Registrant free Nosign; $a = New-Args free $r
    $null = Call free PersistSession @{ args = $a }; Save-Session noSignature $a 'Registration Entry block, PersistSession'
}
# The local test block has no captcha to show, so its own setting turns the captcha off.
Invoke-Rock Patch "/api/v2/models/blocks/$( $s.blocks.registrationEntry.id )/attributevalues" @{ DisableCaptchaSupport = 'True' } | Out-Null
# Real submissions, which create SignatureDocument rows with a PDF.
foreach ( $kind in 'free', 'paid' ) {
    if ( -not $g["${kind}Submitted"] ) {
        $r = New-Registrant $kind "Signer$kind"; $a = New-Args $kind $r
        if ( $kind -eq 'free' ) {
            $a.fieldValues[$regMatrixAttr] = ConvertTo-Json -Compress -Depth 5 @{ matrixItems = @( @{ guid = '00000000-0000-0000-0000-000000000000'; order = 0; editValues = @{ KrtItemText = 'Registration row'; KrtItemSecret = 'fake registration matrix secret' } } ) }
        }
        else { $a.amountToPayNow = 0; $a.gatewayToken = "$( [guid]::NewGuid() ):50"; $a.amountToPayNow = 50 }
        Add-Signature $kind $a $r
        $res = Call $kind SubmitRegistration @{ args = $a }
        $row = Invoke-Sql 'SELECT TOP 1 r.Id R, r.Guid G, rr.SignatureDocumentId D FROM Registration r JOIN RegistrationRegistrant rr ON rr.RegistrationId=r.Id WHERE r.RegistrationInstanceId=@i ORDER BY r.Id DESC' @{ i = $g["${kind}Instance"] }
        $g["${kind}Submitted"] = @{ registrationId = $row.R; guid = "$( $row.G )"; signatureDocumentId = $row.D; session = $a.registrationSessionGuid }; Save-State $s
    }
}
# Editing a saved registration gives the registration-level matrix answer its key.
if ( -not $g.sessions.editingRegistration ) {
    $e = @{ RegistrationId = "$( $g.freeSubmitted.registrationId )" }
    $init = Call free RefreshObsidianBlockInitialization @{} $e
    $old = $init.configurationValues.session
    $a = New-Args free $old.registrants; $a.registrationGuid = $old.registrationGuid; $a.fieldValues = $old.fieldValues; $a.registrar = $old.registrar
    $null = Call free PersistSession @{ args = $a } $e; Save-Session editingRegistration $a 'Registration Entry block, loaded a saved registration then PersistSession'
}
"Sessions: $( $g.sessions.Keys -join ', ' )"
