using System;
using System.Data.SqlClient;
using System.Threading.Tasks;

using DotNet.Testcontainers.Builders;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Testcontainers.MsSql;

namespace DataEncryptionKeyRotator.Tests
{
    /// <summary>
    /// The SQL Server that all tests share. It starts when a test first needs it.
    /// </summary>
    [TestClass]
    public static class SqlServerContainer
    {
        private const string Image = "mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04";

        private static readonly Lazy<Task<MsSqlContainer>> _container = new Lazy<Task<MsSqlContainer>>( () => Task.Run( StartAsync ) );

        /// <summary>
        /// Gets the connection string for a database, or skips the test if Docker isn't available.
        /// </summary>
        public static string GetConnectionString( string database )
        {
            var container = _container.Value.GetAwaiter().GetResult();

            if ( container == null )
            {
                Assert.Inconclusive( "This test needs Docker, which isn't running." );
            }

            return new SqlConnectionStringBuilder( container.GetConnectionString() ) { InitialCatalog = database, Pooling = false }.ConnectionString;
        }

        [AssemblyCleanup]
        public static async Task StopAsync()
        {
            if ( _container.IsValueCreated && await _container.Value is MsSqlContainer container )
            {
                await container.DisposeAsync();
            }
        }

        private static async Task<MsSqlContainer> StartAsync()
        {
            try
            {
                var container = new MsSqlBuilder( Image ).Build();

                await container.StartAsync();
                return container;
            }
            catch ( DockerUnavailableException )
            {
                return null;
            }
        }
    }
}
