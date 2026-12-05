using System.Security.Cryptography;
using FirmaDocs.Application.Documents;
using FirmaDocs.Infrastructure.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.IntegrationTests.Documents;

// ADR 0013: immutable files under {clientId}/{documentId}/{fileId}.pdf, with their SHA-256 and length.
public sealed class LocalFileStorageTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("firmadocs-storage-").FullName;
    private readonly IDocumentStorage storage;

    public LocalFileStorageTests()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Storage:Root"] = root })
            .Build();
        storage = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddLocalFileStorage()
            .BuildServiceProvider()
            .GetRequiredService<IDocumentStorage>();
    }

    [Fact]
    public async Task Saves_the_file_under_the_client_and_document_with_its_hash_and_length()
    {
        var (clientId, documentId) = (Guid.NewGuid(), Guid.NewGuid());
        var content = TestPdfs.Valid;

        var file = await storage.SaveAsync(clientId, documentId, new MemoryStream(content), TestContext.Current.CancellationToken);

        var path = Path.Combine(root, clientId.ToString(), documentId.ToString(), $"{file.Id}.pdf");
        Assert.Equal(content, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(content)), file.Sha256);
        Assert.Equal(content.Length, file.Length);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public async Task Each_save_writes_a_new_file()
    {
        var (clientId, documentId) = (Guid.NewGuid(), Guid.NewGuid());

        var first = await storage.SaveAsync(clientId, documentId, new MemoryStream(TestPdfs.Valid), TestContext.Current.CancellationToken);
        var second = await storage.SaveAsync(clientId, documentId, new MemoryStream(TestPdfs.Valid), TestContext.Current.CancellationToken);

        Assert.NotEqual(first.Id, second.Id);
        await using var read = await storage.OpenReadAsync(clientId, documentId, first.Id, TestContext.Current.CancellationToken);
        Assert.Equal(TestPdfs.Valid.Length, read.Length);
    }

    [Fact]
    public async Task Deleting_removes_only_that_file_and_tolerates_a_missing_one()
    {
        var (clientId, documentId) = (Guid.NewGuid(), Guid.NewGuid());
        var kept = await storage.SaveAsync(clientId, documentId, new MemoryStream(TestPdfs.Valid), TestContext.Current.CancellationToken);
        var deleted = await storage.SaveAsync(clientId, documentId, new MemoryStream(TestPdfs.Valid), TestContext.Current.CancellationToken);

        await storage.DeleteAsync(clientId, documentId, deleted.Id, TestContext.Current.CancellationToken);
        await storage.DeleteAsync(clientId, documentId, deleted.Id, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<FileNotFoundException>(
            () => storage.OpenReadAsync(clientId, documentId, deleted.Id, TestContext.Current.CancellationToken));
        await using var read = await storage.OpenReadAsync(clientId, documentId, kept.Id, TestContext.Current.CancellationToken);
        Assert.True(read.CanRead);
    }

    public void Dispose() => Directory.Delete(root, recursive: true);
}
