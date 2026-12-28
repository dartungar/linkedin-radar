using System.Text;

namespace Radar.Web.Auth;

internal static class OwnerCredentials
{
    private const string LoginKey = "AUTH__LOGIN";
    private const string PasswordKey = "AUTH__PASSWORD";

    public static (string Login, string Password) Read(string contentRoot)
    {
        var login = Environment.GetEnvironmentVariable(LoginKey);
        var password = Environment.GetEnvironmentVariable(PasswordKey);

        if ((login is null || password is null) && FindEnvFile(contentRoot) is { } path)
        {
            var fileValues = ReadEnvFile(path, readLogin: login is null, readPassword: password is null);
            login ??= fileValues.Login;
            password ??= fileValues.Password;
        }

        return (Require(LoginKey, login), Require(PasswordKey, password));
    }

    private static string? FindEnvFile(string contentRoot)
    {
        var localFile = Path.Combine(contentRoot, ".env");
        if (File.Exists(localFile))
        {
            return localFile;
        }

        for (var directory = new DirectoryInfo(contentRoot).Parent; directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Radar.slnx")))
            {
                var rootFile = Path.Combine(directory.FullName, ".env");
                return File.Exists(rootFile) ? rootFile : null;
            }
        }

        return null;
    }

    private static (string? Login, string? Password) ReadEnvFile(string path, bool readLogin, bool readPassword)
    {
        string? login = null;
        string? password = null;

        foreach (var line in File.ReadLines(path))
        {
            var separator = line.IndexOf('=');
            if (separator < 0)
            {
                continue;
            }

            var key = line[..separator].Trim();
            if (key.StartsWith("export ", StringComparison.Ordinal) || key.StartsWith("export\t", StringComparison.Ordinal))
            {
                key = key[7..].TrimStart();
            }

            if (readLogin && key == LoginKey)
            {
                login = ParseValue(line.AsSpan(separator + 1), key);
            }
            else if (readPassword && key == PasswordKey)
            {
                password = ParseValue(line.AsSpan(separator + 1), key);
            }
        }

        return (login, password);
    }

    private static string ParseValue(ReadOnlySpan<char> input, string key)
    {
        var value = input.TrimStart();
        if (value.IsEmpty || value[0] is not ('\'' or '"'))
        {
            for (var index = 1; index < input.Length; index++)
            {
                if (input[index] == '#' && char.IsWhiteSpace(input[index - 1]))
                {
                    return input[..index].Trim().ToString();
                }
            }

            return value.TrimEnd().ToString();
        }

        var quote = value[0];
        var parsed = new StringBuilder();
        for (var index = 1; index < value.Length; index++)
        {
            var character = value[index];
            if (character == quote)
            {
                var trailing = value[(index + 1)..].TrimStart();
                if (trailing.IsEmpty || trailing[0] == '#')
                {
                    return parsed.ToString();
                }

                break;
            }

            if (quote == '"' && character == '\\' && index + 1 < value.Length && value[index + 1] is '"' or '\\')
            {
                character = value[++index];
            }

            parsed.Append(character);
        }

        throw new InvalidOperationException($"Invalid quoted value for {key} in .env.");
    }

    private static string Require(string key, string? value) => string.IsNullOrWhiteSpace(value)
        ? throw new InvalidOperationException($"Set {key} in the process environment or .env before starting Radar.")
        : value;
}
