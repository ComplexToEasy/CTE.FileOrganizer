using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.WindowsTests;

/// <summary>Uses isolated synthetic folders below Public Documents, away from protected app-data roots.</summary>
public sealed class WindowsMoveDirectoryChainTests
{
    [Fact]
    public async Task Opens_descendant_and_holds_ancestors_against_rename()
    {
        var anchor = CreateFixture();
        var target = Path.Combine(anchor, "nested");
        Directory.CreateDirectory(target);
        try
        {
            using var scanner = new WindowsSafeScanFileSystem();
            var identity = await scanner.GetDirectoryIdentityAsync(anchor, CancellationToken.None);
            Assert.NotNull(identity);

            using var chain = await WindowsMoveDirectoryChain.OpenAsync(anchor, identity!, target,
                cancellationToken: CancellationToken.None);

            Assert.Equal(Path.GetFullPath(target), chain.TargetPath, StringComparer.OrdinalIgnoreCase);
            Assert.False(chain.Leaf.IsInvalid);
            Assert.ThrowsAny<IOException>(() => Directory.Move(anchor, anchor + "-renamed"));
            var created = Path.Combine(target, "created-by-fixture");
            Directory.CreateDirectory(created);
            Assert.True(Directory.Exists(created));
        }
        finally { Directory.Delete(anchor, recursive: true); }
    }

    [Fact]
    public async Task Rejects_anchor_replaced_after_scan()
    {
        var anchor = CreateFixture();
        var moved = anchor + "-original";
        var target = Path.Combine(anchor, "nested");
        Directory.CreateDirectory(target);
        try
        {
            using var scanner = new WindowsSafeScanFileSystem();
            var identity = await scanner.GetDirectoryIdentityAsync(anchor, CancellationToken.None);
            Assert.NotNull(identity);
            Directory.Move(anchor, moved);
            Directory.CreateDirectory(target);

            await Assert.ThrowsAsync<ReviewedRootChangedException>(() => WindowsMoveDirectoryChain.OpenAsync(anchor,
                identity!, target, cancellationToken: CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(anchor)) Directory.Delete(anchor, recursive: true);
            if (Directory.Exists(moved)) Directory.Delete(moved, recursive: true);
        }
    }

    private static string CreateFixture()
    {
        var baseRoot = Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments);
        Assert.False(string.IsNullOrWhiteSpace(baseRoot), "Public Documents is required for isolated fixtures.");
        var root = Path.Combine(baseRoot, "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
