using DotBlaze.Infolists.Components;

namespace SampleApp.Panel.Resources.Posts.Schemas;
using Schema = DotBlaze.Schemas.Schema;

public static class PostInfolist
{
    public static Schema Configure(Schema schema) => schema.Components(
        TextEntry.Make("Title"), TextEntry.Make("Body"), TextEntry.Make("CreatedAt").Label("Created")
    );
}
