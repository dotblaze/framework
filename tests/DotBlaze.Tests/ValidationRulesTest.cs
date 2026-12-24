using FluentValidation;
using Microsoft.AspNetCore.Http;

namespace DotBlaze.Tests;

[Collection("database")]
public class ValidationRulesTest
{
    sealed record Input(IFormFile? File = null, string? Password = null, string? Title = null, long BookId = 0);

    static IFormFile File(string name, byte[] contents) => new FormFile(new MemoryStream(contents), 0, contents.Length, "file", name);
    static async Task<bool> Valid(Input input, Action<RuleSet<Input>> rules) => (await Validator.Validate(input, rules)).IsValid;

    [Theory]
    [InlineData("jpg", "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDACgcHiMeGSgjISMtKygwPGRBPDc3PHtYXUlkkYCZlo+AjIqgtObDoKrarYqMyP/L2u71////m8H////6/+b9//j/2wBDASstLTw1PHZBQXb4pYyl+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj/wAARCAAeACgDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwCnRRRWJ6QUUUUAFFFFABRRRQAUUUUAFFFFAH//2Q==")]
    [InlineData("jpg-progressive", "/9j/4AAQSkZJRgABAQAAAQABAAD//gA0eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHh4eHj/2wBDACgcHiMeGSgjISMtKygwPGRBPDc3PHtYXUlkkYCZlo+AjIqgtObDoKrarYqMyP/L2u71////m8H////6/+b9//j/2wBDASstLTw1PHZBQXb4pYyl+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj4+Pj/wgARCAAeACgDASIAAhEBAxEB/8QAFQABAQAAAAAAAAAAAAAAAAAAAAP/xAAWAQEBAQAAAAAAAAAAAAAAAAAAAgT/2gAMAwEAAhADEAAAAYiNIAAAAH//xAAUEAEAAAAAAAAAAAAAAAAAAABA/9oACAEBAAEFAif/xAAUEQEAAAAAAAAAAAAAAAAAAAAg/9oACAEDAQE/AV//xAAUEQEAAAAAAAAAAAAAAAAAAAAg/9oACAECAQE/AV//xAAUEAEAAAAAAAAAAAAAAAAAAABA/9oACAEBAAY/Aif/xAAUEAEAAAAAAAAAAAAAAAAAAABA/9oACAEBAAE/ISf/2gAMAwEAAgADAAAAEAAAAAAP/8QAFBEBAAAAAAAAAAAAAAAAAAAAIP/aAAgBAwEBPxBf/8QAFBEBAAAAAAAAAAAAAAAAAAAAIP/aAAgBAgEBPxBf/8QAFBABAAAAAAAAAAAAAAAAAAAAQP/aAAgBAQABPxAn/9k=")]
    [InlineData("png", "iVBORw0KGgoAAAANSUhEUgAAACgAAAAeCAIAAADRv8uKAAAALElEQVR4nO3NMQEAAAQAMJz6hxJLBZ9nK7Cc7vhQL6tYLBaLxWKxWCwWi08W5uMBGPa2QY4AAAAASUVORK5CYII=")]
    [InlineData("gif", "R0lGODdhKAAeAIEAAMgKCgAAAAAAAAAAACwAAAAAKAAeAEAIOgABCBxIsKDBgwgTKlzIsKHDhxAjSpxIsaLFixgzatzIsaPHjyBDihxJsqTJkyhTqlzJsqXLlzAxBgQAOw==")]
    [InlineData("bmp-1", "Qk0uAQAAAAAAAD4AAAAoAAAAKAAAAB4AAAABAAEAAAAAAPAAAADEDgAAxA4AAAIAAAACAAAAAAAAAP///wAAABFUKgAAAFKqogFAAAAABAAIqgoAAAAopVEAoAAAAEEIBFUKAAAAFFFRACAAAABBAgRVSgAAABRUUoAQAAAAQQCIKqIAAAAqVRFABAAAAECAQgqoAAAAChUUUAIAAABQoEEFVAAAAAUKiigBAAAASCAggqoAAAARSoooAAAAAEIQIIKqAAAAKEKKKAAAAABClFFFUgAAAAgggggIAAAAVUUUUVUAAAAACCCCAAAAAFVRRRRVAAAAAAQQQQAAAABVKKKKKgAAAACCCCCAAAAAVVVVVVUAAAAAAAAAAAAAAFVVVVVVAAAAAAAAAAAAAAA=")]
    [InlineData("webp-lossy", "UklGRkYAAABXRUJQVlA4IDoAAAAwAwCdASooAB4AP3G202G0ryqmJWgCkC4JZwDOOA8KeFAAAP7kAXsFKQ3/yS9SflYMYsA8KLZAAAAA")]
    [InlineData("webp-lossless", "UklGRh4AAABXRUJQVlA4TBEAAAAvJ0AHAAdQhSJXof+BiOh/AAA=")]
    [InlineData("webp-extended", "UklGRmoAAABXRUJQVlA4WAoAAAAQAAAAJwAAHQAAQUxQSAoAAAABB1CtiAhERP8DVlA4IDoAAAAwAwCdASooAB4AP3G202G0ryqmJWgCkC4JZwDOOA8KeFAAAP7kAXsFKQ3/yS9SflYMYsA8KLZAAAAA")]
    public async Task Images_are_recognized_and_measured(string kind, string base64)
    {
        var bytes = Convert.FromBase64String(base64);
        var extension = kind.Split('-')[0];
        var image = new Input(File("photo." + extension.ToUpperInvariant(), bytes));
        Assert.True(await Valid(image, r => r.Field(x => x.File).Image().Mimes(extension)));
        Assert.True(await Valid(image, r => r.Field(x => x.File).Dimensions(width: 40, height: 30, minWidth: 40, maxHeight: 30, ratio: 4 / 3.0)));
        foreach (var wrong in new Action<RuleSet<Input>>[]
        {
            r => r.Field(x => x.File).Dimensions(minWidth: 41), r => r.Field(x => x.File).Dimensions(minHeight: 31), r => r.Field(x => x.File).Dimensions(maxWidth: 39),
            r => r.Field(x => x.File).Dimensions(maxHeight: 29), r => r.Field(x => x.File).Dimensions(height: 40), r => r.Field(x => x.File).Dimensions(ratio: 1),
        }) Assert.False(await Valid(image, wrong));

        // A renamed or damaged file is refused, never an exception.
        Assert.False(await Valid(new(File("photo.pdf", bytes)), r => r.Field(x => x.File).Mimes("pdf", extension)));
        Assert.False(await Valid(new(File("photo.html", bytes)), r => r.Field(x => x.File).Image()));
        for (var length = 0; length < Math.Min(bytes.Length, 160); length++)
            await Valid(new(File("photo." + extension, bytes[..length])), r => r.Field(x => x.File).Dimensions(minWidth: 1));
    }

