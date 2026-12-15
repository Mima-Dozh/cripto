using System.Text.RegularExpressions;

namespace Course26.ApplicationCore;

public static class Validation
{
    public static bool Matches(string value, string pattern) =>
        Regex.IsMatch(
            value,
            "\\A(?:" + pattern + ")\\z",
            RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1)
        );

    public static void Require(
        bool condition,
        string message,
        ErrorCode code = ErrorCode.InvalidArgument
    )
    {
        if (!condition)
            throw new ChatException(code, message);
    }

    public static void LoginValid(string value) =>
        Require(
            Matches(value, "[a-zA-Z][a-zA-Z0-9_]{2,31}"),
            "Логин: 3–32 латинских символа, цифры или _"
        );
}
