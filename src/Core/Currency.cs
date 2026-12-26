using System.Net.Http;
using System.Text.Json;

namespace QuotaBarWin.Core;

/// <summary>Prices and sums stay in US dollars; only the figure on screen is converted, at a daily reference rate.</summary>
public static class Currency
{
    public static readonly string[] Codes = ["USD", "TWD", "CNY", "HKD", "JPY", "KRW", "SGD", "EUR", "GBP", "CAD", "AUD"];
    public static string Current { get; set; } = "USD";
    /// <summary>Units of each currency to one dollar.</summary>
    public static IReadOnlyDictionary<string, double> Rates { get; set; } = new Dictionary<string, double>();

    public static string Name(string code) => code switch
    {
        "USD" => L.T("美元", "美元", "US dollar"), "TWD" => L.T("新台幣", "新台币", "New Taiwan dollar"), "CNY" => L.T("人民幣", "人民币", "Chinese yuan"),
        "HKD" => L.T("港幣", "港币", "Hong Kong dollar"), "JPY" => L.T("日圓", "日元", "Japanese yen"), "KRW" => L.T("韓元", "韩元", "Korean won"),
        "SGD" => L.T("新加坡幣", "新加坡元", "Singapore dollar"), "EUR" => L.T("歐元", "欧元", "Euro"), "GBP" => L.T("英鎊", "英镑", "Pound sterling"),
        "CAD" => L.T("加幣", "加元", "Canadian dollar"), "AUD" => L.T("澳幣", "澳元", "Australian dollar"), _ => code,
    };

    static string Symbol(string code) => code switch
    {
        "USD" => "$", "TWD" => "NT$", "CNY" => "¥", "HKD" => "HK$", "JPY" => "JP¥", "KRW" => "₩", "SGD" => "S$", "EUR" => "€", "GBP" => "£", "CAD" => "CA$", "AUD" => "A$", _ => code + " ",
    };

    public static string Format(double v, string code) => (v < 0 ? "-" : "") + Symbol(code) + Math.Abs(v).ToString(code is "JPY" or "KRW" or "TWD" ? "#,0" : "#,0.00", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Null when a rate is missing, rather than a wrong figure.</summary>
    public static double? Convert(double v, string from, string to)
    {
        double? Rate(string c) => c == "USD" ? 1 : Rates.TryGetValue(c, out var r) && r > 0 ? r : null;
        return from == to ? v : v / Rate(from) * Rate(to);
    }

    /// <summary>A dollar amount in the chosen currency, or in dollars while its rate is unknown.</summary>
    public static string Usd(double usd) => Convert(usd, "USD", Current) is { } v ? Format(v, Current) : Format(usd, "USD");

    public static Dictionary<string, double> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Get("rates") is { ValueKind: JsonValueKind.Object } r
            ? r.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Number && p.Value.GetDouble() > 0).ToDictionary(p => p.Name, p => p.Value.GetDouble()) : [];
    }

    static DateTime _tried;

    /// <summary>Asks for the public rate table at most once a day. Nothing about the user is sent.</summary>
    public static async Task Load(string cache)
    {
        var stale = !File.Exists(cache) || DateTime.UtcNow - File.GetLastWriteTimeUtc(cache) > TimeSpan.FromDays(1);
        if (!stale && Rates.Count > 0) return;
        try
        {
            if (stale && DateTime.UtcNow - _tried > TimeSpan.FromMinutes(30))
            {
                _tried = DateTime.UtcNow;
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                var text = await http.GetStringAsync("https://open.er-api.com/v6/latest/USD");
                if (Parse(text) is { Count: > 0 } fresh)
                {
                    Rates = fresh;
                    Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
                    File.WriteAllText(cache, text);
                    return;
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException or UnauthorizedAccessException) { }
        if (Rates.Count > 0) return;
        try { Rates = Parse(File.ReadAllText(cache)); } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
    }
}
