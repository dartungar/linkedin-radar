using System.Text;

namespace Radar.Web.Auth;

internal static class HashPasswordCommand
{
    public static int Run()
    {
        var password = Console.IsInputRedirected ? Console.ReadLine() : Prompt();
        if (string.IsNullOrWhiteSpace(password))
        {
            Console.Error.WriteLine("Password cannot be blank.");
            return 1;
        }

        Console.WriteLine(OwnerAccount.HashPassword(password));
        return 0;
    }

    private static string Prompt()
    {
        Console.Error.Write("Owner password (hidden) > ");
        var password = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.Error.WriteLine();
                return password.ToString();
            }

            if (key.Key == ConsoleKey.Backspace && password.Length > 0)
            {
                password.Length--;
            }
            else if (!char.IsControl(key.KeyChar))
            {
                password.Append(key.KeyChar);
            }
        }
    }
}
