using System;
using System.Threading;
using System.Threading.Tasks;

namespace FkbDemo
{
    public interface IFkbClient
    {
        string SessionId { get; }

        Task InitializeAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default);

        Task<string?> AddMemoryTextAsync(string userText, string? date = null, CancellationToken cancellationToken = default);

        Task<string?> AddMemoryImageAsync(string userText, string imagePath, string? date = null, CancellationToken cancellationToken = default);

        Task<string?> RestoreMemoryAsync(string content, string bucket = "summary", string? superId = null, string? date = null, CancellationToken cancellationToken = default);

        Task<string?> GetMemoryAsync(long[] entries, string? fields = null, CancellationToken cancellationToken = default);

        Task<string?> GetAllMemoryAsync(CancellationToken cancellationToken = default);

        Task<string?> SearchMemorySemanticAsync(string query, CancellationToken cancellationToken = default);

        Task<string?> AddDocumentPdfAsync(string pdfPath, CancellationToken cancellationToken = default);

        Task<string?> ListDocumentsAsync(string? folderPath = null, CancellationToken cancellationToken = default);

        Task<string?> FuzzySearchDocumentsAsync(string substring, CancellationToken cancellationToken = default);

        Task<string?> GetToolsAsync(CancellationToken cancellationToken = default);

        Task<string?> AddKnowledgeAsync(string reason, CancellationToken cancellationToken = default);

        Task<string?> SearchKnowledgeAsync(
            string query,
            int? memoriesTopK = null,
            int? chunksDocumentsTopK = null,
            string? eventTimeFrom = null,
            string? eventTimeTo = null,
            string? storageTimeFrom = null,
            string? storageTimeTo = null,
            CancellationToken cancellationToken = default);
    }
}
