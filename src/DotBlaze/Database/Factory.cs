using System.Collections;
using System.Collections.Concurrent;

namespace DotBlaze;

/// <summary>
/// Laravel's model factories: a blueprint of fake attributes for a model, used in tests and seeders.
/// <code>
/// public class UserFactory : Factory&lt;User&gt;
/// {
///     public override User Definition() => new() { Name = Faker.Name.FullName(), Email = Faker.Internet.Email() };
///     public UserFactory Unverified() => State(u => u.EmailVerifiedAt = null);
/// }
///
/// var user = await User.Factory().Create();
/// var users = await new UserFactory().Count(3).Unverified().CreateMany();
/// </code>
/// Factories are immutable: every state method returns a changed copy. Fake data comes from
/// <see href="https://github.com/bchavez/Bogus">Bogus</see> (<see cref="Faker"/>), in the locale of <c>app.faker_locale</c>.
/// </summary>
public abstract class Factory<TModel> : ModelFactory where TModel : Model<TModel>, new()
{
    static readonly ConcurrentDictionary<string, Bogus.Faker> fakers = new();

    List<Action<TModel, int>> states = [];
    List<Func<TModel, Task>> beforeCreating = [];
    List<Action<TModel>> afterMaking = [];
    List<Func<TModel, Task>> afterCreating = [];
    int count = 1;

    /// <summary>Fake data generator (Bogus).</summary>
    protected Bogus.Faker Faker => fakers.GetOrAdd(Locale, l => new Bogus.Faker(l));

    static string Locale => (ServiceScope.TryCurrent?.GetService<IConfiguration>()?["app:faker_locale"] is { Length: > 0 } l ? l : "en").Replace('-', '_');

    /// <summary>A new model with the default attributes.</summary>
    public abstract TModel Definition();

    // ---- states ----
    // Count, Set, Sequence(object[]), For, and Has are in FactoryExtensions, so they keep the factory's own type.

    /// <summary>
    /// Change the made models. Define your own states with it, casting back to your factory:
    /// <c>public UserFactory Admin() => (UserFactory)State(u => u.IsAdmin = true);</c>
    /// </summary>
    public Factory<TModel> State(Action<TModel> state) => With(f => f.states.Add((m, _) => state(m)));

    /// <summary>Change the made models with access to their index (0, 1, ...).</summary>
    public Factory<TModel> State(Action<TModel, int> state) => With(f => f.states.Add(state));

    /// <summary>Cycle through changes: <c>.Sequence(u => u.Role = "admin", u => u.Role = "user")</c>.</summary>
    public Factory<TModel> Sequence(params Action<TModel>[] changes) => With(f => f.states.Add((m, i) => changes[i % changes.Length](m)));

    public Factory<TModel> AfterMaking(Action<TModel> callback) => With(f => f.afterMaking.Add(callback));
    public Factory<TModel> AfterCreating(Func<TModel, Task> callback) => With(f => f.afterCreating.Add(callback));
    public Factory<TModel> AfterCreating(Action<TModel> callback) => AfterCreating(m => { callback(m); return Task.CompletedTask; });

    internal override ModelFactory WithCount(int value) => With(f => f.count = value);

    internal override ModelFactory WithAttributes(object attributes)
    {
        var values = Naming.ToDictionary(attributes);
        return With(f => f.states.Add((m, _) => Assign(m, values)));
    }

    internal override ModelFactory WithSequence(object[] attributes)
    {
        var sets = attributes.Select(Naming.ToDictionary).ToArray();
        return With(f => f.states.Add((m, i) => Assign(m, sets[i % sets.Length])));
    }

    // ---- relationships ----

    /// <summary>
    /// Belongs to a parent: the parent is created first (from a factory) or used as is (a model), and set on the
    /// navigation property of type <typeparamref name="TParent"/> (or the one given).
    /// <code>Post.Factory().For(User.Factory()).Create()</code>
    /// </summary>
    public Factory<TModel> For<TParent>(Factory<TParent> parent, Expression<Func<TModel, TParent?>> navigation) where TParent : Model<TParent>, new() =>
        ForFactory(parent, (PropertyInfo)((MemberExpression)navigation.Body).Member);

    internal override ModelFactory WithParent<TParent>(Factory<TParent> parent) => ForFactory(parent, NavigationTo(typeof(TParent), null));
    internal override ModelFactory WithParent<TParent>(TParent parent) => ForModel(parent, NavigationTo(typeof(TParent), null));
    internal override ModelFactory WithChildren<TChild>(Factory<TChild> children) => HasChildren(children, null);

