using System;
using System.Linq;
using System.Threading.Tasks;

namespace FkbDemo
{
    internal static class CliDispatcher
    {
        internal static Task<string?> DispatchAsync(IFkbClient service, string[] args)
        {
            var command = args[0].ToLowerInvariant();
            return command switch
            {
                "memory-add-text" => service.AddMemoryTextAsync(RequireArg(args, 1, "text")),
                "memory-add-image" => service.AddMemoryImageAsync(
                    userText: args.Length > 2 ? args[2] : "test fkb_memory!",
                    imagePath: RequireArg(args, 1, "imagePath")),
                "memory-restore" => service.RestoreMemoryAsync(
                    content: RequireArg(args, 1, "content"),
                    bucket: args.Length > 2 ? args[2] : "summary",
                    superId: args.Length > 3 ? args[3] : null,
                    date: args.Length > 4 ? args[4] : null),
                "memory-get" => service.GetMemoryAsync(
                    entries: ParseEntryIds(RequireArg(args, 1, "entries")),
                    fields: args.Length > 2 ? args[2] : null),
                "memory-get-all" => service.GetAllMemoryAsync(),
                "memory-semantic" => service.SearchMemorySemanticAsync(RequireArg(args, 1, "query")),
                "document-add-pdf" => service.AddDocumentPdfAsync(RequireArg(args, 1, "pdfPath")),
                "document-list" => service.ListDocumentsAsync(args.Length > 1 ? args[1] : null),
                "document-fuzzy-search" => service.FuzzySearchDocumentsAsync(RequireArg(args, 1, "substring")),
                "tools-get" => service.GetToolsAsync(),
                "knowledge-add" => service.AddKnowledgeAsync(RequireArg(args, 1, "reason")),
                "knowledge-search" => service.SearchKnowledgeAsync(
                    query: RequireArg(args, 1, "query"),
                    memoriesTopK: args.Length > 2 ? int.Parse(args[2]) : null,
                    chunksDocumentsTopK: args.Length > 3 ? int.Parse(args[3]) : null),
                _ => throw new ArgumentException($"Unknown command: {args[0]}")
            };
        }

        private static string RequireArg(string[] args, int index, string name)
        {
            if (args.Length <= index || string.IsNullOrWhiteSpace(args[index]))
                throw new ArgumentException($"Missing required argument: {name}");
            return args[index];
        }

        private static long[] ParseEntryIds(string value) =>
            value.Trim().Trim('[', ']')
                 .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                 .Select(long.Parse)
                 .ToArray();
    }
}
