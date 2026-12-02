using DotBlaze.Forms.Components;

namespace SampleApp.Panel.Resources.Posts.Schemas;
using Schema = DotBlaze.Schemas.Schema;

public static class PostForm
{
    public static Schema Configure(Schema schema) => schema.Components(
        TextInput.Make("Title").Required().MaxLength(255),
        Textarea.Make("Body").Required().MaxLength(20000).Rows(8),
        FileUpload.Make("CoverPath").Label("Cover").Image().Disk("public").Directory("covers").MaxSize(2048),
        Repeater.Make("Links").Schema(TextInput.Make("Label").Required().MaxLength(100), TextInput.Make("Url").Required().MaxLength(500))
            .MaxItems(10).Cloneable()
    );
}
