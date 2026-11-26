namespace DotBlazeApp.Routes;

/// <summary>
/// Who may listen on private and presence broadcast channels, registered by app/Providers/RouteServiceProvider.
/// Public channels need no entry. See the broadcasting documentation.
/// </summary>
public static class Channels
{
    public static void Map()
    {
        // Broadcast.Channel("orders.{order}", (User user, Order order) => user.Id == order.UserId);
        // Broadcast.Channel("chat.{roomId}", (User user, long roomId) => new { id = user.Id, name = user.Name });
    }
}
