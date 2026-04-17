using ScreenStudio.Core.Export;

namespace ScreenStudio.Core.Tests;

public sealed class ExportPipelineStageQueueTests
{
    [Fact]
    public async Task DisposePendingItems_DisposesUnreadPackets()
    {
        var queue = new ExportPipelineStageQueue<TestPacket>(capacity: 2);
        var first = new TestPacket();
        var second = new TestPacket();

        await queue.WriteAsync(first, CancellationToken.None);
        await queue.WriteAsync(second, CancellationToken.None);
        queue.Complete();

        queue.DisposePendingItems();

        Assert.True(first.Disposed);
        Assert.True(second.Disposed);
    }

    private sealed class TestPacket : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose()
            => Disposed = true;
    }
}
