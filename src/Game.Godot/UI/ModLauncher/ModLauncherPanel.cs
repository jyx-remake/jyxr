using Game.Application;
using Game.Application.Mods;
using Godot;

namespace Game.Godot.UI.ModLauncher;

public partial class ModLauncherPanel : Control
{
	private const string ClientAuthor = "虹乡俗人";
	private const string ClientVersionSetting = "application/config/version";
	private readonly IDiagnosticLogger _logger = new GodotDiagnosticLogger(GD.Print, GD.PushWarning, GD.PushError);

	private ModShowcasePage _showcasePage = null!;
	private Button _startLoadoutButton = null!;
	private Button _importModButton = null!;
	private FileDialog _importModDialog = null!;
	private ColorRect _loadingOverlay = null!;
	private Label _loadingTitleLabel = null!;
	private ProjectDataRoot _projectDataRoot = null!;
	private ModLauncherRuntime _launcher = null!;
	private AndroidStorageAccess? _storageAccess;
	private string _modSetupMessage = string.Empty;
	private bool _waitingForStoragePermission;
	private bool _isBusy;
	private bool HasStoragePermission => _storageAccess?.IsGranted ?? true;
	private bool CanUpdatePanel => IsInstanceValid(this) && IsInsideTree();

	public override void _Ready()
	{
		_showcasePage = GetNode<ModShowcasePage>("%ModShowcasePage");
		_startLoadoutButton = GetNode<Button>("%StartLoadoutButton");
		_importModButton = GetNode<Button>("%ImportModButton");
		_importModDialog = GetNode<FileDialog>("%ImportModDialog");
		var clientVersionLabel = GetNode<Label>("%ClientVersionLabel");
		_loadingOverlay = GetNode<ColorRect>("%LoadingOverlay");
		_loadingTitleLabel = GetNode<Label>("%LoadingTitleLabel");

		var clientVersion = ProjectSettings.GetSetting(ClientVersionSetting).AsString();
		clientVersionLabel.Text = $"XR 客户端 v{clientVersion} · 重制：{ClientAuthor} · 原作：汉家松鼠";

		if (OS.HasFeature("android"))
		{
			_storageAccess = new AndroidStorageAccess(GetTree());
			_storageAccess.PermissionGranted += RefreshAfterStoragePermissionGranted;
		}

		_projectDataRoot = ProjectDataRootResolver.Resolve();
		_launcher = new ModLauncherRuntime(_projectDataRoot);
		var permissionHint = _storageAccess is not null || OS.HasFeature("web_android")
			? $"权限：{GetStoragePermissionInstructions()}"
			: "权限：确认当前用户可以读取 MOD 目录和其中的文件。";
		_modSetupMessage =
			$"未找到可用的 MOD，请依次检查：\n\n" +
			$"版本：当前客户端 v{clientVersion}，请使用与该客户端匹配的 MOD 和资源包。\n\n" +
			$"{permissionHint}\n\n" +
			$"文件：请将完整 MOD 解压到下方目录，避免多套一层文件夹；每个 MOD 文件夹内应直接包含 mod.json，主 MOD 还需包含 data 文件夹和所需资源包。\n\n" +
			$"扫描目录：{_projectDataRoot.ModsDirectoryPath}\n\n" +
			"处理后点击“重新扫描”。";

		_startLoadoutButton.Pressed += OnStartPressed;
		_importModButton.Visible = _storageAccess is not null;
		_importModButton.Pressed += OnImportPressed;
		_importModDialog.FileSelected += OnImportFileSelected;
		_showcasePage.SelectionChanged += RefreshActions;
		_showcasePage.RefreshRequested += OnRefreshRequested;
		OnRefreshRequested();
	}

	public override void _ExitTree()
	{
		_storageAccess?.Dispose();
		_storageAccess = null;
	}

	public override void _Notification(int what)
	{
		if (what == NotificationApplicationFocusIn)
			RefreshAfterStoragePermissionGranted();
	}

	private void RefreshAfterStoragePermissionGranted()
	{
		if (_waitingForStoragePermission && IsNodeReady() && !_isBusy && HasStoragePermission)
			RefreshMods();
	}

	private void OnRefreshRequested()
	{
		if (_isBusy) return;
		if (HasStoragePermission)
		{
			RefreshMods();
			return;
		}

		ShowStoragePermissionRequired();
		_storageAccess?.Request();
		RefreshAfterStoragePermissionGranted();
	}

