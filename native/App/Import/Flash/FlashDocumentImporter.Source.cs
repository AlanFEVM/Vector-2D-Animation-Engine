using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace VectorAnimationEngine;

internal static partial class FlashDocumentImporter
{
    // The visual bridge needs the same archive compatibility and path validation,
    // but must not apply native feature restrictions (for example TLF namespaces).
    internal static byte[] ReadVisualBridgeDocument(string path)
    {
        using var source = new XflSource(path);
        return source.ReadBytes("DOMDocument.xml", 32L * 1024 * 1024);
    }

    // Entries are read through bounded streams; XML never resolves external resources.
    private sealed class XflSource : IDisposable
    {
        private const long MaximumXmlBytes = 128 * 1024 * 1024;
        private const long MaximumTotalXmlBytes = 384 * 1024 * 1024;
        private readonly string? _root;
        private readonly ZipArchive? _archive;
        private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.Ordinal);
        private readonly string _prefix = "";
        private long _readBytes;
        private readonly byte[] _readBuffer = new byte[81920];

        internal XflSource(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                throw new ArgumentException("Flash import requires an absolute source path.", nameof(path));
            path = Path.GetFullPath(path);
            if (Directory.Exists(path))
            {
                EnsureSafePath(path);
                _root = path;
                return;
            }
            if (!File.Exists(path)) throw new FileNotFoundException("The Flash source does not exist.", path);
            EnsureSafePath(path);
            if (IsZipContainer(path))
            {
                if (new FileInfo(path).Length > 512L * 1024 * 1024)
                    throw new InvalidDataException("The Flash archive exceeds the 512 MiB limit.");
                _archive = new ZipArchive(OpenCompatibleZipStream(path), ZipArchiveMode.Read, leaveOpen: false);
                try
                {
                    if (_archive.Entries.Count > 20_000) throw new InvalidDataException("Too many Flash archive entries.");
                    long expanded = 0;
                    foreach (var entry in _archive.Entries)
                    {
                        var name = SafeRelativePath(entry.FullName.TrimEnd('/'));
                        if ((entry.ExternalAttributes >> 16 & 0xf000) == 0xa000)
                            throw new InvalidDataException("Flash archives cannot contain symbolic links.");
                        expanded = checked(expanded + entry.Length);
                        if (expanded > 512L * 1024 * 1024 || entry.Length > 128L * 1024 * 1024)
                            throw new InvalidDataException("The expanded Flash archive exceeds the size limit.");
                        if (!entry.FullName.EndsWith('/') && !_entries.TryAdd(name, entry))
                            throw new InvalidDataException($"Duplicate Flash archive path: {name}.");
                    }
                    var documents = _entries.Keys.Where(name => name.Equals("DOMDocument.xml", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith("/DOMDocument.xml", StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (documents.Length != 1) throw new InvalidDataException("The Flash archive must contain exactly one DOMDocument.xml.");
                    _prefix = documents[0][..^"DOMDocument.xml".Length];
                    // Root discovery historically accepts case variants. Keep that single
                    // resolved root accessible without folding case for library entries.
                    var canonicalRoot = _prefix + "DOMDocument.xml";
                    if (!string.Equals(documents[0], canonicalRoot, StringComparison.Ordinal))
                        _entries.Add(canonicalRoot, _entries[documents[0]]);
                }
                catch { _archive.Dispose(); throw; }
            }
            else
            {
                if (!Path.GetExtension(path).Equals(".xfl", StringComparison.OrdinalIgnoreCase)
                    && !Path.GetFileName(path).Equals("DOMDocument.xml", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("This is not a ZIP/XFL Flash document. Legacy binary FLA requires conversion to XFL.");
                _root = Path.GetDirectoryName(path)!;
                EnsureSafePath(_root);
            }
        }

        internal XElement ReadXml(string relativePath, bool animationOnly)
        {
            try { return ReadXmlCore(relativePath, animationOnly); }
            catch (XmlException exception) { throw new InvalidDataException($"Invalid XFL XML [{relativePath}]: {exception.Message}", exception); }
        }

        internal string ReadLegacyConversionReport()
        {
            const string report = "conversion-report.txt";
            if (!HasEntry(report)) throw new InvalidDataException("The JPEXS output is missing its conversion report.");
            using var stream = Open(report);
            using var reader = new StreamReader(stream);
            const int maximumCharacters = 16 * 1024;
            var buffer = new char[maximumCharacters + 1];
            var read = reader.ReadBlock(buffer, 0, buffer.Length);
            if (read == 0) throw new InvalidDataException("The JPEXS conversion report is empty.");
            return read <= maximumCharacters
                ? new string(buffer, 0, read)
                : new string(buffer, 0, maximumCharacters) + "\r\n"
                    + UiLocalization.T("The conversion report has been truncated.");
        }

        internal byte[] ReadBytes(string relativePath, long maximumBytes)
        {
            relativePath = SafeRelativePath(relativePath);
            using var stream = Open(relativePath);
            using var bytes = new MemoryStream();
            var buffer = _readBuffer;
            int count;
            while ((count = stream.Read(buffer, 0, buffer.Length)) != 0)
            {
                if (bytes.Length + count > maximumBytes)
                    throw new InvalidDataException($"XFL binary entry exceeds the size limit: {relativePath}.");
                bytes.Write(buffer, 0, count);
            }
            return bytes.ToArray();
        }

        internal bool HasEntry(string relativePath)
        {
            relativePath = SafeRelativePath(relativePath);
            if (_archive is not null) return _entries.ContainsKey(_prefix + relativePath);
            ValidateDiskRelativePath(relativePath);
            var path = Path.Combine(_root!, relativePath.Replace('/', Path.DirectorySeparatorChar));
            EnsureSafePath(path);
            return File.Exists(path);
        }

        private XElement ReadXmlCore(string relativePath, bool animationOnly)
        {
            relativePath = SafeRelativePath(relativePath);
            using var stream = Open(relativePath);
            using var bytes = new MemoryStream();
            var buffer = _readBuffer;
            int count;
            while ((count = stream.Read(buffer, 0, buffer.Length)) != 0)
            {
                if (bytes.Length + count > MaximumXmlBytes || _readBytes + count > MaximumTotalXmlBytes)
                    throw new InvalidDataException($"XFL XML size limit exceeded: {relativePath}.");
                bytes.Write(buffer, 0, count);
                _readBytes += count;
            }
            bytes.Position = 0;
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaximumXmlBytes,
                IgnoreComments = true
            };
            using var input = XmlReader.Create(bytes, settings);
            using var reader = new BoundedXmlReader(input, relativePath);
            // An all-whitespace <characters> node can be an authored text run.
            var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
            if (root.Name.NamespaceName is not ("" or "http://ns.adobe.com/xfl/2008/"))
                throw new InvalidDataException($"Unknown XFL namespace in {relativePath}.");
            if (root.Descendants().Any(node => node.Name.Namespace != root.Name.Namespace
                && !(animationOnly && IsTextFlowNode(node, root.Name.Namespace))))
                throw new InvalidDataException($"Mixed XML namespaces in {relativePath}.");
            return root;
        }

        // Check every reader event, including end elements, before LINQ to XML
        // allocates the corresponding node. No second parse or post-load walk.
        private sealed class BoundedXmlReader(XmlReader input, string path) : XmlReader
        {
            private int _nodes;
            public override bool Read()
            {
                if (!input.Read()) return false;
                if (input.Depth > 128) throw new InvalidDataException($"XFL XML nesting limit exceeded: {path}.");
                if (++_nodes > 4_000_000) throw new InvalidDataException($"XFL XML node count limit exceeded: {path}.");
                return true;
            }

            public override XmlNodeType NodeType => input.NodeType;
            public override string LocalName => input.LocalName;
            public override string NamespaceURI => input.NamespaceURI;
            public override string Prefix => input.Prefix;
            public override string Value => input.Value;
            public override int Depth => input.Depth;
            public override string BaseURI => input.BaseURI;
            public override bool IsEmptyElement => input.IsEmptyElement;
            public override int AttributeCount => input.AttributeCount;
            public override string? GetAttribute(string name) => input.GetAttribute(name);
            public override string? GetAttribute(string name, string? ns) => input.GetAttribute(name, ns);
            public override string GetAttribute(int i) => input.GetAttribute(i);
            public override bool MoveToAttribute(string name) => input.MoveToAttribute(name);
            public override bool MoveToAttribute(string name, string? ns) => input.MoveToAttribute(name, ns);
            public override bool MoveToFirstAttribute() => input.MoveToFirstAttribute();
            public override bool MoveToNextAttribute() => input.MoveToNextAttribute();
            public override bool MoveToElement() => input.MoveToElement();
            public override bool ReadAttributeValue() => input.ReadAttributeValue();
            public override bool EOF => input.EOF;
            public override ReadState ReadState => input.ReadState;
            public override XmlNameTable NameTable => input.NameTable;
            public override string? LookupNamespace(string prefix) => input.LookupNamespace(prefix);
            public override void ResolveEntity() => input.ResolveEntity();
        }

        private Stream Open(string relativePath)
        {
            if (_archive is not null)
            {
                if (!_entries.TryGetValue(_prefix + relativePath, out var entry))
                    throw new InvalidDataException($"Missing XFL entry: {relativePath}.");
                if (entry.Length > MaximumXmlBytes) throw new InvalidDataException($"XFL entry too large: {relativePath}.");
                return entry.Open();
            }
            ValidateDiskRelativePath(relativePath);
            var path = Path.GetFullPath(Path.Combine(_root!, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(_root!.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("XFL paths must stay inside the source directory.");
            EnsureSafePath(path);
            if (!File.Exists(path)) throw new InvalidDataException($"Missing XFL file: {relativePath}.");
            if (new FileInfo(path).Length > MaximumXmlBytes) throw new InvalidDataException($"XFL file too large: {relativePath}.");
            return File.OpenRead(path);
        }

        private static void EnsureSafePath(string path)
        {
            for (var current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
                if ((File.Exists(current) || Directory.Exists(current))
                    && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("XFL source paths cannot cross a reparse point.");
        }

        internal static string SafeRelativePath(string path)
        {
            path = path.Replace('\\', '/');
            if (path.Length is 0 or > 1024 || path.StartsWith('/') || path.Contains(':') || path.Contains('\0')
                || path.Split('/').Any(part => part is "" or "." or ".."))
                throw new InvalidDataException($"Unsafe XFL relative path: {path}.");
            return path;
        }

        private static void ValidateDiskRelativePath(string path)
        {
            // ZIP names are exact logical keys and may contain legacy control characters.
            // Reject those characters when resolving actual Windows file paths.
            if (path.Any(char.IsControl)
                || path.Split('/').Any(part => part.EndsWith(' ') || part.EndsWith('.')))
                throw new InvalidDataException($"Unsafe XFL disk relative path: {path}.");
        }

        public void Dispose() => _archive?.Dispose();
    }

    internal static bool IsZipContainer(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[4];
        return stream.Read(header) == 4 && header[0] == 0x50 && header[1] == 0x4b
            && ((header[2] == 3 && header[3] == 4) || (header[2] == 5 && header[3] == 6));
    }
}
