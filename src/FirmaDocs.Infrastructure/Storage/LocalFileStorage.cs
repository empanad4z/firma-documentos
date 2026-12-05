using System.Buffers;
using System.Security.Cryptography;
using FirmaDocs.Application.Documents;
using FirmaDocs.Domain.Documents;
using Microsoft.Extensions.Options;

namespace FirmaDocs.Infrastructure.Storage;

/// <summary>
/// PDFs in a local volume (ADR 0013), under {clientId}/{documentId}/{fileId}.pdf. The path is built only from
/// identifiers, never from the name the client sent. Each file is written to a temporary name and then renamed,
/// so no file is ever seen half written under its final name, and an existing file is never overwritten.
/// </summary>
internal sealed class LocalFileStorage(IOptions<StorageOptions> options) : IDocumentStorage
{
    private const int BufferSize = 81_920;

    public async Task<DocumentFile> SaveAsync(Guid clientId, Guid documentId, Stream content, CancellationToken cancellationToken)
    {
        var fileId = Guid.CreateVersion7();
        var path = PathOf(clientId, documentId, fileId);
        var temporary = path + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long length = 0;
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
            {
                int read;
                while ((read = await content.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    length += read;
                }

                // On disk before the database refers to it.
                file.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: false);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return new DocumentFile(fileId, Convert.ToHexStringLower(hash.GetHashAndReset()), length);
    }

    public Task<Stream> OpenReadAsync(Guid clientId, Guid documentId, Guid fileId, CancellationToken cancellationToken)
    {
        // A missing file throws FileNotFoundException: a platform error, which the worker retries (ADR 0014).
        Stream stream = new FileStream(
            PathOf(clientId, documentId, fileId), FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
        return Task.FromResult(stream);
    }

    public Task DeleteAsync(Guid clientId, Guid documentId, Guid fileId, CancellationToken cancellationToken)
    {
        var path = PathOf(clientId, documentId, fileId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string PathOf(Guid clientId, Guid documentId, Guid fileId) =>
        Path.Combine(options.Value.Root, clientId.ToString(), documentId.ToString(), $"{fileId}.pdf");
}
