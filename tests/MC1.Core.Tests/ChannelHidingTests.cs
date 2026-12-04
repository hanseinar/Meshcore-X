using MC1.Core.Services;
using MeshCore;
using Xunit;

namespace MC1.Core.Tests;

/// <summary>Channels hidden from the chat list on this PC: they stay active and show again when a message arrives.</summary>
public class ChannelHidingTests
{
    [Theory]
    [InlineData(0, 0, false)]          // never hidden
    [InlineData(0, 5000, false)]
    [InlineData(1000, 0, true)]        // hidden, no messages
    [InlineData(1000, 999, true)]      // last message before the hide
    [InlineData(1000, 1000, true)]     // same millisecond as the hide
    [InlineData(1000, 1001, false)]    // a message after the hide shows it again
    public void Hidden_until_a_message_arrives_after_the_hide(long hiddenAt, long latest, bool hidden) =>
        Assert.Equal(hidden, ChannelVisibility.IsHidden(hiddenAt, latest));

    [Fact]
    public async Task Hiding_is_saved_kept_by_a_resync_and_shown_by_a_new_message()
    {
        await using var f = new AppFixture();
        await f.ConnectAsync();
        var app = f.App;
        var rid = app.RadioId!;
        var channel = app.Channels.GetAll().First(c => c.Idx == 1);
        var before = app.Db.GetChannel(rid, 1)!.LastMessageAt;

        app.Channels.HideFromList(channel, at: before + 1000);
        var saved = app.Db.GetChannel(rid, 1)!;
        Assert.Equal(before + 1000, saved.HiddenAt);
        Assert.True(ChannelVisibility.IsHidden(saved.HiddenAt, saved.LastMessageAt));

        // Reading the channels from the radio again keeps the hide; notifications are not touched.
        await app.Channels.SyncAsync(CancellationToken.None);
        var synced = app.Db.GetChannel(rid, 1)!;
        Assert.Equal(before + 1000, synced.HiddenAt);
        Assert.Equal(channel.NotificationLevel, synced.NotificationLevel);

        // A message after the hide brings it back.
        app.Db.UpdateChannelLastMessage(rid, 1, before + 2000);
        var later = app.Db.GetChannel(rid, 1)!;
        Assert.False(ChannelVisibility.IsHidden(later.HiddenAt, later.LastMessageAt));

        // Hiding again hides it until the next message.
        app.Channels.HideFromList(later, at: before + 3000);
        var again = app.Db.GetChannel(rid, 1)!;
        Assert.True(ChannelVisibility.IsHidden(again.HiddenAt, again.LastMessageAt));

        app.Channels.ShowInList(again);
        Assert.Equal(0, app.Db.GetChannel(rid, 1)!.HiddenAt);
    }

    [Fact]
    public async Task Show_all_clears_every_hidden_channel_of_the_radio()
    {
        await using var f = new AppFixture();
        await f.ConnectAsync();
        var app = f.App;
        var rid = app.RadioId!;
        var channels = app.Channels.GetAll().Take(2).ToList();
        Assert.Equal(2, channels.Count);
        foreach (var ch in channels) app.Channels.HideFromList(ch);

        Assert.Equal(2, app.Db.ClearChannelsHidden(rid));
        Assert.All(app.Channels.GetAll(), ch => Assert.Equal(0, ch.HiddenAt));
        Assert.Equal(0, app.Db.ClearChannelsHidden(rid));
        app.Channels.ShowAllInList(rid); // nothing hidden: no change
    }

    [Fact]
    public async Task Another_channel_in_the_slot_starts_shown()
    {
        await using var f = new AppFixture();
        await f.ConnectAsync();
        var app = f.App;
        var priv = await app.Channels.CreatePrivateAsync("Family");
        app.Channels.HideFromList(priv);
        await app.Channels.RenameAsync(app.Db.GetChannel(app.RadioId!, priv.Idx)!, "Family 2"); // same key
        Assert.NotEqual(0, app.Db.GetChannel(app.RadioId!, priv.Idx)!.HiddenAt);
        await app.Channels.SetAsync(priv.Idx, "Other", ChannelSecrets.HashSecret("#other")); // another channel
        Assert.Equal(0, app.Db.GetChannel(app.RadioId!, priv.Idx)!.HiddenAt);
    }
}