    [Fact]
    public async Task Size_type_and_extension()
    {
        var pdf = new Input(File("a.pdf", [.. "%PDF-1.7"u8, .. new byte[2040]]));   // exactly 2 KB
        Assert.True(await Valid(pdf, r => r.Field(x => x.File).NotNull().Mimes("pdf", "jpeg").MinKilobytes(2).MaxKilobytes(2)));
        Assert.False(await Valid(pdf, r => r.Field(x => x.File).MaxKilobytes(1)));
        Assert.False(await Valid(pdf, r => r.Field(x => x.File).MinKilobytes(3)));
        Assert.False(await Valid(pdf, r => r.Field(x => x.File).Image()));
        Assert.False(await Valid(pdf, r => r.Field(x => x.File).Dimensions(minWidth: 1)));
        Assert.True(await Valid(new(File("photo.jpeg", [0xFF, 0xD8, 0xFF, 0xE0])), r => r.Field(x => x.File).Mimes("jpg")));

        Assert.False(await Valid(new(File("fake.png", "<script>"u8.ToArray())), r => r.Field(x => x.File).Image()));
        Assert.True(await Valid(new(File("data.CSV", "a,b"u8.ToArray())), r => r.Field(x => x.File).Extensions("csv", ".txt")));
        Assert.False(await Valid(new(File("data.exe", "a,b"u8.ToArray())), r => r.Field(x => x.File).Extensions("csv")));
        Assert.Contains("Extensions", Assert.Throws<ArgumentException>(() => Validator.Make<Input>(r => r.Field(x => x.File).Mimes("csv"))).Message);

        // Without a file, only NotNull fails.
        Assert.True(await Valid(new(), r => r.Field(x => x.File).Image().MaxKilobytes(1).Dimensions(width: 1).Extensions("png")));
        Assert.False(await Valid(new(), r => r.Field(x => x.File).NotNull().Image()));

        var message = (await Validator.Validate(pdf, r => r.Field(x => x.File).MaxKilobytes(1))).Errors.Single().ErrorMessage;
        Assert.Equal("'File' must not be greater than 1 kilobytes.", message);
    }

