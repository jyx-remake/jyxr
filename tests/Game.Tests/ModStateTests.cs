using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class ModExtensionTests
{
    private const string Key = "sample.guild";

    private static GameSession MakeVersion(int version, Func<int, JsonElement, JsonElement>? migrate = null)
    {
        var services = ModRuntimeRegistry.CreateDefault();
        services.RegisterState(new(Key, version, data =>
        {
            if (data.GetInt32() < 0) throw new InvalidOperationException("negative");
        }, migrate));
        return new(new GameState(), new JsonContentLoader().LoadFromPackage(Sample()), runtimeServices: services);
    }

    [Fact]
    public void ModuleStateUsesExactRegistrationOwnerAndEventsExcludeLiveCheckpoints()
    {
        var services = ModRuntimeRegistry.CreateDefault();
        services.RegisteringMod = "sample.sub";
        services.RegisterState(new("sample.sub.data", 1, _ => { }));
        services.RegisteringMod = "sample";
        services.RegisterState(new(Key, 1, _ => { }));
        ModSessionContext? feature = null;
        var observed = new List<IModSessionEvent>();
        services.OnSessionCreated(ctx =>
        {
            feature = ctx;
            return ctx.Events.SubscribeAll(observed.Add);
        });
        services.RegisteringMod = null;
        var session = new GameSession(new(), TestContentFactory.CreateRepository(), runtimeServices: services.CreateChild());
        var states = feature!.States;
        var value = JsonSerializer.SerializeToElement(3);
        states.Write(Key, value);
        Assert.Equal(3, session.ModStates.Read(Key)!.Value.GetInt32());
        Assert.Throws<InvalidOperationException>(() => states.Read("sample.sub.data"));
        Assert.Throws<InvalidOperationException>(() => states.Write("sample.sub.data", value));
        session.Events.Publish(new AutoSaveRequestedEvent("save", session.State, session.SaveGameService.CaptureSave()));
        session.Events.Publish(new CurrencyChangedEvent());
        Assert.IsType<CurrencyChangedEvent>(Assert.Single(observed));
        Assert.Null(typeof(ModEventSubscriptions).GetMethod("Publish"));
    }

    [Fact]
    public void FailedFeatureBindingRemovesEarlierSubscriptions()
    {
        var services = ModRuntimeRegistry.CreateDefault();
        var calls = 0;
        services.OnSessionCreated(ctx => ctx.Events.Subscribe<CurrencyChangedEvent>(_ => calls++));
        services.OnSessionCreated(_ => throw new InvalidOperationException("failed"));
        var session = new GameSession(new(), TestContentFactory.CreateRepository());
        Assert.Throws<InvalidOperationException>(() => services.BindFeatures(new(
            new(session.Events), session.Extensions, session.ModStates)));
        session.Events.Publish(new CurrencyChangedEvent());
        Assert.Equal(0, calls);
    }

    [Fact]
    public void ModuleStateSurvivesDisabledRoundTripAndMigratesOnlyOnce()
    {
        var v1 = MakeVersion(1);
        v1.SaveGameService.LoadSave(RoundTrip(Session(Sample())));
        Assert.Null(v1.ModStates.Read(Key));
        using (var doc = JsonDocument.Parse("7")) v1.ModStates.Write(Key, doc.RootElement);
        var disabled = Session(Sample());
        disabled.SaveGameService.LoadSave(RoundTrip(v1));
        var v2 = MakeVersion(2, (from, data) => JsonSerializer.SerializeToElement(from + data.GetInt32()));
        v2.SaveGameService.LoadSave(RoundTrip(disabled));
        Assert.Equal(8, v2.ModStates.Read(Key)!.Value.GetInt32());
        v2.SaveGameService.LoadSave(RoundTrip(v2));
        Assert.Equal(8, v2.ModStates.Read(Key)!.Value.GetInt32());
        Assert.Throws<InvalidOperationException>(() => v1.SaveGameService.LoadSave(RoundTrip(v2)));
        Assert.Equal(7, v1.ModStates.Read(Key)!.Value.GetInt32());
    }

    [Fact]
    public void RejectedMigrationOrWriteDoesNotReplaceLiveState()
    {
        var v1 = MakeVersion(1);
        v1.ModStates.Write(Key, JsonSerializer.SerializeToElement(4));
        var v2 = MakeVersion(2, (_, _) => JsonSerializer.SerializeToElement(-1));
        var before = v2.State;
        Assert.Throws<InvalidOperationException>(() => v2.SaveGameService.LoadSave(RoundTrip(v1)));
        Assert.Same(before, v2.State);
        Assert.Throws<InvalidOperationException>(() => v2.ModStates.Write(Key, JsonSerializer.SerializeToElement(-1)));
        Assert.Null(v2.ModStates.Read(Key));
    }

    [Fact]
    public void SessionFeatureObservesOnlyCommittedFieldBatch()
    {
        var services = ModRuntimeRegistry.CreateDefault();
        var observed = 0;
        services.OnSessionCreated(c => c.Events.Subscribe<ModFieldsChangedEvent>(e => observed += e.Changes.Count));
        var session = new GameSession(new GameState(), new JsonContentLoader().LoadFromPackage(Sample()), runtimeServices: services);
        var edit = new FieldEdit("a.x", "run", ExpressionValue.FromNumber(4));
        Assert.Throws<InvalidOperationException>(() => session.Extensions.Apply(edit, edit with { TargetId = "invalid" }));
        Assert.Empty(session.Extensions.History);
        Assert.Equal(2, session.Extensions.Read("a.x", "run").Number);
        session.Extensions.Apply(edit, edit);
        Assert.Equal(1, observed);
    }
}
