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

    var command = args[0].ToLowerInvariant();
    string? result = command switch
    {
        "memory-add-text" => await service.AddMemoryTextAsync(RequireArg(args, 1, "text")),
        "memory-add-image" => await service.AddMemoryImageAsync(
            userText: args.Length > 2 ? args[2] : "test fkb_memory!",
            imagePath: RequireArg(args, 1, "imagePath")),
        "memory-restore" => await service.RestoreMemoryAsync(
            content: RequireArg(args, 1, "content"),
            bucket: args.Length > 2 ? args[2] : "summary",
            superId: args.Length > 3 ? args[3] : null,
            date: args.Length > 4 ? args[4] : null),
        "memory-get" => await service.GetMemoryAsync(
            entries: ParseEntryIds(RequireArg(args, 1, "entries")),
            fields: args.Length > 2 ? args[2] : null),
        "memory-semantic" => await service.SearchMemorySemanticAsync(RequireArg(args, 1, "query")),
        "document-add-pdf" => await service.AddDocumentPdfAsync(RequireArg(args, 1, "pdfPath")),
        "document-list" => await service.ListDocumentsAsync(args.Length > 1 ? args[1] : null),
        "document-fuzzy-search" => await service.FuzzySearchDocumentsAsync(RequireArg(args, 1, "substring")),
        "tools-get" => await service.GetToolsAsync(),
        "knowledge-add" => await service.AddKnowledgeAsync(RequireArg(args, 1, "reason")),
        "knowledge-search" => await service.SearchKnowledgeAsync(
            query: RequireArg(args, 1, "query"),
            memoriesTopK: args.Length > 2 ? int.Parse(args[2]) : null,
            chunksDocumentsTopK: args.Length > 3 ? int.Parse(args[3]) : null),
        _ => throw new ArgumentException($"Unknown command: {args[0]}")
    };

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

static string RequireArg(string[] args, int index, string name)
{
    if (args.Length <= index || string.IsNullOrWhiteSpace(args[index]))
        throw new ArgumentException($"Missing required argument: {name}");
    return args[index];
}

static long[] ParseEntryIds(string value)
{
    return value
        .Trim()
        .Trim('[', ']')
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(long.Parse)
        .ToArray();
}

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
    Console.WriteLine("  dotnet run -- memory-semantic \"query\"");
    Console.WriteLine("  dotnet run -- document-add-pdf \"C:\\path\\file.pdf\"");
    Console.WriteLine("  dotnet run -- document-list [folderPath]");
    Console.WriteLine("  dotnet run -- document-fuzzy-search \"substring\"");
    Console.WriteLine("  dotnet run -- tools-get");
    Console.WriteLine("  dotnet run -- knowledge-add \"reason\"");
    Console.WriteLine("  dotnet run -- knowledge-search \"query\" [memoriesTopK] [chunksDocumentsTopK]");
}
