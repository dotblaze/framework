namespace DotBlaze.Tests;

public class AuthorFactory : Factory<Author>
{
    public override Author Definition() => new() { Name = Faker.Name.FullName(), Password = "secret" };

    public AuthorFactory Inactive() => (AuthorFactory)State(a => a.IsActive = false);
}

public class BookFactory : Factory<Book>
{
    public override Book Definition() => new() { Title = Faker.Lorem.Sentence(3), Price = Faker.Random.Decimal(1, 100) };
}

[Collection("database")]
public class FactoryTest
{
    [Fact]
    public async Task Makes_and_creates_models_with_states_and_sequences()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var made = Author.Factory().Make();
            Assert.Equal(0, made.Id);                                    // not saved
            Assert.False(string.IsNullOrWhiteSpace(made.Name));

            var author = await Author.Factory().Create(new { Name = "Ali" });
            Assert.True(author.Id > 0);
            Assert.Equal("Ali", author.Name);
            Assert.True(Hash.IsHashed(author.Password));                 // saved like any model: casts and timestamps
            Assert.NotNull(author.CreatedAt);

            var inactive = await Author.Factory<AuthorFactory>().Count(3).Inactive().CreateMany();
            Assert.Equal(3, inactive.Count);
            Assert.All(inactive, a => Assert.False(a.IsActive));
            Assert.Equal(3, await Author.Where(a => !a.IsActive).Count());

            var sequenced = new AuthorFactory().Count(4).Sequence(new { Name = "A" }, new { Name = "B" }).MakeMany();
            Assert.Equal(["A", "B", "A", "B"], sequenced.Select(a => a.Name));
            var indexed = Author.Factory().State((a, i) => a.Name = $"#{i}").MakeMany(2);
            Assert.Equal(["#0", "#1"], indexed.Select(a => a.Name));

            var callbacks = new List<string>();
            await Author.Factory().AfterMaking(a => callbacks.Add("made")).AfterCreating(a => callbacks.Add("created:" + (a.Id > 0))).Create();
            Assert.Equal(["made", "created:True"], callbacks);

            Assert.Throws<ArgumentException>(() => Author.Factory().Set(new { Nope = 1 }).Make());
        });
    }

    [Fact]
    public async Task Creates_parents_and_children()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var books = await Book.Factory().For(Author.Factory().Set(new { Name = "Parent" })).CreateMany(2);
            Assert.Single(books.Select(b => b.AuthorId).Distinct());
            Assert.Equal("Parent", (await Author.FindOrFail(books.First()!.AuthorId)).Name);

            var existing = await Author.Factory().Create();
            var mine = await Book.Factory().For(existing).Create();
            Assert.Equal(existing.Id, mine.AuthorId);

            var withBooks = await Author.Factory().Has(Book.Factory().Count(3)).Create();
            Assert.Equal(3, await Book.Where(b => b.AuthorId == withBooks.Id).Count());

            // No factory for a model: a helpful error.
            var error = Assert.Throws<InvalidOperationException>(() => Tag.Factory());
            Assert.Contains("make:factory TagFactory --model=Tag", error.Message);
        });
    }
}
