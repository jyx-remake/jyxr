#if TOOLS
using Game.Application;
using Game.Application.Mods;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Godot.Resources;
using Game.Godot.UI;
using Game.Godot.UI.Battle;
using Game.Presentation.Battle;
using Godot;

namespace Game.Godot.Tests;

// Standalone editor scene. No launcher, player saves or settings are used.
public partial class BattleProtectionTest : Control
{
    private sealed class TestRolls : IRandomService
    {
        public double Value { get; set; } = 0.5;
        public double NextDouble() => Value;
        public int Next(int minInclusive, int maxExclusive) => minInclusive;
    }

    private bool _running;
    private Label _step = null!;
    private BattleBoardView _board = null!;
    private bool Automated => DisplayServer.GetName() == "headless" || OS.GetCmdlineUserArgs().Contains("--auto");

    public override void _Ready()
    {
        _step = GetNode<Label>("%Step");
        _board = GetNode<BattleBoardView>("%Board");
        Callable.From(Run).CallDeferred();
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (key.Keycode == Key.Escape) GetTree().Quit();
        if (key.Keycode == Key.R && !_running) Run();
    }

    private async void Run()
    {
        _running = true;
        try
        {
            if (!Game.IsInitialized)
            {
                var root = ProjectDataRootResolver.Resolve();
                var scratch = ProjectDataRoot.FromPath(Path.Combine(root.Path, ".codex-temp", "battle-protection", Guid.NewGuid().ToString("N")));
                var game = ModRegistry.LoadMod(scratch, Path.Combine(root.ModsDirectoryPath, "jyxr-base"));
                GameRuntimeBootstrap.Initialize(new ModLoadout(game, []), GetTree());
                UIRoot.Instance.HideHud();
                GetNode<TextureRect>("%Backdrop").Texture = AssetResolver.LoadTexture("battle_bg/city2");
            }
            await PlayBattle();
            _step.Text = "测试通过　　金盾、冰蓝盾、金钟罩均符合预期　　 R  重播　　 Esc  退出";
            Game.Logger.Info("Battle protection: PASS");
            if (Automated) GetTree().Quit();
        }
        catch (Exception error)
        {
            _step.Text = $"测试失败　{error.Message}";
            if (Game.IsInitialized) Game.Logger.Error("Battle protection: FAIL", error);
            else GD.PushError(error.ToString());
            if (Automated) GetTree().Quit(1);
        }
        finally { _running = false; }
    }

