using Chronokeep.Helpers;
using System.Runtime.InteropServices;

namespace Chronokeep.Test.Logic
{
    public class WeasyPrintTests
    {
        [Fact]
        public void Windows_uses_the_copy_in_the_program_folder()
        {
            Assert.Equal(Path.Combine(AppContext.BaseDirectory, "weasyprint.exe"),
                WeasyPrint.Find(OSPlatform.Windows, "", _ => false));
        }

        [Theory]
        [InlineData("/usr/bin:/home/me/.local/bin", "/home/me/.local/bin/weasyprint")]
        [InlineData("/usr/bin/", "/usr/bin/weasyprint")]
        public void Linux_looks_through_the_path(string searchPath, string installed)
        {
            Assert.Equal(installed, WeasyPrint.Find(OSPlatform.Linux, searchPath, p => p == installed));
        }

        [Theory]
        [InlineData("/opt/homebrew/bin/weasyprint")]
        [InlineData("/usr/local/bin/weasyprint")]
        [InlineData("/opt/local/bin/weasyprint")]
        public void MacOS_finds_installs_missing_from_the_finders_path(string installed)
        {
            Assert.Equal(installed, WeasyPrint.Find(OSPlatform.OSX, "/usr/bin:/bin", p => p == installed));
            Assert.Null(WeasyPrint.Find(OSPlatform.Linux, "/usr/bin:/bin", p => p == installed));
        }

        [Fact]
        public void Null_when_it_is_not_installed()
        {
            Assert.Null(WeasyPrint.Find(OSPlatform.OSX, "/usr/bin", _ => false));
            Assert.Null(WeasyPrint.Find(OSPlatform.Linux, "", _ => false));
        }
    }
}
