using System;
using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataEncryptionKeyRotator.Tests
{
    [TestClass]
    public class ProgressLineTests
    {
        [TestMethod]
        public void OnScreen_OneLineIsReplacedAndThenRemoved()
        {
            var output = new StringWriter();

            using ( var progress = new ProgressLine( output, 30, TimeSpan.Zero ) )
            {
                progress.ShowRows( "Values", 500, 2000 );
                progress.ShowStep( "Short" );
                progress.ShowStep( "A step that is too long for the line" );
            }

            Assert.AreEqual(
                "\r  Values: 500 of 2,000 (25%)"
                + "\r  Short                     "
                + "\r  A step that is too long for "
                + "\r                              \r",
                output.ToString() );
        }

        [TestMethod]
        public void OnScreen_StepsAreNeverLeftOut()
        {
            var output = new StringWriter();

            using ( var progress = new ProgressLine( output, 80, TimeSpan.FromHours( 1 ) ) )
            {
                progress.ShowRows( "Values", 1, 2 );
                progress.ShowStep( "One" );
                progress.ShowStep( "Two" );
            }

            Assert.AreEqual( "\r  One\r  Two\r     \r", output.ToString() );
        }

        [TestMethod]
        public void InAFile_OrdinaryLinesAreWrittenNowAndThen()
        {
            var often = new StringWriter();
            var seldom = new StringWriter();

            foreach ( var (output, interval) in new[] { (often, TimeSpan.Zero), (seldom, TimeSpan.FromHours( 1 )) } )
            {
                using ( var progress = new ProgressLine( output, null, interval ) )
                {
                    progress.ShowRows( "Values", 3, 0 );
                    progress.ShowStep( "One" );
                }
            }

            Assert.AreEqual( $"  Values: 3{Environment.NewLine}  One{Environment.NewLine}", often.ToString() );
            Assert.AreEqual( string.Empty, seldom.ToString() );
        }
    }
}
