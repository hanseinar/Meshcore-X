using MC1.Core.Models;
using MC1.Core.Services;

namespace MC1.Windows.ViewModels;

/// <summary>Hiding a channel from the chat list, shared by the list's context menu and the chat's menu.</summary>
public static class ChannelListVisibility
{
    /// <summary>Hides the channel (it stays active and notifies) and offers to undo in a toast.</summary>
    public static void Hide(MainWindowViewModel main, ChannelRecord ch)
    {
        var previous = ch.HiddenAt;
        AppHost.Core.Channels.HideFromList(ch);
        main.ShowToast(
            L.F("{0} hidden", ch.DisplayName),
            L.T("It shows again when a message arrives. Click to undo."),
            () =>
            {
                if (previous == 0) AppHost.Core.Channels.ShowInList(ch);
                else AppHost.Core.Channels.HideFromList(ch, previous);
            });
    }
}
