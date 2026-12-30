using DataEncryptionKeyRotator.Conversion;

namespace DataEncryptionKeyRotator.Profiles
{
    /// <summary>
    /// One place where Rock saves encrypted values or IdKeys.
    /// </summary>
    internal sealed class Location
    {
        /// <param name="name">Identifies the location in run files, so it must never change.</param>
        /// <param name="rows">
        /// SQL that is true for the location's rows, using <c>t</c> for the
        /// table. It must never be NULL, because it is also used with NOT.
        /// </param>
        /// <param name="shape">Where the values are. Leave it out if the whole text is one encrypted value.</param>
        public Location( string name, string table, string column, string rows = null, Shape shape = null )
        {
            Name = name;
            Table = table;
            Column = column;
            Rows = rows;
            Shape = shape ?? Shape.Whole( Encrypted.Normal );
        }

        public string Name { get; }

        public string Table { get; }

        public string Column { get; }

        /// <summary>
        /// Which rows belong to the location, or <c>null</c> for all of them.
        /// </summary>
        public string Rows { get; }

        public Shape Shape { get; }
    }
}
