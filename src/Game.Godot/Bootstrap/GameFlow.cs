using Game.Application;
using Game.Core.Persistence;
using Game.Core.Story;
using Game.Godot.UI;
using Godot;

namespace Game.Godot;

public static class GameFlow
{
	public const string MainMenuScenePath = "res://scenes/main_menu/main_menu.tscn";
	public static bool IsMainMenuActive =>
		Engine.GetMainLoop() is SceneTree { CurrentScene: MainMenu { Visible: true } };

	public static async Task StartNewGameAsync(CancellationToken cancellationToken = default)
	{
		World.Instance.AutoSave.Flush();
		Game.SessionFlowService.StartNewGame();
		World.Instance.PlayTime.StartGameplay();
		await StartOpeningStoryAsync(cancellationToken);
	}

	public static async Task RestartCurrentRoundAsync(CancellationToken cancellationToken = default)
	{
		World.Instance.AutoSave.Flush();
		Game.SessionFlowService.RestartCurrentRound();
		World.Instance.PlayTime.StartGameplay();
		await StartOpeningStoryAsync(cancellationToken);
	}

	public static async Task StartNextRoundAsync(CancellationToken cancellationToken = default)
	{
		World.Instance.AutoSave.Flush();
		Game.SessionFlowService.StartNextRound();
		World.Instance.PlayTime.StartGameplay();
		await StartOpeningStoryAsync(cancellationToken);
	}

	public static void LoadSave(SaveGame saveGame, string slotTitle)
	{
		ArgumentNullException.ThrowIfNull(saveGame);

		World.Instance.AutoSave.Flush();
		Game.SaveGameService.LoadSave(saveGame, slotTitle);
		World.Instance.PlayTime.StartGameplay();
		UIRoot.Instance.ResetPresentationAfterLoad();

		if (string.IsNullOrWhiteSpace(Game.State.Location.CurrentMapId))
		{
			return;
		}

		if (Engine.GetMainLoop() is SceneTree { CurrentScene: MainMenu mainMenu })
		{
			mainMenu.Hide();
		}

		UIRoot.Instance.SetHudSuppressed(false);
		UIRoot.Instance.ShowHud();
	}

	public static void ReturnToMainMenu()
	{
		World.Instance.AutoSave.Flush();
		Game.Session.Execution.End(StoryOutcome.MainMenu);
		World.Instance.PlayTime.StopGameplay();
		UIRoot.Instance.ClosePanel();
		UIRoot.Instance.SetHudSuppressed(true);
		UIRoot.Instance.SetStoryPresentationActive(false);
		Game.Audio.PlayBgm(Game.Config.MainMenuMusic);

		if (Engine.GetMainLoop() is not SceneTree tree)
		{
			throw new InvalidOperationException("Godot scene tree is not available.");
		}

		EnterMainMenu(tree);
	}

	internal static void EnterMainMenu(SceneTree tree)
	{
		var error = tree.ChangeSceneToFile(MainMenuScenePath);
		if (error != Error.Ok)
		{
			throw new InvalidOperationException($"Changing to main menu failed: {error}.");
		}
	}

	public static void GameOver()
	{
		World.Instance.PlayTime.StopGameplay();
		UIRoot.Instance.ShowGameOverScreen();
	}

	public static void GameComplete()
	{
		World.Instance.PlayTime.StopGameplay();
		UIRoot.Instance.ShowGameFinScreen();
	}

	private static async Task StartOpeningStoryAsync(CancellationToken cancellationToken)
	{
		UIRoot.Instance.ClosePanel();
		UIRoot.Instance.SetHudSuppressed(false);
		UIRoot.Instance.SetStoryPresentationActive(true);
		
		var storyId = Game.Config.InitialStorySegmentId;
		var session = Game.Session;
		var state = session.State;
		try
		{
			var outcome = await session.StoryService.ExecuteAsync(storyId, cancellationToken: cancellationToken);
			if (outcome == StoryOutcome.Completed && ReferenceEquals(session, Game.Session) && ReferenceEquals(state, session.State))
			{
				session.Execution.RequestAutoSave($"story '{storyId}' completed");
			}
		}
		finally
		{
			if (ReferenceEquals(session, Game.Session) && ReferenceEquals(state, session.State))
			{
				UIRoot.Instance.SetStoryPresentationActive(false);
			}
		}
	}
}
