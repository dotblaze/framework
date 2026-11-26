using SampleApp.Models;

namespace SampleApp.Routes;

/// <summary>
/// Who may listen on private and presence broadcast channels, registered by app/Providers/RouteServiceProvider.
/// Public channels ("posts") need no entry.
/// </summary>
public static class Channels
{
    public static void Map()
    {
        // Private: only the user themself.
        Broadcast.Channel("users.{id}", (User user, long id) => user.Id == id);

        // Presence: every logged-in user, shown to the others by name.
        Broadcast.Channel("online", (User user) => new { id = user.Id, name = user.Name });
    }
}
