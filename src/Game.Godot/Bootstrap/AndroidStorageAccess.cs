using Godot;

namespace Game.Godot;

internal sealed class AndroidStorageAccess : IDisposable
{
	private const int Android11ApiLevel = 30;
	private const string ManagePermission = "android.permission.MANAGE_EXTERNAL_STORAGE";
	private const string ReadPermission = "android.permission.READ_EXTERNAL_STORAGE";
	private const string WritePermission = "android.permission.WRITE_EXTERNAL_STORAGE";
	private readonly SceneTree _tree;

	public AndroidStorageAccess(SceneTree tree)
	{
		_tree = tree;
		var sdkLevel = JavaClassWrapper.Wrap("android.os.Build$VERSION").Get("SDK_INT").AsInt32();
		UsesLegacyPermissions = sdkLevel < Android11ApiLevel;
		_tree.OnRequestPermissionsResult += OnPermissionResult;
	}

	public event Action? PermissionGranted;

	public bool UsesLegacyPermissions { get; }

	public bool IsGranted
	{
		get
		{
			var permissions = OS.GetGrantedPermissions();
			return UsesLegacyPermissions
				? permissions.Contains(ReadPermission) && permissions.Contains(WritePermission)
				: permissions.Contains(ManagePermission);
		}
	}

	public void Request()
	{
		// On API 24–29 the export manifest's runtime permissions are the two storage permissions.
		if (UsesLegacyPermissions)
			OS.RequestPermissions();
		else
			OS.RequestPermission(ManagePermission);
	}

	public void Dispose() => _tree.OnRequestPermissionsResult -= OnPermissionResult;

	private void OnPermissionResult(string permission, bool granted)
	{
		if (granted && permission is (ReadPermission or WritePermission or ManagePermission))
			PermissionGranted?.Invoke();
	}
}
