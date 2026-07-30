using System.CommandLine;

namespace Unex;

public static class Program
{
    public static int Main(string[] args)
    {
        var root = new RootCommand("unex - Unity asset export and exploration tool");
        try
        {
            return root.Parse(args).Invoke();
        }
        catch (UnexException ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }
}
