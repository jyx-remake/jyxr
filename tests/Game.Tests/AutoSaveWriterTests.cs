using Game.Application;

namespace Game.Tests;

public sealed class AutoSaveWriterTests
{
    [Theory]
    [InlineData(false, false, "after")]
    [InlineData(false, true, "before,after")]
    [InlineData(true, false, "before,after")]
    public void OnlyOrdinaryImmediateCompletionCoalesces(bool noRegret, bool nextTick, string expected)
    {
        var writes = new List<string>();
        var writer = new AutoSaveWriter();
        writer.Schedule("before", () => writes.Add("before"), true, noRegret);
        if (nextTick) writer.DispatchEntrance();
        writer.Schedule("after", () => writes.Add("after"), false, noRegret);
        writer.Flush();
        Assert.Equal(expected, string.Join(",", writes));
    }

    [Fact]
    public void FlushPreservesAnEntranceWithoutCompletionAndCannotResurrectDeletedSave()
    {
        var writer = new AutoSaveWriter();
        var directory = Path.Combine(AppContext.BaseDirectory, "persistence-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "autosave.json");
        try
        {
            void Save(string value) => AtomicTextFile.Write(path, value, path + ".bak");
            writer.Schedule("previous", () => Save("previous"), false, false);
            writer.Schedule("before", () => Save("entry"), true, false);
            writer.Flush();
            Assert.Equal("entry", File.ReadAllText(path));
            Assert.Equal("previous", File.ReadAllText(path + ".bak"));
            File.Delete(path);
            writer.Flush();
            Assert.False(File.Exists(path));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task SlowWriterDoesNotBlockProducerOrAllowOvertaking()
    {
        var writer = new AutoSaveWriter();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var writes = new List<int>();
        writer.Schedule("first", () =>
        {
            started.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            writes.Add(1);
        }, true, true);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            writer.Schedule("last", () => writes.Add(2), false, true);
            Assert.False(writer.TryTakeResult(out _));
        }
        finally
        {
            release.Set();
            writer.Flush();
        }
        Assert.Equal([1, 2], writes);
    }

    [Fact]
    public void FailureIsReportedAndDoesNotPoisonNextSave()
    {
        var writer = new AutoSaveWriter();
        writer.Schedule("failed", () => throw new IOException(), false, false);
        writer.Schedule("retry", () => { }, false, false);
        writer.Flush();
        Assert.True(writer.TryTakeResult(out var first));
        Assert.IsType<IOException>(first.Error);
        Assert.True(writer.TryTakeResult(out var last));
        Assert.Equal("retry", last.Reason);
        Assert.Null(last.Error);
    }
}
