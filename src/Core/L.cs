using System.Globalization;

namespace QuotaBarWin.Core;

public enum Lang { Hant, Hans, En }

/// <summary>Interface text. Every string is written once, in the three languages, where it is used.</summary>
public static class L
{
    public static Lang Current { get; set; } = Lang.Hant;
    public static string T(string hant, string hans, string en) => Current switch { Lang.Hans => hans, Lang.En => en, _ => hant };

    public static Lang Resolve(string setting) => setting switch
    {
        "hant" => Lang.Hant, "hans" => Lang.Hans, "en" => Lang.En,
        _ => FromCulture(CultureInfo.CurrentUICulture.Name),
    };

    public static Lang FromCulture(string name) =>
        !name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? Lang.En :
        name.Contains("Hans", StringComparison.OrdinalIgnoreCase) || name.EndsWith("CN", StringComparison.OrdinalIgnoreCase) || name.EndsWith("SG", StringComparison.OrdinalIgnoreCase) ? Lang.Hans : Lang.Hant;

    public static string Window(TimeSpan? length) => length?.TotalMinutes switch
    {
        null or <= 0 => T("額度", "额度", "Quota"),
        10080 => T("每週", "每周", "Weekly"),
        >= 40320 and <= 44640 => T("每月", "每月", "Monthly"),
        1440 => T("每日", "每日", "Daily"),
        >= 1440 and var m => T($"{m / 1440:0} 天", $"{m / 1440:0} 天", $"{m / 1440:0} days"),
        >= 60 and var m => T($"{m / 60:0.#} 小時", $"{m / 60:0.#} 小时", $"{m / 60:0.#} hours"),
        var m => T($"{m:0} 分鐘", $"{m:0} 分钟", $"{m:0} min"),
    };
}
