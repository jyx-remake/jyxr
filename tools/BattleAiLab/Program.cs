using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Engine;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Serialization;

if (args is ["--help"] || args.Length > 2)
{
    Console.WriteLine("dotnet run --project tools/BattleAiLab -- [场景.json] [输出目录]");
    return;
}

var json = new JsonSerializerOptions(GameJson.Default)
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
};
var scenario = JsonSerializer.Deserialize<Scenario>(
    File.ReadAllText(args.ElementAtOrDefault(0) ?? "tools/BattleAiLab/scenario.json"), json)
    ?? throw new InvalidDataException("缺少场景");
if (scenario.TraceTeam is not (1 or 2) || scenario.TeamSize is < 1 or > 4 || scenario.Pairs < 1 || scenario.ActionLimit < 1 ||
    scenario.TraceOptions < 1 || scenario.Profiles.Length == 0 || scenario.Mods.Length == 0)
    throw new InvalidDataException("traceTeam 为 1 或 2，每队 1–4 人，场数、行动上限、候选数须为正数，至少指定一个 MOD 和一种风格。");
var output = args.ElementAtOrDefault(1) ?? "artifacts/battle-ai";
var content = new JsonContentLoader().LoadFromMods(scenario.Mods.Select((path, i) =>
    new ModContentInput(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), path, i == 0)).ToArray());
var fighter = scenario.CharacterId is { } id && scenario.Fighter is null ? content.GetCharacter(id)
    : scenario.CharacterId is null && scenario.Fighter is { } custom ? custom
    : throw new InvalidDataException("请在 characterId 和 fighter 之间选择一个。");
fighter.Resolve(content);
var opponent = content.GetBattleAiProfile(scenario.Opponent);
var reports = new List<Report>();
foreach (var name in scenario.Profiles)
{
    var style = content.GetBattleAiProfile(name);
    var report = new Report(style);
    for (var pair = 0; pair < scenario.Pairs; pair++)
    {
        var seed = checked(scenario.Seed + pair);
        Play(report, seed, 1, pair == 0 && scenario.TraceTeam == 1);
        Play(report, seed, 2, pair == 0 && scenario.TraceTeam == 2);
    }
    reports.Add(report);
    Console.WriteLine($"{name}  胜 {report.Wins} 负 {report.Losses} 平 {report.Draws} 超限 {report.Timeouts}  " +
        $"平均距离 {report.MeanDistance:F2}  " + string.Join("  ", report.Skills.Select(kv => $"{kv.Key} {kv.Value}")));
}
Directory.CreateDirectory(output);
var data = JsonSerializer.Serialize(new { scenario, reports }, json);
File.WriteAllText(Path.Combine(output, "results.json"), data);
var page = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "report.html"));
File.WriteAllText(Path.Combine(output, "index.html"), page.Replace("/*DATA*/", data.Replace("<", @"\u003c")));
Console.WriteLine(Path.GetFullPath(Path.Combine(output, "index.html")));

