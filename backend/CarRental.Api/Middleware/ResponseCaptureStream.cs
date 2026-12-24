namespace CarRental.Api.Middleware;

/// <summary>
/// Przepuszcza odpowiedź do klienta bez zmian i odkłada na bok jej początek dla audytu.
/// Duże odpowiedzi (np. załączniki) nie trafiają do pamięci, zostaje tylko ich rozmiar.
/// </summary>
internal sealed class ResponseCaptureStream(Stream inner, int limit) : Stream
{
    private readonly MemoryStream _captured = new();

    /// <summary>Ile bajtów wysłaliśmy.</summary>
    public long TotalBytes { get; private set; }

    /// <summary>Cała treść albo null, gdy jest większa niż limit.</summary>
    public byte[]? CapturedOrNull() => TotalBytes <= limit ? _captured.ToArray() : null;

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush() => inner.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        Capture(buffer);
        inner.Write(buffer);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Capture(buffer.Span);
        return inner.WriteAsync(buffer, cancellationToken);
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    // Strumienia inner nie zamykamy, należy do serwera
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _captured.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Capture(ReadOnlySpan<byte> buffer)
    {
        TotalBytes += buffer.Length;
        if (TotalBytes <= limit)
        {
            _captured.Write(buffer);
        }
    }
}
