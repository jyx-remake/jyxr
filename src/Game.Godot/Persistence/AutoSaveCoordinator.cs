using Game.Application;
using Godot;

namespace Game.Godot.Persistence;

public partial class AutoSaveCoordinator : Node
{
	private readonly LocalSaveStore _saveStore = new();
	private readonly AutoSaveWriter _writer = new();
	private IDisposable? _autoSaveRequestedSubscription;
	private GameSession? _session;

	public void Bind(GameSession session)
	{
		ArgumentNullException.ThrowIfNull(session);
		Unbind();
		_session = session;
		_autoSaveRequestedSubscription = session.Events.Subscribe<AutoSaveRequestedEvent>(OnAutoSaveRequested);
	}

	public void Unbind()
	{
		Flush();
		_autoSaveRequestedSubscription?.Dispose();
		_autoSaveRequestedSubscription = null;
		_session = null;
	}

	public override void _Ready() => ProcessMode = ProcessModeEnum.Always;

	public override void _Process(double delta)
	{
		_writer.DispatchEntrance();
		ReportResults();
	}

	public override void _Notification(int what)
	{
		if (what == NotificationApplicationPaused || what == NotificationApplicationFocusOut)
			Flush();
	}

	public void Flush()
	{
		_writer.Flush();
		ReportResults();
	}

	private void ReportResults()
	{
		while (_writer.TryTakeResult(out var result))
		{
			if (result.Error is null) Game.Logger.Info($"Auto save completed: {result.Reason}.");
			else Game.Logger.Error($"Auto save failed: {result.Reason}.", result.Error);
		}
	}

	public override void _ExitTree()
	{
		Unbind();
	}

	private void OnAutoSaveRequested(AutoSaveRequestedEvent request)
	{
		if (_session is null ||
			!_session.Execution.IsCurrentCheckpoint(request) ||
			(!Game.Settings.AutoSave && !_session.State.Adventure.NoRegret))
		{
			return;
		}

		try
		{
			_writer.Schedule(request.Reason, _saveStore.PrepareAutoSave(request.Save),
				request.IsEntrance, request.State.Adventure.NoRegret);
		}
		catch (Exception exception)
		{
			Game.Logger.Error($"Auto save failed: {request.Reason}.", exception);
		}
	}
}
