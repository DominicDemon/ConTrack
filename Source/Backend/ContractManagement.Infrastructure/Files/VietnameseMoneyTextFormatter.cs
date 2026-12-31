namespace ContractManagement.Domains.Services.Contract;

internal static class VietnameseMoneyTextFormatter
{
    private static readonly string[] Digits =
        ["không", "một", "hai", "ba", "bốn", "năm", "sáu", "bảy", "tám", "chín"];

    public static string Format(decimal amount, string currencyCode)
    {
        var isUsd = string.Equals(currencyCode, "USD", StringComparison.OrdinalIgnoreCase);
        var rounded = decimal.Round(amount, isUsd ? 2 : 0, MidpointRounding.AwayFromZero);
        if (rounded < 0 || rounded > long.MaxValue)
        {
            return $"{rounded:N0} {currencyCode}".Replace(',', '.');
        }

        var whole = decimal.Truncate(rounded);
        var value = decimal.ToInt64(whole);
        var number = value == 0 ? "Không" : Capitalize(ReadNumber(value));
        var unit = string.Equals(currencyCode, "VND", StringComparison.OrdinalIgnoreCase)
            ? "đồng chẵn"
            : currencyCode;
        var cents = (int)((rounded - whole) * 100);
        return isUsd && cents > 0 ? $"{number} {unit} và {ReadNumber(cents)} xu" : $"{number} {unit}";
    }

    private static string ReadNumber(long value)
    {
        var scales = new[] { "", "nghìn", "triệu", "tỷ", "nghìn tỷ", "triệu tỷ" };
        var groups = new List<int>();
        while (value > 0)
        {
            groups.Add((int)(value % 1000));
            value /= 1000;
        }

        var parts = new List<string>();
        for (var index = groups.Count - 1; index >= 0; index--)
        {
            if (groups[index] == 0)
            {
                continue;
            }

            var forceHundreds = index < groups.Count - 1 && groups[index] < 100;
            parts.Add(ReadGroup(groups[index], forceHundreds));
            if (!string.IsNullOrEmpty(scales[index]))
            {
                parts.Add(scales[index]);
            }
        }

        return string.Join(' ', parts);
    }

    private static string ReadGroup(int value, bool forceHundreds)
    {
        var hundreds = value / 100;
        var tens = value % 100 / 10;
        var ones = value % 10;
        var parts = new List<string>();

        if (hundreds > 0 || forceHundreds)
        {
            parts.Add(Digits[hundreds]);
            parts.Add("trăm");
        }

        if (tens > 1)
        {
            parts.Add(Digits[tens]);
            parts.Add("mươi");
        }
        else if (tens == 1)
        {
            parts.Add("mười");
        }
        else if (ones > 0 && (hundreds > 0 || forceHundreds))
        {
            parts.Add("lẻ");
        }

        if (ones > 0)
        {
            parts.Add(ones switch
            {
                1 when tens > 1 => "mốt",
                4 when tens > 1 => "tư",
                5 when tens > 0 => "lăm",
                _ => Digits[ones]
            });
        }

        return string.Join(' ', parts);
    }

    private static string Capitalize(string value) =>
        string.IsNullOrEmpty(value)
            ? value
            : char.ToUpperInvariant(value[0]) + value[1..];
}
