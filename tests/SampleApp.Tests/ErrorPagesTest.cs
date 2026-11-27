using DotBlaze.Testing;

namespace SampleApp.Tests;

[Collection("app")]
public class ErrorPagesTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Unknown_pages_render_the_errors_404_view_inside_the_layout()
    {
        (await app.Client().Get("/no-such-page"))
            .AssertNotFound()
            .AssertSeeText("Page not found")
            .AssertSee("<nav", escape: false);   // the layout
    }

    [Fact]
    public async Task Missing_models_answer_404_json_for_api_requests()
    {
        (await app.Client().GetJson("/api/posts/987654"))
            .AssertNotFound()
            .AssertJson(new { message = "Not Found" });
    }
}
