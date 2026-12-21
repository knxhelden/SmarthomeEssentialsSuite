using ICSharpCode.SharpZipLib;
using ICSharpCode.SharpZipLib.Zip;
using System.Xml;

namespace KnxHelden.SHES.Knx;

/// <summary>Stateless reader. Each operation owns its parser, archive and resolution indexes.</summary>
public sealed class EtsProjectReader
{
    public Task<bool> IsProtectedAsync(string path, CancellationToken cancellation = default) =>
        Task.Run(() =>
        {
            using var file = File.OpenRead(path);
            return Open(file, EtsArchive.IsProtected);
        }, cancellation);

    public Task<EtsProject> ReadAsync(string path, EtsImportOptions? options = null,
        string? password = null, CancellationToken cancellation = default) =>
        Task.Run(() =>
        {
            using var file = File.OpenRead(path);
            return Read(file, options, password, cancellation);
        }, cancellation);

    /// <summary>Reads a seekable ZIP stream. The caller retains ownership.</summary>
    public EtsProject Read(Stream stream, EtsImportOptions? options = null,
        string? password = null, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        return Open(stream, zip => new EtsArchive(cancellation).Read(zip, options ?? new(), password));
    }

    private static T Open<T>(Stream stream, Func<ZipFile, T> action)
    {
        if (!stream.CanRead || !stream.CanSeek)
            throw new ArgumentException("Expected a readable, seekable stream.", nameof(stream));
        try
        {
            using var zip = new ZipFile(stream, leaveOpen: true);
            return action(zip);
        }
        catch (XmlException) { throw new EtsImportException(EtsError.InvalidXml); }
        catch (Exception ex) when (ex is SharpZipBaseException or EndOfStreamException or InvalidDataException)
        {
            throw new EtsImportException(EtsError.InvalidArchive);
        }
    }
}
