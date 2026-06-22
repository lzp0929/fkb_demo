using FkbDemo;

Console.OutputEncoding = System.Text.Encoding.UTF8;

if (args.Length == 0 || IsHelp(args[0]))
{
    PrintUsage();
    return;
}

var service = new FkbDemoService();

try
{
    Console.WriteLine("=== FKB Demo ===");
    Console.WriteLine("[Main] Initializing QtCore SDK...");
    await service.InitializeAsync(TimeSpan.FromSeconds(30));
    Console.WriteLine($"[Main] Session ready: {ShortSession(service.SessionId)}");
    Console.WriteLine();

    var result = await CliDispatcher.DispatchAsync(service, args);

    Console.WriteLine("--- Response ---");
    Console.WriteLine(result ?? "(null)");
}
catch (Exception ex)
{
    Console.Error.WriteLine($"[Main] Error: {ex.Message}");
    Environment.ExitCode = 1;
}

static bool IsHelp(string value)
    => value is "-h" or "--help" or "help" or "/?";

static string ShortSession(string sessionId)
    => string.IsNullOrEmpty(sessionId) ? "(empty)" : $"{sessionId[..Math.Min(8, sessionId.Length)]}...";

static void PrintUsage()
{
    Console.WriteLine("=== FKB Demo ===");
    Console.WriteLine();
    Console.WriteLine("Commands:");
    Console.WriteLine("  dotnet run -- memory-add-text \"text\"");
    Console.WriteLine("  dotnet run -- memory-add-image \"C:\\path\\image.jpg\" \"text\"");
    Console.WriteLine("  dotnet run -- memory-restore \"content\" [summary|caption|topic] [superId] [date]");
    Console.WriteLine("  dotnet run -- memory-get 3,4 [fields]");
    Console.WriteLine("  dotnet run -- memory-get-all");
    Console.WriteLine("  dotnet run -- memory-semantic \"query\"");
    Console.WriteLine("  dotnet run -- document-add-pdf \"C:\\path\\file.pdf\"");
    Console.WriteLine("  dotnet run -- document-list [folderPath]");
    Console.WriteLine("  dotnet run -- document-fuzzy-search \"substring\"");
    Console.WriteLine("  dotnet run -- tools-get");
    Console.WriteLine("  dotnet run -- knowledge-add \"reason\"");
    Console.WriteLine("  dotnet run -- knowledge-search \"query\" [memoriesTopK] [chunksDocumentsTopK]");
}
