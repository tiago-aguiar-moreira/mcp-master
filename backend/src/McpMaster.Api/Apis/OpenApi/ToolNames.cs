using System.Text.RegularExpressions;

namespace McpMaster.Api.Apis.OpenApi;

public static partial class ToolNames
{
    public const int MaxLength = 64;

    public static readonly Regex Valid = ValidRegex();

    public static string Sanitize(string raw)
    {
        var replaced = InvalidChars().Replace(raw, "_");
        var collapsed = RepeatedUnderscores().Replace(replaced, "_").Trim('_');
        return collapsed.Length > MaxLength ? collapsed[..MaxLength] : collapsed;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex ValidRegex();

    [GeneratedRegex("[^A-Za-z0-9_-]")]
    private static partial Regex InvalidChars();

    [GeneratedRegex("_{2,}")]
    private static partial Regex RepeatedUnderscores();
}
