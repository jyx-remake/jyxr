using Game.Application.Mods;
using Godot;

namespace Game.Godot;

internal static class ProjectDataRootResolver
{
    public static ProjectDataRoot Resolve()
    {
        if (OS.HasFeature("editor"))
        {
            // The Godot host lives at <repository>/src/Game.Godot.
            return ProjectDataRoot.FromPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "../.."));
        }

        if (OS.HasFeature("android") || OS.HasFeature("web_android"))
        {
            return ProjectDataRoot.FromPath("/storage/emulated/0/JYXR");
        }

        var directory = new DirectoryInfo(Path.GetDirectoryName(OS.GetExecutablePath()) ?? OS.GetUserDataDir());
        // Keep mods and player data beside the signed .app bundle.
        if (OS.HasFeature("macos") && directory.Name == "MacOS" &&
            directory.Parent?.Name == "Contents" && directory.Parent.Parent is { Extension: ".app", Parent: { } root })
            return ProjectDataRoot.FromPath(root.FullName);
        return ProjectDataRoot.FromPath(directory.FullName);
    }
}