    Factory<TModel> ForFactory<TParent>(Factory<TParent> parent, PropertyInfo property) where TParent : Model<TParent>, new()
    {
        TParent? created = null;
        return With(f =>
        {
            f.beforeCreating.Add(async m => property.SetValue(m, created ??= await parent.Create()));
            f.afterMaking.Insert(0, m => { if (property.GetValue(m) is null) property.SetValue(m, parent.Make()); });
        });
    }

    public Factory<TModel> For<TParent>(TParent parent, Expression<Func<TModel, TParent?>> navigation) where TParent : Model<TParent>, new() =>
        ForModel(parent, (PropertyInfo)((MemberExpression)navigation.Body).Member);

    // A saved parent from another scope must be attached as it is, or EF would insert it again with the child.
    Factory<TModel> ForModel<TParent>(TParent parent, PropertyInfo property) where TParent : Model<TParent>, new() => With(f =>
    {
        f.states.Add((m, _) => property.SetValue(m, parent));
        f.beforeCreating.Add(m =>
        {
            var entry = Model<TParent>.Db.Entry(parent);
            if (entry.State == EntityState.Detached && entry.IsKeySet) entry.State = EntityState.Unchanged;
            return Task.CompletedTask;
        });
    });

    /// <summary>
    /// Has many children, created after the model on its collection navigation of <typeparamref name="TChild"/>.
    /// <code>User.Factory().Has(Post.Factory().Count(3)).Create()</code>
    /// </summary>
    public Factory<TModel> Has<TChild>(Factory<TChild> children, Expression<Func<TModel, IEnumerable<TChild>>> navigation) where TChild : Model<TChild>, new() =>
        HasChildren(children, navigation);

    Factory<TModel> HasChildren<TChild>(Factory<TChild> children, Expression<Func<TModel, IEnumerable<TChild>>>? navigation) where TChild : Model<TChild>, new()
    {
        var property = navigation is null
            ? typeof(TModel).GetProperties().FirstOrDefault(p => p.PropertyType != typeof(string) && typeof(IEnumerable<TChild>).IsAssignableFrom(p.PropertyType))
              ?? throw new InvalidOperationException($"{typeof(TModel).Name} has no collection of {typeof(TChild).Name}.")
            : (PropertyInfo)((MemberExpression)navigation.Body).Member;
        return With(f => f.afterCreating.Add(async m =>
        {
            var list = (IList)(property.GetValue(m) ?? throw new InvalidOperationException($"{typeof(TModel).Name}.{property.Name} is null."));
            foreach (var child in children.MakeMany()) list.Add(child);
            await m.Save();
            foreach (var child in list.OfType<TChild>()) await child.Save();   // child events and timestamps
        }));
    }

    // ---- building ----

    /// <summary>One model, not saved.</summary>
    public TModel Make(object? attributes = null) => Build(0, attributes);

    /// <summary><paramref name="count"/> (default: the factory's count, see <c>Count(n)</c>) models, not saved.</summary>
    public Collection<TModel> MakeMany(int? count = null, object? attributes = null) =>
        new(Enumerable.Range(0, count ?? this.count).Select(i => Build(i, attributes)).ToList());

    /// <summary>One saved model (model events fire, timestamps are set).</summary>
    public async Task<TModel> Create(object? attributes = null) => await Persist(Build(0, attributes));

    /// <summary><paramref name="count"/> (default: the factory's count, see <c>Count(n)</c>) saved models.</summary>
    public async Task<Collection<TModel>> CreateMany(int? count = null, object? attributes = null)
    {
        var models = new List<TModel>();
        for (var i = 0; i < (count ?? this.count); i++) models.Add(await Persist(Build(i, attributes)));
        return new(models);
    }

    TModel Build(int index, object? attributes)
    {
        var model = Definition();
        foreach (var state in states) state(model, index);
        if (attributes is not null) Assign(model, Naming.ToDictionary(attributes));
        foreach (var callback in afterMaking) callback(model);
        return model;
    }

    async Task<TModel> Persist(TModel model)
    {
        foreach (var callback in beforeCreating) await callback(model);
        await model.Save();
        foreach (var callback in afterCreating) await callback(model);
        return model;
    }

    static void Assign(TModel model, Dictionary<string, object?> values)
    {
        foreach (var (name, value) in values)
        {
            var property = typeof(TModel).GetProperties().FirstOrDefault(p => p.SetMethod is not null && Naming.Normalize(p.Name) == Naming.Normalize(name))
                ?? throw new ArgumentException($"{typeof(TModel).Name} has no property '{name}'.");
            property.SetValue(model, Values.To(value, property.PropertyType));
        }
    }

