namespace DotBlaze.Barcode;

using QRCoder;
public static class Codes
{
    // Black modules are 1. Include the left and right quiet zones when rendering.
    public static string Ean13Modules(string digits)
    {
        if (digits is not { Length: 13 } || digits.Any(c => !char.IsAsciiDigit(c)) ||
            digits.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10 != 0)
            throw new ArgumentException("Expected 13 digits including a valid check digit.");
        string[] odd = ["0001101","0011001","0010011","0111101","0100011","0110001","0101111","0111011","0110111","0001011"];
        string[] parity = ["LLLLLL","LLGLGG","LLGGLG","LLGGGL","LGLLGG","LGGLLG","LGGGLL","LGLGLG","LGLGGL","LGGLGL"];
        static string Invert(string bits) => new(bits.Select(c => c == '0' ? '1' : '0').ToArray());
        var pattern = parity[digits[0] - '0'];
        var code = "101";
        for (var i = 1; i <= 6; i++)
        {
            var bits = odd[digits[i] - '0'];
            code += pattern[i - 1] == 'L' ? bits : new string(Invert(bits).Reverse().ToArray());
        }
        code += "01010";
        foreach (var c in digits[7..]) code += Invert(odd[c - '0']);
        return code + "101";
    }

    public static byte[] QrPng(string text, int pixels = 6)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (pixels is < 1 or > 20) throw new ArgumentOutOfRangeException(nameof(pixels));
        using var data = QRCodeGenerator.GenerateQrCode(text, QRCodeGenerator.ECCLevel.M);
        using var code = new PngByteQRCode(data);
        return code.GetGraphic(pixels);
    }
}
