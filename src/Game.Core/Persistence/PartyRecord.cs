namespace Game.Core.Persistence;

public sealed record PartyRecord(
    IReadOnlyList<string> MemberIds,
    IReadOnlyList<string> FollowerIds,
    IReadOnlyList<string> ReserveIds)
{
    public IReadOnlyList<string> DepartedMemberIds { get; init; } = [];
    public IReadOnlyList<string> DepartedFollowerIds { get; init; } = [];
}