    static PropertyInfo NavigationTo(Type parent, LambdaExpression? navigation) =>
        navigation is not null
            ? (PropertyInfo)((MemberExpression)navigation.Body).Member
            : typeof(TModel).GetProperties().FirstOrDefault(p => p.PropertyType == parent && p.SetMethod is not null)
              ?? throw new InvalidOperationException($"{typeof(TModel).Name} has no {parent.Name} navigation property.");

    // A copy with the same runtime type (so states defined on a subclass keep working after chaining).
    Factory<TModel> With(Action<Factory<TModel>> change)
    {
        var copy = (Factory<TModel>)MemberwiseClone();
        copy.states = [.. states];
        copy.beforeCreating = [.. beforeCreating];
        copy.afterMaking = [.. afterMaking];
        copy.afterCreating = [.. afterCreating];
        change(copy);
        return copy;
    }

    /// <summary>The application's factory for <typeparamref name="TModel"/> (a <c>Factory&lt;TModel&gt;</c> subclass).</summary>
    internal static Factory<TModel> Resolve()
    {
        var type = FactoryTypes.For(typeof(TModel)) ?? throw new InvalidOperationException(
            $"No factory for {typeof(TModel).Name}. Create one with: dotblaze make:factory {typeof(TModel).Name}Factory --model={typeof(TModel).Name}");
        return (Factory<TModel>)Activator.CreateInstance(type)!;
    }
}

internal static class FactoryTypes
{
    static readonly ConcurrentDictionary<Type, Type?> cache = new();

    public static Type? For(Type model) => cache.GetOrAdd(model, m =>
    {
        var assemblies = new[] { m.Assembly, Facade.Resolve<AppAssembly>().Assembly }.Distinct();
        return assemblies.SelectMany(a => a.GetTypes())
            .FirstOrDefault(t => !t.IsAbstract && t.BaseType is { IsGenericType: true } b && b.GetGenericTypeDefinition() == typeof(Factory<>) && b.GetGenericArguments()[0] == m);
    });
}

/// <summary>The non-generic base of <see cref="Factory{TModel}"/>, so the extensions below keep the factory's own type.</summary>
public abstract class ModelFactory
{
    internal abstract ModelFactory WithCount(int value);
    internal abstract ModelFactory WithAttributes(object attributes);
    internal abstract ModelFactory WithSequence(object[] attributes);
    internal abstract ModelFactory WithParent<TParent>(Factory<TParent> parent) where TParent : Model<TParent>, new();
    internal abstract ModelFactory WithParent<TParent>(TParent parent) where TParent : Model<TParent>, new();
    internal abstract ModelFactory WithChildren<TChild>(Factory<TChild> children) where TChild : Model<TChild>, new();
}

/// <summary>Factory methods that return the same factory type, so your own states can follow them.</summary>
public static class FactoryExtensions
{
    /// <summary>How many models <c>MakeMany</c> and <c>CreateMany</c> produce.</summary>
    public static TFactory Count<TFactory>(this TFactory factory, int count) where TFactory : ModelFactory => (TFactory)factory.WithCount(count);

    /// <summary>Set attributes by property name (mass-assignment rules do not apply): <c>.Set(new { Name = "Ali" })</c>.</summary>
    public static TFactory Set<TFactory>(this TFactory factory, object attributes) where TFactory : ModelFactory => (TFactory)factory.WithAttributes(attributes);

    /// <summary>Cycle through attribute sets: <c>.Sequence(new { Admin = true }, new { Admin = false })</c>.</summary>
    public static TFactory Sequence<TFactory>(this TFactory factory, params object[] attributes) where TFactory : ModelFactory => (TFactory)factory.WithSequence(attributes);

    /// <summary>Belongs to a parent made by a factory (created once, before the first model), set on the navigation property of its type.</summary>
    public static TFactory For<TFactory, TParent>(this TFactory factory, Factory<TParent> parent) where TFactory : ModelFactory where TParent : Model<TParent>, new() =>
        (TFactory)factory.WithParent(parent);

    /// <summary>Belongs to an existing parent model.</summary>
    public static TFactory For<TFactory, TParent>(this TFactory factory, TParent parent) where TFactory : ModelFactory where TParent : Model<TParent>, new() =>
        (TFactory)factory.WithParent(parent);

    /// <summary>Has many children, created after each model on its collection navigation of the children's type.</summary>
    public static TFactory Has<TFactory, TChild>(this TFactory factory, Factory<TChild> children) where TFactory : ModelFactory where TChild : Model<TChild>, new() =>
        (TFactory)factory.WithChildren(children);
}
