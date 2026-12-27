using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>
/// A limit of speed as it is typed, in KB/s of 1000 bytes, and as the servers keep it, in bytes per second. Written in full: a limit
/// under 1 KB/s, or one that was set elsewhere, is neither rounded nor lost. Zero: no limit.
/// </summary>
public static class SpeedLimit
{
    private const double Unit = 1_000;
    /// <summary>The most the servers can hold.</summary>
    public const double Largest = uint.MaxValue / Unit;
    public static double Shown(uint bytes) => bytes / Unit;
    /// <summary>A field that was emptied holds no number.</summary>
    public static uint Of(double shown) => !double.IsFinite(shown) || shown <= 0 ? 0 : (uint)Math.Clamp(Math.Round(shown * Unit), 1, uint.MaxValue);
}

/// <summary>One of the limits of an account or of a group: how many transfers at the same time, or how fast they go together.</summary>
public sealed class LimitChoice : Observable
{
    private readonly Action changed;
    private uint now;
    private string typed;

    internal LimitChoice(ITexts texts, Limit told, uint before, Action changed)
    {
        (this.changed, Name, Title, Before, now) = (changed, told.Name, texts[$"Limit_{told.Name.Split('.')[^1]}"], before, before);
        typed = Written(before);
        var key = PrivilegeChoice.HelpKey(told.Name);
        Help = texts.Has(key) ? texts[key] : "";
    }

    /// <summary>What it holds back, in a sentence.</summary>
    public string Help { get; }

    /// <summary>In the order of the settings of the server.</summary>
    internal static IReadOnlyList<string> Known { get; } = [.. new[] { "download_limit", "upload_limit", "download_speed_limit", "upload_speed_limit" }.Select(name => "wired.account.transfer." + name)];

    internal string Name { get; }
    public string Title { get; }
    internal uint Before { get; }
    internal uint Now => now;
    public bool IsSpeed => Name.EndsWith("_speed_limit", StringComparison.Ordinal);
    public bool IsChanged => now != Before;
    /// <summary>What is typed is no number, or one the servers cannot hold.</summary>
    public bool IsWrong { get; private set; }

    private string Written(uint value) => (IsSpeed ? SpeedLimit.Shown(value) : value).ToString("0.###", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>In KB/s for a speed. It counts while it is typed; nothing typed is no limit.</summary>
    public string Typed
    {
        get => typed;
        set
        {
            if (!Set(ref typed, value)) return;
            var text = value.Trim();
            var number = 0.0;
            IsWrong = text.Length > 0 && (!double.TryParse(text, System.Globalization.NumberStyles.AllowDecimalPoint | System.Globalization.NumberStyles.AllowThousands, System.Globalization.CultureInfo.CurrentCulture, out number)
                || number < 0 || number > (IsSpeed ? SpeedLimit.Largest : uint.MaxValue) || !IsSpeed && number != Math.Floor(number));
            if (!IsWrong) now = IsSpeed ? SpeedLimit.Of(number) : (uint)number;
            changed();
        }
    }

    internal void Undo() => Typed = Written(Before);

    /// <summary>A group of the account that limits more, or nothing: the stricter of the two applies.</summary>
    public string GroupNote { get; internal set { if (Set(ref field, value)) Changed(nameof(HasGroupNote)); } } = "";
    public bool HasGroupNote => GroupNote.Length > 0;
    internal string Text(ITexts texts, uint value) => value == 0 ? texts["Limit_None"] : IsSpeed ? texts.Format("Limit_Speed", SpeedLimit.Shown(value)) : value.ToString(System.Globalization.CultureInfo.CurrentCulture);
}
