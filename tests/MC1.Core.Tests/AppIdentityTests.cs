using MC1.Core.Services;
using Xunit;

namespace MC1.Core.Tests;

/// <summary>Tests run without HesVariant, so they check the regular app's identity.</summary>
public class AppIdentityTests
{
    [Fact]
    public void Regular_build_keeps_its_name_and_folder()
    {
        Assert.False(AppIdentity.IsVariant);
        Assert.Equal("MeshCore", AppIdentity.DisplayName);
        Assert.Equal("MeshCore", AppIdentity.FolderName);
        Assert.Equal("MeshCoreOne.Windows.SingleInstance", AppIdentity.SingleInstanceName);
        Assert.Null(AppIdentity.PreviousFolderName);
    }

    [Fact]
    public void A_renamed_build_moves_its_old_folder_once()
    {
        var parent = Path.Combine(Path.GetTempPath(), "mc1rename-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(parent, "Old"));
            File.WriteAllText(Path.Combine(parent, "Old", "settings.json"), "{}");
            string? used = null;

            AppPaths.MigrateFolder(parent, "Old", "New", f => used = f);
            Assert.Equal(Path.Combine(parent, "New"), used);
            Assert.True(File.Exists(Path.Combine(parent, "New", "settings.json")));
            Assert.False(Directory.Exists(Path.Combine(parent, "Old")));

            // Next start: nothing left to move, the new folder is kept.
            used = null;
            Directory.CreateDirectory(Path.Combine(parent, "Old"));
            AppPaths.MigrateFolder(parent, "Old", "New", f => used = f);
            Assert.Null(used);
            Assert.True(Directory.Exists(Path.Combine(parent, "Old")));

            // No previous name (the regular build): nothing happens.
            AppPaths.MigrateFolder(parent, null, "New", f => used = f);
            Assert.Null(used);
        }
        finally { try { Directory.Delete(parent, true); } catch { } }
    }

    [Fact]
    public void Brand_leaves_text_unchanged_in_the_regular_build()
    {
        Assert.Equal("MeshCore — 3 unread messages", AppIdentity.Brand("MeshCore — 3 unread messages"));
        Assert.Equal("Other text", AppIdentity.Brand("Other text"));
    }
}
