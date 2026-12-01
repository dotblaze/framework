using DotBlaze.Testing;
using ExamplePackage.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ExamplePackage.Tests;

public class PackageTest
{
    [Fact]
    public async Task Discovers_provider_without_manual_registration()
    {
        await using var app = new TestApp<Program>();
        Assert.Equal("Hello, Ada.", app.Services.GetRequiredService<Greeting>().Hello("Ada"));
    }
}
