namespace HideAndSeek.Core;

public static class BunnyModeCvars
{
    public static string[] Commands(bool enabled)
    {
        var value = enabled ? "1" : "0";
        return new[]
        {
            $"sv_autobunnyhopping {value}",
            $"sv_enablebunnyhopping {value}",
        };
    }
}