	private string GetStoragePermissionInstructions() => _storageAccess is { UsesLegacyPermissions: true }
		? "请允许应用访问设备上的文件。若系统未弹出授权窗口，请在系统设置的应用权限中开启存储权限。"
		: "请在系统授权页面开启“允许管理所有文件”。";

	private void ShowStoragePermissionRequired()
	{
		_waitingForStoragePermission = true;
		_showcasePage.SetEmptyStateMessage(
			"需要文件访问权限\n\n" +
			$"{GetStoragePermissionInstructions()}\n\n" +
			"点击“前往授权”，授权后将自动扫描 MOD。\n\n" +
			$"数据目录：{_projectDataRoot.Path}");
		_showcasePage.SetRefreshButtonText("前往授权");
		_showcasePage.Configure([], LauncherSettingsRecord.Empty);
	}

	private void RefreshActions()
	{
		var restart = GameRuntimeBootstrap.RequiresLauncherRestart;
		_startLoadoutButton.Disabled = _isBusy || (!restart && _showcasePage.ResolvedLoadout is null);
		_importModButton.Disabled = restart || _isBusy || !HasStoragePermission;
	}

	private void SetBusy(bool busy, string? title = null)
	{
		_isBusy = busy;
		if (title is not null) _loadingTitleLabel.Text = title;
		_loadingOverlay.Visible = busy;
		RefreshActions();
	}

	private void OnImportPressed()
	{
		if (_isBusy) return;
		if (!HasStoragePermission)
		{
			OnRefreshRequested();
			return;
		}
		_importModDialog.PopupCenteredRatio();
	}

	private async void OnImportFileSelected(string path)
	{
		if (_isBusy) return;
		SetBusy(true, "正在导入 MOD，请稍候…");
		try
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			if (!CanUpdatePanel) return;

			var ids = await Task.Run(() => _launcher.ImportArchive(path));
			if (CanUpdatePanel && RefreshMods())
				_showcasePage.ShowMessage($"导入完成：{string.Join("、", ids)}", isError: false);
		}
		catch (Exception exception)
		{
			_logger.Error("Importing MOD archive failed.", exception);
			if (CanUpdatePanel)
				_showcasePage.ShowLoadError($"导入失败：{exception.Message}");
		}
		finally
		{
			if (CanUpdatePanel)
				SetBusy(false);
		}
	}

	private bool RefreshMods()
	{
		if (!HasStoragePermission)
		{
			ShowStoragePermissionRequired();
			return false;
		}

		_waitingForStoragePermission = false;
		_showcasePage.SetEmptyStateMessage(_modSetupMessage);
		_showcasePage.SetRefreshButtonText("重新扫描");
		try
		{
			var (mods, settings) = _launcher.Scan();
			_showcasePage.Configure(mods, settings);
			return true;
		}
		catch (Exception exception)
		{
			_showcasePage.Configure([], LauncherSettingsRecord.Empty);
			_logger.Error("Scanning for MODs failed.", exception);
			_showcasePage.ShowLoadError(FormatLoadError(exception));
			return false;
		}
	}

	private static string FormatLoadError(Exception exception) => exception switch
	{
		UnauthorizedAccessException => "文件访问被拒绝，请检查权限设置后重新扫描。",
		FileNotFoundException or DirectoryNotFoundException => "缺少所需文件，请完整解压 MOD 和配套资源包后重新扫描。",
		_ => $"加载失败，请检查客户端与 MOD 版本是否匹配、文件是否完整。\n详细原因：{exception.Message}",
	};

	private async void OnStartPressed()
	{
		if (_isBusy) return;
		if (GameRuntimeBootstrap.RequiresLauncherRestart)
		{
			SetBusy(true, "正在返回启动器…");
			GameRuntimeBootstrap.ReturnToLauncher(GetTree());
			return;
		}
		if (_showcasePage.ResolvedLoadout is not { } loadout) return;

		SetBusy(true, $"正在加载《{loadout.PrimaryMod.Manifest.Name.Trim()}》与 {loadout.AddonMods.Count} 个扩展");

		try
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			if (CanUpdatePanel)
				_launcher.Start(loadout, GetTree());
		}
		catch (Exception exception)
		{
			_logger.Error("Starting the selected MOD loadout failed.", exception);
			if (CanUpdatePanel)
			{
				SetBusy(false);
				var message = FormatLoadError(exception);
				if (GameRuntimeBootstrap.RequiresLauncherRestart)
				{
					_startLoadoutButton.Text = "重启";
					message += "\n请点击“重启”清除已挂载的资源后再试。";
				}
				_showcasePage.ShowLoadError(message);
			}
		}
	}
}
