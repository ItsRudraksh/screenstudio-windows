using System.Buffers;

namespace ScreenStudio.Core.Export;

internal sealed class ExportOwnedBuffer : IDisposable
{
    private byte[]? _buffer;

    private ExportOwnedBuffer(byte[] buffer, int length)
    {
        _buffer = buffer;
        Length = length;
    }

    public int Length { get; }

    public byte[] Buffer
        => _buffer ?? throw new ObjectDisposedException(nameof(ExportOwnedBuffer));

    public Span<byte> Span => Buffer.AsSpan(0, Length);

    public static ExportOwnedBuffer Rent(int length)
    {
        if (length <= 0)
            throw new ArgumentOutOfRangeException(nameof(length));

        byte[] buffer = ArrayPool<byte>.Shared.Rent(length);
        return new ExportOwnedBuffer(buffer, length);
    }

    public void CopyFrom(ReadOnlySpan<byte> source)
    {
        if (source.Length > Length)
            throw new ArgumentOutOfRangeException(nameof(source));

        source.CopyTo(Span);
    }

    public void Dispose()
    {
        byte[]? buffer = _buffer;
        if (buffer is null)
            return;

        _buffer = null;
        ArrayPool<byte>.Shared.Return(buffer, clearArray: false);
    }
}
