using System.Collections.Generic;
using System.Linq;

using DataEncryptionKeyRotator.Conversion;
using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Profiles;
using DataEncryptionKeyRotator.Scanning;

namespace DataEncryptionKeyRotator.Site
{
    /// <summary>
    /// The rows of one location, known or unknown, and how to convert them.
    /// </summary>
    internal sealed class RowSource
    {
        private RowSource( string name, string schema, string table, string column, string idColumn, string rows, Shape shape )
        {
            Name = name;
            Schema = schema;
            Table = table;
            Column = column;
            IdColumn = idColumn;
            Rows = rows;
            Shape = shape;
        }

        public string Name { get; }

        public string Schema { get; }

        public string Table { get; }

        public string Column { get; }

        public string IdColumn { get; }

        /// <summary>
        /// SQL that is true for the location's rows, using <c>t</c> for the table.
        /// </summary>
        public string Rows { get; }

        public Shape Shape { get; }

        /// <summary>
        /// The column that tells Rock's job to rebuild a row's display copies, or <c>null</c> if the table has none.
        /// </summary>
        public string OutOfDateColumn
        {
            get
            {
                switch ( QuotedTable )
                {
                    case "[dbo].[AttributeValue]":
                        return "IsPersistedValueDirty";
                    case "[dbo].[Attribute]":
                        return "IsDefaultPersistedValueDirty";
                    default:
                        return null;
                }
            }
        }

        public string QuotedTable => $"{Quote( Schema )}.{Quote( Table )}";

        /// <summary>
        /// Every row with a value, including plain text.
        /// </summary>
        public static RowSource ForKnown( Location location )
        {
            return new RowSource( location.Name, "dbo", location.Table, location.Column, "Id", $"t.{Quote( location.Column )} <> '' AND {location.Rows ?? "1 = 1"}", location.Shape );
        }

        /// <summary>
        /// Only the rows that start like an encrypted value.
        /// </summary>
        public static RowSource ForUnknown( UnknownColumn unknown, string idColumn, IReadOnlyList<Location> known )
        {
            var column = new TextColumn( unknown.Schema, unknown.Table, unknown.Column );
            var attribute = unknown.AttributeId.HasValue ? $" AND t.[AttributeId] = {unknown.AttributeId}" : string.Empty;

            return new RowSource( unknown.Name, unknown.Schema, unknown.Table, unknown.Column, idColumn, GetUnknownRows( column, known, NormalEncryption.Prefix + "%" ) + attribute, Shape.Whole( Encrypted.Normal ) );
        }

        /// <summary>
        /// Gets SQL for the rows of a column that match a pattern and aren't in a known location.
        /// </summary>
        public static string GetUnknownRows( TextColumn column, IReadOnlyList<Location> known, string pattern )
        {
            // Base64 is case-sensitive, but most Rock databases are not.
            var sql = $"t.{Quote( column.Column )} COLLATE Latin1_General_BIN2 LIKE '{pattern}'";

            return known
                .Where( l => $"{l.Table}.{l.Column}" == column.Name && l.Rows != null )
                .Aggregate( sql, ( current, l ) => $"{current} AND NOT ( {l.Rows} )" );
        }

        public static string Quote( string name ) => $"[{name.Replace( "]", "]]" )}]";
    }
}
