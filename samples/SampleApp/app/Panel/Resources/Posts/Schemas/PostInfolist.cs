using DotBlaze.Infolists.Components;

namespace SampleApp.Panel.Resources.Posts.Schemas;
using Schema = DotBlaze.Schemas.Schema;
using Component = DotBlaze.Schemas.Component;
using DotBlaze.Schemas;

public static class PostInfolist
{
    public static Schema Configure(Schema schema) => schema.Components(
        TextEntry.Make("Title").Weight("semibold"), TextEntry.Make("Body").ColumnSpanFull(), TextEntry.Make("CreatedAt").Label("Created").DateTime()
    );
}
