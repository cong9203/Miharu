using System.Buffers.Binary;
using System.IO.Pipes;
using Miharu.Infrastructure.Platform;
using Xunit;

namespace Miharu.Infrastructure.Tests;

public sealed class SingleInstanceIpcProtocolTests
{
    [Theory]
    [MemberData(nameof(ValidArgumentBatches))]
    public async Task RoundTrip_MemoryStream_PreservesArguments(string[] args)
    {
        using var stream = new MemoryStream();
        await SingleInstanceIpcProtocol.WriteRequestAsync(stream, args, TestContext.Current.CancellationToken);
        stream.Position = 0;

        IReadOnlyList<string> decoded = await SingleInstanceIpcProtocol.ReadRequestAsync(stream, TestContext.Current.CancellationToken);
        Assert.Equal(args, decoded);
    }

    [Fact]
    public async Task AckFrame_RoundTripsServerProcessId()
    {
        using var stream = new MemoryStream();
        await SingleInstanceIpcProtocol.WriteAckAsync(stream, 42424, TestContext.Current.CancellationToken);
        stream.Position = 0;

        int pid = await SingleInstanceIpcProtocol.ReadAckAsync(stream, TestContext.Current.CancellationToken);
        Assert.Equal(42424, pid);
    }

    [Fact]
    public async Task ReadRequestAsync_RejectsInvalidVersion()
    {
        byte[] bad = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(0, 4), 99);
        BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(4, 4), 0);

        using var stream = new MemoryStream(bad);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            SingleInstanceIpcProtocol.ReadRequestAsync(stream, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task WriteAndRead_RejectsExcessiveArgumentCount()
    {
        string[] tooMany = Enumerable.Range(0, SingleInstanceIpcProtocol.MaxArguments + 1)
            .Select(i => $"arg-{i}")
            .ToArray();

        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            SingleInstanceIpcProtocol.WriteRequestAsync(stream, tooMany, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task LoopbackNamedPipe_RoundTripsUnicodePathsAndAck()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string pipeName = $"Miharu.Ipc.Test.{Guid.NewGuid():N}";
        string[] payload = [@"C:\Manga\日本語 タイトル\Vol 01.cbz", "https://mangadex.org/title/test"];

        using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        using var client = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        Task acceptTask = server.WaitForConnectionAsync(TestContext.Current.CancellationToken);
        await client.ConnectAsync(2000, TestContext.Current.CancellationToken);
        await acceptTask;

        Task writeTask = SingleInstanceIpcProtocol.WriteRequestAsync(client, payload, TestContext.Current.CancellationToken);
        IReadOnlyList<string> received = await SingleInstanceIpcProtocol.ReadRequestAsync(server, TestContext.Current.CancellationToken);
        await writeTask;

        Task ackWriteTask = SingleInstanceIpcProtocol.WriteAckAsync(server, 12345, TestContext.Current.CancellationToken);
        int ackPid = await SingleInstanceIpcProtocol.ReadAckAsync(client, TestContext.Current.CancellationToken);
        await ackWriteTask;

        Assert.Equal(payload, received);
        Assert.Equal(12345, ackPid);
    }

    [Fact]
    public async Task ReadRequestAsync_RejectsOversizedSingleArgumentAndTruncatedFrames()
    {
        byte[] oversize = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(oversize.AsSpan(0, 4), SingleInstanceIpcProtocol.ProtocolVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(oversize.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(oversize.AsSpan(8, 4), (uint)(SingleInstanceIpcProtocol.MaxArgumentBytes + 1));

        using (var oversizeStream = new MemoryStream(oversize))
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                SingleInstanceIpcProtocol.ReadRequestAsync(oversizeStream, TestContext.Current.CancellationToken));
        }

        byte[] truncatedHeader = [0x01, 0x00, 0x00];
        using (var truncatedStream = new MemoryStream(truncatedHeader))
        {
            await Assert.ThrowsAnyAsync<IOException>(() =>
                SingleInstanceIpcProtocol.ReadRequestAsync(truncatedStream, TestContext.Current.CancellationToken));
        }

        byte[] truncatedAck = [0x01, 0x02];
        using (var ackStream = new MemoryStream(truncatedAck))
        {
            await Assert.ThrowsAnyAsync<IOException>(() =>
                SingleInstanceIpcProtocol.ReadAckAsync(ackStream, TestContext.Current.CancellationToken));
        }
    }

    public static TheoryData<string[]> ValidArgumentBatches =>
        new()
        {
            Array.Empty<string>(),
            new[] { @"C:\Manga\Single File.cbz" },
            new[] { @"C:\Manga\日本語\Volume 01.pdf", "https://www.pixiv.net/artworks/123456", "" }
        };
}
