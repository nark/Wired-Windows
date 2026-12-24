namespace Wired.Desktop.Controls;

/// <summary>For the bindings of a directory in the settings of a server.</summary>
public static class Registering
{
    public static string Kept(bool hasPassword) => hasPassword ? Desk.Texts["Draft_PasswordKept"] : "";
    public static string Problem(string? key) => key is null ? "" : Desk.Texts[key];
}
