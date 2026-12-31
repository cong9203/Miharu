using System.Buffers.Binary;
using System.Text;

namespace Miharu.Infrastructure.Platform;

/// <summary>
/// Zero-reflection binary UTF-8 framing protocol for Miharu single-instance Named Pipe IPC.
/// Request frame: <c>[uint32 LE version=1][uint32 LE argCount]([uint32 LE byteLen][UTF-8 bytes])*</c>.
/// Response ACK frame: <c>[byte 0x01][int32 LE serverProcessId]</c>.
/// </summary>
public static class SingleInstanceIpcProtocol
{
    public const uint ProtocolVersion = 1;
    public const byte AckByte = 0x01;
    public const int MaxArguments = 32;
    public const int MaxArgumentBytes = 4096;
    public const int MaxTotalPayloadBytes = 65536;

    /// <summary>
    /// Writes a length-prefixed argument request frame to <paramref name="stream"/>.
    /// </summary>
    public static async Task WriteRequestAsync(
        Stream stream,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count > MaxArguments)
        {
            throw new InvalidDataException($"IPC argument count {args.Count} exceeds maximum {MaxArguments}.");
        }

        byte[][] encodedArgs = new byte[args.Count][];
        long totalBytes = 8; // version + count
        for (int i = 0; i < args.Count; i++)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(args[i] ?? string.Empty);
            if (utf8.Length > MaxArgumentBytes)
            {
                throw new InvalidDataException($"IPC argument {i} exceeds maximum length {MaxArgumentBytes} bytes.");
            }

            encodedArgs[i] = utf8;
            totalBytes += 4L + utf8.Length;
            if (totalBytes > MaxTotalPayloadBytes)
            {
                throw new InvalidDataException($"IPC payload exceeds maximum size {MaxTotalPayloadBytes} bytes.");
            }
        }

        byte[] buffer = new byte[(int)totalBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(0, 4), ProtocolVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4, 4), (uint)encodedArgs.Length);

        int offset = 8;
        foreach (byte[] utf8 in encodedArgs)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset, 4), (uint)utf8.Length);
            offset += 4;
            utf8.CopyTo(buffer, offset);
            offset += utf8.Length;
        }

        await stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads and validates a length-prefixed argument request frame from <paramref name="stream"/>.
    /// </summary>
    public static async Task<IReadOnlyList<string>> ReadRequestAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] header = new byte[8];
        await ReadExactAsync(stream, header, cancellationToken).ConfigureAwait(false);

        uint version = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0, 4));
        if (version != ProtocolVersion)
        {
            throw new InvalidDataException($"Unsupported IPC protocol version: {version}.");
        }

        uint argCount = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
        if (argCount > MaxArguments)
        {
            throw new InvalidDataException($"IPC argument count {argCount} exceeds maximum {MaxArguments}.");
        }

        if (argCount == 0)
        {
            return [];
        }

        var args = new string[argCount];
        byte[] lengthBuffer = new byte[4];
        long totalBytes = 8;

        for (uint i = 0; i < argCount; i++)
        {
            await ReadExactAsync(stream, lengthBuffer, cancellationToken).ConfigureAwait(false);
            uint byteLen = BinaryPrimitives.ReadUInt32LittleEndian(lengthBuffer);
            if (byteLen > MaxArgumentBytes)
            {
                throw new InvalidDataException($"IPC argument {i} length {byteLen} exceeds maximum {MaxArgumentBytes} bytes.");
            }

            totalBytes += 4L + byteLen;
            if (totalBytes > MaxTotalPayloadBytes)
            {
                throw new InvalidDataException($"IPC payload exceeds maximum size {MaxTotalPayloadBytes} bytes.");
            }

            if (byteLen == 0)
            {
                args[i] = string.Empty;
                continue;
            }

            byte[] argBytes = new byte[byteLen];
            await ReadExactAsync(stream, argBytes, cancellationToken).ConfigureAwait(false);
            args[i] = Encoding.UTF8.GetString(argBytes);
        }

        return args;
    }

    /// <summary>
    /// Writes a 5-byte acknowledgment frame containing the primary server process ID.
    /// </summary>
    public static async Task WriteAckAsync(
        Stream stream,
        int serverProcessId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] ack = new byte[5];
        ack[0] = AckByte;
        BinaryPrimitives.WriteInt32LittleEndian(ack.AsSpan(1, 4), serverProcessId);

        await stream.WriteAsync(ack, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads and validates a 5-byte acknowledgment frame, returning the server process ID.
    /// </summary>
    public static async Task<int> ReadAckAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        byte[] ack = new byte[5];
        await ReadExactAsync(stream, ack, cancellationToken).ConfigureAwait(false);

        if (ack[0] != AckByte)
        {
            throw new InvalidDataException($"Invalid IPC ACK byte: 0x{ack[0]:X2}.");
        }

        return BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(1, 4));
    }

    private static async Task ReadExactAsync(
        Stream stream,
        byte[] buffer,
        CancellationToken cancellationToken)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(totalRead), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("Unexpected end of IPC stream.");
            }

            totalRead += read;
        }
    }
}
