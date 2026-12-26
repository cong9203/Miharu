namespace Miharu.Infrastructure.Archives;

/// <summary>
/// Thrown when an archive or archive entry violates path traversal, entry count, or decompression safety limits.
/// </summary>
public sealed class ArchiveSecurityException : Exception
{
    public ArchiveSecurityException(string message)
        : base(message)
    {
    }

    public ArchiveSecurityException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
