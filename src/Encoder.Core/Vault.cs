using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Encoder.Core;

public sealed record VaultEntry(string Path, Guid? Blob, long Length);

public sealed class Vault : IDisposable
{
    private const int ChunkSize = 1024 * 1024;
    private const int TagSize = 16;
    private const int MaxCatalog = 64 * 1024 * 1024;
    private const string Catalog = "catalog.enc";
    private static readonly byte[] Magic = "ENCVLT01"u8.ToArray();
    private readonly string root;
    private readonly byte[] salt;
    private readonly byte[] key;
    private List<VaultEntry> entries;

    private Vault(string root, byte[] salt, byte[] key, List<VaultEntry> entries)
    {
        this.root = root;
        this.salt = salt;
        this.key = key;
        this.entries = entries;
    }

    public IReadOnlyList<VaultEntry> Entries => entries.AsReadOnly();
    public static bool Exists(string root) => File.Exists(Path.Combine(root, Catalog));

    public static Vault Create(string root, string password)
    {
        if (password.Length < 14)
            throw new ArgumentException("Verwende mindestens 14 Zeichen für dein Passwort.");
        if (Directory.Exists(root) || File.Exists(root))
            throw new IOException("An diesem Speicherort gibt es bereits Tresordaten.");

        Directory.CreateDirectory(root);
        var salt = RandomNumberGenerator.GetBytes(32);
        var vault = new Vault(root, salt, Derive(password, salt), []);
        try
        {
            vault.SaveCatalog([]);
            return vault;
        }
        catch
        {
            vault.Dispose();
            Directory.Delete(root, true);
            throw;
        }
    }

