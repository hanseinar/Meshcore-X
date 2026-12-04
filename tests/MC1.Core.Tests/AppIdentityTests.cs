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
        Assert.Equal("MeshCore", Path.GetFileName(AppPaths.Root.TrimEnd(Path.DirectorySeparatorChar)));
    }

    [Fact]
    public void Brand_leaves_text_unchanged_in_the_regular_build()
    {
        Assert.Equal("MeshCore — 3 unread messages", AppIdentity.Brand("MeshCore — 3 unread messages"));
        Assert.Equal("Other text", AppIdentity.Brand("Other text"));
    }
}
