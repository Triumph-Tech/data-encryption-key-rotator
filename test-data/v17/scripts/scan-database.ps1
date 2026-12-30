# Reads every text column in every table. Lists columns holding text that starts with, or contains, EAAAA, and columns holding IdKeys.
# An IdKey is a 10 character word that decodes with this site's key and encodes back to the same word. Nothing is changed.
param( [Parameter( Mandatory )][string]$RockWeb )
. "$PSScriptRoot\lib.ps1" -RockWeb $RockWeb
$hashDll = "$RockWeb\Bin\Hashids.net.dll"
$std = 'System.Runtime','System.Collections','System.Collections.Concurrent','System.Linq','System.Data.Common','System.Data.SqlClient','System.ComponentModel.Primitives','System.Text.RegularExpressions','System.Threading.Tasks.Parallel','System.Threading','netstandard','mscorlib'
Add-Type -ReferencedAssemblies ( $std + $hashDll ) -IgnoreWarnings -WarningAction SilentlyContinue -TypeDefinition @'
using System; using System.Collections.Concurrent; using System.Collections.Generic; using System.Data.SqlClient; using System.Linq; using System.Text.RegularExpressions; using System.Threading.Tasks;
public class ScanHit { public string Table, Column, Kind, Example; public int Rows; }
public static class DbScan {
    static readonly Regex Word = new Regex( "(?<![A-Za-z0-9])[A-Za-z0-9]{10}(?![A-Za-z0-9])", RegexOptions.Compiled );
    static readonly Regex Wrap = new Regex( "EAAAA[A-Za-z0-9+/]{43,}", RegexOptions.Compiled );
    public static long Cells;
    public static List<ScanHit> Run( string cs, List<string[]> tables, string salt ) {
        var hits = new ConcurrentBag<ScanHit>();
        Parallel.ForEach( tables, new ParallelOptions { MaxDegreeOfParallelism = 4 }, t => {
            var hash = new HashidsNet.Hashids( salt, 10 ); var cols = t.Skip( 1 ).ToArray(); var found = new Dictionary<string, ScanHit>();
            using ( var c = new SqlConnection( cs ) ) { c.Open();
                using ( var cmd = new SqlCommand( "SELECT " + string.Join( ",", cols.Select( x => "[" + x + "]" ) ) + " FROM [" + t[0] + "] WITH (NOLOCK)", c ) { CommandTimeout = 300 } )
                using ( var r = cmd.ExecuteReader() ) while ( r.Read() ) for ( int i = 0; i < cols.Length; i++ ) {
                    if ( r.IsDBNull( i ) ) continue;
                    var v = r.GetValue( i ).ToString(); System.Threading.Interlocked.Increment( ref Cells );
                    if ( v.IndexOf( "EAAAA", StringComparison.Ordinal ) >= 0 ) Hit( found, t[0], cols[i], v.StartsWith( "EAAAA", StringComparison.Ordinal ) ? "starts" : ( Wrap.IsMatch( v ) ? "containsLong" : "containsShort" ), "" );
                    string word = null;
                    foreach ( Match m in Word.Matches( v ) ) {
                        var w = m.Value; if ( !w.Any( char.IsUpper ) || !w.Any( char.IsLower ) ) continue;
                        int[] d; try { d = hash.Decode( w ); } catch { continue; }
                        if ( d.Length == 1 && hash.Encode( d ) == w ) { word = d[0].ToString(); break; }
                    }
                    if ( word != null ) Hit( found, t[0], cols[i], "idkey", word );
                } }
            foreach ( var h in found.Values ) hits.Add( h );
        } );
        return hits.OrderBy( h => h.Kind ).ThenBy( h => h.Table ).ThenBy( h => h.Column ).ToList();
    }
    static void Hit( Dictionary<string, ScanHit> f, string t, string c, string k, string e ) { ScanHit h; if ( !f.TryGetValue( c + k, out h ) ) f[c + k] = h = new ScanHit { Table = t, Column = c, Kind = k, Example = e }; h.Rows++; }
}
'@
$cols = Invoke-Sql "SELECT t.name T, c.name C FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id JOIN sys.types y ON y.user_type_id=c.user_type_id WHERE y.name IN ('nvarchar','varchar','nchar','char','ntext','text','xml') AND c.is_computed=0 ORDER BY t.name,c.column_id"
$tables = [System.Collections.Generic.List[string[]]]::new()
$cols | Group-Object T | ForEach-Object { $tables.Add( [string[]]( @( $_.Name ) + @( $_.Group.C ) ) ) }
[xml]$w = Get-Content "$RockWeb\web.config" -Raw; $salt = ( $w.configuration.appSettings.add | Where-Object key -eq 'DataEncryptionKey' ).value.Substring( 0, 40 ); $w = $null

$hits = [DbScan]::Run( "Server=localhost;Database=$ExpectedDatabase;Integrated Security=true;TrustServerCertificate=true", $tables, $salt ); $salt = $null
"Tables: $( $tables.Count ), text columns: $( $cols.Count ), values read: $( [DbScan]::Cells )"
$hits | Select-Object Kind, Table, Column, Rows, Example | Format-Table -AutoSize | Out-String -Width 160
