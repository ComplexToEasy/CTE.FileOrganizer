using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public class WindowsPathPolicyTests
{
    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"C:relative")]
    [InlineData(@"\\server\share\folder")]
    [InlineData(@"\\?\C:\folder")]
    [InlineData(@"C:\folder\..\other")]
    [InlineData(@"C:\folder\file:stream")]
    [InlineData(@"C:\folder\NUL.txt")]
    [InlineData(@"C:\folder\COM¹.txt")]
    [InlineData(@"C:\folder\trailing.")]
    [InlineData(@"C:\folder\\child")]
    public void Rejects_unsafe_paths(string path) => Assert.False(WindowsPathPolicy.TryNormalize(path, out _));

    [Fact]
    public void Protected_root_checks_respect_directory_boundaries()
    {
        var roots = new[] { @"C:\Windows" };
        Assert.False(WindowsPathPolicy.AreRootsAllowed(@"c:\WINDOWS\System32", @"C:\work", roots));
        Assert.True(WindowsPathPolicy.AreRootsAllowed(@"C:\WindowsBackup", @"C:\work", roots));
        Assert.False(WindowsPathPolicy.AreRootsAllowed(@"C:\work\child", @"C:\work", roots));
        Assert.True(WindowsPathPolicy.AreRootsAllowed(@"C:\work", @"C:\work\output", roots));
    }
}
