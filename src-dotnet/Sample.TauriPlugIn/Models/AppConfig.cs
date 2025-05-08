public class AppConfig {
    public List<string> flags {
        get;
        set;
    } = new List<string>();
}

public static class AppConfigFlag
{
    public const string DebugCraft = "DebugCraft";
}