namespace DotBlaze.Tests;

public sealed class LiveNamesTest
{
    public static class PackageA
    {
        [LiveName("package-a::list-records")]
        public sealed class ListRecords : LiveComponent;
    }
    public static class PackageB
    {
        [LiveName("package-b::list-records")]
        public sealed class ListRecords : LiveComponent;
    }
    public class GenericPanelProbe<T> : LiveComponent;

    [Fact]
    public void Explicit_names_avoid_package_collisions_and_open_generics_are_not_registered()
    {
        var registry = new LiveRegistry(new AppAssembly(typeof(LiveNamesTest).Assembly));
        Assert.Equal(typeof(PackageA.ListRecords), registry.TypeOf("package-a::list-records"));
        Assert.Equal(typeof(PackageB.ListRecords), registry.TypeOf("package-b::list-records"));
        Assert.Equal("package-a::list-records", new PackageA.ListRecords().Name);
        Assert.Equal("live-property-probe", new LivePropertyProbe().Name);
        Assert.Null(registry.TypeOf(LiveRegistry.NameOf(typeof(GenericPanelProbe<>))));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../unsafe")]
    [InlineData("panel::")]
    [InlineData("panel::nested::component")]
    public void Invalid_names_are_rejected(string name) => Assert.Throws<ArgumentException>(() => new LiveNameAttribute(name));
}
