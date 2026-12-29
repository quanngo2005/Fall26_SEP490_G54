using G54.BLL.Common.Exceptions;
using G54.BLL.Services;
using Microsoft.AspNetCore.Http;

namespace G54.UnitTests;

/// <summary>Stored files kept in memory by path, so a test sees which ones are left.</summary>
internal sealed class MemoryStorageService : IStorageService
{
    public Dictionary<string, byte[]> Files { get; } = [];

    public async Task<IReadOnlyList<StoredFileMetadata>> UploadEvidenceFilesAsync(IEnumerable<IFormFile> files, CancellationToken cancellationToken = default)
    {
        var stored = new List<StoredFileMetadata>();
        foreach (var file in files)
        {
            using var content = new MemoryStream();
            await file.CopyToAsync(content, cancellationToken);
            var path = $"{Guid.NewGuid():N}{Path.GetExtension(file.FileName)}";
            Files[path] = content.ToArray();
            stored.Add(new StoredFileMetadata(file.FileName, path, null, file.Length));
        }

        return stored;
    }

    public Task<Stream> OpenEvidenceReadAsync(string filePath, CancellationToken cancellationToken = default) =>
        Files.TryGetValue(filePath, out var content)
            ? Task.FromResult<Stream>(new MemoryStream(content))
            : throw new NotFoundException("missing");

    public Task DeleteEvidenceFilesAsync(IEnumerable<StoredFileMetadata> files, CancellationToken cancellationToken = default)
    {
        foreach (var file in files)
        {
            Files.Remove(file.FilePath);
        }

        return Task.CompletedTask;
    }
}
