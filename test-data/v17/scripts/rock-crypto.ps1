# Runs in Windows PowerShell 5.1. Loads the site's own Rock.dll and calls Rock.Security.Encryption and Rock.Utility.IdHasher.
# Reads a JSON array of { op, text, purpose } from -InFile and writes a JSON array of results to -OutFile.
# The key is read by Rock from web.config. It is never printed or written.
param( [Parameter( Mandatory = $true )][string]$RockWeb, [string]$InFile, [string]$OutFile )
$ErrorActionPreference = 'Stop'
[AppDomain]::CurrentDomain.SetData( 'APP_CONFIG_FILE', "$RockWeb\web.config" )
Add-Type -AssemblyName System.Configuration
$np = [Reflection.BindingFlags]'NonPublic,Static'
$cm = [System.Configuration.ConfigurationManager]
$cm.GetField( 's_initState', $np ).SetValue( $null, 0 )
$cm.GetField( 's_configSystem', $np ).SetValue( $null, $null )
$cm.Assembly.GetType( 'System.Configuration.ClientConfigPaths' ).GetField( 's_current', $np ).SetValue( $null, $null )
Add-Type -TypeDefinition @'
public static class BinResolver {
    public static void Attach( string dir ) {
        System.AppDomain.CurrentDomain.AssemblyResolve += ( s, e ) => {
            var p = System.IO.Path.Combine( dir, new System.Reflection.AssemblyName( e.Name ).Name + ".dll" );
            return System.IO.File.Exists( p ) ? System.Reflection.Assembly.LoadFrom( p ) : null;
        };
    }
}
'@
[BinResolver]::Attach( "$RockWeb\Bin" )
$rock = [Reflection.Assembly]::LoadFrom( "$RockWeb\Bin\Rock.dll" )
$enc = $rock.GetType( 'Rock.Security.Encryption' )
$encP = $enc.GetMethod( 'EncryptStringForPurpose', $np ); $decP = $enc.GetMethod( 'DecryptStringForPurpose', $np, $null, [type[]]@( [string], [string] ), $null )
$one = [type[]]@( [string] )
$encN = $enc.GetMethod( 'EncryptString', $one ); $decN = $enc.GetMethod( 'DecryptString', $one )
$hash = $rock.GetType( 'Rock.Utility.IdHasher' ).GetProperty( 'Instance' ).GetValue( $null )
$utf8 = New-Object Text.UTF8Encoding $false
$in = [IO.File]::ReadAllText( $InFile, $utf8 ) | ConvertFrom-Json
$out = New-Object Collections.Generic.List[object]
foreach ( $i in $in ) {
    $r = switch ( $i.op ) {
        'encrypt' { if ( $i.purpose ) { $encP.Invoke( $null, @( [string]$i.text, [string]$i.purpose ) ) } else { $encN.Invoke( $null, @( [string]$i.text ) ) } }
        'decrypt' { if ( $i.purpose ) { if ( $decP ) { $decP.Invoke( $null, @( [string]$i.text, [string]$i.purpose ) ) } } else { $decN.Invoke( $null, @( [string]$i.text ) ) } }
        'id' { $hash.GetId( [string]$i.text ) }
        'idKey' { $hash.GetHash( [int]$i.text ) }
    }
    $out.Add( @{ result = $r } )
}
$ser = New-Object System.Web.Script.Serialization.JavaScriptSerializer -ErrorAction SilentlyContinue
if ( -not $ser ) { Add-Type -AssemblyName System.Web.Extensions; $ser = New-Object System.Web.Script.Serialization.JavaScriptSerializer }
$ser.MaxJsonLength = [int]::MaxValue
[IO.File]::WriteAllText( $OutFile, '[' + ( ( $out | ForEach-Object { if ( $null -eq $_.result ) { 'null' } else { $ser.Serialize( [string]$_.result ) } } ) -join ',' ) + ']', $utf8 )
