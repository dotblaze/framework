namespace DotBlaze.Money;

public sealed record Amount
{
    public decimal Value { get; }
    public string Currency { get; }
    public int Precision { get; }

    public Amount(decimal value, string currency, int precision = 2)
    {
        if (currency is not { Length: 3 } || currency.Any(c => !char.IsAsciiLetterUpper(c)) || precision is < 0 or > 6)
            throw new ArgumentException("Invalid currency or precision.");
        Currency = currency;
        Precision = precision;
        Value = decimal.Round(value, precision, MidpointRounding.AwayFromZero);
    }

    public Amount Scale(decimal factor) => new(Value * factor, Currency, Precision);
    public Amount Exchange(string target, decimal rate, int precision = 2) => rate > 0
        ? new(Value * rate, target, precision) : throw new ArgumentOutOfRangeException(nameof(rate));
    public static Amount operator +(Amount a, Amount b) =>
        a.Currency == b.Currency && a.Precision == b.Precision
            ? new(a.Value + b.Value, a.Currency, a.Precision) : throw new ArgumentException("Currency mismatch.");
}