    public static Vault Open(string root, string password)
    {
        using var stream = File.OpenRead(Path.Combine(root, Catalog));
        if (stream.Length is < 68 or > MaxCatalog)
            throw new InvalidDataException("Der Tresorindex ist beschädigt.");
        byte[] header = new byte[52];
        stream.ReadExactly(header);
        if (!header.AsSpan(0, 8).SequenceEqual(Magic))
            throw new InvalidDataException("Das Tresorformat wird nicht unterstützt.");

        byte[] salt = header[8..40];
        byte[] key = Derive(password, salt);
        byte[] cipher = new byte[(int)stream.Length - header.Length - TagSize];
        byte[] tag = new byte[TagSize];
        byte[] plain = new byte[cipher.Length];
        try
        {
            stream.ReadExactly(cipher);
            stream.ReadExactly(tag);
            using var aes = new AesGcm(key, TagSize);
            try { aes.Decrypt(header.AsSpan(40), cipher, tag, plain, header); }
            catch (AuthenticationTagMismatchException)
            {
                throw new CryptographicException("Das Passwort ist falsch oder der Tresorindex ist beschädigt.");
            }
            var entries = JsonSerializer.Deserialize<List<VaultEntry>>(plain)
                ?? throw new InvalidDataException("Der Tresorindex ist leer.");
            Validate(entries);
            return new Vault(root, salt, key, entries);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(key);
            throw;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public void Add(IEnumerable<string> paths)
    {
        var next = new List<VaultEntry>(entries);
        var known = new HashSet<string>(next.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
        var created = new List<Guid>();
        try
        {
            foreach (string source in paths)
            {
                string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
                if (Inside(full, root) || Inside(root, full))
                    throw new IOException("Der Tresorordner darf nicht Teil des Imports sein.");
                string name = Path.GetFileName(full);
                if (!ValidName(name))
                    throw new IOException("Wähle statt eines gesamten Laufwerks einzelne Ordner oder Dateien.");
                string destination = UniqueName(name, known);
                Import(full, destination, next, known, created);
            }
            SaveCatalog(next);
        }
        catch
        {
            foreach (Guid blob in created)
                TryDelete(BlobPath(blob));
            throw;
        }
    }

    public string Relocate(VaultEntry entry, string folder, string name)
    {
        if (!entries.Contains(entry))
            throw new IOException("Der ausgewählte Eintrag ist nicht mehr vorhanden.");
        if (!ValidName(name))
            throw new IOException("Der neue Name ist ungültig.");

        if (folder.Length != 0)
        {
            VaultEntry? target = entries.Find(item =>
                item.Blob is null && item.Path.Equals(folder, StringComparison.OrdinalIgnoreCase));
            if (target is null)
                throw new IOException("Der Zielordner ist nicht mehr vorhanden.");
            folder = target.Path;
        }
        if (entry.Blob is null && (folder.Equals(entry.Path, StringComparison.OrdinalIgnoreCase) ||
            folder.StartsWith(entry.Path + "/", StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Ein Ordner kann nicht in sich selbst verschoben werden.");

        string destination = folder.Length == 0 ? name : folder + "/" + name;
        if (destination == entry.Path)
            return destination;

        var moved = Descendants(entry).ToHashSet();
        if (entries.Any(item => !moved.Contains(item) &&
            item.Path.Equals(destination, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Im Zielordner gibt es bereits einen Eintrag mit diesem Namen.");

        var next = entries.Select(item => moved.Contains(item)
            ? item with { Path = destination + item.Path[entry.Path.Length..] }
            : item).ToList();
        Validate(next);
        SaveCatalog(next);
        return destination;
    }

    public void Remove(VaultEntry entry)
    {
        var removed = Descendants(entry).ToHashSet();
        SaveCatalog(entries.Where(item => !removed.Contains(item)).ToList());
        foreach (VaultEntry item in removed)
            if (item.Blob is Guid blob)
                TryDelete(BlobPath(blob));
    }

    public Stream OpenRead(VaultEntry entry, long offset, long count)
    {
        if (entry.Blob is not Guid blob)
            throw new ArgumentException("Wähle eine Datei aus.", nameof(entry));
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (offset > entry.Length || count > entry.Length - offset)
            throw new ArgumentOutOfRangeException(nameof(count));

        using var derived = new FileKey(key, blob);
        return new VaultReadStream(BlobPath(blob), derived.Bytes, entry.Length, offset, count, ChunkSize, TagSize);
    }

    private sealed class FileKey : IDisposable
    {
        internal byte[] Bytes { get; }

        internal FileKey(byte[] key, Guid id) =>
            Bytes = HMACSHA256.HashData(key, Encoding.ASCII.GetBytes("Encoder/blob/v1/" + id.ToString("N")));

        public void Dispose() => CryptographicOperations.ZeroMemory(Bytes);
    }

    public void ReadFile(VaultEntry entry, Stream destination)
    {
        Guid blob = entry.Blob ?? throw new ArgumentException("Wähle eine Datei aus.");
        using var source = File.OpenRead(BlobPath(blob));
        Transfer(source, destination, blob, entry.Length, encrypt: false);
    }

    public void Export(VaultEntry entry, string destination)
    {
        if (Inside(destination, root))
            throw new IOException("Wähle einen Zielordner außerhalb des Tresors.");
        if (entry.Blob is not null)
        {
            WriteNewFile(destination, output => ReadFile(entry, output));
            return;
        }

        string stage = destination + "." + Guid.NewGuid().ToString("N") + ".part";
        Directory.CreateDirectory(stage);
        try
        {
            foreach (VaultEntry item in Descendants(entry).Skip(1).OrderBy(item => item.Path.Length))
            {
                string relative = item.Path[(entry.Path.Length + 1)..];
                string file = Path.Combine(stage, relative.Replace('/', Path.DirectorySeparatorChar));
                if (item.Blob is null)
                    Directory.CreateDirectory(file);
                else
                    WriteNewFile(file, output => ReadFile(item, output));
            }
            Directory.Move(stage, destination);
        }
        finally
        {
            if (Directory.Exists(stage))
                Directory.Delete(stage, true);
        }
    }

    public void Backup(string destination)
    {
        if (Inside(destination, root))
            throw new IOException("Speichere die Sicherung außerhalb des Tresorordners.");
        WriteNewFile(destination, output =>
        {
            using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
            archive.CreateEntryFromFile(Path.Combine(root, Catalog), Catalog, CompressionLevel.NoCompression);
            foreach (VaultEntry entry in entries)
            {
                if (entry.Blob is not Guid blob)
                    continue;
                ReadFile(entry, Stream.Null);
                archive.CreateEntryFromFile(BlobPath(blob), BlobName(blob), CompressionLevel.NoCompression);
            }
        });
    }

    public static void Restore(string root, string backup, string password)
    {
        string stage = root + "." + Guid.NewGuid().ToString("N") + ".part";
        Directory.CreateDirectory(stage);
        try
        {
            using var archive = ZipFile.OpenRead(backup);
            var members = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            foreach (ZipArchiveEntry member in archive.Entries)
                if (!members.TryAdd(member.FullName, member))
                    throw new InvalidDataException("Die Sicherungsdatei enthält doppelte Einträge.");
            Extract(Catalog, MaxCatalog, false);
            using (var vault = Open(stage, password))
            {
                foreach (VaultEntry entry in vault.entries)
                {
                    if (entry.Blob is not Guid blob)
                        continue;
                    long chunks = entry.Length / ChunkSize + (entry.Length % ChunkSize == 0 ? 0 : 1);
                    Extract(BlobName(blob), checked(entry.Length + chunks * TagSize), true);
                    vault.ReadFile(entry, Stream.Null);
                }
            }
            Directory.Move(stage, root);

            void Extract(string name, long size, bool exact)
            {
                if (!members.TryGetValue(name, out ZipArchiveEntry? member) ||
                    member.Length > size || (exact && member.Length != size))
                    throw new InvalidDataException("Die Sicherungsdatei ist unvollständig oder beschädigt.");
                using var input = member.Open();
                using var output = new FileStream(Path.Combine(stage, name), FileMode.CreateNew);
                var buffer = new byte[ChunkSize];
                long remaining = member.Length;
                while (remaining > 0)
                {
                    int count = (int)Math.Min(buffer.Length, remaining);
                    input.ReadExactly(buffer.AsSpan(0, count));
                    output.Write(buffer, 0, count);
                    remaining -= count;
                }
                if (input.ReadByte() != -1)
                    throw new InvalidDataException("Eine Datei in der Sicherung ist größer als angegeben.");
                output.Flush(true);
            }
        }
        finally
        {
            if (Directory.Exists(stage))
                Directory.Delete(stage, true);
        }
    }

    private static byte[] Derive(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, 600_000, HashAlgorithmName.SHA256, 32);

    private IEnumerable<VaultEntry> Descendants(VaultEntry entry)
    {
        yield return entry;
        if (entry.Blob is null)
            foreach (VaultEntry item in entries)
                if (item.Path.StartsWith(entry.Path + "/", StringComparison.OrdinalIgnoreCase))
                    yield return item;
    }

    private static string BlobName(Guid id) => id.ToString("N") + ".enc";
    private string BlobPath(Guid id) => Path.Combine(root, BlobName(id));

    private void SaveCatalog(List<VaultEntry> next)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(next);
        try
        {
            byte[] header = new byte[52];
            if (body.Length > MaxCatalog - header.Length - TagSize)
                throw new IOException("Der Tresor enthält zu viele Einträge.");
            Magic.CopyTo(header, 0);
            salt.CopyTo(header, 8);
            RandomNumberGenerator.Fill(header.AsSpan(40));
            byte[] cipher = new byte[body.Length];
            byte[] tag = new byte[TagSize];
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(header.AsSpan(40), body, cipher, tag, header);
            CommitFile(Path.Combine(root, Catalog), output =>
            {
                output.Write(header);
                output.Write(cipher);
                output.Write(tag);
            }, replace: true);
            entries = next;
        }
        finally { CryptographicOperations.ZeroMemory(body); }
    }

    private void Import(string full, string relative, List<VaultEntry> next,
        HashSet<string> known, List<Guid> created)
    {
        FileAttributes attributes = File.GetAttributes(full);
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Verknüpfungen und eingebundene Ordner können nicht importiert werden.");
        if (!ValidName(Path.GetFileName(full)) || !known.Add(relative))
            throw new IOException("Ein Datei- oder Ordnername kann nicht importiert werden.");
        if (attributes.HasFlag(FileAttributes.Directory))
        {
            next.Add(new VaultEntry(relative, null, 0));
            foreach (string item in Directory.GetFileSystemEntries(full))
                Import(item, relative + "/" + Path.GetFileName(item), next, known, created);
            return;
        }

        using var source = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
        Guid id = Guid.NewGuid();
        long length = source.Length;
        WriteNewFile(BlobPath(id), destination => Transfer(source, destination, id, length, encrypt: true));
        created.Add(id);
        next.Add(new VaultEntry(relative, id, length));
    }

    private void Transfer(Stream source, Stream destination, Guid id, long length, bool encrypt)
    {
        using var fileKey = new FileKey(key, id);
        using var aes = new AesGcm(fileKey.Bytes, TagSize);
        int bufferLength = (int)Math.Min(ChunkSize, length);
        byte[] plain = new byte[bufferLength];
        byte[] cipher = new byte[bufferLength];
        Span<byte> tag = stackalloc byte[TagSize];
        Span<byte> nonce = stackalloc byte[12];
        nonce.Clear();
        Span<byte> associated = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(associated, length);
        try
        {
            long remaining = length;
            for (ulong chunk = 0; remaining > 0; chunk++)
            {
                int count = (int)Math.Min(ChunkSize, remaining);
                BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], chunk);
                if (encrypt)
                {
                    source.ReadExactly(plain.AsSpan(0, count));
                    aes.Encrypt(nonce, plain.AsSpan(0, count), cipher.AsSpan(0, count), tag, associated);
                    destination.Write(cipher.AsSpan(0, count));
                    destination.Write(tag);
                }
                else
                {
                    source.ReadExactly(cipher.AsSpan(0, count));
                    source.ReadExactly(tag);
                    aes.Decrypt(nonce, cipher.AsSpan(0, count), tag, plain.AsSpan(0, count), associated);
                    destination.Write(plain.AsSpan(0, count));
                }
                remaining -= count;
            }
            if (source.ReadByte() != -1)
                throw new IOException("Die Dateigröße stimmt nicht mit dem Tresorindex überein.");
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static void WriteNewFile(string path, Action<FileStream> write) =>
        CommitFile(path, write, replace: false);

    private static void CommitFile(string path, Action<FileStream> write, bool replace)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(output);
                output.Flush(true);
            }
            File.Move(temp, path, replace);
        }
        finally { TryDelete(temp); }
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static bool Inside(string path, string directory)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        return path.Equals(directory, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(Path.EndsInDirectorySeparator(directory) ? directory :
                directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string UniqueName(string original, HashSet<string> known)
    {
        string extension = Path.GetExtension(original);
        string stem = Path.GetFileNameWithoutExtension(original);
        string name = original;
        for (int i = 2; known.Contains(name); i++)
            name = $"{stem} ({i}){extension}";
        return name;
    }

    private static bool ValidName(string name)
    {
        if (string.IsNullOrEmpty(name) || name is "." or ".." || name.EndsWith('.') ||
            name.EndsWith(' ') || name.Any(ch => ch < 32 || "<>:\"/\\|?*".Contains(ch)))
            return false;
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") &&
            !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
              stem.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".Contains(stem[3]));
    }

    private static void Validate(List<VaultEntry> entries)
    {
        var paths = new Dictionary<string, VaultEntry>(StringComparer.OrdinalIgnoreCase);
        var blobs = new HashSet<Guid>();
        foreach (VaultEntry item in entries)
        {
            if (item is null || item.Path is null || !item.Path.Split('/').All(ValidName) ||
                item.Length < 0 || !paths.TryAdd(item.Path, item) ||
                (item.Blob is Guid id ? !blobs.Add(id) : item.Length != 0))
                throw new InvalidDataException("Der Tresorindex enthält ungültige Einträge.");
        }
        foreach (VaultEntry item in entries)
        {
            int slash = item.Path.LastIndexOf('/');
            if (slash >= 0 && (!paths.TryGetValue(item.Path[..slash], out VaultEntry? parent) || parent.Blob is not null))
                throw new InvalidDataException("Im Tresorindex fehlt ein übergeordneter Ordner.");
        }
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(key);
        entries.Clear();
    }
}
