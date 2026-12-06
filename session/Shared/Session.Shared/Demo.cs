using System.Diagnostics;

namespace Session.Shared;

/// <summary>One runnable scenario of a demo (shown as a menu entry).</summary>
public sealed record Scenario(string Key, string Title, Func<Task> Run);

/// <summary>
/// Tiny console toolkit so every demo looks the same and can be started three ways:
/// <code>
/// dotnet run                 interactive menu
/// dotnet run -- 2            scenario number 2   (or its key, e.g. "-- retry")
/// dotnet run -- --all        every scenario in order (also what happens when stdin is redirected)
/// </code>
/// </summary>
public static class Demo
{
    private static readonly object Gate = new();

    public static async Task<int> RunAsync(string title, string[] args, params Scenario[] scenarios)
    {
        Banner(title);

        var runAll = args.Contains("--all") || (args.Length == 0 && Console.IsInputRedirected);
        if (runAll)
        {
            foreach (var scenario in scenarios)
            {
                await ExecuteAsync(scenario);
            }

            return 0;
        }

        if (args.Length > 0)
        {
            var selected = Find(scenarios, args[0]);
            if (selected is null)
            {
                Bad($"Unknown scenario '{args[0]}'.");
                PrintMenu(scenarios);
                return 2;
            }

            await ExecuteAsync(selected);
            return 0;
        }

        while (true)
        {
            PrintMenu(scenarios);
            Console.Write("> ");
            var input = Console.ReadLine()?.Trim();
            if (string.IsNullOrEmpty(input) || input.Equals("q", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            if (input.Equals("a", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var scenario in scenarios)
                {
                    await ExecuteAsync(scenario);
                }

                continue;
            }

            var chosen = Find(scenarios, input);
            if (chosen is null)
            {
                Warn("Pick a number, a key, 'a' (all) or 'q' (quit).");
                continue;
            }

            await ExecuteAsync(chosen);
        }
    }

    private static Scenario? Find(Scenario[] scenarios, string input) =>
        int.TryParse(input, out var number) && number >= 1 && number <= scenarios.Length
            ? scenarios[number - 1]
            : scenarios.FirstOrDefault(s => s.Key.Equals(input, StringComparison.OrdinalIgnoreCase));

    private static void PrintMenu(Scenario[] scenarios)
    {
        Console.WriteLine();
        for (var i = 0; i < scenarios.Length; i++)
        {
            Console.WriteLine($"  {i + 1}. {scenarios[i].Title}   [{scenarios[i].Key}]");
        }

        Console.WriteLine("  a. run all     q. quit");
    }

    private static async Task ExecuteAsync(Scenario scenario)
    {
        Console.WriteLine();
        Write(ConsoleColor.Cyan, new string('=', 78));
        Write(ConsoleColor.Cyan, $" {scenario.Title}");
        Write(ConsoleColor.Cyan, new string('=', 78));

        var stopwatch = Stopwatch.StartNew();
        try
        {
            await scenario.Run();
            Good($"-- done in {stopwatch.ElapsedMilliseconds} ms");
        }
        catch (Exception ex)
        {
            // A demo never dies silently: this is also a good place for a breakpoint.
            Bad($"Scenario crashed: {ex.GetType().Name}: {ex.Message}");
            Write(ConsoleColor.DarkGray, ex.ToString());
        }
    }

    // ------------------------------------------------------------------ output helpers

    public static void Banner(string title)
    {
        Write(ConsoleColor.Magenta, new string('#', 78));
        Write(ConsoleColor.Magenta, $"# {title}");
        Write(ConsoleColor.Magenta, new string('#', 78));
    }

    /// <summary>A heading inside a scenario ("what are we about to show").</summary>
    public static void Step(string text)
    {
        Console.WriteLine();
        Write(ConsoleColor.Yellow, $"## {text}");
    }

    public static void Info(string text) => Write(ConsoleColor.Gray, text);

    public static void Good(string text) => Write(ConsoleColor.Green, text);

    public static void Warn(string text) => Write(ConsoleColor.DarkYellow, text);

    public static void Bad(string text) => Write(ConsoleColor.Red, text);

    /// <summary>A key take-away, printed at the end of a scenario.</summary>
    public static void Lesson(string text) => Write(ConsoleColor.Cyan, $">> {text}");

    private static readonly ConsoleColor[] Palette =
    [
        ConsoleColor.Cyan, ConsoleColor.Green, ConsoleColor.Yellow, ConsoleColor.Magenta,
        ConsoleColor.Blue, ConsoleColor.DarkCyan, ConsoleColor.DarkGreen, ConsoleColor.DarkMagenta,
    ];

    /// <summary>Log line of a (pretend) service: [time] [Payment] message. Each service gets its own colour.</summary>
    public static void Log(string service, string message)
    {
        var colour = Palette[(uint)StringComparer.OrdinalIgnoreCase.GetHashCode(service) % Palette.Length];
        lock (Gate)
        {
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write($"{DateTime.Now:HH:mm:ss.fff} ");
            Console.ForegroundColor = colour;
            Console.Write($"[{service,-12}] ");
            Console.ResetColor();
            Console.WriteLine(message);
        }
    }

    private static void Write(ConsoleColor colour, string text)
    {
        lock (Gate)
        {
            Console.ForegroundColor = colour;
            Console.WriteLine(text);
            Console.ResetColor();
        }
    }
}