    [Fact]
    public async Task Password_rules()
    {
        static void Strong(RuleSet<Input> r) => r.Field(x => x.Password).MinimumLength(8).Letters().MixedCase().Numbers().Symbols();
        Assert.True(await Valid(new(Password: "Secret-123"), Strong));
        foreach (var weak in new[] { "Sec-123", "secret-123", "SECRET-123", "Secret-abc", "Secret1234", "12345678-9" })
            Assert.False(await Valid(new(Password: weak), Strong), weak);

        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            // SHA-1 of "password" is 5BAA61E4C9B93F3F0682250B6CF8331B7EE68FD8.
            Http.Fake(new()
            {
                ["api.pwnedpasswords.com/range/5BAA6"] = Http.Response("0018A45C4D1DEF81644B54AB7F969B88D65:3\r\n1E4C9B93F3F0682250B6CF8331B7EE68FD8:42\r\n"),
                ["api.pwnedpasswords.com/*"] = Http.Response("1E4C9B93F3F0682250B6CF8331B7EE68FD8:42", 500),
            });
            Assert.False(await Valid(new(Password: "password"), r => r.Field(x => x.Password).Uncompromised()));
            Assert.False(await Valid(new(Password: "password"), r => r.Field(x => x.Password).Uncompromised(41)));
            Assert.True(await Valid(new(Password: "password"), r => r.Field(x => x.Password).Uncompromised(42)));
            Assert.True(await Valid(new(Password: "something else"), r => r.Field(x => x.Password).Uncompromised()));   // the service fails
            Assert.True(await Valid(new(), r => r.Field(x => x.Password).Uncompromised().MixedCase()));
            // Only the start of the hash leaves the application.
            Http.AssertNotSent(r => r.Url.Contains("password") && !r.Url.StartsWith("https://api.pwnedpasswords.com/range/") || r.Url.Contains("1E4C9") || r.Body.Length > 0);
        });
    }

    [Fact]
    public async Task Unique_and_Exists()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var author = await Author.Create(new { Name = "A", Password = "x" });
            var other = await Author.Create(new { Name = "B", Password = "x" });
            var book = new Book { AuthorId = author.Id, Title = "Taken" };
            await book.Save();
            var trashed = new Book { AuthorId = author.Id, Title = "Trashed" };
            await trashed.Save();
            await trashed.Delete();

            Assert.False(await Valid(new(Title: "Taken"), r => r.Field(x => x.Title).Unique((Book b) => b.Title)));
            Assert.False(await Valid(new(Title: "Trashed"), r => r.Field(x => x.Title).Unique((Book b) => b.Title)));
            Assert.True(await Valid(new(Title: "Free"), r => r.Field(x => x.Title).Unique((Book b) => b.Title)));
            Assert.True(await Valid(new(), r => r.Field(x => x.Title).Unique((Book b) => b.Title)));
            Assert.True(await Valid(new(Title: "Taken"), r => r.Field(x => x.Title).Unique((Book b) => b.Title, ignore: book.Id)));
            Assert.True(await Valid(new(Title: "Taken"), r => r.Field(x => x.Title).Unique((Book b) => b.Title, ignore: (int)book.Id)));
            Assert.False(await Valid(new(Title: "Taken"), r => r.Field(x => x.Title).Unique((Book b) => b.Title, ignore: trashed.Id)));
            Assert.True(await Valid(new(Title: "Taken"), r => r.Field(x => x.Title).Unique((Book b) => b.Title, where: q => q.Where(b => b.AuthorId == other.Id))));

            Assert.True(await Valid(new(BookId: book.Id), r => r.Field(x => x.BookId).Exists((Book b) => b.Id)));
            Assert.False(await Valid(new(BookId: trashed.Id), r => r.Field(x => x.BookId).Exists((Book b) => b.Id)));
            Assert.False(await Valid(new(BookId: 999), r => r.Field(x => x.BookId).Exists((Book b) => b.Id)));
            Assert.False(await Valid(new(BookId: book.Id), r => r.Field(x => x.BookId).Exists((Book b) => b.Id, q => q.Where(b => b.AuthorId == other.Id))));
            Assert.True(await Valid(new(), r => r.Field(x => x.Title).Exists((Book b) => b.Title)));
        });
    }
}
