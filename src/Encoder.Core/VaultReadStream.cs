using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Encoder.Core;

internal sealed class VaultReadStream : Stream
{
    private readonly object gate = new();
    private readonly FileStream source;
    private readonly AesGcm aes;
    private readonly long fileLength, offset, count;
    private readonly int chunkSize, tagSize;
    private long position;
    private long cachedChunk = -1;
    private byte[]? plain, cipher;
    private bool disposed;

    internal VaultReadStream(string file, byte[] key, long fileLength, long offset, long count,
        int chunkSize, int tagSize)
    {
        source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        try { aes = new AesGcm(key, tagSize); }
        catch { source.Dispose(); throw; }
        this.fileLength = fileLength;
        this.offset = offset;
        this.count = count;
        this.chunkSize = chunkSize;
        this.tagSize = tagSize;
    }

    public override bool CanRead => !disposed;
    public override bool CanSeek => !disposed;
    public override bool CanWrite => false;
    public override long Length => count;
    public override long Position
    {
        get { lock (gate) return position; }
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count) =>
        Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            int read = 0;
            while (read < buffer.Length && position < count)
            {
                long absolute = offset + position;
                long chunk = absolute / chunkSize;
                int index = (int)(absolute % chunkSize);
                if (cachedChunk != chunk)
                    LoadChunk(chunk);
                int copied = (int)Math.Min(Math.Min(buffer.Length - read, chunkSize - index), count - position);
                plain!.AsSpan(index, copied).CopyTo(buffer[read..]);
                position += copied;
                read += copied;
            }
            if (position == count && plain is not null)
            {
                CryptographicOperations.ZeroMemory(plain);
                plain = cipher = null;
                cachedChunk = -1;
            }
            return read;
        }
    }

    private void LoadChunk(long chunk)
    {
        int length = (int)Math.Min(chunkSize, fileLength - chunk * chunkSize);
        int capacity = (int)Math.Min(chunkSize, fileLength);
        plain ??= new byte[capacity];
        cipher ??= new byte[capacity];
        cachedChunk = -1;
        Span<byte> tag = stackalloc byte[tagSize];
        Span<byte> nonce = stackalloc byte[12];
        nonce.Clear();
        BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], (ulong)chunk);
        Span<byte> associated = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(associated, fileLength);
        source.Position = checked(chunk * ((long)chunkSize + tagSize));
        source.ReadExactly(cipher.AsSpan(0, length));
        source.ReadExactly(tag);
        aes.Decrypt(nonce, cipher.AsSpan(0, length), tag, plain.AsSpan(0, length), associated);
        cachedChunk = chunk;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            long next = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => checked(position + offset),
                SeekOrigin.End => checked(count + offset),
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            if (next < 0)
                throw new IOException("Ungültige Position im Tresorstream.");
            return position = next;
        }
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (gate)
            {
                if (!disposed)
                {
                    disposed = true;
                    if (plain is not null)
                        CryptographicOperations.ZeroMemory(plain);
                    aes.Dispose();
                    source.Dispose();
                }
            }
        }
        base.Dispose(disposing);
    }
}
