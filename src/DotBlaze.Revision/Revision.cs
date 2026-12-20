namespace DotBlaze.Revision;

using DotBlaze.Settings;

public sealed class History<T>(string scope, string key, Func<Task<bool>> allowed) where T : class
{
    Setting<T?> Entry(string suffix) => new($"revision.{key}.{suffix}", null, scope: scope);
    public async Task<SettingValue<T?>> Current()
    {
        if (!await allowed()) throw new AuthorizationException();
        return await Entry("latest").Read();
    }
    public async Task<T> Read(long number)
    {
        if (!await allowed()) throw new AuthorizationException();
        if (number < 1) throw new ArgumentOutOfRangeException(nameof(number));
        return (await Entry(number.ToString(System.Globalization.CultureInfo.InvariantCulture)).Read()).Value ??
            throw new KeyNotFoundException();
    }
    public Task Save(T value, long expected) => DB.Transaction(async () =>
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!await allowed()) throw new AuthorizationException();
        await Entry("latest").Set(value, expected);
        await Entry(checked(expected + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)).Set(value, 0);
    });
    public async Task Restore(long number, long expected) => await Save(await Read(number), expected);
}
