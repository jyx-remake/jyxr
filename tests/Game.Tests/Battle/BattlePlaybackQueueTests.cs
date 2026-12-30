using Game.Core.Model;
using Game.Presentation.Battle;

namespace Game.Tests.Battle;

public sealed class BattlePlaybackQueueTests
{
    [Fact]
    public async Task IndependentFightCanFinishWhileTargetAndCrossingMovementWait()
    {
        var queue = new BattlePlaybackQueue();
        var finish = new TaskCompletionSource();
        var order = new List<string>();
        var cell = new GridPosition(2, 1);
        queue.Schedule("a", ["b"], [cell], _ => finish.Task, default);
        queue.Schedule("b", [], [], _ => Record("counter"), default);
        queue.Schedule("c", [], [cell], async contact =>
        {
            await contact;
            await Record("cross");
        }, default);
        queue.Schedule("d", ["e"], [], _ => Record("other"), default);
        Assert.Equal(["other"], order);
        Assert.True(queue.IsBusy("b"));
        Assert.False(queue.IsBusy("e"));
        var drain = queue.DrainAsync();
        Assert.False(drain.IsCompleted);
        finish.SetResult();
        await drain;
        Assert.Contains("counter", order);
        Assert.Contains("cross", order);
        Assert.False(queue.IsBusy("b"));

        Task Record(string name)
        {
            order.Add(name);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task SurroundingAttackersCanPrepareTogetherButHitInOrder()
    {
        var queue = new BattlePlaybackQueue();
        var finish = new TaskCompletionSource();
        var events = new List<string>();
        queue.Schedule("a", ["target"], [], _ => finish.Task, default);
        foreach (var id in new[] { "b", "c" })
            queue.Schedule(id, ["target"], [], async contact =>
            {
                events.Add(id);
                await contact;
                events.Add(id + "-hit");
            }, default);
        Assert.Equal(["b", "c"], events);
        finish.SetResult();
        await queue.DrainAsync();
        Assert.Equal(["b", "c", "b-hit", "c-hit"], events);
    }

    [Fact]
    public async Task CancellationStopsQueuedCastAndReleasesWaiters()
    {
        using var stop = new CancellationTokenSource();
        var queue = new BattlePlaybackQueue();
        var move = new TaskCompletionSource();
        var cast = false;
        queue.Schedule("a", [], [], _ => move.Task, stop.Token);
        queue.Schedule("a", [], [], _ =>
        {
            cast = true;
            return Task.CompletedTask;
        }, stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(queue.DrainAsync);
        Assert.False(cast);
        Assert.False(queue.IsBusy("a"));
    }

    [Fact]
    public async Task CapacityLimitsLookaheadAndSurfacesAnimationFailures()
    {
        var queue = new BattlePlaybackQueue();
        var finish = new TaskCompletionSource();
        for (var i = 0; i < 8; i++)
            queue.Schedule(i.ToString(), [], [], _ => finish.Task, default);
        var capacity = queue.WaitForTurnAsync("next");
        Assert.False(capacity.IsCompleted);
        finish.SetResult();
        await capacity;
        await queue.DrainAsync();
        queue.Schedule("a", [], [], _ => throw new InvalidOperationException(), default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.WaitForTurnAsync("next"));
    }

    [Fact]
    public async Task OnlyPreviousAttackerHasToWaitBeforePlanningAnotherTurn()
    {
        var queue = new BattlePlaybackQueue();
        var finish = new TaskCompletionSource();
        queue.Schedule("a", ["b"], [], _ => finish.Task, default);
        Assert.True(queue.WaitForTurnAsync("b").IsCompletedSuccessfully);
        var next = queue.WaitForTurnAsync("a");
        Assert.False(next.IsCompleted);
        finish.SetResult();
        await next;
        Assert.False(queue.IsBusy("a"));
    }

    [Fact]
    public void GaugeSpacingStaggersSimultaneousTurnsAndCapsIdleTime()
    {
        Assert.True(BattlePlaybackQueue.Spacing(0) > 0);
        Assert.True(BattlePlaybackQueue.Spacing(0) < BattlePlaybackQueue.Spacing(10));
        Assert.Equal(.32, BattlePlaybackQueue.Spacing(100000));
    }
}
