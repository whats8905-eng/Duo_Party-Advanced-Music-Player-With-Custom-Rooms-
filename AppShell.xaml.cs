
using Microsoft.Maui.Controls;

namespace DuoParty;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();

        Routing.RegisterRoute(
            nameof(CommandRoomPage),
            typeof(CommandRoomPage));
    }
}
