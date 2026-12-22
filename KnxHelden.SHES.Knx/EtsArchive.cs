using ICSharpCode.SharpZipLib;
using ICSharpCode.SharpZipLib.Checksum;
using ICSharpCode.SharpZipLib.Zip;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace KnxHelden.SHES.Knx;

// A single read owns the budget for both the outer and inner ZIP.
internal sealed class EtsArchive(CancellationToken cancellation)
{
    private const int MaxEntrySize = 128 * 1024 * 1024;
    private long remaining = 512L * 1024 * 1024;

    private static readonly Regex Nested = new(@"^(?:P-\w{4}/)?P-\w{4}\.zip$", RegexOptions.IgnoreCase);
    private static readonly Regex ProjectFile = new(@"^(?:P-\w{4}/)?(project|[0-9]+)\.xml$", RegexOptions.IgnoreCase);
    private static readonly Regex Hardware = new(@"^M-\w{4}/Hardware\.xml$", RegexOptions.IgnoreCase);

    private static readonly Regex Catalog = new(@"^M-\w{4}/Catalog\.xml$", RegexOptions.IgnoreCase);
    private static readonly Regex Application = new(@"^M-\w{4}/M-\w{4}_A-[^/]+\.xml$", RegexOptions.IgnoreCase);

    internal static bool IsProtected(ZipFile zip) =>
        zip.Cast<ZipEntry>().Any(e => e.IsFile && (Nested.IsMatch(e.Name) ||
            (ProjectFile.IsMatch(e.Name) && e.IsCrypted)));

    internal EtsProject Read(ZipFile zip, EtsImportOptions options, string? password)
    {
        var master = zip.GetEntry("knx_master.xml") ?? throw new EtsImportException(EtsError.InvalidProject);
        var masterData = Xml(zip, master);
        var ns = masterData.Name.Namespace;
        const string prefix = "http://knx.org/xml/project/";
        if (!ns.NamespaceName.StartsWith(prefix, StringComparison.Ordinal) ||
            !int.TryParse(ns.NamespaceName[prefix.Length..], out int version) || version <= 0)
            throw new EtsImportException(EtsError.UnsupportedSchema);

        var parser = new EtsXmlParser(ns, version, options, cancellation);
        if (options.ImportDevices || options.ImportStructure) parser.ReadMaster(masterData);
        ZipEntry? nested = null;
        if (IsProtected(zip))
        {
            if (string.IsNullOrEmpty(password)) throw new EtsImportException(EtsError.PasswordRequired);
            zip.Password = password;
        }

        long processed = 0;
        var last = 0;
        foreach (ZipEntry entry in zip)
        {
            cancellation.ThrowIfCancellationRequested();
            var progress = 5 + (int)(50 * processed++ / zip.Count);
            if (progress != last) options.Progress?.Report(last = progress);
            if (!entry.IsFile) continue;
            if (Nested.IsMatch(entry.Name))
            {
                if (nested != null) throw new EtsImportException(EtsError.MultipleProjects);
                nested = entry;
            }
            else if (options.ImportDevices && Hardware.IsMatch(entry.Name))
                parser.ReadProducts(Xml(zip, entry), entry.Name.Split('/')[0]);
            else if (options.ImportDevices && Catalog.IsMatch(entry.Name))
                parser.ReadCatalog(Xml(zip, entry));
            else if (options.ImportDevices && Application.IsMatch(entry.Name))
            {
                using var data = Extract(zip, entry);
                using var reader = XmlReader.Create(data, ReaderSettings());
                parser.ReadApplications(reader);
            }
            else if (ProjectFile.IsMatch(entry.Name))
                ReadDocument(zip, entry);
        }

        if (nested != null)
        {
            using var data = Extract(zip, nested);
            using var inner = new ZipFile(data) { IsStreamOwner = false };
            inner.Password = version >= 21 ? ProjectPassword(password!) : password;
            foreach (ZipEntry entry in inner)
            {
                cancellation.ThrowIfCancellationRequested();
                if (entry.IsFile && ProjectFile.IsMatch(entry.Name))
                    ReadDocument(inner, entry);
            }
        }
        cancellation.ThrowIfCancellationRequested();
        options.Progress?.Report(60);
        return parser.Resolve();

        void ReadDocument(ZipFile archive, ZipEntry entry)
        {
            var name = ProjectFile.Match(entry.Name).Groups[1].Value;
            if (!name.Equals("project", StringComparison.OrdinalIgnoreCase) && !options.ImportStructure && !options.ImportDevices) return;
            parser.ReadDocument(entry.Name, Xml(archive, entry));
        }
    }

    private static string ProjectPassword(string password)
    {
        var bytes = Rfc2898DeriveBytes.Pbkdf2(Encoding.Unicode.GetBytes(password),
            "21.project.ets.knx.org"u8, 65536, HashAlgorithmName.SHA256, 32);
        return Convert.ToBase64String(bytes);
    }

    private static XmlReaderSettings ReaderSettings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaxEntrySize
    };

    private XElement Xml(ZipFile archive, ZipEntry entry)
    {
        using var data = Extract(archive, entry);
        using var reader = XmlReader.Create(data, ReaderSettings());
        var document = XDocument.Load(reader);
        return document.Root ?? throw new EtsImportException(EtsError.InvalidXml);
    }

    private MemoryStream Extract(ZipFile archive, ZipEntry entry)
    {
        if (entry.Size > MaxEntrySize || entry.Size > remaining)
            throw new EtsImportException(EtsError.LimitExceeded);

        var output = new MemoryStream();
        try
        {
            using var input = archive.GetInputStream(entry);
            var crc = new Crc32();
            var buffer = new byte[65536];
            int count;
            while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                remaining -= count;
                if (remaining < 0 || output.Length + count > MaxEntrySize)
                    throw new EtsImportException(EtsError.LimitExceeded);
                crc.Update(new ArraySegment<byte>(buffer, 0, count));
                output.Write(buffer, 0, count);
            }
            // AES archives can omit the CRC and use an authentication code instead.
            if (output.Length != entry.Size || (entry.AESKeySize == 0 && crc.Value != entry.Crc))
                throw new EtsImportException(EtsError.InvalidArchive);
            output.Position = 0;
            return output;
        }
        catch (Exception ex) when (entry.IsCrypted && ex is SharpZipBaseException or CryptographicException or IOException)
        {
            output.Dispose();
            throw new EtsImportException(EtsError.ProtectedArchive);
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }
}
