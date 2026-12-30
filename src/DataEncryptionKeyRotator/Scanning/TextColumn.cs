using System.Collections.Generic;
using System.Linq;

namespace DataEncryptionKeyRotator.Scanning
{
    internal sealed class TextColumn
    {
        public TextColumn( string schema, string table, string name )
        {
            Schema = schema;
            Table = table;
            Column = name;
        }

        public string Schema { get; }

        public string Table { get; }

        public string Column { get; }

        /// <summary>
        /// The name used in run files and shown to people.
        /// </summary>
        public string Name => Schema == "dbo" ? $"{Table}.{Column}" : $"{Schema}.{Table}.{Column}";
    }

    internal sealed class TextTable
    {
        public TextTable( IEnumerable<TextColumn> columns, string idColumn )
        {
            Columns = columns.ToList();
            IdColumn = idColumn;
        }

        public IReadOnlyList<TextColumn> Columns { get; }

        /// <summary>
        /// The primary key, if it is a single whole number. Progress can't be tracked without one.
        /// </summary>
        public string IdColumn { get; }

        public string Schema => Columns[0].Schema;

        public string Name => Columns[0].Table;
    }
}
