using Game.Application.Mods;
using Game.Godot.UI.Battle;
using Godot;

public sealed class VisualModule : IModModule
{
    public int ApiVersion => ModModuleApi.CurrentVersion;
    public string ModuleId => "mood.visual";

    public void Register(ModRuntimeRegistry registry, ModModuleContext context) =>
        registry.Decorate<BattleVisualLayers>(layers => layers
            .Add("mood.characters", c => new Characters(c))
            .Add("mood.slash", c => new Slash(c)), context.Mod.ModId);

    // The marker stands in for a renderer. The view still owns movement, health bars and speech.
    private sealed class Characters(BattleVisualPresenterContext context) : IBattleVisualLayer
    {
        private readonly Dictionary<Sprite2D, (Node2D Node, bool Visible)> _markers = [];

        public void Started() => context.Board.UnitPresentationPositionChanged += Sync;

        public void UnitsCommitted(IReadOnlyList<BattleBoardUnitVisual> units)
        {
            foreach (var unit in units)
            {
                if (!unit.IsPlayerUnit || context.Board.TryGetUnitView(unit.UnitId) is not { } view) continue;
                var sprite = view.CharacterSprite;
                if (_markers.ContainsKey(sprite)) continue;
                var marker = new Polygon2D { Polygon = [new(-12, 0), new(12, 0), new(0, -48)], Color = Colors.Gold };
                _markers.Add(sprite, (marker, sprite.Visible));
                view.AddChild(marker);
                sprite.Hide();
            }
            Sync();
        }

        private void Sync()
        {
            if (!context.IsCurrent()) return;
            foreach (var (sprite, marker) in _markers)
                if (GodotObject.IsInstanceValid(sprite) && GodotObject.IsInstanceValid(marker.Node))
                    marker.Node.Scale = sprite.Scale;
        }

        public void Dispose()
        {
            if (GodotObject.IsInstanceValid(context.Board)) context.Board.UnitPresentationPositionChanged -= Sync;
            foreach (var (sprite, marker) in _markers)
            {
                if (GodotObject.IsInstanceValid(sprite)) sprite.Visible = marker.Visible;
                if (GodotObject.IsInstanceValid(marker.Node)) marker.Node.QueueFree();
            }
            _markers.Clear();
        }
    }

    private sealed class Slash(BattleVisualPresenterContext context) : IBattleVisualLayer
    {
        private readonly HashSet<Line2D> _lines = [];

        public async Task ProjectileAsync(BattleVisualCast cast)
        {
            if (!context.IsCurrent() || cast.Cast.TargetPosition is not { } aim) return;
            var board = context.Board;
            var start = board.GetCellCenter(cast.Cast.SourcePosition ?? cast.Actor.Position);
            var end = board.GetCellCenter(aim);
            var line = new Line2D { Width = 4, DefaultColor = Colors.Gold };
            board.EffectLayer.AddChild(line);
            _lines.Add(line);
            var tree = board.GetTree();
            try
            {
                for (var step = 1; step <= 5; step++)
                {
                    line.Points = [start.Lerp(end, (step - 1) / 5f), start.Lerp(end, step / 5f)];
                    await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                    if (context.CancellationToken.IsCancellationRequested || !context.IsCurrent()) return;
                }
            }
            finally
            {
                if (context.IsCurrent() && _lines.Remove(line) && GodotObject.IsInstanceValid(line)) line.QueueFree();
            }
        }

        public void Dispose()
        {
            foreach (var line in _lines)
                if (GodotObject.IsInstanceValid(line)) line.QueueFree();
            _lines.Clear();
        }
    }
}
