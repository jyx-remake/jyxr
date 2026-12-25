using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

public sealed class StoryTimeKeyExpirationService
{
    private readonly GameSession _session;

    public StoryTimeKeyExpirationService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    public IReadOnlyList<ExpiredStoryTimeKey> CheckExpired()
    {
        var clock = _session.State.Clock;
        var expired = _session.State.Story.TimeKeys.Values
            .Where(timeKey => clock.SlotsUntil(timeKey.DeadlineAt) < 0)
            .OrderBy(timeKey => clock.SlotsUntil(timeKey.DeadlineAt))
            .ThenBy(static timeKey => timeKey.Key, StringComparer.Ordinal)
            .ToArray();
        if (expired.Length == 0)
        {
            return [];
        }

        var results = new List<ExpiredStoryTimeKey>(expired.Length);
        foreach (var timeKey in expired)
        {
            if (!string.IsNullOrWhiteSpace(timeKey.TargetStoryId))
            {
                results.Add(new ExpiredStoryTimeKey(_session.State, timeKey));
            }
            else
            {
                _session.State.Story.RemoveTimeKey(timeKey.Key);
            }
        }

        if (results.Count != expired.Length) _session.Events.Publish(new StoryStateChangedEvent());
        return results;
    }

    public async Task<bool> ExecuteAsync(ExpiredStoryTimeKey expired, CancellationToken cancellationToken = default)
    {
        if (!ReferenceEquals(expired.State, _session.State) ||
            !_session.State.Story.TimeKeys.TryGetValue(expired.TimeKey.Key, out var current) ||
            !ReferenceEquals(current, expired.TimeKey))
        {
            return false;
        }

        using var execution = _session.Execution.Begin($"timed story '{current.TargetStoryId}'", cancellationToken);
        _session.State.Story.RemoveTimeKey(current.Key);
        _session.Events.Publish(new StoryStateChangedEvent());
        var outcome = await _session.StoryService.ExecuteAsync(current.TargetStoryId, cancellationToken: execution.Token);
        execution.Complete();
        return outcome == StoryOutcome.Completed &&
            _session.MapService.ReturnToMap(expired.State, $"timed story '{current.TargetStoryId}' completed");
    }

}

public sealed record ExpiredStoryTimeKey(GameState State, StoryTimeKeyState TimeKey);
