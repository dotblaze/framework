using Microsoft.AspNetCore.Razor.TagHelpers;

namespace DotBlaze.SEO;

[HtmlTargetElement("dbz-seo", Attributes = "metadata,canonical")]
public sealed class SeoTagHelper : TagHelper
{
    public Metadata Metadata { get; set; } = null!;
    public Uri Canonical { get; set; } = null!;
    public PageKind Kind { get; set; }
    public string? PageTitle { get; set; }
    public string? Description { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = null;
        output.Content.SetHtmlContent(Metadata.Head(Canonical, PageTitle, Description, Kind));
    }
}
