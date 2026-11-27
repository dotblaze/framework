namespace DotBlaze;

/// <summary>Bind captured scope values to the query's DbContext, so EF does not freeze them in its model cache.</summary>
internal sealed class ModelScope
{
    public static string Name(Type model, string name) => model.FullName + ":" + name;
    readonly List<Func<object?>> values = [];
    readonly ParameterExpression context = Expression.Parameter(typeof(DotBlazeDbContext), "context");
    readonly LambdaExpression predicate;

    public ModelScope(LambdaExpression predicate)
    {
        this.predicate = Expression.Lambda(new Parameters(this).Visit(predicate.Body)!, predicate.Parameters);
    }

    public object? Value(int index) => values[index]();
    public LambdaExpression Bind(DotBlazeDbContext db) =>
        Expression.Lambda(new Context(context, db).Visit(predicate.Body)!, predicate.Parameters);

    sealed class Context(ParameterExpression parameter, DotBlazeDbContext db) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == parameter ? Expression.Constant(db) : base.VisitParameter(node);
    }

    sealed class Parameters(ModelScope scope) : ExpressionVisitor
    {
        public override Expression? Visit(Expression? node)
        {
            if (node is null || node.Type == typeof(void) || node.NodeType is ExpressionType.Constant or ExpressionType.Lambda) return base.Visit(node);
            var dependencies = new Dependencies();
            dependencies.Visit(node);
            if (dependencies.Server) return base.Visit(node);
            var index = scope.values.Count;
            scope.values.Add(Expression.Lambda<Func<object?>>(Expression.Convert(node, typeof(object))).Compile());
            return Expression.Call(scope.context, typeof(DotBlazeDbContext).GetMethod(nameof(DotBlazeDbContext.ScopeValue), BindingFlags.Instance | BindingFlags.NonPublic)!
                .MakeGenericMethod(node.Type), Expression.Constant(scope), Expression.Constant(index));
        }
    }

    sealed class Dependencies : ExpressionVisitor
    {
        public bool Server;
        protected override Expression VisitParameter(ParameterExpression node) { Server = true; return node; }
        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (node.Method.DeclaringType == typeof(Queryable) || node.Method.DeclaringType?.Namespace?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true)
                Server = true;
            return base.VisitMethodCall(node);
        }
        protected override Expression VisitMember(MemberExpression node)
        {
            if (node.Member.DeclaringType?.Namespace?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true) Server = true;
            return base.VisitMember(node);
        }
    }
}
