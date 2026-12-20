using DotBlaze.Tables;
using SampleApp.Models;
using SampleApp.Panel.Resources.Posts.Schemas;
using SampleApp.Panel.Resources.Posts.Tables;
using SampleApp.Panel.Resources.Posts.RelationManagers;

namespace SampleApp.Workspace;
using Schema = DotBlaze.Schemas.Schema;

public sealed class WorkspacePostResource : DotBlaze.Panel.Resources.Resource<Post>
{
    protected override System.Linq.Expressions.Expression<Func<Post, bool>> GlobalSearch(string term) =>
        p => p.Title.Contains(term);
    protected override string GlobalSearchTitle(Post record) => record.Title;
    public override Schema Form(Schema schema) => PostForm.Configure(schema);
    public override Table<Post> Table(Table<Post> table) => PostsTable.Configure(table);
    public override IReadOnlyList<Type> GetRelations() => [typeof(TagsRelationManager)];
    // The panel applies the tenant's UserId to queries and newly created posts automatically.
}
