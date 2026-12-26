using System.Text.Json;

namespace QuotaBarWin.Core;

/// <summary>One desktop card. Provider is a service's id, or empty for all of them.</summary>
public sealed class CardSetting
{
    public string Style { get; set; } = "list"; // list, ring, figure, gauge, trend, daily, ranking
    public double Scale { get; set; } = 1;
    public string Provider { get; set; } = "";
    public double? Left { get; set; }
    public double? Top { get; set; }
}

public sealed class Settings
{
    public string Language { get; set; } = "auto";
    /// <summary>Ids of the services shown, in order. Null until the first run has looked for signed-in ones.</summary>
    public List<string>? Enabled { get; set; }
    public string TrayStyle { get; set; } = "number"; // see TrayIcon.Styles
    public bool ShowDock { get; set; }
    public bool DockLeft { get; set; }
    public bool ShowIsland { get; set; }
    public string IslandPage { get; set; } = "quota"; // quota, usage, overview
    public string IslandChart { get; set; } = "bar"; // bar, ring, stepped, number
    public bool ShowSpend { get; set; } = true;
    public bool ShowStatus { get; set; } = true;
    public bool ResetMotion { get; set; } = true;
    public string Currency { get; set; } = "USD";
    public double? DailyBudget { get; set; }
    public double? MonthlyBudget { get; set; }
    /// <summary>The currency the budgets were typed in; they keep it when the display currency changes.</summary>
    public string BudgetCurrency { get; set; } = "USD";
    public double? BalanceFloor { get; set; }
    public string FloorCurrency { get; set; } = "USD";
    public List<string> BudgetSaid { get; set; } = [];
    public List<string> LowBalance { get; set; } = [];
    public string ShareName { get; set; } = "";
    public List<CardSetting> Cards { get; set; } = [];
    public double Warn { get; set; } = 80;
    public double Critical { get; set; } = 95;
    public bool NotifyReset { get; set; } = true;
    public bool NotifyPace { get; set; } = true;
    public bool ShowRemaining { get; set; }
    public bool ShowHistory { get; set; } = true;
    public bool Hotkey { get; set; } = true;
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Provider id shown in the tray, or empty for whichever is highest.</summary>
    public string TrayProvider { get; set; } = "";
    public bool ShowCard { get; set; } = true;
    public bool CardTopmost { get; set; } = true;
    public double? CardLeft { get; set; }
    public double? CardTop { get; set; }
    public Dictionary<string, AlertMemory> Alerts { get; set; } = [];
    public Dictionary<string, UsageLog> Usage { get; set; } = [];

    public static bool ValidThresholds(double warn, double critical) => warn >= 1 && warn < critical && critical <= 100;

    public static Settings Load(string path)
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? new();
            if (!ValidThresholds(s.Warn, s.Critical)) (s.Warn, s.Critical) = (80, 95);
            s.Alerts ??= [];
            s.Usage ??= [];
            s.Cards ??= [];
            if (s.Cards.Count == 0) s.Cards.Add(new() { Left = s.CardLeft, Top = s.CardTop });
            s.Language ??= "auto";
            s.TrayStyle ??= "number";
            s.TrayProvider ??= "";
            s.BudgetSaid ??= [];
            s.LowBalance ??= [];
            s.ShareName ??= "";
            if (!Core.Currency.Codes.Contains(s.Currency)) s.Currency = "USD";
            if (!Core.Currency.Codes.Contains(s.BudgetCurrency)) s.BudgetCurrency = "USD";
            if (!Core.Currency.Codes.Contains(s.FloorCurrency)) s.FloorCurrency = "USD";
            return s;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new() { Cards = [new()] }; }
    }

    public void Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