    private async Task PlayBattle()
    {
        var content = Game.ContentRepository;
        var factory = new InitialCharacterFactory(content, Game.Config);
        var equipment = new EquipmentInstanceFactory();
        BattleUnit Unit(string id, int team, int x) => new(id, factory.Create(id, id, equipment),
            team, new GridPosition(x, 1), team == 1 ? BattleFacing.Right : BattleFacing.Left);
        var leader = Unit("黄蓉", 1, 0);
        leader.Character.LearnSpecialSkill(content.GetSpecialSkill("武穆兵法"));
        leader.SetRage(4);
        var guard = Unit("木头人", 1, 2);
        guard.Character.LearnTalent(content.GetTalent("金钟罩"));
        var attacker = Unit("主角", 2, 3);
        var state = new BattleState(new BattleGrid(4, 3), [leader, guard, attacker]);
        var rolls = new TestRolls();
        var engine = new BattleEngine(new BattleDamageCalculator(new TestRolls()), random: rolls, buffResolver: content.GetBuff);
        var board = new BattleBoardController(_board, new BattlePresenter(1), 1, () => state,
            () => new Dictionary<GridPosition, int>());
        BattleEventPresenter events = null!;
        var presentation = new BattleSkillPresentationController(this, _board, this, LegendScene, () => events);
        events = new BattleEventPresenter(_board, GetNode<BattleLogDrawer>("%Log"), () => state, presentation.Schedule);
        void Render() => board.Commit(new(BattleFlowStateKind.PresentingAction, new()));
        void Begin(BattleUnit actor)
        {
            actor.ActionGauge = 100;
            Require(engine.BeginAction(state, actor.Id).Success, $"行动失败 {actor.Id}");
            Render();
        }
        BattleUnitView View(BattleUnit actor) => _board.GetNode("%CombatantLayer").GetChildren()
            .OfType<BattleUnitView>().Single(view => view.UnitId == actor.Id);
        Sprite2D? Shield(BattleUnit actor)
        {
            var view = View(actor);
            return view.GetChildren().OfType<Sprite2D>()
                .SingleOrDefault(node => node.Visible && node.SceneFilePath == view.StatusShieldScene.ResourcePath);
        }
        void CheckShield(BattleUnit actor, string color)
        {
            var material = Shield(actor)?.Material as ShaderMaterial;
            var actual = material?.GetShaderParameter("tint").AsColor().ToHtml(false);
            Require(actual == color, $"{actor.Id} 光盾预期 {color}，实际 {actual ?? "无"}");
        }

        _step.Text = "一　武穆兵法　　黄蓉与木头人获得金色光盾";
        Begin(leader);
        await Wait(0.7);
        var formation = leader.Character.GetSpecialSkills().Single(skill => skill.Id == "武穆兵法");
        var cast = engine.CastSkill(state, leader.Id, formation, leader.Position);
        Require(cast.Success, $"武穆兵法 {cast.Failure}");
        await presentation.PlaySkillAsync(leader, formation, leader.Position, cast);
        Render();
        CheckShield(leader, "ffbe32");
        CheckShield(guard, "ffbe32");
        Require(Shield(attacker) == null, "敌方也获得了光盾");
        var gold = Shield(guard);
        await Wait(1.6);
        Require(((ShaderMaterial)gold!.Material).GetShaderParameter("progress").AsSingle() > 0, "金盾呼吸进度未更新");

        _step.Text = "二　圣战之药　　黄蓉切换为冰蓝盾，木头人保留金盾";
        Begin(leader);
        var medicine = engine.UseItem(state, leader.Id, content.GetItem("圣战之药"), leader.Id);
        Require(medicine.Success, $"圣战之药 {medicine.Failure}");
        events.AppendMessages(medicine.Messages);
        Render();
        await Wait(1.6);
        CheckShield(leader, "b5faff");
        CheckShield(guard, "ffbe32");

        var punch = attacker.Character.GetExternalSkills().Single(skill => skill.Id == "野球拳");
        foreach (var success in new[] { false, true })
        {
            _step.Text = success ? "四　野球拳　　判定 0.20，金钟罩发动一次" : "三　野球拳　　判定 0.30，金钟罩未发动";
            rolls.Value = success ? 0.2 : 0.3;
            Begin(attacker);
            var hit = engine.CastSkill(state, attacker.Id, punch, guard.Position);
            Require(hit.Success, $"野球拳 {hit.Failure}");
            var cues = hit.Messages.OfType<BattleCue>().Where(c => c.Kind == BattleCueKind.AnimationRequested).ToArray();
            Require(success ? cues is [{ UnitId: "木头人", Animation.Animation: "aoyi_jinzhong" }] : cues.Length == 0,
                "金钟罩判定与消息不一致");
            var count = 0;
            void CountBell(Node node)
            {
                if (node is BattleSkillView && View(guard).IsAncestorOf(node)) count++;
            }
            GetTree().NodeAdded += CountBell;
            try
            {
                var playback = presentation.PlaySkillAsync(attacker, punch, guard.Position, hit);
                await Wait(1.01);
                var bellLayer = View(guard).GetNodeOrNull<Node2D>("TriggerAnimations");
                Require((bellLayer?.GetChildCount() ?? 0) == cues.Length, "金钟与攻击命中时机不一致");
                if (success)
                {
                    var sprite = bellLayer!.GetChild(0).GetNode<Sprite2D>("%Sprite");
                    Require(sprite.IsVisibleInTree() && sprite.Texture != null, "金钟未显示");
                }
                if (success && OS.GetCmdlineUserArgs().Contains("--capture-bell") && DisplayServer.GetName() != "headless")
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    var path = Path.Combine(ProjectDataRootResolver.Resolve().Path, ".codex-temp", "battle-golden-bell.png");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    Require(GetViewport().GetTexture().GetImage().SavePng(path) == Error.Ok, "无法保存金钟截图");
                }
                await playback;
            }
            finally { GetTree().NodeAdded -= CountBell; }
            Render();
            await Wait(0.9);
            Require(count == cues.Length, $"金钟罩播放次数错误 {count}");
            Require(View(guard).GetNodeOrNull("TriggerAnimations")?.GetChildCount() is null or 0, "金钟未回收");
            Require(Shield(guard) == gold && GodotObject.IsInstanceValid(gold), "金钟打断了持续光盾");
        }
    }

    [Export] public PackedScene LegendScene { get; set; } = null!;
    private async Task Wait(double seconds) =>
        await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    private static void Require(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }
}
#endif
