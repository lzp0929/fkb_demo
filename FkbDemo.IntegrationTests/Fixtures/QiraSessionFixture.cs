// FkbDemo.IntegrationTests/Fixtures/QiraSessionFixture.cs
using FkbDemo;
using Xunit;

namespace FkbDemo.IntegrationTests.Fixtures;

[CollectionDefinition("QiraSession")]
public class QiraSessionCollection : ICollectionFixture<QiraSessionFixture> { }

public class QiraSessionFixture : IAsyncLifetime
{
    public FkbDemoService Service { get; private set; } = null!;
    public string Token { get; private set; } = string.Empty;
    public const string DocToken = "QIRA_ARCH_TEST_DOC_V1";
    public const int HighRelevanceCount = 3;

    public async Task InitializeAsync()
    {
        Token = $"FKB_E2E_{DateTime.UtcNow:yyyyMMdd}_{Guid.NewGuid():N}"[..28];

        Service = new FkbDemoService();
        await Service.InitializeAsync(TimeSpan.FromSeconds(30));

        // 高相关 memory（3 条，含唯一 token，语义域各异以避免去重降排）
        await Service.AddMemoryTextAsync($"Particle entanglement experiment achieved coherence across 128 qubits {Token}");
        await Service.AddMemoryTextAsync($"Superconducting qubit array completed error correction benchmark with 99.5% fidelity {Token}");
        await Service.AddMemoryTextAsync($"Photonic quantum processor solved optimization problem in 3 microseconds {Token}");

        // 噪声 memory（5 条，不同语义域，无 token）
        await Service.AddMemoryTextAsync("Attended a product design review meeting to discuss new feature priorities");
        await Service.AddMemoryTextAsync("Weekly fitness log: completed three strength training sessions and two cardio workouts");
        await Service.AddMemoryTextAsync("Read a survey paper on gradient descent optimization algorithms in machine learning");
        await Service.AddMemoryTextAsync("Team Q3 goal retrospective: overall completion rate 85 percent with delay cause analysis");
        await Service.AddMemoryTextAsync("Made tomato and egg stir-fry for dinner served with rice, tasted delicious");

        // document — generated programmatically, no static asset needed
        var pdfPath = GenerateTestPdf();
        await Service.AddDocumentPdfAsync(pdfPath);

        // 轮询等待 memory 索引写入（最多 60s）
        await WaitForIndexAsync(Token, TimeSpan.FromSeconds(60));
    }

    private static string GenerateTestPdf()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"qira-arch-test-{Guid.NewGuid():N}.pdf");
        var enc = System.Text.Encoding.Latin1;

        var pageContent =
            $"BT /F1 10 Tf 50 730 Td (Qira Architecture Overview {DocToken}) Tj " +
            $"0 -15 Td (Section 1: Distributed AI reasoning framework with quantum-neural architecture.) Tj " +
            $"0 -15 Td (Supports real-time data processing, semantic understanding, vector retrieval.) Tj " +
            $"0 -15 Td (Core modules: encoder, semantic engine, knowledge graph reasoner.) Tj " +
            $"0 -25 Td (Component Design {DocToken}) Tj " +
            $"0 -15 Td (Quantum encoder converts inputs to high-dimensional vector representations.) Tj " +
            $"0 -15 Td (Semantic engine uses large pretrained models for deep language parsing.) Tj " +
            $"0 -15 Td (Knowledge graph reasoner performs multi-hop inference via graph neural network.) Tj " +
            $"0 -25 Td (Deployment Plan {DocToken}) Tj " +
            $"0 -15 Td (Supports three modes: standalone, cluster, and hybrid cloud deployment.) Tj " +
            $"0 -15 Td (Kubernetes orchestration enables horizontal scaling across nodes.) Tj " +
            $"0 -15 Td (Monitoring via Prometheus and Grafana for full-stack observability.) Tj ET";

        var contentBytes = enc.GetBytes(pageContent);
        var contentLen = contentBytes.Length;

        var obj1 = enc.GetBytes("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        var obj2 = enc.GetBytes("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");
        var obj3 = enc.GetBytes("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>\nendobj\n");
        var obj4 = enc.GetBytes($"4 0 obj\n<< /Length {contentLen} >>\nstream\n{pageContent}\nendstream\nendobj\n");
        var obj5 = enc.GetBytes("5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>\nendobj\n");
        var header = enc.GetBytes("%PDF-1.4\n");

        int off1 = header.Length;
        int off2 = off1 + obj1.Length;
        int off3 = off2 + obj2.Length;
        int off4 = off3 + obj3.Length;
        int off5 = off4 + obj4.Length;
        int xrefStart = off5 + obj5.Length;

        var xref = enc.GetBytes(
            $"xref\n0 6\n" +
            $"0000000000 65535 f \n" +
            $"{off1:D10} 00000 n \n" +
            $"{off2:D10} 00000 n \n" +
            $"{off3:D10} 00000 n \n" +
            $"{off4:D10} 00000 n \n" +
            $"{off5:D10} 00000 n \n");
        var trailer = enc.GetBytes($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xrefStart}\n%%EOF\n");

        using var ms = new MemoryStream();
        ms.Write(header); ms.Write(obj1); ms.Write(obj2); ms.Write(obj3);
        ms.Write(obj4); ms.Write(obj5); ms.Write(xref); ms.Write(trailer);
        File.WriteAllBytes(tempPath, ms.ToArray());
        return tempPath;
    }

    private async Task WaitForIndexAsync(string token, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var r = await Service.SearchKnowledgeAsync(token);
            if (!string.IsNullOrEmpty(r) && r.Contains(token)) return;
            await Task.Delay(1000);
        }
        throw new TimeoutException(
            $"FKB index did not contain token '{token}' within {timeout.TotalSeconds}s. " +
            "Ensure Qira is running and FKB indexing is enabled.");
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