void Play(Report report, int seed, int testTeam, bool trace)
{
    var random = new DeterministicRandomService(seed);
    var engine = new BattleEngine(new BattleDamageCalculator(random), random: random,
        buffResolver: content.GetBuff, legendSkillsProvider: content.GetLegendSkillsFor,
        battleExperienceEligibilityResolver: _ => false);
    var agent = new BasicEnemyBattleAgent(new BattleTurnCandidateGenerator(engine), new BattleAiPolicyResolver(_ => 10));
    var units = new List<BattleUnit>();
    var equipment = new EquipmentInstanceFactory();
    for (var team = 1; team <= 2; team++)
    for (var i = 0; i < scenario.TeamSize; i++)
    {
        var key = $"{(team == 1 ? 'A' : 'B')}{i + 1}";
        var character = CharacterMapper.CreateInitial(key, fighter, equipment);
        var pos = new GridPosition(team == 1 ? 2 : 8, i);
        units.Add(new BattleUnit(key, character, team, pos, team == 1 ? BattleFacing.Right : BattleFacing.Left)
        {
            BattleStyle = team == testTeam ? report.Style : opponent
        });
    }
    var state = new BattleState(new BattleGrid(11, 4), units);
    var turn = 0;
    Require(engine.StartBattle(state));
    while (BattleOutcomeEvaluator.Evaluate(state).Kind == BattleOutcomeKind.Ongoing && turn < scenario.ActionLimit)
    {
        var actor = Require(engine.AdvanceUntilNextAction(state));
        if (BattleOutcomeEvaluator.Evaluate(state).Kind != BattleOutcomeKind.Ongoing) break;
        turn++;
        var options = trace ? agent.Explain(state, actor.Id) : null;
        var plan = options?[0].Candidate.Plan ?? agent.Decide(state, actor.Id);
        if (options is not null)
        {
            // Show distinct skill choices before filling remaining rows with alternate positions.
            var rows = options.DistinctBy(o => o.Candidate.Plan.MainAction.SkillId)
                .Concat(options).DistinctBy(o => o.Candidate.Plan).Take(scenario.TraceOptions)
                .OrderByDescending(o => o.Score.Total)
                .Select(o => new { o.Candidate.Plan, o.Score, o.Candidate.Preference,
                    o.Candidate.Evaluation, targets = o.Candidate.Targets?.Select(t => t.Id).ToArray() }).ToArray();
            var blocked = BattleSkillCatalog.CollectSelectableSkills(actor)
                .Select(s => engine.EvaluateSkillAvailability(state, actor.Id, s)).Where(a => !a.IsAvailable)
                .Select(a => new { a.Skill.Id, a.Status, a.RemainingCooldown, a.MpCost, a.Skill.RageCost }).ToArray();
            report.Trace.Add(new { turn, state.Tick, actor = actor.Id, style = actor.EffectiveStyle.Id, blocked,
                board = units.Where(t => t.IsAlive).Select(t => new { t.Id, t.Position, t.Hp, t.Mp, t.Rage }).ToArray(),
                candidates = options.Count, rows });
        }
        if (actor.Team == testTeam)
        {
            var skill = plan.MainAction.SkillId ?? "休息";
            report.Skills[skill] = report.Skills.GetValueOrDefault(skill) + 1;
            report.Distance += units.Where(t => t.IsAlive && t.Team != testTeam)
                .Min(t => plan.MoveDestination.ManhattanDistanceTo(t.Position));
            report.Actions++;
            if (actor.Position != plan.MoveDestination) report.Moves++;
        }
        if (plan.MoveDestination != actor.Position)
            Require(engine.MoveTo(state, actor.Id, plan.MoveDestination));
        if (plan.MainAction.SkillId is { } ability)
        {
            var skill = BattleSkillCatalog.CollectSelectableSkills(actor).Single(s => s.Id == ability);
            Require(engine.CastSkill(state, actor.Id, skill, plan.MainAction.TargetPosition!.Value));
        }
        else Require(engine.Rest(state, actor.Id));
    }
    var outcome = BattleOutcomeEvaluator.Evaluate(state);
    if (outcome.Kind == BattleOutcomeKind.Ongoing) report.Timeouts++;
    else if (outcome.Kind == BattleOutcomeKind.Draw) report.Draws++;
    else if (outcome.WinningTeam == testTeam) report.Wins++;
    else report.Losses++;
    report.Games.Add(new { seed, testTeam, turn, outcome });

    T Require<T>(BattleCommandResult<T> result) where T : class =>
        result.Success && result.Value is { } value ? value :
            throw new InvalidOperationException($"{report.Style.Id} seed={seed} team={testTeam} turn={turn}: {result.Failure}");
}

record Scenario(string[] Mods, string[] Profiles, string Opponent, int Seed, int Pairs, int ActionLimit,
    int TeamSize, int TraceOptions, CharacterDefinition? Fighter = null, string? CharacterId = null, int TraceTeam = 1);

sealed class Report(BattleAiProfile style)
{
    public BattleAiProfile Style { get; } = style;
    public int Wins { get; set; }
    public int Losses { get; set; }
    public int Draws { get; set; }
    public int Timeouts { get; set; }
    public int Actions { get; set; }
    public int Moves { get; set; }
    public int Distance { get; set; }
    public double MeanDistance => (double)Distance / Math.Max(1, Actions);
    public Dictionary<string, int> Skills { get; } = [];
    public List<object> Trace { get; } = [];
    public List<object> Games { get; } = [];
}
